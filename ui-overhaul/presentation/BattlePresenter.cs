using System;
using System.Collections.Generic;
using System.Linq;

namespace HerosAdventureCoop.Ui;

public sealed class BattlePresenter
{
    private readonly IBattleIntentSink sink;
    private BattleSnapshot snapshot;
    private string selectedTicket;
    private string selectedCommand;
    private bool submitted;

    public BattleSnapshot Snapshot => snapshot;
    public string SelectedCommand => selectedCommand;
    public bool IsJoinTurn => snapshot?.State == BattleState.JoinTurn;
    public bool Submitted => submitted;

    public BattlePresenter(IBattleIntentSink sink)
    {
        this.sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    public bool SetSnapshot(BattleSnapshot next)
    {
        if (snapshot != null &&
            (snapshot.Encounter != Guid.Empty && next.Encounter != snapshot.Encounter ||
             snapshot.Ticket != null && next.Ticket != snapshot.Ticket))
        {
            selectedTicket = null;
            selectedCommand = null;
            submitted = false;
        }
        snapshot = next;
        if (snapshot.State is BattleState.Held or BattleState.Victory or BattleState.Defeat)
        {
            selectedCommand = null;
            submitted = false;
        }
        return snapshot.Encounter != Guid.Empty;
    }

    public bool Select(string command)
    {
        if (!IsJoinTurn || submitted || snapshot.Ticket == null) return false;
        var choice = snapshot.Choices.SingleOrDefault(value =>
            value.Command == command && value.Available);
        if (choice == null) return false;
        selectedTicket = snapshot.Ticket;
        selectedCommand = choice.Command;
        return true;
    }

    public bool Submit()
    {
        if (!IsJoinTurn || submitted || selectedCommand == null ||
            selectedTicket != snapshot.Ticket) return false;
        var choice = snapshot.Choices.SingleOrDefault(value =>
            value.Command == selectedCommand && value.Available);
        if (choice == null) return false;
        if (!sink.Submit(new BattleIntent(snapshot.Encounter, snapshot.Ticket, selectedCommand)))
            return false;
        submitted = true;
        return true;
    }

    public void ClearSelection()
    {
        selectedTicket = null;
        selectedCommand = null;
        submitted = false;
    }
}
