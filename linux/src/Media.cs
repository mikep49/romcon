using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;
using Tmds.DBus.Protocol;

namespace RomCon
{
    /// <summary>
    /// Watches what the desktop says is playing: every player that offers MPRIS on D-Bus, which is what GNOME's and KDE's
    /// own media controls show (browsers, Spotify, VLC and the rest). Also reads the master volume, and carries out a phone's
    /// media commands. It only runs while a phone is showing media controls. Players announce their changes on D-Bus and
    /// the sound server announces volume changes, and only then does the watcher look again.
    /// </summary>
    sealed partial class MediaWatcher
    {
        const string Prefix = "org.mpris.MediaPlayer2.";
        const string ObjectPath = "/org/mpris/MediaPlayer2";
        const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
        const int VolumeMaxAgeMs = IdleCheckMs; // read again on the safety-net look, in case a change went unheard
        const int VolumeRetryMs = 5000;         // after a read that failed

        // Only the polling thread uses what follows.
        string player;             // the D-Bus name of the player the last snapshot described
        string trackId;
        string artSource;
        HttpClient http;
        Listener events;
        bool volumeKnown;          // the last read of the volume, kept while the sound server says nothing changed
        int volumeLevel;
        bool volumeMuted;
        long volumeReadAt = long.MinValue / 2;

        void Run()
        {
            events = new Listener(Kick);
            volumeReadAt = long.MinValue / 2;
            while (true)
            {
                lock (gate)
                {
                    if (watchers <= 0)
                    {
                        events.Dispose();
                        events = null;
                        thread = null;
                        current = MediaSnapshot.None;
                        return;
                    }
                }

                // Before reading, so a change made from here on wakes the watcher.
                if (!unsupported) events.Maintain(clock.ElapsedMilliseconds);

                while (orders.TryDequeue(out Order order))
                {
                    try { Carry(order.Command, order.Value); }
                    catch (Exception) { }
                    // Don't wait for the sound server's word that the volume moved.
                    if (order.Command == Proto.MediaSetVolume || order.Command == Proto.MediaAdjustVolume) volumeReadAt = long.MinValue / 2;
                }

                MediaSnapshot next = Poll();
                if (!current.SameAs(next))
                {
                    current = next;
                    Changed?.Invoke();
                }
                if (wake.WaitOne(NextCheckMs(unsupported || events.Complete)) && orders.IsEmpty)
                {
                    // Let the rest of a burst of changes arrive, then look once. What woke us is all looked at
                    // from the top of the loop, so nothing is lost by clearing the signal.
                    Thread.Sleep(SettleMs);
                    wake.Reset();
                }
            }
        }

        /// <summary>How long to wait for a change before looking again anyway.</summary>
        int NextCheckMs(bool listening)
        {
            long now = clock.ElapsedMilliseconds;
            long wait = listening ? IdleCheckMs : PollMs;
            if (now < Interlocked.Read(ref fastUntil)) wait = Math.Min(wait, FastPollMs);
            if (artKey != null && now <= artUntil) wait = Math.Min(wait, ArtCheckMs);
            if (current.State != Proto.MediaNone && !volumeKnown && SystemVolume.Available) wait = Math.Min(wait, VolumeRetryMs);
            // Something paused leaves the phone after a while, though nothing changes then.
            if (current.State == Proto.MediaPaused) wait = Math.Min(wait, Math.Max(FastPollMs, lastPlayingAt + PausedKeepMs + 1 - now));
            return (int)wait;
        }

        /// <summary>
        /// Wakes the watcher when a player announces a change on D-Bus, when a player comes or goes, and when the sound
        /// server says the volume or the default output changed (through <c>pactl subscribe</c>, which PulseAudio and
        /// PipeWire both answer). Whatever can't be listened to is looked at every second instead, as before.
        /// </summary>
        sealed class Listener : IDisposable
        {
            const int RetryMs = 30 * 1000;

            readonly Action changed;
            readonly List<IDisposable> subscriptions = new List<IDisposable>();
            volatile bool busLost;
            long busRetryAt;
            Process volume;
            volatile bool volumeLost;
            long volumeRetryAt;
            int volumeChanged = 1;

            public Listener(Action changed)
            {
                this.changed = changed;
            }

            bool Players => subscriptions.Count > 0 && !busLost;
            bool Volume => volume != null && !volumeLost;

            /// <summary>True while every change will be heard of.</summary>
            public bool Complete => Players && (Volume || !SystemVolume.Available);

            /// <summary>
            /// True if the volume may have changed since this was last asked: the sound server said so, or wasn't being
            /// listened to.
            /// </summary>
            public bool TakeVolumeChange()
            {
                bool changed = Interlocked.Exchange(ref volumeChanged, 0) != 0;
                return changed || !Volume;
            }

            /// <summary>Starts listening to whatever isn't yet, trying again now and then. Called on the watcher's thread.</summary>
            public void Maintain(long now)
            {
                if (!Players && now >= busRetryAt)
                {
                    busRetryAt = now + RetryMs;
                    Unsubscribe();
                    busLost = false;
                    try
                    {
                        // A player's state, track, length or abilities.
                        Subscribe(new MatchRule
                        {
                            Type = MessageType.Signal,
                            Interface = "org.freedesktop.DBus.Properties",
                            Member = "PropertiesChanged",
                            Path = ObjectPath,
                            Arg0 = PlayerInterface,
                        }, (m, s) => true);
                        // A jump in position, which players don't announce as a property change.
                        Subscribe(new MatchRule { Type = MessageType.Signal, Interface = PlayerInterface, Member = "Seeked", Path = ObjectPath }, (m, s) => true);
                        // A player that opens or closes. This library spells Arg0Namespace in a way dbus-daemon refuses, so
                        // this hears every program that comes and goes on the bus, and picks out the players itself.
                        Subscribe(new MatchRule
                        {
                            Type = MessageType.Signal,
                            Sender = "org.freedesktop.DBus",
                            Interface = "org.freedesktop.DBus",
                            Member = "NameOwnerChanged",
                        }, (m, s) => m.GetBodyReader().ReadString().StartsWith(Prefix, StringComparison.Ordinal));
                    }
                    catch (Exception)
                    {
                        Unsubscribe();
                    }
                }
                if (!Volume && SystemVolume.Available && now >= volumeRetryAt)
                {
                    volumeRetryAt = now + RetryMs;
                    StopVolume();
                    StartVolume();
                }
            }

            /// <summary>Wakes the watcher for each signal that <paramref name="matters"/> says is about a player.</summary>
            void Subscribe(MatchRule rule, MessageValueReader<bool> matters)
            {
                var task = Bus.Session.SubscribeAsync(rule, matters, relevant =>
                {
                    if (relevant) changed();
                }, () =>
                {
                    busLost = true;
                    changed();
                });
                if (!task.Wait(3000))
                {
                    task.ContinueWith(t => t.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
                    throw new TimeoutException("No answer on D-Bus.");
                }
                subscriptions.Add(task.Result);
            }

            void Unsubscribe()
            {
                foreach (var s in subscriptions)
                {
                    try { s.Dispose(); } catch (Exception) { }
                }
                subscriptions.Clear();
            }

            void StartVolume()
            {
                string pactl = Shell.Which("pactl");
                if (pactl == null) return;
                try
                {
                    var info = new ProcessStartInfo(pactl)
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        RedirectStandardInput = true,
                    };
                    info.ArgumentList.Add("subscribe");
                    info.Environment["LC_ALL"] = "C"; // its lines are translated otherwise
                    var p = new Process { StartInfo = info };
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data == null)
                        {
                            // It ended: the sound server went away or restarted. (Or RomCon stopped it.)
                            if (volume != p) return;
                            volumeLost = true;
                            Interlocked.Exchange(ref volumeChanged, 1);
                            changed();
                        }
                        // "Event 'change' on sink #47"; a new default output is a change on the server.
                        else if (e.Data.Contains(" on sink #") || e.Data.Contains(" on server"))
                        {
                            Interlocked.Exchange(ref volumeChanged, 1);
                            changed();
                        }
                    };
                    p.ErrorDataReceived += (s, e) => { };
                    volumeLost = false;
                    // Whatever changed while nobody listened.
                    Interlocked.Exchange(ref volumeChanged, 1);
                    p.Start();
                    volume = p;
                    p.StandardInput.Close();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                }
                catch (Exception)
                {
                    StopVolume();
                }
            }

            void StopVolume()
            {
                if (volume == null) return;
                try { volume.Kill(); } catch (Exception) { }
                volume.Dispose();
                volume = null;
            }

            public void Dispose()
            {
                Unsubscribe();
                StopVolume();
            }
        }

        MediaSnapshot Poll()
        {
            long now = clock.ElapsedMilliseconds;
            MediaSnapshot snapshot = null;
            if (!unsupported)
            {
                try
                {
                    snapshot = ReadPlayers(now);
                }
                catch (InvalidOperationException)
                {
                    unsupported = true;
                    Log.Info("There's no D-Bus session, so RomCon can't tell what's playing and phones won't show media controls.");
                }
                catch (Exception)
                {
                    // Usually a player that closed mid-read. Start afresh at the next look.
                    player = null;
                }
            }
            if (snapshot == null)
            {
                artKey = null;
                return MediaSnapshot.None;
            }

            ReadVolume(now);
            if (volumeKnown)
            {
                snapshot.Can |= Proto.CanVolume;
                snapshot.Volume = volumeLevel;
                snapshot.Muted = volumeMuted;
            }
            return snapshot;
        }

        /// <summary>
        /// Reading the volume starts a program or two, so it's read again only when the sound server says it changed,
        /// or every time while the sound server isn't being listened to.
        /// </summary>
        void ReadVolume(long now)
        {
            // Taken before reading, so a change that comes in during the read is read next time.
            bool changed = events == null || events.TakeVolumeChange();
            if (!changed && now - volumeReadAt < VolumeMaxAgeMs) return;
            volumeKnown = SystemVolume.TryGet(out volumeLevel, out volumeMuted);
            volumeReadAt = volumeKnown ? now : now - VolumeMaxAgeMs + VolumeRetryMs;
        }

        /// <summary>Null when nothing is playing, or was until a few minutes ago.</summary>
        MediaSnapshot ReadPlayers(long now)
        {
            bool was = wasPlaying;
            wasPlaying = false;
            var players = new List<(string Name, Dictionary<string, VariantValue> Props)>();
            foreach (string name in Bus.Session.ListNames())
            {
                if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                // playerctld repeats another player, and KDE Connect's players are the phone's own media.
                if (name == Prefix + "playerctld" || name.StartsWith(Prefix + "kdeconnect", StringComparison.Ordinal)) continue;
                try
                {
                    players.Add((name, Bus.Session.GetAll(name, ObjectPath, PlayerInterface, 1500)));
                }
                catch (Exception)
                {
                }
            }

            // Stay with the player shown last while it plays; otherwise prefer whichever is playing.
            var chosen = players.FirstOrDefault(p => p.Name == player);
            if (chosen.Name == null || Status(chosen.Props) != "Playing")
            {
                var playing = players.FirstOrDefault(p => Status(p.Props) == "Playing");
                if (playing.Name != null) chosen = playing;
            }
            if (chosen.Name == null && players.Count > 0) chosen = players[0];
            player = chosen.Name;
            if (chosen.Name == null) return null;

            var props = chosen.Props;
            byte state;
            switch (Status(props))
            {
                case "Playing": state = Proto.MediaPlaying; break;
                case "Paused":
                case "Stopped": state = Proto.MediaPaused; break;
                default: return null;
            }
            string app = chosen.Name;
            if (!WorthShowing(was, state, app, now)) return null;

            var meta = Dict(props, "Metadata");
            var snapshot = new MediaSnapshot { State = state, TakenAtMs = now };
            if (Bool(props, "CanControl", true))
            {
                if (Bool(props, "CanPlay")) snapshot.Can |= Proto.CanPlay;
                if (Bool(props, "CanPause")) snapshot.Can |= Proto.CanPause;
                if (Bool(props, "CanGoNext")) snapshot.Can |= Proto.CanNext;
                if (Bool(props, "CanGoPrevious")) snapshot.Can |= Proto.CanPrevious;
            }

            double rate = Double(props, "Rate", 1.0);
            if (rate < 0.1 || rate > 16) rate = 1.0;
            snapshot.RatePercent = (int)Math.Round(rate * 100);

            long length = Long(meta, "mpris:length");
            trackId = String(meta, "mpris:trackid");
            if (length > 0)
            {
                snapshot.DurationMs = length / 1000;
                snapshot.PositionMs = Math.Max(0, Math.Min(length, Long(props, "Position"))) / 1000;
                if (Bool(props, "CanSeek") && Bool(props, "CanControl", true)) snapshot.Can |= Proto.CanSeek;
            }

            snapshot.Title = Clip(String(meta, "xesam:title"));
            snapshot.Artist = Clip(Strings(meta, "xesam:artist"));
            if (snapshot.Artist.Length == 0) snapshot.Artist = Clip(Strings(meta, "xesam:albumArtist"));

            string key = app + "\n" + snapshot.Title + "\n" + snapshot.Artist;
            if (key != artKey)
            {
                artKey = key;
                artUntil = now + ArtRetryMs;
            }
            if (now <= artUntil) RefreshArt(key, String(meta, "mpris:artUrl"));
            snapshot.ArtId = art.Id;
            snapshot.Art = art.Jpeg;
            return snapshot;
        }

        static string Status(Dictionary<string, VariantValue> props) => String(props, "PlaybackStatus");

        void RefreshArt(string track, string url)
        {
            // The same picture as before, which the track before may have had too.
            if (url == artSource && art.Jpeg != null) return;
            byte[] raw;
            try
            {
                raw = LoadArt(url);
            }
            catch (Exception)
            {
                artSource = null;
                art.Failed(track); // the next poll tries again
                return;
            }
            artSource = url;
            art.Set(track, raw, ToJpeg);
        }

        byte[] LoadArt(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                string path = new Uri(url).LocalPath;
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > ArtMaxSourceBytes) return null;
                return File.ReadAllBytes(path);
            }
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = ArtMaxSourceBytes };
                return http.GetByteArrayAsync(url).GetAwaiter().GetResult();
            }
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = url.IndexOf(',');
                if (comma < 0 || !url.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
                return Convert.FromBase64String(url.Substring(comma + 1));
            }
            return null;
        }

        /// <summary>Shrinks artwork to something that crosses the network in a few frames.</summary>
        static byte[] ToJpeg(byte[] raw)
        {
            try
            {
                using (var source = SKBitmap.Decode(raw))
                {
                    if (source == null) return null;
                    double scale = Math.Min(1.0, (double)ArtMaxSide / Math.Max(source.Width, source.Height));
                    int width = Math.Max(1, (int)Math.Round(source.Width * scale));
                    int height = Math.Max(1, (int)Math.Round(source.Height * scale));
                    using (var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul)))
                    using (var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
                    {
                        surface.Canvas.Clear(SKColors.Black);
                        surface.Canvas.DrawBitmap(source, new SKRect(0, 0, width, height), paint);
                        using (var image = surface.Snapshot())
                        using (var data = image.Encode(SKEncodedImageFormat.Jpeg, 82))
                        {
                            if (data == null || data.Size > Proto.MaxArtBytes) return null;
                            return data.ToArray();
                        }
                    }
                }
            }
            catch (Exception)
            {
                return null; // a picture Skia can't read
            }
        }

        void Carry(byte command, int value)
        {
            switch (command)
            {
                case Proto.MediaSetVolume:
                    SystemVolume.Set(value);
                    return;
                case Proto.MediaAdjustVolume:
                    SystemVolume.Adjust(value);
                    return;
            }

            string target = player;
            if (target == null) return;
            switch (command)
            {
                case Proto.MediaPlay:
                    Call(target, "Play");
                    break;
                case Proto.MediaPause:
                    Call(target, "Pause");
                    break;
                case Proto.MediaNext:
                    Call(target, "Next");
                    break;
                case Proto.MediaPrevious:
                    Call(target, "Previous");
                    break;
                case Proto.MediaSeekTo:
                    long wanted = Math.Max(0, (long)value) * 1000;
                    if (!string.IsNullOrEmpty(trackId) && trackId != "/org/mpris/MediaPlayer2/TrackList/NoTrack")
                    {
                        string track = trackId;
                        Bus.Session.CallAsync(target, ObjectPath, PlayerInterface, "SetPosition", "ox",
                            (ref MessageWriter w) => { w.WriteObjectPath(track); w.WriteInt64(wanted); });
                    }
                    else
                    {
                        // Players without track ids only seek by an offset, so it needs to know where the player is now:
                        // the last look may have been a while ago.
                        long position;
                        try
                        {
                            position = Number(Bus.Session.Get(target, ObjectPath, PlayerInterface, "Position", 1000));
                        }
                        catch (Exception)
                        {
                            position = current.PositionAt(clock.ElapsedMilliseconds) * 1000;
                        }
                        long offset = wanted - position;
                        Bus.Session.CallAsync(target, ObjectPath, PlayerInterface, "Seek", "x", (ref MessageWriter w) => w.WriteInt64(offset));
                    }
                    break;
            }
        }

        static void Call(string target, string method)
        {
            // Started and left to finish by itself; the result shows up when the player announces it.
            Bus.Session.CallAsync(target, ObjectPath, PlayerInterface, method);
        }

        static VariantValue? Value(Dictionary<string, VariantValue> d, string key)
        {
            if (d == null || !d.TryGetValue(key, out VariantValue v)) return null;
            return Bus.Unwrap(v);
        }

        static string String(Dictionary<string, VariantValue> d, string key)
        {
            var v = Value(d, key);
            if (v == null) return "";
            switch (v.Value.Type)
            {
                case VariantValueType.String: return v.Value.GetString();
                case VariantValueType.ObjectPath: return v.Value.GetObjectPathAsString();
                default: return "";
            }
        }

        /// <summary>A string, or a list of them (as artists are) joined with commas.</summary>
        static string Strings(Dictionary<string, VariantValue> d, string key)
        {
            var v = Value(d, key);
            if (v == null) return "";
            if (v.Value.Type == VariantValueType.String) return v.Value.GetString();
            if (v.Value.Type == VariantValueType.Array && v.Value.ItemType == VariantValueType.String) return string.Join(", ", v.Value.GetArray<string>());
            return "";
        }

        static bool Bool(Dictionary<string, VariantValue> d, string key, bool fallback = false)
        {
            var v = Value(d, key);
            return v != null && v.Value.Type == VariantValueType.Bool ? v.Value.GetBool() : fallback;
        }

        static double Double(Dictionary<string, VariantValue> d, string key, double fallback)
        {
            var v = Value(d, key);
            return v != null && v.Value.Type == VariantValueType.Double ? v.Value.GetDouble() : fallback;
        }

        /// <summary>Lengths and positions are meant to be 64-bit microseconds, but some players send other number types.</summary>
        static long Long(Dictionary<string, VariantValue> d, string key)
        {
            var v = Value(d, key);
            return v == null ? 0 : Number(v.Value);
        }

        static long Number(VariantValue v)
        {
            v = Bus.Unwrap(v);
            switch (v.Type)
            {
                case VariantValueType.Int64: return v.GetInt64();
                case VariantValueType.UInt64: return (long)Math.Min(v.GetUInt64(), long.MaxValue);
                case VariantValueType.Int32: return v.GetInt32();
                case VariantValueType.UInt32: return v.GetUInt32();
                case VariantValueType.Double: return (long)v.GetDouble();
                default: return 0;
            }
        }

        static Dictionary<string, VariantValue> Dict(Dictionary<string, VariantValue> d, string key)
        {
            var v = Value(d, key);
            if (v == null || v.Value.Type != VariantValueType.Dictionary) return new Dictionary<string, VariantValue>();
            return v.Value.GetDictionary<string, VariantValue>();
        }

        static string Clip(string s)
        {
            s = (s ?? "").Trim();
            return s.Length > MaxTitleChars ? s.Substring(0, MaxTitleChars) : s;
        }
    }

    /// <summary>
    /// The PC's master volume: the default output of PipeWire (through wpctl) or PulseAudio (through pactl), whichever the
    /// system has.
    /// </summary>
    static class SystemVolume
    {
        static readonly Regex Percent = new Regex(@"(\d+)%", RegexOptions.Compiled);

        /// <summary>The programs this system has for it, the one that answered last first.</summary>
        static string[] tools;

        static string[] Tools => tools ??= new[] { "wpctl", "pactl" }.Where(t => Shell.Which(t) != null).ToArray();

        /// <summary>Whether there's a tool to read the volume with.</summary>
        public static bool Available => Tools.Length > 0;

        /// <summary>The volume as phones show it, 0 to 100. False when there's no sound server or output to ask.</summary>
        public static bool TryGet(out int volume, out bool muted)
        {
            bool found = Read(out volume, out muted) != null;
            volume = Math.Min(volume, 100);
            return found;
        }

        /// <summary>
        /// Reads the volume, which Linux lets go over 100, and returns the tool that knew it, or null. One that fails is asked
        /// again next time: it may only have been the sound server restarting.
        /// </summary>
        static string Read(out int volume, out bool muted)
        {
            volume = 0;
            muted = false;
            foreach (string tool in Tools)
            {
                bool ok;
                if (tool == "wpctl")
                {
                    ok = Shell.Run("wpctl", new[] { "get-volume", "@DEFAULT_AUDIO_SINK@" }, 2000, out string output) == 0 &&
                         ParseWpctl(output, out volume, out muted);
                }
                else
                {
                    ok = Shell.Run("pactl", new[] { "get-sink-volume", "@DEFAULT_SINK@" }, 2000, out string output) == 0 && ParsePactl(output, out volume);
                    if (ok) muted = Shell.Run("pactl", new[] { "get-sink-mute", "@DEFAULT_SINK@" }, 2000, out string mute) == 0 && mute.Contains("yes");
                }
                if (!ok) continue;
                // wpctl may be there without PipeWire running, on a PulseAudio system. Don't start with it every time then.
                if (tool != Tools[0]) tools = new[] { tool }.Concat(Tools.Where(t => t != tool)).ToArray();
                return tool;
            }
            return null;
        }

        /// <summary>"Volume: 0.40" or "Volume: 0.40 [MUTED]"</summary>
        internal static bool ParseWpctl(string output, out int volume, out bool muted)
        {
            volume = 0;
            muted = output.Contains("[MUTED]");
            string[] parts = output.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0] != "Volume:") return false;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double level) || !(level >= 0 && level < 100)) return false;
            volume = (int)Math.Round(level * 100);
            return true;
        }

        /// <summary>"Volume: front-left: 26214 /  40% / -23.88 dB, ..."</summary>
        internal static bool ParsePactl(string output, out int volume)
        {
            volume = 0;
            var match = Percent.Match(output);
            return match.Success && int.TryParse(match.Groups[1].Value, out volume);
        }

        public static void Set(int volume)
        {
            string tool = Read(out _, out bool muted);
            if (tool != null) Apply(tool, Math.Max(0, Math.Min(100, volume)), muted);
        }

        static void Apply(string tool, int volume, bool muted)
        {
            if (tool == "wpctl")
            {
                Shell.Run("wpctl", new[] { "set-volume", "@DEFAULT_AUDIO_SINK@", volume + "%" }, 2000, out _);
                if (volume > 0 && muted) Shell.Run("wpctl", new[] { "set-mute", "@DEFAULT_AUDIO_SINK@", "0" }, 2000, out _);
            }
            else
            {
                Shell.Run("pactl", new[] { "set-sink-volume", "@DEFAULT_SINK@", volume + "%" }, 2000, out _);
                if (volume > 0 && muted) Shell.Run("pactl", new[] { "set-sink-mute", "@DEFAULT_SINK@", "0" }, 2000, out _);
            }
            ShowOsd(volume);
        }

        /// <summary>
        /// Moves the volume by <paramref name="delta"/> percent. The phone's volume keys send 2 at a time; the desktops' own
        /// volume keys move 5, so RomCon sets the volume itself instead of pressing them.
        /// </summary>
        public static void Adjust(int delta)
        {
            if (delta == 0) return;
            string tool = Read(out int volume, out bool muted);
            // A muted PC shows as 0 on the phone, as on a phone's own volume keys, so turning it down leaves it muted.
            if (tool == null || (muted && delta < 0)) return;
            Apply(tool, Moved(muted ? 0 : volume, delta), muted);
        }

        /// <summary>The volume moved by delta. The phone only turns it up as far as 100, but doesn't pull down one that's already over.</summary>
        internal static int Moved(int volume, int delta)
        {
            return Math.Max(0, Math.Min(Math.Max(100, volume), volume + delta));
        }

        /// <summary>KDE Plasma shows its volume bar for whoever asks; GNOME only for its own keys.</summary>
        static void ShowOsd(int volume)
        {
            if (Desktop.Kind != DesktopKind.Kde) return;
            Bus.Session.CallAsync("org.kde.plasmashell", "/org/kde/osdService", "org.kde.osdService", "volumeChanged", "i",
                (ref MessageWriter w) => w.WriteInt32(volume));
        }
    }
}
