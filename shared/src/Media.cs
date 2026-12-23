using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;

namespace RomCon
{
    /// <summary>What a phone needs to show media controls: what's playing, how far in, and the PC's volume.</summary>
    sealed class MediaSnapshot
    {
        public static readonly MediaSnapshot None = new MediaSnapshot();

        public byte State = Proto.MediaNone;
        public int Can;
        public int Volume;
        public bool Muted;
        public long PositionMs, DurationMs; // a duration of 0 means unknown, as for a live stream
        public int RatePercent = 100;
        public string Title = "", Artist = "";
        public uint ArtId;   // 0 for no artwork; otherwise it changes whenever the picture does
        public byte[] Art;   // JPEG
        public long TakenAtMs;

        /// <summary>Where playback has got to by <paramref name="nowMs"/> on the watcher's clock.</summary>
        public long PositionAt(long nowMs)
        {
            if (State != Proto.MediaPlaying || DurationMs <= 0) return PositionMs;
            long position = PositionMs + (nowMs - TakenAtMs) * RatePercent / 100;
            return Math.Max(0, Math.Min(DurationMs, position));
        }

        /// <summary>True if a phone showing this needs no update to show <paramref name="next"/>.</summary>
        public bool SameAs(MediaSnapshot next)
        {
            if (State != next.State || Can != next.Can || Volume != next.Volume || Muted != next.Muted) return false;
            if (DurationMs != next.DurationMs || RatePercent != next.RatePercent || ArtId != next.ArtId) return false;
            if (Title != next.Title || Artist != next.Artist) return false;
            // A phone moves the position along by itself, so only a jump matters.
            long drift = PositionAt(next.TakenAtMs) - next.PositionMs;
            return Math.Abs(drift) < (State == Proto.MediaPlaying ? 1500 : 500);
        }
    }

    /// <summary>
    /// Watches what the PC is playing and its master volume, and carries out a phone's media commands. It only runs while a
    /// phone is showing media controls. The PC says when a player or the volume changes, and only then does the watcher look
    /// again. This is what the Windows and Linux apps share; how each asks its system is in its own Media.cs.
    /// </summary>
    sealed partial class MediaWatcher
    {
        const int PollMs = 1000;             // only while something won't say when it changes
        const int IdleCheckMs = 30 * 1000;   // a safety net, for a player that doesn't announce its changes
        const int SettleMs = 100;            // changes come in bursts: a new track brings a title, a picture and a length
        const int FastPollMs = 200;          // just after a command, so the phone sees the result quickly
        const int FastForMs = 1500;
        const int PausedKeepMs = 10 * 60 * 1000;
        const int ArtRetryMs = 6000;         // players often set the picture a moment after the title
        const int ArtCheckMs = 1000;
        const int ArtMaxSide = 480;
        const int ArtMaxSourceBytes = 8 * 1024 * 1024;
        const int MaxTitleChars = 300;

        struct Order
        {
            public byte Command;
            public int Value;
        }

        readonly bool dryRun;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly ConcurrentQueue<Order> orders = new ConcurrentQueue<Order>();
        Thread thread;
        int watchers;
        long fastUntil;
        volatile MediaSnapshot current = MediaSnapshot.None;

        // Only the polling thread uses what follows.
        bool unsupported;
        string lastPlayingApp;
        long lastPlayingAt = long.MinValue / 2;
        bool wasPlaying;
        string artKey;
        long artUntil;
        readonly Artwork art = new Artwork();

        /// <summary>Raised on the polling thread when <see cref="Current"/> changes.</summary>
        public event Action Changed;

        public MediaWatcher(bool dryRun)
        {
            this.dryRun = dryRun;
        }

        public MediaSnapshot Current => current;

        public long NowMs => clock.ElapsedMilliseconds;

        public void AddWatcher()
        {
            lock (gate)
            {
                watchers++;
                if (thread != null) return;
                // Background work that mustn't compete with the user's programs. On Windows RomCon itself runs above normal.
                thread = new Thread(Run) { IsBackground = true, Name = "media", Priority = ThreadPriority.BelowNormal };
                thread.Start();
            }
        }

        public void RemoveWatcher()
        {
            lock (gate) watchers--;
            wake.Set();
        }

        /// <summary>Look again now instead of waiting to hear of a change.</summary>
        public void Kick()
        {
            wake.Set();
        }

        public void Command(byte command, int value)
        {
            if (dryRun)
            {
                Log.Info("[dry-run] media " + Describe(command, value));
                return;
            }
            orders.Enqueue(new Order { Command = command, Value = value });
            Interlocked.Exchange(ref fastUntil, clock.ElapsedMilliseconds + FastForMs);
            wake.Set();
        }

        static string Describe(byte command, int value)
        {
            switch (command)
            {
                case Proto.MediaPlay: return "play";
                case Proto.MediaPause: return "pause";
                case Proto.MediaNext: return "next";
                case Proto.MediaPrevious: return "previous";
                case Proto.MediaSeekTo: return "seek to " + value / 1000 + " s";
                case Proto.MediaSetVolume: return "volume to " + value;
                case Proto.MediaAdjustVolume: return "volume " + (value >= 0 ? "+" : "") + value;
                default: return "command " + command;
            }
        }

        /// <summary>
        /// Whether a player is worth a place on the phone's lock screen: it's playing, or was until a few minutes ago.
        /// <paramref name="was"/> is whether anything was playing at the last look.
        /// </summary>
        bool WorthShowing(bool was, byte state, string app, long now)
        {
            // Nothing is read while a track plays on with no change, so if it was playing at the last look, it
            // played until just now.
            bool played = was && app == lastPlayingApp;
            wasPlaying = state == Proto.MediaPlaying;
            if (wasPlaying || played)
            {
                lastPlayingApp = app;
                lastPlayingAt = now;
                return true;
            }
            return app == lastPlayingApp && now - lastPlayingAt <= PausedKeepMs;
        }
    }

    /// <summary>The picture phones show, which belongs to one track: if the next one's can't be read, there is none.</summary>
    sealed class Artwork
    {
        string hash = "", track;
        uint counter;

        public uint Id { get; private set; } // 0 for no picture; otherwise it changes whenever the picture does
        public byte[] Jpeg { get; private set; }

        /// <summary>The picture a track came with, as the player gave it; null if it has none.</summary>
        public void Set(string track, byte[] raw, Func<byte[], byte[]> toJpeg)
        {
            this.track = track;
            string next = "";
            if (raw != null)
            {
                using (var sha = SHA1.Create()) next = Convert.ToBase64String(sha.ComputeHash(raw));
            }
            if (next == hash) return;
            hash = next;
            Jpeg = raw == null ? null : toJpeg(raw);
            Id = Jpeg == null ? 0 : ++counter;
        }

        /// <summary>A track's picture couldn't be read. One it already has stays, but one from another track goes.</summary>
        public void Failed(string track)
        {
            if (track != this.track) Set(track, null, null);
        }
    }
}
