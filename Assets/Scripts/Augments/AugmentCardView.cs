using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class AugmentCardView : MonoBehaviour,
    IPointerEnterHandler,
    ISelectHandler
{
    Button button;
    Image background;
    Image accentBar;
    Outline outline;
    Text categoryText;
    Image iconImage;
    Text emblemText;
    Text titleText;
    Text descriptionText;
    Text stackText;
    SegmentedStackGauge stackGauge;
    Text skillBadgeText;

    AugmentDefinition definition;
    Color baseBackground;
    Color categoryColor;
    Action<AugmentDefinition> selected;

    public event Action<AugmentCardView> Focused;

    public Button Button => button;
    public AugmentDefinition Definition => definition;
    public bool HasDefinition => definition != null;

    public void Configure(
        Button cardButton,
        Image cardBackground,
        Image cardAccent,
        Outline cardOutline,
        Text categoryLabel,
        Image icon,
        Text emblem,
        Text title,
        Text description,
        Text stack,
        SegmentedStackGauge gauge,
        Text skillBadge)
    {
        button = cardButton;
        background = cardBackground;
        accentBar = cardAccent;
        outline = cardOutline;
        categoryText = categoryLabel;
        iconImage = icon;
        emblemText = emblem;
        titleText = title;
        descriptionText = description;
        stackText = stack;
        stackGauge = gauge;
        skillBadgeText = skillBadge;
    }

    public void Bind(
        AugmentDefinition augment,
        int currentStack,
        string valuePreview,
        Action<AugmentDefinition> onSelected)
    {
        definition = augment;
        selected = onSelected;
        gameObject.SetActive(definition != null);
        if (definition == null)
            return;

        categoryColor = definition.CategoryColor;
        baseBackground = background.sprite != null
            ? Color.Lerp(Color.white, categoryColor, 0.08f)
            : Color.Lerp(
                new Color(0.035f, 0.026f, 0.025f, 1f),
                categoryColor,
                0.16f);
        background.color = baseBackground;
        accentBar.color = categoryColor;
        accentBar.gameObject.SetActive(false);
        outline.effectColor =
            new Color(categoryColor.r, categoryColor.g, categoryColor.b, 0.82f);
        categoryText.text = definition.CategoryLabel;
        categoryText.color = categoryColor;
        iconImage.sprite = definition.Icon;
        iconImage.gameObject.SetActive(definition.Icon != null);
        emblemText.text = definition.Emblem;
        emblemText.color = categoryColor;
        emblemText.gameObject.SetActive(definition.Icon == null);
        titleText.text = definition.DisplayName.ToUpperInvariant();
        descriptionText.text = definition.Description;
        stackText.text = valuePreview;
        stackText.color = Color.Lerp(Color.white, categoryColor, 0.42f);
        stackText.gameObject.SetActive(!string.IsNullOrWhiteSpace(valuePreview));
        stackGauge.SetValue(
            currentStack,
            definition.MaxStack,
            categoryColor);
        skillBadgeText.text = definition.TargetSkill switch
        {
            AugmentTargetSkill.Q => "Q",
            AugmentTargetSkill.E => "E",
            _ => string.Empty,
        };
        skillBadgeText.gameObject.SetActive(
            definition.TargetSkill != AugmentTargetSkill.None);

        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => selected?.Invoke(definition));
        SetSelected(false);
    }

    public void SetSelected(bool value)
    {
        if (definition == null)
            return;

        outline.effectDistance = value
            ? new Vector2(5f, -5f)
            : new Vector2(2f, -2f);
        background.color = value
            ? Color.Lerp(baseBackground, categoryColor, 0.16f)
            : baseBackground;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        Focused?.Invoke(this);
    }

    public void OnSelect(BaseEventData eventData)
    {
        Focused?.Invoke(this);
    }
}
