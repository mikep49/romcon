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
    /// The PC's virtual desktops, called workspaces on Linux, which phones can see and jump to. Watched only while a phone is
    /// connected. How to read and switch them is in each app's DesktopsPlatform.cs.
    /// </summary>
    sealed partial class VirtualDesktops
    {
        const int PollMs = 300;
        const int StepWaitMs = 800; // the slide to the next desktop takes about a quarter of a second

        readonly InputInjector injector;
        readonly Timer timer;
        readonly object gate = new object();
        DesktopState last = DesktopState.Single;
        bool watching;
        bool switching;
        int target;

        /// <summary>Raised on a background thread when a desktop is added or removed, or another one is shown.</summary>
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

        /// <summary>The desktops as they are now.</summary>
        public DesktopState Current => Read();

        /// <summary>
        /// Shows desktop <paramref name="index"/> (0 is the first), waiting for each step before the next so none is lost
        /// in the slide. Asked again before it gets there, it heads for the new one instead.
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
                        if (target != want) continue; // asked for another desktop meanwhile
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
            // Phones hear where it ended up, once, rather than each desktop on the way. Even if that's where it started:
            // the phone that asked already shows the desktop it wanted.
            Poll(true);
        }

        /// <summary>False if the desktop showing is still <paramref name="from"/> after a while.</summary>
        bool WaitForChange(int from)
        {
            for (int waited = 0; waited < StepWaitMs; waited += 25)
            {
                Thread.Sleep(25);
                if (Read().Current != from) return true;
            }
            return false;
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
    }
}
