using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace RomCon
{
    /// <summary>
    /// Windows' virtual desktops, the ones Task View shows as Desktop 1, Desktop 2 and so on. Windows has no public API
    /// to list or switch them, but Explorer keeps the list and the current one in the registry, and switching is
    /// Ctrl+Win+Left and Right, so phones can see them and jump to one. Watched only while a phone is connected.
    /// </summary>
    sealed partial class VirtualDesktops
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
        const ushort VK_LEFT = 0x25, VK_RIGHT = 0x27;

        readonly int sessionId = Process.GetCurrentProcess().SessionId;

        /// <summary>Moves one desktop towards <paramref name="want"/>. False once there, or if it can't get any closer.</summary>
        bool Step(int want)
        {
            DesktopState now = Read();
            if (want < 0 || want >= now.Count || want == now.Current) return false;
            injector.Tap(want > now.Current ? VK_RIGHT : VK_LEFT, Proto.ModCtrl | Proto.ModWin);
            // Nothing changing means Windows didn't take the keys: the lock screen, say, or a dry run.
            return WaitForChange(now.Current);
        }

        DesktopState Read()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Key))
                {
                    // Until a second desktop is added, Windows may not have written the list at all.
                    if (!(key?.GetValue("VirtualDesktopIDs") is byte[] ids) || ids.Length < 16) return DesktopState.Single;
                    int count = Math.Min(ids.Length / 16, 255);
                    // Windows 11 keeps the current desktop beside the list; Windows 10 keeps it per sign-in session.
                    byte[] current = key.GetValue("CurrentVirtualDesktop") as byte[];
                    if (current == null)
                    {
                        using (var session = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\" + sessionId + @"\VirtualDesktops"))
                        {
                            current = session?.GetValue("CurrentVirtualDesktop") as byte[];
                        }
                    }
                    return new DesktopState(count, IndexOf(ids, count, current));
                }
            }
            catch (Exception)
            {
                return DesktopState.Single;
            }
        }

        static int IndexOf(byte[] ids, int count, byte[] id)
        {
            if (id == null || id.Length != 16) return 0;
            for (int i = 0; i < count; i++)
            {
                int j = 0;
                while (j < 16 && ids[i * 16 + j] == id[j]) j++;
                if (j == 16) return i;
            }
            return 0;
        }
    }
}
