using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace HerosAdventureCoop;

internal static class DesktopPolicy
{
    // Called only for an explicitly selected desktop role with an active network adapter.
    // The launcher checks the effective policy before starting the native game as well.
    internal static bool Verify(string role)
    {
        if ((role != "Host" && role != "Join") ||
            Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE") != "1") return false;
        const string verifier = @"C:\HeroDual\Control\Verify-DesktopPolicy.ps1";
        try
        {
            // Refuse replacement of the verified file while PowerShell opens and executes it.
            using var input = new FileStream(verifier, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var digest = SHA256.Create();
            if (Convert.ToHexString(digest.ComputeHash(input)) != DesktopBuild.VerifierHash) return false;
            var options = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };
            foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                "-File", verifier, "-Role", role, "-GameRoot", @"C:\HeroDual\" + role })
                options.ArgumentList.Add(arg);
            using var child = Process.Start(options);
            if (child == null) return false;
            var output = child.StandardOutput.ReadToEndAsync();
            if (!child.WaitForExit(30000))
            {
                child.Kill();
                return false;
            }
            return child.ExitCode == 0 && output.GetAwaiter().GetResult().Trim() == "HERO_DESKTOP_POLICY_OK";
        }
        catch (Exception) { return false; }
    }
}
