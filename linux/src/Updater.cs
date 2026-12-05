using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RomCon
{
    /// <summary>The newest RomCon release on GitHub.</summary>
    sealed class Release
    {
        public Version Version;
        public string PageUrl;
        /// <summary>Where to download the AppImage, or null if the release doesn't have it.</summary>
        public string AppImageUrl;
        /// <summary>The AppImage's SHA-256 as lower-case hex, or null if GitHub didn't say.</summary>
        public string AppImageSha256;
    }

    enum UpdateStage { Idle, Checking, UpToDate, Available, Downloading, Failed }

    /// <summary>Where updating stands. A new one replaces it on every change, so it can be read from any thread.</summary>
    sealed class UpdateStatus
    {
        public UpdateStage Stage;
        /// <summary>The newest release, once a check found one.</summary>
        public Release Latest;
        /// <summary>While downloading: how far it got, or -1 if the size isn't known.</summary>
        public int Percent = -1;
        public string Error;
        /// <summary>True when the check was the one RomCon does by itself at startup.</summary>
        public bool Automatic;

        public bool HasUpdate => Latest != null && Latest.Version > Updater.Current;
    }

    /// <summary>
    /// Looks on GitHub for a newer RomCon and puts it in place of the AppImage it runs from. Linux lets a running file be
    /// replaced (the old one lives on until RomCon exits), so the new AppImage is downloaded beside it, checked, and renamed
    /// over it; then RomCon restarts.
    /// </summary>
    sealed class Updater
    {
        const string Repo = "mikep49/romcon";
        const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";
        public const string AppImageAsset = "RomCon-x86_64.AppImage";

        /// <summary>This RomCon's version, as major.minor.patch to match the release tags.</summary>
        public static readonly Version Current = Normalize(Assembly.GetExecutingAssembly().GetName().Version);

        static readonly HttpClient Http = CreateClient();

        volatile UpdateStatus status = new UpdateStatus { Stage = UpdateStage.Idle };
        int busy; // 1 while a check or download runs

        /// <summary>Raised on a background thread whenever <see cref="Status"/> changes.</summary>
        public event Action Changed;

        public UpdateStatus Status => status;

        static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("RomCon/" + Current);
            return client;
        }

        /// <summary>Asks GitHub for the newest release in the background. Does nothing while a check or download is running.</summary>
        public void Check(bool automatic)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            var latest = status.Latest;
            Set(new UpdateStatus { Stage = UpdateStage.Checking, Latest = latest, Automatic = automatic });
            Run(() =>
            {
                try
                {
                    var release = FetchLatest();
                    bool newer = release.Version > Current;
                    Set(new UpdateStatus { Stage = newer ? UpdateStage.Available : UpdateStage.UpToDate, Latest = release, Automatic = automatic });
                    if (newer) Log.Info("RomCon " + release.Version + " is available (this is " + Current + ").");
                }
                catch (Exception ex)
                {
                    Log.Info("Couldn't check for updates: " + Describe(ex));
                    Set(new UpdateStatus { Stage = UpdateStage.Failed, Latest = latest, Error = "Couldn't check for updates. " + Describe(ex), Automatic = automatic });
                }
            });
        }

        /// <summary>
        /// Downloads the new AppImage and puts it in place of this one. Calls <paramref name="installed"/> on the background
        /// thread once RomCon only needs restarting, or <paramref name="failed"/> with the reason if it couldn't update.
        /// </summary>
        public void Install(Action installed, Action<string> failed)
        {
            var release = status.Latest;
            if (release == null || !status.HasUpdate) return;
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            Set(new UpdateStatus { Stage = UpdateStage.Downloading, Latest = release });
            Run(() =>
            {
                try
                {
                    string target = Startup.AppImage;
                    if (target == null) throw new UpdateException("Only the AppImage can update itself.");
                    if (release.AppImageUrl == null) throw new UpdateException("The new version doesn't include " + AppImageAsset + ".");
                    Log.Info("Downloading RomCon " + release.Version + ".");
                    string download = Path.Combine(Path.GetDirectoryName(target), "." + Path.GetFileName(target) + ".download");
                    try
                    {
                        Download(release, download);
                        var mode = File.GetUnixFileMode(target);
                        File.SetUnixFileMode(download, mode | UnixFileMode.UserExecute | UnixFileMode.UserRead | UnixFileMode.UserWrite);
                        File.Move(download, target, true);
                    }
                    finally
                    {
                        TryDelete(download);
                    }
                    Log.Info("Updated to RomCon " + release.Version + ". Restarting.");
                    installed();
                }
                catch (Exception ex)
                {
                    string reason = Describe(ex);
                    Log.Info("Couldn't update: " + reason);
                    Set(new UpdateStatus { Stage = UpdateStage.Failed, Latest = release, Error = "Couldn't update. " + reason });
                    failed(reason);
                }
            });
        }

        void Set(UpdateStatus next)
        {
            if (next.Stage != UpdateStage.Checking && next.Stage != UpdateStage.Downloading) Interlocked.Exchange(ref busy, 0);
            status = next;
            Changed?.Invoke();
        }

        void Downloading(Release release, int percent)
        {
            if (status.Stage == UpdateStage.Downloading && status.Percent == percent) return;
            status = new UpdateStatus { Stage = UpdateStage.Downloading, Latest = release, Percent = percent };
            Changed?.Invoke();
        }

        static Release FetchLatest()
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, LatestApi))
            {
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (var response = Http.Send(request, cancel.Token))
                {
                    if (!response.IsSuccessStatusCode) throw new HttpRequestException(null, null, response.StatusCode);
                    using (var reader = new StreamReader(response.Content.ReadAsStream(cancel.Token)))
                    {
                        return ParseRelease(reader.ReadToEnd());
                    }
                }
            }
        }

        /// <summary>Reads GitHub's description of a release.</summary>
        public static Release ParseRelease(string json)
        {
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new UpdateException("GitHub's answer didn't make sense.");
                var version = ParseVersion(Text(root, "tag_name"));
                if (version == null) throw new UpdateException("The newest release has no version number.");
                var release = new Release { Version = version, PageUrl = Text(root, "html_url") ?? ReleasesPage };
                if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        if (asset.ValueKind != JsonValueKind.Object || !AppImageAsset.Equals(Text(asset, "name"), StringComparison.OrdinalIgnoreCase)) continue;
                        release.AppImageUrl = Text(asset, "browser_download_url");
                        // GitHub gives each asset's digest as "sha256:<hex>".
                        string digest = Text(asset, "digest");
                        if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) release.AppImageSha256 = digest.Substring(7).ToLowerInvariant();
                        break;
                    }
                }
                return release;
            }
        }

        static string Text(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        /// <summary>"v1.2.3" or "1.2" to a version; null if it doesn't start with a number.</summary>
        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string s = tag.TrimStart('v', 'V');
            int end = 0;
            while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.')) end++;
            var parts = s.Substring(0, end).Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            var numbers = new int[3];
            for (int i = 0; i < parts.Length && i < 3; i++)
            {
                if (!int.TryParse(parts[i], out numbers[i])) return null;
            }
            return new Version(numbers[0], numbers[1], numbers[2]);
        }

        static Version Normalize(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        void Download(Release release, string path)
        {
            using (var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(10)))
            using (var response = Http.Send(new HttpRequestMessage(HttpMethod.Get, release.AppImageUrl), HttpCompletionOption.ResponseHeadersRead, cancel.Token))
            {
                if (!response.IsSuccessStatusCode) throw new HttpRequestException(null, null, response.StatusCode);
                using (var input = response.Content.ReadAsStream(cancel.Token))
                using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    long total = response.Content.Headers.ContentLength ?? -1, done = 0;
                    var buffer = new byte[81920];
                    var head = new byte[12];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (done < head.Length) Array.Copy(buffer, 0, head, (int)done, (int)Math.Min(read, head.Length - done));
                        output.Write(buffer, 0, read);
                        sha.AppendData(buffer, 0, read);
                        done += read;
                        Downloading(release, total > 0 ? (int)(done * 100 / total) : -1);
                    }
                    if (total > 0 && done != total) throw new UpdateException("The download stopped part way.");
                    if (done < 1024 * 1024) throw new UpdateException("The download is too small to be RomCon.");
                    if (release.AppImageSha256 != null && Config.Hex(sha.GetHashAndReset()) != release.AppImageSha256)
                    {
                        throw new UpdateException("The download doesn't match the release, so it wasn't used.");
                    }
                    // An ELF program with the AppImage type 2 mark.
                    if (head[0] != 0x7F || head[1] != (byte)'E' || head[2] != (byte)'L' || head[3] != (byte)'F' ||
                        head[8] != (byte)'A' || head[9] != (byte)'I' || head[10] != 2)
                    {
                        throw new UpdateException("The download isn't an AppImage, so it wasn't used.");
                    }
                }
            }
        }

        static bool TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        static string Describe(Exception ex)
        {
            if (ex is UpdateException) return ex.Message;
            if (ex is UnauthorizedAccessException)
            {
                return "RomCon isn't allowed to change its own folder (" + Path.GetDirectoryName(Startup.Program) + ").";
            }
            if (ex is HttpRequestException http)
            {
                if (http.StatusCode == HttpStatusCode.NotFound) return "There are no releases yet.";
                if ((int?)http.StatusCode == 403 || (int?)http.StatusCode == 429) return "GitHub is busy. Try again later.";
                if (http.StatusCode != null) return "GitHub answered " + (int)http.StatusCode + ".";
                if (http.InnerException is SocketException) return "No internet connection.";
            }
            if (ex is TaskCanceledException || ex is OperationCanceledException) return "GitHub didn't answer.";
            return ex.Message;
        }

        static void Run(Action action)
        {
            new Thread(() => action()) { IsBackground = true, Name = "RomCon updates" }.Start();
        }
    }

    sealed class UpdateException : Exception
    {
        public UpdateException(string message) : base(message)
        {
        }
    }
}
