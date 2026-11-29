using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace HerosAdventureCoop.Ui;

public interface IUiSkin
{
    TMP_FontAsset Font { get; }
    Sprite Background { get; }
    Sprite Slot { get; }
    Sprite Selected { get; }
    Sprite Disabled { get; }
    Color NormalText { get; }
    Color SelectedText { get; }
    Color DisabledText { get; }

    void ApplyButton(Button button, bool enabled, bool selected);
    Sprite ResolveItemIcon(string iconKey);
    Sprite ResolveSkillIcon(string iconKey);
    string ResolveTooltip(string tooltipKey);
}
