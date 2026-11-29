using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop.QA;

internal static class StockDialogs
{
    private static ManualLogSource logger;
    private static string arm;
    private static DateTime started;
    private static long next;
    private static bool cancelledCoin, acceptedTranslation, failed, textScanUnavailable;
    private static long nextTextScan;
    private static UIConfirmPanel observed;
    private static string body;
    private static readonly Regex Spaces=new Regex(@"\s+");
    private static readonly Regex Markup=new Regex("<[^>]{1,96}>");
    private static string Clean(string s)=>Spaces.Replace(Markup.Replace(s??"","")," ").Trim();
    internal static void Install(ManualLogSource log, string request)
    {
        logger=log;started=Process.GetCurrentProcess().StartTime.ToUniversalTime();arm=request;
        var hook=new Harmony("local.herosadventure.qa.playable98.stockdialog");
        var init=AccessTools.GetDeclaredMethods(typeof(UIConfirmPanel)).Single(m=>m.Name=="Init" && m.GetParameters().Length==5);
        hook.Patch(init,postfix:new HarmonyMethod(typeof(StockDialogs),nameof(Presented)));
        hook.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
            postfix:new HarmonyMethod(typeof(StockDialogs),nameof(Tick)));
        logger.LogInfo($"STASH98 QA title helper pid={Environment.ProcessId}");
    }
    private static void Presented(UIConfirmPanel __instance,string __0)
    {
        observed=__instance;body=Clean(__0);
        if(body.Contains("Coin save",StringComparison.Ordinal) || body.StartsWith("The current English localization",StringComparison.Ordinal))
            logger.LogInfo("TITLE DIALOG presented "+body.Substring(0,Math.Min(body.Length,100)));
    }
    private static void Tick()
    {
        if(failed || Environment.TickCount64<next)return;
        next=Environment.TickCount64+350;
        try
        {
            if(GameManager.IsLoadingMap || !SaveManager.HasInstance || SaveManager.Instance.IsSavingOrLoading)return;
            bool outstanding=File.Exists(arm);
            string request=outstanding?arm:arm+".consumed";
            if(!File.Exists(request) || File.GetLastWriteTimeUtc(request)<started ||
                (!outstanding && DateTime.UtcNow-File.GetLastWriteTimeUtc(request)>TimeSpan.FromSeconds(45)))return;
            string map=File.ReadAllText(request).Trim();
            if(map!="1301" && map!="1400")return;
            bool active=observed && observed.gameObject.activeInHierarchy && observed.isActiveAndEnabled;
            if(outstanding && active && !cancelledCoin && GameManager.IsMainMenu() && SaveManager.Instance.isAskingBackup &&
                body=="Detected abnormality in Coin save, attempt to recover from backup?" &&
                observed.Cancel && observed.cancelText && observed.cancelText.text && Clean(observed.cancelText.text.text)=="Cancel" &&
                observed.cancelText.gameObject.activeInHierarchy)
            {
                cancelledCoin=true;
                logger.LogInfo($"TITLE DIALOG exact Coin recovery prompt; stock Cancel pid={Environment.ProcessId} map={map}");
                observed.OnCancel();
                return;
            }
            if(active && !acceptedTranslation && !SaveManager.Instance.isAskingBackup &&
                body.StartsWith("The current English localization is provided by voluntary community works.",StringComparison.Ordinal) &&
                body.Contains("Join our Discord",StringComparison.Ordinal) &&
                observed.confirmText && observed.confirmText.text && Clean(observed.confirmText.text.text)=="OK" && observed.confirmText.gameObject.activeInHierarchy)
            {
                acceptedTranslation=true;
                logger.LogInfo($"TITLE DIALOG exact localization notice; stock OK pid={Environment.ProcessId} map={map}");
                observed.OnConfirm();
                return;
            }
            if(!acceptedTranslation && !textScanUnavailable && !SaveManager.Instance.isAskingBackup && Environment.TickCount64>=nextTextScan)
            {
                nextTextScan=Environment.TickCount64+2500;
                try{DismissLocalization(map);}catch(Exception error){textScanUnavailable=true;logger.LogWarning("TITLE DIALOG text scan unavailable "+error);}
            }
        }
        catch(Exception e){failed=true;logger.LogWarning("TITLE DIALOG unavailable "+e);}
    }

    // Some title scenes put the localization text in a separate modal beside the
    // confirmation prefab. Require the known text plus a unique visible OK button
    // within its nearest dialog container. Never search for an OK button by itself.
    private static void DismissLocalization(string map)
    {
        foreach(var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<TMP_Text>()))
        {
            var text=obj.TryCast<TMP_Text>();
            if(!text || !text.isActiveAndEnabled)continue;
            var content=Clean(text.text);
            if(!content.Contains("English localization",StringComparison.Ordinal) ||
                !content.Contains("voluntary community",StringComparison.Ordinal) ||
                !content.Contains("Discord",StringComparison.Ordinal))continue;
            var node=text.transform;
            for(int depth=0;node && depth<7;depth++,node=node.parent)
            {
                if(node.GetComponent<Canvas>())break;
                Button match=null;
                foreach(var b in node.GetComponentsInChildren<Button>(false))
                {
                    if(!b || !b.isActiveAndEnabled || !b.interactable)continue;
                    bool ok=b.GetComponentsInChildren<TMP_Text>(false).Any(t=>t && t.isActiveAndEnabled && Clean(t.text)=="OK");
                    if(!ok)continue;
                    if(match)return;
                    match=b;
                }
                if(!match)continue;
                acceptedTranslation=true;
                logger.LogInfo($"TITLE DIALOG localized notice text and visible stock OK pid={Environment.ProcessId} map={map}");
                match.onClick.Invoke();
                return;
            }
        }
    }
}
