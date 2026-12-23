using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace RomCon
{
    delegate void BodyWriter(ref MessageWriter writer);

    /// <summary>
    /// A D-Bus connection, which is how a Linux desktop's parts talk to each other: what's playing (MPRIS), notifications,
    /// locking the screen. Calls block for a few seconds at most, so they're made from background threads, never the UI's.
    /// </summary>
    sealed class Bus
    {
        static readonly object gate = new object();
        static Bus session, system;

        readonly string address;
        readonly object connectionGate = new object();
        Connection connection;

        Bus(string address)
        {
            this.address = address;
        }

        public static Bus Session
        {
            get { lock (gate) return session ??= new Bus(SessionAddress(
                Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"), Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), () => Address.Session)); }
        }

        /// <summary>
        /// Where the session's bus is: what the environment says, then systemd's usual place, then <paramref name="ask"/>.
        /// Null if there is none, which fails each call instead of the app. Asking throws on most PCs, since the D-Bus library
        /// looks for a libX11.so that only comes with X11's developer files.
        /// </summary>
        internal static string SessionAddress(string fromEnvironment, string runtimeDir, Func<string> ask)
        {
            if (!string.IsNullOrEmpty(fromEnvironment)) return fromEnvironment;
            if (!string.IsNullOrEmpty(runtimeDir))
            {
                string socket = Path.Combine(runtimeDir, "bus");
                if (File.Exists(socket)) return "unix:path=" + socket;
            }
            try
            {
                return ask();
            }
            catch (Exception ex)
            {
                Log.Info("No D-Bus session found (" + ex.GetType().Name + "): no media controls, notifications or tray icon.");
                return null;
            }
        }

        public static Bus System
        {
            get { lock (gate) return system ??= new Bus(Address.System); }
        }

        Connection Connection
        {
            get
            {
                lock (connectionGate)
                {
                    if (connection == null)
                    {
                        if (string.IsNullOrEmpty(address)) throw new InvalidOperationException("No D-Bus address.");
                        connection = new Connection(new ClientConnectionOptions(address) { AutoConnect = true });
                    }
                    return connection;
                }
            }
        }

        /// <summary>Drops a connection that has failed, so the next call makes a new one.</summary>
        void Reset(Exception ex)
        {
            if (!(ex is DisconnectedException) && !(ex is ConnectException) && !(ex is ObjectDisposedException)) return;
            lock (connectionGate)
            {
                try { connection?.Dispose(); } catch { }
                connection = null;
            }
        }

        public Task<T> CallAsync<T>(string destination, string path, string iface, string member, string signature, BodyWriter write, MessageValueReader<T> read)
        {
            Connection c;
            MessageBuffer message;
            try
            {
                c = Connection;
                message = Build(c, destination, path, iface, member, signature, write);
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
            return Watch(c.CallMethodAsync(message, read, null));
        }

        public Task CallAsync(string destination, string path, string iface, string member, string signature = null, BodyWriter write = null)
        {
            Connection c;
            MessageBuffer message;
            try
            {
                c = Connection;
                message = Build(c, destination, path, iface, member, signature, write);
            }
            catch (Exception ex)
            {
                return Task.FromException(ex);
            }
            return Watch(c.CallMethodAsync(message));
        }

        async Task<T> Watch<T>(Task<T> call)
        {
            try { return await call.ConfigureAwait(false); }
            catch (Exception ex) { Reset(ex); throw; }
        }

        async Task Watch(Task call)
        {
            try { await call.ConfigureAwait(false); }
            catch (Exception ex) { Reset(ex); throw; }
        }

        static MessageBuffer Build(Connection c, string destination, string path, string iface, string member, string signature, BodyWriter write)
        {
            var writer = c.GetMessageWriter();
            try
            {
                writer.WriteMethodCallHeader(destination, path, iface, member, signature);
                write?.Invoke(ref writer);
                return writer.CreateMessage();
            }
            finally
            {
                writer.Dispose();
            }
        }

        /// <summary>Waits for a call, for at most <paramref name="timeoutMs"/>. Throws if it failed or took too long.</summary>
        public T Call<T>(string destination, string path, string iface, string member, string signature, BodyWriter write, MessageValueReader<T> read, int timeoutMs = 3000)
        {
            return Wait(CallAsync(destination, path, iface, member, signature, write, read), timeoutMs);
        }

        public void Call(string destination, string path, string iface, string member, string signature = null, BodyWriter write = null, int timeoutMs = 3000)
        {
            Wait(CallAsync(destination, path, iface, member, signature, write), timeoutMs);
        }

        static T Wait<T>(Task<T> task, int timeoutMs)
        {
            Wait((Task)task, timeoutMs);
            return task.Result;
        }

        static void Wait(Task task, int timeoutMs)
        {
            try
            {
                if (!task.Wait(timeoutMs)) throw new TimeoutException("No answer on D-Bus.");
            }
            catch (AggregateException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        public bool NameHasOwner(string name)
        {
            try
            {
                return Call("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s",
                    (ref MessageWriter w) => w.WriteString(name), (m, s) => m.GetBodyReader().ReadBool());
            }
            catch (Exception)
            {
                return false;
            }
        }

        public string[] ListNames()
        {
            return Call("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "ListNames", null, null,
                (m, s) => m.GetBodyReader().ReadArrayOfString());
        }

        public Dictionary<string, VariantValue> GetAll(string destination, string path, string iface, int timeoutMs = 3000)
        {
            return Call(destination, path, "org.freedesktop.DBus.Properties", "GetAll", "s", (ref MessageWriter w) => w.WriteString(iface),
                (m, s) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), timeoutMs);
        }

        public VariantValue Get(string destination, string path, string iface, string property, int timeoutMs = 3000)
        {
            return Call(destination, path, "org.freedesktop.DBus.Properties", "Get", "ss",
                (ref MessageWriter w) => { w.WriteString(iface); w.WriteString(property); },
                (m, s) => m.GetBodyReader().ReadVariantValue(), timeoutMs);
        }

        /// <summary>
        /// Calls <paramref name="handler"/> on a background thread for each matching signal, until disposed. If the connection
        /// is lost, the signals stop and <paramref name="lost"/>, if given, is called.
        /// </summary>
        public async Task<IDisposable> SubscribeAsync<T>(MatchRule rule, MessageValueReader<T> read, Action<T> handler, Action lost = null)
        {
            return await Connection.AddMatchAsync(rule, read, (ex, value, rs, hs) =>
            {
                if (ex == null) handler(value);
                else lost?.Invoke();
            }, null, null, false, lost != null ? ObserverFlags.EmitOnConnectionDispose : ObserverFlags.None).ConfigureAwait(false);
        }

        /// <summary>A variant's value, without the extra variant layers some programs wrap it in.</summary>
        public static VariantValue Unwrap(VariantValue v)
        {
            while (v.Type == VariantValueType.Variant) v = v.GetVariantValue();
            return v;
        }
    }

    /// <summary>Desktop notifications, the Linux version of the Windows app's tray balloons.</summary>
    sealed class Notifier
    {
        readonly Dictionary<uint, Action> clicks = new Dictionary<uint, Action>();
        readonly string iconPath;
        int subscribed;
        int failureLogged;

        public Notifier(string iconPath)
        {
            this.iconPath = iconPath;
        }

        /// <summary>Shows a notification in the background. <paramref name="onClick"/>, if given, runs on a background thread when it's clicked.</summary>
        public void Show(string title, string body, Action onClick = null, int timeoutMs = -1)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (onClick != null) Subscribe();
                    string[] actions = onClick != null ? new[] { "default", "Open" } : Array.Empty<string>();
                    uint id = Bus.Session.Call("org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.Notifications", "Notify",
                        "susssasa{sv}i", (ref MessageWriter w) =>
                        {
                            w.WriteString("RomCon");
                            w.WriteUInt32(0);
                            w.WriteString(iconPath ?? "");
                            w.WriteString(title);
                            w.WriteString(body);
                            w.WriteArray(actions);
                            var hints = w.WriteDictionaryStart();
                            w.WriteDictionaryEntryStart();
                            w.WriteString("desktop-entry");
                            w.WriteVariantString(Startup.DesktopId);
                            if (iconPath != null)
                            {
                                w.WriteDictionaryEntryStart();
                                w.WriteString("image-path");
                                w.WriteVariantString(iconPath);
                            }
                            w.WriteDictionaryEnd(hints);
                            w.WriteInt32(timeoutMs);
                        }, (m, s) => m.GetBodyReader().ReadUInt32());
                    if (onClick != null) lock (clicks) clicks[id] = onClick;
                }
                catch (Exception ex)
                {
                    // Once: a desktop without a notification service would otherwise fill the log at every connection.
                    if (Interlocked.Exchange(ref failureLogged, 1) == 0) Log.Info("Couldn't show a notification: " + ex.Message);
                }
            });
        }

        void Subscribe()
        {
            if (Interlocked.Exchange(ref subscribed, 1) != 0) return;
            try
            {
                var rule = new MatchRule
                {
                    Type = MessageType.Signal,
                    Interface = "org.freedesktop.Notifications",
                    Member = "ActionInvoked",
                    Path = "/org/freedesktop/Notifications",
                };
                Bus.Session.SubscribeAsync(rule, (m, s) =>
                {
                    var r = m.GetBodyReader();
                    return r.ReadUInt32(); // and the action, which is always "default"
                }, id =>
                {
                    Action click;
                    lock (clicks)
                    {
                        if (!clicks.TryGetValue(id, out click)) return;
                        clicks.Remove(id);
                    }
                    click();
                }).Wait(3000);
            }
            catch (Exception)
            {
                subscribed = 0;
            }
        }
    }

    /// <summary>The user's login session: locking it, and hearing when the PC goes to sleep.</summary>
    static class Session
    {
        /// <summary>Raised on a background thread with true as the PC goes to sleep, and false once it's awake.</summary>
        public static event Action<bool> Sleeping;

        static IDisposable sleepWatch;

        /// <summary>
        /// Locks the screen. systemd-logind tells the desktop to lock, which every major desktop listens for; if the session
        /// doesn't say it's locked a moment later, RomCon asks the desktop's own screen saver directly.
        /// </summary>
        public static void Lock()
        {
            string session = null;
            try
            {
                session = DisplaySession();
                if (session != null)
                {
                    Bus.System.Call("org.freedesktop.login1", session, "org.freedesktop.login1.Session", "Lock");
                    for (int i = 0; i < 15; i++)
                    {
                        Thread.Sleep(100);
                        if (IsLocked(session)) return;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Info("logind didn't lock the screen (" + ex.Message + "). Trying the desktop's screen saver.");
            }

            foreach (string saver in new[] { "org.freedesktop.ScreenSaver", "org.gnome.ScreenSaver", "org.cinnamon.ScreenSaver", "org.mate.ScreenSaver", "org.xfce.ScreenSaver" })
            {
                if (!Bus.Session.NameHasOwner(saver)) continue;
                try
                {
                    string path = "/" + saver.Replace('.', '/');
                    if (saver == "org.freedesktop.ScreenSaver") path = "/ScreenSaver";
                    Bus.Session.Call(saver, path, saver, "Lock");
                    return;
                }
                catch (Exception)
                {
                }
            }
            if (Shell.Which("xdg-screensaver") != null && Shell.Run("xdg-screensaver", new[] { "lock" }, 5000, out _) == 0) return;
            if (session == null || !IsLocked(session)) Log.Info("Couldn't lock the screen: the desktop didn't take any of the ways RomCon knows.");
        }

        /// <summary>The D-Bus path of the user's graphical session, from systemd-logind.</summary>
        static string DisplaySession()
        {
            string id = Environment.GetEnvironmentVariable("XDG_SESSION_ID");
            if (!string.IsNullOrEmpty(id))
            {
                try
                {
                    return Bus.System.Call("org.freedesktop.login1", "/org/freedesktop/login1", "org.freedesktop.login1.Manager", "GetSession", "s",
                        (ref MessageWriter w) => w.WriteString(id), (m, s) => m.GetBodyReader().ReadObjectPathAsString());
                }
                catch (Exception)
                {
                }
            }
            // RomCon may have been started by the user's service manager rather than inside the session; ask for the user's display.
            var display = Bus.Unwrap(Bus.System.Get("org.freedesktop.login1", "/org/freedesktop/login1/user/self", "org.freedesktop.login1.User", "Display"));
            if (display.Type != VariantValueType.Struct || display.Count < 2) return null;
            string path = display.GetItem(1).GetObjectPathAsString();
            return path == "/" ? null : path;
        }

        static bool IsLocked(string session)
        {
            try
            {
                return Bus.Unwrap(Bus.System.Get("org.freedesktop.login1", session, "org.freedesktop.login1.Session", "LockedHint")).GetBool();
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Starts listening for the PC going to sleep and waking up.</summary>
        public static void WatchSleep()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var rule = new MatchRule
                    {
                        Type = MessageType.Signal,
                        Interface = "org.freedesktop.login1.Manager",
                        Member = "PrepareForSleep",
                        Path = "/org/freedesktop/login1",
                    };
                    sleepWatch = Bus.System.SubscribeAsync(rule, (m, s) => m.GetBodyReader().ReadBool(), going => Sleeping?.Invoke(going)).Result;
                }
                catch (Exception ex)
                {
                    Log.Info("Can't hear when the PC sleeps (" + (ex.InnerException ?? ex).Message + "); phones keep their media controls until it wakes.");
                }
            });
        }

        /// <summary>Whether a panel can show tray icons (the StatusNotifierItem kind). Plain GNOME can't without an extension.</summary>
        public static bool TrayAvailable => Bus.Session.NameHasOwner("org.kde.StatusNotifierWatcher");
    }
}
