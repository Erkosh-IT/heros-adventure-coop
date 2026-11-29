namespace HerosAdventureCoop;

// Pure game-free roaming/battle/stash map eligibility policy (v37).
// Verified against Assembly-CSharp.dll: WuLin.MapManager.IsWorldMapID(Int32) / GetCurMapID().
internal static class CoopMapPolicy
{
    internal const int RemovedPlaceholderMap = 10190;

    internal static bool IsStandardRoamingMap(int mapId, bool isWorldMap) =>
        mapId > 0 && !isWorldMap && mapId != RemovedPlaceholderMap;

    internal static bool IsRoamingPresenceAllowed(int mapId, bool isWorldMap, bool isRoamingMode, bool isLoadingMap) =>
        !isLoadingMap && isRoamingMode && IsStandardRoamingMap(mapId, isWorldMap);

    internal static bool IsSameRoamingMap(int localMapId, bool localIsWorldMap, int remoteMapId) =>
        IsStandardRoamingMap(localMapId, localIsWorldMap) && remoteMapId == localMapId;

    internal static bool IsCoopBattleAllowed(int rmap, bool isWorldMap, bool isStory, int battleMode) =>
        IsStandardRoamingMap(rmap, isWorldMap) && !isStory && battleMode != 2;

    internal static bool IsLiveStashAllowed(int mapId, bool isWorldMap, bool isRoamingMode, bool isLoadingMap) =>
        IsRoamingPresenceAllowed(mapId, isWorldMap, isRoamingMode, isLoadingMap);

    // v40: Strict same-map battle join gate — initiator only invites/summons when peer is fresh
    // and on the exact same standard roaming map; receiver rejects any invite with mismatched rmap.
    internal static bool CanStartCoopEncounter(
        int hostMap,
        bool hostWorldMap,
        int? peerMap,
        bool peerFresh,
        int battleMode,
        bool isStory) =>
        IsCoopBattleAllowed(hostMap, hostWorldMap, isStory, battleMode) &&
        peerFresh && peerMap.HasValue && peerMap.Value == hostMap;

    internal static bool CanAcceptBattleInvite(
        int localMap,
        bool localWorldMap,
        bool isLoadingMap,
        int inviteRmap) =>
        !isLoadingMap &&
        IsStandardRoamingMap(localMap, localWorldMap) &&
        inviteRmap == localMap;
}

internal enum CoopMapMarkerMode
{
    Hidden = 0,
    LocalMap = 1,
    WorldMap = 2
}

internal static class CoopMapMarkerPolicy
{
    internal static CoopMapMarkerMode Evaluate(
        bool peerFresh,
        int? peerMap,
        int localMap,
        bool localIsWorldMap,
        bool localMapUiOpen,
        bool worldMapUiOpen)
    {
        if (!peerFresh || !peerMap.HasValue || peerMap.Value <= 0)
            return CoopMapMarkerMode.Hidden;
        if (worldMapUiOpen)
            return CoopMapMarkerMode.WorldMap;
        if (localMapUiOpen && CoopMapPolicy.IsSameRoamingMap(localMap, localIsWorldMap, peerMap.Value))
            return CoopMapMarkerMode.LocalMap;
        return CoopMapMarkerMode.Hidden;
    }
}

// Fail-closed loot item policy (mirrors StashItemPolicy bitmasks verified against ModShare.Runtime.dll WuLin.ItemType).
// Prevents quest/story/key/prop/map/special/chest/pet/unsellable items from being captured or synced to Guest.
internal static class CoopRewardItemPolicy
{
    internal const long EquipMask = 16351L;
    internal const long KungfuBookMask = 133677056L;
    internal const long ConsumeableEdibleMask = 1744830496L;
    internal const long ConsumeableMaterialMask = 4512531012386816L;
    internal const long ConsumeableRecipeMask = 70368744177664L;
    internal const long AllowedMask = EquipMask | KungfuBookMask | ConsumeableEdibleMask | ConsumeableMaterialMask | ConsumeableRecipeMask;

    internal const long MiscQuestBit = 281474976710656L;
    internal const long MiscPropBit = 562949953421312L;
    internal const long MiscMapMask = 1125900175278080L;
    internal const long ConsumeableSpecialBit = 35184372088832L;
    internal const long ConsumableChestMask = 9042383626829824L;
    internal const long EquipPetMask = 126100789566373888L;
    internal const long BlockedMask = MiscQuestBit | MiscPropBit | MiscMapMask | ConsumeableSpecialBit | ConsumableChestMask | EquipPetMask;

    internal static string CheckLootItem(int itemId, long itemTypeBits, int count, int price, bool isForbidden = false)
    {
        if (itemId <= 0) return "invalid-item-id";
        if (count <= 0) return "invalid-count";
        if (isForbidden) return "forbidden-item";
        if ((itemTypeBits & BlockedMask) != 0) return "blocked-quest-or-special-item";
        if ((itemTypeBits & AllowedMask) == 0) return "category-not-allowed";
        if (price <= 0) return "unsellable-plot-item";
        return null;
    }

    internal static bool IsAllowedLootItem(int itemId, long itemTypeBits, int count, int price, bool isForbidden = false) =>
        CheckLootItem(itemId, itemTypeBits, count, price, isForbidden) == null;
}

// Game-free encounter classification shared by the core (invitation gate) and the pilot (Host/Join).
// v37: Generalized beyond Lost Forest (1400) to ALL standard roaming locations (wild areas, villages, cities, dungeons)
// while failing closed on World Map, story battles, duel mode, and unique/boss/named/protected NPCs.
internal static class WildEncounter
{
    internal const int LostForestRoamingMap = 1400;
    internal const int ViperTemplate = 30009;   // 迷踪林蝮蛇
    internal const int BoarTemplate = 30008;    // 迷踪林野猪

    // Known Class B (unique/boss/pet/story/removed) templates that always fail closed even from snapshot-only checks.
    internal static bool IsBlockedClassBTemplate(int template) =>
        template <= 0 ||
        template == 40289 || // scripted unique viper
        template == 15003 || // boar boss
        template == 20841 || // named town doctor
        template == 30126 || // removed placeholder
        (template >= 40154 && template <= 40157); // pet/story templates

    // Kept for backward compatibility; v37 allows any non-blocked template whose native fields pass NativeReason.
    internal static bool IsClassATemplate(int template) => !IsBlockedClassBTemplate(template);

    // Snapshot-level gate: fail closed unless standard roaming map, non-blocked template, non-story, and non-duel battle mode.
    // Note: BattleManager.isFriendlyDuel stays true during BattleMode.Instant (1) wild fights,
    // so battleMode == 2 (BattleMode.Duel) is checked instead of isFriendlyDuel.
    internal static bool Supported(int roamingMap, int template, bool story, int battleMode, out string reason)
    {
        reason = null;
        if (story) reason = "story-battle";
        else if (battleMode == 2) reason = "duel-mode";
        else if (!CoopMapPolicy.IsStandardRoamingMap(roamingMap, false)) reason = "unsupported-roaming-map-" + roamingMap;
        else if (IsBlockedClassBTemplate(template)) reason = "template-not-class-a";
        return reason == null;
    }

    // Native-field gate evaluated on the Host against the live CharacterPoolData. null means eligible co-op enemy.
    // Blocks Player/Functional/Company NPCs, unique NPCs, bosses, and story-surviving NPCs on every map.
    internal static string NativeReason(
        int template,
        string npcType,
        bool isUnique,
        bool hasBossIndicator,
        bool surviveInInstantBattle = false)
    {
        if (IsBlockedClassBTemplate(template)) return "template-not-class-a";
        if (string.IsNullOrEmpty(npcType)) return "unknown-npc-type";
        if (npcType == "Player" || npcType == "Functional" || npcType == "Company")
            return "npcType-" + npcType;
        if (isUnique) return "isUnique";
        if (hasBossIndicator) return "hasBossIndicator";
        if (surviveInInstantBattle) return "surviveInInstantBattle";
        return null;
    }

    // Canonical combatant filter shared by BattleProbe, TrainingBattlePilot, NativeSummonTrial, and NativeDefenceWitness.
    // GetAllBattleActors(true) merges all 4 BattleTeamEnum lists (Player=0, Enemy=1, Allie=2, Neutral=3);
    // excluding Neutral/Allie bystanders and non-battle actors prevents roaming-map inflation in Lost Forest (1400).
    internal static bool IsCombatParticipant(int battleTeam, bool isInBattle, bool isDeadOnBattle) =>
        (battleTeam == 0 || battleTeam == 1) && (isInBattle || isDeadOnBattle);

    // BattleManager.CreateBattleActor (RVA 0xA16A9A-0xA16AAC) skips BattleActor.set_IsInBattle(true)
    // when curBattleMode == BattleMode.Instant (1), leaving summoned actors with IsInBattle == false
    // in Lost Forest wild encounters. Promote only those newly attached wild actors before verification.
    internal static bool ShouldPromoteInstantActorInBattle(int battleMode, bool isNormalWild, bool currentlyInBattle) =>
        isNormalWild && battleMode == 1 && !currentlyInBattle;

    // Selects a deterministic flanking/engagement tile near the Host so summoned actor -1 is not
    // consistently tucked behind the Host out of enemy AI reach, while preferring tiles inside instantBattleZone.
    internal static int SelectFlankingSpawnIndex(
        int hostX,
        int hostY,
        System.Collections.Generic.IReadOnlyList<(int X, int Y, bool InZone)> candidates,
        System.Collections.Generic.IReadOnlyList<(int X, int Y)> enemies,
        bool preferBattleZone)
    {
        if (candidates == null || candidates.Count == 0) return -1;
        int hostEnemyDist = int.MaxValue;
        if (enemies != null && enemies.Count > 0)
        {
            for (int e = 0; e < enemies.Count; e++)
            {
                int d = System.Math.Abs(hostX - enemies[e].X) + System.Math.Abs(hostY - enemies[e].Y);
                if (d < hostEnemyDist) hostEnemyDist = d;
            }
        }
        int bestIdx = 0;
        (int zonePen, int behindPen, int hostDist, int enemyDist, int x, int y) bestKey =
            (int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            int zonePen = (preferBattleZone && !c.InZone) ? 1 : 0;
            int hostDist = System.Math.Abs(c.X - hostX) + System.Math.Abs(c.Y - hostY);
            int enemyDist = 0;
            int behindPen = 0;
            if (enemies != null && enemies.Count > 0)
            {
                enemyDist = int.MaxValue;
                for (int e = 0; e < enemies.Count; e++)
                {
                    int d = System.Math.Abs(c.X - enemies[e].X) + System.Math.Abs(c.Y - enemies[e].Y);
                    if (d < enemyDist) enemyDist = d;
                }
                behindPen = enemyDist > hostEnemyDist ? 1 : 0;
            }
            var key = (zonePen, behindPen, hostDist, enemyDist, c.X, c.Y);
            if (key.CompareTo(bestKey) < 0)
            {
                bestKey = key;
                bestIdx = i;
            }
        }
        return bestIdx;
    }
}
