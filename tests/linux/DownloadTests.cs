using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace RomCon.Tests
{
    public class DownloadTests
    {
        /// <summary>A connection that has gone quiet without closing.</summary>
        sealed class Quiet : MemoryStream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                await Task.Delay(Timeout.Infinite, cancel);
                return 0;
            }
        }

        [Fact]
        public void GivesUpOnAConnectionThatWentQuiet()
        {
            var ex = Assert.Throws<UpdateException>(() => Updater.Read(new Quiet(), new byte[10], CancellationToken.None, TimeSpan.FromMilliseconds(50)));
            Assert.Equal("The download stopped part way.", ex.Message);
            using var deadline = new CancellationTokenSource(50);
            ex = Assert.Throws<UpdateException>(() => Updater.Read(new Quiet(), new byte[10], deadline.Token));
            Assert.Equal("The download took too long.", ex.Message);
        }

        [Fact]
        public void ReadsWhatIsThere()
        {
            var buffer = new byte[10];
            Assert.Equal(3, Updater.Read(new MemoryStream(new byte[] { 1, 2, 3 }), buffer, CancellationToken.None));
            Assert.Equal(new byte[] { 1, 2, 3 }, buffer[..3]);
        }
    }
}
