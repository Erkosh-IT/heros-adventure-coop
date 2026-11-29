using System;

namespace HerosAdventureCoop.Battle;

internal enum CombatVerb { Move = 1, Attack, Wait }
internal enum BattleOutcome { Ongoing, Victory, Defeat }
internal enum BattlePhase { Offered, AwaitingNative, Active, Applying, Finished, Held }

// Turn is a monotonic scheduler observation. Digest covers native battle state only,
// excluding clocks, animations, network counters and other presentation details.
internal readonly record struct NativeTurn(long Turn, int ActingUnit, string Digest, BattleOutcome Outcome)
{
    internal bool Valid => Turn >= 0 && ActingUnit >= 0 && Enum.IsDefined(typeof(BattleOutcome), Outcome)
        && Digest != null && Digest.Length == 64 && Array.TrueForAll(Digest.ToCharArray(),
            c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}

internal readonly record struct CombatAction(Guid Session, Guid Encounter, long Sequence, long Revision,
    int Unit, int Target, int Skill, int X, int Y, CombatVerb Verb);

internal readonly record struct BattleView(Guid Session, Guid Encounter, long Revision,
    int HostUnit, int JoinUnit, BattlePhase Phase, NativeTurn Current);

// Main-thread only. No client-computed damage, turn order or outcomes enter this controller.
internal sealed class BattleAuthority
{
    internal Guid Session { get; }
    internal Guid Encounter { get; }
    internal int HostUnit { get; }
    internal int JoinUnit { get; }
    internal long Revision { get; private set; } = 1;
    internal BattlePhase Phase { get; private set; } = BattlePhase.Offered;
    internal NativeTurn Current { get; private set; }
    internal BattleView View => new(Session, Encounter, Revision, HostUnit, JoinUnit, Phase, Current);

    private readonly long[] lastSequence = new long[2];
    private CombatAction pending;

    internal BattleAuthority(Guid session, Guid encounter, int hostUnit, int joinUnit)
    {
        if (session == Guid.Empty || encounter == Guid.Empty || hostUnit <= 0 ||
            joinUnit <= 0 || hostUnit == joinUnit)
            throw new ArgumentException("Expected a session, encounter and distinct native participant IDs");
        Session = session;
        Encounter = encounter;
        HostUnit = hostUnit;
        JoinUnit = joinUnit;
    }

    // Called only for voluntary consent received on the authenticated Join channel.
    internal bool Consent(Guid session, Guid encounter)
    {
        if (session != Session || encounter != Encounter || Phase != BattlePhase.Offered) return false;
        Advance(BattlePhase.AwaitingNative);
        return true;
    }

    internal bool Observe(NativeTurn state)
    {
        if (Phase is not (BattlePhase.AwaitingNative or BattlePhase.Active) || !state.Valid ||
            state.Turn < Current.Turn || state == Current) return false;
        Current = state;
        Advance(state.Outcome == BattleOutcome.Ongoing ? BattlePhase.Active : BattlePhase.Finished);
        return true;
    }

    // authenticatedOwner comes from the paired socket or local input, never a packet field.
    // nativeLegal inspects the host's native range, legal cells/targets, resources and turn lock.
    internal bool TryBegin(int authenticatedOwner, CombatAction action, Func<CombatAction, bool> nativeLegal)
    {
        if (Phase != BattlePhase.Active || action.Session != Session || action.Encounter != Encounter ||
            authenticatedOwner is not (1 or 2) || action.Unit != (authenticatedOwner == 1 ? HostUnit : JoinUnit) ||
            action.Unit != Current.ActingUnit || action.Revision != Revision ||
            action.Sequence <= lastSequence[authenticatedOwner - 1] ||
            !Enum.IsDefined(typeof(CombatVerb), action.Verb) || nativeLegal == null || !nativeLegal(action))
            return false;
        lastSequence[authenticatedOwner - 1] = action.Sequence;
        pending = action;
        Advance(BattlePhase.Applying);
        return true;
    }

    // Reserve before dispatch. A timeout, unchanged frame or unrelated native transition
    // never authorizes re-dispatch. The adapter must prove the requested native effect.
    internal bool Complete(CombatAction issued, NativeTurn readback,
        Func<CombatAction, NativeTurn, NativeTurn, bool> confirms)
    {
        if (Phase != BattlePhase.Applying || issued != pending || !readback.Valid ||
            readback.Turn < Current.Turn || readback == Current || confirms == null ||
            !confirms(issued, Current, readback)) return false;
        Current = readback;
        pending = default;
        Advance(readback.Outcome == BattleOutcome.Ongoing ? BattlePhase.Active : BattlePhase.Finished);
        return true;
    }

    // Native side effects cannot be rolled back by this controller. Session loss ends authority
    // for this ID, even if the peer later reappears. Recovery requires a fresh native encounter.
    internal void Disconnect()
    {
        if (Phase is not (BattlePhase.Held or BattlePhase.Finished)) Advance(BattlePhase.Held);
    }

    private void Advance(BattlePhase next)
    {
        Revision = checked(Revision + 1);
        Phase = next;
    }
}

// A latest-state stream can skip revisions. Correlated snapshots that disagree at
// the same revision are a protocol fault. The view never executes a native action.
internal sealed class BattleReplica
{
    private readonly Guid session, encounter;
    private readonly int hostUnit, joinUnit;
    internal BattleView Latest { get; private set; }
    internal bool Faulted { get; private set; }

    internal BattleReplica(Guid session, Guid encounter, int hostUnit, int joinUnit)
    {
        if (session == Guid.Empty || encounter == Guid.Empty || hostUnit <= 0 || joinUnit <= 0 || hostUnit == joinUnit)
            throw new ArgumentException("Invalid encounter binding");
        this.session = session;
        this.encounter = encounter;
        this.hostUnit = hostUnit;
        this.joinUnit = joinUnit;
    }

    internal bool Accept(BattleView view)
    {
        if (Faulted || view.Session != session || view.Encounter != encounter || view.HostUnit != hostUnit ||
            view.JoinUnit != joinUnit || view.Revision < 1 || view.Revision < Latest.Revision ||
            !Enum.IsDefined(typeof(BattlePhase), view.Phase)) return false;
        if (view.Revision == Latest.Revision)
        {
            if (view != Latest) Faulted = true;
            return false;
        }
        if (!ValidTransition(view)) { Faulted = true; return false; }
        Latest = view;
        return true;
    }

    private bool ValidTransition(BattleView view)
    {
        if (Latest.Revision > 0 && (Latest.Phase is BattlePhase.Held or BattlePhase.Finished ||
            view.Phase < Latest.Phase && !(Latest.Phase == BattlePhase.Applying && view.Phase == BattlePhase.Active) ||
            view.Current.Turn < Latest.Current.Turn || Latest.Current.Valid && !view.Current.Valid))
            return false;
        return view.Phase switch
        {
            BattlePhase.Offered or BattlePhase.AwaitingNative => view.Current == default,
            BattlePhase.Active or BattlePhase.Applying => view.Current.Valid && view.Current.Outcome == BattleOutcome.Ongoing,
            BattlePhase.Finished => view.Current.Valid && view.Current.Outcome != BattleOutcome.Ongoing,
            BattlePhase.Held => view.Current == default || view.Current.Valid && view.Current.Outcome == BattleOutcome.Ongoing,
            _ => false
        };
    }

    internal void Disconnect() => Faulted = true;
}
