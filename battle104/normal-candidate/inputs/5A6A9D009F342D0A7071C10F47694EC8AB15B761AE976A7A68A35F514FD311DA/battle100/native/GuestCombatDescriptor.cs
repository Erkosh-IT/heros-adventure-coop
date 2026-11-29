using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WuLin;

namespace HerosAdventureCoop;

// Sample once at voluntary participation. No character creation or personal-state writes.
internal static class GuestCombatDescriptor
{
    internal static string Local()
    {
        if (!PlayerTeamManager.HasInstance) return "";
        var player = PlayerTeamManager.Instance.PlayerDataInstance;
        return player != null && player.IsMainCharacter ? For(player) : "";
    }

    internal static string For(GameCharacterInstance character)
    {
        if (character == null || character.TempleteUid <= 0) return "";
        var skills = new List<string>();
        var kungfu = character.KungfuInstances;
        if (kungfu == null || kungfu.Count > 128) return "";
        for (int i = 0; i < kungfu.Count; i++)
        {
            var k = kungfu[i];
            if (k == null) return "";
            skills.Add(k.TempleteUid.ToString(CultureInfo.InvariantCulture) + "/" + k.Level.ToString(CultureInfo.InvariantCulture));
        }
        skills.Sort(StringComparer.Ordinal);
        var gear = new List<string>();
        var equipment = character.EquipSlot;
        if (equipment == null || equipment.Count > 64) return "";
        foreach (var pair in equipment)
            if (pair.Value != null)
                gear.Add(((int)pair.Key).ToString(CultureInfo.InvariantCulture) + "/" + pair.Value.TempleteId.ToString(CultureInfo.InvariantCulture));
        gear.Sort(StringComparer.Ordinal);
        var values = new List<string>();
        bool Append(string source, Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppSystem.Decimal> map)
        {
            if (map == null) return true;
            if (map.Count > 512) return false;
            foreach (var pair in map)
            {
                if (pair.Key == null || pair.Key.Length > 256) return false;
                var bits = Il2CppSystem.Decimal.GetBits(pair.Value);
                if (bits == null || bits.Length != 4) return false;
                values.Add(JsonSerializer.Serialize(new object[] {source, pair.Key, bits[0], bits[1], bits[2], bits[3]}));
            }
            return true;
        }
        // Raw component maps avoid requesting gameplay recomputation on a detached object.
        if (!Append("origin", character.m_originProps) || !Append("addition", character.m_additionProps) ||
            !Append("kungfu", character.m_kungfuModifiedProps) || !Append("gear", character.m_equipModifiedProps)) return "";
        values.Sort(StringComparer.Ordinal);
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(new { Schema = 1, character.TempleteUid, character.Avatar, character.Level,
            character.CurHp, character.CurEp, character.ActivedInternalKungfuId, character.ActivedUniqueKungfuId, skills, gear, values });
        return character.TempleteUid.ToString(CultureInfo.InvariantCulture) + ":" + Convert.ToHexString(SHA256.HashData(data));
    }
}
