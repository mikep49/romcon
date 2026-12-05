using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace RomCon
{
    /// <summary>
    /// The Avalonia application. Controls paint themselves in RomCon's palette; the Fluent theme is only there for the few
    /// stock controls the window uses (scroll bars, the selectable activity log).
    /// </summary>
    sealed class App : Application
    {
        readonly Options options;
        readonly Config config;
        readonly Instance instance;
        TrayApp tray;
        static WindowIcon icon;

        public App(Options options, Config config, Instance instance)
        {
            this.options = options;
            this.config = config;
            this.instance = instance;
        }

        public static WindowIcon Icon => icon ??= new WindowIcon(new MemoryStream(Startup.Resource("RomCon.icon.png")));

        public override void Initialize()
        {
            Name = "RomCon";
            Styles.Add(new FluentTheme());
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                Dispatcher.UIThread.UnhandledException += (s, e) =>
                {
                    // Keep RomCon running for the phones: one broken click shouldn't take the server down.
                    Program.Fatal(e.Exception);
                    e.Handled = true;
                };
                tray = new TrayApp(options, config, desktop);
                instance.ShowRequested += () => Dispatcher.UIThread.Post(tray.ShowWindow);
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
