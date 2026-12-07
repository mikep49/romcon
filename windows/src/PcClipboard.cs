using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace RomCon
{
    /// <summary>
    /// The PC's clipboard, for phones to put text on and copy it from. Windows only lets STA threads at the clipboard, so each
    /// call runs on a short-lived one of its own, and the caller waits for it. With dryRun the real clipboard is left alone:
    /// a stand-in holds the text, so a test can still read back what it put there.
    /// </summary>
    sealed class PcClipboard
    {
        // Windows tries for a second when another program has the clipboard open; give up a while after that.
        const int TimeoutMs = 3000;

        readonly bool dryRun;
        readonly object fakeLock = new object();
        string fake = "Text on the dry-run PC's clipboard";

        public PcClipboard(bool dryRun)
        {
            this.dryRun = dryRun;
        }

        /// <summary>Puts text on the clipboard; an empty text clears it. Returns Proto.ClipOk or why not.</summary>
        public byte Set(string text)
        {
            if (Encoding.UTF8.GetByteCount(text) > Proto.MaxClipboardBytes) return Proto.ClipTooLarge;
            if (dryRun)
            {
                Log.Info("[dry-run] clipboard set to \"" + Shorten(text) + "\"");
                lock (fakeLock) fake = text;
                return Proto.ClipOk;
            }
            // Phones send \n line ends. Windows programs expect \r\n, and some older ones show nothing else as a line break.
            string windows = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            return OnSta(() =>
            {
                if (windows.Length == 0) Clipboard.Clear();
                else Clipboard.SetText(windows, TextDataFormat.UnicodeText); // copies, so the text outlives this thread
                return Proto.ClipOk;
            });
        }

        /// <summary>The text on the clipboard, with \n line ends. Returns Proto.ClipOk with the text, or why there's none.</summary>
        public byte Get(out string text)
        {
            text = null;
            string found = null;
            byte result;
            if (dryRun)
            {
                lock (fakeLock) found = fake;
                result = Proto.ClipOk;
                Log.Info("[dry-run] clipboard read");
            }
            else
            {
                result = OnSta(() =>
                {
                    if (!Clipboard.ContainsText(TextDataFormat.UnicodeText)) return Proto.ClipNoText;
                    found = Clipboard.GetText(TextDataFormat.UnicodeText);
                    return Proto.ClipOk;
                });
            }
            if (result != Proto.ClipOk) return result;
            if (string.IsNullOrEmpty(found)) return Proto.ClipNoText;
            found = found.Replace("\r\n", "\n");
            if (Encoding.UTF8.GetByteCount(found) > Proto.MaxClipboardBytes) return Proto.ClipTooLarge;
            text = found;
            return Proto.ClipOk;
        }

        static byte OnSta(Func<byte> work)
        {
            byte result = Proto.ClipFailed;
            var thread = new Thread(() =>
            {
                try
                {
                    result = work();
                }
                catch (ExternalException ex)
                {
                    // Another program kept the clipboard open the whole time Windows kept trying.
                    Log.Info("Couldn't open the clipboard: " + ex.Message);
                }
                catch (Exception ex)
                {
                    Log.Info("Clipboard failed: " + ex.Message);
                }
            }) { IsBackground = true, Name = "clipboard" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return thread.Join(TimeoutMs) ? result : Proto.ClipFailed;
        }

        static string Shorten(string text)
        {
            string line = text.Replace("\r", "\\r").Replace("\n", "\\n");
            return line.Length <= 80 ? line : line.Substring(0, 80) + "… (" + text.Length + " characters)";
        }
    }
}
