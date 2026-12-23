using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

namespace RomCon
{
    /// <summary>The newest RomCon release on GitHub.</summary>
    sealed class Release
    {
        public Version Version;
        public string PageUrl;
        /// <summary>Where to download this PC's app, or null if the release doesn't have it.</summary>
        public string Url;
        /// <summary>The app's SHA-256 as lower-case hex, or null if GitHub didn't say.</summary>
        public string Sha256;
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
        /// <summary>True when the check was the one RomCon does by itself.</summary>
        public bool Automatic;

        public bool HasUpdate => Latest != null && Latest.Version > Updater.Current;
    }

    /// <summary>
    /// Looks on GitHub for a newer RomCon and puts it in place of the running one. How to download it, check it and swap it in
    /// differs between Windows and Linux, and is in each app's UpdaterPlatform.cs.
    /// </summary>
    sealed partial class Updater
    {
        const string Repo = "mikep49/romcon";
        const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";

        /// <summary>This RomCon's version, as major.minor.patch to match the release tags.</summary>
        public static readonly Version Current = Normalize(Assembly.GetExecutingAssembly().GetName().Version);

        /// <summary>How often RomCon looks by itself, so one that's never restarted still hears of a new version.</summary>
        static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

        static string UserAgent => "RomCon/" + Current;

        volatile UpdateStatus status = new UpdateStatus { Stage = UpdateStage.Idle };
        int busy; // 1 while a check or download runs
        DateTime answered = DateTime.MinValue; // when GitHub last told RomCon what the newest release is

        /// <summary>Raised on a background thread whenever <see cref="Status"/> changes.</summary>
        public event Action Changed;

        public UpdateStatus Status => status;

        /// <summary>
        /// Looks by itself if it hasn't had an answer for a day. Called when RomCon starts and every hour after that, so a check
        /// that failed, because the PC was offline say, is tried again within the hour.
        /// </summary>
        public void CheckIfDue()
        {
            if (Due(DateTime.UtcNow, answered)) Check(true);
        }

        internal static bool Due(DateTime now, DateTime answered)
        {
            return now - answered >= CheckEvery || now < answered; // the clock may have been put back
        }

        /// <summary>Asks GitHub for the newest release in the background. Does nothing while a check or download is running.</summary>
        public void Check(bool automatic)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            var before = status;
            var latest = before.Latest;
            Set(new UpdateStatus { Stage = UpdateStage.Checking, Latest = latest, Automatic = automatic });
            Run(() =>
            {
                try
                {
                    var release = ParseRelease(FetchLatest());
                    answered = DateTime.UtcNow;
                    bool newer = release.Version > Current;
                    Set(new UpdateStatus { Stage = newer ? UpdateStage.Available : UpdateStage.UpToDate, Latest = release, Automatic = automatic });
                    if (newer) Log.Info("RomCon " + release.Version + " is available (this is " + Current + ").");
                }
                catch (Exception ex)
                {
                    Log.Info("Couldn't check for updates: " + Describe(ex));
                    if (automatic && before.HasUpdate)
                    {
                        Set(before); // nobody asked, and the update it found earlier is still there
                        return;
                    }
                    Set(new UpdateStatus { Stage = UpdateStage.Failed, Latest = latest, Error = "Couldn't check for updates. " + Describe(ex), Automatic = automatic });
                }
            });
        }

        /// <summary>
        /// Downloads the new RomCon and puts it in place of this one. Calls <paramref name="installed"/> on the background thread
        /// once RomCon only needs restarting, or <paramref name="failed"/> with the reason if it couldn't update.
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
                    string target = Target();
                    if (release.Url == null) throw new UpdateException("The new version doesn't include " + Asset + ".");
                    Log.Info("Downloading RomCon " + release.Version + ".");
                    string download = DownloadPath(target);
                    try
                    {
                        Download(release, download);
                        Replace(target, download);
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

        /// <summary>Reads GitHub's description of a release.</summary>
        public static Release ParseRelease(string json)
        {
            var root = ParseJson(json) as Dictionary<string, object>;
            if (root == null) throw new UpdateException("GitHub's answer didn't make sense.");
            var version = ParseVersion(root.TryGetValue("tag_name", out object tag) ? tag as string : null);
            if (version == null) throw new UpdateException("The newest release has no version number.");
            var release = new Release
            {
                Version = version,
                PageUrl = root.TryGetValue("html_url", out object page) && page is string url ? url : ReleasesPage,
            };
            if (root.TryGetValue("assets", out object assets) && assets is object[] list)
            {
                foreach (var item in list)
                {
                    if (!(item is Dictionary<string, object> asset) || !(asset.TryGetValue("name", out object name) && Asset.Equals(name as string, StringComparison.OrdinalIgnoreCase))) continue;
                    release.Url = asset.TryGetValue("browser_download_url", out object download) ? download as string : null;
                    // GitHub gives each asset's digest as "sha256:<hex>".
                    if (asset.TryGetValue("digest", out object digest) && digest is string d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    {
                        release.Sha256 = d.Substring(7).ToLowerInvariant();
                    }
                    break;
                }
            }
            return release;
        }

        /// <summary>"v1.2.3" or "1.2" to a version; null if it doesn't start with a number.</summary>
        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string s = tag.TrimStart('v', 'V');
            int end = 0;
            while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.')) end++;
            var parts = s.Substring(0, end).Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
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
