using System.Security.Cryptography.X509Certificates;

namespace RomCon.Tests
{
    static class ServerSetup
    {
        /// <summary>The key for a character depends on the layout, which a dry run doesn't look at.</summary>
        public const string LoggedCtrlSlash = "[dry-run] char '/' mods 1";

        /// <summary>A server that logs input instead of sending it, put together as in TrayApp.</summary>
        public static RemoteServer DryRun(Config config, X509Certificate2 certificate) =>
            new RemoteServer(config, certificate, new InputInjector(true, config), new MediaWatcher(true), new PcClipboard(true, () => null));
    }
}
