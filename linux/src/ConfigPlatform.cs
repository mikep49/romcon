using System;
using System.IO;
using System.Text;

namespace RomCon
{
    /// <summary>The settings only the Linux app has, and where it keeps them all.</summary>
    sealed partial class Config
    {
        /// <summary>Turn the phone's Windows shortcuts (Task view, Snip, Task Manager...) into this desktop's own.</summary>
        public bool TranslateShortcuts = true;
        /// <summary>Keep an entry for RomCon in the desktop's app menu.</summary>
        public bool MenuEntry = true;

        /// <summary>~/.config/romcon, or wherever XDG_CONFIG_HOME points.</summary>
        public static string DefaultDir
        {
            get
            {
                string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrEmpty(config) || !Path.IsPathRooted(config))
                {
                    config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
                }
                return Path.Combine(config, "romcon");
            }
        }

        void ReadPlatformSetting(string key, string value)
        {
            if (key == "translate") TranslateShortcuts = IsOn(value, TranslateShortcuts);
            else if (key == "menu") MenuEntry = IsOn(value, MenuEntry);
        }

        void WritePlatformSettings(StringBuilder sb)
        {
            sb.AppendLine("translate=" + (TranslateShortcuts ? "1" : "0"));
            sb.AppendLine("menu=" + (MenuEntry ? "1" : "0"));
        }

        /// <summary>The name phones show for this PC: the "pretty" host name if one is set (as GNOME's Settings, About does), else the host name.</summary>
        static string MachineName()
        {
            try
            {
                foreach (string line in File.ReadAllLines("/etc/machine-info"))
                {
                    if (!line.StartsWith("PRETTY_HOSTNAME=")) continue;
                    string value = line.Substring(16).Trim().Trim('"', '\'');
                    if (value.Length > 0) return value;
                }
            }
            catch { }
            return Environment.MachineName;
        }
    }
}
