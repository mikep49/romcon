using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using static RomCon.Native;

namespace RomCon
{
    /// <summary>
    /// Control of UAC prompts and the lock screen. Windows shows those on its secure desktop, where only programs running as
    /// SYSTEM may send input. When the user turns this on, RomCon installs a small Windows service (this same exe, copied to
    /// Program Files) that keeps a helper running as SYSTEM in the session at the PC's screen. When Windows refuses RomCon's
    /// input, RomCon hands it to that helper, which sends it to whichever desktop is showing.
    ///
    /// The helper only takes input from a program running as administrator in its own session. Such a program could install a
    /// service of its own, so the helper gives it nothing it didn't have. RomCon in turn only talks to a helper running as SYSTEM,
    /// so another program can't take the helper's name and read what's typed on the lock screen.
    /// </summary>
    static class SecureDesktop
    {
        public const string ServiceName = "RomConHelper";
        const string DisplayName = "RomCon secure desktop helper";
        const string Description = "Lets RomCon's phone remote work on UAC prompts and the lock screen. Turn it off in RomCon's settings.";

        /// <summary>
        /// The service's own copy of RomCon. It runs as SYSTEM, so it must live where only administrators can change it: a copy
        /// next to the user's RomCon.exe could be swapped by any program.
        /// </summary>
        public static string InstalledExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RomCon", "RomCon.exe");

        public static string PipeName(int sessionId) => "RomCon.Input." + sessionId;

        /// <summary>Where the helper answers questions about UAC prompts and presses their buttons (see UacHelper).</summary>
        public static string UacPipeName(int sessionId) => "RomCon.Uac." + sessionId;

        public static bool Installed
        {
            get
            {
                try
                {
                    using (var sc = new ServiceController(ServiceName)) _ = sc.Status; // throws if there's no such service
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }
        }

        /// <summary>Copies RomCon to Program Files and installs and starts the service, or updates one already there. Needs administrator rights.</summary>
        public static void Install()
        {
            string exe = InstalledExe;
            StopService();
            CopySelfTo(exe);

            IntPtr scm = OpenSCManager(null, null, SC_MANAGER_ALL_ACCESS);
            if (scm == IntPtr.Zero) throw new Win32Exception();
            try
            {
                string command = "\"" + exe + "\" --service";
                IntPtr service = OpenService(scm, ServiceName, SERVICE_ALL_ACCESS);
                if (service == IntPtr.Zero)
                {
                    service = CreateService(scm, ServiceName, DisplayName, SERVICE_ALL_ACCESS, SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START,
                                            SERVICE_ERROR_NORMAL, command, null, IntPtr.Zero, null, null, null); // no account: LocalSystem
                    if (service == IntPtr.Zero) throw new Win32Exception();
                }
                else if (!ChangeServiceConfig(service, SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL, command,
                                              null, IntPtr.Zero, null, null, null, DisplayName))
                {
                    int error = Marshal.GetLastWin32Error();
                    CloseServiceHandle(service);
                    throw new Win32Exception(error);
                }
                try
                {
                    var description = new SERVICE_DESCRIPTION { lpDescription = Description };
                    ChangeServiceConfig2(service, SERVICE_CONFIG_DESCRIPTION, ref description);
                    RestartOnFailure(service);
                }
                finally
                {
                    CloseServiceHandle(service);
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }

            using (var sc = new ServiceController(ServiceName))
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            }
            Log.Info("Installed the helper for UAC prompts and the lock screen (service \"" + ServiceName + "\", " + exe + ").");
        }

        /// <summary>Stops and removes the service and its copy of RomCon. Needs administrator rights.</summary>
        public static void Remove()
        {
            StopService();
            IntPtr scm = OpenSCManager(null, null, SC_MANAGER_ALL_ACCESS);
            if (scm == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr service = OpenService(scm, ServiceName, DELETE);
                if (service != IntPtr.Zero)
                {
                    bool deleted = DeleteService(service);
                    int error = Marshal.GetLastWin32Error();
                    CloseServiceHandle(service);
                    if (!deleted && error != ERROR_SERVICE_MARKED_FOR_DELETE) throw new Win32Exception(error);
                }
                else if (Marshal.GetLastWin32Error() != ERROR_SERVICE_DOES_NOT_EXIST)
                {
                    throw new Win32Exception();
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }

            // Only the files the service added, in case someone put something else in the folder. When the user keeps their own
            // RomCon there (as the guide suggests), the service used that one, which stays.
            string dir = Path.GetDirectoryName(InstalledExe);
            var files = new System.Collections.Generic.List<string> { Path.Combine(dir, "romcon.log") };
            if (!IsSelf(InstalledExe)) files.Add(InstalledExe);
            Retry(() =>
            {
                foreach (string file in files)
                {
                    if (File.Exists(file)) File.Delete(file);
                }
            });
            try
            {
                if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
            }
            catch (IOException) { }
            Log.Info("Removed the helper for UAC prompts and the lock screen.");
        }

        /// <summary>
        /// Brings the service's copy up to this RomCon's version after RomCon updated itself, which only replaces the exe it runs
        /// from. Needs administrator rights.
        /// </summary>
        public static void UpdateIfOutdated()
        {
            try
            {
                if (!Installed) return;
                string exe = InstalledExe;
                if (File.Exists(exe) && FileVersion(exe) >= FileVersion(Application.ExecutablePath)) return;
                Log.Info("Updating the helper for UAC prompts and the lock screen to this version.");
                Install();
            }
            catch (Exception ex)
            {
                Log.Info("Couldn't update the helper for UAC prompts and the lock screen: " + ex.Message);
            }
        }

        /// <summary>Removes the helper as a separate RomCon run as administrator, for a RomCon that isn't. Its exit code says how it went.</summary>
        public static int RemoveCommand()
        {
            try
            {
                Remove();
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("RomCon couldn't remove its helper for UAC prompts and the lock screen.\n\n" + ex.Message, "RomCon",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }

        static void StopService()
        {
            try
            {
                using (var sc = new ServiceController(ServiceName))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending) sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }
            }
            catch (InvalidOperationException)
            {
                // not installed
            }
        }

        static void CopySelfTo(string exe)
        {
            if (IsSelf(exe)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(exe));
            Retry(() => File.Copy(Application.ExecutablePath, exe, true)); // the old helper may still be on its way out
        }

        static bool IsSelf(string exe)
        {
            return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase);
        }

        static void Retry(Action action)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < 20)
                {
                    Thread.Sleep(250);
                }
            }
        }

        static Version FileVersion(string path)
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        }

        /// <summary>Has Windows start the service again a few seconds after it stops unexpectedly.</summary>
        static void RestartOnFailure(IntPtr service)
        {
            var actions = new[]
            {
                new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 5000 },
                new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 5000 },
                new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 60000 },
            };
            var pinned = GCHandle.Alloc(actions, GCHandleType.Pinned);
            try
            {
                var failure = new SERVICE_FAILURE_ACTIONS
                {
                    dwResetPeriod = 86400, // seconds before the count starts over
                    cActions = actions.Length,
                    lpsaActions = pinned.AddrOfPinnedObject(),
                };
                ChangeServiceConfig2(service, SERVICE_CONFIG_FAILURE_ACTIONS, ref failure);
            }
            finally
            {
                pinned.Free();
            }
        }

        // ---- Win32 ----

        const uint SC_MANAGER_ALL_ACCESS = 0xF003F;
        const uint SERVICE_ALL_ACCESS = 0xF01FF;
        const uint DELETE = 0x10000;
        const uint SERVICE_WIN32_OWN_PROCESS = 0x10;
        const uint SERVICE_AUTO_START = 2;
        const uint SERVICE_ERROR_NORMAL = 1;
        const int SERVICE_CONFIG_DESCRIPTION = 1;
        const int SERVICE_CONFIG_FAILURE_ACTIONS = 2;
        const int SC_ACTION_RESTART = 1;
        const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;
        const int ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SERVICE_DESCRIPTION
        {
            public string lpDescription;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SC_ACTION
        {
            public int Type;
            public int Delay;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SERVICE_FAILURE_ACTIONS
        {
            public int dwResetPeriod;
            public string lpRebootMsg;
            public string lpCommand;
            public int cActions;
            public IntPtr lpsaActions;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenSCManager(string machine, string database, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenService(IntPtr scm, string name, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateService(IntPtr scm, string name, string displayName, uint access, uint serviceType, uint startType,
                                           uint errorControl, string binaryPath, string loadOrderGroup, IntPtr tagId, string dependencies,
                                           string account, string password);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ChangeServiceConfig(IntPtr service, uint serviceType, uint startType, uint errorControl, string binaryPath,
                                               string loadOrderGroup, IntPtr tagId, string dependencies, string account, string password,
                                               string displayName);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ChangeServiceConfig2W")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ChangeServiceConfig2(IntPtr service, int infoLevel, ref SERVICE_DESCRIPTION info);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ChangeServiceConfig2W")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ChangeServiceConfig2(IntPtr service, int infoLevel, ref SERVICE_FAILURE_ACTIONS info);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DeleteService(IntPtr service);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseServiceHandle(IntPtr handle);
    }

    /// <summary>
    /// The service, running as SYSTEM in session 0, where nothing is on screen. It keeps one helper running in the session at the
    /// PC's screen, starting a new one when that session changes (signing in, switching users) or the helper stops.
    /// </summary>
    sealed class HelperService : ServiceBase
    {
        readonly ManualResetEvent stopping = new ManualResetEvent(false);
        Thread watcher;
        IntPtr job, helper;
        uint helperSession = uint.MaxValue;
        DateTime lastStart = DateTime.MinValue;

        public HelperService()
        {
            ServiceName = SecureDesktop.ServiceName;
            CanStop = true;
            CanShutdown = true;
            AutoLog = false;
        }

        public static int Run()
        {
            Log.Init(Path.GetDirectoryName(Application.ExecutablePath));
            ServiceBase.Run(new HelperService());
            return 0;
        }

        protected override void OnStart(string[] args)
        {
            // Helpers go in a job that ends them when the service's handle to it closes, so they never outlive the service,
            // even if it crashes.
            job = CreateJobObject(IntPtr.Zero, null);
            var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (job == IntPtr.Zero || !SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf(limits)))
            {
                Log.Info("Couldn't set up the helper's job (error " + Marshal.GetLastWin32Error() + ").");
            }
            watcher = new Thread(Watch) { IsBackground = true, Name = "Helper watcher" };
            watcher.Start();
        }

        protected override void OnStop()
        {
            stopping.Set();
            watcher?.Join(5000);
            StopHelper();
            if (job != IntPtr.Zero) CloseHandle(job);
            job = IntPtr.Zero;
        }

        protected override void OnShutdown()
        {
            OnStop();
        }

        void Watch()
        {
            do
            {
                try
                {
                    KeepHelperRunning();
                }
                catch (Exception ex)
                {
                    Log.Info("Helper service: " + ex.Message);
                }
            }
            while (!stopping.WaitOne(1000));
        }

        void KeepHelperRunning()
        {
            uint session = WTSGetActiveConsoleSessionId();
            if (session == uint.MaxValue) return; // between sessions
            bool running = helper != IntPtr.Zero && WaitForSingleObject(helper, 0) == WAIT_TIMEOUT;
            if (running && session == helperSession) return;
            StopHelper();
            // One that keeps failing isn't restarted in a tight loop.
            if (DateTime.UtcNow - lastStart < TimeSpan.FromSeconds(5)) return;
            lastStart = DateTime.UtcNow;
            helper = Launch(session);
            helperSession = session;
        }

        void StopHelper()
        {
            if (helper == IntPtr.Zero) return;
            TerminateProcess(helper, 0);
            CloseHandle(helper);
            helper = IntPtr.Zero;
        }

        /// <summary>Starts this exe as the helper, as SYSTEM, in the given session.</summary>
        IntPtr Launch(uint session)
        {
            IntPtr own = IntPtr.Zero, token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), MAXIMUM_ALLOWED, out own) ||
                    !DuplicateTokenEx(own, MAXIMUM_ALLOWED, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out token) ||
                    !SetTokenInformation(token, TokenSessionId, ref session, sizeof(uint)))
                {
                    throw new Win32Exception();
                }

                string exe = Application.ExecutablePath;
                var commandLine = new StringBuilder("\"" + exe + "\" --input-helper");
                var startup = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), lpDesktop = @"winsta0\default" };
                if (!CreateProcessAsUser(token, exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, CREATE_SUSPENDED | CREATE_NO_WINDOW,
                                         IntPtr.Zero, Path.GetDirectoryName(exe), ref startup, out PROCESS_INFORMATION process))
                {
                    throw new Win32Exception();
                }
                if (job != IntPtr.Zero) AssignProcessToJobObject(job, process.hProcess);
                ResumeThread(process.hThread);
                CloseHandle(process.hThread);
                Log.Info("Helper started in session " + session + ".");
                return process.hProcess;
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
                if (own != IntPtr.Zero) CloseHandle(own);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) stopping.Dispose();
            base.Dispose(disposing);
        }

        // ---- Win32 ----

        const uint MAXIMUM_ALLOWED = 0x02000000;
        const int SecurityImpersonation = 2;
        const int TokenPrimary = 1;
        const int TokenSessionId = 12;
        const uint CREATE_SUSPENDED = 0x4;
        const uint CREATE_NO_WINDOW = 0x08000000;
        const uint WAIT_TIMEOUT = 0x102;
        const int JobObjectExtendedLimitInformation = 9;
        const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll")]
        static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr newToken);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetTokenInformation(IntPtr token, int infoClass, ref uint info, int length);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessAsUserW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateProcessAsUser(IntPtr token, string application, StringBuilder commandLine, IntPtr processAttributes,
                                               IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment,
                                               string currentDirectory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint ResumeThread(IntPtr thread);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool TerminateProcess(IntPtr process, uint exitCode);
    }

    /// <summary>
    /// The helper: runs as SYSTEM in the session at the PC's screen, takes input from RomCon over a named pipe, and sends it to
    /// whichever desktop has the input, the secure desktop of UAC prompts and the lock screen included.
    /// </summary>
    static class InputHelper
    {
        // Each request: magic, the size of one INPUT, how many there are, then the INPUTs. Each reply: how many Windows took.
        public const int Magic = 0x31434D52; // "RMC1"
        public const int MaxInputs = 1024;
        static readonly int InputSize = Marshal.SizeOf(typeof(INPUT));

        static IntPtr desktop;
        static int desktopFailures;

        public static int Run()
        {
            Log.Init(Path.GetDirectoryName(Application.ExecutablePath));
            // The thread that sends input must have no windows, or Windows won't move it to another desktop.
            var thread = new Thread(Serve) { IsBackground = false, Name = "Input helper" };
            thread.Start();
            // UAC prompts get their own pipe, so reading one never holds up the pointer.
            new Thread(UacHelper.Serve) { IsBackground = true, Name = "UAC helper" }.Start();
            thread.Join();
            return 0;
        }

        static void Serve()
        {
            int session = Process.GetCurrentProcess().SessionId;
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreatePipe(SecureDesktop.PipeName(session));
            }
            catch (Exception ex)
            {
                Log.Info("Helper couldn't open its pipe: " + ex.Message);
                return;
            }

            using (pipe)
            {
                var header = new byte[12];
                var reply = new byte[4];
                while (true)
                {
                    pipe.WaitForConnection();
                    try
                    {
                        if (!FromSession(pipe, session)) continue;
                        while (ReadAll(pipe, header, header.Length))
                        {
                            int magic = BitConverter.ToInt32(header, 0), size = BitConverter.ToInt32(header, 4), count = BitConverter.ToInt32(header, 8);
                            if (magic != Magic || size != InputSize || count < 1 || count > MaxInputs) break;
                            var body = new byte[size * count];
                            if (!ReadAll(pipe, body, body.Length)) break;
                            uint sent = SendOnInputDesktop(body, count);
                            BitConverter.GetBytes(sent).CopyTo(reply, 0);
                            pipe.Write(reply, 0, reply.Length);
                            pipe.Flush();
                        }
                    }
                    catch (IOException)
                    {
                        // RomCon went away
                    }
                    finally
                    {
                        try { pipe.Disconnect(); } catch (Exception) { }
                    }
                }
            }
        }

        /// <summary>Whether the program at the other end of the pipe runs in this session, as RomCon at the PC's screen does.</summary>
        internal static bool FromSession(NamedPipeServerStream pipe, int session)
        {
            if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) && ProcessIdToSessionId(pid, out uint clientSession) &&
                clientSession == session)
            {
                return true;
            }
            Log.Info("Helper turned away a program from another session.");
            return false;
        }

        internal static bool ReadAll(Stream stream, byte[] buffer, int length)
        {
            int read = 0;
            while (read < length)
            {
                int n = stream.Read(buffer, read, length - read);
                if (n <= 0) return false;
                read += n;
            }
            return true;
        }

        /// <summary>Moves this thread to the desktop that has the input (the secure desktop or the normal one), then sends.</summary>
        static uint SendOnInputDesktop(byte[] inputs, int count)
        {
            IntPtr input = OpenInputDesktop(0, false, GENERIC_ALL);
            if (input != IntPtr.Zero)
            {
                if (SetThreadDesktop(input))
                {
                    if (desktop != IntPtr.Zero) CloseDesktop(desktop);
                    desktop = input;
                }
                else
                {
                    if (desktopFailures++ < 5) Log.Info("Helper couldn't switch desktops (error " + Marshal.GetLastWin32Error() + ").");
                    CloseDesktop(input);
                }
            }
            var pinned = GCHandle.Alloc(inputs, GCHandleType.Pinned);
            try
            {
                return SendInput((uint)count, pinned.AddrOfPinnedObject(), InputSize);
            }
            finally
            {
                pinned.Free();
            }
        }

        /// <summary>
        /// A pipe only SYSTEM and administrators (running as administrator: the High label shuts out the rest) can open, which only
        /// this helper may have made.
        /// </summary>
        internal static NamedPipeServerStream CreatePipe(string name)
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor("D:P(A;;GA;;;SY)(A;;GRGW;;;BA)S:(ML;;NWNR;;;HI)", 1, out IntPtr descriptor, IntPtr.Zero))
            {
                throw new Win32Exception();
            }
            try
            {
                var attributes = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)), lpSecurityDescriptor = descriptor };
                var handle = CreateNamedPipe(@"\\.\pipe\" + name, PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE,
                                             PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS, 1, 4096, 4096, 0, ref attributes);
                if (handle.IsInvalid) throw new Win32Exception();
                return new NamedPipeServerStream(PipeDirection.InOut, false, false, handle);
            }
            finally
            {
                LocalFree(descriptor);
            }
        }

        // ---- Win32 ----

        const uint GENERIC_ALL = 0x10000000;
        const uint PIPE_ACCESS_DUPLEX = 0x3;
        const uint FILE_FLAG_FIRST_PIPE_INSTANCE = 0x00080000;
        const uint PIPE_TYPE_BYTE = 0, PIPE_READMODE_BYTE = 0, PIPE_WAIT = 0, PIPE_REJECT_REMOTE_CLIENTS = 0x8;

        [StructLayout(LayoutKind.Sequential)]
        struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public int bInheritHandle;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint count, IntPtr inputs, int size);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetThreadDesktop(IntPtr desktop);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, int revision, out IntPtr descriptor, IntPtr size);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances, uint outBuffer,
                                                     uint inBuffer, uint timeout, ref SECURITY_ATTRIBUTES attributes);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);
    }

    /// <summary>RomCon's side of the helper: sends it input that Windows refused because the secure desktop is showing.</summary>
    static class SecureInput
    {
        static readonly object gate = new object();
        static readonly int InputSize = Marshal.SizeOf(typeof(INPUT));
        static readonly bool elevated = TrayApp.IsElevated;
        static readonly int session = Process.GetCurrentProcess().SessionId;
        static NamedPipeClientStream pipe;
        static DateTime nextTry;
        static bool warned;

        /// <summary>How many of the inputs the helper sent, or 0 if there's no helper to send them.</summary>
        public static uint Send(INPUT[] inputs)
        {
            if (!elevated || inputs.Length == 0 || inputs.Length > InputHelper.MaxInputs) return 0;
            lock (gate)
            {
                if (pipe == null && !Connect()) return 0;
                try
                {
                    var message = new byte[12 + inputs.Length * InputSize];
                    BitConverter.GetBytes(InputHelper.Magic).CopyTo(message, 0);
                    BitConverter.GetBytes(InputSize).CopyTo(message, 4);
                    BitConverter.GetBytes(inputs.Length).CopyTo(message, 8);
                    var pinned = GCHandle.Alloc(inputs, GCHandleType.Pinned);
                    try { Marshal.Copy(pinned.AddrOfPinnedObject(), message, 12, inputs.Length * InputSize); }
                    finally { pinned.Free(); }
                    pipe.Write(message, 0, message.Length);
                    pipe.Flush();

                    var reply = new byte[4];
                    var read = pipe.ReadAsync(reply, 0, reply.Length);
                    if (!read.Wait(1000) || read.Result != reply.Length) throw new IOException("The helper didn't answer.");
                    return BitConverter.ToUInt32(reply, 0);
                }
                catch (Exception ex) when (ex is IOException || ex is AggregateException || ex is ObjectDisposedException)
                {
                    Log.Info("Lost the helper for UAC prompts and the lock screen: " + (ex.InnerException ?? ex).Message);
                    Drop();
                    return 0;
                }
            }
        }

        static bool Connect()
        {
            if (DateTime.UtcNow < nextTry) return false;
            nextTry = DateTime.UtcNow.AddSeconds(3); // without a helper, don't keep trying with every movement
            var candidate = new NamedPipeClientStream(".", SecureDesktop.PipeName(session), PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                candidate.Connect(50);
            }
            catch (Exception ex) when (ex is System.TimeoutException || ex is IOException || ex is UnauthorizedAccessException)
            {
                candidate.Dispose();
                return false;
            }
            if (!ServerIsSystem(candidate, out string problem))
            {
                if (!warned) Log.Info("RomCon won't send input to the program holding its helper's pipe: " + problem);
                warned = true;
                candidate.Dispose();
                return false;
            }
            pipe = candidate;
            Log.Info("Sending input through the helper for UAC prompts and the lock screen.");
            return true;
        }

        static void Drop()
        {
            try { pipe?.Dispose(); } catch (Exception) { }
            pipe = null;
        }

        /// <summary>Whether the program at the other end of the pipe runs as SYSTEM, as only the real helper does.</summary>
        public static bool ServerIsSystem(PipeStream stream, out string problem)
        {
            problem = null;
            if (!GetNamedPipeServerProcessId(stream.SafePipeHandle, out uint pid)) return Fail(out problem, "no process");
            IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return Fail(out problem, "can't open process " + pid);
            IntPtr token = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(process, TOKEN_QUERY, out token)) return Fail(out problem, "can't check process " + pid);
                GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out int length);
                if (length <= 0) return Fail(out problem, "can't check process " + pid);
                buffer = Marshal.AllocHGlobal(length);
                if (!GetTokenInformation(token, TokenUser, buffer, length, out length)) return Fail(out problem, "can't check process " + pid);
                var user = new SecurityIdentifier(Marshal.ReadIntPtr(buffer)); // TOKEN_USER starts with the SID's address
                if (user.IsWellKnown(WellKnownSidType.LocalSystemSid)) return true;
                problem = "process " + pid + " doesn't run as SYSTEM";
                return false;
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if (token != IntPtr.Zero) CloseHandle(token);
                CloseHandle(process);
            }
        }

        static bool Fail(out string problem, string why)
        {
            problem = why + " (error " + Marshal.GetLastWin32Error() + ")";
            return false;
        }

        // ---- Win32 ----

        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint TOKEN_QUERY = 0x8;
        const int TokenUser = 1;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);
    }
}
