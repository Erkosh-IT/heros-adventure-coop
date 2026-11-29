using System;
using System.IO;
using UnityEngine;

namespace HerosAdventureCoop;

internal static class SaveIsolationProbe
{
    // Assertion only. Redirection must already have been installed by the early
    // native helper. A successful check is not proof of all filesystem coverage.
    internal static object Check()
    {
        var expectedRoot = Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT");
        if (string.IsNullOrWhiteSpace(expectedRoot))
            return new { Verified = false, Reason = "Early-isolation root not provided; game launch is not approved by this probe." };
        expectedRoot = Path.GetFullPath(expectedRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var persistent = Path.GetFullPath(Application.persistentDataPath);
        var manager = Path.GetFullPath(WuLin.SaveManager.FullPathForAllSaveFolder);
        // Installed code directly substitutes this suffix during backup discovery.
        var backup = persistent.Replace("DefaultCompany/Wulin", "DefaultCompany/WulinBackup")
            .Replace("DefaultCompany\\Wulin", "DefaultCompany\\WulinBackup");
        foreach (var path in new[] { persistent, manager, backup })
            if (!path.StartsWith(expectedRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save-path isolation assertion failed; refusing to continue diagnostics.");
        return new { Verified = true, Scope = "Three observed path resolutions only", Persistent = persistent, Manager = manager, Backup = backup };
    }
}
