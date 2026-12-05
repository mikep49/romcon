using System;
using System.Threading;

namespace RomCon
{
    /// <summary>How many virtual desktops the PC has, and which one is showing (0 is the first).</summary>
    struct DesktopState : IEquatable<DesktopState>
    {
        public static readonly DesktopState Single = new DesktopState(1, 0);

        public readonly int Count;
        public readonly int Current;

        public DesktopState(int count, int current)
        {
            Count = count;
            Current = current;
        }

        public bool Equals(DesktopState other) => Count == other.Count && Current == other.Current;
        public override bool Equals(object obj) => obj is DesktopState d && Equals(d);
        public override int GetHashCode() => Count * 256 + Current;
    }

    /// <summary>
    /// The desktop's workspaces, which the phone shows as virtual desktops 1, 2, 3. Window managers publish them on the X
    /// root window as EWMH describes, and GNOME and KDE do that on Xwayland's in a Wayland session too. Switching asks the
    /// window manager the same way, and falls back to the desktop's own shortcut, one workspace at a time, if that doesn't
    /// take. Watched only while a phone is connected.
    /// </summary>
    sealed class VirtualDesktops
    {
        const int PollMs = 300;
        const int StepWaitMs = 800; // the slide to the next workspace takes about a quarter of a second

        readonly InputInjector injector;
        readonly Timer timer;
        readonly object gate = new object();
        DesktopState last = DesktopState.Single;
        bool watching;
        bool switching;
        int target;

        /// <summary>Raised on a background thread when a workspace is added or removed, or another one is shown.</summary>
        public event Action<DesktopState> Changed;

        public VirtualDesktops(InputInjector injector)
        {
            this.injector = injector;
            timer = new Timer(_ => Poll());
        }

        /// <summary>Watch for changes while true, which is while a phone is connected.</summary>
        public bool Watching
        {
            set
            {
                lock (gate)
                {
                    if (watching == value) return;
                    watching = value;
                    if (value) last = Read();
                    timer.Change(value ? PollMs : Timeout.Infinite, value ? PollMs : Timeout.Infinite);
                }
            }
        }

        /// <summary>The workspaces as they are now.</summary>
        public DesktopState Current => Read();

        /// <summary>
        /// Shows workspace <paramref name="index"/> (0 is the first). Asked again before it gets there, it heads for the new one
        /// instead.
        /// </summary>
        public void SwitchTo(int index)
        {
            lock (gate)
            {
                target = index;
                if (switching) return;
                switching = true;
            }
            ThreadPool.QueueUserWorkItem(_ => RunSwitch());
        }

        void RunSwitch()
        {
            try
            {
                while (true)
                {
                    int want;
                    lock (gate) want = target;
                    if (Step(want)) continue;
                    lock (gate)
                    {
                        if (target != want) continue; // asked for another workspace meanwhile
                        switching = false;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                lock (gate) switching = false;
                Log.Info("Couldn't switch desktops: " + ex.Message);
            }
            // Phones hear where it ended up, once, rather than each workspace on the way. Even if that's where it started:
            // the phone that asked already shows the workspace it wanted.
            Poll(true);
        }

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
            return WaitForChange(now.Current);
        }

        bool WaitForChange(int from)
        {
            // Nothing changing means the desktop didn't take it: the lock screen, say, or a dry run.
            for (int waited = 0; waited < StepWaitMs; waited += 25)
            {
                Thread.Sleep(25);
                if (Read().Current != from) return true;
            }
            return false;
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

        void Poll(bool always = false)
        {
            DesktopState now;
            lock (gate)
            {
                if (!watching || switching) return;
                now = Read();
                if (now.Equals(last) && !always) return;
                last = now;
            }
            Changed?.Invoke(now);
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
