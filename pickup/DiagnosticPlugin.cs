using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HerosAdventureCoop.Net;

[assembly: AssemblyVersion("0.9.0.0")]
[assembly: AssemblyFileVersion("0.9.0.0")]
[assembly: AssemblyInformationalVersion("0.9.0")]

namespace HerosAdventureCoop;

[BepInPlugin("local.herosadventure.coop.diagnostics", "Hero's Adventure Co-op Diagnostics", "0.9.0")]
public sealed class DiagnosticPlugin : BasePlugin
{
    public override void Load()
    {
        var selected = new HashSet<string>(StringComparer.Ordinal)
        {
            "WuLin.SaveManager", "WuLin.RoamingManager", "WuLin.PlayerTeamManager",
            "WuLin.LuaManager", "WuLin.BattleManager", "WuLin.GameManager",
            "WuLin.MapManager", "WuLin.Role", "Npc", "Player"
        };
        var found = new List<object>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            // Resolve explicit names without invoking game getters or enumerating
            // arbitrary types whose dependencies might not yet be available.
            foreach (var name in selected)
            {
                var type = assembly.GetType(name, false);
                if (type == null) continue;
                found.Add(new
                {
                    Name = name,
                    Assembly = assembly.GetName().Name,
                    Methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                        .Select(method => method.ToString()).OrderBy(signature => signature).ToArray()
                });
            }
        }
        var output = Path.Combine(Paths.BepInExRootPath, "coop-diagnostics");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "hook-report.json"), JsonSerializer.Serialize(new
        {
            Schema = 1,
            Status = "diagnostic-only",
            CooperativeGameplayImplemented = false,
            SaveIsolationProvidedByThisPlugin = false,
            ObservedSavePaths = SaveIsolationProbe.Check(),
            ExpectedTypes = selected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            Types = found
        }, new JsonSerializerOptions { WriteIndented = true }));
        Log.LogInfo($"Diagnostic report written; {found.Count} candidate types found.");
        var enabled = Config.Bind("RemoteVisual", "Enabled", false, "Enable the offline visual marker in the isolated visual test.");
        var shared = Config.Bind("SharedPickup", "Enabled", false, "Share the two Revival Pills at the Dilapidated Temple stove with the paired campaign.");
        var mode = Config.Bind("Network", "Mode", "Off", "Off, Host or Join. Host and Join enable the remote character.");
        var debugDiamond = Config.Bind("RemoteCharacter", "DebugDiamond", false, "Draw the committed peer cell on top of the scene.");
        var diagnostics = Config.Bind("RemoteCharacter", "Diagnostics", false, "Record remote animation evidence, bounded screenshots and frame timings.");
        var address = Config.Bind("Network", "IPv4", "", "Host binds this IPv4 address. Join connects to the host here.");
        var port = Config.Bind("Network", "Port", 32181, "UDP port on the host.");
        var token = Config.Bind("Network", "SessionToken", "", "Shared 32-hex-digit session token.");
        if (Environment.GetEnvironmentVariable("HERO_COOP_VISUAL_SMOKE") == "1")
        {
            if (enabled.Value && string.Equals(Environment.UserName, "WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase))
                RemoteVisual.Install(Log);
            return;
        }
        if (string.Equals(mode.Value, "Off", StringComparison.OrdinalIgnoreCase)) return;
        bool host = string.Equals(mode.Value, "Host", StringComparison.OrdinalIgnoreCase);
        if (!host && !string.Equals(mode.Value, "Join", StringComparison.OrdinalIgnoreCase))
        {
            Log.LogWarning("Unknown Network.Mode; expected Off, Host or Join.");
            return;
        }
        try
        {
            var target = shared.Value ? SharedPickup.CreateTarget(token.Value) : null;
            var link = new DiamondLink(host, address.Value, port.Value, token.Value, target);
            RemoteVisual.Install(Log, link, debugDiamond.Value, diagnostics.Value);
            if (shared.Value) SharedPickup.Install(Log, host, token.Value, link.Door);
        }
        catch (Exception error) { Log.LogError($"Network marker startup failed: {error.GetType().Name}: {error.Message}"); }
    }

    public override bool Unload()
    {
        SharedPickup.Stop();
        RemoteVisual.Stop();
        return true;
    }
}




