using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RomCon
{
    /// <summary>
    /// RomCon's own connection to the X server: the real one in an X11 session, or the Xwayland every Wayland desktop runs
    /// for older apps (RomCon's window is one of them). It reads the keyboard layout, sends XTest input in an X11 session,
    /// and reads and switches virtual desktops. Xlib is not thread-safe, so every call goes through <see cref="Use"/>.
    /// </summary>
    sealed class XDisplay
    {
        static readonly object openGate = new object();
        static XDisplay shared;
        static bool tried;

        readonly object gate = new object();
        public readonly IntPtr Handle;
        public readonly IntPtr Root;

        XDisplay(IntPtr handle)
        {
            Handle = handle;
            Root = X.XDefaultRootWindow(handle);
        }

        /// <summary>The connection, opened the first time it's needed. Null without an X server.</summary>
        public static XDisplay Shared
        {
            get
            {
                lock (openGate)
                {
                    if (tried) return shared;
                    tried = true;
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) return null;
                    try
                    {
                        IntPtr handle = X.XOpenDisplay(IntPtr.Zero);
                        if (handle != IntPtr.Zero) shared = new XDisplay(handle);
                    }
                    catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
                    {
                        Log.Info("Couldn't load Xlib: " + ex.Message);
                    }
                    return shared;
                }
            }
        }

        public T Use<T>(Func<IntPtr, T> action)
        {
            lock (gate) return action(Handle);
        }

        public void Use(Action<IntPtr> action)
        {
            lock (gate) action(Handle);
        }

        public IntPtr Atom(string name)
        {
            lock (gate) return X.XInternAtom(Handle, name, 0);
        }

        /// <summary>A CARDINAL property of the root window, or -1 if it isn't set.</summary>
        public long RootCardinal(string property)
        {
            lock (gate)
            {
                IntPtr atom = X.XInternAtom(Handle, property, 1);
                if (atom == IntPtr.Zero) return -1;
                int status = X.XGetWindowProperty(Handle, Root, atom, 0, 1, 0, X.XA_CARDINAL,
                    out IntPtr type, out int format, out nuint count, out _, out IntPtr data);
                try
                {
                    if (status != 0 || type != X.XA_CARDINAL || format != 32 || count < 1 || data == IntPtr.Zero) return -1;
                    return Marshal.ReadIntPtr(data).ToInt64(); // format 32 comes back as C longs
                }
                finally
                {
                    if (data != IntPtr.Zero) X.XFree(data);
                }
            }
        }

        /// <summary>Asks the window manager, as EWMH has it, to show desktop <paramref name="index"/>.</summary>
        public void RequestDesktop(int index)
        {
            lock (gate)
            {
                var ev = new X.XClientMessageEvent
                {
                    type = X.ClientMessage,
                    send_event = 1,
                    display = Handle,
                    window = Root,
                    message_type = X.XInternAtom(Handle, "_NET_CURRENT_DESKTOP", 0),
                    format = 32,
                    l0 = index,
                    l1 = 0, // CurrentTime
                };
                X.XSendEvent(Handle, Root, 0, X.SubstructureRedirectMask | X.SubstructureNotifyMask, ref ev);
                X.XFlush(Handle);
            }
        }

        /// <summary>Sets a string property on one of RomCon's own windows.</summary>
        public void SetWindowString(IntPtr window, string property, string value)
        {
            lock (gate)
            {
                IntPtr atom = X.XInternAtom(Handle, property, 0);
                IntPtr utf8 = X.XInternAtom(Handle, "UTF8_STRING", 0);
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                X.XChangeProperty(Handle, window, atom, utf8, 8, X.PropModeReplace, bytes, bytes.Length);
                X.XFlush(Handle);
            }
        }
    }

    /// <summary>
    /// What the keyboard types: which key, with Shift or AltGr, gives each character in the layout the desktop is using now.
    /// Read from the X server, which in a Wayland session is Xwayland, kept in step with the compositor's layout.
    /// </summary>
    sealed class Keymap
    {
        public struct Stroke
        {
            public int Code;   // Linux key code (X key code - 8)
            public bool Shift;
            public bool AltGr;
        }

        const int MaxAge = 1500; // ms; the user may switch layouts at any time

        readonly XDisplay display;
        readonly Dictionary<int, Stroke> byChar = new Dictionary<int, Stroke>();
        readonly List<int> freeCodes = new List<int>();
        int altGrCode = Keys.RightAlt;
        long builtAt = long.MinValue;
        int builtGroup = -1;

        public Keymap(XDisplay display)
        {
            this.display = display;
        }

        /// <summary>The key that types this character in the current layout, preferring the fewest modifiers.</summary>
        public bool TryFind(int codepoint, out Stroke stroke)
        {
            lock (byChar)
            {
                Refresh();
                return byChar.TryGetValue(codepoint, out stroke);
            }
        }

        /// <summary>The key that types this letter or digit, unshifted, in the current layout.</summary>
        public bool TryFindPlain(int codepoint, out int code)
        {
            code = 0;
            if (!TryFind(codepoint, out Stroke s) || s.Shift || s.AltGr) return false;
            code = s.Code;
            return true;
        }

        public int AltGrCode
        {
            get { lock (byChar) { Refresh(); return altGrCode; } }
        }

        /// <summary>An X key code with nothing on it, for typing a character the layout doesn't have; 0 if there is none.</summary>
        public int FreeXCode()
        {
            lock (byChar)
            {
                Refresh();
                // The highest: those are the least likely to be on a real keyboard.
                return freeCodes.Count > 0 ? freeCodes[freeCodes.Count - 1] : 0;
            }
        }

        void Refresh()
        {
            long now = Environment.TickCount64;
            int group = display.Use(d => X.XkbGetState(d, X.XkbUseCoreKbd, out X.XkbStateRec state) == 0 ? state.group : 0);
            if (group == builtGroup && now - builtAt < MaxAge) return;
            builtAt = now;
            builtGroup = group;
            byChar.Clear();
            freeCodes.Clear();
            display.Use(d =>
            {
                X.XDisplayKeycodes(d, out int min, out int max);
                // Fewest modifiers first, and the main keys before the number pad, so '7' is the top row's 7.
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int level = 0; level < 4; level++)
                    {
                        for (int xcode = min; xcode <= max; xcode++)
                        {
                            ulong first = (ulong)X.XkbKeycodeToKeysym(d, (byte)xcode, group, 0);
                            bool keypad = first >= 0xFF80 && first <= 0xFFBD;
                            if (keypad != (pass == 1)) continue;
                            ulong keysym = level == 0 ? first : (ulong)X.XkbKeycodeToKeysym(d, (byte)xcode, group, level);
                            if (level == 0 && first == 0)
                            {
                                bool empty = true;
                                for (int l = 1; l < 4 && empty; l++) empty = X.XkbKeycodeToKeysym(d, (byte)xcode, group, l) == IntPtr.Zero;
                                if (empty && pass == 0) freeCodes.Add(xcode);
                            }
                            if (keysym == 0) continue;
                            if (keysym == 0xFE03) altGrCode = xcode - 8; // ISO_Level3_Shift
                            int cp = KeysymToCodepoint(keysym);
                            if (cp <= 0 || byChar.ContainsKey(cp)) continue;
                            byChar[cp] = new Stroke { Code = xcode - 8, Shift = (level & 1) != 0, AltGr = level >= 2 };
                        }
                    }
                }
            });
        }

        static bool xkbcommon = true;

        public static int KeysymToCodepoint(ulong keysym)
        {
            if ((keysym >= 0x20 && keysym <= 0x7E) || (keysym >= 0xA0 && keysym <= 0xFF)) return (int)keysym;
            if ((keysym & 0xFF000000) == 0x01000000) return (int)(keysym & 0xFFFFFF);
            if (!xkbcommon) return 0;
            try
            {
                return (int)X.xkb_keysym_to_utf32((uint)keysym);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                xkbcommon = false; // only Latin-1 and Unicode keysyms then; others are typed the fallback way
                return 0;
            }
        }

        public static ulong CodepointToKeysym(int cp)
        {
            if ((cp >= 0x20 && cp <= 0x7E) || (cp >= 0xA0 && cp <= 0xFF)) return (ulong)cp;
            return 0x01000000UL | (uint)cp;
        }
    }

    /// <summary>Pointer and keyboard input through the X server's XTest extension. Only in an X11 session: under Wayland it would reach X apps alone.</summary>
    sealed class XTestBackend : IInputBackend
    {
        readonly XDisplay display;
        readonly Keymap keymap;
        int wheelV, wheelH;
        Timer restore;
        int remapped; // the X key code currently borrowed for a character the layout lacks

        XTestBackend(XDisplay display)
        {
            this.display = display;
            keymap = new Keymap(display);
        }

        public static XTestBackend TryCreate(out string error)
        {
            error = null;
            var display = XDisplay.Shared;
            if (display == null)
            {
                error = "No X server.";
                return null;
            }
            try
            {
                bool ok = display.Use(d => X.XTestQueryExtension(d, out _, out _, out _, out _) != 0);
                if (!ok)
                {
                    error = "The X server has no XTest extension.";
                    return null;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                error = "libXtst isn't installed.";
                return null;
            }
            return new XTestBackend(display);
        }

        public string Name => "XTest";

        public Keymap Keymap => keymap;

        public void Move(int dx, int dy)
        {
            display.Use(d =>
            {
                X.XTestFakeRelativeMotionEvent(d, dx, dy, 0);
                X.XFlush(d);
            });
        }

        public void Button(int code, bool down)
        {
            int button;
            switch (code)
            {
                case Keys.BtnLeft: button = 1; break;
                case Keys.BtnMiddle: button = 2; break;
                case Keys.BtnRight: button = 3; break;
                case Keys.BtnSide: button = 8; break;
                case Keys.BtnExtra: button = 9; break;
                default: return;
            }
            display.Use(d =>
            {
                X.XTestFakeButtonEvent(d, (uint)button, down ? 1 : 0, 0);
                X.XFlush(d);
            });
        }

        /// <summary>X only scrolls in whole notches (buttons 4 to 7), so smaller amounts add up until they make one.</summary>
        public void Wheel(int vertical, int horizontal)
        {
            display.Use(d =>
            {
                wheelV += vertical;
                wheelH += horizontal;
                while (Math.Abs(wheelV) >= 120)
                {
                    uint b = wheelV > 0 ? 4u : 5u;
                    X.XTestFakeButtonEvent(d, b, 1, 0);
                    X.XTestFakeButtonEvent(d, b, 0, 0);
                    wheelV -= Math.Sign(wheelV) * 120;
                }
                while (Math.Abs(wheelH) >= 120)
                {
                    uint b = wheelH > 0 ? 7u : 6u;
                    X.XTestFakeButtonEvent(d, b, 1, 0);
                    X.XTestFakeButtonEvent(d, b, 0, 0);
                    wheelH -= Math.Sign(wheelH) * 120;
                }
                X.XFlush(d);
            });
        }

        public void Key(int code, bool down)
        {
            display.Use(d =>
            {
                X.XTestFakeKeyEvent(d, (uint)(code + 8), down ? 1 : 0, 0);
                X.XFlush(d);
            });
        }

        /// <summary>Types a character no key has, the way xdotool does: put it on a spare key for a moment and press that.</summary>
        public bool TypeUnmapped(int codepoint)
        {
            int xcode = keymap.FreeXCode();
            if (xcode == 0) return false;
            ulong keysym = Keymap.CodepointToKeysym(codepoint);
            display.Use(d =>
            {
                restore?.Dispose();
                var syms = new IntPtr[] { (IntPtr)(long)keysym, (IntPtr)(long)keysym };
                X.XChangeKeyboardMapping(d, xcode, 2, syms, 1);
                X.XSync(d, 0);
                X.XTestFakeKeyEvent(d, (uint)xcode, 1, 0);
                X.XTestFakeKeyEvent(d, (uint)xcode, 0, 0);
                X.XSync(d, 0);
                remapped = xcode;
                // Put the key back once apps have read the press with the borrowed character.
                restore = new Timer(_ => Restore(), null, 200, Timeout.Infinite);
            });
            return true;
        }

        void Restore()
        {
            display.Use(d =>
            {
                if (remapped == 0) return;
                var syms = new IntPtr[] { IntPtr.Zero, IntPtr.Zero };
                X.XChangeKeyboardMapping(d, remapped, 2, syms, 1);
                X.XFlush(d);
                remapped = 0;
            });
        }

        public void Dispose()
        {
            restore?.Dispose();
            Restore();
        }
    }

    static class X
    {
        const string LibX11 = "libX11.so.6";
        const string LibXtst = "libXtst.so.6";
        const string LibXkbCommon = "libxkbcommon.so.0";

        public static readonly IntPtr XA_CARDINAL = (IntPtr)6;
        public const int ClientMessage = 33;
        public const int PropModeReplace = 0;
        public const uint XkbUseCoreKbd = 0x0100;
        public static readonly IntPtr SubstructureNotifyMask = (IntPtr)(1L << 19);
        public static readonly IntPtr SubstructureRedirectMask = (IntPtr)(1L << 20);

        [StructLayout(LayoutKind.Sequential)]
        public struct XClientMessageEvent
        {
            public int type;
            public nuint serial;
            public int send_event;
            public IntPtr display;
            public IntPtr window;
            public IntPtr message_type;
            public int format;
            public nint l0, l1, l2, l3, l4;
            // XEvent is 24 longs; the rest is padding.
            public nint pad0, pad1, pad2, pad3, pad4, pad5, pad6, pad7, pad8, pad9, pad10, pad11;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XkbStateRec
        {
            public byte group;
            public byte locked_group;
            public ushort base_group;
            public ushort latched_group;
            public byte mods, base_mods, latched_mods, locked_mods, compat_state;
            public byte grab_mods, compat_grab_mods, lookup_mods, compat_lookup_mods;
            public ushort ptr_buttons;
        }

        [DllImport(LibX11)] public static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport(LibX11)] public static extern IntPtr XDefaultRootWindow(IntPtr display);
        [DllImport(LibX11)] public static extern IntPtr XInternAtom(IntPtr display, string name, int onlyIfExists);
        [DllImport(LibX11)] public static extern int XFlush(IntPtr display);
        [DllImport(LibX11)] public static extern int XSync(IntPtr display, int discard);
        [DllImport(LibX11)] public static extern int XFree(IntPtr data);

        [DllImport(LibX11)]
        public static extern int XGetWindowProperty(IntPtr display, IntPtr window, IntPtr property, nint offset, nint length, int delete,
            IntPtr reqType, out IntPtr actualType, out int actualFormat, out nuint count, out nuint bytesAfter, out IntPtr data);

        [DllImport(LibX11)]
        public static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode, byte[] data, int count);

        [DllImport(LibX11)] public static extern int XSendEvent(IntPtr display, IntPtr window, int propagate, IntPtr mask, ref XClientMessageEvent ev);
        [DllImport(LibX11)] public static extern int XDisplayKeycodes(IntPtr display, out int min, out int max);
        [DllImport(LibX11)] public static extern int XChangeKeyboardMapping(IntPtr display, int firstCode, int symsPerCode, IntPtr[] keysyms, int codes);
        [DllImport(LibX11)] public static extern IntPtr XkbKeycodeToKeysym(IntPtr display, byte keycode, int group, int level);
        [DllImport(LibX11)] public static extern int XkbGetState(IntPtr display, uint deviceSpec, out XkbStateRec state);

        [DllImport(LibXtst)] public static extern int XTestQueryExtension(IntPtr display, out int eventBase, out int errorBase, out int major, out int minor);
        [DllImport(LibXtst)] public static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, int isPress, nuint delay);
        [DllImport(LibXtst)] public static extern int XTestFakeButtonEvent(IntPtr display, uint button, int isPress, nuint delay);
        [DllImport(LibXtst)] public static extern int XTestFakeRelativeMotionEvent(IntPtr display, int dx, int dy, nuint delay);

        [DllImport(LibXkbCommon)] public static extern uint xkb_keysym_to_utf32(uint keysym);
    }
}
