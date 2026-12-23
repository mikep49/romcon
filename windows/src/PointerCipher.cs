using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RomCon
{
    /// <summary>Opens a pointer channel's AES-256-GCM datagrams with Windows CNG. The .NET Framework has no managed AES-GCM.</summary>
    sealed class PointerCipher : IDisposable
    {
        static readonly object opening = new object();
        static IntPtr algorithm;

        readonly object gate = new object();
        IntPtr key;

        public PointerCipher(byte[] secret)
        {
            if (!Supported(out string error)) throw new CryptographicException(error);
            Check(BCryptGenerateSymmetricKey(algorithm, out key, IntPtr.Zero, 0, secret, secret.Length, 0));
        }

        /// <summary>Whether Windows can do AES-GCM, without which phones use TCP for everything.</summary>
        public static bool Supported(out string error)
        {
            error = null;
            lock (opening)
            {
                if (algorithm != IntPtr.Zero) return true;
                try
                {
                    Check(BCryptOpenAlgorithmProvider(out IntPtr handle, "AES", null, 0));
                    byte[] mode = Encoding.Unicode.GetBytes("ChainingModeGCM\0");
                    Check(BCryptSetProperty(handle, "ChainingMode", mode, mode.Length, 0));
                    algorithm = handle;
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>
        /// The text of a datagram laid out as nonce, <paramref name="length"/> bytes, tag. Null if it wasn't sealed with this key.
        /// </summary>
        public byte[] Open(byte[] packet, int length)
        {
            var plain = new byte[length];
            GCHandle pin = GCHandle.Alloc(packet, GCHandleType.Pinned);
            try
            {
                var info = new AuthInfo
                {
                    cbSize = Marshal.SizeOf(typeof(AuthInfo)),
                    dwInfoVersion = 1,
                    pbNonce = Marshal.UnsafeAddrOfPinnedArrayElement(packet, 0),
                    cbNonce = Proto.UdpNonceSize,
                    pbTag = Marshal.UnsafeAddrOfPinnedArrayElement(packet, packet.Length - Proto.UdpTagSize),
                    cbTag = Proto.UdpTagSize,
                };
                lock (gate)
                {
                    if (key == IntPtr.Zero) return null;
                    int status = BCryptDecrypt(key, Marshal.UnsafeAddrOfPinnedArrayElement(packet, Proto.UdpNonceSize), length,
                        ref info, IntPtr.Zero, 0, plain, plain.Length, out int written, 0);
                    return status == 0 && written == length ? plain : null;
                }
            }
            finally
            {
                pin.Free();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (key != IntPtr.Zero) BCryptDestroyKey(key);
                key = IntPtr.Zero;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct AuthInfo
        {
            public int cbSize;
            public int dwInfoVersion;
            public IntPtr pbNonce;
            public int cbNonce;
            public IntPtr pbAuthData;
            public int cbAuthData;
            public IntPtr pbTag;
            public int cbTag;
            public IntPtr pbMacContext;
            public int cbMacContext;
            public int cbAAD;
            public long cbData;
            public int dwFlags;
        }

        static void Check(int status)
        {
            if (status != 0) throw new CryptographicException("Windows cryptography error 0x" + status.ToString("X8"));
        }

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string algorithmId, string implementation, uint flags);

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        static extern int BCryptSetProperty(IntPtr handle, string property, byte[] input, int inputSize, uint flags);

        [DllImport("bcrypt.dll")]
        static extern int BCryptGenerateSymmetricKey(IntPtr algorithm, out IntPtr key, IntPtr keyObject, int keyObjectSize, byte[] secret, int secretSize, uint flags);

        [DllImport("bcrypt.dll")]
        static extern int BCryptDecrypt(IntPtr key, IntPtr input, int inputSize, ref AuthInfo info, IntPtr iv, int ivSize, byte[] output, int outputSize, out int written, uint flags);

        [DllImport("bcrypt.dll")]
        static extern int BCryptDestroyKey(IntPtr key);
    }
}
