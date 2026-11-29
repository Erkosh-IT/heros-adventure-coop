using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace HerosAdventureCoop.Ui;

public sealed class StashWindow : IDisposable
{
    private StashPresenter presenter;
    private ITransferIntentSink sink;
    private IUiSkin skin;
    private GameObject canvas;
    private GameObject window;
    private GameObject indicator;
    private TextMeshProUGUI title;
    private TextMeshProUGUI status;
    private TextMeshProUGUI quantityText;
    private TextMeshProUGUI tooltip;
    private readonly Dictionary<int, Button> rows = new();
    private readonly Dictionary<int, TextMeshProUGUI> rowLabels = new();
    private readonly Dictionary<int, Image> rowIcons = new();
    private RectTransform safeRoot, panelRect;
    private CanvasScaler scaler;
    private Button deposit, withdraw, up, down;
    public bool Visible => canvas && canvas.activeInHierarchy;
    public void Dispose()
    {
        if (canvas) { canvas.SetActive(false); UnityEngine.Object.Destroy(canvas); }
        canvas = window = indicator = null;
        rows.Clear(); rowLabels.Clear(); rowIcons.Clear();
    }
    private int quantity = 1;
    private bool indicatorEnabled;
    private bool modalBlocked;

    public void Configure(StashPresenter presenter, ITransferIntentSink sink,
        IUiSkin skin, bool indicatorEnabled)
    {
        this.presenter = presenter;
        this.sink = sink;
        this.skin = skin;
        this.indicatorEnabled = indicatorEnabled;
        if (canvas == null) Build();
    }

    public bool Open()
    {
        if (presenter == null || modalBlocked) return false;
        if (!presenter.Open()) return false;
        Repaint();
        return true;
    }

    public void Close()
    {
        presenter?.Close();
        if (window != null) window.SetActive(false);
        if (indicator != null) indicator.SetActive(indicatorEnabled && !modalBlocked);
        if (canvas != null) canvas.SetActive(indicatorEnabled && indicator != null && !modalBlocked);
    }

    public void SetModalBlocked(bool blocked)
    {
        if (modalBlocked == blocked) return;
        modalBlocked = blocked;
        if (blocked) Close();
        else Repaint();
    }

    public void Repaint()
    {
        if (presenter == null || skin == null || window == null) return;
        ApplySafeArea();
        window.SetActive(presenter.Opened);
        canvas.SetActive(!modalBlocked && (presenter.Opened || indicatorEnabled));
        indicator?.SetActive(indicatorEnabled && !presenter.Opened);
        if (!presenter.Opened) return;

        var snapshot = presenter.Snapshot;
        if (title != null)
            title.text = "Team stash" +
                (snapshot.Ready ? "" : "  (synchronizing)");
        if (status != null)
            status.text = snapshot.StatusText ?? snapshot.Status.ToString();
        skin.ApplyButton(deposit, presenter.CanConfirm(TransferDirection.Deposit), false);
        skin.ApplyButton(withdraw, presenter.CanConfirm(TransferDirection.Withdraw), false);
        up.gameObject.SetActive(snapshot.Rows.Count > 5);
        down.gameObject.SetActive(snapshot.Rows.Count > 5);
        quantity = presenter.Quantity;
        if (quantityText != null) quantityText.text = quantity.ToString();
        if (tooltip != null)
        {
            var selected = presenter.SelectedItemId == 0 ? null :
                System.Linq.Enumerable.SingleOrDefault(presenter.Rows,
                    row => row.ItemId == presenter.SelectedItemId);
            tooltip.text = selected == null ? "" :
                skin.ResolveTooltip(selected.TooltipKey) ?? "Item: " + selected.Name;
        }

        var seen = new HashSet<int>();
        int first = snapshot.Rows.Count <= 5 ? 0 :
            Math.Clamp((int)(presenter.Scroll / 120f), 0, snapshot.Rows.Count - 5);
        int visibleIndex = 0;
        foreach (var row in snapshot.Rows)
        {
            seen.Add(row.ItemId);
            if (!rows.TryGetValue(row.ItemId, out var button))
            {
                button = CreateRow(row.ItemId);
                rows.Add(row.ItemId, button);
            }
            bool visible = visibleIndex >= first && visibleIndex < first + 5;
            var rect = button.GetComponent<RectTransform>();
            if (visible)
            {
                int shown = visibleIndex - first;
                float top = 0.78f - shown * 0.105f;
                rect.anchorMin = new Vector2(0.06f, top - 0.095f);
                rect.anchorMax = new Vector2(0.94f, top);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            button.gameObject.SetActive(visible);
            var label = rowLabels[row.ItemId];
            if (!rowIcons.TryGetValue(row.ItemId, out var icon))
            {
                var iconObject = new GameObject("Icon");
                iconObject.transform.SetParent(button.transform, false);
                var iconRect = iconObject.AddComponent<RectTransform>();
                iconRect.anchorMin = new Vector2(0.02f, 0.12f);
                iconRect.anchorMax = new Vector2(0.14f, 0.88f);
                iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
                icon = iconObject.AddComponent<Image>();
                icon.raycastTarget = false;
                rowIcons.Add(row.ItemId, icon);
            }
            icon.sprite = skin.ResolveItemIcon(row.TooltipKey);
            icon.preserveAspect = true;
            icon.enabled = icon.sprite;
            string personal = row.PersonalCount?.ToString() ?? "unknown";
            string shared = row.SharedAvailable?.ToString() ?? "unknown";
            string reserved = row.ReservedCount?.ToString() ?? "unknown";
            label.text = $"{row.Name}\nPersonal {personal}  /  Shared {shared}  /  Reserved {reserved}";
            skin.ApplyButton(button, row.Eligible && snapshot.Ready,
                presenter.SelectedItemId == row.ItemId);
            visibleIndex++;
        }
        foreach (var pair in rows)
            if (!seen.Contains(pair.Key)) pair.Value.gameObject.SetActive(false);
    }

    public void SetQuantity(int value)
    {
        if (presenter.SetQuantity(value)) quantity = presenter.Quantity;
        Repaint();
    }

    public bool Confirm(TransferDirection direction)
    {
        var accepted = presenter.Confirm(direction);
        Repaint();
        return accepted;
    }

    private void Build()
    {
        canvas = new GameObject("CoopUi.Stash");
        UnityEngine.Object.DontDestroyOnLoad(canvas);
        var canvasComponent = canvas.AddComponent<Canvas>();
        canvasComponent.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasComponent.sortingOrder = 32002;
        canvas.AddComponent<GraphicRaycaster>();
        var safeArea = new GameObject("SafeArea");
        safeRoot = safeArea.AddComponent<RectTransform>();
        safeRoot.SetParent(canvas.transform, false);
        ApplySafeArea();
        scaler = canvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        window = new GameObject("StashWindow");
        window.transform.SetParent(safeRoot, false);
        var rect = panelRect = window.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.02f, 0.31f);
        rect.anchorMax = new Vector2(0.35f, 0.76f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var background = window.AddComponent<Image>();
        background.sprite = skin?.Background;
        if (background.sprite && background.sprite.border.sqrMagnitude > 0) background.type = Image.Type.Sliced;
        background.raycastTarget = true;

        title = AddLabel(window.transform, "Title", new Vector2(0.06f, 0.88f),
            new Vector2(0.81f, 0.96f), 26);
        status = AddLabel(window.transform, "Status", new Vector2(0.06f, 0.02f),
            new Vector2(0.94f, 0.18f), 18);
        quantityText = AddLabel(window.transform, "Quantity", new Vector2(0.45f, 0.20f),
            new Vector2(0.55f, 0.28f), 20);
        tooltip = AddLabel(window.transform, "Tooltip", new Vector2(0.06f, 0.79f),
            new Vector2(0.66f, 0.88f), 16);

        AddButton(window.transform, "Close", new Vector2(0.82f, 0.86f),
            new Vector2(0.96f, 0.96f), Close);
        AddButton(window.transform, "-", new Vector2(0.35f, 0.20f),
            new Vector2(0.43f, 0.28f), () => SetQuantity(quantity - 1));
        AddButton(window.transform, "+", new Vector2(0.57f, 0.20f),
            new Vector2(0.65f, 0.28f), () => SetQuantity(quantity + 1));
        up=AddButton(window.transform, "Up", new Vector2(0.67f, 0.78f),
            new Vector2(0.78f, 0.84f), () => Scroll(-120f));
        down=AddButton(window.transform, "Down", new Vector2(0.80f, 0.78f),
            new Vector2(0.94f, 0.84f), () => Scroll(120f));
        deposit=AddButton(window.transform, "Deposit", new Vector2(0.06f, 0.20f),
            new Vector2(0.33f, 0.28f), () => Confirm(TransferDirection.Deposit));
        withdraw=AddButton(window.transform, "Withdraw", new Vector2(0.67f, 0.20f),
            new Vector2(0.94f, 0.28f), () => Confirm(TransferDirection.Withdraw));

        indicator = new GameObject("StashIndicator");
        indicator.transform.SetParent(safeRoot, false);
        var indicatorRect = indicator.AddComponent<RectTransform>();
        indicatorRect.anchorMin = new Vector2(0.02f, 0.79f);
        indicatorRect.anchorMax = new Vector2(0.12f, 0.84f);
        indicatorRect.offsetMin = indicatorRect.offsetMax = Vector2.zero;
        var button = indicator.AddComponent<Button>();
        var badge = indicator.AddComponent<Image>();
        badge.sprite = skin.Slot;
        button.targetGraphic = badge;
        button.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => Open()));
        AddLabel(indicator.transform, "Label", Vector2.zero, Vector2.one, 18).text = "Team stash";

        skin.ApplyButton(button,true,false);
        Close();
    }

    private void Scroll(float delta)
    {
        if (presenter == null) return;
        presenter.SetScroll(presenter.Scroll + delta);
        Repaint();
    }

    public void ApplySafeArea()
    {
        if (!safeRoot || Screen.width <= 0 || Screen.height <= 0) return;
        var area = Screen.safeArea;
        if (panelRect && scaler)
        {
            var layout = new UiLayout(Screen.width, Screen.height,
                area.xMin, area.yMin, Screen.width - area.xMax, Screen.height - area.yMax);
            var anchors = layout.StashAnchors;
            panelRect.anchorMin = new Vector2(anchors.Left, anchors.Bottom);
            panelRect.anchorMax = new Vector2(anchors.Right, anchors.Top);
            panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
            scaler.referenceResolution = new Vector2(
                anchors.ReferenceWidth,
                anchors.ReferenceHeight);
        }
        var min = area.width > 0 && area.height > 0 ?
            new Vector2(area.xMin / Screen.width, area.yMin / Screen.height) : Vector2.zero;
        var max = area.width > 0 && area.height > 0 ?
            new Vector2(area.xMax / Screen.width, area.yMax / Screen.height) : Vector2.one;
        if (safeRoot.anchorMin != min || safeRoot.anchorMax != max ||
            safeRoot.offsetMin != Vector2.zero || safeRoot.offsetMax != Vector2.zero)
        {
            safeRoot.anchorMin = min; safeRoot.anchorMax = max;
            safeRoot.offsetMin = safeRoot.offsetMax = Vector2.zero;
        }
    }

    private Button CreateRow(int itemId)
    {
        var row = new GameObject("StashRow_" + itemId);
        row.transform.SetParent(window.transform, false);
        var rect = row.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.06f, 0.30f);
        rect.anchorMax = new Vector2(0.94f, 0.82f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var button = row.AddComponent<Button>();
        var image = row.AddComponent<Image>();
        image.sprite = skin?.Slot;
        image.raycastTarget = true;
        button.targetGraphic = image;
        button.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => { presenter.Select(itemId); Repaint(); }));
        var label = AddLabel(row.transform, "Label", new Vector2(0.16f,0), Vector2.one, 18);
        rowLabels.Add(itemId, label);
        return button;
    }

    private Button AddButton(Transform parent, string name, Vector2 min, Vector2 max,
        Action action)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var image = obj.AddComponent<Image>();
        image.sprite = skin?.Background;
        if (image.sprite && image.sprite.border.sqrMagnitude > 0) image.type = Image.Type.Sliced;
        var button = obj.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener((UnityEngine.Events.UnityAction)action);
        var label = AddLabel(obj.transform, "Label", Vector2.zero, Vector2.one, 18);
        label.alignment = TextAlignmentOptions.Center;
        label.text = name;
        skin.ApplyButton(button,true,false);
        return button;
    }

    private TextMeshProUGUI AddLabel(Transform parent, string name, Vector2 min, Vector2 max, int size)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var label = obj.AddComponent<TextMeshProUGUI>();
        label.font = skin?.Font;
        label.fontSize = size;
        label.color = skin.NormalText;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;
        return label;
    }
}
