using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace HerosAdventureCoop.QA;

internal static class SoloFixture
{
    internal static void RequireSingle()
    {
        var processes=Process.GetProcessesByName("Wulin");
        try{
            if(Environment.UserName!="HeroHost" || processes.Length!=1 || processes[0].Id!=Environment.ProcessId)
                throw new InvalidOperationException("A single Host process in the offline control guest is required");
        }finally{foreach(var p in processes)p.Dispose();}
        var pilot=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.BattlePilot");
        var type=pilot.GetType("HerosAdventureCoop.TrainingBattlePilot",true);
        if((bool)type.GetProperty("Enabled").GetValue(null))
            throw new InvalidOperationException("Control requires disabled battle pilot");
    }

    internal static object Proof()
    {
        RequireSingle();
        return new {GameProcesses=1,EnabledPilot=false,LocalPID=Environment.ProcessId};
    }
}
