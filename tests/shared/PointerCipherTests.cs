using System;
using System.Linq;
using System.Text;
using Xunit;

namespace RomCon.Tests
{
    public class PointerCipherTests
    {
        static readonly byte[] Secret = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

        /// <summary>"move it" sealed with that key and nonce 00000001 0000000000000002, by OpenSSL.</summary>
        static byte[] Sealed()
        {
            const string hex = "000000010000000000000002bdc7229e3b2c9694ef89b57906c4af90613cb270b0d783";
            return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        }

        [Fact]
        public void OpensWhatAPhoneSealed()
        {
            Assert.True(PointerCipher.Supported(out string error), error);
            using (var cipher = new PointerCipher(Secret))
            {
                Assert.Equal("move it", Encoding.ASCII.GetString(cipher.Open(Sealed(), 7)));
            }
        }

        [Fact]
        public void RefusesAnythingChanged()
        {
            using (var cipher = new PointerCipher(Secret))
            {
                for (int i = 0; i < Sealed().Length; i++)
                {
                    byte[] packet = Sealed();
                    packet[i] ^= 1;
                    Assert.Null(cipher.Open(packet, 7));
                }
                Assert.NotNull(cipher.Open(Sealed(), 7));
            }
        }

        [Fact]
        public void RefusesDatagramsTooShortToBeOne()
        {
            using (var channel = new PointerChannel(1))
            {
                for (int length = 0; length < 40; length++) Assert.Null(channel.Open(new byte[length], out _));
            }
        }
    }
}
