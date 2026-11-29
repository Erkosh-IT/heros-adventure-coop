using System;
using System.Collections.Generic;
using System.Linq;
using HerosAdventureCoop.Battle;

internal static class LearnedSkillV103Tests
{
    private sealed record Skill(int Id, int Owner, int Rank, int Cost, int Range, bool Available);
    private sealed record Target(int Id, bool Enemy, bool Alive, bool InBattle, int Distance);

    private static bool Valid(
        IReadOnlyList<Skill> skills, int owner, int id, int rank, int ep, Target target)
    {
        var skill = skills.SingleOrDefault(value => value.Id == id && value.Rank == rank);
        return skill != null && skill.Available && skill.Owner == owner && ep >= skill.Cost &&
            target.Enemy && target.Alive && target.InBattle && target.Distance <= skill.Range;
    }

    internal static void Run(Action<bool, string> need)
    {
        var hostSkills = new[]
        {
            new Skill(40201, 11, 1, 4, 3, true),
            new Skill(40202, 11, 3, 7, 2, true)
        };
        var joinSkills = new[]
        {
            new Skill(40201, 22, 1, 4, 3, true)
        };
        var enemy = new Target(33, true, true, true, 2);

        need(Valid(hostSkills, 11, 40201, 1, 8, enemy) &&
            Valid(hostSkills, 11, 40202, 3, 8, enemy) &&
            !Valid(hostSkills, 11, 40201, 3, 8, enemy) &&
            !Valid(hostSkills, 11, 40202, 1, 8, enemy),
            "two learned skill IDs require their matching ranks");
        need(!Valid(hostSkills, 22, 40201, 1, 8, enemy) &&
            Valid(joinSkills, 22, 40201, 1, 8, enemy),
            "each learned skill is owned by its native participant");
        need(!Valid(hostSkills, 11, 40201, 1, 3, enemy) &&
            !Valid(hostSkills, 11, 40202, 3, 6, enemy) &&
            Valid(hostSkills, 11, 40201, 1, 4, enemy) &&
            Valid(hostSkills, 11, 40202, 3, 7, enemy),
            "each selected skill enforces its own EP cost");
        need(!Valid(hostSkills, 11, 40202, 3, 8, enemy with { Distance = 3 }) &&
            !Valid(hostSkills, 11, 40201, 1, 8, enemy with { Enemy = false }) &&
            !Valid(hostSkills, 11, 40201, 1, 8, enemy with { Alive = false }) &&
            !Valid(hostSkills, 11, 40201, 1, 8, enemy with { InBattle = false }),
            "invalid and out-of-range native targets are rejected");

        var authority = new BattleAuthority(Guid.NewGuid(), Guid.NewGuid(), 11, 22);
        need(authority.Consent(authority.Session, authority.Encounter) &&
            authority.Observe(new NativeTurn(1, 11, new string('1', 64), BattleOutcome.Ongoing)),
            "multiple-skill fixture enters the native turn");
        var first = new CombatAction(authority.Session, authority.Encounter, 1, authority.Revision,
            11, 33, 40201, 0, 0, CombatVerb.Attack);
        bool legal(CombatAction action)
        {
            var skills = action.Unit == 11 ? hostSkills : joinSkills;
            var rank = action.Skill == 40201 ? 1 : 3;
            return Valid(skills, action.Unit, action.Skill, rank, 8, enemy);
        }
        need(authority.TryBegin(1, first, legal) &&
            !authority.TryBegin(1, first, legal) &&
            !authority.TryBegin(1, first with { Sequence = 2 }, legal),
            "duplicate multi-skill actions are rejected");
        need(authority.Complete(first,
                new NativeTurn(2, 22, new string('2', 64), BattleOutcome.Ongoing),
                (action, _, _) => action.Skill == 40201),
            "first turn commits the selected skill ID");
        var stale = first with { Sequence = 2, Unit = 22, Skill = 40202 };
        need(!authority.TryBegin(2, stale, legal),
            "stale turn rejects a later skill selection");
        var joinWithSecondSkill = joinSkills.Append(new Skill(40202, 22, 3, 7, 2, true)).ToArray();
        need(authority.TryBegin(2, stale with { Revision = authority.Revision }, action =>
                Valid(joinWithSecondSkill, action.Unit, action.Skill, 3, 8, enemy)),
            "current turn accepts the correct second skill when learned by Join");
    }
}
