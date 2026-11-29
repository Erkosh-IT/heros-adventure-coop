using System;
using System.Collections.Generic;
using WuLin;

namespace HerosAdventureCoop;

internal static class WildLoadoutCapture
{
    internal static string Local()
    {
        if (!PlayerTeamManager.HasInstance) return "";
        var c = PlayerTeamManager.Instance.PlayerDataInstance;
        return c != null && c.IsMainCharacter ? For(c) : "";
    }

    internal static string For(GameCharacterInstance c)
    {
        if (c == null || c.TempleteUid <= 0) return "";
        var all = GameCharacterInstance.FinalPropSource.All;
        int hpMax = c.GetFinalProp("生命", all, true);
        int epMax = c.GetFinalProp("内力", all, true);
        int atk = c.GetFinalProp("攻击", all, true);
        int def = c.GetFinalProp("防御", all, true);
        int lgt = c.GetFinalProp("轻功", all, true);
        int curHp = c.CurHp > 0 ? c.CurHp : hpMax;
        int curEp = c.CurEp >= 0 ? c.CurEp : epMax;
        int activeInternal = c.ActivedInternalKungfuId;
        int activeUnique = c.ActivedUniqueKungfuId;

        var s = new WildLoadout.Snapshot
        {
            Version = 2,
            Template = c.TempleteUid,
            Level = Math.Clamp(c.Level, 1, 200),
            Hp = Math.Clamp(curHp, 1, 999999),
            HpMax = Math.Clamp(hpMax, 1, 999999),
            Ep = Math.Clamp(curEp, 0, 999999),
            EpMax = Math.Clamp(epMax, 1, 999999),
            Attack = Math.Clamp(atk, 0, 999999),
            Defence = Math.Clamp(def, 0, 999999),
            Lightness = Math.Clamp(lgt, 0, 999999),
            Force = Math.Clamp((int)c.InterForceType, 0, 3),
            ActiveInternalKungfuId = activeInternal >= -1 && activeInternal <= 9999999 ? activeInternal : -1,
            ActiveUniqueKungfuId = activeUnique >= 0 && activeUnique <= 9999999 ? activeUnique : 0
        };

        static decimal ReadDec(GameCharacterInstance ch, string key, GameCharacterInstance.FinalPropSource src)
        {
            try
            {
                var bits = Il2CppSystem.Decimal.GetBits(ch.GetFinalPropAsDecimal(key, src, true));
                return bits != null && bits.Length == 4
                    ? new decimal(new[] { bits[0], bits[1], bits[2], bits[3] })
                    : 0m;
            }
            catch { return 0m; }
        }

        for (byte i = 0; i < WildLoadout.CritStatIndex; i++)
        {
            int val = c.GetFinalProp(WildLoadout.CoreStatKeys[i], all, true);
            if (val > 0) s.CoreStats[i] = Math.Min(val, 999999);
        }

        void CaptureRate(byte idx, string nativeKey, int maxBps = 20000)
        {
            decimal d = ReadDec(c, nativeKey, all);
            int bps = Math.Clamp((int)Math.Round(d * 10000m, MidpointRounding.AwayFromZero), 0, maxBps);
            s.CoreStats[idx] = bps;
        }
        CaptureRate(WildLoadout.CritStatIndex, CharacterPropStr.tecCrit, 10000);
        CaptureRate(WildLoadout.HitStatIndex, CharacterPropStr.tecPrec, 20000);
        CaptureRate(WildLoadout.DodgeStatIndex, CharacterPropStr.tecDodge, 10000);
        CaptureRate(WildLoadout.ParryStatIndex, CharacterPropStr.tecParry, 10000);
        CaptureRate(WildLoadout.ComboStatIndex, CharacterPropStr.tecDoubleStrike, 10000);
        CaptureRate(WildLoadout.CounterStatIndex, CharacterPropStr.tecCounterAttack, 10000);
        CaptureRate(WildLoadout.AntiCritStatIndex, CharacterPropStr.tecAntiCrit, 10000);
        {
            decimal extra = ReadDec(c, "额外伤害系数", all);
            int biased = Math.Clamp((int)Math.Round(extra * 10000m, MidpointRounding.AwayFromZero) + WildLoadout.ExtraDmgBias, 0, 30000);
            if (biased != WildLoadout.ExtraDmgBias) s.CoreStats[WildLoadout.ExtraDmgStatIndex] = biased;
        }
        {
            int qi = c.GetFinalProp("集气速度", all, true);
            if (qi > 0) s.CoreStats[WildLoadout.QiSpeedStatIndex] = Math.Min(qi, 9999);
            int mv = c.GetFinalProp("移动", all, true);
            if (mv > 0) s.CoreStats[WildLoadout.MoveStatIndex] = Math.Min(mv, 32);
        }

        var traits = c.Traits;
        if (traits != null)
        {
            var uniqueTraits = new SortedSet<int>();
            for (int i = 0; i < traits.Count; i++)
            {
                int tid = traits[i];
                if (tid > 0 && tid <= 9999999) uniqueTraits.Add(tid);
            }
            foreach (int tid in uniqueTraits)
            {
                if (s.Traits.Count >= WildLoadout.MaxTraits) break;
                s.Traits.Add(tid);
            }
        }

        var slots = c.EquipSlot;
        if (slots != null)
        {
            var sorted = new SortedDictionary<int, (int ItemId, int ForgeLevel)>();
            foreach (var kv in slots)
            {
                var item = kv.Value;
                if (item == null || item.TempleteId <= 0 || item.TempleteId > 9999999) continue;
                int forge = -1;
                try
                {
                    var modData = item.GetModifyData();
                    if (modData != null) forge = Math.Clamp(modData.forgeLevel, -1, 100);
                }
                catch { }
                sorted[(int)kv.Key] = (item.TempleteId, forge);
            }
            foreach (var kv in sorted)
            {
                if (s.GearV2.Count >= WildLoadout.MaxGearV2) break;
                s.GearV2.Add((kv.Key, kv.Value.ItemId, kv.Value.ForgeLevel));
                s.Gear.Add((kv.Key, kv.Value.ItemId));
            }
        }

        var skills = c.KungfuInstances;
        if (skills != null)
        {
            var collected = new List<(int Id, int Level, byte Flags)>();
            var seen = new HashSet<int>();
            for (int i = 0; i < skills.Count; i++)
            {
                var k = skills[i];
                if (k == null || k.TempleteUid <= 0 || k.TempleteUid > 9999999) continue;
                if (!seen.Add(k.TempleteUid)) continue;
                byte flags = 0;
                if (activeInternal > 0 && k.TempleteUid == activeInternal) flags |= WildLoadout.SkillFlagActiveInternal;
                if (activeUnique > 0 && k.TempleteUid == activeUnique) flags |= WildLoadout.SkillFlagActiveUnique;
                try
                {
                    if (k.Templete != null && k.Templete.KungfuType == KungfuType.Internal)
                        flags |= WildLoadout.SkillFlagInternal;
                }
                catch { }
                collected.Add((k.TempleteUid, Math.Clamp(k.Level, 1, 20), flags));
            }
            // Keep active internal, active unique, and external usable skills ahead of passive non-active internals.
            collected.Sort((a, b) =>
            {
                static int Priority((int Id, int Level, byte Flags) x)
                {
                    if ((x.Flags & WildLoadout.SkillFlagActiveInternal) != 0) return 0;
                    if ((x.Flags & WildLoadout.SkillFlagActiveUnique) != 0) return 1;
                    if ((x.Flags & WildLoadout.SkillFlagInternal) == 0) return 2;
                    return 3;
                }
                int cmp = Priority(a).CompareTo(Priority(b));
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });
            for (int i = 0; i < collected.Count && s.SkillsV2.Count < WildLoadout.MaxSkillsV2; i++)
            {
                s.SkillsV2.Add(collected[i]);
                s.Skills.Add((collected[i].Id, collected[i].Level));
            }
        }

        return WildLoadout.EncodeV2(s);
    }
}
