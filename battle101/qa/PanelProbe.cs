using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HerosAdventureCoop.QA;

internal static class PanelProbe
{
    const string Root = "CoopBattle101.Join";
    const string Wait = "CoopBattle101.Wait";
    internal static int Clicks { get; private set; }

    static readonly HashSet<string> captured=new();
    static long nextCapture;
    internal static void ObserveOutcome(string terminal)
    {
        if(Environment.UserName!="HeroJoin" || Environment.TickCount64<nextCapture)return;
        nextCapture=Environment.TickCount64+350;
        var root=GameObject.Find(Root);
        if(!root || !root.activeInHierarchy)return;
        var turn=root.GetComponentsInChildren<Text>().FirstOrDefault(t=>t && t.name=="Turn" && t.isActiveAndEnabled);
        if(!turn || (turn.text!="Victory" && turn.text!="Defeat" && turn.text!="Battle ended") || !captured.Add(turn.text))return;
        string dir=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA99");
        int pid=System.Diagnostics.Process.GetCurrentProcess().Id;
        string prefix=System.IO.Path.Combine(dir,"panel101-outcome-"+pid);
        ScreenCapture.CaptureScreenshot(prefix+".png",1);
        System.IO.File.WriteAllText(prefix+".json",System.Text.Json.JsonSerializer.Serialize(new {PID=pid,Frame=Time.frameCount,Terminal=terminal,Panel=Read()}));
    }

    internal static object Read()
    {
        var root=GameObject.Find(Root);
        if(!root || !root.activeInHierarchy) return new {Visible=false,Clicks};
        var labels=root.GetComponentsInChildren<Text>()
            .Where(t=>t && t.isActiveAndEnabled && t.gameObject.activeInHierarchy)
            .Select(t=>new {Name=t.name, Value=t.text}).ToArray();
        var buttons=root.GetComponentsInChildren<Button>()
            .Where(b=>b && b.isActiveAndEnabled && b.gameObject.activeInHierarchy)
            .Select(b=>new {Name=b.name, Enabled=b.IsInteractable()}).ToArray();
        return new {Visible=true,Labels=labels,Buttons=buttons,Clicks};
    }

    internal static void ClickWait()
    {
        if(Environment.UserName!="HeroJoin" || Clicks!=0)throw new InvalidOperationException("Expected an unused Join control");
        var root=GameObject.Find(Root);
        if(!root || !root.activeInHierarchy)throw new InvalidOperationException("Join panel not rendered");
        var button=root.GetComponentsInChildren<Button>().Single(candidate=>
            candidate && candidate.isActiveAndEnabled && candidate.gameObject.activeInHierarchy &&
            candidate.name==Wait && candidate.IsInteractable());
        button.onClick.Invoke();
        Clicks++;
    }
}
