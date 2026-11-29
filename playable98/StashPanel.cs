using System;
using System.Collections.Generic;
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

internal static class StashPanel
{
    private const int MaxQuantity = 99;
    private static readonly Color Slate = new(0.12f,0.16f,0.18f,1);
    private static readonly Color Teal = new(0.12f,0.35f,0.33f,1);
    private static readonly Color Gold = new(0.99f,0.82f,0.51f,1);
    private static readonly Color Cream = new(0.94f,0.94f,0.87f,1);
    private static readonly List<(Rect Bounds,Action Click,bool InPanel)> controls = new();
    private static Harmony hooks;
    private static ManualLogSource log;
    private static RepeatStash stash;
    private static NativeStashBag native;
    private static GameObject canvas, window, tab;
    private static Font font;
    private static Text connection, amounts, item, quantityLabel, note, depositLabel, withdrawLabel;
    private static bool selected, opened;
    private static int quantity = 1;
    private static long nextPaint;
    private static string role, actionMessage;

    internal static void Start(ManualLogSource logger,bool host,string ip,int port,string token,string campaign,bool bootstrap)
    {
        log=logger;
        role=host?"Host":"Join";
        try {
            if (ip!="127.0.0.1" || port<1 || port>65532 || !Guid.TryParseExact(campaign,"D",out var id) || id==Guid.Empty)
                throw new InvalidDataException("Expected a localhost campaign and valid movement port");
            if (Environment.UserName!="Hero"+role || !string.Equals(Paths.GameRootPath,@"C:\HeroDual\"+role,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Wrong test role or installation");
            bool networked=NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0);
            if (networked && !DesktopPolicy.Verify(role)) throw new InvalidOperationException("Desktop network policy unavailable");
            native=NativeStashBag.Install(log,!host);
            stash=new RepeatStash(host,ip,port+3,id,token,Paths.BepInExRootPath,bootstrap,native);
            stash.Trace=message=>log.LogInfo(message);
            hooks=new Harmony("local.herosadventure.coop.playablestash");
            hooks.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
                postfix:new HarmonyMethod(typeof(StashPanel),nameof(Update)));
            log.LogInfo($"STASH98 READY role={role} campaign={id:N}");
        } catch(Exception ex) { Stop(); logger.LogError("STASH98 startup failed: "+ex); }
    }

    // Panel buttons, keyboard shortcuts and the QA bot all use these same commands.
    internal static void Open(){if(stash==null)return;opened=true;actionMessage=null;Invalidate();}
    internal static void Close(){opened=false;Invalidate();}
    internal static void SelectPill(){if(!opened)return;selected=true;actionMessage=null;Invalidate();}
    internal static void SetQuantity(int value){if(!opened || !selected)return;quantity=Math.Clamp(value,1,MaxQuantity);actionMessage=null;Invalidate();}
    internal static void Deposit()=>Transfer(true);
    internal static void Withdraw()=>Transfer(false);
    internal static string ReadView()=>System.Text.Json.JsonSerializer.Serialize(new {
        Role=role,Open=opened,Selected=selected,Quantity=quantity,Ready=stash?.Ready??false,
        Available=stash?.Available,Reserved=stash?.Reserved,Revision=stash?.Revision,
        Pending=stash?.Pending,Status=stash?.Status,Transfer=stash?.PendingText,Local=stash?.LocalCount
    });
    private static void Transfer(bool deposit)
    {
        if(!opened || !selected || stash==null)return;
        if(!stash.CanRequest(deposit,quantity,out var reason))actionMessage=reason;
        else actionMessage=stash.Request(deposit,quantity)?"Request submitted": "Transfer unavailable";
        log.LogInfo($"STASH98 PANEL request role={role} deposit={deposit} qty={quantity} status={actionMessage}");
        Invalidate();
    }
    private static void Invalidate(){nextPaint=0;if(canvas){window.SetActive(opened);tab.SetActive(!opened);}}

    private static void Update()
    {
        try {
            NativeStashBag.Tick();stash.Tick();
            if(!canvas)Build();
            if(Application.isFocused){
                if((Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.I)){
                    if(opened)Close();else Open();
                } else if(Input.GetMouseButtonDown(0) && (opened || stash.LocalCount.HasValue)){
                    var mouse=Input.mousePosition;
                    var point=new Vector2(mouse.x/Math.Max(1,Screen.width),mouse.y/Math.Max(1,Screen.height));
                    foreach(var c in controls) if(c.InPanel==opened && c.Bounds.Contains(point)){c.Click();break;}
                }
            }
            if(opened && Environment.TickCount64>=nextPaint){Paint();nextPaint=Environment.TickCount64+250;}
        } catch(Exception ex) {var logger=log;Stop();logger.LogError("STASH98 unavailable: "+ex);}
    }

    private static void Paint()
    {
        bool synced=stash.Ready;
        Set(connection,role+"   /   "+(synced?"Connected   •   revision "+stash.Revision:"Synchronizing"));
        Set(item,(selected?"✓   ":"")+(native.ItemName??"Revival Pill"));
        var count=stash.LocalCount;
        Set(amounts,"In your bag   "+(count?.ToString()??"—")+"      Available   "+(synced?stash.Available.ToString():"—")+
            "      Reserved   "+(synced?stash.Reserved.ToString():"—"));
        Set(quantityLabel,quantity.ToString());
        bool canDeposit=stash.CanRequest(true,quantity,out var depositReason);
        bool canWithdraw=stash.CanRequest(false,quantity,out var withdrawReason);
        depositLabel.color=selected && canDeposit?Cream:Color.gray;
        withdrawLabel.color=selected && canWithdraw?Cream:Color.gray;
        string info=stash.Pending || !synced ? stash.PendingText??stash.Status :
            !selected?"Select an item to transfer.":actionMessage??stash.PendingText;
        if(selected && synced && !stash.Pending){
            if(!canDeposit)info=(info==null?"":info+"\n")+"Deposit: "+depositReason;
            if(!canWithdraw)info=(info==null?"":info+"\n")+"Withdraw: "+withdrawReason;
        }
        Set(note,info??stash.Status);
    }

    private static void Set(Text text,string value){if(text.text!=value)text.text=value;}
    // Normalized screen coordinates keep click regions aligned with the Canvas at every resolution.
    private static GameObject Box(Transform parent,string name,Rect r,Color color)
    {
        var obj=new GameObject(name);
        obj.transform.SetParent(parent,false);
        var t=obj.AddComponent<RectTransform>();
        t.anchorMin=new Vector2(r.xMin,r.yMin);t.anchorMax=new Vector2(r.xMax,r.yMax);
        t.offsetMin=t.offsetMax=Vector2.zero;
        var image=obj.AddComponent<RawImage>();image.texture=Texture2D.whiteTexture;image.color=color;
        image.raycastTarget=true;
        return obj;
    }
    private static Text Label(GameObject parent,string label,Rect r,int size,Color color,TextAnchor alignment)
    {
        var obj=new GameObject("Label");obj.transform.SetParent(parent.transform,false);
        var t=obj.AddComponent<RectTransform>();
        t.anchorMin=new Vector2(r.xMin,r.yMin);t.anchorMax=new Vector2(r.xMax,r.yMax);t.offsetMin=t.offsetMax=Vector2.zero;
        var text=obj.AddComponent<Text>();
        text.font=font;text.alignment=alignment;text.color=color;text.fontSize=size;
        text.resizeTextForBestFit=true;text.resizeTextMinSize=8;text.resizeTextMaxSize=size;text.raycastTarget=false;text.text=label;return text;
    }
    private static readonly Rect area=new(.035f,.22f,.44f,.60f);
    private static Text Button(string name,Rect r,Color color,Action click)
    {
        var box=Box(window.transform,name,r,color);
        controls.Add((new Rect(area.x+r.x*area.width,area.y+r.y*area.height,r.width*area.width,r.height*area.height),click,true));
        return Label(box,name,new Rect(.03f,0,.94f,1),21,Cream,TextAnchor.MiddleCenter);
    }
    private static void Build()
    {
        controls.Clear();font=Resources.GetBuiltinResource<Font>("Arial.ttf");
        if(!font)throw new InvalidOperationException("Missing built-in UI font");
        canvas=new GameObject("Co-op shared stash");UnityEngine.Object.DontDestroyOnLoad(canvas);
        var layer=canvas.AddComponent<Canvas>();layer.renderMode=RenderMode.ScreenSpaceOverlay;layer.sortingOrder=32000;
        canvas.AddComponent<GraphicRaycaster>();
        var tabArea=new Rect(.035f,.76f,.16f,.055f);
        tab=Box(canvas.transform,"Open team stash",tabArea,Slate);
        Label(tab,"Stash   •   Ctrl+I",new Rect(0,0,1,1),20,Gold,TextAnchor.MiddleCenter);
        controls.Add((tabArea,Open,false));
        window=Box(canvas.transform,"Stash panel",area,new Color(.065f,.088f,.10f,.98f));
        Label(window,"Team stash",new Rect(.055f,.83f,.65f,.14f),34,Gold,TextAnchor.MiddleLeft);
        Button("Close",new Rect(.77f,.86f,.18f,.085f),Slate,Close);
        connection=Label(window,"",new Rect(.055f,.745f,.89f,.09f),19,Cream,TextAnchor.MiddleLeft);
        item=Button("Revival Pill",new Rect(.05f,.61f,.90f,.12f),Teal,SelectPill);
        amounts=Label(window,"",new Rect(.055f,.51f,.89f,.09f),20,Cream,TextAnchor.MiddleLeft);
        Label(window,"Quantity",new Rect(.055f,.40f,.39f,.09f),20,Cream,TextAnchor.MiddleLeft);
        Button("−",new Rect(.48f,.40f,.12f,.095f),Slate,()=>SetQuantity(quantity-1));
        quantityLabel=Label(window,"1",new Rect(.61f,.40f,.19f,.095f),22,Gold,TextAnchor.MiddleCenter);
        Button("+",new Rect(.82f,.40f,.13f,.095f),Slate,()=>SetQuantity(quantity+1));
        depositLabel=Button("Deposit",new Rect(.05f,.235f,.435f,.12f),Teal,Deposit);
        withdrawLabel=Button("Withdraw",new Rect(.515f,.235f,.435f,.12f),Teal,Withdraw);
        note=Label(window,"",new Rect(.055f,.025f,.89f,.19f),18,Cream,TextAnchor.MiddleLeft);
        Invalidate();
    }
    internal static void Stop()
    {
        hooks?.UnpatchSelf();hooks=null;stash?.Dispose();stash=null;NativeStashBag.Stop();native=null;
        if(canvas){canvas.SetActive(false);UnityEngine.Object.Destroy(canvas);}
        canvas=null;window=null;tab=null;controls.Clear();font=null;opened=selected=false;quantity=1;actionMessage=null;
    }
}
