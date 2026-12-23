using System;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace RomCon
{
    /// <summary>What the server does its own way on Windows: UAC prompts, and a few socket options.</summary>
    sealed partial class RemoteServer
    {
        // Input goes into Windows on these threads, so they run ahead of busy programs (see Program.KeepResponsive).
        const ThreadPriority InputPriority = ThreadPriority.Highest;

        readonly UacWatcher uac;
        readonly object uacSend = new object();
        readonly object uacWatch = new object();

        public RemoteServer(Config config, X509Certificate2 certificate, InputInjector injector, MediaWatcher media, UacWatcher uac, PcClipboard clipboard)
            : this(config, certificate, injector, media, clipboard)
        {
            this.uac = uac;
            uac.Changed += PushUac;
        }

        void Authenticate(SslStream ssl)
        {
            ssl.AuthenticateAsServer(certificate, false, SslProtocols.Tls12, false);
        }

        static void KeepAlive(Socket socket)
        {
            var values = new byte[12];
            BitConverter.GetBytes(1u).CopyTo(values, 0);
            BitConverter.GetBytes((uint)MediaKeepAliveSeconds * 1000).CopyTo(values, 4);
            BitConverter.GetBytes(10000u).CopyTo(values, 8);
            socket.IOControl(IOControlCode.KeepAliveValues, values, null);
        }

        /// <summary>Stops Windows from failing the next Receive when a phone has gone away.</summary>
        static void PrepareUdp(Socket socket)
        {
            const int SIO_UDP_CONNRESET = -1744830452;
            socket.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null);
        }

        /// <summary>The prompt phones should show: none while remote control is paused, since they couldn't answer it.</summary>
        UacPrompt UacNow => paused ? null : uac.Current;

        partial void WatchUac()
        {
            // One at a time, so a phone leaving can't turn the watch off just after another arrived.
            lock (uacWatch)
            {
                bool any;
                lock (sessions) any = sessions.Count > 0;
                if (!any) lock (mediaLinks) any = mediaLinks.Count > 0;
                uac.Watching = any;
            }
        }

        partial void PushUac()
        {
            lock (uacSend)
            {
                UacPrompt now = UacNow;
                // Media links too, so a phone with RomCon closed can show the prompt as a notification.
                foreach (var s in Sessions.Concat(MediaLinks)) SendUac(s, now);
            }
        }

        partial void ShowUac(ClientSession s)
        {
            lock (uacSend) SendUac(s, UacNow);
        }

        partial void AnswerUac(ClientSession s, Frame f)
        {
            uint id = f.U32();
            uac.Answer(id, f.U8() != 0, s.DeviceName);
        }

        static void SendUac(ClientSession s, UacPrompt p)
        {
            s.Send(new FrameBuilder(Proto.Uac).U32(p?.Id ?? 0).U8(p?.State ?? Proto.UacNone).Str(p?.Text ?? "").Build());
        }
    }
}
