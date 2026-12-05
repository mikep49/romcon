using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RomCon
{
    static class Log
    {
        const int MaxLines = 300;
        static readonly object gate = new object();
        static readonly Queue<string> lines = new Queue<string>();
        static string path;

        public static event Action<string> Line;

        public static void Init(string dir)
        {
            path = Path.Combine(dir, "romcon.log");
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 512 * 1024) File.Delete(path);
            }
            catch { }
        }

        public static void Info(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            lock (gate)
            {
                lines.Enqueue(line);
                while (lines.Count > MaxLines) lines.Dequeue();
                if (path != null)
                {
                    try { File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd ") + line + "\n"); } catch { }
                }
            }
            Line?.Invoke(line);
        }

        public static string[] Snapshot()
        {
            lock (gate) return lines.ToArray();
        }
    }

    /// <summary>
    /// The PC's TLS identity: a self-signed certificate made on first run. Linux has nothing like Windows' DPAPI for every
    /// desktop, so it is kept the way SSH keys are, in a file only this user can read.
    /// </summary>
    static class Identity
    {
        const string FileName = "identity.pfx";
        const string PfxPassword = "romcon";

        public static X509Certificate2 LoadOrCreate(string dir)
        {
            string file = Path.Combine(dir, FileName);
            if (File.Exists(file))
            {
                try
                {
                    return Load(File.ReadAllBytes(file));
                }
                catch (Exception ex)
                {
                    Log.Info("Couldn't read the saved identity (" + ex.Message + "); making a new one. Phones will need to pair again.");
                }
            }

            byte[] created;
            using (RSA rsa = RSA.Create(2048))
            {
                var request = new CertificateRequest("CN=RomCon " + Environment.MachineName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(30)))
                {
                    created = cert.Export(X509ContentType.Pfx, PfxPassword);
                }
            }
            Files.WritePrivate(file, created);
            Log.Info("Created a new identity for this PC.");
            return Load(created);
        }

        static X509Certificate2 Load(byte[] pfx)
        {
            return X509CertificateLoader.LoadPkcs12(pfx, PfxPassword, X509KeyStorageFlags.EphemeralKeySet);
        }

        public static string Fingerprint(X509Certificate2 cert)
        {
            return Config.Hex(SHA256.HashData(cert.RawData));
        }

        /// <summary>Short code shown on both screens while pairing so the user can spot a man in the middle.</summary>
        public static string VerifyCode(string fingerprint)
        {
            string s = fingerprint.Substring(0, 8).ToUpperInvariant();
            return s.Substring(0, 4) + " " + s.Substring(4, 4);
        }
    }

    /// <summary>A short-lived PIN the user opens from the PC; the only way a new phone can pair.</summary>
    sealed class Pairing
    {
        public enum Result { Ok, Closed, WrongPin, TooManyAttempts }

        const int MaxFailures = 5;
        readonly object gate = new object();
        string pin;
        DateTime expiresUtc;
        int failures;

        public event Action Changed;

        public string Pin
        {
            get { lock (gate) return Active ? pin : null; }
        }

        public DateTime ExpiresUtc
        {
            get { lock (gate) return expiresUtc; }
        }

        bool Active => pin != null && DateTime.UtcNow < expiresUtc;

        public bool IsActive
        {
            get { lock (gate) return Active; }
        }

        public void Start(TimeSpan duration)
        {
            lock (gate)
            {
                pin = NewPin();
                expiresUtc = DateTime.UtcNow + duration;
                failures = 0;
            }
            Changed?.Invoke();
        }

        public void Stop()
        {
            lock (gate) pin = null;
            Changed?.Invoke();
        }

        public Result TryConsume(string attempt)
        {
            Result result;
            lock (gate)
            {
                if (!Active)
                {
                    result = Result.Closed;
                }
                else if (attempt != null && attempt.Trim() == pin)
                {
                    pin = null;
                    result = Result.Ok;
                }
                else if (++failures >= MaxFailures)
                {
                    pin = null;
                    result = Result.TooManyAttempts;
                }
                else
                {
                    result = Result.WrongPin;
                }
            }
            if (result != Result.WrongPin) Changed?.Invoke();
            return result;
        }

        static string NewPin()
        {
            return RandomNumberGenerator.GetInt32(1000000).ToString("D6");
        }
    }

    sealed class LocalAddress
    {
        public string Label;
        public string Address;
        public bool IsTailscale;
    }

    static class NetInfo
    {
        /// <summary>IPv4 addresses a phone could reach: interfaces with a gateway (Wi-Fi, Ethernet) plus Tailscale.</summary>
        public static List<LocalAddress> Addresses()
        {
            var list = new List<LocalAddress>();
            NetworkInterface[] interfaces;
            try { interfaces = NetworkInterface.GetAllNetworkInterfaces(); }
            catch { return list; }

            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus == OperationalStatus.Down || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties props;
                try { props = ni.GetIPProperties(); } catch { continue; }
                bool hasGateway = false;
                try
                {
                    foreach (var g in props.GatewayAddresses)
                    {
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) hasGateway = true;
                    }
                }
                catch { }
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] b = ua.Address.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue;
                    bool tailscale = (b[0] == 100 && (b[1] & 0xC0) == 64) || ni.Name.StartsWith("tailscale", StringComparison.OrdinalIgnoreCase);
                    if (!tailscale && !hasGateway) continue;
                    list.Add(new LocalAddress { Label = tailscale ? "Tailscale" : Label(ni), Address = ua.Address.ToString(), IsTailscale = tailscale });
                }
            }
            list.Sort((x, y) => x.IsTailscale.CompareTo(y.IsTailscale));
            return list;
        }

        /// <summary>"Wi-Fi" or "Ethernet" rather than names like wlp2s0, which mean little to most people.</summary>
        static string Label(NetworkInterface ni)
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || Directory.Exists("/sys/class/net/" + ni.Name + "/wireless")) return "Wi-Fi";
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) return "Ethernet";
            return ni.Name;
        }
    }

    static class Files
    {
        /// <summary>Writes a file only this user can read, replacing any old one in one step.</summary>
        public static void WritePrivate(string path, byte[] content)
        {
            string tmp = path + ".tmp";
            using (var stream = new FileStream(tmp, new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            }))
            {
                stream.Write(content, 0, content.Length);
            }
            File.Move(tmp, path, true);
        }

        /// <summary>Writes a text file, replacing any old one in one step so a crash never leaves half of it.</summary>
        public static void WriteAtomically(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }

        /// <summary>Creates a folder only this user can open, if it isn't there yet.</summary>
        public static void CreatePrivateDirectory(string path)
        {
            if (Directory.Exists(path)) return;
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
