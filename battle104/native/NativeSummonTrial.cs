using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using BepInEx;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.QA;

// Disposable guest bot only. The game and the co-op release never load this source.
internal static class NativeSummonTrial
{
    private sealed class Proof
    {
        public string Role { get; set; }
        public int Writer { get; set; }
        public int PersonalId { get; set; }
        public int Template { get; set; }
        public string Build { get; set; }
        public string Descriptor { get; set; }
    }

    private static Guid triedEncounter;
    private static BattleActor trialActor;
    private static GameCharacterInstance detached;
    internal static Action<string,GameCharacterInstance,BattleActor> TrialStage {get;set;}
    private static int initialRegistry, initialCounter, initialParty;
    private static void Guard(string role)
    {
        if (!GameCharacterManager.HasInstance || !PlayerTeamManager.HasInstance)
            throw new InvalidOperationException("Loaded character and team managers required");
        if (HerosAdventureCoop.Net.CoopNetworkRuntime.Active?.AllowNonLoopback == true)
            return;
        bool networked = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
            n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0);
        bool matchingRole = Environment.UserName == "Hero" + role &&
            string.Equals(Paths.GameRootPath, @"C:\HeroDual\" + role, StringComparison.OrdinalIgnoreCase);
        bool desktopScope = matchingRole &&
            string.Equals(Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE"), "1", StringComparison.Ordinal);
        bool sandboxScope = Directory.Exists(@"C:\Users\WDAGUtilityAccount");
        if (!matchingRole || (!desktopScope && (networked || !sandboxScope)))
            throw new InvalidOperationException("Disposable offline guest and loaded role required");
    }

    private static string CombatBuild(GameCharacterInstance c)
    {
        var skills = new List<string>();
        var kungfu = c.KungfuInstances;
        if (kungfu != null) for (int i = 0; i < kungfu.Count; i++)
            skills.Add($"{kungfu[i].TempleteUid}/{kungfu[i].Level}");
        skills.Sort(StringComparer.Ordinal);
        var gear = new List<string>();
        if (c.EquipSlot != null) foreach (var pair in c.EquipSlot)
            if (pair.Value != null) gear.Add($"{(int)pair.Key}/{pair.Value.TempleteId}");
        gear.Sort(StringComparer.Ordinal);
        return JsonSerializer.Serialize(new { c.TempleteUid, c.Level, c.CurHp, c.CurEp, c.ActivedInternalKungfuId,
            c.ActivedUniqueKungfuId, c.Avatar, Skills = skills, Gear = gear });
    }

    // Only the QA evidence file receives individual property values. The wire carries a digest.
    private static object PropEvidence(GameCharacterInstance c)
    {
        SortedDictionary<string,int[]> Rows(Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppSystem.Decimal> source)
        {
            var result = new SortedDictionary<string,int[]>(StringComparer.Ordinal);
            if (source == null) return result;
            if (source.Count > 512) throw new InvalidDataException("Property evidence exceeds fixture limit");
            foreach (var entry in source)
            {
                var b = Il2CppSystem.Decimal.GetBits(entry.Value);
                result.Add(entry.Key, new [] {b[0], b[1], b[2], b[3]});
            }
            return result;
        }
        var buffs=new List<string>();
        var active=c.buffLib?.buffInstances;
        if(active!=null)
        {
            if(active.Count>256)throw new InvalidDataException("Too many buffs for comparison");
            for(int i=0;i<active.Count;i++)
            {
                var b=active[i];
                if(b!=null && b.IsValid)buffs.Add(b.dataId);
            }
        }
        buffs.Sort(StringComparer.Ordinal);
        return new { Origin = Rows(c.m_originProps), Addition = Rows(c.m_additionProps),
            Kungfu = Rows(c.m_kungfuModifiedProps), Gear = Rows(c.m_equipModifiedProps),
            Temporary=Rows(c.m_temporaryProps), BuffStats=Rows(c.buffLib?.buffStats), ActiveBuffs=buffs,
            NativeSources=NativeSources(c), External=ExternalEvidence(c) };
    }

    private static object ExternalEvidence(GameCharacterInstance c)
    {
        var lib=c.buffLib;
        var rows=new List<object>();
        var external=lib?.externalBuffLibs;
        if(external?.Count>20)throw new InvalidDataException("External buff evidence exceeds fixture bound");
        if(external!=null)foreach(var other in external)
        {
            if(other==null || other.buffInstances?.Count>128)continue;
            var names=new List<string>();
            var details=new List<object>();
            if(other.buffInstances!=null)foreach(var b in other.buffInstances)
            {
                if(b==null || !b.IsValid || b.Templete==null)continue;
                names.Add(b.Templete.Uid+"/"+b.dataId);
                if(b.Templete.Uid is GuestStarterLoadout.StaminaUid or GuestStarterLoadout.ExtremeUid)
                    details.Add(new { b.dataId, Stack=GuestStarterLoadout.Exact(b.stack), Authored=GuestStarterLoadout.IsStaminaAsset(b.Templete),
                        Tick=b.Templete.TickType.ToString(), TeamRef=b.Templete.TeammateBuff!=null,
                        Values=Enumerable.Range(0,3).Select(i=>GuestStarterLoadout.Exact(b.GetContinousEffectValue(i))).ToArray() });
            }
            rows.Add(new { Names=names, Stamina=details, Values=GuestStarterLoadout.StaminaKeys.Select(k=>GuestStarterLoadout.Exact(other.GetState(k,false,true))).ToArray() });
        }
        return new {Stamina=GuestStarterLoadout.HasStaminaContext(c), NativeStaminaName=PlayerTeamManager.Instance.GetStaminaBuffName(),
            Libraries=rows, Own=GuestStarterLoadout.StaminaKeys.Select(k=>GuestStarterLoadout.Exact(lib.GetState(k,false,true))).ToArray(),
            Full=GuestStarterLoadout.StaminaKeys.Select(k=>GuestStarterLoadout.Exact(lib.GetState(k,true,true))).ToArray()};
    }

    private static object NativeSources(GameCharacterInstance c)
    {
        static decimal Exact(Il2CppSystem.Decimal value)
        {
            var bits = Il2CppSystem.Decimal.GetBits(value);
            return new decimal(new[] {bits[0],bits[1],bits[2],bits[3]});
        }
        var readings = new SortedDictionary<string,object>(StringComparer.Ordinal);
        foreach (GameCharacterInstance.FinalPropSource source in Enum.GetValues(typeof(GameCharacterInstance.FinalPropSource)))
        {
            var keys = new SortedDictionary<string,object>(StringComparer.Ordinal);
            foreach (var key in new[] {"防御","轻功"})
            {
                var self = new Il2CppSystem.Decimal(0);
                var equipment = new Il2CppSystem.Decimal(0);
                c.GetCharacterPropBySelfAndEquip(key, ref self, ref equipment, source);
                decimal Real(string suffix) => Exact(c.GetCharacterRealPropAsDecimal(key + suffix, source));
                keys[key] = new { Self=Exact(self), Equipment=Exact(equipment), Base=Real(""),
                    Percent=Real("%"), SelfPercent=Real("%s"), EquipmentPercent=Real("%e"),
                    Lower=Real("下限"), Upper=Real("上限"), Final=c.GetFinalProp(key,source,true),
                    Decimal=Exact(c.GetFinalPropAsDecimal(key,source,true)), Alternate=c.GetFinalProp(key,source,false) };
            }
            readings[source.ToString()] = keys;
        }
        return readings;
    }

    internal static string JoinProof()
    {
        Guard("Join");
        var player = PlayerTeamManager.Instance.PlayerDataInstance;
        if (!player.IsMainCharacter || !RoamingManager.IsRoamingMode || player.TempleteUid <= 0)
            throw new InvalidOperationException("The actual roaming Join player is required");
        return JsonSerializer.Serialize(new Proof { Role = "Join", Writer = Environment.ProcessId, PersonalId = player.InstanceId,
            Template = player.TempleteUid, Build = CombatBuild(player), Descriptor = GuestCombatDescriptor.For(player) });
    }

    internal static string Materialize(string authenticatedDescriptor, string authenticatedStarter = "", string localRole = "Host")
    {
        Guard(string.IsNullOrEmpty(localRole) ? "Host" : localRole);
        Guid currentEncounter = HerosAdventureCoop.Battle.CandidateBattleIdentity.Native;
        if ((currentEncounter != Guid.Empty && triedEncounter == currentEncounter) ||
            authenticatedDescriptor == null || authenticatedDescriptor.Length > 75 ||
            !Regex.IsMatch(authenticatedDescriptor, @"\A[1-9][0-9]{0,9}:[0-9A-F]{64}\z", RegexOptions.CultureInvariant) ||
            !int.TryParse(authenticatedDescriptor.Split(':')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int template))
            throw new InvalidOperationException("Trial already spent or invalid authenticated donor");
        WildLoadout.Snapshot wildLoadout = null;
        bool useWild = HerosAdventureCoop.Battle.CandidateEncounter.Normal && WildLoadout.TryParse(authenticatedStarter, out wildLoadout);
        bool useStarter = !useWild && !string.IsNullOrEmpty(authenticatedStarter);
        if (useWild && template != wildLoadout.Template)
            throw new InvalidDataException("Wild loadout template does not match authenticated donor");
        if (useStarter && (template!=GuestStarterLoadout.Template || !GuestStarterLoadout.Valid(authenticatedStarter)))
            throw new InvalidDataException("Invalid starter envelope");
        var manager = BattleManager.instance;
        if (!manager && BattleManager.HasInstance) manager = BattleManager.Instance;
        var ct = BattleControl.instance;
        var actor = manager ? manager.ActorInAction : null;
        if (!manager || !ct || RoamingManager.IsRoamingMode ||
            (!BattleManager.isFriendlyDuel && !HerosAdventureCoop.Battle.CandidateEncounter.Normal) ||
            BattleManager.isStoryBattle || manager.isBattleFinished || !ct.CouldInteractive() ||
            ((int)ct.actorControlState != 0 && (int)ct.actorControlState != 1) ||
            actor?.info?.characterInstance?.IsMainCharacter != true || actor.isAI ||
            actor.battleTeam != BattleTeamEnum.Player) throw new InvalidOperationException("Expected manually controlled Host in friendly duel and independent donor");
        var roster = HerosAdventureCoop.Battle.NativeDefenceWitness.CombatRoster(manager);
        bool rosterOk = false;
        bool isFriendlyDuel = BattleManager.isFriendlyDuel && !HerosAdventureCoop.Battle.CandidateEncounter.Normal;
        if (roster != null)
        {
            if (isFriendlyDuel)
            {
                rosterOk = roster.Count == 2 && Enumerable.Range(0, roster.Count).Any(i =>
                    roster[i]?.info?.characterInstance != null && roster[i].battleTeam == BattleTeamEnum.Enemy &&
                    HerosAdventureCoop.Battle.CandidateEncounter.AllowedEnemy(roster[i].info.characterInstance.InstanceId, roster[i].info.characterInstance.TempleteUid));
            }
            else if (roster.Count >= 2 && roster.Count <= 11)
            {
                int aliveEnemies = 0;
                bool allClassA = true;
                for (int i = 0; i < roster.Count; i++)
                {
                    var foe = roster[i];
                    var c = foe?.info?.characterInstance;
                    if (c == null || foe.battleTeam != BattleTeamEnum.Enemy || !foe.IsAlive) continue;
                    aliveEnemies++;
                    var t = c.Templete;
                    if (t == null ||
                        !HerosAdventureCoop.Battle.CandidateEncounter.AllowedNormalEnemy(c.InstanceId, c.TempleteUid) ||
                        WildEncounter.NativeReason(c.TempleteUid, t.NpcType.ToString(), t.IsUnique, t.HasBossIndicator, t.SurviveInInstantBattle) != null)
                    {
                        allClassA = false;
                        break;
                    }
                }
                rosterOk = aliveEnemies > 0 && allClassA;
            }
        }
        if (!rosterOk)
            throw new InvalidOperationException("Trial requires the precise resident from the active native duel");
        var chars = GameCharacterManager.Instance;
        var save = chars.SaveData;
        initialRegistry = save.createdCharacter.Count;
        initialCounter = save.createdInstanceCount;
        initialParty = PlayerTeamManager.Instance.TeamSize;
        // Resolve a flanking open battle tile near Host at a fair engagement distance to enemies.
        bool isInstantBattle = (int)BattleManager.curBattleMode == 1;
        var cells = manager.GetEmptyTileByDist(actor.actorPositionInt, 1, isFriendlyDuel ? 1 : 2, null, false);
        var space = new List<Vector3Int>();
        var spaceMeta = new List<(int X, int Y, bool InZone)>();
        if (cells != null) foreach (var cell in cells)
        {
            if (manager.GetActorOnTile(cell) != null || MapManager.Instance.IsBlock(cell)) continue;
            bool inZone = !isInstantBattle;
            if (isInstantBattle)
            {
                try { inZone = manager.IsBattleZone(cell); } catch { inZone = true; }
            }
            space.Add(cell);
            spaceMeta.Add((cell.x, cell.y, inZone));
        }
        if (space.Count == 0) throw new InvalidOperationException("No verified adjacent native battle tile");
        var enemyCoords = new List<(int X, int Y)>();
        BattleActor firstAliveEnemy = null;
        for (int i = 0; i < roster.Count; i++)
        {
            var r = roster[i];
            if (r != null && r.battleTeam == BattleTeamEnum.Enemy && r.IsAlive)
            {
                firstAliveEnemy ??= r;
                enemyCoords.Add((r.actorPositionInt.x, r.actorPositionInt.y));
            }
        }
        int chosenIdx = isFriendlyDuel
            ? space.IndexOf(space.OrderBy(v => v.x).ThenBy(v => v.y).First())
            : WildEncounter.SelectFlankingSpawnIndex(actor.actorPositionInt.x, actor.actorPositionInt.y, spaceMeta, enemyCoords, isInstantBattle);
        var position = space[Math.Max(0, chosenIdx)];
        triedEncounter = currentEncounter;
        TrialStage?.Invoke("Before",null,null);
        // Both stock summon branches use forceInstanceId=-1 and isPernament=false.
        detached = chars.CreateCharacter(template, -1, false, -1, -1);
        if (detached == null) throw new InvalidOperationException("Transient template factory returned null");
        string actual = GuestCombatDescriptor.For(detached);
        bool matches = actual == authenticatedDescriptor;
        if (save.createdCharacter.Count != initialRegistry || save.createdInstanceCount != initialCounter ||
            save.createdCharacter.ContainsKey(detached.InstanceId) || PlayerTeamManager.Instance.TeamSize != initialParty)
            throw new InvalidDataException("Native template factory affected a persistent identity");
        StarterProjection.WildHydrationSummary wildSummary = default;
        if (useWild)
        {
            matches = StarterProjection.TryPrepareWild(detached, authenticatedStarter, out wildSummary);
            if (!matches)
                return JsonSerializer.Serialize(new { Status = "HELD_WILD_MISMATCH", template, Registry = save.createdCharacter.Count, Party = PlayerTeamManager.Instance.TeamSize });
        }
        else if (useStarter)
        {
            string donor=authenticatedStarter;
            bool learned=HerosAdventureCoop.Battle.CandidateBattleIdentity.LearnedLoadout!=null;
            if(learned)
            {
                authenticatedStarter=LearnedDonor.Foundation(donor);
                if(authenticatedStarter==null)
                    return JsonSerializer.Serialize(new {Status="HELD_LEARNED_FOUNDATION",Donor=donor});
            }
            matches=StarterProjection.TryPrepare(detached,authenticatedStarter);
            object firstObservation=null;
            if (!matches)
            {
                firstObservation=new { Build=CombatBuild(detached), Properties=PropEvidence(detached), Effective=EffectiveRows(detached),
                    Starter=GuestStarterLoadout.For(detached) };
                var clean=StarterProjection.CleanCandidate(detached,authenticatedStarter,learned);
                if(clean!=null)
                {
                    detached=clean;
                    matches=StarterProjection.TryPrepare(detached,authenticatedStarter);
                    if(!matches)matches=StarterProjection.TryStamina(detached,authenticatedStarter,learned);
                }
            }
            if(matches && learned)
            {
                authenticatedStarter=donor;
                matches=StarterProjection.TryPrepare(detached,donor,true);
                if(!matches)return JsonSerializer.Serialize(new {Status="HELD_LEARNED_PROJECTION",Expected=donor,Actual=GuestStarterLoadout.For(detached,true)});
            }
            if (!matches)
                return JsonSerializer.Serialize(new { Status="HELD_STARTER_MISMATCH", template,
                    ExpectedStarter=authenticatedStarter, ActualStarter=GuestStarterLoadout.For(detached),
                    Actual=CombatBuild(detached), Properties=PropEvidence(detached), Traits=TraitRows(detached),
                    Force=(int)detached.InterForceType, Effective=EffectiveRows(detached), Registry=save.createdCharacter.Count,
                    FirstObservation=firstObservation,Clean=StarterProjection.LastCleanCreation,Stamina=StarterProjection.LastStamina,Party=PlayerTeamManager.Instance.TeamSize });
        }
        if (!matches) return JsonSerializer.Serialize(new { Status = "HELD_DONOR_MISMATCH", template, ExpectedDescriptor = authenticatedDescriptor, ActualDescriptor = actual, Actual = CombatBuild(detached), Properties = PropEvidence(detached), Registry = initialRegistry, Party = initialParty });
        for (int i = 0; i < roster.Count; i++)
            if (roster[i].info.characterInstance.InstanceId == detached.InstanceId)
                throw new InvalidDataException("Transient native actor ID already used");
        TrialStage?.Invoke("Detached",detached,null);
        var info = new BattleActorCreateInfo { characterInstance = detached, battleTeamEnum = BattleTeamEnum.Player,
            pos = position, dir = actor.actorDir, hasJumpInAnim = false };
        trialActor = manager.CreateBattleActor(info, true);
        if (trialActor != null)
        {
            if (WildEncounter.ShouldPromoteInstantActorInBattle((int)BattleManager.curBattleMode,
                HerosAdventureCoop.Battle.CandidateEncounter.Normal, trialActor.IsInBattle))
            {
                trialActor.IsInBattle = true;
                if (trialActor.battleActorProp != null)
                    trialActor.battleActorProp.isInBattle = true;
            }
            // Ensure full enemy AI visibility & pathing registration in BattleTeamDic, character cache, and instantBattleZone.
            try
            {
                var teamDic = manager.BattleTeamDic;
                if (teamDic != null && teamDic.ContainsKey(BattleTeamEnum.Player))
                {
                    var playerTeam = teamDic[BattleTeamEnum.Player];
                    if (playerTeam != null && playerTeam.Actors != null)
                    {
                        bool inTeamList = false;
                        for (int i = 0; i < playerTeam.Actors.Count; i++)
                            if (playerTeam.Actors[i]?.Pointer == trialActor.Pointer) { inTeamList = true; break; }
                        if (!inTeamList) playerTeam.JoinActor(trialActor);
                    }
                }
                if (manager.m_CachedCharacterToActorDict != null && !manager.m_CachedCharacterToActorDict.ContainsKey(detached))
                    manager.m_CachedCharacterToActorDict[detached] = trialActor;
                if (isInstantBattle && manager.instantBattleZone != null && !manager.instantBattleZone.Contains(position))
                    manager.instantBattleZone.Add(position);
            }
            catch { }
        }
        bool aiTargetable = false;
        if (trialActor != null && firstAliveEnemy != null)
        {
            try
            {
                var enemyTargets = manager.GetAllEnemies(firstAliveEnemy, false);
                if (enemyTargets != null)
                {
                    for (int i = 0; i < enemyTargets.Count; i++)
                        if (enemyTargets[i]?.Pointer == trialActor.Pointer) { aiTargetable = true; break; }
                }
            }
            catch { }
        }
        var postCombatRoster = HerosAdventureCoop.Battle.NativeDefenceWitness.CombatRoster(manager);
        var postRawRoster = manager.GetAllBattleActors(true);
        int expectedRoster = roster.Count + 1;
        int actualCombatRoster = postCombatRoster?.Count ?? -1;
        int actualRawRoster = postRawRoster?.Count ?? -1;
        bool trialNull = trialActor == null;
        bool ptrMatch = !trialNull && trialActor.info?.characterInstance?.Pointer == detached.Pointer;
        bool tileMatch = !trialNull && manager.GetActorOnTile(position)?.Pointer == trialActor.Pointer;
        bool combatCountMatch = actualCombatRoster == expectedRoster;
        int actualRegistry = save.createdCharacter.Count;
        bool registryMatch = actualRegistry == initialRegistry;
        bool inRegistry = save.createdCharacter.ContainsKey(detached.InstanceId);
        int actualCounter = save.createdInstanceCount;
        bool counterMatch = actualCounter == initialCounter;
        int actualParty = PlayerTeamManager.Instance.TeamSize;
        bool partyMatch = actualParty == initialParty;
        if (trialNull || !ptrMatch || !tileMatch || !combatCountMatch || !registryMatch || inRegistry || !counterMatch || !partyMatch)
        {
            var failures = new List<string>();
            if (trialNull) failures.Add("trialNull=true");
            if (!ptrMatch) failures.Add("ptrMatch=false");
            if (!tileMatch) failures.Add("tileMatch=false");
            if (!combatCountMatch) failures.Add($"combatRosterCount={actualCombatRoster}!=expected={expectedRoster}");
            if (!registryMatch) failures.Add($"registry={actualRegistry}!=initialRegistry={initialRegistry}");
            if (inRegistry) failures.Add("inRegistry=true");
            if (!counterMatch) failures.Add($"counter={actualCounter}!=initialCounter={initialCounter}");
            if (!partyMatch) failures.Add($"party={actualParty}!=initialParty={initialParty}");
            string trialInBattle = trialNull ? "null" : trialActor.IsInBattle.ToString();
            string trialTeam = trialNull ? "null" : trialActor.battleTeam.ToString();
            throw new InvalidDataException(
                $"Native attach invariant failed [{string.Join(", ", failures)}] " +
                $"(trialNull={trialNull}, ptrMatch={ptrMatch}, tileMatch={tileMatch}, combatRosterCount={actualCombatRoster}, expected={expectedRoster}, " +
                $"rawRosterCount={actualRawRoster}, trialInBattle={trialInBattle}, trialTeam={trialTeam}, " +
                $"registry={actualRegistry}/{initialRegistry}, inRegistry={inRegistry}, counter={actualCounter}/{initialCounter}, party={actualParty}/{initialParty})");
        }
        // Stock summon bookkeeping. LeaveBattle consults the second property when resolving casualties.
        var one=new Il2CppSystem.Decimal(1);
        trialActor.battleActorProp.SetTempProp("是战场召唤物",one);
        trialActor.battleActorProp.SetTempProp("战场召唤物死伤不影响本体",one);
        if ((int)trialActor.battleActorProp.GetTempProp("是战场召唤物")!=1 ||
            (int)trialActor.battleActorProp.GetTempProp("战场召唤物死伤不影响本体")!=1)
            throw new InvalidDataException("Native summon casualty isolation unavailable");
        int nativeHp=trialActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp);
        int nativeEp=trialActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep);
        if(useStarter && (!GuestStarterLoadout.TryParse(authenticatedStarter,out var verified) ||
            nativeHp!=verified.Hp || nativeEp!=verified.Ep || GuestStarterLoadout.For(detached,HerosAdventureCoop.Battle.CandidateBattleIdentity.LearnedLoadout!=null)!=authenticatedStarter))
            throw new InvalidDataException("Attached native resources or loadout changed; hold input");
        object projection=null;
        if(useStarter && HerosAdventureCoop.Battle.CandidateBattleIdentity.LearnedLoadout!=null)
        {
            var baseSkill=LearnedDonor.Find(detached,LearnedDonor.StarterId);
            var secondSkill=LearnedDonor.Find(detached);
            int maxHp=trialActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.HpMax);
            int maxEp=trialActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.EpMax);
            if(!GuestStarterLoadout.TryParse(authenticatedStarter,out var profile) ||
                baseSkill==null || secondSkill==null || secondSkill.Level!=LearnedDonor.AuthenticatedRank ||
                maxHp!=profile.Effective[0] || maxEp!=profile.Effective[1])
                throw new InvalidDataException("Attached skills or maximum resources differ from Join's profile");
            projection=new {CurrentHP=nativeHp,MaxHP=maxHp,CurrentEP=nativeEp,MaxEP=maxEp,
                Effective=EffectiveRows(detached),Skills=new[]{baseSkill,secondSkill}.Select(k=>new {
                    Id=k.TempleteUid,Rank=k.Level,Owner=k.GameCharacterInstance.Pointer.ToInt64(),
                    Instance=k.Pointer.ToInt64(),Cost=k.GetRealEpCost()}).ToArray(),
                GearModifiers=profile.Values.Where(kv=>kv.Key/32==3).Select(kv=>new {
                    Name=GuestStarterLoadout.Keys[kv.Key%32],ScaledBy10000=kv.Value}).ToArray()};
        }
        int nativeHpMax=trialActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.HpMax);
        int nativeEpMax=trialActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.EpMax);
        var allProps=GameCharacterInstance.FinalPropSource.All;
        int nativeAtk=detached.GetFinalProp("攻击",allProps,true);
        int nativeDef=detached.GetFinalProp("防御",allProps,true);
        int nativeHitPct=0, nativeDodgePct=0, nativeCritPct=0, nativeBlockPct=0, nativeComboPct=0, nativeQiSpd=0;
        try { nativeHitPct=(int)Math.Round(trialActor.battleActorProp.RateAccu*100f); } catch { }
        try { nativeDodgePct=(int)Math.Round(trialActor.battleActorProp.RateDodge*100f); } catch { }
        try { nativeCritPct=(int)Math.Round(trialActor.battleActorProp.RateCirt*100f); } catch { }
        try { nativeBlockPct=(int)Math.Round(trialActor.battleActorProp.RateParry*100f); } catch { }
        try { nativeComboPct=(int)Math.Round(GuestStarterLoadout.Exact(detached.GetFinalPropAsDecimal(CharacterPropStr.tecDoubleStrike,allProps,true))*100m); } catch { }
        try { nativeQiSpd=trialActor.battleActorProp.ActionRecSpeed; } catch { }
        TrialStage?.Invoke("Bound",detached,trialActor);
        var learnedInstance=LearnedDonor.Find(detached);
        return JsonSerializer.Serialize(new { Status = "ATTACHED_BOUNDED_MATCH", template,Projection=projection,
            ProjectedSkill=learnedInstance?.TempleteUid, ProjectedSkillLevel=learnedInstance?.Level,
            ProjectedSkillPointer=learnedInstance?.Pointer.ToInt64(), ProjectedOwnerPointer=detached.Pointer.ToInt64(),
            LocalActorId = detached.InstanceId, trialActor.isAI, Team = trialActor.battleTeam.ToString(), Count = roster.Count + 1,
            NativeX = trialActor.actorPositionInt.x, NativeY = trialActor.actorPositionInt.y, Registry = initialRegistry,
            Counter = initialCounter, Party = initialParty, DonorDescriptor = authenticatedDescriptor,
            Matched = useStarter ? authenticatedStarter : authenticatedDescriptor, NativeHp=nativeHp, NativeHpMax=nativeHpMax,
            NativeEp=nativeEp, NativeEpMax=nativeEpMax, NativeAtk=nativeAtk, NativeDef=nativeDef,
            NativeHitPct=nativeHitPct, NativeDodgePct=nativeDodgePct, NativeCritPct=nativeCritPct,
            NativeBlockPct=nativeBlockPct, NativeComboPct=nativeComboPct, NativeQiSpd=nativeQiSpd,
            LoadoutVersion=useWild ? wildSummary.Version : 0,
            Level=detached.Level, TraitsCount=detached.Traits?.Count ?? 0, EquipsCount=detached.EquipSlot?.Count ?? 0,
            SkillsCount=detached.KungfuInstances?.Count ?? 0, AiTargetable=aiTargetable,
            Clean=StarterProjection.LastCleanCreation,Stamina=StarterProjection.LastStamina });
    }

    private static int[] TraitRows(GameCharacterInstance c)
    {
        var t=c.Traits;
        return t==null ? Array.Empty<int>() : Enumerable.Range(0,t.Count).Select(i=>t[i]).OrderBy(x=>x).ToArray();
    }
    private static int[] EffectiveRows(GameCharacterInstance c) =>
        new [] {"生命","内力","攻击","防御","轻功","拳掌"}
            .Select(k=>c.GetFinalProp(k,GameCharacterInstance.FinalPropSource.All,true)).ToArray();

    internal static string Personal(string role)
    {
        Guard(role);
        if (!StoryManager.HasInstance) throw new InvalidOperationException("No native story manager");
        var c = PlayerTeamManager.Instance.PlayerDataInstance;
        var g = StoryManager.Instance.dataContainer?.initedObject?.GraphDataList;
        if (c == null || !c.IsMainCharacter || g == null || g.Count > 128)
            throw new InvalidOperationException("Native personal data unavailable or exceeds bounded fixture");
        var objectives = new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach (var row in g)
            objectives.Add(row.Key, row.Value == null ? "null" : JsonSerializer.Serialize(new { State = (int)row.Value.State, row.Value.noteActive }));
        return JsonSerializer.Serialize(new { Role = role, Pid = Environment.ProcessId, c.InstanceId, c.TempleteUid, c.Level,
            c.CurHp, c.CurEp, c.Avatar, Build = CombatBuild(c), Properties = PropEvidence(c), Descriptor = GuestCombatDescriptor.For(c),
            Starter=GuestStarterLoadout.For(c), Traits=TraitRows(c), Effective=EffectiveRows(c), Objectives = objectives });
    }

    internal static string After()
    {
        Guard("Host");
        if (triedEncounter == Guid.Empty || !RoamingManager.IsRoamingMode) throw new InvalidOperationException("Expected roaming after native battle exit");
        var data = GameCharacterManager.Instance.SaveData;
        return JsonSerializer.Serialize(new { Registered = detached != null && data.createdCharacter.ContainsKey(detached.InstanceId),
            Registry = data.createdCharacter.Count, RegistryBefore = initialRegistry, Counter = data.createdInstanceCount,
            CounterBefore = initialCounter, Party = PlayerTeamManager.Instance.TeamSize, PartyBefore = initialParty });
    }
}
