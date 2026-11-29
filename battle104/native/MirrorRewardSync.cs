using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.Battle;

// Stage 4: Applies verified Class A encounter rewards and world mob despawns once per encounterId
// on the mirror peer after returning cleanly to roaming mode.
internal static class MirrorRewardSync
{
    private static readonly AppliedEncounterLedger ledger = new();
    private static readonly AppliedEncounterLedger vitalsLedger = new();

    internal static void ResetOnSaveLoad()
    {
        ledger.Clear();
        vitalsLedger.Clear();
    }

    internal static MirrorRewardSyncOutcome TryApply(
        Guid expectedEncounter,
        string rewardJson,
        ManualLogSource log,
        string terminalSnapshotJson = null,
        string outcome = "outcome:Win",
        bool skipSkillExpLog = false)
    {
        if (expectedEncounter == Guid.Empty) return MirrorRewardSyncOutcome.Skipped;
        if (!RoamingManager.HasInstance || !RoamingManager.IsRoamingMode ||
            !PlayerTeamManager.HasInstance || !GameCharacterManager.HasInstance)
            return MirrorRewardSyncOutcome.Deferred;
        if (string.IsNullOrEmpty(rewardJson))
        {
            TryApplyVitalsOnly(expectedEncounter, terminalSnapshotJson, outcome, log);
            return MirrorRewardSyncOutcome.Applied;
        }
        if (!MirrorRewardPayload.TryParse(rewardJson, out var payload, out var parseError))
        {
            log?.LogWarning($"REWARD SKIP encounter={expectedEncounter:N} reason=parse-failed:{parseError}");
            TryApplyVitalsOnly(expectedEncounter, terminalSnapshotJson, outcome, log);
            return MirrorRewardSyncOutcome.Skipped;
        }
        if (payload.Encounter != expectedEncounter)
        {
            log?.LogWarning($"REWARD SKIP encounter={expectedEncounter:N} reason=encounter-mismatch:{payload.Encounter:N}");
            return MirrorRewardSyncOutcome.Skipped;
        }
        int curMap = MapManager.HasInstance ? MapManager.Instance.GetCurMapID() : 0;
        var mapCheck = MirrorRewardPolicy.CheckRoamingMapReady(curMap, payload.RoamingMap);
        if (mapCheck == MirrorRewardSyncOutcome.Deferred)
            return MirrorRewardSyncOutcome.Deferred;
        if (mapCheck == MirrorRewardSyncOutcome.Skipped)
        {
            log?.LogWarning($"REWARD SKIP encounter={expectedEncounter:N} reason=rmap-mismatch:{curMap}!={payload.RoamingMap}");
            return MirrorRewardSyncOutcome.Skipped;
        }
        if (!ledger.TryMarkApplied(payload.Encounter))
        {
            log?.LogInfo($"REWARD DUP encounter={payload.Encounter:N}");
            return MirrorRewardSyncOutcome.Applied;
        }

        int killsApplied = 0;
        int killsSkipped = 0;
        var team = PlayerTeamManager.Instance;

        if (payload.Kills.Count > 0)
        {
            try
            {
                var mapChars = GameCharacterManager.Instance.GetAllCharacterByMapId(payload.RoamingMap, false, false);
                var sceneNpcs = UnityEngine.Object.FindObjectsOfType<global::Npc>();
                var usedInstances = new HashSet<int>();

                for (int k = 0; k < payload.Kills.Count; k++)
                {
                    var kill = payload.Kills[k];
                    if (WildEncounter.IsBlockedClassBTemplate(kill.TemplateUid))
                    {
                        killsSkipped++;
                        log?.LogInfo($"REWARD SKIP encounter={payload.Encounter:N} reason=template-not-class-a tmpl={kill.TemplateUid}");
                        continue;
                    }

                    GameCharacterInstance best = null;
                    int bestDist = int.MaxValue;
                    string nearestRejectReason = null;
                    int nearestRejectDist = int.MaxValue;

                    if (mapChars != null)
                    {
                        foreach (var c in mapChars)
                        {
                            if (c == null || c.TempleteUid != kill.TemplateUid || usedInstances.Contains(c.InstanceId))
                                continue;

                            int dist = Math.Abs(c.CurPos.x - kill.X) + Math.Abs(c.CurPos.y - kill.Y);
                            var tmpl = c.Templete;
                            bool isTeamOrPet = team.HasCharacterAsMember(c, true);
                            string reject = MirrorRewardPolicy.CheckMobCandidate(
                                c.TempleteUid,
                                c.IsAlive,
                                c.IsMainCharacter,
                                c.CurMapId,
                                payload.RoamingMap,
                                isTeamOrPet,
                                tmpl != null,
                                tmpl?.NpcType.ToString(),
                                tmpl == null || tmpl.IsUnique,
                                tmpl == null || tmpl.HasBossIndicator,
                                c.CouldAutoRespawn,
                                tmpl == null || tmpl.SurviveInInstantBattle);

                            if (reject != null)
                            {
                                if (dist < nearestRejectDist)
                                {
                                    nearestRejectDist = dist;
                                    nearestRejectReason = reject;
                                }
                                continue;
                            }

                            if (dist <= MirrorRewardPolicy.MaxMobMatchManhattan && dist < bestDist)
                            {
                                bestDist = dist;
                                best = c;
                            }
                        }
                    }

                    if (best != null)
                    {
                        usedInstances.Add(best.InstanceId);
                        best.SetAlive(false, best.CouldAutoRespawn);
                        DespawnSceneNpc(sceneNpcs, best.InstanceId, log);
                        killsApplied++;
                    }
                    else
                    {
                        killsSkipped++;
                        log?.LogInfo($"REWARD SKIP encounter={payload.Encounter:N} reason={nearestRejectReason ?? "no-matching-mob"} tmpl={kill.TemplateUid} pos=({kill.X},{kill.Y})");
                    }
                }
            }
            catch (Exception e)
            {
                log?.LogWarning($"REWARD SKIP encounter={payload.Encounter:N} reason=despawn-error:{e.GetBaseException().Message}");
            }
        }

        // v26: Apply authoritative HP/EP writeback BEFORE AddBattleExp/AddLivingExp so any native
        // level-up full HP/EP heal triggered by AddBattleExp is preserved instead of overwritten.
        string vitalsSummary = ApplyVitalsInternal(payload.Encounter, payload, terminalSnapshotJson, outcome, log);

        if (payload.BattleExp > 0)
        {
            try { team.AddBattleExp(payload.BattleExp, true); }
            catch (Exception e) { log?.LogWarning($"REWARD SKIP encounter={payload.Encounter:N} reason=bexp-error:{e.GetBaseException().Message}"); }
        }

        if (payload.LivingExp > 0)
        {
            try { team.AddLivingExp(payload.LivingExp, true); }
            catch (Exception e) { log?.LogWarning($"REWARD SKIP encounter={payload.Encounter:N} reason=lexp-error:{e.GetBaseException().Message}"); }
        }

        int kexpGranted = 0;
        if (payload.KungfuExp.Count > 0)
        {
            try
            {
                var mainChar = team.PlayerDataInstance;
                if (mainChar != null)
                {
                    for (int i = 0; i < payload.KungfuExp.Count; i++)
                    {
                        var ke = payload.KungfuExp[i];
                        if (ke.KungfuId <= 0 || ke.Exp <= 0) continue;
                        var kf = mainChar.GetKungfuById(ke.KungfuId);
                        if (kf == null || !kf.IsValid) continue;
                        kf.AddExp(ke.Exp);
                        kexpGranted += ke.Exp;
                        if (!skipSkillExpLog && LogDisplayer.HasInstance() && LogDisplayer.Instance != null)
                        {
                            try
                            {
                                string kfName = kf.Templete?.UName;
                                if (!string.IsNullOrEmpty(kfName))
                                    LogDisplayer.Instance.ShowLeftLog($"{kfName} +{ke.Exp} EXP");
                            }
                            catch { }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                log?.LogWarning($"REWARD SKIP encounter={payload.Encounter:N} reason=kexp-error:{e.GetBaseException().Message}");
            }
        }

        int itemsGranted = 0;
        if (payload.Items.Count > 0 || payload.Currencies.Count > 0)
        {
            try
            {
                var pack = new GameItemPack();
                bool hasContent = false;
                var itemTable = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>();
                for (int i = 0; i < payload.Items.Count; i++)
                {
                    var item = payload.Items[i];
                    var data = item.ItemId > 0 ? itemTable?.GetData(item.ItemId) : null;
                    string itemReject = data == null
                        ? "unknown-item-template"
                        : CoopRewardItemPolicy.CheckLootItem(item.ItemId, (long)data.Type, item.Count, data.Price);
                    if (itemReject != null)
                    {
                        log?.LogInfo($"REWARD SKIP-ITEM encounter={payload.Encounter:N} item={item.ItemId} count={item.Count} reason={itemReject}");
                        continue;
                    }
                    if (pack.AddItem(item.ItemId, item.Count, false))
                    {
                        itemsGranted += item.Count;
                        hasContent = true;
                    }
                }
                for (int i = 0; i < payload.Currencies.Count; i++)
                {
                    var cur = payload.Currencies[i];
                    if (cur.Amount > 0 && Enum.IsDefined(typeof(CurrencyType), cur.CurrencyType))
                    {
                        pack.ChangeCurrency((CurrencyType)cur.CurrencyType, cur.Amount, false);
                        hasContent = true;
                    }
                }
                if (hasContent)
                    team.PickupPack(pack, true, false, false, false, false);
            }
            catch (Exception e)
            {
                log?.LogWarning($"REWARD SKIP encounter={payload.Encounter:N} reason=pack-error:{e.GetBaseException().Message}");
            }
        }

        int moralsApplied = 0;
        if (payload.Morals.Count > 0)
        {
            for (int i = 0; i < payload.Morals.Count; i++)
            {
                try
                {
                    string key = payload.Morals[i];
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    team.ApplyMoralPreset(key, true);
                    moralsApplied++;
                }
                catch (Exception e)
                {
                    log?.LogWarning($"REWARD SKIP encounter={payload.Encounter:N} reason=moral-error:{e.GetBaseException().Message}");
                }
            }
        }

        log?.LogInfo($"REWARD APPLY encounter={payload.Encounter:N} killsApplied={killsApplied} killsSkipped={killsSkipped} bexp={payload.BattleExp} lexp={payload.LivingExp} kexp={kexpGranted} items={itemsGranted} morals={moralsApplied}{(string.IsNullOrEmpty(vitalsSummary) ? "" : " " + vitalsSummary)}");
        return MirrorRewardSyncOutcome.Applied;
    }

    internal static void TryApplyVitalsOnly(
        Guid expectedEncounter,
        string terminalSnapshotJson,
        string outcome,
        ManualLogSource log)
    {
        if (expectedEncounter == Guid.Empty) return;
        if (!RoamingManager.HasInstance || !RoamingManager.IsRoamingMode || !PlayerTeamManager.HasInstance)
        {
            log?.LogWarning($"VITALS SKIP encounter={expectedEncounter:N} reason=managers-not-ready");
            return;
        }
        ApplyVitalsInternal(expectedEncounter, null, terminalSnapshotJson, outcome, log);
    }

    private static string ApplyVitalsInternal(
        Guid encounter,
        MirrorRewardPayload rewardPayload,
        string terminalSnapshotJson,
        string outcome,
        ManualLogSource log)
    {
        if (encounter == Guid.Empty) return null;
        MirrorSnapshot termSnap = null;
        if (!string.IsNullOrEmpty(terminalSnapshotJson))
            MirrorSnapshot.TryParse(terminalSnapshotJson, out termSnap, out _);
        if (!MirrorVitalsPolicy.TryResolveGuestVitals(rewardPayload, termSnap, out int rawHp, out int rawEp, out string src))
            return null;
        if (!vitalsLedger.TryMarkApplied(encounter))
        {
            log?.LogInfo($"VITALS DUP encounter={encounter:N}");
            return null;
        }
        try
        {
            var mainChar = PlayerTeamManager.Instance.PlayerDataInstance;
            if (mainChar == null || !mainChar.IsMainCharacter) return null;
            int oldHp = mainChar.CurHp;
            int oldEp = mainChar.CurEp;
            var all = GameCharacterInstance.FinalPropSource.All;
            int maxHp = Math.Max(1, mainChar.GetFinalProp("生命", all, true));
            int maxEp = Math.Max(0, mainChar.GetFinalProp("内力", all, true));
            MirrorVitalsPolicy.ClampVitals(rawHp, rawEp, maxHp, maxEp, out int newHp, out int newEp);
            mainChar.SetHp(newHp, 1);
            mainChar.SetEp(newEp, 0);
            string summary = $"hp={oldHp}->{newHp} ep={oldEp}->{newEp}";
            log?.LogInfo($"VITALS APPLY encounter={encounter:N} outcome={outcome ?? "unknown"} src={src} {summary}");
            return summary;
        }
        catch (Exception e)
        {
            log?.LogWarning($"VITALS SKIP encounter={encounter:N} reason=apply-error:{e.GetBaseException().Message}");
            return null;
        }
    }

    private static void DespawnSceneNpc(global::Npc[] sceneNpcs, int instanceId, ManualLogSource log)
    {
        var map = MapManager.HasInstance ? MapManager.Instance : null;
        GameObject npcGo = null;
        global::Npc npc = null;

        if (map != null)
        {
            try { npcGo = map.GetNpcObjectByPropertyID(instanceId); } catch { }
            if (npcGo != null)
            {
                try { npc = npcGo.GetComponent<global::Npc>(); } catch { }
            }
        }

        if (npc == null && sceneNpcs != null)
        {
            for (int i = 0; i < sceneNpcs.Length; i++)
            {
                var candidate = sceneNpcs[i];
                if (candidate == null) continue;
                try
                {
                    var inst = candidate.gameCharacterInstance;
                    if (inst != null && inst.InstanceId == instanceId)
                    {
                        npc = candidate;
                        if (npcGo == null) npcGo = candidate.gameObject;
                        break;
                    }
                }
                catch { }
            }
        }

        if (npc != null)
        {
            try { npc.Stop(); } catch { }
            try { npc.ReleasePosOccupy(); } catch { }
            if (map != null)
            {
                try { map.TryClearCurPosSeat(npc); } catch { }
            }
            try { npc.roleView?.CloseSight(); } catch { }
            try
            {
                if (RoamingManager.HasInstance && RoamingManager.Instance.CachedNpcsSightWithPlayer != null)
                    RoamingManager.Instance.CachedNpcsSightWithPlayer.Remove(npc);
            }
            catch { }
            try { npc.enabled = false; } catch { }
        }

        if (npcGo != null)
        {
            if (map != null)
            {
                try { map.RemoveNpcObj(npcGo, true); }
                catch (Exception e) { log?.LogWarning($"REWARD DESPAWN RemoveNpcObj failed id={instanceId}: {e.GetBaseException().Message}"); }
            }
            try
            {
                if (npcGo) npcGo.SetActive(false);
            }
            catch { }
        }
    }
}
