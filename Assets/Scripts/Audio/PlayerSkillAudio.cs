using UnityEngine;

/// <summary>
/// 다크 나이트의 강공격 충전음과 E 도약 공격 임팩트음을 재생한다.
/// 입력 시점이 아니라 실제 공격 시작·임팩트 이벤트를 구독하므로 실패하거나
/// 버려진 입력에서는 소리가 나지 않는다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(DarkKnightESkillCombat))]
public sealed class PlayerSkillAudio : MonoBehaviour
{
    const int HeavyAttackIndex = 1;
    const float SourceHeight = 1.1f;
    const float EImpactForwardOffset = 0.6f;
    const float EImpactHeight = 0.1f;

    [Header("플레이어 스킬 효과음 설정")]
    [SerializeField] PlayerSfxSet sfx;

    WebGLTestPlayerController controller;
    DarkKnightESkillCombat eSkillCombat;

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        ResolveDependencies();

        if (controller != null)
            controller.AttackStarted += OnAttackStarted;

        if (eSkillCombat != null)
            eSkillCombat.ImpactTriggered += OnESkillImpact;
    }

    void OnDisable()
    {
        if (controller != null)
            controller.AttackStarted -= OnAttackStarted;

        if (eSkillCombat != null)
            eSkillCombat.ImpactTriggered -= OnESkillImpact;
    }

    void ResolveDependencies()
    {
        if (controller == null)
            controller = GetComponentInParent<WebGLTestPlayerController>();
        if (eSkillCombat == null)
            eSkillCombat = GetComponent<DarkKnightESkillCombat>();
    }

    void OnAttackStarted(int attackIndex)
    {
        if (attackIndex != HeavyAttackIndex)
            return;

        Play(
            sfx != null ? sfx.heavyAttackCharge : null,
            transform.position + Vector3.up * SourceHeight,
            SfxCategory.Action);
    }

    void OnESkillImpact()
    {
        Vector3 forward = controller != null
            ? controller.transform.forward
            : transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        Vector3 position = transform.position +
            forward * EImpactForwardOffset +
            Vector3.up * EImpactHeight;
        Play(
            sfx != null ? sfx.eSkillImpact : null,
            position,
            SfxCategory.Impact);
    }

    void Play(
        PlayerSfxSet.Entry entry,
        Vector3 position,
        SfxCategory category)
    {
        if (entry == null ||
            entry.chance <= 0f ||
            Random.value > entry.chance)
        {
            return;
        }

        AudioClip clip = entry.Pick();
        if (clip == null)
            return;

        SfxPlayer.Play(
            clip,
            position,
            category,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }
}
