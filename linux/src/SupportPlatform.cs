using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RomCon
{
    /// <summary>
    /// Linux has nothing like Windows' DPAPI for every desktop, so the identity is kept the way SSH keys are, in a file only
    /// this user can read.
    /// </summary>
    static partial class Identity
    {
        const string FileName = "identity.pfx";

        static byte[] Read(string file) => File.ReadAllBytes(file);

        static void Write(string file, byte[] pfx) => Files.WritePrivate(file, pfx);

        static X509Certificate2 Open(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, PfxPassword, X509KeyStorageFlags.EphemeralKeySet);
    }

    static partial class NetInfo
    {
        // Some interfaces that work, Tailscale's among them, say "unknown" rather than "up".
        static bool IsUp(NetworkInterface ni) => ni.OperationalStatus != OperationalStatus.Down;

        static bool IsTailscale(NetworkInterface ni) => ni.Name.StartsWith("tailscale", StringComparison.OrdinalIgnoreCase);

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
            Directory.CreateDirectory(Path.GetDirectoryName(path)); // the folders above it are nobody's secret
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
