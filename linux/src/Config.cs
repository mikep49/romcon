using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RomCon
{
    sealed class PairedDevice
    {
        public string Id;
        public string Name;
        public string TokenHash; // hex SHA-256 of the token the phone holds
        public DateTime PairedUtc;
        public DateTime LastSeenUtc;
    }

    /// <summary>Settings and paired phones, kept as plain text files in ~/.config/romcon, in the same format as on Windows.</summary>
    sealed class Config
    {
        public readonly string Dir;
        public int Port = Proto.DefaultPort;
        /// <summary>Set when --port overrides the saved port, which RomCon then neither moves nor saves.</summary>
        public bool PortFromCommandLine;
        /// <summary>The port in settings.ini, written back in place of one given by --port.</summary>
        int savedPort = Proto.DefaultPort;
        public string ServerName = MachineName();
        public bool NotifyOnConnect = true;
        public ThemeMode Theme = ThemeMode.System;
        /// <summary>Turn the phone's Windows shortcuts (Task view, Snip, Task Manager...) into this desktop's own.</summary>
        public bool TranslateShortcuts = true;
        /// <summary>Keep an entry for RomCon in the desktop's app menu.</summary>
        public bool MenuEntry = true;

        readonly List<PairedDevice> devices = new List<PairedDevice>();
        readonly object gate = new object();

        string SettingsPath => Path.Combine(Dir, "settings.ini");
        string DevicesPath => Path.Combine(Dir, "devices.tsv");

        Config(string dir)
        {
            Dir = dir;
        }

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

        public static Config Load(string dir)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dir));
            Files.CreatePrivateDirectory(dir);
            var c = new Config(dir);
            if (File.Exists(c.SettingsPath))
            {
                foreach (string line in File.ReadAllLines(c.SettingsPath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0 || line.StartsWith("#")) continue;
                    string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "port":
                            if (int.TryParse(value, out int p) && p > 0 && p < 65536) c.Port = c.savedPort = p;
                            break;
                        case "name":
                            if (value.Length > 0) c.ServerName = value;
                            break;
                        case "notify":
                            c.NotifyOnConnect = IsOn(value, c.NotifyOnConnect);
                            break;
                        case "theme":
                            if (Enum.TryParse(value, true, out ThemeMode mode) && Enum.IsDefined(typeof(ThemeMode), mode)) c.Theme = mode;
                            break;
                        case "translate":
                            c.TranslateShortcuts = IsOn(value, c.TranslateShortcuts);
                            break;
                        case "menu":
                            c.MenuEntry = IsOn(value, c.MenuEntry);
                            break;
                    }
                }
            }
            if (File.Exists(c.DevicesPath))
            {
                foreach (string line in File.ReadAllLines(c.DevicesPath, Encoding.UTF8))
                {
                    string[] f = line.TrimEnd('\r').Split('\t');
                    if (f.Length < 5 || f[0].Length == 0) continue;
                    c.devices.Add(new PairedDevice
                    {
                        Id = f[0],
                        Name = f[1],
                        TokenHash = f[2],
                        PairedUtc = ParseDate(f[3]),
                        LastSeenUtc = ParseDate(f[4]),
                    });
                }
            }
            return c;
        }

        static bool IsOn(string value, bool fallback)
        {
            if (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        public void SaveSettings()
        {
            var sb = new StringBuilder();
            sb.Append("# RomCon settings. Restart RomCon after editing by hand.\n");
            if (!PortFromCommandLine) savedPort = Port;
            sb.Append("port=" + savedPort + "\n");
            sb.Append("name=" + ServerName + "\n");
            sb.Append("notify=" + (NotifyOnConnect ? "1" : "0") + "\n");
            sb.Append("theme=" + Theme.ToString().ToLowerInvariant() + "\n");
            sb.Append("translate=" + (TranslateShortcuts ? "1" : "0") + "\n");
            sb.Append("menu=" + (MenuEntry ? "1" : "0") + "\n");
            Files.WriteAtomically(SettingsPath, sb.ToString());
        }

        public List<PairedDevice> Devices
        {
            get { lock (gate) return devices.Select(Clone).ToList(); }
        }

        public bool HasDevices
        {
            get { lock (gate) return devices.Count > 0; }
        }

        /// <summary>Checks a phone's token. On success updates its name and last-seen time.</summary>
        public bool CheckToken(string deviceId, string deviceName, string token)
        {
            lock (gate)
            {
                var d = devices.FirstOrDefault(x => x.Id == deviceId);
                if (d == null || string.IsNullOrEmpty(token)) return false;
                if (!FixedTimeEquals(d.TokenHash, HashToken(token))) return false;
                if (!string.IsNullOrWhiteSpace(deviceName)) d.Name = Clean(deviceName);
                d.LastSeenUtc = DateTime.UtcNow;
                SaveDevicesLocked();
                return true;
            }
        }

        /// <summary>Registers a phone and returns the new secret token it must keep.</summary>
        public string AddDevice(string deviceId, string deviceName)
        {
            string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            lock (gate)
            {
                devices.RemoveAll(x => x.Id == deviceId);
                devices.Add(new PairedDevice
                {
                    Id = Clean(deviceId),
                    Name = Clean(string.IsNullOrWhiteSpace(deviceName) ? "Phone" : deviceName),
                    TokenHash = HashToken(token),
                    PairedUtc = DateTime.UtcNow,
                    LastSeenUtc = DateTime.UtcNow,
                });
                SaveDevicesLocked();
            }
            return token;
        }

        public void RemoveDevice(string deviceId)
        {
            lock (gate)
            {
                devices.RemoveAll(x => x.Id == deviceId);
                SaveDevicesLocked();
            }
        }

        void SaveDevicesLocked()
        {
            var sb = new StringBuilder();
            foreach (var d in devices)
            {
                sb.Append(d.Id).Append('\t').Append(d.Name).Append('\t').Append(d.TokenHash).Append('\t')
                  .Append(d.PairedUtc.ToString("o", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(d.LastSeenUtc.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
            }
            try
            {
                Files.WriteAtomically(DevicesPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Log.Info("Couldn't save paired phones: " + ex.Message);
            }
        }

        static string HashToken(string token)
        {
            return Hex(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        }

        public static string Hex(byte[] bytes)
        {
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
        }

        static string Clean(string s)
        {
            s = (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > 64 ? s.Substring(0, 64) : s;
        }

        static DateTime ParseDate(string s)
        {
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime d) ? d : DateTime.MinValue;
        }

        static PairedDevice Clone(PairedDevice d)
        {
            return new PairedDevice { Id = d.Id, Name = d.Name, TokenHash = d.TokenHash, PairedUtc = d.PairedUtc, LastSeenUtc = d.LastSeenUtc };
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
