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

    /// <summary>
    /// Settings and paired phones, kept as plain text files: in %APPDATA%\RomCon on Windows, ~/.config/romcon on Linux. Each app
    /// adds the settings only it has in its own ConfigPlatform.cs.
    /// </summary>
    sealed partial class Config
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

        readonly List<PairedDevice> devices = new List<PairedDevice>();
        readonly object gate = new object();

        string SettingsPath => Path.Combine(Dir, "settings.ini");
        string DevicesPath => Path.Combine(Dir, "devices.tsv");

        Config(string dir)
        {
            Dir = dir;
        }

        public static Config Load(string dir)
        {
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
                        default:
                            c.ReadPlatformSetting(key, value);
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
            sb.AppendLine("# RomCon settings. Restart RomCon after editing by hand.");
            if (!PortFromCommandLine) savedPort = Port;
            sb.AppendLine("port=" + savedPort);
            sb.AppendLine("name=" + ServerName);
            sb.AppendLine("notify=" + (NotifyOnConnect ? "1" : "0"));
            sb.AppendLine("theme=" + Theme.ToString().ToLowerInvariant());
            WritePlatformSettings(sb);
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
                if (!string.IsNullOrWhiteSpace(deviceName)) d.Name = CleanName(deviceName);
                d.LastSeenUtc = DateTime.UtcNow;
                SaveDevicesLocked();
                return true;
            }
        }

        /// <summary>Registers a phone and returns the new secret token it must keep.</summary>
        public string AddDevice(string deviceId, string deviceName)
        {
            byte[] raw = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(raw);
            string token = Convert.ToBase64String(raw);
            lock (gate)
            {
                devices.RemoveAll(x => x.Id == deviceId);
                devices.Add(new PairedDevice
                {
                    Id = Clean(deviceId),
                    Name = CleanName(deviceName),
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
                  .Append(d.LastSeenUtc.ToString("o", CultureInfo.InvariantCulture)).Append(Environment.NewLine);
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
            using (var sha = SHA256.Create())
            {
                return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(token)));
            }
        }

        public static string Hex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        /// <summary>A phone's name as one short line of text, fit for the log and the window.</summary>
        public static string CleanName(string name)
        {
            name = Clean(name);
            return name.Length == 0 ? "Phone" : name;
        }

        static string Clean(string s)
        {
            var sb = new StringBuilder(64);
            // Control characters would start new lines in the log and in devices.tsv.
            foreach (char c in s ?? "") sb.Append(char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c);
            string clean = sb.ToString().Trim();
            if (clean.Length <= 64) return clean;
            return clean.Substring(0, char.IsHighSurrogate(clean[63]) ? 63 : 64);
        }

        static DateTime ParseDate(string s)
        {
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime d) ? d : DateTime.MinValue;
        }

        static PairedDevice Clone(PairedDevice d)
        {
            return new PairedDevice { Id = d.Id, Name = d.Name, TokenHash = d.TokenHash, PairedUtc = d.PairedUtc, LastSeenUtc = d.LastSeenUtc };
        }
    }
}
