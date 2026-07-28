using UnityEngine;

/// <summary>
/// 적의 <b>표현(애니메이션)</b>을 행동(<see cref="EnemyController"/>)에서 분리한 어댑터.
/// 컨트롤러는 이 클래스의 메서드만 부르고 Animator 파라미터 이름을 모른다.
///
/// <para><b>없어도 전부 동작해야 한다.</b> 캡슐 placeholder(대조군)는 Animator 가 없고,
/// D6 WebGL 실측(§14-5)에서 "스킨드 메시·애니메이션이 비용의 원인인가"를 가르려면
/// 이 컴포넌트만 떼면 되게 해 둔다. 그래서 <see cref="EnemyController"/> 쪽 호출은
/// 전부 null 허용이다.</para>
///
/// <para>파라미터 계약(Enemy_SkeletonKnight.controller 와 짝):
/// <c>Speed</c>(float, m/s) · <c>AttackSpeed</c>(float, 재생 배율) ·
/// <c>Attack</c>(trigger) · <c>Dead</c>(bool) · <c>DeathVariant</c>(int 0~2).
/// 사격형·돌진형(§6-3)도 같은 계약을 재사용한다.</para>
/// </summary>
public sealed class EnemyAnimator : MonoBehaviour
{
    [Tooltip("비워 두면 자식에서 찾는다 (Visual 프리팹의 Animator)")]
    [SerializeField] Animator animator;

    [Tooltip("공격 클립에서 칼이 실제로 닿는 시점(정규화 0~1). 이 비율만큼 늦게 " +
             "데미지가 들어간다 — 트리거 즉시 피가 깎이면 칼이 움직이기 전에 맞는 " +
             "것처럼 보인다")]
    [SerializeField, Range(0f, 1f)] float attackImpactNormalizedTime = 0.4f;

    static readonly int SpeedParameter = Animator.StringToHash("Speed");
    static readonly int AttackSpeedParameter = Animator.StringToHash("AttackSpeed");
    static readonly int AttackParameter = Animator.StringToHash("Attack");
    static readonly int DeadParameter = Animator.StringToHash("Dead");
    static readonly int DeathVariantParameter =
        Animator.StringToHash("DeathVariant");

    /// <summary>Speed 파라미터 감쇠 시간. 블렌드가 프레임마다 툭툭 튀지 않게 한다.</summary>
    const float SpeedDampTime = 0.1f;

    const int DeathVariantCount = 3;

    float attackClipLength;
    float[] deathClipLengths;
    float attackPlaybackRate = 1f;

    public bool HasAnimator => animator != null;

    /// <summary>
    /// 공격 트리거 후 <b>칼이 닿기까지</b>의 실제 시간(초). 재생 배율이 반영된다.
    /// Animator 가 없으면 0 — 즉시 타격(캡슐 시절 동작 그대로).
    /// </summary>
    public float AttackImpactDelay =>
        HasAnimator && attackClipLength > 0f
            ? attackClipLength * attackImpactNormalizedTime / attackPlaybackRate
            : 0f;

    /// <summary>
    /// 휘두르기 전체가 끝나기까지의 실제 시간(초). <b>공격을 시작했으면 이 시간 동안은
    /// 움직이지 않는다</b> — 대상이 빠져나가도 모션을 끊고 쫓아가면 휘두르다 마는
    /// 것처럼 보이고, 플레이어 입장에서는 회피가 손해가 된다.
    /// </summary>
    public float AttackDuration =>
        HasAnimator && attackClipLength > 0f
            ? attackClipLength / attackPlaybackRate
            : 0f;

    void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        CacheClipLengths();
    }

    /// <summary>
    /// 클립 길이를 컨트롤러에서 읽어 캐시한다. 길이를 직렬화 상수로 박지 않는 이유는
    /// 클립을 교체했을 때 코드가 조용히 틀어지지 않게 하기 위함이다.
    /// </summary>
    void CacheClipLengths()
    {
        deathClipLengths = new float[DeathVariantCount];

        if (animator == null ||
            animator.runtimeAnimatorController == null)
        {
            return;
        }

        foreach (AnimationClip clip in
                 animator.runtimeAnimatorController.animationClips)
        {
            // 사격형의 발사 클립(HumanM@Rifle_Aim01_Shoot01)은 "Attack" 을 담지
            // 않으므로 "Shoot" 도 함께 본다 — 계약(Attack 트리거로 재생)은 같다.
            if (clip.name.Contains("Attack") || clip.name.Contains("Shoot"))
            {
                attackClipLength = clip.length;
            }
            else if (clip.name.Contains("Death"))
            {
                // Death01_A/_B/_C — 마지막 글자로 변형 인덱스를 얻는다.
                int variant = clip.name[^1] switch
                {
                    'A' => 0, 'B' => 1, 'C' => 2, _ => -1,
                };
                if (variant >= 0)
                    deathClipLengths[variant] = clip.length;
            }
        }
    }

    /// <summary>매 프레임. 평면 이동 속도(m/s)를 로코모션 블렌드에 넣는다.</summary>
    public void SetLocomotionSpeed(float metersPerSecond)
    {
        if (animator == null)
            return;

        animator.SetFloat(
            SpeedParameter, metersPerSecond, SpeedDampTime, Time.deltaTime);
    }

    /// <summary>
    /// 공격 주기(초)에 맞춰 클립 재생 배율을 정한다. 클립(1.5초)이 주기(1.2초)보다
    /// 길면 압축한다 — <b>데이터(EnemyDefinition)가 애니메이션을 지배</b>해야 밸런스를
    /// 고칠 때 애니메이션이 자동으로 따라온다.
    ///
    /// <para>1 아래로는 내리지 않는다. 주기가 길어졌다고 휘두르기를 슬로모션으로
    /// 만들면 안 된다 — 빨리 휘두르고 나머지는 대기가 맞다.</para>
    /// </summary>
    public void SetAttackInterval(float seconds)
    {
        if (animator == null || attackClipLength <= 0f || seconds <= 0f)
            return;

        attackPlaybackRate = Mathf.Max(1f, attackClipLength / seconds);
        animator.SetFloat(AttackSpeedParameter, attackPlaybackRate);
    }

    public void PlayAttack()
    {
        if (animator == null)
            return;

        animator.ResetTrigger(AttackParameter);
        animator.SetTrigger(AttackParameter);
    }

    /// <summary>
    /// 죽음 변형을 <b>지금</b> 뽑아 재생하고 그 클립 길이(초)를 돌려준다. 스폰 시가
    /// 아니라 사망 시에 뽑는 이유는, 풀에서 재사용되는 같은 인스턴스가 늘 같은 죽음을
    /// 보이지 않게 하기 위함이다.
    /// </summary>
    public float PlayDeath()
    {
        if (animator == null)
            return 0f;

        int variant = Random.Range(0, DeathVariantCount);
        animator.SetInteger(DeathVariantParameter, variant);
        animator.SetBool(DeadParameter, true);

        float length = deathClipLengths[variant];
        return length > 0f ? length : 0.8f; // 캐시 실패 시 실측 클립 평균으로
    }

    /// <summary>
    /// 풀 재사용 리셋. <see cref="Animator.Rebind"/> 는 상태를 기본(Locomotion)으로
    /// 되돌리고 파라미터를 기본값으로 리셋하며 <b>본을 bind pose 로 되돌린다</b> —
    /// 이게 없으면 부활한 적이 한 프레임 시체 포즈로 서 있다. 직후
    /// <c>Update(0)</c> 으로 그 한 프레임마저 없앤다.
    /// </summary>
    public void ResetForPool()
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        animator.Rebind();
        animator.Update(0f);
    }
}
