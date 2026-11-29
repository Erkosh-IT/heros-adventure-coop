using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace HerosAdventureCoop.Ui;

public sealed class JoinActionBar : IDisposable
{
    private BattlePresenter presenter;
    private IUiSkin skin;
    private GameObject canvas;
    private GameObject strip;
    private TextMeshProUGUI summary;
    private TextMeshProUGUI status;
    private Button confirmButton;
    private readonly Dictionary<string, Button> choiceButtons = new();
    private int choiceScroll;
    private bool blocked;
    private Button prev, next;
    private string pageTicket;
    public string TurnLabel { get; set; }
    public string EnemyLabel { get; set; }

    public void Dispose()
    {
        if (canvas) { canvas.SetActive(false); UnityEngine.Object.Destroy(canvas); }
        canvas = null;
        choiceButtons.Clear();
    }

    public void Configure(BattlePresenter presenter, IUiSkin skin)
    {
        this.presenter = presenter;
        this.skin = skin;
        if (canvas == null) Build();
    }

    public void SetBlocked(bool value)
    {
        if (blocked == value) return;
        blocked = value;
        Repaint();
    }

    public void Repaint()
    {
        if (presenter == null || canvas == null) return;
        var snapshot = presenter.Snapshot;
        if (snapshot == null)
        {
            strip.SetActive(false);
            return;
        }
        if (blocked)
        {
            canvas.GetComponent<GraphicRaycaster>().enabled = false;
            strip.SetActive(false);
            return;
        }
        strip.SetActive(true);
        canvas.GetComponent<GraphicRaycaster>().enabled = presenter.IsJoinTurn && !presenter.Submitted;
        var active = presenter.IsJoinTurn && !presenter.Submitted;
        var area = Screen.safeArea;
        if (area.width <= 0 || area.height <= 0) area = new Rect(0,0,Screen.width,Screen.height);
        var rectPanel = strip.GetComponent<RectTransform>();
        float w = Math.Max(1, Screen.width), h = Math.Max(1, Screen.height);
        rectPanel.anchorMin = new Vector2((area.xMin + area.width * (active ? .10f : .25f)) / w, (area.yMin + area.height * .02f) / h);
        rectPanel.anchorMax = new Vector2((area.xMin + area.width * (active ? .90f : .75f)) / w, (area.yMin + area.height * (active ? .16f : .09f)) / h);
        summary.rectTransform.anchorMin = new Vector2(.02f, active ? .68f : .50f);
        status.rectTransform.anchorMin = new Vector2(.02f, active ? .47f : .04f);
        status.rectTransform.anchorMax = new Vector2(.98f, active ? .68f : .49f);
        summary.text = snapshot.JoinPresent
            ? $"Host {snapshot.HostHp} HP   |   You {snapshot.JoinHp} HP · {snapshot.JoinEp} EP   |   {EnemyLabel ?? "Enemy"} {snapshot.EnemyHp} HP"
            : $"Host {snapshot.HostHp} HP   |   Join not in battle   |   {EnemyLabel ?? "Enemy"} {snapshot.EnemyHp} HP";
        status.text = snapshot.State switch
        {
            BattleState.HostTurn => TurnLabel ?? "Waiting for turn",
            BattleState.JoinTurn => presenter.Submitted ? "Action submitted" : "Your turn",
            BattleState.Applying => "Action submitted",
            BattleState.Confirmed => "Confirmed",
            BattleState.Held => "Held",
            BattleState.Victory => "Victory",
            BattleState.Defeat => snapshot.Outcome ?? "Defeat",
            _ => snapshot.Outcome ?? ""
        };
        if (confirmButton != null)
        {
            confirmButton.gameObject.SetActive(active);
            confirmButton.interactable = snapshot.State == BattleState.JoinTurn &&
                !presenter.Submitted && presenter.SelectedCommand != null;
            skin?.ApplyButton(confirmButton, confirmButton.interactable, false);
        }

        var seen = new HashSet<string>();
        int index = 0;
        if (pageTicket != snapshot.Ticket) { choiceScroll = 0; pageTicket = snapshot.Ticket; }
        int count = active ? snapshot.Choices.Count : 0;
        int firstChoice = count <= 4 ? 0 : Math.Clamp(choiceScroll, 0, count - 4);
        int lastChoice = Math.Min(count, firstChoice + 4);
        prev.gameObject.SetActive(count > 4);
        next.gameObject.SetActive(count > 4);
        prev.interactable = firstChoice > 0;
        next.interactable = lastChoice < count;
        for (int choiceIndex = firstChoice; choiceIndex < lastChoice; choiceIndex++)
        {
            var choice = snapshot.Choices[choiceIndex];
            seen.Add(choice.Command);
            if (!choiceButtons.TryGetValue(choice.Command, out var button))
            {
                button = CreateChoice(choice);
                choiceButtons.Add(choice.Command, button);
            }
            button.gameObject.SetActive(true);
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            string cost = choice.EpCost.HasValue ? $"  EP {choice.EpCost}" :
                choice.ResourceCost.HasValue ? $"  Cost {choice.ResourceCost}" : "";
            label.text = choice.Label + cost +
                (choice.Available ? "" : $"  ({choice.AvailabilityReason})");
            var iconTransform = button.transform.Find("Icon");
            if (iconTransform == null)
            {
                var iconObject = new GameObject("Icon");
                iconObject.transform.SetParent(button.transform, false);
                var iconRect = iconObject.AddComponent<RectTransform>();
                iconRect.anchorMin = new Vector2(0.02f, 0.55f);
                iconRect.anchorMax = new Vector2(0.18f, 0.95f);
                iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
                iconObject.AddComponent<Image>().raycastTarget = false;
            }
            var icon = button.transform.Find("Icon").GetComponent<Image>();
            icon.sprite = string.IsNullOrEmpty(choice.IconKey) ? null : skin?.ResolveSkillIcon(choice.IconKey);
            icon.enabled = icon.sprite != null;
            icon.preserveAspect = true;
            label.rectTransform.anchorMin = new Vector2(icon.enabled ? .19f : .02f,0);
            var rect = button.GetComponent<RectTransform>();
            int visibleCount = Math.Min(4, lastChoice - firstChoice);
            float width = visibleCount == 0 ? 0.62f : 0.62f / visibleCount;
            rect.anchorMin = new Vector2(0.08f + index * width, 0.05f);
            rect.anchorMax = new Vector2(0.08f + (index + 1) * width - 0.012f, 0.42f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            button.interactable = snapshot.State == BattleState.JoinTurn &&
                choice.Available && !presenter.Submitted;
            skin?.ApplyButton(button, button.interactable, presenter.SelectedCommand == choice.Command);
            index++;
        }
        foreach (var pair in choiceButtons)
            pair.Value.gameObject.SetActive(seen.Contains(pair.Key));
    }

    private void Build()
    {
        canvas = new GameObject("CoopUi.Battle");
        UnityEngine.Object.DontDestroyOnLoad(canvas);
        var canvasComponent = canvas.AddComponent<Canvas>();
        canvasComponent.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasComponent.sortingOrder = 32003;
        canvas.AddComponent<GraphicRaycaster>();
        var scaler = canvas.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        strip = new GameObject("JoinActionBar");
        strip.transform.SetParent(canvas.transform, false);
        var rect = strip.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.10f, 0.02f);
        rect.anchorMax = new Vector2(0.90f, 0.16f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var background = strip.AddComponent<Image>();
        background.sprite = skin?.Background;
        if (background.sprite && background.sprite.border.sqrMagnitude > 0) background.type = Image.Type.Sliced;
        background.raycastTarget = false;
        summary = AddLabel(strip.transform, "Summary", new Vector2(0.02f, 0.68f),
            new Vector2(0.98f, 0.96f), 18);
        status = AddLabel(strip.transform, "Status", new Vector2(0.02f, 0.48f),
            new Vector2(0.98f, 0.68f), 16);
        var confirmObject = new GameObject("Confirm");
        confirmObject.transform.SetParent(strip.transform, false);
        var confirmRect = confirmObject.AddComponent<RectTransform>();
        confirmRect.anchorMin = new Vector2(0.82f, 0.05f);
        confirmRect.anchorMax = new Vector2(0.98f, 0.42f);
        confirmRect.offsetMin = confirmRect.offsetMax = Vector2.zero;
        confirmButton = confirmObject.AddComponent<Button>();
        var confirmImage = confirmObject.AddComponent<Image>();
        confirmImage.sprite = skin?.Background;
        if (confirmImage.sprite && confirmImage.sprite.border.sqrMagnitude > 0) confirmImage.type = Image.Type.Sliced;
        confirmButton.targetGraphic = confirmImage;
        var confirmLabel = AddLabel(confirmObject.transform, "Label", Vector2.zero, Vector2.one, 18);
        confirmLabel.alignment = TextAlignmentOptions.Center;
        confirmLabel.text = "Confirm";
        confirmButton.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() =>
        {
            if (presenter.Submit()) Repaint();
        }));

        prev = AddArrow("PreviousChoice", new Vector2(0.02f, 0.05f),
            new Vector2(0.07f, 0.42f), -1);
        next = AddArrow("NextChoice", new Vector2(0.73f, 0.05f),
            new Vector2(0.80f, 0.42f), 1);
    }

    private Button CreateChoice(BattleChoice choice)
    {
        var obj = new GameObject("Choice_" + choice.Command);
        obj.transform.SetParent(strip.transform, false);
        var rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.02f, 0.05f);
        rect.anchorMax = new Vector2(0.98f, 0.42f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var button = obj.AddComponent<Button>();
        var image = obj.AddComponent<Image>();
        image.sprite = skin?.Background;
        if (image.sprite && image.sprite.border.sqrMagnitude > 0) image.type = Image.Type.Sliced;
        button.targetGraphic = image;
        var label = AddLabel(obj.transform, "Label", Vector2.zero, Vector2.one, 18);
        label.alignment = TextAlignmentOptions.Center;
        button.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() =>
        {
            if (presenter.Select(choice.Command)) Repaint();
        }));
        return button;
    }

    private Button AddArrow(string name, Vector2 min, Vector2 max, int direction)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(strip.transform, false);
        var rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var button = obj.AddComponent<Button>();
        var image = obj.AddComponent<Image>();
        image.sprite = skin?.Background;
        if (image.sprite && image.sprite.border.sqrMagnitude > 0) image.type = Image.Type.Sliced;
        button.targetGraphic = image;
        var label = AddLabel(obj.transform, "Label", Vector2.zero, Vector2.one, 16);
        label.alignment = TextAlignmentOptions.Center;
        label.text = direction < 0 ? "<" : ">";
        button.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() =>
        {
            var snapshot = presenter?.Snapshot;
            if (snapshot == null) return;
            int count = snapshot.Choices.Count;
            if (count <= 4) return;
            choiceScroll = Math.Clamp(choiceScroll + 4 * direction, 0, count - 4);
            Repaint();
        }));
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
        label.enableAutoSizing = true;
        label.fontSizeMin = 10;
        label.fontSizeMax = size;
        label.color = skin?.NormalText ?? Color.white;
        label.raycastTarget = false;
        return label;
    }

}
