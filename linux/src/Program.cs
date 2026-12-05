using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

[assembly: SupportedOSPlatform("linux")]

namespace RomCon
{
    sealed class Options
    {
        public bool Minimized;
        public bool DryRun;
        public bool Restarted;
        public string DataDir = Config.DefaultDir;
        public int? Port;
        bool dataDirGiven;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--minimized": o.Minimized = true; break;
                    case "--dry-run": o.DryRun = true; break;
                    case "--restarted": o.Restarted = true; break;
                    case "--data-dir":
                        if (i + 1 < args.Length)
                        {
                            o.DataDir = Path.GetFullPath(args[++i]);
                            o.dataDirGiven = true;
                        }
                        break;
                    case "--port": if (i + 1 < args.Length && int.TryParse(args[++i], out int p)) o.Port = p; break;
                }
            }
            return o;
        }

        /// <summary>The arguments for this RomCon restarting itself.</summary>
        public List<string> RestartArgs(bool minimized)
        {
            var args = new List<string> { "--restarted" };
            if (minimized) args.Add("--minimized");
            if (DryRun) args.Add("--dry-run");
            // Left out unless given: the default is the user's own folder, which is where it should stay.
            if (dataDirGiven)
            {
                args.Add("--data-dir");
                args.Add(DataDir);
            }
            if (Port.HasValue)
            {
                args.Add("--port");
                args.Add(Port.Value.ToString());
            }
            return args;
        }
    }

    /// <summary>
    /// One RomCon per data folder. The first holds a lock on a file and listens on a local socket beside it; a second launch
    /// (from the app menu, say) asks it over the socket to show its window, and exits.
    /// </summary>
    sealed class Instance : IDisposable
    {
        readonly FileStream lockFile;
        readonly Socket listener;
        readonly string socketPath;

        /// <summary>Raised on a background thread when another launch asks for the window.</summary>
        public event Action ShowRequested;

        Instance(FileStream lockFile, Socket listener, string socketPath)
        {
            this.lockFile = lockFile;
            this.listener = listener;
            this.socketPath = socketPath;
        }

        static string Dir
        {
            get
            {
                string runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
                return !string.IsNullOrEmpty(runtime) && Directory.Exists(runtime) ? runtime : Path.GetTempPath();
            }
        }

        /// <summary>The instance for this data folder, or null if another RomCon has it (which has then been asked to show itself).</summary>
        public static Instance Claim(string dataDir, bool waitForOld)
        {
            string key = StableHash(dataDir) + "-" + Environment.UserName;
            string lockPath = Path.Combine(Dir, "romcon-" + key + ".lock");
            string socketPath = Path.Combine(Dir, "romcon-" + key + ".sock");

            // A restarted RomCon waits for the one before it to let go.
            DateTime deadline = DateTime.UtcNow.AddSeconds(waitForOld ? 15 : 0);
            FileStream held = null;
            while (true)
            {
                try
                {
                    held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    break;
                }
                catch (IOException)
                {
                    if (DateTime.UtcNow >= deadline) break;
                    Thread.Sleep(200);
                }
            }
            if (held == null)
            {
                AskToShow(socketPath);
                return null;
            }

            Socket listener = null;
            try
            {
                File.Delete(socketPath); // left by a RomCon that didn't exit cleanly; the lock says none is running
                listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                listener.Bind(new UnixDomainSocketEndPoint(socketPath));
                File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                listener.Listen(4);
            }
            catch (Exception ex)
            {
                listener?.Dispose();
                listener = null;
                Console.Error.WriteLine("RomCon: another launch won't be able to show this window (" + ex.Message + ").");
            }
            var instance = new Instance(held, listener, socketPath);
            if (listener != null) new Thread(instance.Listen) { IsBackground = true, Name = "instance" }.Start();
            return instance;
        }

        static void AskToShow(string socketPath)
        {
            try
            {
                using (var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                {
                    socket.Connect(new UnixDomainSocketEndPoint(socketPath));
                    socket.Send(Encoding.ASCII.GetBytes("show\n"));
                }
            }
            catch (Exception)
            {
            }
        }

        void Listen()
        {
            var buffer = new byte[16];
            while (true)
            {
                Socket client;
                try
                {
                    client = listener.Accept();
                }
                catch (Exception)
                {
                    return; // closed on exit
                }
                using (client)
                {
                    try
                    {
                        client.ReceiveTimeout = 2000;
                        int read = client.Receive(buffer);
                        if (read >= 4 && Encoding.ASCII.GetString(buffer, 0, 4) == "show") ShowRequested?.Invoke();
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        static string StableHash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) h = (h ^ c) * 16777619;
            return h.ToString("X8");
        }

        public void Dispose()
        {
            try { listener?.Dispose(); } catch { }
            try { if (listener != null) File.Delete(socketPath); } catch { }
            lockFile.Dispose();
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            UseBundledLibraries();
            if (Array.IndexOf(args, "--version") >= 0)
            {
                Console.WriteLine("RomCon " + Updater.Current);
                return 0;
            }
            if (Array.IndexOf(args, "--help") >= 0 || Array.IndexOf(args, "-h") >= 0)
            {
                Console.WriteLine("Usage: RomCon [--minimized] [--port N] [--data-dir DIR] [--dry-run]");
                return 0;
            }
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                Console.Error.WriteLine("RomCon needs a graphical session: an X11 desktop, or a Wayland one with Xwayland.");
                return 1;
            }

            var options = Options.Parse(args);
            using (var instance = Instance.Claim(options.DataDir, options.Restarted))
            {
                if (instance == null) return 0; // the RomCon already running shows its window instead

                var config = Config.Load(options.DataDir);
                if (options.Port.HasValue)
                {
                    config.Port = options.Port.Value;
                    config.PortFromCommandLine = true;
                }
                Log.Init(config.Dir);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);

                return BuildApp(options, config, instance).StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
            }
        }

        /// <summary>
        /// The AppImage carries a few small X libraries that some systems leave out: libICE and libSM, which Avalonia
        /// won't start without, and libXtst for typing on X11. The system's own copies come first; these only fill a gap.
        /// </summary>
        static void UseBundledLibraries()
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "fallback");
            if (!Directory.Exists(dir)) return;
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (assembly, name) =>
            {
                string path = Path.Combine(dir, Path.GetFileName(name));
                return File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr handle) ? handle : IntPtr.Zero;
            };
        }

        static AppBuilder BuildApp(Options options, Config config, Instance instance)
        {
            return AppBuilder.Configure(() => new App(options, config, instance))
                .UseX11()
                .UseSkia()
                .With(new X11PlatformOptions { WmClass = Startup.DesktopId })
                .With(new FontManagerOptions { DefaultFamilyName = "avares://RomCon/assets/fonts#Selawik" });
        }

        public static void Fatal(Exception ex)
        {
            try { Log.Info("Unexpected error: " + ex); } catch { }
        }
    }
}
