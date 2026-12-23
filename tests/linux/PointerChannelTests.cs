using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace RomCon.Tests
{
    public class PointerChannelTests
    {
        static byte[] Seal(PointerChannel channel, ulong counter)
        {
            byte[] text = Encoding.ASCII.GetBytes("n" + counter);
            var packet = new byte[Proto.UdpNonceSize + text.Length + Proto.UdpTagSize];
            BinaryPrimitives.WriteUInt32BigEndian(packet, channel.Id);
            BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(4), counter);
            using var aes = new AesGcm(channel.Secret, Proto.UdpTagSize);
            aes.Encrypt(packet.AsSpan(0, Proto.UdpNonceSize), text, packet.AsSpan(Proto.UdpNonceSize, text.Length), packet.AsSpan(Proto.UdpNonceSize + text.Length));
            return packet;
        }

        static bool Accepts(PointerChannel channel, ulong counter)
        {
            byte[] plain = channel.Open(Seal(channel, counter), out ulong read);
            if (plain == null) return false;
            Assert.Equal("n" + counter, Encoding.ASCII.GetString(plain));
            Assert.Equal(counter, read);
            return true;
        }

        [Fact]
        public void TakesEachDatagramOnce()
        {
            using var channel = new PointerChannel(7);
            Assert.False(Accepts(channel, 0));
            Assert.True(Accepts(channel, 1));
            Assert.False(Accepts(channel, 1));
            Assert.True(Accepts(channel, 70));
            Assert.False(Accepts(channel, 6));  // too late to tell whether it came before
            Assert.True(Accepts(channel, 7));
            Assert.True(Accepts(channel, 69));  // out of order, but new
            Assert.False(Accepts(channel, 69));
            Assert.False(Accepts(channel, 70));
            Assert.True(Accepts(channel, 1000));
            Assert.False(Accepts(channel, 70));
        }

        [Fact]
        public void AForgeryDoesNotMoveTheWindow()
        {
            using var channel = new PointerChannel(7);
            Assert.True(Accepts(channel, 1));
            byte[] forged = Seal(channel, 5000);
            forged[^1] ^= 1;
            Assert.Null(channel.Open(forged, out _));
            Assert.True(Accepts(channel, 2));
        }
    }
}
