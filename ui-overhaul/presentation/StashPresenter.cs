using System;
using System.Collections.Generic;
using System.Linq;

namespace HerosAdventureCoop.Ui;

public sealed class StashPresenter
{
    private readonly ITransferIntentSink sink;
    private StashSnapshot snapshot;
    private bool eligible;
    private bool open;
    private int selectedItemId;
    private int quantity = 1;
    private float scroll;
    private bool submitted;

    public bool Opened => open;
    public int SelectedItemId => selectedItemId;
    public int Quantity => quantity;
    public float Scroll => scroll;
    public StashSnapshot Snapshot => snapshot;
    public IReadOnlyList<StashRow> Rows => snapshot?.Rows ?? Array.Empty<StashRow>();

    public StashPresenter(ITransferIntentSink sink)
    {
        this.sink = sink ?? throw new ArgumentNullException(nameof(sink));
        snapshot = new StashSnapshot(Guid.Empty, Guid.Empty, 0, false, false,
            Array.Empty<StashRow>(), TransferStatus.Idle, "Unavailable", 99, 0);
    }

    public void SetEligibility(bool eligible)
    {
        this.eligible = eligible;
        if (!eligible) Close();
    }

    public bool Open()
    {
        if (!eligible || snapshot.ModalBlocked || !snapshot.Ready) return false;
        open = true;
        return true;
    }

    public void Close()
    {
        open = false;
        scroll = 0f;
    }

    public bool SetSnapshot(StashSnapshot next)
    {
        if (snapshot.Session != Guid.Empty && next.Session != snapshot.Session) return false;
        if (next.Revision < snapshot.Revision) return false;
        snapshot = next;
        if (!next.Ready || next.ModalBlocked) Close();
        if (selectedItemId != 0 &&
            !next.Rows.Any(row => row.ItemId == selectedItemId))
            selectedItemId = 0;
        ReboundQuantity();
        return true;
    }

    public bool Select(int itemId)
    {
        if (!open || submitted) return false;
        var row = snapshot.Rows.SingleOrDefault(value => value.ItemId == itemId);
        if (row == null || !row.Eligible) return false;
        selectedItemId = itemId;
        quantity = 1;
        return true;
    }

    public bool SetQuantity(int value)
    {
        if (!open || submitted) return false;
        if (value <= 0) return false;
        var row = SelectedRow;
        if (row == null) return false;
        quantity = Math.Min(value, AvailableForSelected(row, null));
        return quantity > 0;
    }

    public bool SetScroll(float value)
    {
        scroll = Math.Max(0f, value);
        return true;
    }

    public bool CanConfirm(TransferDirection direction)
    {
        if (!open || submitted || snapshot.Status == TransferStatus.Pending ||
            snapshot.Status == TransferStatus.Held) return false;
        var row = SelectedRow;
        if (row == null || !row.Eligible || quantity <= 0 ||
            quantity > AvailableForSelected(row, direction)) return false;
        return true;
    }

    public bool Confirm(TransferDirection direction)
    {
        if (!CanConfirm(direction)) return false;
        var intent = new TransferIntent(selectedItemId, direction, quantity, snapshot.Revision);
        if (!sink.Submit(intent)) return false;
        submitted = true;
        return true;
    }

    public bool ResetSubmission()
    {
        submitted = false;
        return open;
    }

    private StashRow SelectedRow =>
        snapshot.Rows.SingleOrDefault(row => row.ItemId == selectedItemId);

    private int AvailableForSelected(StashRow row, TransferDirection? direction)
    {
        int available = snapshot.Ready ? snapshot.TransferLimit : 0;
        int count = direction switch
        {
            TransferDirection.Deposit => row.PersonalCount ?? 0,
            TransferDirection.Withdraw => row.SharedAvailable ?? 0,
            _ => Math.Max(row.PersonalCount ?? 0, row.SharedAvailable ?? 0)
        };
        count = Math.Min(count, snapshot.AdapterCapacity);
        available = Math.Min(available, count);
        return Math.Max(0, available);
    }

    private void ReboundQuantity()
    {
        var row = SelectedRow;
        if (row == null) quantity = 1;
        else quantity = Math.Clamp(quantity, 1, Math.Max(1, AvailableForSelected(row, null)));
    }
}
