using System;
using System.Collections.Generic;

namespace HerosAdventureCoop.Ui;

public enum TransferDirection { Deposit, Withdraw }
public enum TransferStatus { Idle, Pending, Held, Rejected }
public enum BattleState { HostTurn, JoinTurn, Applying, Confirmed, Held, Victory, Defeat }

public sealed record StashRow(
    int ItemId,
    string Name,
    string TooltipKey,
    int? PersonalCount,
    int? SharedAvailable,
    int? ReservedCount,
    bool Eligible,
    string EligibilityReason);

public sealed record StashSnapshot(
    Guid Session,
    Guid Campaign,
    long Revision,
    bool Ready,
    bool ModalBlocked,
    IReadOnlyList<StashRow> Rows,
    TransferStatus Status,
    string StatusText,
    int TransferLimit,
    int AdapterCapacity);

public sealed record TransferIntent(
    int ItemId,
    TransferDirection Direction,
    int Quantity,
    long ExpectedRevision);

public interface ITransferIntentSink
{
    bool Submit(TransferIntent intent);
}

public sealed record BattleChoice(
    string Command,
    int? SkillId,
    int? SkillRank,
    int? TargetId,
    string Label,
    string IconKey,
    bool Available,
    string AvailabilityReason,
    int? EpCost = null,
    int? ResourceCost = null);

public sealed record BattleSnapshot(
    Guid Encounter,
    string Ticket,
    IReadOnlyList<BattleChoice> Choices,
    int HostHp,
    int HostEp,
    int JoinHp,
    int JoinEp,
    int EnemyHp,
    int EnemyEp,
    int ActiveParticipant,
    BattleState State,
    string Outcome)
{
    public bool JoinPresent { get; init; } = true;
}

public readonly record struct BattleIntent(Guid Encounter, string Ticket, string Command);

public interface IBattleIntentSink
{
    bool Submit(BattleIntent intent);
}

public readonly record struct UiLayout(float ViewportWidth, float ViewportHeight, float SafeLeft,
    float SafeBottom, float SafeRight, float SafeTop)
{
    public bool Narrow => ViewportWidth < 900f;
    public bool Vertical => ViewportHeight > ViewportWidth;
    public bool IsValid => ViewportWidth > 0f && ViewportHeight > 0f &&
        SafeLeft >= 0f && SafeBottom >= 0f && SafeRight >= SafeLeft &&
        SafeTop >= SafeBottom;

    public float StashWidth => Narrow
        ? Math.Min(ViewportWidth - SafeLeft - SafeRight, ViewportWidth * 0.46f)
        : Math.Min(ViewportWidth / 3f, ViewportWidth - SafeLeft - SafeRight);

    public bool Contains(float left, float bottom, float right, float top) =>
        left >= SafeLeft && bottom >= SafeBottom && right <= ViewportWidth - SafeRight &&
        top <= ViewportHeight - SafeTop && left < right && bottom < top;

    public StashPanelAnchors StashAnchors
    {
        get
        {
            bool shortBackbuffer = ViewportHeight <= 650f && ViewportWidth <= 1200f;
            float bottom = shortBackbuffer ? 0.225f : 0.31f;
            float top = shortBackbuffer ? 0.675f : 0.76f;
            float left = 0.02f;
            float right = shortBackbuffer ? 0.35f : 0.35f;
            return new StashPanelAnchors(left, bottom, right, top,
                shortBackbuffer ? 1600f : 1920f,
                shortBackbuffer ? 900f : 1080f);
        }
    }
}

public readonly record struct StashPanelAnchors(float Left, float Bottom, float Right, float Top,
    float ReferenceWidth, float ReferenceHeight);
