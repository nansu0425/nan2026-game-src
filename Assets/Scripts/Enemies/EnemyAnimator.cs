using System;
using System.Collections.Generic;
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
/// <c>Attack</c>(trigger) · <c>Damage</c>(trigger) · <c>DamageVariant</c>(int) ·
/// <c>Dead</c>(bool) · <c>DeathVariant</c>(int).
/// 사격형·돌진형(§6-3)도 같은 계약을 재사용한다.</para>
///
/// <para><b>변형 개수는 상수가 아니다</b> — <see cref="EnemyAnimationClipManifest"/> 가
/// 셋업이 실제로 넣은 클립 목록을 들고 있고, 그 길이가 곧 변형 수다. 예전에는
/// <c>DeathVariantCount = 3</c> 이 런타임과 셋업 양쪽에 따로 박혀 있었다.</para>
/// </summary>
public sealed class EnemyAnimator : MonoBehaviour
{
    [Tooltip("비워 두면 자식에서 찾는다 (Visual 프리팹의 Animator)")]
    [SerializeField] Animator animator;

    static readonly int SpeedParameter = Animator.StringToHash("Speed");
    static readonly int AttackSpeedParameter = Animator.StringToHash("AttackSpeed");
    static readonly int AttackParameter = Animator.StringToHash("Attack");
    static readonly int DamageParameter = Animator.StringToHash("Damage");
    static readonly int DamageVariantParameter =
        Animator.StringToHash("DamageVariant");
    static readonly int DeadParameter = Animator.StringToHash("Dead");
    static readonly int DeathVariantParameter =
        Animator.StringToHash("DeathVariant");
    static readonly int ChargeWindupParameter =
        Animator.StringToHash("ChargeWindup");
    static readonly int ChargingParameter = Animator.StringToHash("Charging");
    static readonly int ChargeWindupSpeedParameter =
        Animator.StringToHash("ChargeWindupSpeed");
    static readonly int LocomotionState =
        Animator.StringToHash("Base Layer.Locomotion");
    static readonly int SpawnState = Animator.StringToHash("Base Layer.Summon");
    static readonly int SpawnSpeedParameter = Animator.StringToHash("SpawnSpeed");

    /// <summary>Speed 파라미터 감쇠 시간. 블렌드가 프레임마다 툭툭 튀지 않게 한다.</summary>
    const float SpeedDampTime = 0.1f;

    /// <summary>
    /// 사망 클립 길이를 못 구했을 때의 대체값(초). 시체가 사라지는 시점을 정하는 데만
    /// 쓰이므로 틀려도 치명적이지 않지만, 여기로 떨어졌다면 매니페스트가 컨트롤러와
    /// 어긋난 것이다 — <see cref="CacheClipLengths"/> 가 경고를 남긴다.
    /// </summary>
    const float FallbackDeathClipLength = 0.8f;

    /// <summary>피격 클립 길이를 못 구했을 때의 대체값(초).</summary>
    const float FallbackDamageClipLength = 0.6f;

    /// <summary>
    /// 상체 레이어 weight 를 0↔1 로 옮기는 데 걸리는 시간(초). 즉시 바꾸면 팔이
    /// 한 프레임에 튀고, 길면 돌진이 끝난 뒤에도 팔을 휘젓는다.
    /// </summary>
    const float ChargeLayerBlendSeconds = 0.15f;

    float attackClipLength;
    float[] deathClipLengths = Array.Empty<float>();
    float[] damageClipLengths = Array.Empty<float>();
    float attackPlaybackRate = 1f;
    float attackSpeedMultiplier = 1f;
    float chargeWindupClipLength;
    float spawnClipLength;

    /// <summary>돌진 중 상체를 덮는 레이어 인덱스. 돌진형이 아니면 비어 있다.</summary>
    int[] chargeUpperLayers = Array.Empty<int>();

    /// <summary>
    /// 이 적의 컨트롤러가 <b>돌진 파라미터를 갖고 있는가</b>. 없는 컨트롤러에
    /// <c>SetBool("Charging")</c> 을 부르면 Unity 가 프레임마다
    /// <c>Parameter 'Hash ...' does not exist</c> 를 뱉는다 — 사망·풀 리셋은
    /// <b>모든 유형</b>이 타는 경로라 스켈레톤 쪽에서 그대로 터졌다.
    /// </summary>
    bool hasChargeParameters;

    /// <summary>상체 레이어가 향하는 weight. 0 이면 내려가는 중이다.</summary>
    float chargeLayerTargetWeight;
    float speedBeforeCrowdControlStun = 1f;
    bool crowdControlStunned;

    public bool HasAnimator => animator != null;
    public Transform VisualRoot
    {
        get
        {
            if (animator == null)
                return null;
            Transform visual = animator.transform;
            while (visual.parent != null && visual.parent != transform)
                visual = visual.parent;
            return visual;
        }
    }
    public bool IsCrowdControlStunned => crowdControlStunned;

    /// <summary>재생할 피격 변형이 하나라도 있는가.</summary>
    public bool HasDamageMotion => animator != null && damageClipLengths.Length > 0;

    /// <summary>
    /// 휘두르기 전체가 끝나기까지의 실제 시간(초). <b>공격을 시작했으면 이 시간 동안은
    /// 움직이지 않는다</b> — 대상이 빠져나가도 모션을 끊고 쫓아가면 휘두르다 마는
    /// 것처럼 보이고, 플레이어 입장에서는 회피가 손해가 된다.
    /// </summary>
    public float AttackDuration =>
        HasAnimator && attackClipLength > 0f
            ? attackClipLength / EffectiveAttackPlaybackRate
            : 0f;

    float EffectiveAttackPlaybackRate => Mathf.Max(
        0.1f,
        attackPlaybackRate * attackSpeedMultiplier);

    void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator != null)
        {
            EnemyAttackAnimationEventRelay relay =
                animator.GetComponent<EnemyAttackAnimationEventRelay>();
            if (relay == null)
                relay = animator.gameObject.AddComponent<
                    EnemyAttackAnimationEventRelay>();

            relay.Initialize(GetComponent<EnemyController>());
        }

        CacheClipLengths();
    }

    /// <summary>
    /// 클립 길이를 컨트롤러에서 읽어 캐시한다. 길이를 직렬화 상수로 박지 않는 이유는
    /// 클립을 교체했을 때 코드가 조용히 틀어지지 않게 하기 위함이다.
    ///
    /// <para><b>어느 클립이 무엇인지는 이름으로 추측하지 않는다</b> —
    /// <see cref="EnemyAnimationClipManifest"/> 가 셋업이 넣은 목록을 그대로 들고
    /// 있으므로 이름과 인덱스를 거기서 받는다. 이름 규칙(끝글자가 변형 인덱스)에
    /// 기대던 시절에는 다른 팩 클립을 섞는 순간 조용히 틀어졌다.</para>
    /// </summary>
    void CacheClipLengths()
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        EnemyAnimationClipManifest manifest =
            GetComponentInChildren<EnemyAnimationClipManifest>();
        if (manifest == null)
        {
            Debug.LogWarning(
                "[EnemyAnimator] EnemyAnimationClipManifest 를 찾지 못했습니다. " +
                "클립 길이를 알 수 없어 공격 재생 배율과 시체 유지 시간이 대체값으로 " +
                "떨어집니다. 해당 적의 셋업 메뉴를 다시 실행하세요.",
                this);
            return;
        }

        Dictionary<string, float> lengthByName = new(StringComparer.Ordinal);
        foreach (AnimationClip clip in
                 animator.runtimeAnimatorController.animationClips)
        {
            lengthByName[clip.name] = clip.length;
        }

        attackClipLength = LookUpLength(lengthByName, manifest.AttackClipName);
        lengthByName.TryGetValue("Freehang Climb", out spawnClipLength);

        damageClipLengths = new float[manifest.DamageClipNames.Count];
        for (int index = 0; index < damageClipLengths.Length; index++)
        {
            damageClipLengths[index] =
                LookUpLength(lengthByName, manifest.DamageClipNames[index]);
        }

        deathClipLengths = new float[manifest.DeathClipNames.Count];
        for (int index = 0; index < deathClipLengths.Length; index++)
        {
            deathClipLengths[index] =
                LookUpLength(lengthByName, manifest.DeathClipNames[index]);
        }

        hasChargeParameters = !string.IsNullOrEmpty(manifest.ChargeWindupClipName);
        if (!hasChargeParameters)
            return;

        chargeWindupClipLength =
            LookUpLength(lengthByName, manifest.ChargeWindupClipName);
        CacheChargeUpperLayers(manifest);
    }

    /// <summary>
    /// 상체 레이어를 <b>이름으로</b> 찾는다. 인덱스를 박아 두면 레이어가 하나 늘거나
    /// 순서가 바뀌는 순간 엉뚱한 레이어의 weight 를 올리는데, 증상이 "가끔 팔이
    /// 이상하다"라서 원인까지 거리가 멀다.
    /// </summary>
    void CacheChargeUpperLayers(EnemyAnimationClipManifest manifest)
    {
        IReadOnlyList<string> names = manifest.ChargeUpperLayerNames;
        if (names.Count == 0)
            return;

        List<int> layers = new(names.Count);
        foreach (string name in names)
        {
            int index = animator.GetLayerIndex(name);
            if (index < 0)
            {
                Debug.LogWarning(
                    $"[EnemyAnimator] 상체 레이어 '{name}' 이 컨트롤러에 " +
                    "없습니다. 셋업 메뉴를 다시 실행하세요.",
                    this);
                continue;
            }

            layers.Add(index);
        }

        chargeUpperLayers = layers.ToArray();
    }

    /// <summary>
    /// 매니페스트에 적힌 이름이 컨트롤러에 실제로 없으면 <b>소리를 낸다.</b> 조용히 0 을
    /// 돌려주면 증상(타이밍이 미묘하게 어긋난다)에서 원인(셋업 재실행 누락)까지
    /// 거리가 멀어진다 — 이 프로젝트가 한 번 겪은 실패 모드다.
    /// </summary>
    float LookUpLength(Dictionary<string, float> lengthByName, string clipName)
    {
        if (string.IsNullOrEmpty(clipName))
            return 0f;

        if (lengthByName.TryGetValue(clipName, out float length))
            return length;

        Debug.LogWarning(
            $"[EnemyAnimator] 매니페스트의 클립 '{clipName}' 이 컨트롤러에 " +
            "없습니다. 매니페스트와 컨트롤러가 어긋났습니다 — 셋업 메뉴를 다시 " +
            "실행하세요.",
            this);
        return 0f;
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
        ApplyAttackPlaybackRate();
    }

    public void SetAttackSpeedMultiplier(float multiplier)
    {
        attackSpeedMultiplier = Mathf.Clamp(multiplier, 0.1f, 1f);
        ApplyAttackPlaybackRate();
    }

    void ApplyAttackPlaybackRate()
    {
        if (animator != null)
        {
            animator.SetFloat(
                AttackSpeedParameter,
                EffectiveAttackPlaybackRate);
        }
    }

    public void PlayAttack()
    {
        if (animator == null)
            return;

        // ★ 공격 속도를 트리거 직전에 다시 건다. AttackSpeed 파라미터의 컨트롤러
        // 기본값이 0(멈춤)이라, 풀 리셋의 <see cref="ResetForPool"/> Rebind 가 이 값을
        // 0 으로 되돌린다. <see cref="SetAttackInterval"/> 이 재설정하지만 —
        // <b>WebGL(IL2CPP)에서는 Rebind 직후의 그 SetFloat 가 유실</b>돼, 재시작 후
        // 공격 상태가 speed 0 으로 진입해 얼어붙는다(그 뒤 상태 머신 전체가 멈춘다 —
        // 죽는 모션만 any-state 전이라 살아난다). 공격하는 순간에 걸면 확실하다.
        // <see cref="attackPlaybackRate"/> 는 C# 필드라 Rebind 에 안 지워지고 항상
        // 유효하다(기본 1).
        animator.SetFloat(
            AttackSpeedParameter,
            EffectiveAttackPlaybackRate);
        animator.ResetTrigger(AttackParameter);
        animator.SetTrigger(AttackParameter);
    }

    public void PlaySpawn(float duration)
    {
        if (animator == null || !animator.HasState(0, SpawnState))
            return;

        float speed = spawnClipLength > 0f && duration > 0f
            ? spawnClipLength / duration
            : 1f;
        animator.SetFloat(SpawnSpeedParameter, speed);
        animator.Play(SpawnState, 0, 0f);
        animator.Update(0f);
    }

    public void CompleteSpawn()
    {
        if (animator == null)
            return;

        animator.SetFloat(SpawnSpeedParameter, 1f);
        if (!animator.HasState(0, LocomotionState))
            return;

        // The summon state has no transition because pooled enemies enter it
        // directly. Explicitly restore locomotion so its final climbing pose
        // cannot leave the feet airborne or suppress the walk blend tree.
        animator.Play(LocomotionState, 0, 0f);
        animator.Update(0f);
    }

    /// <summary>
    /// 피격 변형을 뽑아 재생한다. <b>언제 부를지는 컨트롤러가 정한다</b> — 공격
    /// 모션 중에는 부르지 않는 것이 현재 규칙(2026-07-29 결정)이라, 여기서는
    /// 상태를 보지 않는다.
    ///
    /// <para>사망 처리와 겹칠 일은 없다 — <see cref="EnemyHealth"/> 가 치명타에서는
    /// <c>Damaged</c> 대신 <c>Died</c> 만 발행하고, 컨트롤러 쪽 전이에도
    /// <c>Dead == false</c> 조건이 걸려 있다.</para>
    ///
    /// <para>뽑힌 클립의 길이(초)를 돌려준다 — 컨트롤러가 <b>경직 시간</b>을 이 값에서
    /// 잡는다. 상수로 박으면 클립을 바꿨을 때 모션과 경직이 어긋난다(변형마다 길이가
    /// 다르다: 0.53초 · 0.87초).</para>
    /// </summary>
    public float PlayDamage()
    {
        if (!HasDamageMotion)
            return 0f;

        int variant = UnityEngine.Random.Range(0, damageClipLengths.Length);
        animator.SetInteger(DamageVariantParameter, variant);
        animator.ResetTrigger(DamageParameter);
        animator.SetTrigger(DamageParameter);

        float length = damageClipLengths[variant];
        return length > 0f ? length : FallbackDamageClipLength;
    }

    /// <summary>
    /// 죽음 변형을 <b>지금</b> 뽑아 재생하고 그 클립 길이(초)를 돌려준다. 스폰 시가
    /// 아니라 사망 시에 뽑는 이유는, 풀에서 재사용되는 같은 인스턴스가 늘 같은 죽음을
    /// 보이지 않게 하기 위함이다.
    /// </summary>
    public float PlayDeath()
    {
        if (animator == null || deathClipLengths.Length == 0)
            return 0f;

        // 죽는 순간 남아 있던 피격 트리거를 지운다. AnyState 전이 목록에서 피격이
        // 사망보다 앞에 있으므로, 지우지 않으면 같은 프레임에 들어온 피격이 사망
        // 전이를 이길 여지가 있다(전이 조건의 Dead == false 와 이중 안전장치).
        animator.ResetTrigger(DamageParameter);

        // 돌진 중에 죽었으면 상체 레이어가 아직 1 이다. 안 내리면 시체가 팔을
        // 휘두른 채로 넘어간다 — 레이어 weight 는 Dead 전이가 건드리지 않는다.
        ClearChargeLayersImmediately();

        int variant = UnityEngine.Random.Range(0, deathClipLengths.Length);
        animator.SetInteger(DeathVariantParameter, variant);
        animator.SetBool(DeadParameter, true);

        float length = deathClipLengths[variant];
        return length > 0f ? length : FallbackDeathClipLength;
    }

    // ---- 돌진 -------------------------------------------------------------

    /// <summary>
    /// 돌진 예비 동작. <b>클립을 <paramref name="windupSeconds"/> 에 정확히 맞춰
    /// 늘리거나 줄인다</b> — 예비 시간이 곧 플레이어가 읽을 시간이므로, 모션이
    /// 먼저 끝나면 "다 끝난 줄 알았는데 온다"가 되고 늦게 끝나면 "안 왔는데 맞는다"가
    /// 된다. 둘 다 이 유형을 피할 수 없는 공격으로 만든다.
    /// </summary>
    public void PlayChargeWindup(float windupSeconds)
    {
        if (animator == null || !hasChargeParameters)
            return;

        float rate = chargeWindupClipLength > 0f && windupSeconds > 0f
            ? chargeWindupClipLength / windupSeconds
            : 1f;

        animator.SetFloat(ChargeWindupSpeedParameter, rate);
        animator.SetBool(ChargingParameter, false);
        animator.ResetTrigger(ChargeWindupParameter);
        animator.SetTrigger(ChargeWindupParameter);
    }

    /// <summary>
    /// 돌진 시작. 하체는 로코모션 블렌드가 그대로 달리기를 그리고
    /// (mover 가 돌진 속도를 <c>Speed</c> 로 공급한다), 여기서는 상체만 덮는다.
    /// </summary>
    public void PlayCharge()
    {
        if (animator == null || !hasChargeParameters)
            return;

        animator.SetBool(ChargingParameter, true);
        chargeLayerTargetWeight = 1f;
    }

    public void StopCharge()
    {
        if (animator == null || !hasChargeParameters)
            return;

        animator.SetBool(ChargingParameter, false);
        chargeLayerTargetWeight = 0f;
    }

    /// <summary>
    /// 별도 스턴 클립 없이 현재 자세를 그대로 고정한다. 공격·돌진 취소는
    /// <see cref="EnemyController"/> 가 담당하고, 이 메서드는 시각적 정지만 담당한다.
    /// </summary>
    public void SetCrowdControlStunned(bool stunned)
    {
        if (animator == null || crowdControlStunned == stunned)
            return;

        crowdControlStunned = stunned;
        if (stunned)
        {
            speedBeforeCrowdControlStun =
                Mathf.Max(animator.speed, 0.01f);
            animator.speed = 0f;
            return;
        }

        animator.speed =
            Mathf.Max(speedBeforeCrowdControlStun, 0.01f);
    }

    /// <summary>
    /// 기절 직전의 공격·피격·돌진 모션을 폐기하고 기본 이동 상태로 돌린다.
    /// Animator.speed 만 0으로 만들면 공격 상태의 남은 시간이 그대로 보존되어,
    /// 기절 해제 뒤 추격과 공격 모션이 동시에 재개된다.
    /// </summary>
    public void CancelCombatMotionForCrowdControl()
    {
        if (animator == null)
            return;

        animator.ResetTrigger(AttackParameter);
        animator.ResetTrigger(DamageParameter);
        if (hasChargeParameters)
            animator.ResetTrigger(ChargeWindupParameter);
        ClearChargeLayersImmediately();

        if (animator.HasState(0, LocomotionState))
            animator.Play(LocomotionState, 0, 0f);

        animator.SetFloat(SpeedParameter, 0f);
        animator.Update(0f);
    }

    void Update()
    {
        if (chargeUpperLayers.Length == 0)
            return;

        UpdateChargeLayerWeights();
    }

    void UpdateChargeLayerWeights()
    {
        float step = Time.deltaTime / ChargeLayerBlendSeconds;

        foreach (int layer in chargeUpperLayers)
        {
            float weight = Mathf.MoveTowards(
                animator.GetLayerWeight(layer), chargeLayerTargetWeight, step);
            animator.SetLayerWeight(layer, weight);
        }
    }

    /// <summary>
    /// 상체 레이어를 <b>즉시</b> 내린다. 사망처럼 자세가 통째로 바뀌는 경우에는
    /// 0.15초의 블렌드조차 <b>시체가 팔을 휘젓는</b> 그림으로 보인다.
    /// </summary>
    void ClearChargeLayersImmediately()
    {
        chargeLayerTargetWeight = 0f;

        if (animator == null || !hasChargeParameters)
            return;

        animator.SetBool(ChargingParameter, false);
        foreach (int layer in chargeUpperLayers)
            animator.SetLayerWeight(layer, 0f);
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

        crowdControlStunned = false;
        speedBeforeCrowdControlStun = 1f;
        attackSpeedMultiplier = 1f;
        animator.speed = 1f;
        animator.Rebind();
        animator.SetFloat(SpawnSpeedParameter, 1f);

        // ⚠ Rebind 는 파라미터만 되돌린다 — <b>레이어 weight 는 그대로 남는다.</b>
        // 돌진 중에 죽은 적이 풀에서 나오면 팔을 휘저으며 부활한다.
        ClearChargeLayersImmediately();

        animator.Update(0f);
    }
}
