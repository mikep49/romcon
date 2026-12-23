using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RomCon
{
    /// <summary>
    /// A virtual mouse and keyboard made with the kernel's uinput. The desktop sees them as two more devices plugged in, so
    /// they work under Wayland, which lets no program fake input, and on the lock screen. Making them needs write access to
    /// /dev/uinput, which RomCon's setup gives the signed-in user (see <see cref="InputSetup"/>).
    /// </summary>
    sealed class UinputBackend : IInputBackend
    {
        public const string DevicePath = "/dev/uinput";

        readonly UinputDevice mouse, keyboard;
        readonly Keymap keymap;
        readonly object gate = new object();
        int wheelV, wheelH; // hi-res wheel units not yet sent as whole notches

        UinputBackend(UinputDevice mouse, UinputDevice keyboard)
        {
            this.mouse = mouse;
            this.keyboard = keyboard;
            var display = XDisplay.Shared;
            if (display != null) keymap = new Keymap(display);
        }

        public string Name => "uinput";

        public Keymap Keymap => keymap;

        /// <summary>
        /// On Wayland the X server only hears of Caps Lock while an X program has the keyboard, so there this goes by the light
        /// on the keyboard. One without a light counts as off.
        /// </summary>
        public bool CapsLock => keymap != null && !Desktop.IsWayland ? keymap.CapsLock : CapsLockLight("/sys/class/leds");

        internal static bool CapsLockLight(string leds)
        {
            try
            {
                foreach (string led in Directory.EnumerateFileSystemEntries(leds, "*::capslock"))
                {
                    if (File.ReadAllText(Path.Combine(led, "brightness")).Trim() != "0") return true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
            return false;
        }

        /// <summary>Whether this user may create uinput devices.</summary>
        public static bool Accessible
        {
            get
            {
                if (!File.Exists(DevicePath)) return false;
                return Libc.access(DevicePath, Libc.W_OK) == 0;
            }
        }

        public static UinputBackend TryCreate(out string error)
        {
            error = null;
            UinputDevice mouse = null, keyboard = null;
            try
            {
                mouse = UinputDevice.Create("RomCon mouse", 1, d =>
                {
                    d.Enable(Ev.Key);
                    for (int b = Keys.BtnLeft; b <= Keys.BtnExtra; b++) d.EnableKey(b);
                    d.Enable(Ev.Rel);
                    foreach (int r in new[] { Rel.X, Rel.Y, Rel.Wheel, Rel.HWheel, Rel.WheelHiRes, Rel.HWheelHiRes }) d.EnableRel(r);
                });
                keyboard = UinputDevice.Create("RomCon keyboard", 2, d =>
                {
                    d.Enable(Ev.Key);
                    for (int k = 1; k <= Keys.MaxCode; k++) d.EnableKey(k);
                });
                return new UinputBackend(mouse, keyboard);
            }
            catch (IOException ex)
            {
                mouse?.Dispose();
                keyboard?.Dispose();
                error = ex.Message;
                return null;
            }
        }

        public void Move(int dx, int dy)
        {
            lock (gate) mouse.Send(Ev.Rel, Rel.X, dx, Ev.Rel, Rel.Y, dy);
        }

        public void Button(int code, bool down)
        {
            lock (gate) mouse.Send(Ev.Key, code, down ? 1 : 0);
        }

        /// <summary>
        /// Wheel units as Windows counts them, 120 a notch, which is also how Linux counts its high-resolution wheel. Like a
        /// real mouse with a free-spinning wheel, the device sends those and a whole notch each time they add up to one.
        /// </summary>
        public void Wheel(int vertical, int horizontal)
        {
            lock (gate)
            {
                Span<InputEvent> events = stackalloc InputEvent[5];
                int n = 0;
                if (vertical != 0)
                {
                    events[n++] = new InputEvent(Ev.Rel, Rel.WheelHiRes, vertical);
                    wheelV += vertical;
                    int notches = wheelV / 120;
                    if (notches != 0)
                    {
                        events[n++] = new InputEvent(Ev.Rel, Rel.Wheel, notches);
                        wheelV -= notches * 120;
                    }
                }
                if (horizontal != 0)
                {
                    events[n++] = new InputEvent(Ev.Rel, Rel.HWheelHiRes, horizontal);
                    wheelH += horizontal;
                    int notches = wheelH / 120;
                    if (notches != 0)
                    {
                        events[n++] = new InputEvent(Ev.Rel, Rel.HWheel, notches);
                        wheelH -= notches * 120;
                    }
                }
                if (n > 0) mouse.Send(events.Slice(0, n));
            }
        }

        public void Key(int code, bool down)
        {
            if (code <= 0 || code > Keys.MaxCode) return;
            lock (gate) keyboard.Send(Ev.Key, code, down ? 1 : 0);
        }

        public bool TypeUnmapped(int codepoint, bool capsLock)
        {
            return false; // keys only; see InputInjector for what happens instead
        }

        public void Dispose()
        {
            lock (gate)
            {
                mouse.Dispose();
                keyboard.Dispose();
            }
        }
    }

    /// <summary>One uinput device.</summary>
    sealed class UinputDevice : IDisposable
    {
        // From linux/uinput.h.
        const uint UI_DEV_CREATE = 0x5501;
        const uint UI_DEV_DESTROY = 0x5502;
        const uint UI_DEV_SETUP = 0x405C5503;
        const uint UI_SET_EVBIT = 0x40045564;
        const uint UI_SET_KEYBIT = 0x40045565;
        const uint UI_SET_RELBIT = 0x40045566;
        const ushort BUS_VIRTUAL = 0x06;

        int fd;

        UinputDevice(int fd)
        {
            this.fd = fd;
        }

        public static UinputDevice Create(string name, ushort product, Action<UinputDevice> configure)
        {
            int fd = Libc.open(UinputBackend.DevicePath, Libc.O_WRONLY | Libc.O_NONBLOCK | Libc.O_CLOEXEC);
            if (fd < 0) throw new IOException("Couldn't open " + UinputBackend.DevicePath + ": " + Libc.Error());
            var device = new UinputDevice(fd);
            try
            {
                configure(device);
                var setup = new UinputSetup { bustype = BUS_VIRTUAL, vendor = 0x524D, product = product, version = 1 };
                byte[] bytes = Encoding.ASCII.GetBytes(name);
                unsafe
                {
                    for (int i = 0; i < bytes.Length && i < 79; i++) setup.name[i] = bytes[i];
                }
                if (Libc.ioctl(fd, UI_DEV_SETUP, ref setup) < 0) throw new IOException("Couldn't set up " + name + ": " + Libc.Error());
                if (Libc.ioctl(fd, UI_DEV_CREATE, 0) < 0) throw new IOException("Couldn't create " + name + ": " + Libc.Error());
                return device;
            }
            catch
            {
                device.Dispose();
                throw;
            }
        }

        public void Enable(ushort type) => Check(Libc.ioctl(fd, UI_SET_EVBIT, type));
        public void EnableKey(int code) => Check(Libc.ioctl(fd, UI_SET_KEYBIT, code));
        public void EnableRel(int code) => Check(Libc.ioctl(fd, UI_SET_RELBIT, code));

        static void Check(int result)
        {
            if (result < 0) throw new IOException("uinput refused a setting: " + Libc.Error());
        }

        public void Send(ushort type, int code, int value)
        {
            Span<InputEvent> events = stackalloc InputEvent[1];
            events[0] = new InputEvent(type, code, value);
            Send(events);
        }

        public void Send(ushort type1, int code1, int value1, ushort type2, int code2, int value2)
        {
            Span<InputEvent> events = stackalloc InputEvent[2];
            events[0] = new InputEvent(type1, code1, value1);
            events[1] = new InputEvent(type2, code2, value2);
            Send(events);
        }

        /// <summary>Writes the events and the report that ends them, in one go so they arrive together.</summary>
        public unsafe void Send(ReadOnlySpan<InputEvent> events)
        {
            if (fd < 0) return;
            Span<InputEvent> all = stackalloc InputEvent[events.Length + 1];
            events.CopyTo(all);
            all[events.Length] = new InputEvent(Ev.Syn, 0, 0);
            fixed (InputEvent* p = all)
            {
                nint size = all.Length * sizeof(InputEvent);
                Libc.write(fd, p, size);
            }
        }

        public void Dispose()
        {
            if (fd < 0) return;
            Libc.ioctl(fd, UI_DEV_DESTROY, 0);
            Libc.close(fd);
            fd = -1;
        }

        [StructLayout(LayoutKind.Sequential)]
        unsafe struct UinputSetup
        {
            public ushort bustype, vendor, product, version;
            public fixed byte name[80];
            public uint ff_effects_max;
        }
    }

    /// <summary>struct input_event: a time the kernel fills in, then type, code and value.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct InputEvent
    {
        public nint Seconds, Microseconds;
        public ushort Type, Code;
        public int Value;

        public InputEvent(ushort type, int code, int value)
        {
            Seconds = 0;
            Microseconds = 0;
            Type = type;
            Code = (ushort)code;
            Value = value;
        }
    }

    static class Ev
    {
        public const ushort Syn = 0, Key = 1, Rel = 2;
    }

    static class Rel
    {
        public const int X = 0, Y = 1, HWheel = 6, Wheel = 8, WheelHiRes = 11, HWheelHiRes = 12;
    }

    static unsafe class Libc
    {
        public const int O_WRONLY = 1, O_NONBLOCK = 0x800, O_CLOEXEC = 0x80000;
        public const int W_OK = 2;

        [DllImport("libc", SetLastError = true)] public static extern int open(string path, int flags);
        [DllImport("libc", SetLastError = true)] public static extern int close(int fd);
        [DllImport("libc", SetLastError = true)] public static extern int access(string path, int mode);
        [DllImport("libc", SetLastError = true)] public static extern nint write(int fd, void* buffer, nint count);
        [DllImport("libc", SetLastError = true)] public static extern int ioctl(int fd, nuint request, int value);
        [DllImport("libc", SetLastError = true)] static extern int ioctl(int fd, nuint request, void* value);
        [DllImport("libc")] public static extern uint geteuid();

        public static int ioctl<T>(int fd, nuint request, ref T value) where T : unmanaged
        {
            fixed (T* p = &value) return ioctl(fd, request, p);
        }

        public static string Error()
        {
            return Marshal.GetLastPInvokeErrorMessage();
        }
    }
}
