using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.QA;

// QA navigation only. The Host reads the stock walkability around this tiny interior.
// Both drivers still choose only a tile in their current native signed offer.
internal static class NativeRoute
{
    internal static object Read()
    {
        if(Environment.UserName!="HeroHost" || !BattleManager.HasInstance || !MapManager.HasInstance)return null;
        var m=BattleManager.Instance;
        if(!m || RoamingManager.IsRoamingMode || m.isBattleFinished)return null;
        var actors=m.GetAllBattleActors(true);
        if(actors==null || actors.Count!=3)return null;
        BattleActor foe=null;
        foreach(var a in actors)if(a?.info?.characterInstance?.InstanceId==20841)foe=a;
        if(foe==null)return null;
        var center=foe.actorPositionInt;
        var native=m.GetEmptyTileByDist(center,1,18,null,false);
        if(native==null || native.Count>750)return null;
        var cells=new HashSet<(int X,int Y)>();
        foreach(var v in native)if(v.z==center.z && !MapManager.Instance.IsBlock(v))cells.Add((v.x,v.y));
        foreach(var a in actors){var pos=a.actorPositionInt;if(a.battleTeam==BattleTeamEnum.Player)cells.Add((pos.x,pos.y));}
        return new {Target=20841,Enemy=new[]{center.x,center.y},Cells=cells.OrderBy(p=>p.Y).ThenBy(p=>p.X).Select(p=>new[]{p.X,p.Y}).ToArray()};
    }

    internal static Dictionary<(int X,int Y),int> Distances(string encounter,int target,int ex,int ey,(int X,int Y) ally)
    {
        if(target!=20841)return null;
        string path=@"C:\HeroSmoke\battle101-route-"+Guid.Parse(encounter).ToString("N")+".json";
        if(!File.Exists(path))throw new InvalidOperationException("Missing same-encounter QA route");
        using var doc=JsonDocument.Parse(File.ReadAllText(path));var r=doc.RootElement;
        if(r.GetProperty("Encounter").GetGuid()!=Guid.Parse(encounter) || r.GetProperty("Target").GetInt32()!=target)
            throw new InvalidOperationException("Wrong QA route");
        var cells=r.GetProperty("Cells").EnumerateArray().Select(x=>(x[0].GetInt32(),x[1].GetInt32())).ToHashSet();
        if(cells.Count>256)throw new InvalidOperationException("Unexpected fixture bounds");
        cells.Remove(ally);
        var cost=new Dictionary<(int X,int Y),int>();var frontier=new Queue<(int X,int Y)>();
        var neighbors=new (int,int)[]{(0,1),(1,0),(0,-1),(-1,0)};
        foreach(var (dx,dy) in neighbors){var p=(ex+dx,ey+dy);if(cells.Contains(p)){cost[p]=0;frontier.Enqueue(p);}}
        while(frontier.Count>0){
            var p=frontier.Dequeue();
            foreach(var (dx,dy) in neighbors){
                var n=(p.X+dx,p.Y+dy);
                if(cells.Contains(n) && cost.TryAdd(n,cost[p]+1))frontier.Enqueue(n);
            }
        }
        return cost;
    }
}
