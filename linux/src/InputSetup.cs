using System;
using System.IO;

namespace RomCon
{
    /// <summary>
    /// Lets RomCon make its virtual mouse and keyboard. Creating input devices takes /dev/uinput, which only root may open
    /// unless a udev rule hands it over. RomCon's rule tags it "uaccess", as Steam's controller rules do, so the user
    /// logged in at the screen gets it and nobody else does. Adding or removing the rule asks for the user's password
    /// through pkexec.
    /// </summary>
    static class InputSetup
    {
        const string RulePath = "/etc/udev/rules.d/60-romcon-uinput.rules";
        const string ModulePath = "/etc/modules-load.d/romcon-uinput.conf";

        const string Rule = "KERNEL==\"uinput\", SUBSYSTEM==\"misc\", TAG+=\"uaccess\", OPTIONS+=\"static_node=uinput\"";

        // Run as root through pkexec. PKEXEC_UID is the user who asked: they get access straight away, before udev
        // gets round to it, and lose it again on removal.
        const string InstallScript =
            "set -e\n" +
            "printf '%s\\n' '# Added by RomCon: lets the user at the screen create its virtual mouse and keyboard.' '" + Rule + "' > " + RulePath + "\n" +
            "printf '%s\\n' '# Added by RomCon: the module for virtual input devices.' 'uinput' > " + ModulePath + "\n" +
            "modprobe uinput 2>/dev/null || true\n" +
            "udevadm control --reload-rules 2>/dev/null || true\n" +
            "udevadm trigger --action=change --subsystem-match=misc --sysname-match=uinput 2>/dev/null || true\n" +
            "udevadm settle --timeout=5 2>/dev/null || true\n" +
            "if [ -n \"$PKEXEC_UID\" ] && command -v setfacl >/dev/null 2>&1; then setfacl -m \"u:$PKEXEC_UID:rw\" /dev/uinput 2>/dev/null || true; fi\n";

        const string RemoveScript =
            "rm -f " + RulePath + " " + ModulePath + "\n" +
            "udevadm control --reload-rules 2>/dev/null || true\n" +
            "if [ -n \"$PKEXEC_UID\" ] && command -v setfacl >/dev/null 2>&1; then setfacl -x \"u:$PKEXEC_UID\" /dev/uinput 2>/dev/null || true; fi\n" +
            "udevadm trigger --action=change --subsystem-match=misc --sysname-match=uinput 2>/dev/null || true\n";

        public static bool Installed => File.Exists(RulePath);

        /// <summary>Adds the rule. Null if it worked, "" if the user said no, otherwise what went wrong.</summary>
        public static string Install() => RunAsRoot(InstallScript);

        /// <summary>Removes the rule. Null if it worked, "" if the user said no, otherwise what went wrong.</summary>
        public static string Remove() => RunAsRoot(RemoveScript);

        static string RunAsRoot(string script)
        {
            if (Shell.Which("pkexec") == null)
            {
                return "This system has no pkexec to ask for your password. Run these commands in a terminal instead:\n\n" +
                       "echo '" + Rule + "' | sudo tee " + RulePath + "\n" +
                       "echo uinput | sudo tee " + ModulePath + "\n" +
                       "sudo modprobe uinput && sudo udevadm control --reload-rules && sudo udevadm trigger";
            }
            // Long enough for the user to read the password prompt and type.
            int code = Shell.Run("pkexec", new[] { "/bin/sh", "-c", script }, 5 * 60 * 1000, out string output, out string errors);
            if (code == 0) return null;
            if (code == 126 || code == 127) return ""; // the password prompt was cancelled, or the user isn't allowed
            string detail = (errors.Trim().Length > 0 ? errors : output).Trim();
            return code == -1 ? "The password prompt didn't answer." : detail.Length > 0 ? detail : "pkexec failed (" + code + ").";
        }
    }
}
