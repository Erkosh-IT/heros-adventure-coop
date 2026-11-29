using System;
using HerosAdventureCoop.Battle;

internal static class LearnedSkillTests
{
    private sealed record Skill(int TemplateId, int OwnerUnit, int ResourceCost, bool Learned, bool Available);
    private sealed record Target(int Unit, bool Enemy, bool Alive, bool InBattle, int Distance);

    private static bool CanUse(Skill skill, int actingUnit, int resource, Target target)
    {
        return skill.Learned && skill.Available && skill.OwnerUnit == actingUnit &&
            resource >= skill.ResourceCost && target.Enemy && target.Alive &&
            target.InBattle && target.Distance is >= 0 and <= 3;
    }

    internal static void Run(Action<bool, string> need)
    {
        var hostSkill = new Skill(40201, 11, 4, true, true);
        var joinSkill = new Skill(40201, 22, 4, true, true);
        var enemy = new Target(33, true, true, true, 2);

        need(CanUse(hostSkill, 11, 8, enemy) && !CanUse(hostSkill, 22, 8, enemy) &&
            CanUse(joinSkill, 22, 8, enemy) && !CanUse(joinSkill, 11, 8, enemy),
            "learned skill ownership is bound to the native participant");

        need(!CanUse(hostSkill with { Learned = false }, 11, 8, enemy) &&
            !CanUse(hostSkill with { Available = false }, 11, 8, enemy),
            "unlearned and unavailable skills cannot be selected");

        need(CanUse(hostSkill, 11, 4, enemy) &&
            !CanUse(hostSkill, 11, 3, enemy),
            "skill resource cost is checked at the native action boundary");

        need(CanUse(hostSkill, 11, 8, enemy) &&
            !CanUse(hostSkill, 11, 8, enemy with { Enemy = false }) &&
            !CanUse(hostSkill, 11, 8, enemy with { Alive = false }) &&
            !CanUse(hostSkill, 11, 8, enemy with { InBattle = false }) &&
            !CanUse(hostSkill, 11, 8, enemy with { Distance = 4 }),
            "only live in-battle enemies in native range are valid targets");

        var session = Guid.NewGuid();
        var encounter = Guid.NewGuid();
        var authority = new BattleAuthority(session, encounter, 11, 22);
        var turn = new NativeTurn(1, 11, new string('1', 64), BattleOutcome.Ongoing);
        need(authority.Consent(session, encounter) && authority.Observe(turn),
            "learned-skill action test enters an authoritative native turn");

        var action = new CombatAction(session, encounter, 1, authority.Revision, 11, 33,
            hostSkill.TemplateId, 0, 0, CombatVerb.Attack);
        bool NativeLegal(CombatAction candidate)
        {
            var skill = candidate.Unit == 11 ? hostSkill : joinSkill;
            return candidate.Skill == skill.TemplateId && candidate.Target == enemy.Unit &&
                CanUse(skill, candidate.Unit, 8, enemy);
        }

        need(!authority.TryBegin(1, action with { Skill = 40202 }, NativeLegal),
            "unowned skill ID is rejected even when actor, target and turn are valid");
        need(authority.TryBegin(1, action, NativeLegal) &&
            !authority.TryBegin(1, action, NativeLegal) &&
            !authority.TryBegin(1, action with { Sequence = 2 }, NativeLegal),
            "duplicate combat actions cannot be reserved twice");

        var nextTurn = turn with { Turn = 2, ActingUnit = 22, Digest = new string('2', 64) };
        need(authority.Complete(action, nextTurn, (_, _, _) => true),
            "one native readback completes the reserved combat action");

        var stale = action with { Sequence = 2, Unit = 22, Skill = joinSkill.TemplateId };
        need(!authority.TryBegin(2, stale, NativeLegal),
            "stale action from the previous native turn is rejected");
    }
}
