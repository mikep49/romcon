using System;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace RomCon
{
    /// <summary>
    /// The PC's clipboard, for phones to put text on and copy it from. It goes through Avalonia's X11 clipboard, which on
    /// Wayland is Xwayland's, kept in step with the Wayland one by the compositor. RomCon owns the text it puts there for as
    /// long as it runs, as X11 has it. Calls come from a phone's thread and wait for the UI thread to do the work.
    /// With dryRun the real clipboard is left alone: a stand-in holds the text, so a test can still read back what it put there.
    /// </summary>
    sealed class PcClipboard
    {
        const int TimeoutMs = 3000; // a clipboard owner that doesn't answer

        readonly bool dryRun;
        readonly Func<IClipboard> source;
        readonly object fakeLock = new object();
        string fake = "Text on the dry-run PC's clipboard";

        /// <param name="source">The clipboard of one of RomCon's windows, which needn't be showing. Called on the UI thread.</param>
        public PcClipboard(bool dryRun, Func<IClipboard> source)
        {
            this.dryRun = dryRun;
            this.source = source;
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
            return OnUiThread(async clipboard =>
            {
                await clipboard.SetTextAsync(text);
                return Proto.ClipOk;
            });
        }

        /// <summary>The text on the clipboard. Returns Proto.ClipOk with the text, or why there's none.</summary>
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
                result = OnUiThread(async clipboard =>
                {
                    found = await clipboard.TryGetTextAsync();
                    return Proto.ClipOk;
                });
            }
            if (result != Proto.ClipOk) return result;
            if (string.IsNullOrEmpty(found)) return Proto.ClipNoText;
            if (Encoding.UTF8.GetByteCount(found) > Proto.MaxClipboardBytes) return Proto.ClipTooLarge;
            text = found;
            return Proto.ClipOk;
        }

        byte OnUiThread(Func<IClipboard, Task<byte>> work)
        {
            try
            {
                Task<byte> task = Dispatcher.UIThread.InvokeAsync(() =>
                {
                    IClipboard clipboard = source();
                    return clipboard == null ? Task.FromResult(Proto.ClipFailed) : work(clipboard);
                });
                if (task.Wait(TimeoutMs)) return task.Result;
                Log.Info("The clipboard didn't answer.");
            }
            catch (Exception ex)
            {
                Log.Info("Clipboard failed: " + (ex.InnerException ?? ex).Message);
            }
            return Proto.ClipFailed;
        }

        static string Shorten(string text)
        {
            string line = text.Replace("\r", "\\r").Replace("\n", "\\n");
            return line.Length <= 80 ? line : line.Substring(0, 80) + "… (" + text.Length + " characters)";
        }
    }
}
