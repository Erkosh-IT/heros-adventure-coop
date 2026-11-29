using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Stash;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop;

internal static class StashRuntime
{
    private static StashLedger ledger;
    private static StashLink link;
    private static Harmony hook;
    private static ManualLogSource log;
    private static string role, lastState, lastLabel;
    private static Guid campaign;
    private static long nextPoll, lastRejected;
    private static bool show;
    private static GameObject canvas;
    private static Text label;

    internal static void Start(ManualLogSource logger,bool host,string ip,int movementPort,int port,
        string token,string campaignText,bool bootstrap,bool display)
    {
        role=host?"Host":"Join";
        log=logger;
        try
        {
            if(!Guid.TryParseExact(campaignText,"D",out campaign) || campaign==Guid.Empty ||
                port==movementPort || port<1 || port>65535)throw new InvalidDataException("Invalid campaign ID or port");
            if(token==null || token.Length!=32 || !token.All(Uri.IsHexDigit))throw new InvalidDataException("Invalid pairing token");
            if(host)
            {
                string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                ledger=StashLedger.OpenOrCreate(Path.Combine(Paths.BepInExRootPath,"coop-stash"),campaign,
                    profile,token,bootstrap);
            }
            link=new StashLink(host,ip,port,token,campaign,ledger?.Snapshot);
            show=display;
            hook=new Harmony("local.herosadventure.coop.teamstash");
            hook.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
                postfix:new HarmonyMethod(typeof(StashRuntime),nameof(Tick)));
            log.LogInfo($"STASH READY role={role} campaign={campaign:N} port={port}");
        }
        catch(Exception e)
        {
            Stop();
            log.LogError($"STASH UNAVAILABLE role={role} campaign={campaign:N} reason={e.Message}");
        }
    }

    private static void Tick()
    {
        if(link==null || Environment.TickCount64<nextPoll)return;
        nextPoll=Environment.TickCount64+500;
        var v=link.View;
        var snap=v.Snapshot;
        string revision=snap?.Revision.ToString()??"unknown";
        string rows=snap?.Items.Count.ToString()??"unknown";
        string state=$"role={role} campaign={campaign:N} session={v.Session:N} connected={v.Connected} revision={revision} rows={rows} fault={v.Fault}";
        if(lastState!=state){log.LogInfo("STASH VIEW "+state);lastState=state;}
        if(v.Rejected!=lastRejected){lastRejected=v.Rejected;log.LogWarning($"STASH REJECT role={role} total={lastRejected}");}
        if(!show)return;
        try
        {
            if(!label)CreateLabel();
            if(!label)return;
            string contents=snap==null?"Waiting for Host":snap.Items.Count==0?"Empty":
                string.Join(", ",snap.Items.Select(i=>$"{i.ItemId} × {i.Quantity}"));
            string message=v.Fault!=null?"Team stash unavailable":
                snap==null?"Team stash  •  "+contents:$"Team stash  •  {contents}  •  rev {revision}";
            if(message!=lastLabel){label.text=message;lastLabel=message;log.LogInfo($"STASH DISPLAY role={role} text={message}");}
        }
        catch(Exception e){show=false;DestroyDisplay();log.LogWarning("STASH DISPLAY unavailable "+e.Message);}
    }

    private static void CreateLabel()
    {
        var font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        if(!font)throw new InvalidOperationException("Built-in UI font unavailable");
        canvas=new GameObject("Co-op team stash");
        var layer=canvas.AddComponent<Canvas>();
        layer.renderMode=RenderMode.ScreenSpaceOverlay;
        layer.sortingOrder=32000;
        var child=new GameObject("Stash status");
        child.transform.SetParent(canvas.transform,false);
        var box=child.AddComponent<RectTransform>();
        box.anchorMin=box.anchorMax=box.pivot=new Vector2(1,1);
        box.anchoredPosition=new Vector2(-14,-14);
        box.sizeDelta=new Vector2(420,66);
        label=child.AddComponent<Text>();
        label.font=font;
        label.fontSize=19;
        label.alignment=TextAnchor.UpperRight;
        label.color=Color.white;
        label.raycastTarget=false;
        lastLabel=null;
    }

    private static void DestroyDisplay(){if(canvas)UnityEngine.Object.Destroy(canvas);canvas=null;label=null;}

    internal static void Stop()
    {
        hook?.UnpatchSelf();hook=null;
        try{link?.Dispose();}finally{link=null;ledger?.Dispose();ledger=null;DestroyDisplay();}
        lastState=lastLabel=null;lastRejected=nextPoll=0;
    }
}
