using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace RomCon.Tests
{
    /// <summary>A test that needs an X server to type into. CI runs these under xvfb-run.</summary>
    sealed class X11FactAttribute : FactAttribute
    {
        public X11FactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) Skip = "needs an X server; run under xvfb-run";
        }
    }

    /// <summary>Types with RomCon's own code into a window, and reads there what arrived. Needs setxkbmap.</summary>
    [Collection("X server")]
    public class TypingTests
    {
        [X11Fact]
        public void TypesWhatTheLayoutHas() => Types("us", "Hello, World! {[<|>]} ~`@#$%^&*()_+\"");

        [X11Fact]
        public void TypesOtherAlphabetsOnAUsLayout()
        {
            Types("us", "Привет, как дела? Всё хорошо");
            Types("us", "Žluťoučký kůň café naïve ñ ß € Łódź");
            Types("us", "Γειά שלום 日本語 😀🎉");
        }

        [X11Fact]
        public void TypesMoreCharactersThanThereAreSpareKeys()
        {
            var text = new StringBuilder();
            for (int i = 0; i < 300; i++) text.Append((char)(0x4E00 + i * 7));
            Types("us", text.ToString());
        }

        [X11Fact]
        public void FollowsTheLayout()
        {
            Types("de", "Übung zyz ß @€ {}");
            Types("ru", "Привет Hello");
            Types("fr", "élève 123 !?");
        }

        [X11Fact]
        public void CapsLockOnThePcMakesNoDifference()
        {
            CapsLock(true);
            try
            {
                Types("us", "Hello World 123! é Привет");
                Types("de", "Übung ß Öl");
            }
            finally
            {
                CapsLock(false);
            }
        }

        static void Types(string layout, string text)
        {
            using (var p = Process.Start("setxkbmap", layout))
            {
                p.WaitForExit();
                Assert.Equal(0, p.ExitCode);
            }
            using var folder = new TestFolder();
            using var receiver = new Receiver();
            Environment.SetEnvironmentVariable("ROMCON_INPUT", "xtest");
            using var injector = new InputInjector(false, Config.Load(folder.Dir));
            Assert.Equal("XTest", injector.BackendName);
            injector.Text(text);
            Assert.Equal(text, receiver.Read(text.Length));
        }

        static void CapsLock(bool on)
        {
            IntPtr display = X.XOpenDisplay(IntPtr.Zero);
            XkbLockModifiers(display, X.XkbUseCoreKbd, X.LockMask, on ? X.LockMask : 0);
            X.XSync(display, 0);
            XCloseDisplay(display);
        }

        /// <summary>A program slow to read its keys, as a busy one is: that's what loses characters if a key is reused too soon.</summary>
        sealed class Receiver : IDisposable
        {
            const int SlowMs = 3;
            readonly IntPtr display;
            readonly StringBuilder got = new StringBuilder();
            readonly Task reading;
            volatile bool done;

            public Receiver()
            {
                display = X.XOpenDisplay(IntPtr.Zero);
                IntPtr window = XCreateSimpleWindow(display, X.XDefaultRootWindow(display), 0, 0, 100, 100, 0, UIntPtr.Zero, UIntPtr.Zero);
                XSelectInput(display, window, (IntPtr)(1 | 1 << 17)); // key presses, and hearing when the window is up
                XMapWindow(display, window);
                X.XSync(display, 0);
                Thread.Sleep(50);
                XSetInputFocus(display, window, 1, UIntPtr.Zero);
                X.XSync(display, 0);
                // Xlib reads the keyboard, and asks to hear of changes to it, at the first key it looks up. In any program that has
                // been typed into before, that has already happened.
                var key = new X.XKeyEvent { type = X.KeyPress, display = display, keycode = 38 };
                X.XLookupString(ref key, new byte[32], 32, out _, IntPtr.Zero);
                X.XSync(display, 0);
                reading = Task.Run(Run);
            }

            void Run()
            {
                while (!done)
                {
                    if (X.XPending(display) == 0)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    XNextEvent(display, out KeyEvent e);
                    if (e.Key.type == MappingNotify) XRefreshKeyboardMapping(ref e);
                    if (e.Key.type != X.KeyPress) continue;
                    X.XLookupString(ref e.Key, new byte[32], 32, out IntPtr keysym, IntPtr.Zero);
                    uint cp = X.xkb_keysym_to_utf32((uint)(long)keysym);
                    if (cp != 0) lock (got) got.Append(char.ConvertFromUtf32((int)cp));
                    Thread.Sleep(SlowMs);
                }
            }

            /// <summary>Waits for that much text, and a little longer in case there's more than there should be.</summary>
            public string Read(int length)
            {
                for (int i = 0; i < 500; i++)
                {
                    lock (got) if (got.Length >= length) break;
                    Thread.Sleep(10);
                }
                Thread.Sleep(50);
                lock (got) return got.ToString();
            }

            public void Dispose()
            {
                done = true;
                reading.Wait();
                XCloseDisplay(display);
            }
        }

        const int MappingNotify = 34;

        /// <summary>An XEvent, which has room for 24 longs, read as a key event.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 192)]
        struct KeyEvent
        {
            [FieldOffset(0)] public X.XKeyEvent Key;
        }

        [DllImport("libX11.so.6")] static extern int XCloseDisplay(IntPtr display);
        [DllImport("libX11.so.6")] static extern IntPtr XCreateSimpleWindow(IntPtr display, IntPtr parent, int x, int y, uint width, uint height, uint border, UIntPtr borderColor, UIntPtr background);
        [DllImport("libX11.so.6")] static extern int XSelectInput(IntPtr display, IntPtr window, IntPtr mask);
        [DllImport("libX11.so.6")] static extern int XMapWindow(IntPtr display, IntPtr window);
        [DllImport("libX11.so.6")] static extern int XSetInputFocus(IntPtr display, IntPtr window, int revert, UIntPtr time);
        [DllImport("libX11.so.6")] static extern int XNextEvent(IntPtr display, out KeyEvent ev);
        [DllImport("libX11.so.6")] static extern int XRefreshKeyboardMapping(ref KeyEvent ev);
        [DllImport("libX11.so.6")] static extern int XkbLockModifiers(IntPtr display, uint deviceSpec, uint affect, uint values);
    }
}
