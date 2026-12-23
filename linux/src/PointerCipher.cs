using System;
using System.Security.Cryptography;

namespace RomCon
{
    /// <summary>Opens a pointer channel's AES-256-GCM datagrams, with .NET's own AES-GCM.</summary>
    sealed class PointerCipher : IDisposable
    {
        readonly object gate = new object();
        AesGcm aes;

        public PointerCipher(byte[] secret)
        {
            aes = new AesGcm(secret, Proto.UdpTagSize);
        }

        /// <summary>Whether this system's OpenSSL can do AES-GCM, without which phones use TCP for everything.</summary>
        public static bool Supported(out string error)
        {
            error = AesGcm.IsSupported ? null : "this system's OpenSSL has no AES-GCM";
            return error == null;
        }

        /// <summary>
        /// The text of a datagram laid out as nonce, <paramref name="length"/> bytes, tag. Null if it wasn't sealed with this key.
        /// </summary>
        public byte[] Open(byte[] packet, int length)
        {
            var plain = new byte[length];
            lock (gate)
            {
                if (aes == null) return null;
                try
                {
                    aes.Decrypt(packet.AsSpan(0, Proto.UdpNonceSize), packet.AsSpan(Proto.UdpNonceSize, length),
                        packet.AsSpan(packet.Length - Proto.UdpTagSize, Proto.UdpTagSize), plain);
                    return plain;
                }
                catch (CryptographicException)
                {
                    return null;
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                aes?.Dispose();
                aes = null;
            }
        }
    }
}
