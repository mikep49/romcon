using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RomCon
{
    /// <summary>On Windows the identity is kept encrypted with DPAPI, so only this user's programs can open it.</summary>
    static partial class Identity
    {
        const string FileName = "identity.bin";
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RomCon identity v1");

        static byte[] Read(string file) => ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser);

        static void Write(string file, byte[] pfx) => File.WriteAllBytes(file, ProtectedData.Protect(pfx, Entropy, DataProtectionScope.CurrentUser));

        static X509Certificate2 Open(byte[] pfx) => new X509Certificate2(pfx, PfxPassword, X509KeyStorageFlags.UserKeySet);
    }

    static partial class NetInfo
    {
        static bool IsUp(NetworkInterface ni) => ni.OperationalStatus == OperationalStatus.Up;

        static bool IsTailscale(NetworkInterface ni) => ni.Description.IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) >= 0;

        static string Label(NetworkInterface ni) => ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : ni.Name;
    }
}
