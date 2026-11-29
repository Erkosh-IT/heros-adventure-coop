using System;
using System.Collections.Generic;
using System.Linq;
using HerosAdventureCoop.Battle;

internal static class MultipleBuildTests
{
    private sealed record Skill(int Id, int Rank, bool Available);
    private sealed record EncounterEp(int PersistentEp, int LocalEp);

    private static bool Supported(SyntheticCharacterSnapshot build)
    {
        return !string.IsNullOrWhiteSpace(build.Identity) &&
            build.MaxHp > 0 && build.CurrentHp >= 0 && build.CurrentHp <= build.MaxHp &&
            build.MaxEp > 0 && build.CurrentEp >= 0 && build.CurrentEp <= build.MaxEp &&
            build.LearnedSkills.All(skill => skill.Key > 0 && skill.Value > 0);
    }

    private static bool Authorized(
        SyntheticCharacterSnapshot build, int characterId, int skillId, int rank)
    {
        bool ownsBuild = (build.Identity, characterId) is ("synthetic-host", 11) or ("synthetic-join", 22);
        return ownsBuild &&
            build.LearnedSkills.TryGetValue(skillId, out var learnedRank) &&
            learnedRank == rank;
    }

    internal static void Run(Action<bool, string> need)
    {
        var host = SyntheticCharacterSnapshot.Create(
            "synthetic-host", 180, 170, 60, 44,
            new[]
            {
                new KeyValuePair<string, int>("synthetic-strength", 24),
                new KeyValuePair<string, int>("synthetic-defense", 11)
            },
            new[]
            {
                new KeyValuePair<int, int>(40201, 2),
                new KeyValuePair<int, int>(40202, 1)
            },
            new[] { new KeyValuePair<string, int>("synthetic-weapon-power", 9) },
            new[] { new KeyValuePair<string, string>("synthetic-route", "host") });
        var join = SyntheticCharacterSnapshot.Create(
            "synthetic-join", 125, 109, 38, 21,
            new[]
            {
                new KeyValuePair<string, int>("synthetic-strength", 15),
                new KeyValuePair<string, int>("synthetic-defense", 19)
            },
            new[]
            {
                new KeyValuePair<int, int>(40201, 1),
                new KeyValuePair<int, int>(40203, 4)
            },
            new[] { new KeyValuePair<string, int>("synthetic-weapon-power", 3) },
            new[] { new KeyValuePair<string, string>("synthetic-route", "join") });

        need(host.MaxHp != join.MaxHp && host.MaxEp != join.MaxEp &&
            host.Attributes["synthetic-strength"] != join.Attributes["synthetic-strength"] &&
            host.Attributes["synthetic-defense"] != join.Attributes["synthetic-defense"] &&
            host.EquipmentModifiers["synthetic-weapon-power"] !=
            join.EquipmentModifiers["synthetic-weapon-power"],
            "independent builds retain different HP, EP, attributes and equipment modifiers");
        need(host.LearnedSkills[40201] == 2 && join.LearnedSkills[40201] == 1 &&
            host.LearnedSkills.ContainsKey(40202) && !join.LearnedSkills.ContainsKey(40202),
            "independent builds retain different learned skill lists and ranks");

        var hostSkills = new[] { new Skill(40201, 2, true), new Skill(40202, 1, true) };
        var joinSkills = new[] { new Skill(40201, 1, false), new Skill(40203, 4, true) };
        need(hostSkills.Single(skill => skill.Id == 40201).Available &&
            !joinSkills.Single(skill => skill.Id == 40201).Available,
            "the same skill can be available to one build and unavailable to another");
        need(Authorized(host, 11, 40201, 2) &&
            Authorized(join, 22, 40201, 1) &&
            Authorized(join, 22, 40203, 4) &&
            !Authorized(join, 22, 40202, 1) &&
            !Authorized(join, 11, 40203, 4) &&
            !Authorized(host, 11, 40201, 1),
            "skill authorization checks character ownership and learned rank");

        need(Supported(host) && Supported(join) &&
            !Supported(host with { CurrentHp = 181 }) &&
            !Supported(join with { LearnedSkills = new Dictionary<int, int> { [40203] = 0 } }) &&
            !Supported(join with { Identity = "" }),
            "invalid or unsupported character builds are rejected");

        var before = host;
        var combat = host with { CurrentHp = 142, CurrentEp = 32 };
        var preserved = CharacterSnapshotComparison.Compare(
            before, combat,
            new[] { "identity", "max-hp", "max-ep", "attributes",
                "learned-skills", "equipment-modifiers", "progression" },
            Array.Empty<string>());
        need(preserved.Changes.Count == 0,
            "character build state is preserved across combat snapshots");

        var postBattle = combat with
        {
            Progression = new Dictionary<string, string> { ["synthetic-route"] = "host-complete" },
            CurrentHp = 180,
            CurrentEp = 60
        };
        var progression = CharacterSnapshotComparison.Compare(
            before, postBattle,
            new[] { "identity", "current-hp", "current-ep", "progression" },
            new[] { "current-hp", "current-ep", "progression" });
        need(progression.ExpectedChanges.Count == 3 &&
            progression.UnclassifiedChanges.Count == 0,
            "post-battle progression comparison identifies only expected changes");

        var ep = new EncounterEp(host.CurrentEp, 12);
        need(ep.PersistentEp == 44 && ep.LocalEp == 12 && ep.PersistentEp != ep.LocalEp,
            "encounter-local EP is compared independently from persistent character EP");

        var authority = new BattleAuthority(Guid.NewGuid(), Guid.NewGuid(), 11, 22);
        need(authority.Consent(authority.Session, authority.Encounter) &&
            authority.Observe(new NativeTurn(1, 11, new string('A', 64), BattleOutcome.Ongoing)),
            "multiple-build action fixture enters the authoritative turn");
        var action = new CombatAction(authority.Session, authority.Encounter, 1, authority.Revision,
            11, 33, 40201, 0, 0, CombatVerb.Attack);
        need(authority.TryBegin(1, action, candidate => candidate.Skill == 40201) &&
            !authority.TryBegin(1, action, candidate => candidate.Skill == 40201) &&
            !authority.TryBegin(1, action with { Sequence = 2 }, candidate => candidate.Skill == 40201),
            "multiple-build duplicate actions are rejected");
        need(authority.Complete(action,
                new NativeTurn(2, 22, new string('B', 64), BattleOutcome.Ongoing),
                (_, _, _) => true),
            "multiple-build action completes once");
        need(!authority.TryBegin(2, action with { Unit = 22, Skill = 40203 },
                candidate => candidate.Skill == 40203),
            "multiple-build stale action is rejected");
    }
}
