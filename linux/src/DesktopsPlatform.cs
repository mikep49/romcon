using System;

namespace RomCon
{
    /// <summary>
    /// The desktop's workspaces, which the phone shows as virtual desktops 1, 2, 3. Window managers publish them on the X
    /// root window as EWMH describes, and GNOME and KDE do that on Xwayland's in a Wayland session too. Switching asks the
    /// window manager the same way, and falls back to the desktop's own shortcut, one workspace at a time, if that doesn't
    /// take. Watched only while a phone is connected.
    /// </summary>
    sealed partial class VirtualDesktops
    {
        /// <summary>Moves towards <paramref name="want"/>. False once there, or if it can't get any closer.</summary>
        bool Step(int want)
        {
            DesktopState now = Read();
            if (want < 0 || want >= now.Count || want == now.Current) return false;
            XDisplay.Shared?.RequestDesktop(want);
            if (WaitForChange(now.Current)) return true;
            // The window manager ignored the request: use its shortcut for the next workspace over.
            int[] keys = StepKeys(want > now.Current);
            if (keys == null) return false;
            injector.PressKeys(keys);
            // Nothing changing means the desktop didn't take it: the lock screen, say, or a dry run.
            return WaitForChange(now.Current);
        }

        static int[] StepKeys(bool right)
        {
            int arrow = right ? 106 : 105; // KEY_RIGHT, KEY_LEFT
            switch (Desktop.Kind)
            {
                case DesktopKind.Gnome:
                case DesktopKind.Budgie:
                    return new[] { Keys.LeftMeta, right ? 109 : 104 }; // Super+Page Down / Page Up
                case DesktopKind.Kde:
                    return new[] { Keys.LeftCtrl, Keys.LeftMeta, arrow };
                case DesktopKind.Cinnamon:
                case DesktopKind.Xfce:
                case DesktopKind.Mate:
                    return new[] { Keys.LeftCtrl, Keys.LeftAlt, arrow };
                default:
                    return null;
            }
        }

        static DesktopState Read()
        {
            var x = XDisplay.Shared;
            if (x == null) return DesktopState.Single;
            try
            {
                long count = x.RootCardinal("_NET_NUMBER_OF_DESKTOPS");
                if (count < 1) return DesktopState.Single;
                long current = x.RootCardinal("_NET_CURRENT_DESKTOP");
                int n = (int)Math.Min(count, 255);
                return new DesktopState(n, current >= 0 && current < n ? (int)current : 0);
            }
            catch (Exception)
            {
                return DesktopState.Single;
            }
        }
    }
}
