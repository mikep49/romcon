using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using static RomCon.Native;

namespace RomCon
{
    /// <summary>A UAC prompt as phones see it.</summary>
    sealed class UacPrompt
    {
        /// <summary>Sent to phones, and back with their answer, so an answer can only ever go to the prompt it was meant for.</summary>
        public uint Id;
        /// <summary>The consent.exe showing the prompt.</summary>
        public int Pid;
        /// <summary>Proto.UacAsk, UacPassword or UacElsewhere.</summary>
        public byte State;
        /// <summary>What the prompt says (or, for UacElsewhere, why the phone can't answer it).</summary>
        public string Text;
    }

    /// <summary>
    /// Watches for UAC prompts while a phone is connected, so the phone can show a Yes/No of its own. Windows shows each prompt
    /// from a consent.exe in the user's session. Only RomCon's helper (see SecureDesktop), running as SYSTEM, can read the prompt
    /// and press its buttons, since it sits on the secure desktop; without the helper, phones are told the prompt is there and
    /// how to answer it from the phone next time.
    /// </summary>
    sealed class UacWatcher
    {
        const int PollMs = 500;
        const int SettleMs = 300;    // a new prompt takes a moment to draw
        const int DescribeTries = 8; // after that, phones are told RomCon couldn't read it
        const int QuietEvery = 4;    // ticks between full checks while nothing points to a prompt

        const string NoHelperText = "To answer UAC prompts from your phone, turn on \"Control UAC prompts and the lock screen\" in RomCon's settings on the PC.";
        const string NotAdminText = "RomCon on the PC isn't running as administrator, so it can't answer UAC prompts. Turn \"Control UAC prompts and the lock screen\" off and on again in its settings.";
        const string NoAnswerText = "RomCon couldn't read this prompt. Answer it on the PC, or with the trackpad.";
        const string FailedText = "RomCon couldn't press the button. Answer the prompt on the PC, or with the trackpad.";

        readonly bool dryRun;
        readonly Timer timer;
        readonly object gate = new object();
        readonly int session = Process.GetCurrentProcess().SessionId;
        bool watching;
        int polling;
        uint lastId;
        UacPrompt current;
        // The prompt being read, before phones hear of it.
        int seenPid;
        DateTime seenAt;
        int tries;
        int quietTicks;

        /// <summary>Raised on a background thread when a prompt appears, goes away, or changes.</summary>
        public event Action Changed;

        public UacWatcher(bool dryRun)
        {
            this.dryRun = dryRun;
            timer = new Timer(_ => Poll());
        }

        /// <summary>Watch for prompts while true, which is while a phone is connected.</summary>
        public bool Watching
        {
            set
            {
                lock (gate)
                {
                    if (watching == value) return;
                    watching = value;
                    if (!value)
                    {
                        current = null;
                        seenPid = 0;
                    }
                    timer.Change(value ? 0 : Timeout.Infinite, value ? PollMs : Timeout.Infinite);
                }
            }
        }

        /// <summary>The prompt phones should show, or null.</summary>
        public UacPrompt Current
        {
            get { lock (gate) return current; }
        }

        void Poll()
        {
            if (Interlocked.Exchange(ref polling, 1) == 1) return; // reading a prompt can outlast one tick
            try
            {
                Check();
            }
            catch (Exception ex)
            {
                Log.Info("Couldn't check for UAC prompts: " + ex.Message);
            }
            finally
            {
                Volatile.Write(ref polling, 0);
            }
        }

        void Check()
        {
            // Phones keep a media link open all day, so the watch is too. Listing processes costs a couple of milliseconds,
            // so it's done every tick only while a prompt may be up: Windows normally shows one on the secure desktop,
            // which is quick to notice. A PC set to show prompts on the normal desktop is still checked every few seconds.
            lock (gate)
            {
                if (!watching) return;
                bool quiet = current == null && seenPid == 0 && !SecureDesktopShowing();
                if (quiet && ++quietTicks % QuietEvery != 0) return;
            }

            int pid = FindConsent();
            UacPrompt shown;
            lock (gate)
            {
                if (!watching) return;
                shown = current;
                if (pid != seenPid)
                {
                    seenPid = pid;
                    seenAt = DateTime.UtcNow;
                    tries = 0;
                }
            }
            if (pid == 0)
            {
                if (shown != null) Show(null, null);
                return;
            }
            if (shown != null && shown.Pid == pid) return;
            if (DateTime.UtcNow - seenAt < TimeSpan.FromMilliseconds(SettleMs)) return;

            string reply = Ask(UacOp.Describe, pid);
            UacPrompt prompt;
            if (reply == null)
            {
                prompt = new UacPrompt { Pid = pid, State = Proto.UacElsewhere, Text = WhyNoHelper() };
            }
            else
            {
                var answer = UacReply.Parse(reply);
                if (answer.Word == "ask" || answer.Word == "password")
                {
                    prompt = new UacPrompt { Pid = pid, State = answer.Word == "ask" ? Proto.UacAsk : Proto.UacPassword, Text = answer.Text };
                    if (answer.Details.Count > 0) Log.Info("UAC prompt as RomCon reads it:\r\n  " + string.Join("\r\n  ", answer.Details));
                }
                else if (++tries < DescribeTries)
                {
                    return; // try again next tick
                }
                else
                {
                    Log.Info("Couldn't read the UAC prompt (" + answer.Word + "): " + answer.Text.Replace("\n", " / ") +
                             (answer.Details.Count > 0 ? "\r\n  " + string.Join("\r\n  ", answer.Details) : ""));
                    prompt = new UacPrompt { Pid = pid, State = Proto.UacElsewhere, Text = NoAnswerText };
                }
            }
            Show(prompt, pid);
        }

        /// <summary>Makes <paramref name="prompt"/> the one phones show, unless the watch ended or moved on to another prompt meanwhile.</summary>
        void Show(UacPrompt prompt, int? pid)
        {
            lock (gate)
            {
                if (!watching || (pid.HasValue && pid.Value != seenPid)) return;
                if (prompt != null) prompt.Id = ++lastId;
                current = prompt;
            }
            if (prompt != null) Log.Info("A UAC prompt is open" + (prompt.State == Proto.UacElsewhere ? ", but phones can't answer it." : ". Asking phones."));
            else Log.Info("The UAC prompt closed.");
            Changed?.Invoke();
        }

        /// <summary>A phone's Yes or No to the prompt it was shown as <paramref name="id"/>.</summary>
        public void Answer(uint id, bool allow, string device)
        {
            UacPrompt prompt = Current;
            if (prompt == null || prompt.Id != id || prompt.State == Proto.UacElsewhere)
            {
                Log.Info("Ignored " + device + "'s answer to a UAC prompt that has gone or changed.");
                return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string button = allow ? "Yes" : "No";
                if (dryRun)
                {
                    Log.Info("[dry-run] UAC: " + device + " pressed " + button);
                    return;
                }
                var reply = UacReply.Parse(Ask(allow ? UacOp.Allow : UacOp.Deny, prompt.Pid) ?? "error\nthe helper isn't there");
                if (reply.Word == "ok")
                {
                    Log.Info(device + " answered " + button + " to a UAC prompt.");
                    return;
                }
                Log.Info("Couldn't press " + button + " on the UAC prompt for " + device + ": " + reply.Text.Replace("\n", " / "));
                lock (gate)
                {
                    if (current != prompt) return;
                }
                Show(new UacPrompt { Pid = prompt.Pid, State = Proto.UacElsewhere, Text = FailedText }, prompt.Pid);
            });
        }

        /// <summary>The helper's reply, or null if there's no helper to ask.</summary>
        string Ask(int op, int pid)
        {
            string reply = UacClient.Request(op, pid);
            // With --dry-run, prompts are still read (by RomCon itself, without the helper, which works on a test window
            // standing in for one), but never answered.
            if (reply == null && dryRun && op == UacOp.Describe) reply = UacProbe.RunChild(op, pid);
            return reply;
        }

        static string WhyNoHelper()
        {
            if (!SecureDesktop.Installed) return NoHelperText;
            if (!TrayApp.IsElevated) return NotAdminText;
            return NoAnswerText;
        }

        /// <summary>
        /// True while the secure desktop (UAC prompts, the lock screen) has the input. Only SYSTEM may open it, so RomCon,
        /// even as administrator, can't open the input desktop then.
        /// </summary>
        static bool SecureDesktopShowing()
        {
            IntPtr desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
            if (desktop == IntPtr.Zero) return true;
            CloseDesktop(desktop);
            return false;
        }

        const uint DESKTOP_READOBJECTS = 0x1;

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseDesktop(IntPtr desktop);

        /// <summary>The consent.exe showing a UAC prompt in this session, or 0.</summary>
        int FindConsent()
        {
            int found = 0;
            foreach (var p in Process.GetProcessesByName("consent"))
            {
                using (p)
                {
                    try
                    {
                        if (found == 0 && p.SessionId == session) found = p.Id;
                    }
                    catch (InvalidOperationException)
                    {
                        // gone already
                    }
                }
            }
            return found;
        }
    }

    static class UacOp
    {
        public const int Describe = 1;
        public const int Allow = 2;
        public const int Deny = 3;
    }

    /// <summary>
    /// What the probe found, as text: a first line with one word (ask, password, unknown, ok, error), then what the prompt
    /// says, one line each, and lines starting with # describing each element of the prompt, for the log.
    /// </summary>
    sealed class UacReply
    {
        public string Word = "";
        public string Text = "";
        public readonly List<string> Details = new List<string>();

        public static UacReply Parse(string reply)
        {
            var r = new UacReply();
            var lines = reply.Replace("\r", "").Split('\n');
            r.Word = lines[0].Trim();
            var text = new List<string>();
            foreach (string line in lines.Skip(1))
            {
                if (line.StartsWith("#")) r.Details.Add(line.Substring(1));
                else if (line.Trim().Length > 0) text.Add(line.Trim());
            }
            r.Text = string.Join("\n", text);
            return r;
        }
    }

    /// <summary>RomCon's side of the helper's UAC pipe.</summary>
    static class UacClient
    {
        const int Magic = 0x31554D52; // "RMU1"
        const int TimeoutMs = 15000;
        static readonly object gate = new object();
        static readonly int session = Process.GetCurrentProcess().SessionId;

        /// <summary>The helper's reply to <paramref name="op"/> on the prompt shown by <paramref name="pid"/>, or null if there's no helper.</summary>
        public static string Request(int op, int pid)
        {
            if (!TrayApp.IsElevated) return null; // the pipe only lets programs running as administrator in
            lock (gate)
            {
                using (var pipe = new NamedPipeClientStream(".", SecureDesktop.UacPipeName(session), PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    try
                    {
                        pipe.Connect(500);
                    }
                    catch (Exception ex) when (ex is TimeoutException || ex is IOException || ex is UnauthorizedAccessException)
                    {
                        return null;
                    }
                    if (!SecureInput.ServerIsSystem(pipe, out string problem))
                    {
                        Log.Info("RomCon won't ask the program holding its helper's UAC pipe: " + problem);
                        return null;
                    }
                    try
                    {
                        var request = new byte[12];
                        BitConverter.GetBytes(Magic).CopyTo(request, 0);
                        BitConverter.GetBytes(op).CopyTo(request, 4);
                        BitConverter.GetBytes(pid).CopyTo(request, 8);
                        pipe.Write(request, 0, request.Length);
                        pipe.Flush();

                        var deadline = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
                        var header = new byte[4];
                        ReadAll(pipe, header, deadline);
                        int length = BitConverter.ToInt32(header, 0);
                        if (length < 0 || length > UacHelper.MaxReply) throw new IOException("Bad reply length " + length);
                        var body = new byte[length];
                        ReadAll(pipe, body, deadline);
                        return Encoding.UTF8.GetString(body);
                    }
                    catch (Exception ex) when (ex is IOException || ex is AggregateException || ex is ObjectDisposedException)
                    {
                        Log.Info("Lost the helper while asking about a UAC prompt: " + (ex.InnerException ?? ex).Message);
                        return null;
                    }
                }
            }
        }

        static void ReadAll(PipeStream pipe, byte[] buffer, DateTime deadline)
        {
            int read = 0;
            while (read < buffer.Length)
            {
                int wait = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
                Task<int> task = pipe.ReadAsync(buffer, read, buffer.Length - read);
                if (!task.Wait(wait)) throw new IOException("The helper didn't answer.");
                if (task.Result <= 0) throw new IOException("The helper hung up.");
                read += task.Result;
            }
        }
    }

    /// <summary>
    /// The helper's side: answers RomCon's questions about a UAC prompt over a pipe of its own. Each question goes to a probe
    /// (this exe again) that it starts on the desktop showing the prompt, since the probe has to be on the secure desktop as a
    /// whole to read and press the prompt through UI Automation, and the helper's own threads have to stay free to move.
    /// </summary>
    static class UacHelper
    {
        const int Magic = 0x31554D52; // "RMU1"
        public const int MaxReply = 64 * 1024;
        const int ProbeTimeoutMs = 12000;

        public static void Serve()
        {
            int session = Process.GetCurrentProcess().SessionId;
            NamedPipeServerStream pipe;
            try
            {
                pipe = InputHelper.CreatePipe(SecureDesktop.UacPipeName(session));
            }
            catch (Exception ex)
            {
                Log.Info("Helper couldn't open its UAC pipe: " + ex.Message);
                return;
            }

            using (pipe)
            {
                var request = new byte[12];
                while (true)
                {
                    pipe.WaitForConnection();
                    try
                    {
                        if (!InputHelper.FromSession(pipe, session)) continue;
                        if (!InputHelper.ReadAll(pipe, request, request.Length)) continue;
                        int magic = BitConverter.ToInt32(request, 0), op = BitConverter.ToInt32(request, 4), pid = BitConverter.ToInt32(request, 8);
                        if (magic != Magic || op < UacOp.Describe || op > UacOp.Deny) continue;

                        string reply = IsPrompt(pid, session) ? RunProbe(op, pid) : "error\nThat isn't a UAC prompt in this session.";
                        byte[] body = Encoding.UTF8.GetBytes(reply);
                        if (body.Length > MaxReply) body = Encoding.UTF8.GetBytes("error\nThe reply was too long.");
                        pipe.Write(BitConverter.GetBytes(body.Length), 0, 4);
                        pipe.Write(body, 0, body.Length);
                        pipe.Flush();
                        pipe.WaitForPipeDrain();
                    }
                    catch (IOException)
                    {
                        // RomCon went away
                    }
                    catch (Exception ex)
                    {
                        Log.Info("Helper couldn't answer about a UAC prompt: " + ex.Message);
                    }
                    finally
                    {
                        try { pipe.Disconnect(); } catch (Exception) { }
                    }
                }
            }
        }

        /// <summary>Whether <paramref name="pid"/> is a consent.exe in this session: the helper presses buttons on nothing else.</summary>
        static bool IsPrompt(int pid, int session)
        {
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    return p.SessionId == session && string.Equals(p.ProcessName, "consent", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (ArgumentException)
            {
                return false; // gone
            }
        }

        /// <summary>Starts the probe on the desktop that has the input and returns what it wrote.</summary>
        static string RunProbe(int op, int pid)
        {
            string desktop = InputDesktopName() ?? "Default";
            string exe = System.Windows.Forms.Application.ExecutablePath;
            using (var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable))
            {
                IntPtr write = output.ClientSafePipeHandle.DangerousGetHandle();
                var startup = new HelperService.STARTUPINFO
                {
                    cb = Marshal.SizeOf(typeof(HelperService.STARTUPINFO)),
                    lpDesktop = "winsta0\\" + desktop,
                    dwFlags = STARTF_USESTDHANDLES,
                    hStdOutput = write,
                    hStdError = write,
                };
                var commandLine = new StringBuilder("\"" + exe + "\" " + UacProbe.Argument + " " + op + " " + pid);
                if (!CreateProcess(exe, commandLine, IntPtr.Zero, IntPtr.Zero, true, CREATE_NO_WINDOW, IntPtr.Zero,
                                   Path.GetDirectoryName(exe), ref startup, out HelperService.PROCESS_INFORMATION process))
                {
                    return "error\nCouldn't start the probe (error " + Marshal.GetLastWin32Error() + ").";
                }
                output.DisposeLocalCopyOfClientHandle();
                CloseHandle(process.hThread);
                try
                {
                    var read = new StreamReader(output, Encoding.UTF8).ReadToEndAsync();
                    if (!read.Wait(ProbeTimeoutMs))
                    {
                        TerminateProcess(process.hProcess, 1);
                        return "error\nThe probe took too long.";
                    }
                    return read.Result.Length > 0 ? read.Result : "error\nThe probe said nothing.";
                }
                finally
                {
                    CloseHandle(process.hProcess);
                }
            }
        }

        static string InputDesktopName()
        {
            IntPtr desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
            if (desktop == IntPtr.Zero) return null;
            try
            {
                var name = new StringBuilder(256);
                return GetUserObjectInformation(desktop, UOI_NAME, name, name.Capacity * 2, out _) ? name.ToString() : null;
            }
            finally
            {
                CloseDesktop(desktop);
            }
        }

        // ---- Win32 ----

        const int STARTF_USESTDHANDLES = 0x100;
        const uint CREATE_NO_WINDOW = 0x08000000;
        const uint DESKTOP_READOBJECTS = 0x1;
        const int UOI_NAME = 2;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateProcessW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateProcess(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
                                         bool inheritHandles, uint flags, IntPtr environment, string currentDirectory,
                                         ref HelperService.STARTUPINFO startup, out HelperService.PROCESS_INFORMATION process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetUserObjectInformationW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder info, int length, out int needed);
    }

    /// <summary>
    /// The probe: a short-lived RomCon on the desktop showing a UAC prompt, which reads the prompt or presses Yes or No through
    /// UI Automation and writes what happened to its standard output (see UacReply).
    /// </summary>
    static class UacProbe
    {
        public const string Argument = "--uac-probe";
        const int MaxLine = 300;
        const int MaxText = 1500;
        const int MaxDetails = 80;

        public static int Run(string[] args)
        {
            string result;
            try
            {
                if (args.Length < 3 || !int.TryParse(args[1], out int op) || !int.TryParse(args[2], out int pid)) result = "error\nBad arguments.";
                else result = Probe(op, pid);
            }
            catch (Exception ex)
            {
                result = "error\n" + ex.GetType().Name + ": " + ex.Message;
            }
            try
            {
                using (var stdout = Console.OpenStandardOutput())
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(result);
                    stdout.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception)
            {
                // nobody listening
            }
            return 0;
        }

        /// <summary>Runs the probe as a child of this RomCon, on its own desktop, for --dry-run tests.</summary>
        public static string RunChild(int op, int pid)
        {
            var start = new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, Argument + " " + op + " " + pid)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            using (var p = Process.Start(start))
            {
                var read = p.StandardOutput.ReadToEndAsync();
                if (!read.Wait(12000))
                {
                    try { p.Kill(); } catch (Exception) { }
                    return "error\nThe probe took too long.";
                }
                return read.Result;
            }
        }

        sealed class Element
        {
            public AutomationElement Node;
            public ControlType Type;
            public string Name, Id;
            public bool Enabled, Offscreen, Password;
            public System.Windows.Rect Rect;
        }

        static string Probe(int op, int pid)
        {
            using (var p = Process.GetProcessById(pid))
            {
                if (!string.Equals(p.ProcessName, "consent", StringComparison.OrdinalIgnoreCase)) return "error\nThat isn't a UAC prompt.";
            }

            var windows = new List<IntPtr>();
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out uint owner);
                if (owner == pid && IsWindowVisible(hwnd)) windows.Add(hwnd);
                return true;
            }, IntPtr.Zero);
            if (windows.Count == 0) return "unknown\n#no windows from the prompt on this desktop";

            var details = new List<string>();
            foreach (IntPtr hwnd in windows)
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                string title = root.Current.Name ?? "";
                var all = new List<Element>();
                foreach (AutomationElement node in root.FindAll(TreeScope.Descendants, Condition.TrueCondition))
                {
                    try
                    {
                        var c = node.Current;
                        all.Add(new Element
                        {
                            Node = node, Type = c.ControlType, Name = (c.Name ?? "").Trim(), Id = c.AutomationId ?? "",
                            Enabled = c.IsEnabled, Offscreen = c.IsOffscreen, Password = c.IsPassword, Rect = c.BoundingRectangle,
                        });
                    }
                    catch (ElementNotAvailableException)
                    {
                    }
                }
                details.Add("window '" + OneLine(title) + "' class " + ClassName(hwnd) + (RightToLeft(hwnd) ? " rtl" : ""));
                foreach (var e in all.Take(MaxDetails))
                {
                    details.Add("  " + e.Type.ProgrammaticName.Replace("ControlType.", "") + " '" + OneLine(e.Name) + "'" + (e.Id.Length > 0 ? " id=" + e.Id : "") +
                                " at " + (e.Rect.IsEmpty ? "-" : (int)e.Rect.Left + "," + (int)e.Rect.Top + " " + (int)e.Rect.Width + "x" + (int)e.Rect.Height) +
                                (e.Enabled ? "" : " disabled") + (e.Offscreen ? " offscreen" : "") + (e.Password ? " password" : ""));
                }

                if (!AnswerButtons(all, RightToLeft(hwnd), out Element yes, out Element no)) continue;

                if (op == UacOp.Describe)
                {
                    bool password = all.Any(e => e.Password && !e.Offscreen);
                    var text = new StringBuilder(password ? "password\n" : "ask\n");
                    foreach (string line in Lines(all, title, yes, no)) text.Append(line).Append('\n');
                    foreach (string line in details) text.Append('#').Append(line).Append('\n');
                    return text.ToString();
                }

                Element button = op == UacOp.Allow ? yes : no;
                if (!button.Enabled) return "error\n'" + button.Name + "' can't be pressed yet." + (op == UacOp.Allow ? " Does the prompt want a password?" : "");
                if (!button.Node.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern)) return "error\n'" + button.Name + "' can't be pressed.";
                ((InvokePattern)pattern).Invoke();
                return "ok\n" + button.Name;
            }

            var unknown = new StringBuilder("unknown\nNo Yes and No buttons found.\n");
            foreach (string line in details) unknown.Append('#').Append(line).Append('\n');
            return unknown.ToString();
        }

        /// <summary>
        /// The prompt's Yes and No: the bottom row of buttons, when that has exactly two, Yes being the first in reading order.
        /// Found by place rather than by name, since the names depend on Windows' language.
        /// </summary>
        static bool AnswerButtons(List<Element> all, bool rightToLeft, out Element yes, out Element no)
        {
            yes = no = null;
            var buttons = all.Where(e => e.Type == ControlType.Button && !e.Offscreen && !e.Rect.IsEmpty && e.Rect.Width > 0).ToList();
            if (buttons.Count < 2) return false;
            double bottom = buttons.Max(b => b.Rect.Bottom);
            var row = buttons.Where(b => Math.Abs(b.Rect.Bottom - bottom) < b.Rect.Height / 2).OrderBy(b => b.Rect.Left).ToList();
            if (row.Count != 2) return false;
            yes = rightToLeft ? row[1] : row[0];
            no = rightToLeft ? row[0] : row[1];
            return true;
        }

        /// <summary>What the prompt says, in order, leaving out its title and what's written on its buttons.</summary>
        static IEnumerable<string> Lines(List<Element> all, string title, Element yes, Element no)
        {
            var buttons = all.Where(e => e.Type == ControlType.Button && !e.Rect.IsEmpty).ToList();
            var seen = new HashSet<string>(StringComparer.Ordinal) { title, yes.Name, no.Name };
            int total = 0;
            foreach (var e in all)
            {
                if (e.Type != ControlType.Text || e.Offscreen || e.Name.Length == 0) continue;
                if (buttons.Any(b => b.Rect.Contains(e.Rect))) continue;
                foreach (string part in e.Name.Replace("\r", "").Split('\n'))
                {
                    string line = part.Trim();
                    if (line.Length == 0 || !seen.Add(line)) continue;
                    if (line.Length > MaxLine) line = line.Substring(0, MaxLine) + "…";
                    total += line.Length;
                    if (total > MaxText) yield break;
                    yield return line;
                }
            }
        }

        static string OneLine(string s) => s.Replace("\r", "").Replace("\n", " / ");

        static bool RightToLeft(IntPtr hwnd) => (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_LAYOUTRTL) != 0;

        static string ClassName(IntPtr hwnd)
        {
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, name.Capacity);
            return name.ToString();
        }

        // ---- Win32 ----

        const int GWL_EXSTYLE = -20;
        const int WS_EX_LAYOUTRTL = 0x400000;

        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
    }
}
