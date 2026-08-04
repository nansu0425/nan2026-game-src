using UnityEngine;

/// <summary>
/// Sorceress fire-bolt audio settings. Each entry remains editable and
/// previewable without changing combat code.
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Sorceress Fire Bolt SFX Set",
    fileName = "SorceressFireBoltSfx_")]
public sealed class SorceressFireBoltSfxSet : ScriptableObject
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

    [Header("LMB 발사")]
    [Tooltip("실제 투사체가 손에서 발사되는 프레임에 재생됩니다.")]
    public Entry cast = new();

    [Header("적중")]
    [Tooltip("투사체가 충돌한 위치에서 한 번 재생됩니다.")]
    public Entry impact = new();

}
