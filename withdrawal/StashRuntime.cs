using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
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
    private static bool depositActive, withdrawalActive;
    private static Func<StashLink> openLink;
    private static GameObject canvas;
    private static Text label;
    private static Font displayFont;

    internal static void Start(ManualLogSource logger,bool host,string ip,int movementPort,int port,
        string token,string campaignText,bool bootstrap,bool display,bool enableDeposit,bool enableWithdrawal)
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
                ledger=StashLedger.OpenOrCreate(Path.Combine(Paths.BepInExRootPath,"coop-stash-deposit-v1"),campaign,
                    profile,token,bootstrap);
            }
            openLink=()=>new StashLink(host,ip,port,token,campaign,ledger?.Snapshot);
            if (ledger?.Receipt?.Phase != DepositPhase.Committed) link=openLink();
            show=display;
            hook=new Harmony("local.herosadventure.coop.teamstash");
            hook.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
                postfix:new HarmonyMethod(typeof(StashRuntime),nameof(Tick)));
            log.LogInfo($"STASH READY role={role} campaign={campaign:N} port={port}");
            if (host && enableDeposit || enableWithdrawal)
            {
                if (ip != "127.0.0.1" || Environment.UserName != "Hero"+role ||
                    !string.Equals(Paths.GameRootPath, @"C:\HeroDual\"+role, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT"),
                        @"C:\Users\Hero"+role, StringComparison.OrdinalIgnoreCase) ||
                    NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0))
                    throw new InvalidOperationException("Deposit requires the isolated offline Host profile");
                NativeDeposit.Install(log, ledger,!host);
                depositActive = host && enableDeposit;
                if (enableWithdrawal)
                {
                    int withdrawalPort=checked(movementPort+3);
                    if (withdrawalPort>65535 || withdrawalPort==port) throw new InvalidDataException("Withdrawal port unavailable");
                    WithdrawalRuntime.Start(log,host,ip,withdrawalPort,campaign,token,ledger);
                    withdrawalActive=true;
                }
            }
        }
        catch(Exception e)
        {
            Stop();
            log.LogError($"STASH UNAVAILABLE role={role} campaign={campaign:N} reason={e.Message}");
        }
    }

    private static void Tick()
    {
        if (withdrawalActive && ledger==null) NativeDeposit.Tick();
        if (ledger!=null && (depositActive || withdrawalActive))
        {
            try
            {
                NativeDeposit.Tick();
                if (Application.isFocused &&
                    Input.GetKeyDown(KeyCode.Insert) && Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftAlt))
                    RequestHostDeposit();
                if (ledger.Receipt?.Phase != DepositPhase.Committed || NativeDeposit.VerifiedCommittedLoad ||
                    NativeDeposit.VerifiedTerminalReadOnly)
                {
                    link ??= openLink();
                    link.Publish(ledger.Snapshot);
                }
                else if (link != null)
                {
                    link.Dispose();
                    link = null;
                    log.LogWarning("DEPOSIT stash suspended pending matching native load");
                }
            }
            catch (Exception e)
            {
                depositActive = false;
                link?.Dispose();
                link = null;
                NativeDeposit.Stop();
                log.LogError("DEPOSIT HOLD " + e.Message);
            }
        }
        if(withdrawalActive)
        {
            var view=link?.View;
            WithdrawalRuntime.Tick(view?.Connected==true ? view.Session : Guid.Empty);
            if (ledger==null && Application.isFocused && Input.GetKeyDown(KeyCode.Home) &&
                Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftAlt)) RequestJoinWithdrawal();
        }
        if(Environment.TickCount64<nextPoll)return;
        nextPoll=Environment.TickCount64+500;
        var v=link?.View ?? new StashView(false,null,Guid.Empty,"awaiting verified Host save",0);
        var snap=link==null?null:ledger?.Snapshot ?? v.Snapshot;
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
                string.Join(", ",snap.Items.Select(i=>$"{(i.ItemId == 23204 ? "Revival Pill" : i.ItemId.ToString())} × {i.Quantity}"));
            string message=v.Fault!=null?"Team stash unavailable":
                snap==null?"Team stash  •  "+contents:$"Team stash  •  {contents}  •  rev {revision}";
            if(message!=lastLabel){label.text=message;lastLabel=message;log.LogInfo($"STASH DISPLAY role={role} text={message}");}
        }
        catch(Exception e){show=false;DestroyDisplay();log.LogWarning("STASH DISPLAY unavailable "+e.Message);}
    }

    internal static void RequestHostDeposit()
    {
        if (NativeDeposit.VerifiedTerminalReadOnly && !NativeDeposit.VerifiedCommittedLoad)
        { log.LogWarning("DEPOSIT REFUSED terminal read-only snapshot"); return; }
        if (depositActive && WithdrawalRuntime.Ready && ledger != null && link?.View.Connected == true)
            NativeDeposit.Request(Guid.NewGuid());
    }

    internal static void RequestJoinWithdrawal()
    {
        if(withdrawalActive && ledger==null && link?.View.Connected==true &&
            link.View.Snapshot?.Items.Any(i=>i.ItemId==23204 && i.Quantity==1)==true)
            WithdrawalRuntime.Request();
        else if(withdrawalActive && ledger==null) log.LogWarning("WITHDRAW REFUSED no available subscribed pill");
    }

    private static void CreateLabel()
    {
        DestroyDisplay();
        if (!displayFont) displayFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (!displayFont) throw new InvalidOperationException("Built-in UI font unavailable");
        canvas=new GameObject("Co-op team stash");
        UnityEngine.Object.DontDestroyOnLoad(canvas);
        var layer=canvas.AddComponent<Canvas>();
        layer.renderMode=RenderMode.ScreenSpaceOverlay;
        layer.sortingOrder=32000;
        var panel = new GameObject("Stash background");
        panel.transform.SetParent(canvas.transform, false);
        var rect = panel.AddComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.88f);
        rect.pivot = new Vector2(0.5f, 1);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(350, 34);
        var backing = panel.AddComponent<RawImage>();
        backing.texture = Texture2D.whiteTexture;
        backing.color = new Color(0.07f, 0.08f, 0.09f, 1);
        backing.raycastTarget = false;
        var child=new GameObject("Stash status");
        child.transform.SetParent(panel.transform,false);
        var box=child.AddComponent<RectTransform>();
        box.anchorMin=Vector2.zero;
        box.anchorMax=Vector2.one;
        box.offsetMin=box.offsetMax=Vector2.zero;
        label=child.AddComponent<Text>();
        label.font=displayFont;
        label.fontSize=19;
        label.alignment=TextAnchor.MiddleCenter;
        label.color=Color.white;
        label.raycastTarget=false;
        lastLabel=null;
    }

    private static void DestroyDisplay()
    {
        if(canvas){canvas.SetActive(false);UnityEngine.Object.Destroy(canvas);}
        canvas=null;
        label=null;
        lastLabel=null;
    }

    internal static void Stop()
    {
        depositActive = false;
        withdrawalActive = false;
        WithdrawalRuntime.Stop();
        openLink = null;
        NativeDeposit.Stop();
        hook?.UnpatchSelf();hook=null;
        try{link?.Dispose();}finally{link=null;ledger?.Dispose();ledger=null;DestroyDisplay();}
        displayFont=null;
        lastState=lastLabel=null;lastRejected=nextPoll=0;
    }
}
