using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace RomCon
{
    /// <summary>What the server does its own way on Linux.</summary>
    sealed partial class RemoteServer
    {
        const ThreadPriority InputPriority = ThreadPriority.Normal;

        SslStreamCertificateContext certificateContext;

        void Authenticate(SslStream ssl)
        {
            // Built once, and offline: the certificate is self-signed, so there's no chain to go looking for.
            certificateContext ??= SslStreamCertificateContext.Create(certificate, null, offline: true);
            ssl.AuthenticateAsServer(new SslServerAuthenticationOptions
            {
                ServerCertificateContext = certificateContext,
                EnabledSslProtocols = SslProtocols.Tls12,
                ClientCertificateRequired = false,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            });
        }

        static void KeepAlive(Socket socket)
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, MediaKeepAliveSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 5);
        }

        static void PrepareUdp(Socket socket)
        {
        }
    }
}
