using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SkiaSharp;

namespace RomCon
{
    /// <summary>
    /// RomCon's life: the server, the window, the tray icon and its menu, notifications and updates. Where the desktop has no
    /// tray (GNOME without its AppIndicator extension), closing the window still leaves RomCon running, and opening RomCon
    /// again brings the window back.
    /// </summary>
    sealed class TrayApp
    {
        public static readonly TimeSpan PairingWindow = TimeSpan.FromMinutes(3);

        readonly Options options;
        readonly Config config;
        readonly IClassicDesktopStyleApplicationLifetime lifetime;
        readonly InputInjector injector;
        readonly RemoteServer server;
        readonly MainWindow window;
        readonly TrayIcon tray;
        readonly NativeMenuItem pauseItem;
        readonly WindowIcon iconIdle, iconConnected, iconPaused;
        readonly Notifier notifier;
        readonly DispatcherTimer updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        readonly List<IDisposable> signals = new List<IDisposable>();
        bool exiting, hiddenExplained;
        Version updateAnnounced; // the newest version the user has been told about

        public readonly Updater Updater = new Updater();

        public TrayApp(Options options, Config config, IClassicDesktopStyleApplicationLifetime lifetime)
        {
            this.options = options;
            this.config = config;
            this.lifetime = lifetime;
            Log.Info("RomCon " + Updater.Current + " starting on " + Desktop.Name + (Desktop.IsWayland ? " (Wayland)" : " (X11)") +
                     (options.DryRun ? " in dry-run mode (input is logged, not sent)" : "") + ".");

            Startup.Settle(config);
            var certificate = Identity.LoadOrCreate(config.Dir);
            injector = new InputInjector(options.DryRun, config);
            // The window exists from just below until RomCon exits, shown or not, and its clipboard is the desktop's.
            server = new RemoteServer(config, certificate, injector, new MediaWatcher(options.DryRun),
                new PcClipboard(options.DryRun, () => window?.Clipboard));
            notifier = new Notifier(Startup.NotificationIcon(config));

            byte[] png = Startup.Resource("RomCon.icon.png");
            iconIdle = TrayIconImage(png, null);
            iconConnected = TrayIconImage(png, new SKColor(34, 197, 94));
            iconPaused = TrayIconImage(png, new SKColor(234, 179, 8));

            window = new MainWindow(this, server, config, Updater, injector);

            var open = new NativeMenuItem("Open RomCon");
            open.Click += (s, e) => ShowWindow();
            var pair = new NativeMenuItem("Pair a new phone");
            pair.Click += (s, e) =>
            {
                StartPairing();
                ShowWindow();
            };
            pauseItem = new NativeMenuItem("Pause remote control") { ToggleType = NativeMenuItemToggleType.CheckBox };
            pauseItem.Click += (s, e) => server.Paused = !server.Paused;
            var exit = new NativeMenuItem("Exit");
            exit.Click += (s, e) => Exit();
            var menu = new NativeMenu();
            menu.Items.Add(open);
            menu.Items.Add(pair);
            menu.Items.Add(pauseItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exit);

            tray = new TrayIcon { Icon = iconIdle, ToolTipText = "RomCon", Menu = menu };
            tray.Clicked += (s, e) => ShowWindow();
            TrayIcon.SetIcons(Application.Current, new TrayIcons { tray });
            tray.IsVisible = true;
            HasTray = Session.TrayAvailable;
            if (!HasTray) Log.Info("This desktop shows no tray icons, so RomCon has none. Open RomCon again from the app menu to see its window.");

            server.Changed += () => OnUi(RefreshTray);
            server.Connected += session =>
            {
                if (config.NotifyOnConnect) notifier.Show(session.DeviceName + " connected", "", () => OnUi(ShowWindow), 4000);
            };
            Updater.Changed += () => OnUi(AnnounceUpdate);
            Session.Sleeping += asleep => server.Asleep = asleep;
            Session.WatchSleep();
            // Told to stop by the system or a terminal, rather than from the menu: still let go of what a phone holds down.
            foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP })
            {
                signals.Add(PosixSignalRegistration.Create(signal, context =>
                {
                    context.Cancel = true;
                    server.Stop();
                    OnUi(Exit);
                }));
            }
            var settings = Application.Current?.PlatformSettings;
            if (settings != null) settings.ColorValuesChanged += (s, e) => OnUi(window.SystemColoursChanged);

            server.Start();
            if (server.StartError != null)
            {
                Dialog.Info(null, "RomCon couldn't start listening for phones.\n\n" + server.StartError +
                                  "\n\nAnother program may be using the port. You can change it in " + Path.Combine(config.Dir, "settings.ini") + ".");
            }

            bool firstRun = !config.HasDevices;
            if (firstRun) StartPairing();
            if (!options.Minimized || firstRun) ShowWindow();
            RefreshTray();

            // Look for a newer RomCon every day, first once it has settled in, which also gives the network time to come up after logging in.
            updateTimer.Tick += (s, e) =>
            {
                updateTimer.Interval = TimeSpan.FromHours(1);
                Updater.CheckIfDue();
            };
            updateTimer.Start();
        }

        /// <summary>Whether the desktop shows tray icons, so RomCon can live in its tray.</summary>
        public bool HasTray { get; private set; }

        public bool StartAtLogin
        {
            get => Startup.Enabled;
            set => Startup.Set(value);
        }

        public void StartPairing()
        {
            server.Pairing.Start(PairingWindow);
            if (options.DryRun) Log.Info("[dry-run] pairing PIN " + server.Pairing.Pin);
        }

        public void ShowWindow()
        {
            if (exiting) return;
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        /// <summary>The window was closed. Without a tray icon there's nothing on screen to say RomCon still runs, so say it once.</summary>
        public void WindowHidden()
        {
            HasTray = Session.TrayAvailable;
            if (HasTray || hiddenExplained) return;
            hiddenExplained = true;
            notifier.Show("RomCon is still running", "Phones can still connect. Open RomCon again to see its window, or exit it there.", () => OnUi(ShowWindow), 8000);
        }

        /// <summary>
        /// Adds or removes the permission for the virtual mouse and keyboard in the background, then calls done on the UI thread
        /// with null if it worked, "" if the user said no, or else what went wrong.
        /// </summary>
        public async void ChangeInputSetup(bool install, Action<string> done)
        {
            if (install && !await Dialog.Confirm(window,
                    "Let RomCon add a virtual mouse and keyboard?\n\n" +
                    "Linux asks for your password to allow it. Other apps you run will be able to add input devices too, as with " +
                    "Steam's controller support. Turn this off again to take the permission away.", "Continue"))
            {
                done("");
                return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string error;
                try
                {
                    error = install ? InputSetup.Install() : InputSetup.Remove();
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                if (error == null)
                {
                    Log.Info(install ? "Added the permission for RomCon's virtual mouse and keyboard." : "Removed the permission for RomCon's virtual mouse and keyboard.");
                    // udev hands /dev/uinput over a moment after the rule arrives.
                    for (int i = 0; i < 10 && install && !UinputBackend.Accessible; i++) Thread.Sleep(300);
                    injector.Reconnect();
                }
                else if (error.Length > 0)
                {
                    Log.Info("Couldn't " + (install ? "add" : "remove") + " the permission for the virtual mouse and keyboard: " + error);
                }
                OnUi(() => done(error));
            });
        }

        public void Exit()
        {
            if (exiting) return;
            exiting = true;
            server.Stop();
            tray.IsVisible = false;
            window.AllowClose();
            window.Close();
            injector.Dispose();
            lifetime.Shutdown();
        }

        /// <summary>Downloads the new version, then restarts into it.</summary>
        public void InstallUpdate()
        {
            Updater.Install(
                () => OnUi(RestartIntoUpdate),
                reason => OnUi(async () =>
                {
                    if (await Dialog.Confirm(window, "RomCon couldn't update itself.\n\n" + reason + "\n\nDownload the new version from GitHub instead?", "Download", "Not now"))
                    {
                        OpenReleasePage();
                    }
                }));
        }

        public void OpenReleasePage()
        {
            Desktop.OpenUrl(Updater.Status.Latest?.PageUrl ?? Updater.ReleasesPage);
        }

        void RestartIntoUpdate()
        {
            try
            {
                // The new RomCon waits for this one to let go before it takes over, and comes back with the window open if it was.
                var start = new ProcessStartInfo(Startup.Program) { UseShellExecute = false };
                foreach (string arg in options.RestartArgs(!window.IsVisible)) start.ArgumentList.Add(arg);
                // Not this AppImage's mount: the new one mounts its own.
                start.Environment.Remove("APPIMAGE");
                start.Environment.Remove("APPDIR");
                start.Environment.Remove("ARGV0");
                start.Environment.Remove("OWD");
                using (Process.Start(start)) { }
            }
            catch (Exception ex)
            {
                Log.Info("Couldn't start the new version: " + ex.Message);
                Dialog.Info(window, "RomCon was updated, but couldn't restart: " + ex.Message + "\n\nOpen RomCon again to use the new version.");
                return;
            }
            Exit();
        }

        /// <summary>Tells the user once about each newer version that RomCon's own checks find.</summary>
        void AnnounceUpdate()
        {
            var status = Updater.Status;
            if (!status.Automatic || status.Stage != UpdateStage.Available || status.Latest.Version.Equals(updateAnnounced)) return;
            updateAnnounced = status.Latest.Version;
            notifier.Show("RomCon " + status.Latest.Version + " is available", "Click to update.", () => OnUi(() =>
            {
                ShowWindow();
                window.ShowSettings();
            }), 10000);
        }

        void RefreshTray()
        {
            if (exiting) return;
            int count = server.Sessions.Count;
            pauseItem.IsChecked = server.Paused;
            tray.Icon = server.Paused ? iconPaused : count > 0 ? iconConnected : iconIdle;
            tray.ToolTipText = server.Paused ? "RomCon - paused" : count == 0 ? "RomCon - waiting for a phone" : "RomCon - " + count + " phone" + (count == 1 ? "" : "s") + " connected";
        }

        void OnUi(Action action)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!exiting) action();
            });
        }

        /// <summary>The app icon for the tray, with a coloured dot in the corner while a phone is connected or RomCon is paused.</summary>
        static WindowIcon TrayIconImage(byte[] png, SKColor? badge)
        {
            const int size = 64;
            using (var source = SKBitmap.Decode(png))
            using (var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul)))
            using (var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High })
            {
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                canvas.DrawBitmap(source, new SKRect(0, 0, size, size), paint);
                if (badge.HasValue)
                {
                    float d = size * 0.5f;
                    var rect = new SKRect(size - d, size - d, size - 0.5f, size - 0.5f);
                    paint.Color = SKColors.White;
                    canvas.DrawOval(rect, paint);
                    rect.Inflate(-size * 0.07f, -size * 0.07f);
                    paint.Color = badge.Value;
                    canvas.DrawOval(rect, paint);
                }
                using (var image = surface.Snapshot())
                using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
                {
                    return new WindowIcon(new MemoryStream(data.ToArray()));
                }
            }
        }
    }
}
