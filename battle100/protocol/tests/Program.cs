using HerosAdventureCoop.Battle;

static class Program
{
    static int checkedCases;

    static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
        checkedCases++;
    }

    static void Main()
    {
        var session = Guid.NewGuid();
        var encounter = Guid.NewGuid();
        var host = new BattleAuthority(session, encounter, 11, 22);
        var join = new BattleReplica(session, encounter, 11, 22);
        var first = new NativeTurn(1, 11, new string('1', 64), BattleOutcome.Ongoing);
        var second = new NativeTurn(2, 22, new string('2', 64), BattleOutcome.Ongoing);
        var ended = new NativeTurn(3, 0, new string('3', 64), BattleOutcome.Victory);
        Check(!host.Observe(first) && !host.Consent(session, Guid.NewGuid()) && host.Phase == BattlePhase.Offered,
            "native actions unavailable before consent to this encounter");
        Check(join.Accept(host.View) && !join.Accept(host.View), "duplicate invitation is harmless");
        Check(host.Consent(session, encounter) && !host.Consent(session, encounter) && host.Observe(first),
            "one voluntary enrollment and initial native readback");
        var original = host.View;
        Check(!host.Observe(first with { Digest = "bad" }) && !host.Observe(first with { Turn = 0 }),
            "invalid digest and backwards native turn rejected");
        var action = new CombatAction(session, encounter, 1, host.Revision, 11, 33, 700, 0, 0, CombatVerb.Attack);
        Check(!host.TryBegin(2, action, _ => true) && !host.TryBegin(2, action with { Unit = 22 }, _ => true),
            "Join cannot control Host or act out of turn");
        Check(!host.TryBegin(1, action with { Session = Guid.NewGuid() }, _ => true) &&
            !host.TryBegin(1, action with { Encounter = Guid.NewGuid() }, _ => true) &&
            !host.TryBegin(1, action with { Revision = 1 }, _ => true), "wrong session, encounter and revision rejected");
        Check(!host.TryBegin(1, action with { Sequence = 0 }, _ => true) &&
            !host.TryBegin(1, action with { Verb = (CombatVerb)40 }, _ => true) &&
            !host.TryBegin(1, action, _ => false), "zero sequence, malformed verb and native legality rejection");
        Check(host.TryBegin(1, action, _ => true) && !host.TryBegin(1, action, _ => true) &&
            !host.Observe(second), "retry and incidental native observation cannot dispatch twice");
        Check(!host.Complete(action, first, (_, _, _) => true) &&
            !host.Complete(action with { Skill = 10 }, second, (_, _, _) => true) &&
            !host.Complete(action, second, (_, _, _) => false), "ambiguous or unrelated native effect remains pending");
        Check(host.Complete(action, second, (_, _, _) => true) && !host.Complete(action, second, (_, _, _) => true),
            "verified native result settles once");
        Check(join.Accept(host.View) && !join.Accept(original) && !join.Faulted,
            "full latest state repairs a lost snapshot and rejects stale delivery");
        var next = action with { Unit = 22, Revision = host.Revision };
        Check(!host.TryBegin(1, next, _ => true) && host.TryBegin(2, next, _ => true) &&
            host.Complete(next, ended, (_, _, _) => true), "Join may act on its own turn under its own sequence");
        Check(join.Accept(host.View) && join.Latest.Current == ended && !host.Observe(first) &&
            !host.TryBegin(2, next, _ => true), "one terminal native outcome on both controllers");

        var peer = new BattleReplica(session, encounter, 11, 22);
        Check(!peer.Accept(original with { JoinUnit = 11 }) && peer.Accept(original) &&
            !peer.Accept(original with { Current = second }) && peer.Faulted &&
            !peer.Accept(host.View), "conflicting same-revision snapshots freeze the replica");
        var disconnected = new BattleAuthority(session, encounter, 11, 22);
        disconnected.Consent(session, encounter);
        disconnected.Observe(first);
        disconnected.TryBegin(1, action, _ => true);
        disconnected.Disconnect();
        var heldRevision = disconnected.Revision;
        disconnected.Disconnect();
        Check(disconnected.Phase == BattlePhase.Held && disconnected.Revision == heldRevision &&
            !disconnected.Consent(session, encounter) && !disconnected.Complete(action, second, (_, _, _) => true),
            "disconnect in flight holds once and blocks stale resume");
        var replacement = new BattleAuthority(session, Guid.NewGuid(), 11, 22);
        replacement.Consent(session, replacement.Encounter);
        replacement.Observe(first);
        Check(!replacement.TryBegin(1, action, _ => true), "new encounter refuses delayed actions from disconnected peer");
        Console.WriteLine($"{checkedCases} combat controller checks passed");
    }
}
