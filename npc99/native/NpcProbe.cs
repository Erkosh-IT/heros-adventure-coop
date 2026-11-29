using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop.QA;

// Called on the game thread by the paired roles' QA adapter. No input, save or dialogue mutation.
internal static class NpcProbe
{
    private static ManualLogSource log;
    private static int openings, optionsBuilt, selections, closes;
    internal static void Install(Harmony harmony, ManualLogSource logger)
    {
        log=logger;
        Hook(harmony,typeof(RoamingManager),"SetInteractiveTarget",nameof(Opening));
        Hook(harmony,typeof(InteractiveUi),"CreateInteractiveOptions",nameof(Built));
        Hook(harmony,typeof(RoamingManager),"OnInteractiveOptionSelect",nameof(Selected));
        Hook(harmony,typeof(InteractiveUi),"Close",nameof(Closed));
    }
    private static void Hook(Harmony h,Type t,string name,string callback)
    {
        var method=AccessTools.GetDeclaredMethods(t).Single(m=>m.Name==name);
        h.Patch(method,postfix:new HarmonyMethod(typeof(NpcProbe),callback));
    }
    private static void Opening(){++openings;log.LogInfo("NPC99 local target dispatch frame="+Time.frameCount);}
    private static void Built(){++optionsBuilt;log.LogInfo("NPC99 native option list frame="+Time.frameCount);}
    private static void Selected(){++selections;log.LogInfo("NPC99 native option selected frame="+Time.frameCount);}
    private static void Closed(){++closes;log.LogInfo("NPC99 native UI close frame="+Time.frameCount);}

    private static int[] Cell(Vector3Int c)=>new[]{c.x,c.y,c.z};
    private static string Clean(string s)
    {
        if(string.IsNullOrWhiteSpace(s)) return "";
        return s.Length>512?s.Substring(0,512):s;
    }
    private static object Point(Vector3 p,bool visible)
    {
        int x=Mathf.RoundToInt(p.x),y=Mathf.RoundToInt(p.y);
        return new {X=x,Y=y,TopY=Screen.height-1-y,Visible=visible && x>=0 && y>=0 && x<Screen.width && y<Screen.height};
    }
    private static Camera WorldCamera(Player p)
    {
        if(!p) return null;
        Camera best=null;
        foreach(var c in Camera.allCameras)
        {
            if(!c.isActiveAndEnabled || c.targetTexture || (c.cullingMask & (1<<p.gameObject.layer))==0)continue;
            var v=c.WorldToViewportPoint(p.transform.position);
            if(v.x<0 || v.x>1 || v.y<0 || v.y>1 || v.z<c.nearClipPlane || v.z>c.farClipPlane)continue;
            if(!best || c.depth<best.depth) best=c;
        }
        return best;
    }
    private static object UiPoint(Component ui)
    {
        var canvas=ui.GetComponentInParent<Canvas>();
        if(!canvas)return null;
        Vector3 pos=ui.transform.position;
        if(canvas.rootCanvas && canvas.rootCanvas.renderMode==RenderMode.ScreenSpaceOverlay)return Point(pos,true);
        var c=canvas.worldCamera;
        return c?Point(c.WorldToScreenPoint(pos),true):null;
    }
    private static NpcTalkingBubble[] Greetings(RoamingManager r)
    {
        if(!r || !r.CurrentInteractiveTarget || RoamingManager.PlayerIsControlable)return Array.Empty<NpcTalkingBubble>();
        var actor=r.CurrentInteractiveTarget.TryCast<ActorViewElemenetAdapator>();
        if(!actor || actor.CharacterInstance==null)return Array.Empty<NpcTalkingBubble>();
        return UnityEngine.Object.FindObjectsOfType<NpcTalkingBubble>().Where(b=>b && b.gameObject.activeInHierarchy &&
            b.cachedContent!=null && !b.cachedContent.isAutoClose && b.talkingText && b.talkingText.isActiveAndEnabled &&
            !string.IsNullOrWhiteSpace(b.talkingText.text) && (b.cachedCharacter?.InstanceId==actor.CharacterInstance.InstanceId ||
                b.cachedAdapator && b.cachedAdapator.CharacterInstance?.InstanceId==actor.CharacterInstance.InstanceId)).ToArray();
    }
    internal static void AdvanceGreeting()
    {
        if(!MapManager.HasInstance || MapManager.Instance.GetCurMapID()!=20310 || !RoamingManager.HasInstance ||
           GameManager.IsLoadingMap || RoamingManager.IsInStory || RoamingManager.PrepareToBattle || InteractiveUi.IsActive() ||
           NpcBigTalk.IsShowing())throw new InvalidOperationException("Not at audited ordinary merchant greeting");
        var r=RoamingManager.Instance;
        var target=r.CurrentInteractiveTarget?.TryCast<ActorViewElemenetAdapator>();
        var bubbles=Greetings(r);
        if(!target || target.CharacterInstance?.TempleteUid!=20047 || bubbles.Length!=1)
            throw new InvalidOperationException($"Expected exactly one local shopkeeper greeting; read {bubbles.Length}");
        // Native UI handler retains its own click delay and completion callback.
        bool accepted=bubbles[0].OnClick();
        log.LogInfo($"NPC99 native greeting click accepted={accepted} frame={Time.frameCount}");
    }
    private static object ButtonInfo(Button b)
    {
        if(!b || !b.gameObject.activeInHierarchy)return null;
        var point=UiPoint(b);
        var label=b.GetComponentInChildren<TextMeshProUGUI>();
        return new {Text=label?Clean(label.text):"",Interactable=b.IsInteractable(),Point=point,Object=b.name};
    }
    private static object Character(GameCharacterInstance c)
        =>c==null?null:new {Id=c.InstanceId,Template=c.TempleteUid,Name=Clean(c.FullName)};
    internal static void Talk(int template)
    {
        if(!RoamingManager.HasInstance || !MapManager.HasInstance || !NpcFixture.IsHouse(MapManager.Instance.GetCurMapID()) ||
           GameManager.IsLoadingMap || RoamingManager.IsTeleporting || RoamingManager.IsInStory ||
           RoamingManager.PrepareToBattle || !RoamingManager.PlayerIsControlable || !RoamingManager.IsRoamingMode ||
           (InteractiveUi.HasInstance() && InteractiveUi.IsActive()) || (NpcBigTalk.HasInstance() && NpcBigTalk.IsShowing()))
            throw new InvalidOperationException("Expected ordinary controllable indoor roaming");
        if(MapManager.Instance.GetCurMapID()==20310 && template!=20047)throw new InvalidOperationException("Expected audited shopkeeper");
        var r=RoamingManager.Instance;
        var map=MapManager.Instance.GetCurMapID();
        var npcs=UnityEngine.Object.FindObjectsOfType<Npc>().Where(n=>n && n.gameObject.activeInHierarchy &&
            n.gameCharacterInstance?.TempleteUid==template && n.gameCharacterInstance.CurMapId==map && NpcFixture.Ordinary(n.gameCharacterInstance)).ToArray();
        if(npcs.Length!=1)throw new InvalidOperationException($"Native NPC roster count={npcs.Length}, template={template} map={map}");
        int identity=npcs[0].gameCharacterInstance.InstanceId;
        var adaptors=UnityEngine.Object.FindObjectsOfType<ActorViewElemenetAdapator>().Where(v=>v && v.gameObject.activeInHierarchy &&
            v.CharacterInstance?.InstanceId==identity && v.CharacterInstance.TempleteUid==template && v.CharacterInstance.CurMapId==map).ToArray();
        if(adaptors.Length!=1)throw new InvalidOperationException($"Native actor adaptor count={adaptors.Length} for {identity}");
        var a=adaptors[0];
        if(!a.isInteractiveable)throw new InvalidOperationException($"Game marks actor {identity} ineligible");
        var nearest=r.GetNearestInteractiveTile(a);
        log.LogInfo($"NPC99 native approach template={template} instance={identity} map={map} player={r.player.Pos} actor={a.ViewPosOnRoamingMode} nativeNearest={nearest}");
        r.SetInteractiveTarget(a); // same movement and eligibility dispatch as a stock roaming click
    }
    internal static string Observe()
    {
        bool loaded=MapManager.HasInstance && !GameManager.IsLoadingMap;
        var r=RoamingManager.HasInstance?RoamingManager.Instance:null;
        var player=r?r.player:null;
        var cam=WorldCamera(player);
        var npcRows=new List<object>();
        if(loaded && player)
        {
            foreach(var n in UnityEngine.Object.FindObjectsOfType<Npc>())
            {
                if(!n || !n.gameObject.activeInHierarchy)continue;
                var data=n.gameCharacterInstance;
                if(data==null)continue;
                var draw=n.GetComponentInChildren<SpriteRenderer>();
                Vector3 pos=draw && draw.enabled?draw.bounds.center:n.transform.position+Vector3.up*.25f;
                var projected=cam?cam.WorldToScreenPoint(pos):Vector3.zero;
                npcRows.Add(new {Id=data.InstanceId,Template=data.TempleteUid,Name=Clean(data.FullName),Grid=Cell(data.CurPos),
                    Point=Point(projected,cam && projected.z>=cam.nearClipPlane && projected.z<=cam.farClipPlane),Object=n.name});
            }
        }
        var ui=InteractiveUi.HasInstance()?InteractiveUi.Instance:null;
        bool optionsVisible=ui && InteractiveUi.IsActive();
        var big=NpcBigTalk.HasInstance()?NpcBigTalk.Instance:null;
        bool bigVisible=big && NpcBigTalk.IsShowing();
        var buttons=new List<object>();
        var words=new List<string>();
        object close=null;
        if(optionsVisible)
        {
            var options=ui.createdInteractiveOptionButtons;
            if(options!=null)for(int i=0;i<options.Count;i++){var row=ButtonInfo(options[i]);if(row!=null)buttons.Add(row);}
            var choices=ui.createdGenricSelectionButtons;
            if(choices!=null)for(int i=0;i<choices.Count;i++){var row=ButtonInfo(choices[i]);if(row!=null)buttons.Add(row);}
            close=ButtonInfo(ui.interactiveCloseButton);
            var label=ui.talkingPanelText;
            if(label && label.gameObject.activeInHierarchy)words.Add(Clean(label.text));
        }
        if(bigVisible && big.talkingText)words.Add(Clean(big.talkingText.text));
        var greetings=Greetings(r);
        var bubbles=greetings.Select(b=>new {Text=Clean(b.talkingText.text),Speaker=b.nameText?Clean(b.nameText.text):"",
            Point=UiPoint(b.talkingText),Object=b.name,Auto=b.cachedContent.isAutoClose}).ToArray();
        foreach(var b in bubbles)words.Add(b.Text);
        object target=null;
        if(r && r.CurrentInteractiveTarget)
        {
            var actor=r.CurrentInteractiveTarget.TryCast<ActorViewElemenetAdapator>();
            if(actor)target=Character(actor.CharacterInstance);
        }
        var team=PlayerTeamManager.HasInstance?PlayerTeamManager.Instance:null;
        return JsonSerializer.Serialize(new {Map=loaded?MapManager.Instance.GetCurMapID():-1,
            Grid=player?Cell(player.Pos):null,Control=RoamingManager.PlayerIsControlable,Story=RoamingManager.IsInStory,
            Roaming=RoamingManager.IsRoamingMode,TimeScale=Time.timeScale,Target=target,Npcs=npcRows,Options=buttons,Close=close,
            Words=words,Dialogue=optionsVisible || bigVisible || bubbles.Length!=0,Greeting=bubbles.Length!=0,Bubbles=bubbles,Interactive=optionsVisible,BigTalk=bigVisible,
            Scenario=ScenarioManager.HasInstance?Clean(ScenarioManager.Instance.ScenarioName):null,
            Faction=team?team.GetLoyalToFactionID():-1,Pills=team && team.TeamInventory!=null?team.TeamInventory.GetItemCountById(23204):-1,
            Openings=openings,OptionsBuilt=optionsBuilt,Selections=selections,Closes=closes,
            Width=Screen.width,Height=Screen.height,Frame=Time.frameCount});
    }
}
