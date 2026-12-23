using System;
using System.IO;
using System.Linq;
using Xunit;

namespace RomCon.Tests
{
    public class ConfigTests
    {
        [Fact]
        public void SettingsSurviveARestart()
        {
            using (var folder = new TestFolder())
            {
                var config = Config.Load(folder.Dir);
                Assert.Equal(Proto.DefaultPort, config.Port);
                config.Port = 45505;
                config.ServerName = "Büro = PC";
                config.NotifyOnConnect = false;
                config.Theme = ThemeMode.Dark;
                config.SaveSettings();

                config = Config.Load(folder.Dir);
                Assert.Equal(45505, config.Port);
                Assert.Equal("Büro = PC", config.ServerName);
                Assert.False(config.NotifyOnConnect);
                Assert.Equal(ThemeMode.Dark, config.Theme);
            }
        }

        [Fact]
        public void BadSettingsKeepTheDefaults()
        {
            using (var folder = new TestFolder())
            {
                Directory.CreateDirectory(folder.Dir);
                File.WriteAllLines(folder.File("settings.ini"), new[] { "# comment", "port=99999", "notify=maybe", "theme=7", "nonsense", "=x" });
                var config = Config.Load(folder.Dir);
                Assert.Equal(Proto.DefaultPort, config.Port);
                Assert.True(config.NotifyOnConnect);
                Assert.Equal(ThemeMode.System, config.Theme);
            }
        }

        [Fact]
        public void PortFromTheCommandLineIsNotSaved()
        {
            using (var folder = new TestFolder())
            {
                var config = Config.Load(folder.Dir);
                config.Port = 46505;
                config.SaveSettings();

                config = Config.Load(folder.Dir);
                config.Port = 50599;
                config.PortFromCommandLine = true;
                config.SaveSettings();
                Assert.Equal(46505, Config.Load(folder.Dir).Port);
            }
        }

        [Fact]
        public void OnlyThePairedPhonesTokenWorks()
        {
            using (var folder = new TestFolder())
            {
                var config = Config.Load(folder.Dir);
                string token = config.AddDevice("phone-1", "Pixel");
                Assert.True(config.CheckToken("phone-1", "Pixel", token));
                Assert.False(config.CheckToken("phone-1", "Pixel", token + "x"));
                Assert.False(config.CheckToken("phone-1", "Pixel", ""));
                Assert.False(config.CheckToken("phone-1", "Pixel", null));
                Assert.False(config.CheckToken("phone-2", "Pixel", token));
                Assert.DoesNotContain(token, File.ReadAllText(folder.File("devices.tsv")));

                config = Config.Load(folder.Dir);
                Assert.True(config.CheckToken("phone-1", "Pixel 11", token));
                Assert.Equal("Pixel 11", config.Devices.Single().Name);

                config.RemoveDevice("phone-1");
                Assert.False(config.CheckToken("phone-1", "Pixel", token));
                Assert.False(Config.Load(folder.Dir).HasDevices);
            }
        }

        [Fact]
        public void PairingAgainReplacesTheToken()
        {
            using (var folder = new TestFolder())
            {
                var config = Config.Load(folder.Dir);
                string old = config.AddDevice("phone-1", "Pixel");
                string token = config.AddDevice("phone-1", "Pixel");
                Assert.False(config.CheckToken("phone-1", "Pixel", old));
                Assert.True(config.CheckToken("phone-1", "Pixel", token));
                Assert.Single(config.Devices);
            }
        }

        [Theory]
        [InlineData("Pixel 11", "Pixel 11")]
        [InlineData("  ", "Phone")]
        [InlineData(null, "Phone")]
        [InlineData("a\r\nb\tc\u2028d", "a  b c d")]
        public void DeviceNamesAreOneLineOfText(string name, string clean)
        {
            Assert.Equal(clean, Config.CleanName(name));
        }

        [Fact]
        public void LongDeviceNamesAreCutBetweenCharacters()
        {
            Assert.Equal(64, Config.CleanName(new string('x', 500)).Length);
            Assert.Equal(new string('x', 63), Config.CleanName(new string('x', 63) + "😀😀"));
        }

        [Fact]
        public void IdentityStaysTheSame()
        {
            using (var folder = new TestFolder())
            {
                Config.Load(folder.Dir);
                string fingerprint = Identity.Fingerprint(Identity.LoadOrCreate(folder.Dir));
                Assert.Equal(64, fingerprint.Length);
                Assert.Equal(fingerprint, Identity.Fingerprint(Identity.LoadOrCreate(folder.Dir)));
                Assert.Equal("ABCD 1234", Identity.VerifyCode("abcd1234ffff"));
            }
        }
    }
}
