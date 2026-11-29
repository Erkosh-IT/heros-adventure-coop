using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WuLin;
using System;
using System.Globalization;
using System.Collections.Generic;

namespace HerosAdventureCoop.Ui;

// Capture on the Unity thread when a native UI is available. Only visual assets
// are retained. The donor widgets keep their listeners, navigation and ownership.
public sealed class NativeUiSkin : IUiSkin
{
    public TMP_FontAsset Font { get; }
    public Sprite Background { get; }
    public Sprite Slot { get; }
    public Sprite Selected { get; }
    public Sprite Disabled { get; }
    public Color NormalText { get; }
    public Color SelectedText { get; }
    public Color DisabledText { get; }
    private readonly ColorBlock colors;
    private readonly SpriteState sprites;
    private readonly Selectable.Transition transition;

    private readonly Dictionary<int, Sprite> items = new();
    private NativeUiSkin(TMP_Text text, Sprite background, Button button, ItemButton item, Color selectedText, Color disabledText)
    {
        Font = text.font;
        Background = background;
        Slot = item && item.rarity && item.rarity.sprite ? item.rarity.sprite : button.image && button.image.sprite ? button.image.sprite : background;
        colors = button.colors;
        sprites = button.spriteState;
        transition = button.transition;
        Selected = item && item.selectImg && item.selectImg.sprite ? item.selectImg.sprite : sprites.selectedSprite;
        Disabled = sprites.disabledSprite;
        NormalText = text.color;
        SelectedText = selectedText;
        DisabledText = disabledText;
    }

    public static NativeUiSkin Capture(NpcBigTalk dialogue, InteractiveUi menu, ItemButton item)
    {
        if (!dialogue || !dialogue.talkingText || !dialogue.talkingText.font || !dialogue.spriteBgDefault ||
            !menu || !menu.genricSelectionButton || !menu.genricSelectionButton.image)
            return null;
        return new NativeUiSkin(dialogue.talkingText, dialogue.spriteBgDefault, menu.genricSelectionButton, item,
            dialogue.nameText ? dialogue.nameText.color : dialogue.talkingText.color, menu.disabledOptionTextColor);
    }

    // Some scenes have a loaded inventory/menu skin before their first NPC dialogue.
    public static NativeUiSkin Capture(TMP_Text text, Sprite background, Button button, ItemButton item)
    {
        if (!text || !text.font || !background || !button) return null;
        return new NativeUiSkin(text, background, button, item, text.color, button.colors.disabledColor);
    }

    public void ApplyButton(Button button, bool enabled, bool selected)
    {
        button.interactable = enabled;
        button.colors = colors;
        button.spriteState = sprites;
        button.transition = transition == Selectable.Transition.Animation ? Selectable.Transition.ColorTint : transition;
        var image = button.image;
        if (image) image.overrideSprite = !enabled && Disabled ? Disabled : selected && Selected ? Selected : null;
        var label = button.GetComponentInChildren<TextMeshProUGUI>();
        if (label) label.color = !enabled ? DisabledText : selected ? SelectedText : NormalText;
    }

    private static int Id(string key, string prefix)
    {
        if (key == null) return 0;
        if (key.StartsWith(prefix, StringComparison.Ordinal)) key = key.Substring(prefix.Length);
        return int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0 ? id : 0;
    }

    // Use a live bag row when present. A detached instance supplies the stock
    // localized description for a stash-only row without assigning an inventory.
    private static GameItemInstance DisplayItem(int id)
    {
        if (id <= 0 || !PlayerTeamManager.HasInstance) return null;
        var rows = PlayerTeamManager.Instance.TeamInventory?.Contents;
        if (rows != null)
            for (int i=0; i<rows.Count; i++)
                if (rows[i]?.TempleteId == id) return rows[i];
        var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(id);
        if (data == null) return null;
        var detached = new GameItemInstance(id, 1, -1);
        return detached.IsValid && detached.TempleteId == id ? detached : null;
    }
    private readonly Dictionary<int, string> itemNames = new();
    private readonly Dictionary<int, string> itemInfos = new();
    public string ItemName(int id)
    {
        if (id <= 0) return null;
        if (itemNames.TryGetValue(id, out var cached)) return cached;
        var name = DisplayItem(id)?.ItemName;
        if (!string.IsNullOrWhiteSpace(name)) itemNames[id] = name;
        return name;
    }
    public Sprite ResolveItemIcon(string key)
    {
        int id = Id(key, "item:");
        if (id <= 0) return null;
        if (items.TryGetValue(id, out var icon) && icon) return icon;
        icon = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(id)?.GetIcon();
        if (icon) items[id] = icon;
        return icon;
    }
    public static KungfuInstance GetOwnedSkill(int id)
    {
        var owner = PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance.PlayerDataInstance : null;
        var skills = owner?.KungfuInstances;
        if (skills != null)
            for (int i=0; i<skills.Count; i++) {
                var skill = skills[i];
                if (skill?.TempleteUid == id && skill.GameCharacterInstance?.Pointer == owner.Pointer) return skill;
            }
        return null;
    }
    public Sprite ResolveSkillIcon(string key) => GetOwnedSkill(Id(key, "skill:"))?.GetIcon();
    public string ResolveTooltip(string key)
    {
        int id = Id(key, "item:");
        if (id <= 0) return null;
        if (itemInfos.TryGetValue(id, out var cached)) return cached;
        var info = DisplayItem(id)?.ItemInfo;
        if (!string.IsNullOrWhiteSpace(info)) itemInfos[id] = info;
        return info;
    }
}
