using UnityEngine;

/// <summary>
/// Character-independent player sounds shared by every playable character.
/// </summary>
[CreateAssetMenu(menuName = "NAN2026/Player Common SFX Set", fileName = "PlayerSfx_Common")]
public sealed class PlayerCommonSfxSet : ScriptableObject
{
    [Header("회복 물약")]
    [Tooltip("회복 물약 사용이 실제로 성공했을 때 재생하는 음용 효과음")]
    public PlayerSfxSet.Entry potionUse = new();
}
