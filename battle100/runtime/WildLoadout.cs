using System;
using System.Collections.Generic;
using System.IO;

namespace HerosAdventureCoop;

// Compact real-character combat loadout ("W1." / "W2.") for Class A wild encounters when the
// player has progressed beyond the strict Level-1 starter fixture (S1/S2/S3).
// Fail-closed: rejects zero HP/HpMax, negative stats, malformed Base64, or non-canonical encodings.
internal static class WildLoadout
{
    internal const string Prefix = "W1.";
    internal const string PrefixV2 = "W2.";
    internal const int Limit = 950;
    internal const int MaxLimit = 1500;
    internal const int MaxTraits = 64;
    internal const int MaxGearV2 = 12;
    internal const int MaxSkillsV2 = 32;

    internal const byte SkillFlagActiveInternal = 1;
    internal const byte SkillFlagActiveUnique = 2;
    internal const byte SkillFlagInternal = 4;

    // Verified native core, martial & secondary combat property keys (keep order stable: wire contract).
    // Indices 0..15: integer base/martial stats.
    // Indices 16..22: decimal rate stats in basis points (0..20000 = 0.00%..200.00%).
    // Index 23: "额外伤害系数" signed basis points biased by +10000 (0..30000 = -100%..+200%).
    // Indices 24..25: integer Qi/ATB speed ("集气速度") and Move range ("移动").
    internal const byte CritStatIndex = 16;
    internal const byte HitStatIndex = 17;
    internal const byte DodgeStatIndex = 18;
    internal const byte ParryStatIndex = 19;
    internal const byte ComboStatIndex = 20;
    internal const byte CounterStatIndex = 21;
    internal const byte AntiCritStatIndex = 22;
    internal const byte ExtraDmgStatIndex = 23;
    internal const byte QiSpeedStatIndex = 24;
    internal const byte MoveStatIndex = 25;
    internal const int ExtraDmgBias = 10000;

    internal static readonly string[] CoreStatKeys = {
        "臂力", "体质", "敏捷", "悟性", "福缘",
        "拳掌", "御剑", "耍刀", "长兵", "短兵", "乐器", "暗器", "毒术", "医术", "武学常识", "实战能力",
        "暴击", "命中", "闪避", "格挡", "连击", "反击", "抗暴", "额外伤害系数", "集气速度", "移动"
    };

    internal sealed class Snapshot
    {
        internal int Version = 1;
        internal int Template;
        internal int Level;
        internal int Hp, HpMax, Ep, EpMax;
        internal int Attack, Defence, Lightness;
        internal int Force;
        internal int ActiveInternalKungfuId = -1;
        internal int ActiveUniqueKungfuId;
        internal readonly SortedDictionary<byte, int> CoreStats = new();
        internal readonly List<int> Traits = new();
        internal readonly List<(int Id, int Level)> Skills = new();
        internal readonly List<(int Slot, int ItemId)> Gear = new();
        internal readonly List<(int Id, int Level, byte Flags)> SkillsV2 = new();
        internal readonly List<(int Slot, int ItemId, int ForgeLevel)> GearV2 = new();
    }

    internal static bool Shape(Snapshot s)
    {
        if (s == null || s.Template <= 0 || s.Template > 9999999 ||
            s.Level < 1 || s.Level > 200 ||
            s.Hp < 1 || s.HpMax < 1 || s.Hp > 999999 || s.HpMax > 999999 ||
            s.Ep < 0 || s.EpMax < 1 || s.Ep > 999999 || s.EpMax > 999999 ||
            s.Attack < 0 || s.Attack > 999999 ||
            s.Defence < 0 || s.Defence > 999999 ||
            s.Lightness < 0 || s.Lightness > 999999 ||
            s.Force < 0 || s.Force > 3)
            return false;
        if (s.Version == 2) return ShapeV2(s);
        if (s.Version != 1 || s.Skills.Count > 12 || s.Gear.Count > 8)
            return false;
        foreach (var sk in s.Skills)
            if (sk.Id <= 0 || sk.Id > 9999999 || sk.Level < 1 || sk.Level > 20) return false;
        foreach (var g in s.Gear)
            if (g.Slot <= 0 || g.ItemId <= 0 || g.ItemId > 9999999) return false;
        return true;
    }

    private static bool ShapeV2(Snapshot s)
    {
        if (s.ActiveInternalKungfuId < -1 || s.ActiveInternalKungfuId > 9999999 ||
            s.ActiveUniqueKungfuId < 0 || s.ActiveUniqueKungfuId > 9999999 ||
            s.CoreStats.Count > CoreStatKeys.Length ||
            s.Traits.Count > MaxTraits ||
            s.GearV2.Count > MaxGearV2 ||
            s.SkillsV2.Count > MaxSkillsV2)
            return false;
        foreach (var kv in s.CoreStats)
            if (kv.Key >= CoreStatKeys.Length || kv.Value < 0 || kv.Value > 999999) return false;
        int lastTrait = 0;
        for (int i = 0; i < s.Traits.Count; i++)
        {
            int tid = s.Traits[i];
            if (tid <= lastTrait || tid > 9999999) return false;
            lastTrait = tid;
        }
        foreach (var g in s.GearV2)
            if (g.Slot <= 0 || g.ItemId <= 0 || g.ItemId > 9999999 || g.ForgeLevel < -1 || g.ForgeLevel > 100) return false;
        foreach (var sk in s.SkillsV2)
            if (sk.Id <= 0 || sk.Id > 9999999 || sk.Level < 1 || sk.Level > 20 || (sk.Flags & ~0x07) != 0) return false;
        return true;
    }

    internal static string Encode(Snapshot s)
    {
        if (s == null) return "";
        if (s.Version == 2) return EncodeV2(s);
        if (!Shape(s)) return "";
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(s.Template);
        w.Write((ushort)s.Level);
        w.Write(s.Hp);
        w.Write(s.HpMax);
        w.Write(s.Ep);
        w.Write(s.EpMax);
        w.Write(s.Attack);
        w.Write(s.Defence);
        w.Write(s.Lightness);
        w.Write((byte)s.Force);
        w.Write((byte)s.Skills.Count);
        foreach (var sk in s.Skills) { w.Write(sk.Id); w.Write((byte)sk.Level); }
        w.Write((byte)s.Gear.Count);
        foreach (var g in s.Gear) { w.Write(g.Slot); w.Write(g.ItemId); }
        string text = Prefix + Convert.ToBase64String(ms.ToArray());
        return text.Length <= Limit ? text : "";
    }

    internal static string EncodeV2(Snapshot s, int budget = MaxLimit)
    {
        if (s == null) return "";
        s.Version = 2;
        int cap = Math.Clamp(budget, 128, MaxLimit);
        if (!Shape(s)) return "";

        // Deterministically trim non-active overflow skills from the end if ever near the wire cap,
        // never dropping core stats, traits, equipment, active internal, or active unique skills.
        var skills = new List<(int Id, int Level, byte Flags)>(s.SkillsV2);
        while (true)
        {
            string encoded = SerializeV2Bytes(s, skills);
            if (encoded.Length <= cap) return encoded;
            int trimIdx = -1;
            for (int i = skills.Count - 1; i >= 0; i--)
            {
                if ((skills[i].Flags & (SkillFlagActiveInternal | SkillFlagActiveUnique)) == 0 && skills[i].Id != 40201)
                {
                    trimIdx = i;
                    break;
                }
            }
            if (trimIdx < 0) return "";
            skills.RemoveAt(trimIdx);
        }
    }

    private static string SerializeV2Bytes(Snapshot s, List<(int Id, int Level, byte Flags)> skills)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(s.Template);
        w.Write((ushort)s.Level);
        w.Write(s.Hp);
        w.Write(s.HpMax);
        w.Write(s.Ep);
        w.Write(s.EpMax);
        w.Write(s.Attack);
        w.Write(s.Defence);
        w.Write(s.Lightness);
        w.Write((byte)s.Force);
        w.Write(s.ActiveInternalKungfuId);
        w.Write(s.ActiveUniqueKungfuId);
        w.Write((byte)s.CoreStats.Count);
        foreach (var kv in s.CoreStats) { w.Write(kv.Key); w.Write(kv.Value); }
        w.Write((byte)s.Traits.Count);
        for (int i = 0; i < s.Traits.Count; i++) w.Write(s.Traits[i]);
        w.Write((byte)s.GearV2.Count);
        for (int i = 0; i < s.GearV2.Count; i++)
        {
            var g = s.GearV2[i];
            w.Write(g.Slot);
            w.Write(g.ItemId);
            w.Write((short)g.ForgeLevel);
        }
        w.Write((byte)skills.Count);
        for (int i = 0; i < skills.Count; i++)
        {
            var sk = skills[i];
            w.Write(sk.Id);
            w.Write((byte)sk.Level);
            w.Write(sk.Flags);
        }
        return PrefixV2 + Convert.ToBase64String(ms.ToArray());
    }

    internal static bool Valid(string text) => TryParse(text, out _);

    // Computes exact base-prop addition delta when a percent modifier (e.g., 生命% = -0.5 from 难度修正_0
    // or +0.2 from traits/internal kungfu) scales m_additionProps into GetFinalProp.
    internal static decimal ComputeStatCompensation(int desired, int current, decimal percentModifier)
    {
        int diff = desired - current;
        if (diff == 0) return 0m;
        decimal scale = 1m + percentModifier;
        if (scale < 0.1m) scale = 0.1m;
        decimal delta = diff / scale;
        return Math.Round(delta, 4, MidpointRounding.AwayFromZero);
    }

    internal static bool TryParse(string text, out Snapshot parsed)
    {
        parsed = null;
        if (string.IsNullOrEmpty(text)) return false;
        if (text.StartsWith(PrefixV2, StringComparison.Ordinal))
            return TryParseV2(text, out parsed);
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || text.Length > Limit)
            return false;
        try
        {
            byte[] raw = Convert.FromBase64String(text.Substring(Prefix.Length));
            using var ms = new MemoryStream(raw, false);
            using var r = new BinaryReader(ms);
            var s = new Snapshot
            {
                Version = 1,
                Template = r.ReadInt32(),
                Level = r.ReadUInt16(),
                Hp = r.ReadInt32(),
                HpMax = r.ReadInt32(),
                Ep = r.ReadInt32(),
                EpMax = r.ReadInt32(),
                Attack = r.ReadInt32(),
                Defence = r.ReadInt32(),
                Lightness = r.ReadInt32(),
                Force = r.ReadByte()
            };
            int sc = r.ReadByte();
            if (sc > 12) return false;
            for (int i = 0; i < sc; i++)
            {
                var sk = (r.ReadInt32(), (int)r.ReadByte());
                s.Skills.Add(sk);
                s.SkillsV2.Add((sk.Item1, sk.Item2, 0));
            }
            int gc = r.ReadByte();
            if (gc > 8) return false;
            for (int i = 0; i < gc; i++)
            {
                var g = (r.ReadInt32(), r.ReadInt32());
                s.Gear.Add(g);
                s.GearV2.Add((g.Item1, g.Item2, -1));
            }
            if (ms.Position != ms.Length || !Shape(s) || Encode(s) != text) return false;
            parsed = s;
            return true;
        }
        catch (EndOfStreamException) { return false; }
        catch (FormatException) { return false; }
    }

    private static bool TryParseV2(string text, out Snapshot parsed)
    {
        parsed = null;
        if (text.Length > MaxLimit) return false;
        try
        {
            byte[] raw = Convert.FromBase64String(text.Substring(PrefixV2.Length));
            using var ms = new MemoryStream(raw, false);
            using var r = new BinaryReader(ms);
            var s = new Snapshot
            {
                Version = 2,
                Template = r.ReadInt32(),
                Level = r.ReadUInt16(),
                Hp = r.ReadInt32(),
                HpMax = r.ReadInt32(),
                Ep = r.ReadInt32(),
                EpMax = r.ReadInt32(),
                Attack = r.ReadInt32(),
                Defence = r.ReadInt32(),
                Lightness = r.ReadInt32(),
                Force = r.ReadByte(),
                ActiveInternalKungfuId = r.ReadInt32(),
                ActiveUniqueKungfuId = r.ReadInt32()
            };
            int coreCount = r.ReadByte();
            if (coreCount > CoreStatKeys.Length) return false;
            for (int i = 0; i < coreCount; i++)
            {
                byte k = r.ReadByte();
                int v = r.ReadInt32();
                if (!s.CoreStats.TryAdd(k, v)) return false;
            }
            int traitCount = r.ReadByte();
            if (traitCount > MaxTraits) return false;
            for (int i = 0; i < traitCount; i++)
                s.Traits.Add(r.ReadInt32());
            int gearCount = r.ReadByte();
            if (gearCount > MaxGearV2) return false;
            for (int i = 0; i < gearCount; i++)
            {
                int slot = r.ReadInt32();
                int itemId = r.ReadInt32();
                int forge = r.ReadInt16();
                s.GearV2.Add((slot, itemId, forge));
                s.Gear.Add((slot, itemId));
            }
            int skillCount = r.ReadByte();
            if (skillCount > MaxSkillsV2) return false;
            for (int i = 0; i < skillCount; i++)
            {
                int id = r.ReadInt32();
                int lv = r.ReadByte();
                byte flags = r.ReadByte();
                s.SkillsV2.Add((id, lv, flags));
                s.Skills.Add((id, lv));
            }
            if (ms.Position != ms.Length || !Shape(s) || SerializeV2Bytes(s, s.SkillsV2) != text) return false;
            parsed = s;
            return true;
        }
        catch (EndOfStreamException) { return false; }
        catch (FormatException) { return false; }
    }
}
