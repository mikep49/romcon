using System;
using System.IO;
using System.Text;

namespace RomCon
{
    /// <summary>The settings only the Windows app has.</summary>
    sealed partial class Config
    {
        public bool AlwaysAdmin;

        void ReadPlatformSetting(string key, string value)
        {
            if (key == "admin") AlwaysAdmin = IsOn(value, AlwaysAdmin);
        }

        void WritePlatformSettings(StringBuilder sb)
        {
            sb.AppendLine("admin=" + (AlwaysAdmin ? "1" : "0"));
        }

        /// <summary>The name phones show for this PC.</summary>
        static string MachineName() => Environment.MachineName;
    }

    static class Files
    {
        /// <summary>Writes a text file, replacing any old one in one step so a crash never leaves half of it.</summary>
        public static void WriteAtomically(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        /// <summary>Creates a folder if it isn't there yet. The user's profile, where it is by default, is already private.</summary>
        public static void CreatePrivateDirectory(string path)
        {
            Directory.CreateDirectory(path);
        }
    }
}
