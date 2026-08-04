using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 소서리스의 공격·스킬·음성 사운드를 한 곳에서 관리하는 설정.
/// Q, E와 음성 항목도 구현 시 이 에셋에 계속 추가한다.
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Sorceress SFX Set",
    fileName = "SorceressSfx_")]
public sealed class SorceressSfxSet : ScriptableObject
{
    [System.Serializable]
    public sealed class Entry
    {
        public AudioClip[] clips;
        [Range(0f, 1f)] public float volume = 1f;
        [Range(0.5f, 1.5f)] public float pitch = 1f;
        [Range(0f, 0.3f)] public float pitchJitter = 0.04f;

        public AudioClip PickExcluding(AudioClip previous)
        {
            if (clips == null || clips.Length == 0)
                return null;
            if (clips.Length == 1)
                return clips[0];

            int availableCount = 0;
            for (int index = 0; index < clips.Length; index++)
            {
                if (clips[index] != null && clips[index] != previous)
                    availableCount++;
            }

            if (availableCount == 0)
                return clips[Random.Range(0, clips.Length)];

            int selected = Random.Range(0, availableCount);
            for (int index = 0; index < clips.Length; index++)
            {
                AudioClip clip = clips[index];
                if (clip == null || clip == previous)
                    continue;
                if (selected-- == 0)
                    return clip;
            }

            return null;
        }
    }

    [Header("LMB — 화염구")]
    [Tooltip("화염구가 손에서 발사되는 프레임에 재생합니다.")]
    [FormerlySerializedAs("cast")]
    public Entry lmbCast = new();

    [Tooltip("화염구가 적 또는 지형에 충돌한 위치에서 재생합니다.")]
    [FormerlySerializedAs("impact")]
    public Entry lmbImpact = new();

    [Header("RMB — 연쇄 번개")]
    [Tooltip("공격 애니메이션과 손의 전기 충전이 시작될 때 재생합니다.")]
    public Entry rmbCast = new();

    [Tooltip("다음 적에게 번개가 전이되기 시작할 때 재생합니다.")]
    public Entry rmbBounce = new();
}
