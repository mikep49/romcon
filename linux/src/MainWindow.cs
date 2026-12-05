using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace RomCon
{
    /// <summary>
    /// The window: a Home tab (status, paired phones, how to connect) and a Settings tab (theme, options, activity).
    /// Laid out by hand from the window size, and painted flat in the current theme's colours, as the Windows app is.
    /// </summary>
    sealed class MainWindow : Window
    {
        readonly TrayApp app;
        readonly RemoteServer server;
        readonly Config config;
        readonly Updater updater;
        readonly InputInjector injector;

        readonly TabBar tabBar = new TabBar();
        readonly TabButton homeTab = new TabButton("Home");
        readonly TabButton settingsTab = new TabButton("Settings");
        readonly CardPage home = new CardPage();
        readonly CardPage settings = new CardPage();

        // Home: status
        readonly Caption statusTitle = new Caption("", Ui.Title);
        readonly Caption statusDetail = new Caption("", Ui.Small, Tone.Muted);
        readonly FlatButton pauseButton = new FlatButton();
        readonly FlatButton setupButton = new FlatButton { Kind = ButtonKind.Primary, Text = "Set up input" };
        readonly FlatButton exitButton = new FlatButton { Kind = ButtonKind.Ghost, Text = "Exit RomCon" };
        Rect statusDot;
        Tone statusTone = Tone.Primary;

        // Home: paired phones and pairing
        readonly Caption phonesHeading = new Caption("Paired phones", Ui.Strong);
        readonly ScrollViewer phoneList = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        readonly StackPanel phoneStack = new StackPanel();
        readonly List<PhoneRow> phoneRows = new List<PhoneRow>();
        readonly Caption noPhones = new Caption("No phones yet. Pair one to get started.", Ui.Small, Tone.Muted) { Height = 28 };
        readonly FlatButton pairButton = new FlatButton { Kind = ButtonKind.Primary, Text = "Pair a new phone", Font = Ui.Strong };
        readonly Caption pairNote = new Caption("Only paired phones can control this PC. Pairing stays open for " + (int)TrayApp.PairingWindow.TotalMinutes + " minutes.", Ui.Small, Tone.Muted, true);
        readonly Caption pinHint = new Caption("In the app, tap this PC and enter this PIN:", Ui.Small, Tone.OnPrimaryC);
        readonly Caption pinLabel = new Caption("", Ui.Pin, Tone.OnPrimaryC);
        readonly Caption pinExpiry = new Caption("", Ui.Small, Tone.OnPrimaryC, true);
        readonly FlatButton stopButton = new FlatButton { Text = "Stop pairing", Surface = Surface.PrimaryC };
        bool pairingShown;

        // Home: how to connect
        readonly Caption connectHeading = new Caption("Connect from the RomCon app", Ui.Strong);
        readonly Caption connectNote = new Caption("On the same Wi-Fi this PC shows up in the app by itself. Over Tailscale or another network, add it in the app by one of these addresses.", Ui.Small, Tone.Muted, true);
        readonly List<AddressRow> addressRows = new List<AddressRow>();
        AddressRow copiedRow;
        DateTime copiedAt;

        // Settings
        readonly Caption themeHeading = new Caption("Theme", Ui.Strong);
        readonly Caption themeNote = new Caption("System default follows the " + (Desktop.Kind == DesktopKind.Other ? "desktop's" : Desktop.Name) + " light or dark setting.", Ui.Small, Tone.Muted) { AlignRight = true };
        readonly ThemeTile[] themeTiles =
        {
            new ThemeTile(ThemeMode.System), new ThemeTile(ThemeMode.Light), new ThemeTile(ThemeMode.Dark), new ThemeTile(ThemeMode.Black),
        };
        readonly Caption optionsHeading = new Caption("Options", Ui.Strong);
        readonly ToggleRow startupToggle = new ToggleRow("Start when I log in");
        readonly ToggleRow notifyToggle = new ToggleRow("Notify me when a phone connects");
        readonly ToggleRow menuToggle = new ToggleRow("Show RomCon in the app menu");
        readonly ToggleRow translateToggle = new ToggleRow("Translate Windows shortcuts");
        readonly Caption translateNote = new Caption("Shortcuts from the phone, like Win+L, Win+Tab and Win+Shift+S, do the same on " +
                                                     (Desktop.Kind == DesktopKind.Other ? "this desktop" : Desktop.Name) + ".", Ui.Small, Tone.Muted, true);
        const string InputText = "Virtual mouse and keyboard";
        readonly ToggleRow inputToggle = new ToggleRow(InputText);
        readonly Caption inputNote = new Caption(Desktop.IsWayland
            ? "Wayland only takes input from devices, so RomCon adds its own. Your password is asked for once."
            : "Not needed on X11, but works with every app. Your password is asked for once.", Ui.Small, Tone.Muted, true);
        Rect optionsDivider, inputDivider;
        bool inputBusy;
        readonly Caption updatesHeading = new Caption("Updates", Ui.Strong);
        readonly Caption updateStatus = new Caption("", Ui.Small, Tone.Muted, true);
        readonly FlatButton updateButton = new FlatButton { Kind = ButtonKind.Primary };
        readonly FlatButton checkButton = new FlatButton { Text = "Check for updates" };
        Rect updatesDivider;
        readonly Caption activityHeading = new Caption("Activity", Ui.Strong);
        readonly ScrollViewer logScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        readonly SelectableTextBlock logText = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Ui.MonoFamily, FontSize = Ui.MonoSmall.Size };
        readonly List<string> logLines = new List<string>(Log.Snapshot());

        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        double homeNeeds, settingsNeeds;
        bool allowClose;
        bool refreshing;

        public MainWindow(TrayApp app, RemoteServer server, Config config, Updater updater, InputInjector injector)
        {
            this.app = app;
            this.server = server;
            this.config = config;
            this.updater = updater;
            this.injector = injector;

            Title = "RomCon";
            Icon = App.Icon;
            FontFamily = Ui.Sans;
            Width = 860;
            Height = 584;
            MinWidth = 820;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            BuildTabs();
            BuildHome();
            BuildSettings();
            DockPanel.SetDock(tabBar, Dock.Top);
            Content = new DockPanel { Children = { tabBar, new Panel { Children = { home, settings } } } };
            ApplyTheme();

            server.Changed += () => OnUi(RefreshAll);
            injector.Changed += () => OnUi(RefreshAll);
            Log.Line += line => OnUi(() => AppendLog(line));
            updater.Changed += () => OnUi(RefreshUpdates);
            NetworkChange.NetworkAddressChanged += (s, e) => OnUi(RefreshAddresses);
            timer.Tick += (s, e) => Tick();
            Opened += (s, e) =>
            {
                Palette.Current.StyleTitleBar(this);
                timer.Start();
                RefreshAll();
            };
            PropertyChanged += (s, e) =>
            {
                if (e.Property == IsVisibleProperty)
                {
                    timer.IsEnabled = IsVisible;
                    if (IsVisible) RefreshAll();
                }
            };
        }

        public void AllowClose()
        {
            allowClose = true;
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            if (!allowClose && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                // Closing the window keeps RomCon running, so phones can still connect.
                e.Cancel = true;
                Hide();
                app.WindowHidden();
                return;
            }
            base.OnClosing(e);
        }

        // ---- Building ----

        void BuildTabs()
        {
            tabBar.Children.Add(homeTab);
            tabBar.Children.Add(settingsTab);
            homeTab.IsChecked = true;
            homeTab.PropertyChanged += (s, e) =>
            {
                if (e.Property == ToggleButton.IsCheckedProperty) ShowPage();
            };
            settings.IsVisible = false;
        }

        public void ShowSettings()
        {
            settingsTab.IsChecked = true;
        }

        void ShowPage()
        {
            bool showHome = homeTab.IsChecked == true;
            home.IsVisible = showHome;
            settings.IsVisible = !showHome;
            if (!showHome) Dispatcher.UIThread.Post(() => logScroll.ScrollToEnd(), DispatcherPriority.Background); // open on the newest entries
        }

        void BuildHome()
        {
            pauseButton.Click += (s, e) => server.Paused = !server.Paused;
            setupButton.Click += (s, e) => ChangeInput(true);
            exitButton.Click += (s, e) => app.Exit();
            pairButton.Click += (s, e) => app.StartPairing();
            stopButton.Click += (s, e) => server.Pairing.Stop();

            phoneStack.Children.Add(noPhones);
            phoneList.Content = phoneStack;
            foreach (var c in new Control[] { pinHint, pinLabel, pinExpiry, stopButton }) c.IsVisible = false;

            home.Children.AddRange(new Control[]
            {
                statusTitle, statusDetail, pauseButton, setupButton, exitButton,
                phonesHeading, phoneList, pairButton, pairNote, pinHint, pinLabel, pinExpiry, stopButton,
                connectHeading, connectNote,
            });
            home.Layout = LayoutHome;
            home.Paint = g => Ui.FillCircle(g, Palette.Current.Of(statusTone), statusDot);
        }

        void BuildSettings()
        {
            foreach (var tile in themeTiles)
            {
                tile.IsChecked = tile.Mode == config.Theme;
                tile.PropertyChanged += (s, e) =>
                {
                    if (e.Property != ToggleButton.IsCheckedProperty || tile.IsChecked != true || config.Theme == tile.Mode) return;
                    config.Theme = tile.Mode;
                    SaveSettings();
                    ApplyTheme();
                };
            }

            startupToggle.Click += async (s, e) =>
            {
                try
                {
                    app.StartAtLogin = startupToggle.On;
                }
                catch (Exception ex)
                {
                    await Dialog.Info(this, "Couldn't change the startup setting: " + ex.Message);
                }
                RefreshAll();
            };
            notifyToggle.Click += (s, e) =>
            {
                config.NotifyOnConnect = notifyToggle.On;
                SaveSettings();
            };
            menuToggle.Click += async (s, e) =>
            {
                config.MenuEntry = menuToggle.On;
                SaveSettings();
                try
                {
                    Startup.SetMenuEntry(config.MenuEntry);
                }
                catch (Exception ex)
                {
                    await Dialog.Info(this, "Couldn't change the app menu: " + ex.Message);
                }
            };
            translateToggle.Click += (s, e) =>
            {
                config.TranslateShortcuts = translateToggle.On;
                SaveSettings();
            };
            inputToggle.Click += (s, e) =>
            {
                if (inputBusy) return;
                ChangeInput(inputToggle.On);
            };
            checkButton.Click += (s, e) => updater.Check(false);
            updateButton.Click += (s, e) => app.InstallUpdate();

            logText.Text = string.Join("\n", logLines);
            logScroll.Content = logText;

            settings.Children.Add(themeHeading);
            settings.Children.Add(themeNote);
            settings.Children.AddRange(themeTiles);
            settings.Children.AddRange(new Control[] { optionsHeading, startupToggle, notifyToggle, menuToggle, translateToggle, translateNote, inputToggle, inputNote });
            settings.Children.AddRange(new Control[] { updatesHeading, updateStatus, updateButton, checkButton });
            settings.Children.AddRange(new Control[] { activityHeading, logScroll });
            settings.Layout = LayoutSettings;
            RefreshUpdates();
        }

        void SaveSettings()
        {
            try { config.SaveSettings(); } catch (Exception ex) { Log.Info("Couldn't save settings: " + ex.Message); }
        }

        /// <summary>Adds or removes the permission for RomCon's virtual mouse and keyboard. The desktop asks for a password.</summary>
        void ChangeInput(bool install)
        {
            if (inputBusy) return;
            inputBusy = true;
            inputToggle.IsEnabled = false;
            setupButton.IsEnabled = false;
            inputToggle.On = install;
            inputToggle.Text = install ? "Adding the virtual mouse and keyboard…" : "Removing the virtual mouse and keyboard…";
            app.ChangeInputSetup(install, async error =>
            {
                inputBusy = false;
                inputToggle.IsEnabled = true;
                setupButton.IsEnabled = true;
                inputToggle.Text = InputText;
                RefreshAll();
                if (!string.IsNullOrEmpty(error))
                {
                    await Dialog.Info(this, "RomCon couldn't " + (install ? "add" : "remove") + " its virtual mouse and keyboard.\n\n" + error);
                }
            });
        }

        // ---- Theme ----

        public void ApplyTheme()
        {
            var p = Palette.Current = Palette.For(config.Theme);
            p.Apply(this);
            logText.Foreground = new SolidColorBrush(p.Muted);
            logText.SelectionBrush = new SolidColorBrush(Color.FromArgb(0x60, p.Primary.R, p.Primary.G, p.Primary.B));
            foreach (var visual in this.GetVisualDescendants()) visual.InvalidateVisual();
            InvalidateVisual();
        }

        /// <summary>The desktop switched between light and dark.</summary>
        public void SystemColoursChanged()
        {
            if (config.Theme == ThemeMode.System && Palette.For(ThemeMode.System) != Palette.Current) ApplyTheme();
        }

        // ---- Layout ----

        void LayoutHome(Size size)
        {
            double width = size.Width, height = size.Height;
            const double margin = 24, gap = 16, padX = 20, padY = 18;

            // Status
            var status = new Rect(margin, 20, width - 2 * margin, 72);
            home.AddCard(status, Surface.Card, 8);
            statusDot = new Rect(status.X + padX, status.Y + Math.Round((status.Height - 12) / 2), 12, 12);
            double buttonsLeft = status.Right - padX + 8, buttonY = status.Y + Math.Round((status.Height - 34) / 2);
            foreach (var button in new[] { pauseButton, setupButton, exitButton })
            {
                if (!button.IsVisible) continue;
                double w = button.FitWidth();
                buttonsLeft -= w + 8;
                home.Place(button, buttonsLeft, buttonY, w, 34);
            }
            double textLeft = statusDot.Right + 14, textWidth = buttonsLeft - 16 - textLeft;
            double textTop = status.Y + Math.Round((status.Height - statusTitle.LineHeight - statusDetail.LineHeight) / 2);
            home.Place(statusTitle, textLeft, textTop, textWidth, statusTitle.LineHeight);
            home.Place(statusDetail, textLeft, textTop + statusTitle.LineHeight, textWidth, statusDetail.LineHeight);

            double cardTop = status.Bottom + gap, cardHeight = height - cardTop - margin;
            double cardWidth = Math.Floor((width - 2 * margin - gap) / 2);
            var left = new Rect(margin, cardTop, cardWidth, cardHeight);
            var right = new Rect(left.Right + gap, cardTop, width - margin - left.Right - gap, cardHeight);
            home.AddCard(left, Surface.Card, 8);
            home.AddCard(right, Surface.Card, 8);

            // Paired phones, with pairing pinned under the list. The list scrolls if there are more phones than fit.
            double x = left.X + padX, cw = left.Width - 2 * padX, y = left.Y + padY;
            home.Place(phonesHeading, x, y, cw, phonesHeading.LineHeight);
            y += phonesHeading.LineHeight + 8;

            const double boxPadX = 16, boxPadY = 14;
            double boxWidth = cw - 2 * boxPadX;
            double pairHeight = pairingShown
                ? 2 * boxPadY + pinHint.LineHeight + pinLabel.LineHeight + 4 + pinExpiry.HeightFor(boxWidth) + 12 + 32
                : 36 + 10 + pairNote.HeightFor(cw);
            const double rowHeight = PhoneRow.RowHeight;
            double listWanted = phoneRows.Count == 0 ? noPhones.Height : phoneRows.Count * rowHeight;
            double listRoom = left.Bottom - padY - pairHeight - 16 - y;
            double listHeight = Math.Max(Math.Min(listWanted, rowHeight), Math.Min(listWanted, listRoom));
            home.Place(phoneList, x, y, cw, listHeight);
            // Room for the scroll bar, so it never covers a Remove button.
            phoneStack.Margin = new Thickness(0, 0, listWanted > listHeight + 0.5 ? 14 : 0, 0);
            double leftNeeds = y + Math.Min(listWanted, rowHeight) + 16 + pairHeight + padY;
            y += listHeight + 16;

            if (pairingShown)
            {
                home.AddCard(new Rect(x, y, cw, pairHeight), Surface.PrimaryC, 8);
                double bx = x + boxPadX, by = y + boxPadY;
                home.Place(pinHint, bx, by, boxWidth, pinHint.LineHeight);
                by += pinHint.LineHeight;
                home.Place(pinLabel, bx, by, boxWidth, pinLabel.LineHeight);
                by += pinLabel.LineHeight + 4;
                double expiry = pinExpiry.HeightFor(boxWidth);
                home.Place(pinExpiry, bx, by, boxWidth, expiry);
                by += expiry + 12;
                home.Place(stopButton, bx, by, stopButton.FitWidth(), 32);
            }
            else
            {
                home.Place(pairButton, x, y, pairButton.FitWidth() + 4, 36);
                home.Place(pairNote, x, y + 36 + 10, cw, pairNote.HeightFor(cw));
            }

            // How to connect
            x = right.X + padX;
            cw = right.Width - 2 * padX;
            y = right.Y + padY;
            home.Place(connectHeading, x, y, cw, connectHeading.LineHeight);
            y += connectHeading.LineHeight + 10;
            double note = connectNote.HeightFor(cw);
            home.Place(connectNote, x, y, cw, note);
            y += note + 12;
            foreach (var row in addressRows)
            {
                home.Place(row, x, y, cw, 34);
                y += 34 + 6;
            }
            double rightNeeds = y - 6 + padY;

            homeNeeds = Math.Max(leftNeeds, rightNeeds) + margin;
            FitWindow();
        }

        void LayoutSettings(Size size)
        {
            double width = size.Width, height = size.Height;
            const double margin = 24, gap = 16, padX = 20, padY = 18;

            // Theme
            var theme = new Rect(margin, 20, width - 2 * margin, 2 * padY + themeHeading.LineHeight + 12 + 52);
            settings.AddCard(theme, Surface.Card, 8);
            double x = theme.X + padX, w = theme.Width - 2 * padX, y = theme.Y + padY;
            double headingWidth = themeHeading.NaturalWidth + 2, noteWidth = themeNote.NaturalWidth + 2;
            settings.Place(themeHeading, x, y, headingWidth, themeHeading.LineHeight);
            themeNote.IsVisible = headingWidth + 16 + noteWidth <= w;
            settings.Place(themeNote, x + w - noteWidth, y + themeHeading.LineHeight - themeNote.LineHeight - 1, noteWidth, themeNote.LineHeight);
            y += themeHeading.LineHeight + 12;
            const double tileGap = 10;
            double tileWidth = Math.Floor((w - 3 * tileGap) / 4);
            for (int i = 0; i < themeTiles.Length; i++)
            {
                settings.Place(themeTiles[i], x + i * (tileWidth + tileGap), y, tileWidth, 52);
            }

            double cardTop = theme.Bottom + gap, cardHeight = height - cardTop - margin;
            double cardWidth = Math.Floor((width - 2 * margin - gap) / 2);
            var left = new Rect(margin, cardTop, cardWidth, cardHeight);
            var right = new Rect(left.Right + gap, cardTop, width - margin - left.Right - gap, cardHeight);
            settings.AddCard(left, Surface.Card, 8);
            settings.AddCard(right, Surface.Card, 8);

            // Options
            x = left.X + padX;
            w = left.Width - 2 * padX;
            y = left.Y + padY;
            settings.Place(optionsHeading, x, y, w, optionsHeading.LineHeight);
            y += optionsHeading.LineHeight + 8;
            foreach (var toggle in new[] { startupToggle, notifyToggle, menuToggle })
            {
                settings.Place(toggle, x, y, w, 40);
                y += 40;
            }
            optionsDivider = new Rect(x, y + 8, w, 1);
            settings.AddLine(optionsDivider);
            y = optionsDivider.Bottom + 8;
            settings.Place(translateToggle, x, y, w, 40);
            y += 40;
            double translateHeight = translateNote.HeightFor(w);
            settings.Place(translateNote, x, y, w, translateHeight);
            y += translateHeight;
            inputDivider = new Rect(x, y + 12, w, 1);
            settings.AddLine(inputDivider);
            y = inputDivider.Bottom + 8;
            settings.Place(inputToggle, x, y, w, 40);
            y += 40;
            double inputHeight = inputNote.HeightFor(w);
            settings.Place(inputNote, x, y, w, inputHeight);
            double leftNeeds = y + inputHeight + padY;

            // Updates, above the activity
            x = right.X + padX;
            w = right.Width - 2 * padX;
            y = right.Y + padY;
            settings.Place(updatesHeading, x, y, w, updatesHeading.LineHeight);
            y += updatesHeading.LineHeight + 6;
            double statusHeight = updateStatus.HeightFor(w);
            settings.Place(updateStatus, x, y, w, statusHeight);
            double buttonX = x, buttonY = y + statusHeight + 12;
            if (updater.Status.HasUpdate)
            {
                double uw = updateButton.FitWidth();
                settings.Place(updateButton, buttonX, buttonY, uw, 34);
                buttonX += uw + 8;
            }
            settings.Place(checkButton, buttonX, buttonY, checkButton.FitWidth(), 34);
            updatesDivider = new Rect(x, buttonY + 34 + 18, w, 1);
            settings.AddLine(updatesDivider);

            // Activity: the log sits in an inset box that takes the rest of the card.
            y = updatesDivider.Bottom + 16;
            settings.Place(activityHeading, x, y, w, activityHeading.LineHeight);
            y += activityHeading.LineHeight + 12;
            var box = new Rect(x, y, w, Math.Max(0, right.Bottom - padY - y));
            double rightNeeds = box.Y + 100 + padY;
            settings.AddCard(box, Surface.Inset, 6);
            settings.Place(logScroll, box.X + 12, box.Y + 10, Math.Max(0, box.Width - 14), Math.Max(0, box.Height - 20));

            settingsNeeds = Math.Max(leftNeeds, rightNeeds) + margin;
            FitWindow();
        }

        /// <summary>Keeps the window at least tall enough that neither page's cards are cut off.</summary>
        void FitWindow()
        {
            double needed = Math.Max(560, TabBar.BarHeight + Math.Max(homeNeeds, settingsNeeds));
            var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
            if (screen != null) needed = Math.Min(needed, screen.WorkingArea.Height / screen.Scaling - 48); // less the title bar
            needed = Math.Ceiling(needed);
            // Not in the middle of laying out: a bigger minimum resizes the window, which lays it out again.
            if (Math.Abs(MinHeight - needed) >= 1) Dispatcher.UIThread.Post(() => MinHeight = needed);
        }

        // ---- Live state ----

        void RefreshAll()
        {
            refreshing = true;
            try
            {
                var sessions = server.Sessions;
                bool needsSetup = injector.Status == InputStatus.NeedsSetup;
                if (server.StartError != null)
                {
                    SetStatus(Tone.Error, "Not listening", server.StartError);
                }
                else if (needsSetup)
                {
                    SetStatus(Tone.Warn, "Needs setup", "RomCon needs a virtual mouse and keyboard before phones can control this PC.");
                }
                else if (injector.Status == InputStatus.Unavailable)
                {
                    SetStatus(Tone.Error, "Can't control this PC", injector.Problem);
                }
                else if (server.Paused)
                {
                    SetStatus(Tone.Warn, "Paused", "Phones can stay connected, but their input is ignored.");
                }
                else if (sessions.Count > 0)
                {
                    SetStatus(Tone.Ok, "Connected", string.Join(", ", sessions.Select(s => s.DeviceName).Distinct()) + " can control this PC.");
                }
                else
                {
                    SetStatus(Tone.Primary, "Ready", "Waiting for your phone.");
                }
                pauseButton.Text = server.Paused ? "Resume remote control" : "Pause remote control";
                pauseButton.Glyph = server.Paused ? Glyph.Play : Glyph.Pause;
                pauseButton.IsVisible = !needsSetup;
                setupButton.IsVisible = needsSetup;
                exitButton.IsVisible = !app.HasTray;

                RefreshAddresses();
                RefreshPairing();
                RefreshDevices(sessions);
                notifyToggle.On = config.NotifyOnConnect;
                menuToggle.On = config.MenuEntry;
                translateToggle.On = config.TranslateShortcuts;
                if (!inputBusy) inputToggle.On = InputSetup.Installed;
                try { startupToggle.On = app.StartAtLogin; } catch { }
            }
            finally
            {
                refreshing = false;
            }
            home.Relayout();
            settings.Relayout();
            home.InvalidateVisual();
        }

        void RefreshUpdates()
        {
            var u = updater.Status;
            string current = Updater.Current.ToString();
            string latest = u.Latest?.Version.ToString();
            switch (u.Stage)
            {
                case UpdateStage.Checking:
                    updateStatus.Text = "Checking for updates…";
                    break;
                case UpdateStage.UpToDate:
                    updateStatus.Text = "You have the latest version, " + current + ".";
                    break;
                case UpdateStage.Available:
                    updateStatus.Text = "Version " + latest + " is available. You have " + current + ".";
                    break;
                case UpdateStage.Downloading:
                    updateStatus.Text = "Downloading version " + latest + (u.Percent >= 0 ? "… " + u.Percent + "%" : "…");
                    break;
                case UpdateStage.Failed:
                    updateStatus.Text = u.Error + (u.HasUpdate ? " Version " + latest + " is available." : "");
                    break;
                default:
                    updateStatus.Text = "Version " + current + ".";
                    break;
            }
            updateStatus.Tone = u.Stage == UpdateStage.Failed ? Tone.Error : Tone.Muted;
            bool busy = u.Stage == UpdateStage.Checking || u.Stage == UpdateStage.Downloading;
            updateButton.IsVisible = u.HasUpdate;
            updateButton.IsEnabled = !busy;
            updateButton.Text = "Update to " + latest;
            checkButton.IsEnabled = !busy;
            settings.Relayout();
        }

        void SetStatus(Tone tone, string title, string detail)
        {
            statusTone = tone;
            statusTitle.Text = title;
            statusDetail.Text = detail;
        }

        void RefreshAddresses()
        {
            var rows = new List<string[]>();
            var addresses = NetInfo.Addresses();
            if (addresses.Count == 0) rows.Add(new[] { "Network", "No connection found", null });
            foreach (var a in addresses) rows.Add(new[] { a.Label, a.Address, "" });
            rows.Add(new[] { "PC name", config.ServerName, "" });
            rows.Add(new[] { "Port", server.Port.ToString(), "" });
            rows.Add(new[] { "PC code", server.VerifyCode, "" });

            while (addressRows.Count > rows.Count)
            {
                var last = addressRows[addressRows.Count - 1];
                addressRows.Remove(last);
                if (copiedRow == last) copiedRow = null;
                home.Children.Remove(last);
            }
            while (addressRows.Count < rows.Count)
            {
                var row = new AddressRow();
                row.Copy.Click += (s, e) => CopyValue(row);
                addressRows.Add(row);
                home.Children.Add(row);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                // A row that now shows something else no longer shows what was copied.
                if (addressRows[i] == copiedRow && addressRows[i].Value != rows[i][1]) ClearCopied();
                addressRows[i].Set(rows[i][0], rows[i][1], rows[i][2] != null);
            }
            if (!refreshing) home.Relayout();
        }

        async void CopyValue(AddressRow row)
        {
            var clipboard = Clipboard;
            if (clipboard == null) return;
            try
            {
                await clipboard.SetTextAsync(row.Value);
            }
            catch (Exception)
            {
                return;
            }
            ClearCopied();
            copiedRow = row;
            copiedAt = DateTime.UtcNow;
            row.Copied = true;
        }

        void ClearCopied()
        {
            if (copiedRow != null) copiedRow.Copied = false;
            copiedRow = null;
        }

        void Tick()
        {
            RefreshPairing();
            if (copiedRow != null && DateTime.UtcNow - copiedAt > TimeSpan.FromSeconds(1.5)) ClearCopied();
        }

        void RefreshPairing()
        {
            string pin = server.Pairing.Pin;
            bool active = pin != null;
            if (active)
            {
                pinLabel.Text = pin.Substring(0, 3) + " " + pin.Substring(3);
                var left = server.Pairing.ExpiresUtc - DateTime.UtcNow;
                if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                pinExpiry.Text = "Expires in " + (int)left.TotalMinutes + ":" + left.Seconds.ToString("00") +
                                 ". The app shows the PC code " + server.VerifyCode + "; check that it matches.";
            }
            if (active == pairingShown) return;
            pairingShown = active;
            foreach (var c in new Control[] { pinHint, pinLabel, pinExpiry, stopButton }) c.IsVisible = active;
            pairButton.IsVisible = pairNote.IsVisible = !active;
            if (!refreshing) home.Relayout();
        }

        void RefreshDevices(List<ClientSession> sessions)
        {
            var devices = config.Devices.OrderByDescending(x => x.LastSeenUtc).ToList();
            while (phoneRows.Count > devices.Count)
            {
                var last = phoneRows[phoneRows.Count - 1];
                phoneRows.Remove(last);
                phoneStack.Children.Remove(last);
            }
            while (phoneRows.Count < devices.Count)
            {
                var row = new PhoneRow();
                row.Remove.Click += (s, e) => RemovePhone(row);
                phoneRows.Add(row);
                phoneStack.Children.Add(row);
            }
            for (int i = 0; i < devices.Count; i++)
            {
                var d = devices[i];
                var live = sessions.FirstOrDefault(s => s.DeviceId == d.Id);
                string status = live != null ? "Connected from " + live.Address
                    : server.HasMediaLink(d.Id) ? "Ready to show media controls"
                    : "Last seen " + Ago(d.LastSeenUtc);
                phoneRows[i].Set(d.Id, d.Name, status, live != null);
            }
            noPhones.IsVisible = devices.Count == 0;
            if (!refreshing) home.Relayout();
        }

        async void RemovePhone(PhoneRow row)
        {
            string id = row.DeviceId, name = row.DeviceName;
            if (!await Dialog.Confirm(this, "Remove \"" + name + "\"? It will need to pair again to control this PC.")) return;
            config.RemoveDevice(id);
            server.Disconnect(id);
            Log.Info("Removed " + name + ".");
            RefreshAll();
        }

        void AppendLog(string line)
        {
            bool atEnd = logScroll.Offset.Y >= logScroll.Extent.Height - logScroll.Viewport.Height - 4;
            if (logLines.Count >= 400)
            {
                logLines.Clear();
                logLines.AddRange(Log.Snapshot());
            }
            else
            {
                logLines.Add(line);
            }
            logText.Text = string.Join("\n", logLines);
            if (atEnd) Dispatcher.UIThread.Post(() => logScroll.ScrollToEnd(), DispatcherPriority.Background);
        }

        static string Ago(DateTime utc)
        {
            if (utc == DateTime.MinValue) return "never";
            var span = DateTime.UtcNow - utc;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalHours < 1) return (int)span.TotalMinutes + " min ago";
            if (span.TotalDays < 1) return (int)span.TotalHours + " h ago";
            if (span.TotalDays < 30) return (int)span.TotalDays + " days ago";
            return utc.ToLocalTime().ToString("d MMM yyyy");
        }

        static void OnUi(Action action)
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}
