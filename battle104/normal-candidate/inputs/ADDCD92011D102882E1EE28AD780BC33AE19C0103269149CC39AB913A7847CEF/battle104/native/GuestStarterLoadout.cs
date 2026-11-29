using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WuLin;

namespace HerosAdventureCoop;

// First-turn fixture schema. Every number on the wire has a fixed position or an allowlisted combat key.
internal static class GuestStarterLoadout
{
    internal const int Template = 100401;
    private const string Prefix = "S1.";
    internal const int StaminaUid = 18;
    internal const string StaminaName = "团队体力效果_6";
    internal const int ExtremeUid = 19;
    private const string ExtremeName = "团队体力效果_7";
    internal static decimal Penalty(int uid) => uid switch {18=>-.2m,19=>-.3m,_=>throw new InvalidDataException("Unknown fatigue asset")};
    internal static readonly string[] StaminaKeys = {"额外伤害系数","防御%","轻功%"};
    private const int Limit = 950;
    // Keep order stable: these indexes are a wire contract.
    internal static readonly string[] Keys = {
        "体质","内力","医术","实战能力","御剑","悟性","拳掌","攻击","敏捷","暗器","武学常识","毒术",
        "生命","短兵","福缘","乐器","耍刀","臂力","轻功","长兵","防御","粗布衣1多效果1" };
    private static readonly HashSet<string> Excluded = new(StringComparer.Ordinal) {
        "义气","仁德","信用","勇气","名声级别","名声经验","智慧","礼节","冲穴点数","隐藏武道红点",
        "能力_生存_探索","能力经验_生存_探索","能力经验_生存_识图" };
    internal sealed class Snapshot
    {
        internal int Hp, Ep, Force;
        internal int Fatigue;
        internal bool Stamina => Fatigue!=0;
        internal readonly List<int> Traits = new();
        // id = 32 * component (origin/addition/kungfu/equipment) + wire key. Scale = 1e-4.
        internal readonly SortedDictionary<byte,int> Values = new();
        internal readonly List<int> Effective = new();
    }
    private static readonly string[] EffectiveKeys = {"生命","内力","攻击","防御","轻功","拳掌"};
    internal static string Local()
    {
        if (!PlayerTeamManager.HasInstance) return "";
        var c = PlayerTeamManager.Instance.PlayerDataInstance;
        return c != null && c.IsMainCharacter ? For(c) : "";
    }

    internal static string For(GameCharacterInstance c, bool learned = false)
    {
        if (c == null || c.TempleteUid != Template || c.Level != 1 || c.Avatar != "100" ||
            c.ActivedInternalKungfuId != -1 || c.ActivedUniqueKungfuId != 0) return "";
        // S1 implies precisely these native template/level/skill/slot values. Refuse other builds.
        if (c.KungfuInstances == null || c.KungfuInstances.Count != (learned ? 2 : 1)) return "";
        bool starter=false, extra=false;
        for(int i=0;i<c.KungfuInstances.Count;i++)
        {
            var k=c.KungfuInstances[i];
            if(k==null || !LearnedDonor.Supports(k.TempleteUid,k.Level)) return "";
            if(k.TempleteUid==40201 && !starter && LearnedDonor.IsOwned(c,k,40201)) starter=true;
            else if(learned && k.TempleteUid==LearnedDonor.SkillId && !extra && LearnedDonor.IsOwned(c,k)) extra=true;
            else return "";
        }
        if(!starter || learned!=extra) return "";
        var slots = c.EquipSlot;
        if (slots == null) return "";
        var gear = new SortedDictionary<int,int>();
        foreach (var e in slots) if (e.Value != null) gear.Add((int)e.Key,e.Value.TempleteId);
        if (gear.Count != 2 || !gear.TryGetValue(4063,out var weapon) || weapon != 10001 ||
            !gear.TryGetValue(4096,out var armor) || armor != 12005) return "";
        var snap = new Snapshot { Hp=c.CurHp, Ep=c.CurEp, Force=(int)c.InterForceType };
        var traits = c.Traits;
        if (traits != null)
        {
            if (traits.Count > 16) return "";
            for (int i=0; i<traits.Count; i++) snap.Traits.Add(traits[i]);
            snap.Traits.Sort();
        }
        bool Add(int source, Il2CppSystem.Collections.Generic.Dictionary<string,Il2CppSystem.Decimal> map)
        {
            if (map == null) return true;
            if (map.Count > 96) return false;
            foreach (var e in map)
            {
                int index = Array.IndexOf(Keys,e.Key);
                if (index < 0) { if (Excluded.Contains(e.Key)) continue; return false; }
                var b = Il2CppSystem.Decimal.GetBits(e.Value);
                if (b == null || b.Length != 4) return false;
                decimal n = new decimal(new int[] {b[0],b[1],b[2],b[3]});
                if (Math.Abs(n) > 100000m) return false;
                decimal raw = n * 10000m;
                if (raw != decimal.Truncate(raw)) return false;
                snap.Values.Add((byte)(32*source+index),(int)raw);
            }
            return true;
        }
        if (!Add(0,c.m_originProps) || !Add(1,c.m_additionProps) || !Add(2,c.m_kungfuModifiedProps) ||
            !Add(3,c.m_equipModifiedProps)) return "";
        foreach(string key in EffectiveKeys)
            snap.Effective.Add(c.GetFinalProp(key, GameCharacterInstance.FinalPropSource.All, true));
        if (!Shape(snap)) return "";
        snap.Fatigue = ReadFatigue(c);
        if(snap.Fatigue<0 || learned && c.IsMainCharacter && !snap.Stamina)return "";
        if(snap.Stamina && !FatigueTotals(c,snap))return "";
        string encoded = Encode(snap);
        return encoded.Length <= Limit ? encoded : "";
    }

    internal static decimal Exact(Il2CppSystem.Decimal value)
    {
        var b=Il2CppSystem.Decimal.GetBits(value);
        return new decimal(new[] {b[0],b[1],b[2],b[3]});
    }

    internal static bool IsStaminaAsset(GameData.BuffData d)
    {
        if(d==null || d.Uid is not (StaminaUid or ExtremeUid) || d.UName!=(d.Uid==StaminaUid ? StaminaName : ExtremeName) || d.CouldDuplicate ||
            d.TickType.ToString()!="Infinite" || (int)d.TickType==3 ||
            d.ContinousEffect?.Length!=3 || (d.InstantEffect?.Length??0)!=0 || (d.EndRemoveEffect?.Length??0)!=0 ||
            (d.DynamicModifier?.Length??0)!=0 || (d.BattleAruas?.Length??0)!=0) return false;
        var teamRefs=d.TeammateBuff;
        if(teamRefs!=null && (teamRefs.Count!=0 || (teamRefs.refNames?.Count??0)!=0 || (teamRefs.cachedData?.Count??0)!=0))return false;
        for(int i=0;i<3;i++)
        {
            var e=d.ContinousEffect[i];
            if(e==null || e.key!=StaminaKeys[i] || e.dValues==null || e.dValues.Count!=1 || Exact(e.dValues[0])!=Penalty(d.Uid))return false;
        }
        return true;
    }

    // The transmitted values must come from one active authored buff in a native external library.
    // A numerical match of final health or combat statistics alone cannot produce S2.
    internal static bool HasStaminaContext(GameCharacterInstance c) => ReadFatigue(c)>0;

    // The two observed mood assets influence personal XP at most. They do not
    // contribute to the encounter actor's damage, defence, speed or resources.
    private static bool KnownMood(GameData.BuffData d)
    {
        if(d==null || d.Uid is not (23 or 24) || d.UName!=(d.Uid==23?"团队心情效果_3":"团队心情效果_4") ||
            d.CouldDuplicate || d.TickType.ToString()!="Infinite" || (d.InstantEffect?.Length??0)!=0 ||
            (d.EndRemoveEffect?.Length??0)!=0 || (d.DynamicModifier?.Length??0)!=0 || (d.BattleAruas?.Length??0)!=0)return false;
        var team=d.TeammateBuff;
        if(team!=null && (team.Count!=0 || (team.refNames?.Count??0)!=0 || (team.cachedData?.Count??0)!=0))return false;
        if(d.Uid==23)return (d.ContinousEffect?.Length??0)==0;
        if(d.ContinousEffect?.Length!=1)return false;
        var e=d.ContinousEffect[0];
        return e!=null && e.key=="击杀实战经验获得%" && e.dValues?.Count==1 && Exact(e.dValues[0])==-.2m;
    }

    private static int ReadFatigue(GameCharacterInstance c)
    {
        var lib=c?.buffLib;
        var external=lib?.externalBuffLibs;
        if(lib==null)return -1;
        if(external==null || external.Count==0)return 0;
        if(external.Count>20)return -1;
        int uid=0,moods=0;
        foreach(var other in external)
        {
            if(other==null || other.Pointer==lib.Pointer || other.buffInstances==null || other.buffInstances.Count>128)return -1;
            foreach(var b in other.buffInstances)
            {
                if(b==null || !b.IsValid || b.dataId==null)return -1;
                if(!b.dataId.StartsWith("团队体力效果_",StringComparison.Ordinal)){
                    if(++moods!=1 || !KnownMood(b.Templete) || b.dataId!=b.Templete.UName || Exact(b.stack)!=1m)return -1;
                    continue;
                }
                if(uid!=0 || !IsStaminaAsset(b.Templete) || b.Templete.UName!=b.dataId || Exact(b.stack)!=1m)return -1;
                uid=b.Templete.Uid;
                if(c.IsMainCharacter && (other.Pointer!=PlayerTeamManager.Instance.TeamBuffLib?.Pointer &&
                    other.Pointer!=PlayerTeamManager.Instance.TeamLeaderBuffLib?.Pointer))return -1;
                for(int i=0;i<3;i++) if(Exact(b.GetContinousEffectValue(i))!=Penalty(uid) ||
                    Exact(other.GetState(StaminaKeys[i],false,true))!=Penalty(uid))return -1;
            }
        }
        foreach(string key in StaminaKeys)
            if(Exact(lib.GetState(key,true,true))!=(uid==0 ? 0m : Penalty(uid)) || Exact(lib.GetState(key,false,true))!=0m)return -1;
        return uid;
    }

    // These are the verified native base values for this equipment/attribute family.
    // Individual skill rank affects attack and fists, not either of these bases.
    internal static int FatigueStat(int uid,int index) =>
        (int)((index==3 ? 202.5m : 100.5m)*(1m+Penalty(uid)));

    private static bool FatigueTotals(GameCharacterInstance c,Snapshot s)
    {
        var all=GameCharacterInstance.FinalPropSource.All;
        foreach(int i in new[]{3,4}){
            string key=EffectiveKeys[i];
            if(Exact(c.GetCharacterRealPropAsDecimal(key,all))!=(i==3?202.5m:100.5m) ||
                Exact(c.GetCharacterRealPropAsDecimal(key+"%",all))!=Penalty(s.Fatigue) ||
                s.Effective[i]!=FatigueStat(s.Fatigue,i))return false;
        }
        return true;
    }

    private static bool Shape(Snapshot s)
    {
        if (s.Hp < 1 || s.Hp > 20000 || s.Ep < 0 || s.Ep > 20000 || s.Force < 0 || s.Force > 3 ||
            s.Traits.Count > 16 || s.Values.Count == 0 || s.Values.Count > Keys.Length * 4 ||
            s.Effective.Count != EffectiveKeys.Length || s.Effective.Any(n => n < 0 || n > 100000)) return false;
        int last = -1;
        foreach (int id in s.Traits)
        {
            if (id <= last || id <= 0 || id > 9999999) return false;
            last=id;
        }
        foreach (var v in s.Values)
            if (v.Key / 32 > 3 || v.Key % 32 >= Keys.Length || Math.Abs((long)v.Value) > 1000000000L) return false;
        foreach (string key in new [] {"生命","内力","攻击","防御"})
            if (!s.Values.ContainsKey((byte)Array.IndexOf(Keys,key))) return false;
        return true;
    }

    internal static string Encode(Snapshot s)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Template); writer.Write((ushort)s.Hp); writer.Write((ushort)s.Ep); writer.Write((byte)s.Force);
        writer.Write((byte)s.Traits.Count); foreach (int id in s.Traits) writer.Write(id);
        foreach (int n in s.Effective) writer.Write(n);
        writer.Write((byte)s.Values.Count);
        foreach (var v in s.Values) { writer.Write(v.Key); writer.Write(v.Value); }
        if(s.Stamina) {writer.Write((byte)s.Fatigue); foreach(string key in StaminaKeys) writer.Write((short)(Penalty(s.Fatigue)*10000m));}
        return (s.Fatigue==ExtremeUid?"S3.":s.Stamina?"S2.":Prefix) + Convert.ToBase64String(stream.ToArray());
    }

    internal static bool Valid(string text) => TryParse(text, out _);
    internal static bool TryParse(string text,out Snapshot parsed)
    {
        parsed=null;
        if (text == null || text.Length > Limit) return false;
        int fatigue=text.StartsWith("S3.",StringComparison.Ordinal) ? ExtremeUid : text.StartsWith("S2.",StringComparison.Ordinal) ? StaminaUid : 0;
        if (fatigue==0 && !text.StartsWith(Prefix,StringComparison.Ordinal)) return false;
        try
        {
            var raw = Convert.FromBase64String(text.Substring(Prefix.Length));
            using var stream = new MemoryStream(raw,false);
            using var r = new BinaryReader(stream);
            if (r.ReadInt32() != Template) return false;
            var s = new Snapshot { Hp=r.ReadUInt16(),Ep=r.ReadUInt16(),Force=r.ReadByte() };
            int n=r.ReadByte(); if(n>16)return false;
            for(int i=0;i<n;i++)s.Traits.Add(r.ReadInt32());
            for(int i=0;i<EffectiveKeys.Length;i++)s.Effective.Add(r.ReadInt32());
            n=r.ReadByte(); if(n>Keys.Length*4)return false;
            for(int i=0;i<n;i++) if(!s.Values.TryAdd(r.ReadByte(),r.ReadInt32()))return false;
            if(fatigue!=0)
            {
                if(r.ReadByte()!=fatigue)return false;
                foreach(string key in StaminaKeys) if(r.ReadInt16()!=(short)(Penalty(fatigue)*10000m))return false;
                s.Fatigue=fatigue;
            }
            if(stream.Position!=stream.Length || !Shape(s) || Encode(s)!=text)return false;
            parsed=s;
            return true;
        }
        catch(EndOfStreamException){return false;}
        catch(FormatException){return false;}
    }
}
