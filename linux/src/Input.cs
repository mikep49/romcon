using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace RomCon
{
    /// <summary>A way of getting input into the desktop: uinput devices, or XTest in an X11 session.</summary>
    interface IInputBackend : IDisposable
    {
        string Name { get; }
        /// <summary>The keyboard layout, for typing text; null without an X server to read it from.</summary>
        Keymap Keymap { get; }
        void Move(int dx, int dy);
        /// <summary>A Linux button code (BTN_LEFT...).</summary>
        void Button(int code, bool down);
        /// <summary>Windows wheel units: 120 a notch, positive up and right.</summary>
        void Wheel(int vertical, int horizontal);
        /// <summary>A Linux key code (KEY_A...).</summary>
        void Key(int code, bool down);
        /// <summary>Types a character that no key in the layout has, if this backend can.</summary>
        bool TypeUnmapped(int codepoint);
    }

    enum InputStatus { Ready, NeedsSetup, Unavailable }

    /// <summary>
    /// Turns the phone's commands, which speak Windows (virtual-key codes, Win+Tab for Task view), into input on this
    /// desktop. With dryRun it only logs them.
    /// </summary>
    sealed class InputInjector : IDisposable
    {
        readonly bool dryRun;
        readonly Config config;
        readonly object gate = new object();
        IInputBackend backend;
        string problem;
        int failuresLogged;
        bool untypableLogged;

        /// <summary>Raised when input starts or stops working, for instance after setup.</summary>
        public event Action Changed;

        public InputInjector(bool dryRun, Config config)
        {
            this.dryRun = dryRun;
            this.config = config;
            Connect();
        }

        public InputStatus Status { get; private set; }

        /// <summary>Why input isn't working, for the window to show.</summary>
        public string Problem => problem;

        public string BackendName => backend?.Name;

        /// <summary>Tries again to get input going, after setup gave this user access to uinput.</summary>
        public void Reconnect()
        {
            lock (gate)
            {
                backend?.Dispose();
                backend = null;
                Connect();
            }
            Changed?.Invoke();
        }

        void Connect()
        {
            problem = null;
            if (dryRun)
            {
                Status = InputStatus.Ready;
                return;
            }
            string forced = Environment.GetEnvironmentVariable("ROMCON_INPUT"); // "uinput" or "xtest", for testing
            string uinputError = null, xtestError = null;
            bool wantX = forced == "xtest" || (forced != "uinput" && !Desktop.IsWayland);
            if (wantX) backend = XTestBackend.TryCreate(out xtestError);
            if (backend == null && forced != "xtest" && UinputBackend.Accessible) backend = UinputBackend.TryCreate(out uinputError);

            if (backend != null)
            {
                Status = InputStatus.Ready;
                Log.Info("Input goes to the desktop through " + backend.Name + "." + (backend.Keymap == null ? " No X server, so text is typed as on a US keyboard." : ""));
                return;
            }
            if (!UinputBackend.Accessible && uinputError == null && (Desktop.IsWayland || xtestError != null))
            {
                Status = InputStatus.NeedsSetup;
                problem = Desktop.IsWayland
                    ? "Wayland desktops only take input from devices, so RomCon needs to add a virtual mouse and keyboard."
                    : "RomCon couldn't use XTest (" + xtestError + "), so it needs to add a virtual mouse and keyboard.";
                Log.Info("Phones can't control this PC until RomCon may add a virtual mouse and keyboard. Click \"Set up input\" in the RomCon window.");
                return;
            }
            Status = InputStatus.Unavailable;
            problem = uinputError ?? xtestError ?? "No way to send input was found.";
            Log.Info("Phones can't control this PC: " + problem);
        }

        IInputBackend Backend
        {
            get
            {
                lock (gate)
                {
                    if (backend == null && failuresLogged < 3)
                    {
                        failuresLogged++;
                        Log.Info("Input from the phone was dropped: " + (problem ?? "input isn't set up") + ".");
                    }
                    return backend;
                }
            }
        }

        public void Move(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return;
            if (dryRun) { Log.Info("[dry-run] move " + dx + "," + dy); return; }
            Backend?.Move(dx, dy);
        }

        public void Button(int button, bool down)
        {
            if (dryRun) { Log.Info("[dry-run] button " + button + (down ? " down" : " up")); return; }
            int code;
            switch (button)
            {
                case Proto.ButtonLeft: code = Keys.BtnLeft; break;
                case Proto.ButtonRight: code = Keys.BtnRight; break;
                case Proto.ButtonMiddle: code = Keys.BtnMiddle; break;
                case Proto.ButtonBack: code = Keys.BtnSide; break;
                case Proto.ButtonForward: code = Keys.BtnExtra; break;
                default: return;
            }
            Backend?.Button(code, down);
        }

        /// <summary>Wheel deltas in Windows units: 120 is one notch. Positive vertical scrolls up, positive horizontal scrolls right.</summary>
        public void Wheel(int vertical, int horizontal)
        {
            if (dryRun) { Log.Info("[dry-run] wheel " + vertical + "," + horizontal); return; }
            if (vertical != 0 || horizontal != 0) Backend?.Wheel(vertical, horizontal);
        }

        public void Key(ushort vk, bool down)
        {
            if (dryRun) { Log.Info("[dry-run] key 0x" + vk.ToString("X2") + (down ? " down" : " up")); return; }
            var b = Backend;
            if (b == null) return;
            int code = CodeFor(b, vk);
            if (code != 0) b.Key(code, down);
        }

        /// <summary>
        /// Presses the modifiers, taps the key, and releases the modifiers in reverse order. Windows shortcuts this desktop
        /// does differently (Win+Tab for Task view, say) do what they would on Windows instead, unless that's turned off.
        /// </summary>
        public void Tap(ushort vk, int mods)
        {
            if (dryRun) { Log.Info("[dry-run] tap 0x" + vk.ToString("X2") + " mods " + mods); return; }
            if (config.TranslateShortcuts && Shortcuts.TryRun(this, vk, mods)) return;
            var b = Backend;
            if (b == null) return;
            int code = CodeFor(b, vk);
            if (code == 0) return;
            Press(b, ModifierCodes(mods), code);
        }

        /// <summary>A character with modifiers held, e.g. Ctrl + "c", on the key that types it in the PC's layout.</summary>
        public void CharWithMods(char c, int mods)
        {
            if (mods == 0) { Text(c.ToString()); return; }
            if (dryRun) { Log.Info("[dry-run] char '" + c + "' mods " + mods); return; }
            var b = Backend;
            if (b == null) return;
            Keymap.Stroke stroke;
            if (b.Keymap != null && b.Keymap.TryFind(c, out stroke)) { }
            else if (UsLayout.TryFind(c, out stroke)) { }
            else
            {
                Text(c.ToString()); // no key types it: send it without the modifiers
                return;
            }
            var codes = ModifierCodes(mods);
            if (stroke.Shift && (mods & Proto.ModShift) == 0) codes.Add(Keys.LeftShift);
            if (stroke.AltGr) codes.Add(b.Keymap?.AltGrCode ?? Keys.RightAlt);
            Press(b, codes, stroke.Code);
        }

        /// <summary>Types text with the keys of the PC's current layout, so it comes out right whatever the layout is.</summary>
        public void Text(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (dryRun) { Log.Info("[dry-run] text \"" + text.Replace("\n", "\\n") + "\""); return; }
            var b = Backend;
            if (b == null) return;
            int count = 0;
            foreach (Rune rune in text.EnumerateRunes())
            {
                switch (rune.Value)
                {
                    case '\r':
                        continue;
                    case '\n':
                        Press(b, null, Keys.Enter);
                        break;
                    case '\t':
                        Press(b, null, Keys.Tab);
                        break;
                    case '\b':
                        Press(b, null, Keys.Backspace);
                        break;
                    default:
                        TypeChar(b, rune.Value);
                        break;
                }
                // Long pastes overwhelm some apps if delivered in one burst.
                if (++count % 32 == 0) Thread.Sleep(4);
            }
        }

        void TypeChar(IInputBackend b, int cp)
        {
            Keymap.Stroke stroke;
            bool found = b.Keymap != null ? b.Keymap.TryFind(cp, out stroke) : UsLayout.TryFind(cp, out stroke);
            if (found)
            {
                var mods = new List<int>(2);
                if (stroke.Shift) mods.Add(Keys.LeftShift);
                if (stroke.AltGr) mods.Add(b.Keymap?.AltGrCode ?? Keys.RightAlt);
                Press(b, mods, stroke.Code);
                return;
            }
            if (b.TypeUnmapped(cp)) return;
            if (UnicodeEntry(b, cp)) return;
            if (!untypableLogged)
            {
                untypableLogged = true;
                Log.Info("Couldn't type \"" + char.ConvertFromUtf32(cp) + "\": no key types it in this keyboard layout. Characters like that, emoji " +
                         "for one, can only be typed where the desktop's input method takes Ctrl+Shift+U, as GNOME's does.");
            }
        }

        /// <summary>
        /// GNOME's input method (IBus) types any character as Ctrl+Shift+U, its code in hex, then Space. Apps that use it,
        /// which is nearly all of them on GNOME, get the character itself.
        /// </summary>
        bool UnicodeEntry(IInputBackend b, int cp)
        {
            if (!Desktop.HasUnicodeEntry || b.Keymap == null) return false;
            var hex = new List<Keymap.Stroke>();
            foreach (char h in cp.ToString("x"))
            {
                if (!b.Keymap.TryFind(h, out Keymap.Stroke s)) return false;
                hex.Add(s);
            }
            Press(b, new List<int> { Keys.LeftCtrl, Keys.LeftShift }, Keys.U);
            foreach (var s in hex)
            {
                var mods = new List<int>(2);
                if (s.Shift) mods.Add(Keys.LeftShift);
                if (s.AltGr) mods.Add(b.Keymap.AltGrCode);
                Press(b, mods, s.Code);
            }
            Press(b, null, Keys.Space);
            return true;
        }

        public void LockPc()
        {
            if (dryRun) { Log.Info("[dry-run] lock workstation"); return; }
            ThreadPool.QueueUserWorkItem(_ => Session.Lock());
        }

        /// <summary>Holds the modifiers, taps the key, and lets go of the modifiers in reverse.</summary>
        public void PressKeys(params int[] codes)
        {
            if (dryRun) { Log.Info("[dry-run] keys " + string.Join("+", codes)); return; }
            var b = Backend;
            if (b == null || codes.Length == 0) return;
            var mods = new List<int>(codes.Length - 1);
            for (int i = 0; i < codes.Length - 1; i++) mods.Add(codes[i]);
            Press(b, mods, codes[codes.Length - 1]);
        }

        static void Press(IInputBackend b, List<int> mods, int code)
        {
            if (mods != null) foreach (int m in mods) b.Key(m, true);
            b.Key(code, true);
            b.Key(code, false);
            if (mods != null) for (int i = mods.Count - 1; i >= 0; i--) b.Key(mods[i], false);
        }

        static List<int> ModifierCodes(int mods)
        {
            var list = new List<int>(4);
            if ((mods & Proto.ModCtrl) != 0) list.Add(Keys.LeftCtrl);
            if ((mods & Proto.ModAlt) != 0) list.Add(Keys.LeftAlt);
            if ((mods & Proto.ModShift) != 0) list.Add(Keys.LeftShift);
            if ((mods & Proto.ModWin) != 0) list.Add(Keys.LeftMeta);
            return list;
        }

        /// <summary>
        /// The Linux key for a Windows virtual key. Windows finds the letter keys by what they type in the current layout (the
        /// A key of a French keyboard is where a US one has Q), and every other key by its place on the keyboard; so does this.
        /// </summary>
        static int CodeFor(IInputBackend b, ushort vk)
        {
            if (vk >= 'A' && vk <= 'Z' && b.Keymap != null && b.Keymap.TryFindPlain(char.ToLowerInvariant((char)vk), out int code)) return code;
            return Keys.FromVirtualKey(vk);
        }

        public void Dispose()
        {
            lock (gate)
            {
                backend?.Dispose();
                backend = null;
            }
        }
    }

    /// <summary>Per-connection view of the injector that remembers what is held down, so a dropped phone never leaves a key stuck.</summary>
    sealed class InputState
    {
        readonly InputInjector injector;
        readonly HashSet<int> buttons = new HashSet<int>();
        readonly HashSet<ushort> keys = new HashSet<ushort>();
        readonly object gate = new object();

        public InputState(InputInjector injector)
        {
            this.injector = injector;
        }

        public void Button(int button, bool down)
        {
            lock (gate)
            {
                if (down) buttons.Add(button); else buttons.Remove(button);
                injector.Button(button, down);
            }
        }

        public void Key(ushort vk, bool down)
        {
            lock (gate)
            {
                if (down) keys.Add(vk); else keys.Remove(vk);
                injector.Key(vk, down);
            }
        }

        public void ReleaseAll()
        {
            lock (gate)
            {
                foreach (int b in buttons) injector.Button(b, false);
                foreach (ushort k in keys) injector.Key(k, false);
                buttons.Clear();
                keys.Clear();
            }
        }
    }

    /// <summary>
    /// The phone's Windows shortcuts, done the way this desktop does them. Shortcuts that are the same here (Alt+F4, Win+E on
    /// most desktops) are left alone; ones it has no equivalent for are pressed as they are.
    /// </summary>
    static class Shortcuts
    {
        const int Ctrl = Proto.ModCtrl, Alt = Proto.ModAlt, Shift = Proto.ModShift, Win = Proto.ModWin;
        const ushort VK_TAB = 0x09, VK_ESCAPE = 0x1B, VK_D = 0x44, VK_L = 0x4C, VK_R = 0x52, VK_S = 0x53;

        static readonly string[] SystemMonitors =
        {
            "org.gnome.SystemMonitor", "gnome-system-monitor", "gnome-system-monitor-kde", "net.nokyan.Resources", "io.missioncenter.MissionCenter",
            "org.kde.plasma-systemmonitor", "xfce4-taskmanager", "mate-system-monitor", "lxtask", "org.kde.ksysguard",
        };

        public static bool TryRun(InputInjector input, ushort vk, int mods)
        {
            var kind = Desktop.Kind;
            if (vk == VK_L && mods == Win)
            {
                input.LockPc(); // every desktop locks; not all with Super+L
                return true;
            }
            if (vk == VK_R && mods == Win && kind != DesktopKind.Other)
            {
                input.PressKeys(Keys.LeftAlt, Keys.F2); // the run dialog, or KRunner
                return true;
            }
            if (vk == VK_TAB && mods == Win)
            {
                switch (kind)
                {
                    case DesktopKind.Gnome:
                    case DesktopKind.Budgie:
                        input.PressKeys(Keys.LeftMeta); // the Activities overview
                        return true;
                    case DesktopKind.Kde:
                        input.PressKeys(Keys.LeftMeta, Keys.W); // Overview; Meta+Tab switches activities
                        return true;
                    case DesktopKind.Cinnamon:
                        input.PressKeys(Keys.LeftCtrl, Keys.LeftAlt, Keys.Down); // windows on this workspace
                        return true;
                }
                return false;
            }
            if (vk == VK_S && mods == (Win | Shift))
            {
                switch (kind)
                {
                    case DesktopKind.Gnome:
                    case DesktopKind.Budgie:
                        input.PressKeys(Keys.Print); // the screenshot tool, which starts on picking an area
                        return true;
                    case DesktopKind.Cinnamon:
                    case DesktopKind.Xfce:
                    case DesktopKind.Mate:
                        input.PressKeys(Keys.LeftShift, Keys.Print); // a screenshot of an area
                        return true;
                }
                return false; // KDE's Spectacle takes Meta+Shift+S itself
            }
            if (vk == VK_ESCAPE && mods == (Ctrl | Shift))
            {
                if (kind == DesktopKind.Kde)
                {
                    input.PressKeys(Keys.LeftCtrl, Keys.Esc); // System Monitor
                    return true;
                }
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (!Desktop.LaunchFirst(SystemMonitors)) Log.Info("Couldn't find a system monitor to open for Task Manager.");
                });
                return true;
            }
            if (vk == VK_D && mods == Win && kind == DesktopKind.Xfce)
            {
                input.PressKeys(Keys.LeftCtrl, Keys.LeftAlt, Keys.D); // show the desktop
                return true;
            }
            return false;
        }
    }

    /// <summary>A US keyboard, for typing when there's no X server to say what the layout is.</summary>
    static class UsLayout
    {
        static readonly Dictionary<int, Keymap.Stroke> map = Build();

        public static bool TryFind(int cp, out Keymap.Stroke stroke)
        {
            return map.TryGetValue(cp, out stroke);
        }

        static Dictionary<int, Keymap.Stroke> Build()
        {
            var m = new Dictionary<int, Keymap.Stroke>();
            void Row(string plain, string shifted, int[] codes)
            {
                for (int i = 0; i < codes.Length; i++)
                {
                    m[plain[i]] = new Keymap.Stroke { Code = codes[i] };
                    m[shifted[i]] = new Keymap.Stroke { Code = codes[i], Shift = true };
                }
            }
            Row("`1234567890-=", "~!@#$%^&*()_+", new[] { 41, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 });
            Row("qwertyuiop[]\\", "QWERTYUIOP{}|", new[] { 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 43 });
            Row("asdfghjkl;'", "ASDFGHJKL:\"", new[] { 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40 });
            Row("zxcvbnm,./", "ZXCVBNM<>?", new[] { 44, 45, 46, 47, 48, 49, 50, 51, 52, 53 });
            m[' '] = new Keymap.Stroke { Code = Keys.Space };
            return m;
        }
    }

    /// <summary>Linux input codes (linux/input-event-codes.h), and the Windows virtual keys the phone sends mapped onto them.</summary>
    static class Keys
    {
        public const int Esc = 1, Backspace = 14, Tab = 15, Enter = 28, LeftCtrl = 29, LeftShift = 42, LeftAlt = 56, Space = 57;
        public const int D = 32, U = 22, W = 17, F2 = 60, Down = 108, Print = 99, RightAlt = 100, LeftMeta = 125;
        public const int MaxCode = 248; // KEY_MICMUTE, the last keyboard key; buttons start at 0x100
        public const int BtnLeft = 0x110, BtnRight = 0x111, BtnMiddle = 0x112, BtnSide = 0x113, BtnExtra = 0x114;

        static readonly Dictionary<ushort, int> byVk = new Dictionary<ushort, int>
        {
            [0x08] = 14,  // Backspace
            [0x09] = 15,  // Tab
            [0x0C] = 76,  // Clear (number pad 5)
            [0x0D] = 28,  // Enter
            [0x10] = 42, [0x11] = 29, [0x12] = 56, // Shift, Ctrl, Alt
            [0x13] = 119, // Pause
            [0x14] = 58,  // Caps Lock
            [0x1B] = 1,   // Esc
            [0x20] = 57,  // Space
            [0x21] = 104, [0x22] = 109, [0x23] = 107, [0x24] = 102, // Page Up, Page Down, End, Home
            [0x25] = 105, [0x26] = 103, [0x27] = 106, [0x28] = 108, // arrows
            [0x2C] = 99,  // Print Screen
            [0x2D] = 110, [0x2E] = 111, // Insert, Delete
            [0x30] = 11, [0x31] = 2, [0x32] = 3, [0x33] = 4, [0x34] = 5, [0x35] = 6, [0x36] = 7, [0x37] = 8, [0x38] = 9, [0x39] = 10,
            [0x41] = 30, [0x42] = 48, [0x43] = 46, [0x44] = 32, [0x45] = 18, [0x46] = 33, [0x47] = 34, [0x48] = 35, [0x49] = 23,
            [0x4A] = 36, [0x4B] = 37, [0x4C] = 38, [0x4D] = 50, [0x4E] = 49, [0x4F] = 24, [0x50] = 25, [0x51] = 16, [0x52] = 19,
            [0x53] = 31, [0x54] = 20, [0x55] = 22, [0x56] = 47, [0x57] = 17, [0x58] = 45, [0x59] = 21, [0x5A] = 44,
            [0x5B] = 125, [0x5C] = 126, [0x5D] = 127, // left and right Windows (Super), Menu
            [0x60] = 82, [0x61] = 79, [0x62] = 80, [0x63] = 81, [0x64] = 75, [0x65] = 76, [0x66] = 77, [0x67] = 71, [0x68] = 72, [0x69] = 73,
            [0x6A] = 55, [0x6B] = 78, [0x6C] = 121, [0x6D] = 74, [0x6E] = 83, [0x6F] = 98, // number pad * + , - . /
            [0x70] = 59, [0x71] = 60, [0x72] = 61, [0x73] = 62, [0x74] = 63, [0x75] = 64, [0x76] = 65, [0x77] = 66, [0x78] = 67, [0x79] = 68,
            [0x7A] = 87, [0x7B] = 88, // F11, F12
            [0x7C] = 183, [0x7D] = 184, [0x7E] = 185, [0x7F] = 186, [0x80] = 187, [0x81] = 188,
            [0x82] = 189, [0x83] = 190, [0x84] = 191, [0x85] = 192, [0x86] = 193, [0x87] = 194, // F13 to F24
            [0x90] = 69, [0x91] = 70, // Num Lock, Scroll Lock
            [0xA0] = 42, [0xA1] = 54, [0xA2] = 29, [0xA3] = 97, [0xA4] = 56, [0xA5] = 100, // left and right Shift, Ctrl, Alt
            [0xA6] = 158, [0xA7] = 159, [0xA8] = 173, [0xA9] = 128, [0xAA] = 217, [0xAB] = 156, [0xAC] = 172, // browser keys
            [0xAD] = 113, [0xAE] = 114, [0xAF] = 115, // Mute, Volume down, Volume up
            [0xB0] = 163, [0xB1] = 165, [0xB2] = 166, [0xB3] = 164, // Next, Previous, Stop, Play/Pause
            [0xB4] = 155, [0xB5] = 226, [0xB6] = 157, [0xB7] = 140, // Mail, Media, My computer, Calculator
            [0xBA] = 39, [0xBB] = 13, [0xBC] = 51, [0xBD] = 12, [0xBE] = 52, [0xBF] = 53, [0xC0] = 41, // ; = , - . / `
            [0xDB] = 26, [0xDC] = 43, [0xDD] = 27, [0xDE] = 40, // [ \ ] '
            [0xE2] = 86,  // the extra key by the left Shift on European keyboards
        };

        /// <summary>The key at the place the Windows key sits on a US keyboard; 0 for keys Linux doesn't have.</summary>
        public static int FromVirtualKey(ushort vk)
        {
            return byVk.TryGetValue(vk, out int code) ? code : 0;
        }
    }
}
