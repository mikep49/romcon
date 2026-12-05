using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace RomCon
{
    enum DesktopKind { Other, Gnome, Kde, Cinnamon, Xfce, Mate, Budgie, Cosmic }

    /// <summary>Which desktop RomCon runs on, and ways to start its apps.</summary>
    static class Desktop
    {
        public static readonly DesktopKind Kind = Detect();

        /// <summary>A Wayland session, where only devices (uinput) can give input. Otherwise X11.</summary>
        public static readonly bool IsWayland = DetectWayland();

        public static string Name
        {
            get
            {
                switch (Kind)
                {
                    case DesktopKind.Gnome: return "GNOME";
                    case DesktopKind.Kde: return "KDE Plasma";
                    case DesktopKind.Cinnamon: return "Cinnamon";
                    case DesktopKind.Xfce: return "Xfce";
                    case DesktopKind.Mate: return "MATE";
                    case DesktopKind.Budgie: return "Budgie";
                    case DesktopKind.Cosmic: return "COSMIC";
                    default:
                        string d = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
                        return string.IsNullOrEmpty(d) ? "this desktop" : d.Split(':')[0];
                }
            }
        }

        /// <summary>Whether the input method types any character from Ctrl+Shift+U and its hex code, as IBus does.</summary>
        public static bool HasUnicodeEntry
        {
            get
            {
                if (Kind == DesktopKind.Gnome || Kind == DesktopKind.Budgie) return true; // GNOME runs IBus itself
                string gtk = Environment.GetEnvironmentVariable("GTK_IM_MODULE") ?? "";
                string qt = Environment.GetEnvironmentVariable("QT_IM_MODULE") ?? "";
                string xim = Environment.GetEnvironmentVariable("XMODIFIERS") ?? "";
                return gtk == "ibus" || qt == "ibus" || xim.Contains("@im=ibus");
            }
        }

        static DesktopKind Detect()
        {
            string all = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "") + ":" + (Environment.GetEnvironmentVariable("XDG_SESSION_DESKTOP") ?? "");
            var parts = all.ToUpperInvariant().Split(':', StringSplitOptions.RemoveEmptyEntries);
            // Ordered so a desktop built on GNOME ("Budgie:GNOME", "X-Cinnamon") is found as itself.
            if (parts.Contains("BUDGIE")) return DesktopKind.Budgie;
            if (parts.Contains("X-CINNAMON") || parts.Contains("CINNAMON")) return DesktopKind.Cinnamon;
            if (parts.Contains("COSMIC")) return DesktopKind.Cosmic;
            if (parts.Contains("KDE") || parts.Contains("PLASMA") || parts.Contains("PLASMAWAYLAND")) return DesktopKind.Kde;
            if (parts.Contains("XFCE")) return DesktopKind.Xfce;
            if (parts.Contains("MATE")) return DesktopKind.Mate;
            if (parts.Contains("GNOME") || parts.Contains("UBUNTU") || parts.Contains("GNOME-CLASSIC") || parts.Contains("UNITY")) return DesktopKind.Gnome;
            return DesktopKind.Other;
        }

        static bool DetectWayland()
        {
            string type = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
            if (type == "wayland") return true;
            if (type == "x11") return false;
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        }

        /// <summary>Starts the first of these apps that is installed. Each is a desktop file id or a program name.</summary>
        public static bool LaunchFirst(IEnumerable<string> apps)
        {
            foreach (string app in apps)
            {
                string desktopFile = FindDesktopFile(app);
                if (desktopFile != null && LaunchDesktopFile(app, desktopFile)) return true;
                string exe = Shell.Which(app);
                if (exe != null && Shell.Start(exe)) return true;
            }
            return false;
        }

        static bool LaunchDesktopFile(string id, string path)
        {
            if (Shell.Which("gtk-launch") != null && Shell.Run("gtk-launch", new[] { id }, 5000, out _) == 0) return true;
            if (Shell.Which("gio") != null && Shell.Run("gio", new[] { "launch", path }, 5000, out _) == 0) return true;
            foreach (string kio in new[] { "kioclient", "kioclient5" })
            {
                if (Shell.Which(kio) != null && Shell.Run(kio, new[] { "exec", path }, 5000, out _) == 0) return true;
            }
            return false;
        }

        public static string FindDesktopFile(string id)
        {
            foreach (string dir in DataDirs())
            {
                string path = Path.Combine(dir, "applications", id + ".desktop");
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>Where desktop files and icons live, the user's own first.</summary>
        public static IEnumerable<string> DataDirs()
        {
            yield return DataHome;
            string dirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
            if (string.IsNullOrEmpty(dirs)) dirs = "/usr/local/share:/usr/share";
            foreach (string d in dirs.Split(':', StringSplitOptions.RemoveEmptyEntries)) yield return d;
            yield return "/var/lib/flatpak/exports/share";
            yield return Path.Combine(Home, ".local/share/flatpak/exports/share");
        }

        public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static string DataHome
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                return string.IsNullOrEmpty(d) || !Path.IsPathRooted(d) ? Path.Combine(Home, ".local/share") : d;
            }
        }

        public static string ConfigHome
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                return string.IsNullOrEmpty(d) || !Path.IsPathRooted(d) ? Path.Combine(Home, ".config") : d;
            }
        }

        /// <summary>Opens a web page in the user's browser.</summary>
        public static void OpenUrl(string url)
        {
            if (!Shell.Start("xdg-open", url)) Log.Info("Couldn't open " + url + ".");
        }
    }

    /// <summary>Running the desktop's own command-line tools.</summary>
    static class Shell
    {
        /// <summary>The full path of a program on the PATH, or null.</summary>
        public static string Which(string program)
        {
            if (program.Contains('/')) return File.Exists(program) ? program : null;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin";
            foreach (string dir in path.Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir, program);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        /// <summary>Starts a program and leaves it running. False if it couldn't be started.</summary>
        public static bool Start(string program, params string[] args)
        {
            try
            {
                var info = new ProcessStartInfo(program) { UseShellExecute = false };
                foreach (string a in args) info.ArgumentList.Add(a);
                using (Process.Start(info)) { }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Runs a program to the end and returns its exit code and output; -1 if it couldn't start or took too long.</summary>
        public static int Run(string program, string[] args, int timeoutMs, out string output)
        {
            return Run(program, args, timeoutMs, out output, out _);
        }

        public static int Run(string program, string[] args, int timeoutMs, out string output, out string errors)
        {
            output = "";
            errors = "";
            try
            {
                var info = new ProcessStartInfo(program)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                };
                foreach (string a in args) info.ArgumentList.Add(a);
                using (var p = Process.Start(info))
                {
                    p.StandardInput.Close();
                    var stdout = p.StandardOutput.ReadToEndAsync();
                    var stderr = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(true); } catch { }
                        return -1;
                    }
                    output = stdout.Result;
                    errors = stderr.Result;
                    return p.ExitCode;
                }
            }
            catch (Exception)
            {
                return -1;
            }
        }
    }
}
