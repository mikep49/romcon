using System;
using System.IO;
using Xunit;

namespace RomCon.Tests
{
    public class BusTests
    {
        [Fact]
        public void TheEnvironmentsAddressComesFirst()
        {
            using var folder = new TestFolder();
            Directory.CreateDirectory(folder.Dir);
            File.WriteAllText(folder.File("bus"), "");
            Assert.Equal("unix:path=/somewhere", Bus.SessionAddress("unix:path=/somewhere", folder.Dir, () => "asked"));
        }

        [Fact]
        public void WithoutOneItIsSystemdsSocket()
        {
            using var folder = new TestFolder();
            Directory.CreateDirectory(folder.Dir);
            string socket = folder.File("bus");
            Assert.Equal("asked", Bus.SessionAddress(null, folder.Dir, () => "asked"));
            File.WriteAllText(socket, "");
            Assert.Equal("unix:path=" + socket, Bus.SessionAddress("", folder.Dir, () => "asked"));
        }

        [Fact]
        public void NoBusIsNotACrash()
        {
            Assert.Null(Bus.SessionAddress(null, null, () => throw new DllNotFoundException("libX11")));
        }
    }
}
