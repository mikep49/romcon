using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using Xunit;

namespace RomCon.Tests
{
    /// <summary>A whole server, spoken to as a phone would.</summary>
    public sealed class ServerTests : IDisposable
    {
        readonly TestFolder folder = new TestFolder();
        readonly Config config;
        readonly RemoteServer server;
        readonly List<string> log = new List<string>();

        public ServerTests()
        {
            config = Config.Load(folder.Dir);
            config.ServerName = "Test PC";
            config.Port = FreePort();
            config.PortFromCommandLine = true;
            Log.Line += OnLog;
            server = ServerSetup.DryRun(config, Identity.LoadOrCreate(folder.Dir));
            server.Start();
            Assert.Null(server.StartError);
        }

        public void Dispose()
        {
            server.Stop();
            Log.Line -= OnLog;
            folder.Dispose();
        }

        static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        void OnLog(string line)
        {
            lock (log) log.Add(line);
        }

        /// <summary>Waits for the server to log a line ending in this, and returns its place in the log.</summary>
        int Logged(string text)
        {
            for (int i = 0; i < 300; i++)
            {
                lock (log)
                {
                    int found = log.FindIndex(x => x.EndsWith(text));
                    if (found >= 0) return found;
                }
                Thread.Sleep(10);
            }
            lock (log) throw new Exception("Not logged: " + text + "\nLog:\n" + string.Join("\n", log));
        }

        sealed class Phone : IDisposable
        {
            readonly TcpClient tcp;
            readonly SslStream ssl;

            public Phone(RemoteServer server)
            {
                tcp = new TcpClient("127.0.0.1", server.Port) { ReceiveTimeout = 5000, NoDelay = true };
                ssl = new SslStream(tcp.GetStream(), false, (sender, certificate, chain, errors) =>
                    Identity.Fingerprint(new System.Security.Cryptography.X509Certificates.X509Certificate2(certificate)) == server.Fingerprint);
                ssl.AuthenticateAsClient("romcon", null, SslProtocols.Tls12, false);
            }

            public void Send(FrameBuilder frame)
            {
                byte[] bytes = frame.Build();
                ssl.Write(bytes, 0, bytes.Length);
                ssl.Flush();
            }

            /// <summary>The next frame of this type, passing over others.</summary>
            public Frame Receive(byte type)
            {
                Frame f;
                while ((f = FrameIO.Read(ssl)) != null)
                {
                    if (f.Type == type) return f;
                }
                throw new EndOfStreamException("The server hung up.");
            }

            public void Hello(byte mode, string secret, string name = "Test phone", int version = Proto.Version, byte role = Proto.RoleControl)
            {
                Send(new FrameBuilder(Proto.Hello).U8(version).Str("test-id").Str(name).U8(mode).Str(secret).U8(role));
            }

            public int Rejected() => Receive(Proto.Rejected).U8();

            /// <summary>Returns the token.</summary>
            public string Welcomed()
            {
                Frame f = Receive(Proto.Welcome);
                Assert.Equal("Test PC", f.Str());
                return f.Str();
            }

            public void Dispose()
            {
                ssl.Dispose();
                tcp.Close();
            }
        }

        string Pair()
        {
            server.Pairing.Start(TimeSpan.FromMinutes(1));
            using (var phone = new Phone(server))
            {
                phone.Hello(Proto.AuthPin, server.Pairing.Pin);
                return phone.Welcomed();
            }
        }

        Phone Connect(string token, byte role = Proto.RoleControl)
        {
            var phone = new Phone(server);
            phone.Hello(Proto.AuthToken, token, role: role);
            Assert.Equal("", phone.Welcomed());
            return phone;
        }

        [Fact]
        public void OnlyPairedPhonesGetIn()
        {
            using (var phone = new Phone(server))
            {
                phone.Hello(Proto.AuthToken, "made up");
                Assert.Equal(Proto.RejectNotPaired, phone.Rejected());
            }
            using (var phone = new Phone(server))
            {
                phone.Hello(Proto.AuthPin, "123456");
                Assert.Equal(Proto.RejectPairingClosed, phone.Rejected());
            }
            string token = Pair();
            using (var phone = new Phone(server))
            {
                phone.Hello(Proto.AuthToken, token, version: 99);
                Assert.Equal(Proto.RejectVersion, phone.Rejected());
            }
            using (var phone = Connect(token))
            {
                phone.Send(new FrameBuilder(Proto.Ping));
                phone.Receive(Proto.Pong);
            }
        }

        [Fact]
        public void InputBeforeSigningInGoesNowhere()
        {
            using (var phone = new Phone(server))
            {
                phone.Send(new FrameBuilder(Proto.Text).Str("too early"));
                Assert.ThrowsAny<IOException>(() => phone.Receive(Proto.Welcome));
            }
            lock (log) Assert.DoesNotContain(log, x => x.Contains("too early"));
        }

        [Fact]
        public void PassesInputOnInOrder()
        {
            using (var phone = Connect(Pair()))
            {
                phone.Send(new FrameBuilder(Proto.MouseMove).U16(5).U16(65533));
                phone.Send(new FrameBuilder(Proto.Text).Str("žluť 😀"));
                phone.Send(new FrameBuilder(Proto.Key).U16(0x43).U8(Proto.KeyTap).U8(Proto.ModCtrl));
                phone.Send(new FrameBuilder(Proto.CharWithMods).U8(Proto.ModCtrl).U16('/'));
                int last = Logged(ServerSetup.LoggedCtrlSlash);
                int tap = Logged("[dry-run] tap 0x43 mods 1"), text = Logged("[dry-run] text \"žluť 😀\""), move = Logged("[dry-run] move 5,-3");
                Assert.True(move < text && text < tap && tap < last);
            }
        }

        [Fact]
        public void LetsGoOfWhatADroppedPhoneHeld()
        {
            using (var phone = Connect(Pair()))
            {
                phone.Send(new FrameBuilder(Proto.MouseButton).U8(Proto.ButtonLeft).U8(1));
                phone.Send(new FrameBuilder(Proto.Key).U16(0x41).U8(Proto.KeyDown).U8(0));
                Logged("[dry-run] key 0x41 down");
            }
            Logged("[dry-run] key 0x41 up");
            Logged("[dry-run] button 0 up");
        }

        /// <summary>RomCon may exit straight after Stop, so everything has to be let go of by the time that returns.</summary>
        [Fact]
        public void LetsGoOfEverythingBeforeStopReturns()
        {
            using (var phone = Connect(Pair()))
            {
                phone.Send(new FrameBuilder(Proto.MouseButton).U8(Proto.ButtonLeft).U8(1));
                phone.Send(new FrameBuilder(Proto.Key).U16(0x41).U8(Proto.KeyDown).U8(0));
                Logged("[dry-run] key 0x41 down");
                server.Stop();
                lock (log)
                {
                    Assert.Contains(log, x => x.EndsWith("[dry-run] key 0x41 up"));
                    Assert.Contains(log, x => x.EndsWith("[dry-run] button 0 up"));
                }
            }
        }

        [Fact]
        public void PausingStopsInput()
        {
            using (var phone = Connect(Pair()))
            {
                Assert.Equal(0, phone.Receive(Proto.Status).U8());
                server.Paused = true;
                Assert.Equal(1, phone.Receive(Proto.Status).U8());
                phone.Send(new FrameBuilder(Proto.Text).Str("while paused"));
                phone.Send(new FrameBuilder(Proto.ClipboardGet));
                Assert.Equal(Proto.ClipPaused, phone.Receive(Proto.Clipboard).U8());
                lock (log) Assert.DoesNotContain(log, x => x.Contains("while paused"));
            }
        }

        [Fact]
        public void AMediaLinkOnlyTakesMediaCommands()
        {
            using (var phone = Connect(Pair(), Proto.RoleMedia))
            {
                phone.Receive(Proto.Media);
                phone.Send(new FrameBuilder(Proto.Text).Str("from a pocket"));
                phone.Send(new FrameBuilder(Proto.MediaCommand).U8(Proto.MediaAdjustVolume).U32(unchecked((uint)-2)));
                Logged("volume -2");
                lock (log) Assert.DoesNotContain(log, x => x.Contains("from a pocket"));
            }
        }

        [Fact]
        public void APhonesNameCannotForgeLogLines()
        {
            server.Pairing.Start(TimeSpan.FromMinutes(1));
            using (var phone = new Phone(server))
            {
                phone.Hello(Proto.AuthPin, server.Pairing.Pin, "Phone\r\n12:00:00  Paired with Nobody");
                phone.Welcomed();
            }
            Logged("Phone  12:00:00  Paired with Nobody connected from 127.0.0.1.");
            lock (log) Assert.DoesNotContain(log, x => x.Contains("\n") || x.Contains("\r"));
        }

        /// <summary>Connections that never say who they are can't use up the PC's threads, nor lock out phones for good.</summary>
        [Fact]
        public void OneAddressCanOnlyKeepAFewConnectionsWaiting()
        {
            string token = Pair();
            var idle = new List<TcpClient>();
            try
            {
                for (int i = 0; i < 20; i++) idle.Add(new TcpClient("127.0.0.1", server.Port) { ReceiveTimeout = 700 });
                Assert.Equal(12, idle.Skip(8).Count(HungUp));
                Assert.DoesNotContain(true, idle.Take(8).Select(HungUp));
            }
            finally
            {
                foreach (var tcp in idle) tcp.Close();
            }
            Thread.Sleep(300);
            Connect(token).Dispose();
        }

        static bool HungUp(TcpClient tcp)
        {
            try
            {
                return tcp.GetStream().Read(new byte[1], 0, 1) == 0;
            }
            catch (IOException ex)
            {
                return !(ex.InnerException is SocketException s && (s.SocketErrorCode == SocketError.TimedOut || s.SocketErrorCode == SocketError.WouldBlock));
            }
        }
    }
}
