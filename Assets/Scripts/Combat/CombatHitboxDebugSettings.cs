using UnityEngine;

/// <summary>
/// Scene-wide PIE hitbox-debug switch. Put one on the player object and use
/// its Inspector checkbox to hide or show every combat debug renderer.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class CombatHitboxDebugSettings : MonoBehaviour
{
    [Header("PIE combat debug")]
    [Tooltip("플레이어·E 스킬·적의 모든 피격 판정 디버그 선을 함께 표시합니다.")]
    [SerializeField] bool showAllCombatHitboxes = true;

    public static bool ShowAllCombatHitboxes { get; private set; } = true;

    void OnEnable()
    {
        ApplySetting();
    }

    void OnValidate()
    {
        ApplySetting();
    }

    void OnDisable()
    {
        ShowAllCombatHitboxes = true;
    }

    void ApplySetting()
    {
        ShowAllCombatHitboxes = showAllCombatHitboxes;
    }
}
