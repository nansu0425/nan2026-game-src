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

    [Header("E — 메테오")]
    [Tooltip("메테오가 생성되어 낙하하기 시작할 때 재생합니다.")]
    public Entry eMeteorFall = new();

    [Tooltip("메테오가 지면에 충돌할 때 재생합니다.")]
    public Entry eMeteorImpact = new();

    [Tooltip("주 메테오가 남긴 잔불이 유지되는 동안 반복 재생합니다.")]
    public Entry eEmberLoop = new();

    [Header("Q — 얼음 파동")]
    [Tooltip("Q 스킬의 얼음 파동이 생성될 때 재생합니다.")]
    public Entry qCast = new();

    [Tooltip("얼음 파동에 맞아 실제로 빙결된 적의 위치에서 재생합니다.")]
    public Entry qFreezeImpact = new();

    [Header("이동")]
    [Tooltip("소서리스가 회피 구르기를 시작할 때 재생합니다.")]
    public Entry dodge = new();

    [Tooltip("소서리스의 걷기 발 디딤마다 재생합니다.")]
    public Entry walkFootstep = new();

    [Tooltip("소서리스의 달리기 발 디딤마다 재생합니다.")]
    public Entry runFootstep = new();

    [Header("음성")]
    [Tooltip("LMB 또는 RMB 공격 시작 시 확률적으로 재생합니다.")]
    public Entry attackVocal = new();

    [Tooltip("LMB 또는 RMB 공격 음성의 재생 확률입니다.")]
    [Range(0f, 1f)] public float attackVocalChance = 0.35f;

    [Tooltip("Q 스킬 시전 시작 시 항상 재생합니다.")]
    public Entry qCastVocal = new();

    [Tooltip("E 스킬 시전 시작 시 항상 재생합니다.")]
    public Entry eCastVocal = new();

    [Tooltip("피격 시 다른 소서리스 음성이 없을 때 재생합니다.")]
    public Entry hurtVocal = new();

    [Tooltip("사망 연출 구현을 위해 미리 보관하는 음성입니다.")]
    public Entry deathVocal = new();
}

/// <summary>
/// 메테오처럼 이동하거나 정해진 수명 동안 유지되는 효과에 붙이는 3D 음원.
/// 일반 단발음은 SfxPlayer를 사용하고, 오브젝트를 따라가거나 정확한 시점에
/// 중단해야 하는 음원만 이 경로를 사용한다.
/// </summary>
public static class SorceressSpatialAudio
{
    public static AudioSource PlayAttached(
        GameObject host,
        SorceressSfxSet.Entry entry,
        AudioClip previous,
        bool loop,
        out AudioClip selectedClip)
    {
        selectedClip = entry?.PickExcluding(previous);
        if (host == null || selectedClip == null || entry.volume <= 0f)
            return null;

        AudioSource source = null;
        AudioSource[] existingSources = host.GetComponents<AudioSource>();
        foreach (AudioSource existingSource in existingSources)
        {
            if (existingSource != null && !existingSource.isPlaying)
            {
                source = existingSource;
                break;
            }
        }
        source ??= host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = selectedClip;
        source.volume = entry.volume;
        float jitter = Mathf.Clamp(entry.pitchJitter, 0f, 0.3f);
        source.pitch = Mathf.Clamp(
            entry.pitch * Random.Range(1f - jitter, 1f + jitter),
            0.5f,
            1.5f);
        source.loop = loop;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 3f;
        source.maxDistance = 35f;
        source.dopplerLevel = 0f;
        source.Play();
        return source;
    }
}
