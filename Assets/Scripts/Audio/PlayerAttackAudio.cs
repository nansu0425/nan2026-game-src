using UnityEngine;

/// <summary>
/// 다크 나이트 플레이어의 검 휘두르기 소리.
///
/// <para><see cref="AudioSource"/> 를 직접 소유하지 않는다. 적 사운드와 동일하게
/// 실제 출력과 보이스 예산은 <see cref="SfxPlayer"/> 가 맡고, 이 컴포넌트는
/// 공격 판정 시작 이벤트에서 어떤 클립을 낼지만 고른다.</para>
///
/// <para>약공격은 한 애니메이션 안에 두 번의 판정 구간이 있으므로 각 구간마다
/// 후보를 다시 뽑는다. 강공격은 원형 베기 판정 구간이 하나라 한 번만 난다.</para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(DarkKnightPrimaryAttackCombat))]
public sealed class PlayerAttackAudio : MonoBehaviour
{
    const int PrimaryAttackIndex = 0;
    const int HeavyAttackIndex = 1;
    const float SourceHeight = 1.1f;

    [Header("플레이어 효과음 설정")]
    [SerializeField] PlayerSfxSet sfx;

    DarkKnightPrimaryAttackCombat attackCombat;

    void Awake()
    {
        attackCombat = GetComponent<DarkKnightPrimaryAttackCombat>();
    }

    void OnEnable()
    {
        if (attackCombat == null)
            attackCombat = GetComponent<DarkKnightPrimaryAttackCombat>();

        attackCombat.SwingStarted += OnSwingStarted;
    }

    void OnDisable()
    {
        if (attackCombat != null)
            attackCombat.SwingStarted -= OnSwingStarted;
    }

    void OnSwingStarted(int attackIndex, int _)
    {
        PlayerSfxSet.Entry entry = attackIndex switch
        {
            PrimaryAttackIndex => sfx != null ? sfx.lightAttack : null,
            HeavyAttackIndex => sfx != null ? sfx.heavyAttack : null,
            _ => null,
        };

        AudioClip clip = entry?.Pick();
        if (clip == null)
            return;

        SfxPlayer.Play(
            clip,
            transform.position + Vector3.up * SourceHeight,
            SfxCategory.Action,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }
}
