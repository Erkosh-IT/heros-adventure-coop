using System;
using System.Linq;
using System.Reflection;
using System.IO;
using System.Text.Json;
using BepInEx;
using WuLin;

namespace HerosAdventureCoop.QA;

// Compiled only into the standard-user, offline Sandbox observer.
internal static class BattleFixture
{
    static bool started;
    static bool rested;
    static int extraWaits;
    static bool hostAutoChecked;
    static bool abandonSelected, abandonConfirmed;
    static string abandonPrompt;
    static void ConfirmAbandon(){
        if(!abandonSelected || abandonConfirmed || !actionHost || RoamingManager.IsRoamingMode)return;
        var manager=BattleManager.instance;
        if(!manager || manager.isBattleFinished || manager.ActorInAction?.info?.characterInstance?.InstanceId!=PlayerTeamManager.Instance.PlayerDataInstance.InstanceId)return;
        var panels=UnityEngine.Object.FindObjectsOfType<UIConfirmPanel>().Where(p=>p && p.isActiveAndEnabled && p.gameObject.activeInHierarchy).ToArray();
        if(panels.Length!=1)return;
        var panel=panels[0];
        var content=string.Join(" ",new[]{panel.textForNormal,panel.textForBig}.Where(t=>t && t.isActiveAndEnabled && t.gameObject.activeInHierarchy).Select(t=>t.text));
        abandonPrompt=content;
        var message=(content??"").ToLowerInvariant();
        if(message.Length>500 || !(message.Contains("abandon") || message.Contains("give up") || message.Contains("surrender") || message.Contains("retreat")) ||
            !panel.Confirm || !panel.Confirm.isActiveAndEnabled || !panel.Confirm.IsInteractable() || !panel.Confirm.gameObject.activeInHierarchy)return;
        abandonConfirmed=true;
        panel.Confirm.onClick.Invoke();
    }
    static string lastTrial;
    static string actionToken, gateError;
    static bool actionHost, external;
    static int actionPort;
    public static bool ExternalGateSupported()=>true;
    internal static void Configure(string role, int port, string key){
        actionHost=role=="Host";actionPort=port;
        external=File.Exists(Path.Combine(Paths.PluginPath,"HerosAdventureCoop.BattlePilot.dll"));
        if(!external)actionToken=key;
    }
    static Type Pilot=>AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.BattlePilot").GetType("HerosAdventureCoop.TrainingBattlePilot",true);
    static object Public(string op){
        var t=Pilot;
        if(!(bool)(t.GetProperty("Enabled",BindingFlags.Static|BindingFlags.Public)?.GetValue(null)??false))throw new InvalidOperationException("Installed pilot is disabled");
        return (t.GetMethod(op,BindingFlags.Static|BindingFlags.Public,null,Type.EmptyTypes,null)??throw new MissingMethodException(t.FullName,op)).Invoke(null,null);
    }
    internal static void Pump(){
        if(abandonSelected && !abandonConfirmed){try{ConfirmAbandon();}catch(Exception e){abandonPrompt=e.GetBaseException().Message;}}
        if(external || gateError!=null)return;
        try{
            if(actionToken!=null){
                NativeDefenceGate.Start(actionHost,actionPort,actionToken);
                actionToken=null;
            }
            NativeDefenceGate.Tick();
        }catch(Exception e){gateError=e.GetBaseException().Message;actionToken=null;}
    }
    static Type Runtime=>AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics").GetType("HerosAdventureCoop.BattleRuntime",true);
    static object Field(string name)=>Runtime.GetProperty(name,BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(null);
    static string[] WaitListeners(UnityEngine.UI.Button button)
    {
        if(button.name!="BattleExit_Wait")return Array.Empty<string>();
        try{
            var handlers=button.onClick;
            return Enumerable.Range(0,Math.Min(16,handlers.GetPersistentEventCount())).Select(i=>handlers.GetPersistentMethodName(i)).ToArray();
        }catch(Exception e){return new[]{"unavailable: "+e.GetBaseException().Message};}
    }
    static object StockButtons()
    {
        if(RoamingManager.IsRoamingMode || !BattleControl.instance)return Array.Empty<object>();
        return UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>().Where(button=>button && button.gameObject.activeInHierarchy)
            .Select(button=>{
                var tmp=button.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                var text=button.GetComponentInChildren<UnityEngine.UI.Text>();
                return new {Name=button.name,Label=((tmp?tmp.text:text?text.text:"")??"").Trim(),Enabled=button.isActiveAndEnabled,Interactable=button.IsInteractable(),PersistentListeners=WaitListeners(button)};
            }).Where(button=>button.Label.Length>0 && button.Label.Length<=80).Take(64).ToArray();
    }
    internal static object Link()
    {
        var coop=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics");
        var type=coop.GetType("HerosAdventureCoop.BattleRuntime",true);
        object Get(string key)=>type.GetProperty(key,BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(null)
            ?? type.GetField(key,BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(null);
        var probe=coop.GetType("HerosAdventureCoop.BattleProbe",true);
        var native=probe.GetProperty("Latest",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(null)?.ToString();
        var wire=Get("wire");
        object Wire(string key)=>wire?.GetType().GetField(key,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(wire)
            ?? wire?.GetType().GetProperty(key,BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(wire);
        string personal;try{personal=NativeSummonTrial.Personal(Environment.UserName=="HeroHost"?"Host":"Join");}catch(Exception e){personal=JsonSerializer.Serialize(new {ReadError=e.GetBaseException().Message});}
        return new {Invitation=Get("Invitation")?.ToString(),RemoteState=Get("RemoteState")?.ToString(),Personal=personal,
            HostState=native,ClosedState=Get("LastCompletedState")?.ToString(),RestSelected=rested,HostAutoChecked=hostAutoChecked,AbandonSelected=abandonSelected,AbandonConfirmed=abandonConfirmed,AbandonPrompt=abandonPrompt,
            VolunteerDescriptor=Field("VolunteerDescriptor")?.ToString(),VolunteerLoadout=Field("VolunteerLoadout")?.ToString(),LastTrial=lastTrial,
            ExternalPilot=external,StockButtons=StockButtons(),ActionGate=external?(string)Public("Evidence"):NativeDefenceGate.Evidence(),ActionGateError=gateError,
            Clock=Environment.TickCount64,LastPoll=Get("lastPoll"),Ready=Wire("Ready"),Sent=Wire("sent"),Received=Wire("received"),Rejected=Wire("Rejected")};
    }
    internal static void Act(string op, string role)
    {
        if(op=="volunteer"){
            if(external){if(role!="Join" || !(bool)Public("Volunteer"))throw new InvalidOperationException("External volunteer refused");return;}
            if(role!="Join" || !(bool)(Runtime.GetMethod("Volunteer",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.Invoke(null,null)??false))
                throw new InvalidOperationException("Join needs an observed active invitation to volunteer");
            if(gateError==null)NativeDefenceGate.Volunteer();
            return;
        }
        if(op=="trial"){
            if(role!="Host")throw new InvalidOperationException("Host-only materialization trial");
            if(external){lastTrial=(string)Public("Materialize");return;}
            lastTrial=NativeSummonTrial.Materialize((string)Field("VolunteerDescriptor"),(string)Field("VolunteerLoadout"));
            return;
        }
        if(op=="hostblocked"){
            if(role!="Host" || gateError!=null)throw new InvalidOperationException("Native Host action guard unavailable");
            if(external){Public("TestHostInputs");return;}
            NativeDefenceGate.TestHostInputs();
            return;
        }
        if(op=="joinrest"){
            if(external){if(role!="Join" || !(bool)Public("RequestRest"))throw new InvalidOperationException("External native offer unavailable");return;}
            if(role!="Join" || gateError!=null || !NativeDefenceGate.Request())throw new InvalidOperationException("No signed native Join offer");
            return;
        }
        if(op=="aftertrial"){
            if(role!="Host")throw new InvalidOperationException("Host-only trial cleanup check");
            if(external){lastTrial=(string)Public("AfterTrial");return;}
            lastTrial=NativeSummonTrial.After();
            return;
        }
        if(op=="consent"){
            if(role!="Join")throw new InvalidOperationException("Join must explicitly accept");
            if(external){if(!(bool)Public("Observe"))throw new InvalidOperationException("External invitation unavailable");return;}
            var coop=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics");
            var method=coop.GetType("HerosAdventureCoop.BattleRuntime",true).GetMethod("AcceptInvitation", BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,Type.EmptyTypes,null);
            if(method==null)throw new MissingMethodException("BattleRuntime.AcceptInvitation");
            var result=method.Invoke(null,null);
            if(result is bool accepted && !accepted)throw new InvalidOperationException("No active eligible invitation");
            return;
        }
        if(op=="rest" || op=="abandon" || op=="auto" || op=="cancelmove" || op=="waitturn"){
            var manager=BattleManager.instance;
            if(!manager && BattleManager.HasInstance)manager=BattleManager.Instance;
            var control=BattleControl.instance;
            var actor=manager ? manager.ActorInAction : null;
            if(!started || role!="Host" || !manager || !control || actor==null || actor.info?.characterInstance==null ||
                actor.info.characterInstance.InstanceId!=PlayerTeamManager.Instance.PlayerDataInstance.InstanceId ||
                actor.isAI || actor.battleTeam!=BattleTeamEnum.Player || RoamingManager.IsRoamingMode || manager.isBattleFinished ||
                (int)control.actorControlState is not (0 or 1))throw new InvalidOperationException("Stock input requires active local player's eligible turn");
            if(op=="abandon"){
                if(!rested || abandonSelected || !external || !((string)Public("Evidence")).Contains("\"State\":\"Confirmed\"") || control.IsAutoBattle)
                    throw new InvalidOperationException("Expected one confirmed guest action and Host's manual turn");
                var button=UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>().SingleOrDefault(b=>b && b.isActiveAndEnabled && b.IsInteractable() &&
                    b.gameObject.activeInHierarchy && b.name=="BattleExit_Surrender");
                if(!button)throw new InvalidOperationException("Ordinary native abandon button unavailable");
                abandonSelected=true;
                button.onClick.Invoke();
                return;
            }
            if(op=="cancelmove"){
                if((int)control.actorControlState!=1)throw new InvalidOperationException("Expected native Move selection");
                control.OnCancelButton();
                return;
            }
            if(op=="waitturn"){
                if(!rested || extraWaits>=4 || !control.CouldInteractive())throw new InvalidOperationException("Host wait outside bounded scheduling trial");
                extraWaits++;
                control.OnWaitButton();
                return;
            }
            if(op=="rest"){
                if(rested)throw new InvalidOperationException("Host rest already submitted");
                if(external){Public("TestHostAuto");hostAutoChecked=true;}
                var stock=UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>().Where(button=>{
                    if(!button || !button.isActiveAndEnabled || !button.gameObject.activeInHierarchy ||
                        button.name!="BattleExit_Wait" || !button.IsInteractable())return false;
                    var tmp=button.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                    var text=button.GetComponentInChildren<UnityEngine.UI.Text>();
                    return string.Equals((tmp?tmp.text:text?text.text:"").Trim(),"Rest",StringComparison.OrdinalIgnoreCase);
                }).SingleOrDefault();
                if(!stock)throw new InvalidOperationException("Expected the enabled visible native Rest button for the Host fighter");
                stock.onClick.Invoke();
                rested=true;
            }else{
                if(!rested)throw new InvalidOperationException("Capture a manually selected action first");
                control.SetAutoBattle(SettingManager.AutoBattleStage.Automatic);
            }
            return;
        }
        if(op!="duel")return;
        if(started || role!="Host" || !RoamingManager.HasInstance || !MapManager.HasInstance || MapManager.Instance.GetCurMapID()!=20310 ||
            GameManager.IsLoadingMap || RoamingManager.IsTeleporting || RoamingManager.IsInStory || RoamingManager.PrepareToBattle ||
            !RoamingManager.IsRoamingMode || !RoamingManager.PlayerIsControlable || InteractiveUi.HasInstance() && InteractiveUi.IsActive())
            throw new InvalidOperationException("Expected idle Host in the ordinary shop");
        var npc=UnityEngine.Object.FindObjectsOfType<Npc>().Where(n=>n && n.gameObject.activeInHierarchy &&
            n.gameCharacterInstance?.TempleteUid==20047 && n.gameCharacterInstance.CurMapId==20310 && NpcFixture.Ordinary(n.gameCharacterInstance)).Single();
        if(npc.gameCharacterInstance.InstanceId!=20047)throw new InvalidOperationException("Native fixture identity changed");
        started=true;
        if(external)Public("StartDuel");else GameManager.Instance.StartDuelBattle(20047,false,true,0);
    }
}
