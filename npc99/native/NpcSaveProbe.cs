using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BepInEx;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.QA;

internal static class NpcSaveProbe
{
    private static bool saveIssued, loadIssued;
    private const string Account="76561197960287930";
    private static string Hash(List<string> rows)
    {
        rows.Sort(StringComparer.Ordinal);
        using var contents=new MemoryStream();
        using var w=new BinaryWriter(contents,Encoding.UTF8,true);
        foreach(var row in rows)w.Write(row);
        w.Flush();
        return Convert.ToHexString(SHA256.HashData(contents.ToArray()));
    }
    private static string Encode(params object[] args)=>JsonSerializer.Serialize(args);
    private static int[] Ints(Il2CppSystem.Collections.Generic.List<int> xs)
    {
        if(xs==null)return null;var result=new int[xs.Count];
        for(int i=0;i<result.Length;i++)result[i]=xs[i];
        return result;
    }
    internal static string Read()
    {
        if(!StoryManager.HasInstance || !FactionManager.HasInstance || !PlayerTeamManager.HasInstance ||
            !GameCharacterManager.HasInstance)return "{}";
        var story=StoryManager.Instance.dataContainer?.initedObject;
        var factions=FactionManager.Instance.dataContainer?.initedObject;
        if(story==null || factions==null)return "{}";
        var tags=new List<string>();var graphs=new List<string>();var reputation=new List<string>();var relations=new List<string>();
        if(story.TagInt!=null)foreach(var kv in story.TagInt)tags.Add(Encode("int",kv.Key,kv.Value));
        if(story.TagString!=null)foreach(var tag in story.TagString)tags.Add(Encode("string",tag));
        if(story.ResultList!=null)foreach(var kv in story.ResultList)graphs.Add(Encode("outcomes",kv.Key,Ints(kv.Value)));
        if(story.GraphDataList!=null)foreach(var kv in story.GraphDataList)
        {
            var v=kv.Value;if(v==null){graphs.Add(Encode("null",kv.Key));continue;}
            var notes=new List<string>();
            if(v.note!=null)for(int i=0;i<v.note.Count;i++)notes.Add(v.note[i]);
            graphs.Add(Encode("graph",kv.Key,(int)v.State,v.noteActive,notes,v.LastPlayTime,v.OpenedTime,v.LimitQuaterFrom,
                v.TimeLimitSaveID,v.TimeLimitQuaterStart,Ints(v.choiceTurnOff)));
        }
        if(story.GraphHoldList!=null)foreach(var kv in story.GraphHoldList)graphs.Add(Encode("hold",kv.Key,Ints(kv.Value)));
        if(story.GraphTutorialList!=null)foreach(var kv in story.GraphTutorialList)graphs.Add(Encode("tutorial",kv.Key,Ints(kv.Value)));
        int loyalty=PlayerTeamManager.Instance.GetLoyalToFactionID();
        reputation.Add(Encode("loyalty",loyalty));
        if(factions.factions!=null)foreach(var kv in factions.factions)
        {
            if(kv.Value==null)continue;
            reputation.Add(Encode("fame",kv.Key,kv.Value.PlayerFameAsInt));
            if(kv.Value.relationWithOtherFaction!=null)foreach(var rel in kv.Value.relationWithOtherFaction)
                reputation.Add(Encode("faction-relation",kv.Key,rel.Key,rel.Value));
        }
        var candidates=new List<object>();
        var mapCounts=new SortedDictionary<int,int>(); var actors=new List<object>(); var roster=GameCharacterManager.Instance.GetAllCharacters();
        while(roster.MoveNext()){
            var c=roster.Current;if(c==null)continue;
            if(c.RelationShip!=null)foreach(var rel in c.RelationShip)relations.Add(Encode(c.InstanceId,rel.Key,rel.Value));
            int map=c.CurMapId;
            mapCounts.TryGetValue(map,out int found);mapCounts[map]=found+1;
            var tmpl=c.Templete;
            if(map>0 && !c.IsMainCharacter && tmpl!=null && (map>=1100 && map<=1109 || map==1301 || map==1400 || tmpl.NpcType.ToString()=="Neutual"))
                candidates.Add(new {Id=c.InstanceId,Template=c.TempleteUid,Name=c.FullName,Map=map,X=c.CurPos.x,Y=c.CurPos.y,
                    NpcType=tmpl.NpcType.ToString(),Graph=tmpl.InteractiveGraph,Schedule=tmpl.Schedul});
        }
        foreach(var actor in UnityEngine.Object.FindObjectsOfType<ActorViewElemenetAdapator>()){
            if(!actor || !actor.gameObject.activeInHierarchy)continue;
            var c=actor.CharacterInstance;if(c==null)continue;
            var g=actor.ViewPosOnRoamingMode;
            actors.Add(new {Id=c.InstanceId,Template=c.TempleteUid,Name=c.FullName,X=g.x,Y=g.y,Object=actor.name});
        }
        return JsonSerializer.Serialize(new {TagRows=tags.Count,TagDigest=Hash(tags),GraphRows=graphs.Count,GraphDigest=Hash(graphs),
            FactionRows=reputation.Count,FactionDigest=Hash(reputation),RelationRows=relations.Count,RelationDigest=Hash(relations),
            Loyalty=loyalty,FixtureRoster=candidates,MapCounts=mapCounts,ActorAdaptors=actors, Map=MapManager.HasInstance?MapManager.Instance.GetCurMapID():-1});
    }

    private static SaveManager.SaveDataInfo Slot(bool inside,int expectedMap)
    {
        string role=Environment.UserName switch {"HeroHost"=>"Host","HeroJoin"=>"Join",_=>null};
        string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        using var proc=Process.GetCurrentProcess();
        if(role==null || Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE")=="1" ||
           !File.Exists(@"C:\HeroSmoke\npc99.json") || !string.Equals(profile,@"C:\Users\Hero"+role,StringComparison.OrdinalIgnoreCase) ||
           Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT")!=profile ||
           !string.Equals(proc.MainModule.FileName,@"C:\HeroDual\"+role+@"\Wulin.exe",StringComparison.OrdinalIgnoreCase) ||
           !string.Equals(Paths.BepInExRootPath,@"C:\HeroDual\"+role+@"\BepInEx",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Expected isolated NPC QA role");
        string dir=Path.Combine(profile,"AppData","LocalLow","DefaultCompany","Wulin");
        if(!string.Equals(Path.GetFullPath(Application.persistentDataPath),dir,StringComparison.OrdinalIgnoreCase))throw new IOException("Unexpected native profile");
        string path=Path.Combine(dir,Account,"Save0");
        for(var p=new DirectoryInfo(path);p!=null;p=p.Parent)if(!p.Exists || p.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("Unavailable native path");
        var files=new DirectoryInfo(path).GetFileSystemInfos();
        if(files.Length!=16 || files.Any(f=>!(f is FileInfo) || f.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            !f.Name.StartsWith("SaveObject",StringComparison.Ordinal) || f.Extension!=".save"))throw new IOException("Unexpected disposable Save0");
        var manager=SaveManager.Instance;
        if(manager.IsSavingOrLoading || manager.isAskingBackup || GameManager.IsLoadingMap)return null;
        var list=manager.manualSaveDataInfos;SaveManager.SaveDataInfo found=null;
        if(list==null)return null;
        for(int i=0;i<list.Count;i++){
            var v=list[i];if(v==null || !v.isValid || v.saveIndex!=0 || v.FullPath!="Save0")continue;
            if(found!=null)throw new IOException("Multiple manual Save0 records");found=v;
        }
        if(found==null)return null;
        if(inside && found.mapId!=1301 && !NpcFixture.IsHouse(found.mapId) || !inside && found.mapId!=expectedMap)throw new IOException("Unexpected slot map");
        return found;
    }
    internal static void Save()=>Save(1107);
    internal static void Save(int expectedMap)
    {
        if(saveIssued || !SaveManager.HasInstance || !MapManager.HasInstance || !NpcFixture.IsHouse(expectedMap) || MapManager.Instance.GetCurMapID()!=expectedMap ||
            !RoamingManager.IsRoamingMode || !RoamingManager.PlayerIsControlable || RoamingManager.IsInStory || RoamingManager.PrepareToBattle ||
            (InteractiveUi.HasInstance() && InteractiveUi.IsActive()) || (NpcBigTalk.HasInstance() && NpcBigTalk.IsShowing()))
            throw new InvalidOperationException("Need stable idle house before a single native Save0");
        var slot=Slot(true,expectedMap)??throw new InvalidOperationException("Native Save0 unavailable");
        saveIssued=true;SaveManager.Instance.SaveManual(0,slot.overrideName??"",true);
    }
    internal static bool Load()=>Load(1107);
    internal static bool Load(int expectedMap)
    {
        if(!NpcFixture.IsHouse(expectedMap))throw new InvalidOperationException("Unsupported reload map");
        if(loadIssued || !GameManager.IsMainMenu() || !SaveManager.HasInstance)return false;
        var slot=Slot(false,expectedMap);if(slot==null)return false;
        loadIssued=true;GameManager.LoadGame(slot);return true;
    }
}
