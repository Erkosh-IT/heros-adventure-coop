using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace HerosAdventureCoop.QA;

internal static class PanelProbe
{
    static readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA99");
    static string selection;
    static string viewsHash,gameUiHash;
    static bool sizeRequested;
    static bool stockRequested;
    static bool noticeShown;
    static long nextSizePoll;
    static string sizeResult;
    static string stockResult;
    static string stockOpen;
    static string sizeObserved;
    internal static void TickResolution()
    {
        if(Environment.UserName!="HeroJoin" || Environment.TickCount64<nextSizePoll)return;
        nextSizePoll=Environment.TickCount64+1000;
        var rootPath=@"C:\HeroSmoke";
        var scoped=File.Exists(Path.Combine(rootPath,"ui-scoped.flag"));
        string Request(string general,string suffix){
            if(scoped){
                var smoke=Path.Combine(rootPath,"ui-"+Environment.ProcessId+"-"+suffix);
                if(File.Exists(smoke))return smoke;
                var result=Path.Combine(@"C:\HeroResults","ui-"+Environment.ProcessId+"-"+suffix);
                if(File.Exists(result))return result;
                return smoke;
            }
            var generalSmoke=Path.Combine(rootPath,general);
            if(File.Exists(generalSmoke))return generalSmoke;
            var generalResult=Path.Combine(@"C:\HeroResults",general);
            return File.Exists(generalResult)?generalResult:generalSmoke;
        }
        if(!sizeRequested && File.Exists(Request("ui-join-1024x576.flag","size.flag"))){
            sizeRequested=true;
            try{Screen.SetResolution(1024,576,FullScreenMode.Windowed,0);sizeResult="Requested";}
            catch(Exception e){sizeResult=e.GetBaseException().Message;}
        }
        if(sizeRequested)
        {
            sizeObserved=Screen.width+"x"+Screen.height;
        }
        var show=Request("ui-stock-reopen.json","reopen.json");
        if(!noticeShown && File.Exists(show)){
            noticeShown=true;
            try{
                using var data=JsonDocument.Parse(File.ReadAllText(show));
                var title=data.RootElement.GetProperty("Title").GetString();var body=data.RootElement.GetProperty("Body").GetString();
                if(!title.Contains("Du Gu Jianyi") || !body.Contains("Hello adventurers"))throw new InvalidOperationException("Unknown recorded stock notice");
                var stock=UnityEngine.Object.FindObjectsOfType<WuLin.GameInfoUI>(true).Single(x=>x && x.name=="GameInfoUI");
                stock.ShowWindow(true,title,body);stockOpen="Opened the stock GameInfoUI with recorded native content";
            }catch(Exception e){stockOpen=e.GetBaseException().Message;}
        }
        if(!stockRequested && File.Exists(Request("ui-stock-close.flag","close.flag")))
        {
            try{
                var root=Find("GameSingletonRoot/WuLin.UIRoot(Clone)/SafeArea/Window/GameInfoUI/AgeTip");
                if(!root)return;
                var controls=Buttons(root).Where(b=>b.IsInteractable()).ToArray();
                var all=string.Join(";",controls.Select(b=>b.name+":"+Center(b).ToString()));
                var matches=controls.Where(b=>Math.Abs(Center(b).x/Screen.width-.79)<.04 && Math.Abs((Screen.height-Center(b).y)/Screen.height-.26)<.04).ToArray();
                if(matches.Length!=1){stockResult="No unique stock close control: "+all;return;}
                stockRequested=true;stockResult="Invoked native stock button "+matches[0].name+"; "+all;
                matches[0].onClick.Invoke();
            }catch(Exception e){stockRequested=true;stockResult=e.GetBaseException().Message;}
        }
    }
    static bool requested;
    static int serial;
    internal static int Clicks { get; private set; }
    static GameObject Find(string path)=>GameObject.Find(path);
    static Button[] Buttons(GameObject o)=>o?o.GetComponentsInChildren<Button>().Where(b=>b && b.gameObject.activeInHierarchy && b.isActiveAndEnabled).ToArray():Array.Empty<Button>();
    static Vector2 Center(Button b)
    {
        var rt=b.GetComponent<RectTransform>();
        return RectTransformUtility.WorldToScreenPoint(null,rt.TransformPoint(rt.rect.center));
    }
    static object Describe(GameObject o)
    {
        return new {Visible=(bool)o,Buttons=Buttons(o).Select(b=>new {Name=b.name,Enabled=b.IsInteractable(),X=Math.Round(Center(b).x),Y=Math.Round(Screen.height-Center(b).y)}).ToArray(),
            Labels=o?o.GetComponentsInChildren<TextMeshProUGUI>().Where(t=>t && t.isActiveAndEnabled).Select(t=>new {Name=t.name,Value=t.text,
                FontSize=t.fontSize,TopCenterY=Screen.height-RectTransformUtility.WorldToScreenPoint(null,t.rectTransform.TransformPoint(t.rectTransform.rect.center)).y}).ToArray():null};
    }
    static object Notices()
    {
        string Tree(Transform t)
        {
            string result=t.name;
            for(int i=0;t.parent && i<12;i++){t=t.parent;result=t.name+"/"+result;}
            return result;
        }
        bool Match(string title)=>title!=null && (title.IndexOf("September 12",StringComparison.OrdinalIgnoreCase)>=0 || title.IndexOf("Du Gu Jianyi",StringComparison.OrdinalIgnoreCase)>=0);
        try{
            var tmp=UnityEngine.Object.FindObjectsOfType<TextMeshProUGUI>().Where(t=>t && t.gameObject.activeInHierarchy && Match(t.text))
                .Select(t=>new {Path=Tree(t.transform),Text=t.text}).ToArray();
            var legacy=UnityEngine.Object.FindObjectsOfType<Text>().Where(t=>t && t.gameObject.activeInHierarchy && Match(t.text))
                .Select(t=>new {Path=Tree(t.transform),Text=t.text}).ToArray();
            return new {Tmp=tmp,Legacy=legacy};
        }catch(Exception e){return new {Error=e.GetBaseException().Message};}
    }
    internal static object Read()
    {
        string LoadedHash(string name)
        {
            var assembly=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name==name);
            var file=string.IsNullOrEmpty(assembly.Location)?Path.Combine(BepInEx.Paths.PluginPath,name+".dll"):assembly.Location;
            using var stream=File.OpenRead(file);using var algorithm=SHA256.Create();
            return Convert.ToHexString(algorithm.ComputeHash(stream));
        }
        viewsHash??=LoadedHash("HerosAdventureCoop.Views");
        gameUiHash??=LoadedHash("HerosAdventureCoop.GameUi");
        var bar=Find("CoopUi.Battle/JoinActionBar");
        return new {Visible=(bool)bar,Width=Screen.width,Height=Screen.height,ViewsHash=viewsHash,GameUiHash=gameUiHash,Bar=Describe(bar),Stash=Describe(Find("CoopUi.Stash/SafeArea/StashWindow")),Notices=Notices(),SizeRequest=sizeResult,SizeObserved=sizeObserved,StockButton=stockResult,StockOpen=stockOpen,Clicks};
    }
    internal static void ObserveOutcome(string terminal){}
    internal static void ClickWait()=>throw new InvalidOperationException("Use the real Join choice bar");
    internal static bool ClickChoice(string ticket,string choice)
    {
        if(Environment.UserName!="HeroJoin")throw new InvalidOperationException("Join pointer required");
        var response=Path.Combine(folder,"ui-click-done");
        var request=Path.Combine(folder,"ui-click-request");
        if(requested)
        {
            if(!File.Exists(response))return false;
            var ok=File.ReadAllText(response);File.Delete(response);requested=false;
            if(ok!=serial.ToString())throw new InvalidOperationException("Click failed: "+ok);
            Clicks++;
            if(selection!=null && selection.EndsWith(" confirm",StringComparison.Ordinal))selection=null;
        }
        var bar=Find("CoopUi.Battle/JoinActionBar");if(!bar)return false;
        var buttons=Buttons(bar);var target=buttons.FirstOrDefault(b=>b.name=="Choice_"+choice && b.IsInteractable());
        if(selection==ticket+" choice" && target)
        {
            target=buttons.FirstOrDefault(b=>b.name=="Confirm" && b.IsInteractable());
            if(!target)return false;
            selection=ticket+" confirm";
        }
        else if(target)selection=ticket+" choice";
        else {target=buttons.FirstOrDefault(b=>b.name=="NextChoice" && b.IsInteractable());selection=null;}
        if(!target)return false;
        var pos=Center(target);serial++;
        var data=new {PID=Environment.ProcessId,Serial=serial,X=(int)Math.Round(pos.x),Y=(int)Math.Round(Screen.height-pos.y),Control=target.name,Ticket=ticket,Width=Screen.width,Height=Screen.height};
        var tmp=request+".tmp";File.WriteAllText(tmp,JsonSerializer.Serialize(data));File.Move(tmp,request);requested=true;
        return target.name=="Confirm";
    }
}
