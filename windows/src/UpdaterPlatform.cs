using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace RomCon
{
    /// <summary>
    /// Swaps the running exe for a new one. Windows lets a running exe be renamed but not overwritten, so the old one moves
    /// aside to RomCon.exe.old, the new one takes its name, and RomCon restarts.
    /// </summary>
    sealed partial class Updater
    {
        const string Asset = "RomCon.exe";
        static readonly TimeSpan DownloadLimit = TimeSpan.FromMinutes(10);

        static string Target() => Application.ExecutablePath;

        static string DownloadPath(string target) => target + ".download";

        static object ParseJson(string json) => new JavaScriptSerializer().DeserializeObject(json);

        /// <summary>Deletes the exe an update left behind. It stays in use until the old RomCon has fully exited, so this keeps trying for a while.</summary>
        public static void CleanUpInBackground()
        {
            string old = Application.ExecutablePath + ".old";
            if (!File.Exists(old)) return;
            Run(() =>
            {
                for (int i = 0; i < 30 && File.Exists(old); i++)
                {
                    if (TryDelete(old)) return;
                    Thread.Sleep(1000);
                }
            });
        }

        static string FetchLatest()
        {
            var request = (HttpWebRequest)WebRequest.Create(LatestApi);
            request.UserAgent = UserAgent;
            request.Accept = "application/vnd.github+json";
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                return reader.ReadToEnd();
            }
        }

        void Download(Release release, string path)
        {
            var request = (HttpWebRequest)WebRequest.Create(release.Url);
            request.UserAgent = UserAgent;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var input = response.GetResponseStream())
            using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sha = SHA256.Create())
            {
                long total = response.ContentLength, done = 0;
                var buffer = new byte[81920];
                int read;
                var clock = Stopwatch.StartNew();
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    // Each read has its own time limit, which a trickle would never reach.
                    if (clock.Elapsed > DownloadLimit) throw new UpdateException("The download took too long.");
                    output.Write(buffer, 0, read);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    Downloading(release, total > 0 ? (int)(done * 100 / total) : -1);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                if (total > 0 && done != total) throw new UpdateException("The download stopped part way.");
                if (done < 1024) throw new UpdateException("The download is empty.");
                if (release.Sha256 != null && Config.Hex(sha.Hash) != release.Sha256)
                {
                    throw new UpdateException("The download doesn't match the release, so it wasn't used.");
                }
            }
        }

        /// <summary>Moves the running exe aside and the new one into its place, putting the old one back if that fails.</summary>
        static void Replace(string exe, string download)
        {
            string old = exe + ".old";
            if (File.Exists(old) && !TryDelete(old))
            {
                old = exe + "." + DateTime.UtcNow.Ticks + ".old"; // the last update's is still in use
            }
            File.Move(exe, old);
            try
            {
                File.Move(download, exe);
            }
            catch
            {
                File.Move(old, exe);
                throw;
            }
        }

        static string Describe(Exception ex)
        {
            if (ex is UpdateException) return ex.Message;
            if (ex is UnauthorizedAccessException)
            {
                return "RomCon isn't allowed to change its own folder (" + Path.GetDirectoryName(Application.ExecutablePath) + ").";
            }
            if (ex is WebException web)
            {
                if (web.Response is HttpWebResponse http)
                {
                    if (http.StatusCode == HttpStatusCode.NotFound) return "There are no releases yet.";
                    if ((int)http.StatusCode == 403 || (int)http.StatusCode == 429) return "GitHub is busy. Try again later.";
                    return "GitHub answered " + (int)http.StatusCode + ".";
                }
                if (web.Status == WebExceptionStatus.NameResolutionFailure || web.Status == WebExceptionStatus.ConnectFailure) return "No internet connection.";
                if (web.Status == WebExceptionStatus.Timeout) return "GitHub didn't answer.";
            }
            return ex.Message;
        }
    }
}
