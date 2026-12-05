using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace RomCon
{
    /// <summary>Window colours: follow the desktop, or force light, dark, or pure-black dark. Same choices as the Android app.</summary>
    enum ThemeMode { System, Light, Dark, Black }

    /// <summary>What a control sits on, so a button can blend its hover colour from it.</summary>
    enum Surface { Bg, Card, Inset, PrimaryC }

    enum Tone { Text, Muted, Primary, Ok, Warn, Error, OnPrimaryC }

    /// <summary>
    /// The window's colours. (The Windows app keeps the current one in a Theme class; here that name belongs to every
    /// Avalonia control, so it lives on Palette.)
    /// </summary>
    sealed class Palette
    {
        public bool IsDark;
        public Color Bg, Card, Inset, Line, Outline, Text, Muted, Primary, OnPrimary, PrimaryC, OnPrimaryC, Ok, Warn, Error;

        // The Android app's built-in light and dark schemes, as in the Windows app.
        public static readonly Palette Light = new Palette
        {
            Bg = Rgb(0xF8F9FF), Card = Rgb(0xECEEF8), Inset = Rgb(0xF8F9FF), Line = Rgb(0xDFE2ED), Outline = Rgb(0x74777F),
            Text = Rgb(0x1A1B21), Muted = Rgb(0x44474F), Primary = Rgb(0x2557D6), OnPrimary = Rgb(0xFFFFFF),
            PrimaryC = Rgb(0xDCE4FF), OnPrimaryC = Rgb(0x001849), Ok = Rgb(0x116932), Warn = Rgb(0x8A5A00), Error = Rgb(0xB3261E),
        };

        public static readonly Palette Dark = MakeDark(0x111318, 0x1D2027, 0x32353D);

        /// <summary>Dark with true-black backgrounds; cards stay a shade lighter.</summary>
        public static readonly Palette Black = MakeDark(0x000000, 0x131316, 0x242428);

        /// <summary>The colours every control paints with. Change it, then repaint the window.</summary>
        public static Palette Current = Light;

        static Palette MakeDark(uint bg, uint card, uint line)
        {
            return new Palette
            {
                IsDark = true,
                Bg = Rgb(bg), Card = Rgb(card), Inset = Rgb(bg), Line = Rgb(line), Outline = Rgb(0x8E9099),
                Text = Rgb(0xE2E2E9), Muted = Rgb(0xC4C6D0), Primary = Rgb(0xB4C5FF), OnPrimary = Rgb(0x002A77),
                PrimaryC = Rgb(0x0E3FA8), OnPrimaryC = Rgb(0xDCE4FF), Ok = Rgb(0x7ADB97), Warn = Rgb(0xF2C04B), Error = Rgb(0xFFB4AB),
            };
        }

        static Color Rgb(uint rgb)
        {
            return Color.FromUInt32(0xFF000000 | rgb);
        }

        public Color Of(Surface s)
        {
            switch (s)
            {
                case Surface.Card: return Card;
                case Surface.Inset: return Inset;
                case Surface.PrimaryC: return PrimaryC;
                default: return Bg;
            }
        }

        public Color Of(Tone t)
        {
            switch (t)
            {
                case Tone.Muted: return Muted;
                case Tone.Primary: return Primary;
                case Tone.Ok: return Ok;
                case Tone.Warn: return Warn;
                case Tone.Error: return Error;
                case Tone.OnPrimaryC: return OnPrimaryC;
                default: return Text;
            }
        }

        public static Palette For(ThemeMode mode)
        {
            switch (mode)
            {
                case ThemeMode.Light: return Light;
                case ThemeMode.Dark: return Dark;
                case ThemeMode.Black: return Black;
                default: return SystemIsDark ? Dark : Light;
            }
        }

        public static string Label(ThemeMode mode)
        {
            switch (mode)
            {
                case ThemeMode.Light: return "Light";
                case ThemeMode.Dark: return "Dark";
                case ThemeMode.Black: return "OLED black";
                default: return "System default";
            }
        }

        /// <summary>
        /// Whether the desktop prefers dark apps. Avalonia asks the desktop portal, which GNOME, KDE and the others answer
        /// from their own light or dark setting.
        /// </summary>
        public static bool SystemIsDark
        {
            get
            {
                try
                {
                    var settings = Application.Current?.PlatformSettings;
                    if (settings != null && settings.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark) return true;
                }
                catch (Exception)
                {
                }
                // Without a portal, a GTK theme named "...-dark" is the next best sign.
                string gtk = Environment.GetEnvironmentVariable("GTK_THEME") ?? "";
                return gtk.EndsWith("-dark", StringComparison.OrdinalIgnoreCase) || gtk.EndsWith(":dark", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromRgb(
                (byte)Math.Round(from.R + (to.R - from.R) * amount),
                (byte)Math.Round(from.G + (to.G - from.G) * amount),
                (byte)Math.Round(from.B + (to.B - from.B) * amount));
        }

        /// <summary>
        /// Puts this palette into effect for the parts Avalonia draws itself (scroll bars, text selection), and asks the window
        /// manager for a title bar to match. GNOME's and Cinnamon's window managers read that from the window; KDE's follows
        /// its own colour scheme.
        /// </summary>
        public void Apply(Window window)
        {
            if (Application.Current != null) Application.Current.RequestedThemeVariant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            if (window == null) return;
            window.Background = new SolidColorBrush(Bg);
            StyleTitleBar(window);
        }

        public void StyleTitleBar(Window window)
        {
            try
            {
                var handle = window.TryGetPlatformHandle();
                if (handle == null || handle.Handle == IntPtr.Zero) return;
                XDisplay.Shared?.SetWindowString(handle.Handle, "_GTK_THEME_VARIANT", IsDark ? "dark" : "light");
            }
            catch (Exception)
            {
            }
        }
    }
}
