using UnityEngine;

/// <summary>
/// Data required to present and instantiate one playable character.
/// Character-specific animation, combat, and VFX stay on the visual prefab.
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Characters/Character Definition",
    fileName = "Character_")]
public sealed class CharacterDefinition : ScriptableObject
{
    [Header("Identity")]
    [SerializeField] PlayerCharacterId id;
    [SerializeField] string displayName = "Character";
    [SerializeField, TextArea(2, 4)] string description;
    [SerializeField] Color themeColor = Color.white;

    [Header("Availability")]
    [SerializeField] bool implemented;

    [Header("Visual")]
    [SerializeField] GameObject visualPrefab;
    [SerializeField] Vector3 visualLocalPosition;
    [SerializeField] Vector3 visualLocalEulerAngles;
    [SerializeField] Vector3 visualLocalScale = Vector3.one;

    public PlayerCharacterId Id => id;
    public string DisplayName =>
        string.IsNullOrWhiteSpace(displayName)
            ? id.ToString()
            : displayName;
    public string Description => description;
    public Color ThemeColor => themeColor;
    public bool IsImplemented => implemented;
    public GameObject VisualPrefab => visualPrefab;
    public Vector3 VisualLocalPosition => visualLocalPosition;
    public Quaternion VisualLocalRotation =>
        Quaternion.Euler(visualLocalEulerAngles);
    public Vector3 VisualLocalScale =>
        visualLocalScale.sqrMagnitude > 0.0001f
            ? visualLocalScale
            : Vector3.one;
    public bool IsSelectable => implemented && visualPrefab != null;
}
