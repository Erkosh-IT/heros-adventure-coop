using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

[assembly: AssemblyVersion("0.9.0.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.shrinerace","Shrine simultaneous claim observer","0.9.0")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class ShrineRace : BasePlugin
{
    private const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    private static ShrineRace plugin;
    private static FieldInfo gate, own, guest, scope, host;
    private static PropertyInfo actor, arrival, id, eligible;
    private static readonly Stopwatch hold=new();
    private static long initialScope;
    private static bool finished;
    private Harmony hook;

    public override void Load()
    {
        if(Environment.UserName!="HeroHost" ||
            !string.Equals(Path.GetFullPath(Paths.BepInExRootPath),@"C:\HeroDual\Host\BepInEx",StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(@"C:\HeroSmoke\pickup-race-sha256.txt") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0)) return;
        plugin=this;
        try
        {
            var type=AccessTools.TypeByName("HerosAdventureCoop.Net.PickupChannel");
            if(type==null || type.Assembly.GetName().Name!="HerosAdventureCoop.Diagnostics")
                throw new InvalidOperationException("Expected managed production PickupChannel");
            var pump=AccessTools.DeclaredMethod(type,"Pump");
            var request=type.GetNestedType("Request",BindingFlags.NonPublic);
            gate=type.GetField("gate",Fields); own=type.GetField("own",Fields);
            guest=type.GetField("guest",Fields); scope=type.GetField("scope",Fields); host=type.GetField("host",Fields);
            if(pump==null || request==null || gate==null || own==null || guest==null || scope==null || host==null ||
                Nullable.GetUnderlyingType(own.FieldType)!=request || Nullable.GetUnderlyingType(guest.FieldType)!=request)
                throw new MissingFieldException("Unrecognized claim schedule");
            actor=request.GetProperty("Actor");arrival=request.GetProperty("Arrival");id=request.GetProperty("Id");eligible=request.GetProperty("Eligible");
            if(actor==null || arrival==null || id==null || eligible==null)throw new MissingFieldException("Unrecognized request fields");
            hook=new Harmony("local.herosadventure.qa.shrinerace");
            hook.Patch(pump,prefix:new HarmonyMethod(typeof(ShrineRace),nameof(BeforePump)));
            Log.LogInfo("SHRINE RACE ready maximumHoldMs=14000 winnerSelection=production");
        }
        catch(Exception ex){finished=true;Log.LogWarning("SHRINE RACE inconclusive setup "+ex);}
    }

    private static string Describe(object request) =>
        $"actor={actor.GetValue(request)} id={id.GetValue(request)} arrival={arrival.GetValue(request)} eligible={eligible.GetValue(request)}";

    private static bool BeforePump(object __instance)
    {
        if(finished) return true;
        try
        {
            lock(gate.GetValue(__instance))
            {
                if(!(bool)host.GetValue(__instance)) return true;
                var current=(long)scope.GetValue(__instance);
                var a=own.GetValue(__instance);
                var b=guest.GetValue(__instance);
                if(hold.IsRunning && (current!=initialScope || hold.ElapsedMilliseconds>=14000 || a==null && b==null))
                {
                    finished=true;
                    plugin.Log.LogWarning($"SHRINE RACE inconclusive elapsedMs={hold.ElapsedMilliseconds} scope={current} hostQueued={a!=null} guestQueued={b!=null}");
                    return true;
                }
                if(a==null && b==null) return true;
                if(a!=null && b!=null)
                {
                    finished=true;
                    plugin.Log.LogInfo($"SHRINE RACE both-queued elapsedMs={hold.ElapsedMilliseconds} scope={current} host=({Describe(a)}) guest=({Describe(b)}) releasing=true");
                    return true;
                }
                if(!hold.IsRunning)
                {
                    initialScope=current;
                    hold.Start();
                    plugin.Log.LogInfo($"SHRINE RACE holding scope={current} {Describe(a??b)}");
                }
                // Both clients continue their normal rendering and transport. Only
                // this call to the managed authority's Pump is deferred for a frame.
                return false;
            }
        }
        catch(Exception ex){finished=true;plugin.Log.LogWarning("SHRINE RACE inconclusive "+ex);return true;}
    }

    public override bool Unload(){finished=true;hook?.UnpatchSelf();return true;}
}
