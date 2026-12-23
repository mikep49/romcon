using System.Security.Cryptography.X509Certificates;

namespace RomCon.Tests
{
    static class ServerSetup
    {
        /// <summary>Windows says which key types a character, even in a dry run.</summary>
        public const string LoggedCtrlSlash = "[dry-run] tap 0xBF mods 1";

        /// <summary>A server that logs input instead of sending it, put together as in TrayApp.</summary>
        public static RemoteServer DryRun(Config config, X509Certificate2 certificate) =>
            new RemoteServer(config, certificate, new InputInjector(true), new MediaWatcher(true), new UacWatcher(true), new PcClipboard(true));
    }
}
