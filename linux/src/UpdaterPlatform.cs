using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

namespace RomCon
{
    /// <summary>
    /// Swaps the AppImage RomCon runs from for a new one. Linux lets a running file be replaced (the old one lives on until
    /// RomCon exits), so the new AppImage is downloaded beside it, checked, and renamed over it; then RomCon restarts.
    /// </summary>
    sealed partial class Updater
    {
        const string Asset = "RomCon-x86_64.AppImage";
        static readonly TimeSpan DownloadLimit = TimeSpan.FromMinutes(10);
        static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(30);

        // Made when first needed: it wants this RomCon's version, which the other half of this class works out.
        static readonly Lazy<HttpClient> http = new Lazy<HttpClient>(CreateClient);
        static HttpClient Http => http.Value;

        static string Target() => Startup.AppImage ?? throw new UpdateException("Only the AppImage can update itself.");

        static string DownloadPath(string target) => Path.Combine(Path.GetDirectoryName(target), "." + Path.GetFileName(target) + ".download");

        static void Replace(string target, string download)
        {
            var mode = File.GetUnixFileMode(target);
            File.SetUnixFileMode(download, mode | UnixFileMode.UserExecute | UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(download, target, true);
        }

        /// <summary>JSON as dictionaries, arrays and plain values, the same shape the Windows app's parser gives.</summary>
        static object ParseJson(string json)
        {
            using (var doc = JsonDocument.Parse(json)) return Plain(doc.RootElement);
        }

        static object Plain(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var map = new Dictionary<string, object>();
                    foreach (var p in e.EnumerateObject()) map[p.Name] = Plain(p.Value);
                    return map;
                case JsonValueKind.Array: return e.EnumerateArray().Select(Plain).ToArray();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.Number: return e.GetDouble();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                default: return null;
            }
        }

        static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            return client;
        }

        static string FetchLatest()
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
                        return reader.ReadToEnd();
                    }
                }
            }
        }

        void Download(Release release, string path)
        {
            using (var cancel = new CancellationTokenSource(DownloadLimit))
            using (var response = Http.Send(new HttpRequestMessage(HttpMethod.Get, release.Url), HttpCompletionOption.ResponseHeadersRead, cancel.Token))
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
                    while ((read = Read(input, buffer, cancel.Token)) > 0)
                    {
                        if (done < head.Length) Array.Copy(buffer, 0, head, (int)done, (int)Math.Min(read, head.Length - done));
                        output.Write(buffer, 0, read);
                        sha.AppendData(buffer, 0, read);
                        done += read;
                        Downloading(release, total > 0 ? (int)(done * 100 / total) : -1);
                    }
                    if (total > 0 && done != total) throw new UpdateException("The download stopped part way.");
                    if (done < 1024 * 1024) throw new UpdateException("The download is too small to be RomCon.");
                    if (release.Sha256 != null && Config.Hex(sha.GetHashAndReset()) != release.Sha256)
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

        /// <summary>
        /// Reads the next piece of the download. A plain Read would wait for ever on a connection that has gone quiet, so this
        /// gives up on it after a while, and on the whole download when <paramref name="deadline"/> is up.
        /// </summary>
        internal static int Read(Stream input, byte[] buffer, CancellationToken deadline, TimeSpan? stall = null)
        {
            using (var quiet = CancellationTokenSource.CreateLinkedTokenSource(deadline))
            {
                quiet.CancelAfter(stall ?? StallLimit);
                try
                {
                    return input.ReadAsync(buffer, quiet.Token).AsTask().GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    throw new UpdateException(deadline.IsCancellationRequested ? "The download took too long." : "The download stopped part way.");
                }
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
            if (ex is OperationCanceledException) return "GitHub didn't answer.";
            return ex.Message;
        }
    }
}
