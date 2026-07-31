using UnityEngine;

/// <summary>
/// 플레이어 효과음과 재생 설정을 한곳에서 조절하는 데이터 에셋.
/// </summary>
[CreateAssetMenu(menuName = "NAN2026/Player SFX Set", fileName = "PlayerSfx_")]
public sealed class PlayerSfxSet : ScriptableObject
{
    [System.Serializable]
    public sealed class Entry
    {
        public AudioClip[] clips;
        [Range(0f, 1f)] public float volume = 1f;
        [Range(0.5f, 1.5f)] public float pitch = 1f;
        [Range(0f, 0.3f)] public float pitchJitter = 0.04f;
        [Range(0f, 1f)] public float chance = 1f;

        public AudioClip Pick()
        {
            if (clips == null || clips.Length == 0)
                return null;

            return clips[Random.Range(0, clips.Length)];
        }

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
                return Pick();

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

    [Header("기본 공격")]
    [Tooltip("마우스 좌클릭의 각 베기 타이밍에 재생할 효과음")]
    public Entry lightAttack = new();

    [Tooltip("마우스 우클릭 원형 베기 타이밍에 재생할 효과음")]
    public Entry heavyAttack = new();

    [Header("스킬 효과음")]
    [Tooltip("마우스 우클릭 강공격이 시작될 때 재생할 기 모으기 효과음")]
    public Entry heavyAttackCharge = new();

    [Tooltip("E 도약 공격으로 지면을 내려찍는 순간 재생할 충격 효과음")]
    public Entry eSkillImpact = new();

    [Header("이동")]
    [Tooltip("구르기가 실제로 시작될 때 재생할 옷과 장비 마찰음")]
    public Entry dodge = new();

    [Tooltip("걷기 착지마다 재생할 발소리")]
    public Entry walkFootstep = new();

    [Tooltip("달리기 착지마다 재생할 발소리")]
    public Entry runFootstep = new();

    [Tooltip("걷기 발소리 뒤에 확률적으로 겹쳐 재생할 철갑옷 소리")]
    public Entry walkArmor = new();

    [Tooltip("달리기 발소리 뒤에 확률적으로 겹쳐 재생할 철갑옷 소리")]
    public Entry runArmor = new();

    [Tooltip("걷기 갑옷 소리가 난 뒤 강제로 쉬는 발걸음 수")]
    [Min(0)] public int walkArmorSilentSteps = 2;

    [Tooltip("달리기 갑옷 소리가 난 뒤 강제로 쉬는 발걸음 수")]
    [Min(0)] public int runArmorSilentSteps = 1;

    [Tooltip("발소리 뒤에 철갑옷 소리를 늦춰 재생하는 시간(초)")]
    [Range(0f, 0.15f)] public float armorDelay = 0.035f;
}
