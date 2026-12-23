using System;
using System.IO;
using Xunit;

namespace RomCon.Tests
{
    public class VolumeTests
    {
        [Theory]
        [InlineData("Volume: 0.40\n", 40, false)]
        [InlineData("Volume: 0.40 [MUTED]\n", 40, true)]
        [InlineData("Volume: 1.30\n", 130, false)]
        [InlineData("Volume: 0.00\n", 0, false)]
        public void ReadsWpctl(string output, int volume, bool muted)
        {
            Assert.True(SystemVolume.ParseWpctl(output, out int v, out bool m));
            Assert.Equal(volume, v);
            Assert.Equal(muted, m);
        }

        [Theory]
        [InlineData("")]
        [InlineData("Could not connect to PipeWire\n")]
        [InlineData("Volume: nan\n")]
        public void RefusesAnythingElseFromWpctl(string output)
        {
            Assert.False(SystemVolume.ParseWpctl(output, out _, out _));
        }

        [Fact]
        public void ReadsPactl()
        {
            Assert.True(SystemVolume.ParsePactl("Volume: front-left: 85196 / 130% / 6.84 dB,   front-right: 85196 / 130% / 6.84 dB\n", out int volume));
            Assert.Equal(130, volume);
            Assert.False(SystemVolume.ParsePactl("Connection failure: Connection refused\n", out _));
        }

        [Theory]
        [InlineData(40, 2, 42)]
        [InlineData(99, 2, 100)]
        [InlineData(1, -2, 0)]
        [InlineData(130, 2, 130)]  // turned up past 100 on the PC: up doesn't turn it down
        [InlineData(130, -2, 128)]
        public void MovesTheVolume(int from, int delta, int to)
        {
            Assert.Equal(to, SystemVolume.Moved(from, delta));
        }

        [Fact]
        public void ReadsTheCapsLockLight()
        {
            using var folder = new TestFolder();
            Assert.False(UinputBackend.CapsLockLight(folder.Dir)); // no such folder
            void Light(string name, string brightness)
            {
                Directory.CreateDirectory(folder.File(name));
                File.WriteAllText(Path.Combine(folder.File(name), "brightness"), brightness + "\n");
            }
            Light("input3::numlock", "1");
            Light("input3::capslock", "0");
            Assert.False(UinputBackend.CapsLockLight(folder.Dir));
            Light("input9::capslock", "1");
            Assert.True(UinputBackend.CapsLockLight(folder.Dir));
        }
    }
}
