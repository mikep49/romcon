using System;
using System.Security.Cryptography;
using System.Threading;

namespace RomCon
{
    /// <summary>
    /// The UDP side of one phone's connection. The phone sends pointer movement and scrolling here as
    /// AES-256-GCM datagrams, sealed with a key the PC handed it over TLS.
    /// </summary>
    sealed class PointerChannel : IDisposable
    {
        public readonly uint Id;
        public readonly byte[] Secret;
        public bool Seen; // a valid datagram has arrived; only the UDP thread touches it

        readonly object gate = new object();
        AesGcm aes;

        // Replay window: bit i is set once counter (highest - i) has been accepted.
        ulong highest;
        ulong window;

        // The highest counter whose datagram has been dealt with, for a TCP thread waiting in WaitFor.
        readonly object arrivals = new object();
        ulong processed;

        public PointerChannel(uint id)
        {
            Id = id;
            Secret = RandomNumberGenerator.GetBytes(Proto.UdpKeySize);
            aes = new AesGcm(Secret, Proto.UdpTagSize);
        }

        /// <summary>Whether this system's OpenSSL can do AES-GCM, without which phones use TCP for everything.</summary>
        public static bool Supported => AesGcm.IsSupported;

        /// <summary>
        /// Checks and decrypts one datagram. Returns null for anything forged, damaged or already seen.
        /// Datagrams may arrive out of order, so a counter is accepted once anywhere in the last 64.
        /// </summary>
        public byte[] Open(byte[] packet, out ulong counter)
        {
            counter = 0;
            int length = packet.Length - Proto.UdpNonceSize - Proto.UdpTagSize;
            if (length < 1) return null;
            for (int i = 4; i < Proto.UdpNonceSize; i++) counter = (counter << 8) | packet[i];
            if (counter == 0) return null;
            ulong behind = counter > highest ? 0 : highest - counter;
            if (counter <= highest && (behind >= 64 || (window & (1UL << (int)behind)) != 0)) return null;

            var plain = new byte[length];
            lock (gate)
            {
                if (aes == null) return null;
                try
                {
                    aes.Decrypt(packet.AsSpan(0, Proto.UdpNonceSize), packet.AsSpan(Proto.UdpNonceSize, length),
                        packet.AsSpan(packet.Length - Proto.UdpTagSize, Proto.UdpTagSize), plain);
                }
                catch (CryptographicException)
                {
                    return null;
                }
            }

            if (counter > highest)
            {
                ulong ahead = counter - highest;
                window = ahead >= 64 ? 0 : window << (int)ahead;
                window |= 1;
                highest = counter;
            }
            else
            {
                window |= 1UL << (int)behind;
            }
            return plain;
        }

        /// <summary>The UDP thread calls this once the datagram with this counter has been applied or queued.</summary>
        public void Processed(ulong counter)
        {
            lock (arrivals)
            {
                if (counter > processed) processed = counter;
                Monitor.PulseAll(arrivals);
            }
        }

        /// <summary>
        /// Waits a moment for the datagram with this counter, or a later one. The phone sent it before the TCP
        /// frame now being handled, but the two travel separately and either can get here first. A datagram
        /// that isn't here by the timeout is taken as lost.
        /// </summary>
        public void WaitFor(ulong counter, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            lock (arrivals)
            {
                while (processed < counter)
                {
                    int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || !Monitor.Wait(arrivals, left)) return;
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
