using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace RomCon
{
    /// <summary>
    /// RomCon's place on the desktop: starting it at login (an entry in ~/.config/autostart), and an entry in the app menu
    /// with its icon. An AppImage brings neither by itself, so RomCon writes them, pointing at wherever the AppImage is now.
    /// </summary>
    static class Startup
    {
        /// <summary>The desktop file id: notifications and the window's WM_CLASS use it to find RomCon's name and icon.</summary>
        public const string DesktopId = "romcon";

        /// <summary>The AppImage RomCon runs from, or null when it runs some other way (as when built from source).</summary>
        public static string AppImage
        {
            get
            {
                string path = Environment.GetEnvironmentVariable("APPIMAGE");
                return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
            }
        }

        /// <summary>What to start to run RomCon again.</summary>
        public static string Program => AppImage ?? Environment.ProcessPath;

        static string AutostartPath => Path.Combine(Desktop.ConfigHome, "autostart", DesktopId + ".desktop");
        static string MenuPath => Path.Combine(Desktop.DataHome, "applications", DesktopId + ".desktop");
        static string IconsDir => Path.Combine(Desktop.DataHome, "icons", "hicolor");

        /// <summary>A copy of the icon for notifications, kept with RomCon's settings.</summary>
        public static string NotificationIcon(Config config)
        {
            string path = Path.Combine(config.Dir, "romcon.png");
            try
            {
                byte[] icon = Resource("RomCon.icon.png");
                if (!File.Exists(path) || new FileInfo(path).Length != icon.Length) File.WriteAllBytes(path, icon);
                return path;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static bool Enabled => File.Exists(AutostartPath);

        /// <summary>Starts RomCon at login, in the background, or stops doing so.</summary>
        public static void Set(bool enabled)
        {
            if (enabled)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AutostartPath));
                InstallIcons();
                Files.WriteAtomically(AutostartPath, Entry(true));
            }
            else
            {
                File.Delete(AutostartPath);
                if (!File.Exists(MenuPath)) RemoveIcons();
            }
        }

        /// <summary>Adds RomCon to the app menu, or takes it away. Only an AppImage gets an entry; a build from source has its own ways.</summary>
        public static void SetMenuEntry(bool enabled)
        {
            if (enabled && AppImage != null && !OtherEntryExists())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MenuPath));
                InstallIcons();
                Files.WriteAtomically(MenuPath, Entry(false));
                RefreshMenu();
            }
            else if (!enabled && File.Exists(MenuPath) && IsOurs(MenuPath))
            {
                File.Delete(MenuPath);
                if (!Enabled) RemoveIcons();
                RefreshMenu();
            }
        }

        /// <summary>
        /// At each start: points the entries at this AppImage, which may have moved or been renamed since they were written,
        /// and adds the menu entry the first time.
        /// </summary>
        public static void Settle(Config config)
        {
            try
            {
                if (Enabled && IsOurs(AutostartPath) && File.ReadAllText(AutostartPath) != Entry(true))
                {
                    Files.WriteAtomically(AutostartPath, Entry(true));
                    InstallIcons();
                }
                if (AppImage != null)
                {
                    bool current = File.Exists(MenuPath) && File.ReadAllText(MenuPath) == Entry(false);
                    if (config.MenuEntry && !current) SetMenuEntry(true);
                    if (!config.MenuEntry && File.Exists(MenuPath)) SetMenuEntry(false);
                }
            }
            catch (Exception ex)
            {
                Log.Info("Couldn't update RomCon's desktop entries: " + ex.Message);
            }
        }

        static string Entry(bool autostart)
        {
            var sb = new StringBuilder();
            sb.Append("[Desktop Entry]\n");
            sb.Append("Type=Application\n");
            sb.Append("Name=RomCon\n");
            sb.Append("GenericName=Phone remote control\n");
            sb.Append("Comment=Control this PC from your Android phone\n");
            sb.Append("Exec=" + Quote(Program) + (autostart ? " --minimized" : "") + "\n");
            sb.Append("TryExec=" + Escape(Program) + "\n"); // hides the entry once the AppImage is gone
            sb.Append("Icon=" + DesktopId + "\n");
            sb.Append("Terminal=false\n");
            sb.Append("Categories=Utility;Network;RemoteAccess;\n");
            sb.Append("Keywords=remote;phone;android;trackpad;mouse;keyboard;media;\n");
            sb.Append("StartupWMClass=" + DesktopId + "\n");
            if (autostart)
            {
                sb.Append("X-GNOME-Autostart-enabled=true\n");
                sb.Append("X-KDE-autostart-after=panel\n");
            }
            sb.Append("X-RomCon=1\n");
            return sb.ToString();
        }

        /// <summary>An Exec argument, quoted as the desktop entry spec asks: \ " ` $ escaped inside the quotes, then the string escapes.</summary>
        static string Quote(string arg)
        {
            var quoted = new StringBuilder("\"");
            foreach (char c in arg)
            {
                if (c == '"' || c == '`' || c == '$' || c == '\\') quoted.Append('\\');
                quoted.Append(c);
            }
            quoted.Append('"');
            return Escape(quoted.ToString()).Replace("%", "%%");
        }

        static string Escape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r");
        }

        static bool IsOurs(string path)
        {
            try
            {
                return File.ReadAllText(path).Contains("\nX-RomCon=1");
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>True if something else (AppImageLauncher, Gear Lever) already put this AppImage in the menu.</summary>
        static bool OtherEntryExists()
        {
            string program = AppImage;
            string dir = Path.GetDirectoryName(MenuPath);
            if (program == null || !Directory.Exists(dir)) return false;
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*.desktop"))
                {
                    if (file == MenuPath) continue;
                    var info = new FileInfo(file);
                    if (info.Length > 64 * 1024) continue;
                    string text = File.ReadAllText(file);
                    if (text.Contains(program) || text.Contains(Escape(program))) return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        static void InstallIcons()
        {
            foreach (var (folder, name, resource) in Icons())
            {
                string path = Path.Combine(IconsDir, folder, "apps", name);
                byte[] content = Resource(resource);
                if (File.Exists(path) && new FileInfo(path).Length == content.Length) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, content);
            }
        }

        static void RemoveIcons()
        {
            foreach (var (folder, name, _) in Icons())
            {
                try { File.Delete(Path.Combine(IconsDir, folder, "apps", name)); } catch (Exception) { }
            }
        }

        static IEnumerable<(string Folder, string Name, string Resource)> Icons()
        {
            yield return ("256x256", DesktopId + ".png", "RomCon.icon.png");
            yield return ("scalable", DesktopId + ".svg", "RomCon.icon.svg");
        }

        public static byte[] Resource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        /// <summary>Most menus notice a new entry by themselves; this is for the ones that keep a cache.</summary>
        static void RefreshMenu()
        {
            string dir = Path.GetDirectoryName(MenuPath);
            if (Shell.Which("update-desktop-database") != null) Shell.Run("update-desktop-database", new[] { "-q", dir }, 5000, out _);
        }
    }
}
