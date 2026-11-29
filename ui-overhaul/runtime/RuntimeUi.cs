using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using HerosAdventureCoop.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop.UiIntegration;

[BepInPlugin("local.herosadventure.coop.gameui","Hero's Adventure Co-op Game UI","0.1.0")]
[BepInDependency(Core,"0.10.0")]
[BepInDependency(Pilot,"0.10.7")]
public sealed class GameUiPlugin : BasePlugin
{
    internal const string Core="local.herosadventure.coop.diagnostics", Pilot="local.herosadventure.coop.battlepilot";
    private Harmony hooks;
    private static void Verify(Assembly asm,params string[] expected)
    {
        using var stream=File.OpenRead(asm.Location);
        using var sha=SHA256.Create();
        var hash=Convert.ToHexString(sha.ComputeHash(stream));
        for(int i=0;i<expected.Length;i++) if(expected[i]==hash) return;
        throw new InvalidDataException("Unsupported "+asm.GetName().Name);
    }
    public override void Load()
    {
        RuntimeUi.Log=Log;
        var core=IL2CPPChainloader.Instance.Plugins[Core].Instance.GetType().Assembly;
        var pilot=IL2CPPChainloader.Instance.Plugins[Pilot].Instance.GetType().Assembly;
        Verify(core,"287BAC35D2B12F525290E9CDD47A4FE6C5EF55C692C03312DEDDE2BED122591B");
        Verify(pilot,"DD82A55E49A28FD64357DF7FF79A07E37B1F76C237CF55B3277AECF2EDFAF86D");
        Verify(typeof(NativeUiSkin).Assembly,ViewIdentity.SHA256);
        var key=Config.Bind("Stash","Key",KeyCode.I,"Open or close the shared stash.");
        var ctrl=Config.Bind("Stash","RequireControl",true,"Require either Control key for the stash shortcut.");
        var indicator=Config.Bind("Stash","Indicator",false,"Display the optional stash indicator during roaming.");
        hooks=new Harmony("local.herosadventure.coop.gameui");
        try {
            BattleBridge.Install(hooks,pilot,RuntimeUi.Skin,RuntimeUi.NativeModal,s=>Log.LogInfo(s));
            StashBridge.Install(hooks,core,RuntimeUi.Skin,()=>BattleBridge.Active,()=>Input.GetKeyDown(key.Value) && (!ctrl.Value || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)),indicator.Value);
            hooks.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update"),postfix:new HarmonyMethod(typeof(StashBridge),nameof(StashBridge.Tick)));
            Log.LogInfo("Compact stash and battle UI installed");
        } catch {hooks.UnpatchSelf(); throw;}
    }
    public override bool Unload(){hooks?.UnpatchSelf(); StashBridge.Stop(); BattleBridge.Stop(); return true;}
}

internal static class RuntimeUi
{
    internal static ManualLogSource Log;
    private static NativeUiSkin skin;
    private static float retry;
    private static TMP_Text noticeTitle;
    private static Sprite frame;
    private static float scanAfter;
    private static void FindStockNotice()
    {
        if(noticeTitle || Time.unscaledTime<scanAfter) return;
        scanAfter=Time.unscaledTime+1.5f;
        foreach(var text in UnityEngine.Object.FindObjectsOfType<TMP_Text>(true))
        {
            if(!text || string.IsNullOrWhiteSpace(text.text))continue;
            // This build constructs its news window outside the roaming input state.
            // Match the observed stock title and retain the actual title widget for visibility.
            if(text.text.IndexOf("Du Gu Jianyi",StringComparison.OrdinalIgnoreCase)<0 ||
               text.text.IndexOf("Update",StringComparison.OrdinalIgnoreCase)<0)continue;
            noticeTitle=text;
            var p=text.transform;
            for(int i=0;p && i<7;i++,p=p.parent){
                if(p.GetComponent<Canvas>())break;
                foreach(var image in p.GetComponentsInChildren<Image>(true)){
                    if(!image || !image.sprite || image.GetComponent<Button>() || image.color.a<0.4f)continue;
                    var rt=image.rectTransform;
                    if(rt.rect.width<520 || rt.rect.height<230)continue;
                    if(image.type!=Image.Type.Sliced && image.sprite.border.sqrMagnitude==0)continue;
                    frame=image.sprite;break;
                }
                if(frame)break;
            }
            Log.LogInfo("Observed stock notice "+text.name+"; panel frame="+(frame?frame.name:"unavailable"));break;
        }
    }
    internal static bool NativeModal()
    {
        if(GameManager.IsLoadingMap || NpcBigTalk.IsShowing() || InteractiveUi.IsActive() || UISetting.IsShowing() ||
            UINews.IsShowing() || (RoamingManager.HasInstance && RoamingManager.IsInStory) ||
            (SaveManager.HasInstance && (SaveManager.Instance.IsSavingOrLoading || SaveManager.Instance.isAskingBackup))) return true;
        FindStockNotice();
        return noticeTitle && noticeTitle.isActiveAndEnabled && noticeTitle.gameObject.activeInHierarchy;
    }
    internal static IUiSkin Skin()
    {
        if(skin!=null && skin.Font && skin.Background) return skin;
        if(Time.unscaledTime<retry) return null;
        retry=Time.unscaledTime+2f;
        var dialogue=UnityEngine.Object.FindObjectOfType<NpcBigTalk>(true);
        var menu=UnityEngine.Object.FindObjectOfType<InteractiveUi>(true);
        var item=UnityEngine.Object.FindObjectOfType<ItemButton>(true);
        skin=NativeUiSkin.Capture(dialogue,menu,item);
        if(skin==null) {
            FindStockNotice();
            var background=dialogue && dialogue.spriteBgDefault?dialogue.spriteBgDefault:frame;
            if(!background){
                foreach(var image in UnityEngine.Object.FindObjectsOfType<Image>(true)){
                    if(!image || !image.sprite || image.type!=Image.Type.Sliced || image.sprite.border.sqrMagnitude==0 ||
                       image.rectTransform.rect.width<520 || image.rectTransform.rect.height<230 ||
                       image.GetComponent<Button>() || image.transform.root.name.StartsWith("CoopUi.",StringComparison.Ordinal))continue;
                    background=image.sprite;break;
                }
            }
            if(!background)return null;
            foreach(var button in UnityEngine.Object.FindObjectsOfType<Button>(true)){
                if(!button || !button.image || !button.image.sprite) continue;
                var text=button.GetComponentInChildren<TextMeshProUGUI>(true);
                if(!text || !text.font) continue;
                skin=NativeUiSkin.Capture(text,background,button,item);
                if(skin!=null) break;
            }
        }
        if(skin!=null) Log.LogInfo("Native UI font="+skin.Font.name+" background="+skin.Background.name+" slot="+skin.Slot.name);
        return skin;
    }
}





