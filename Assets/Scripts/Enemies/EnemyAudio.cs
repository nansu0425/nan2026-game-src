using UnityEngine;

/// <summary>
/// 적 한 마리가 내는 소리. <see cref="EnemyHitFeedback"/> 과 같은 자리에 같은
/// 방식으로 붙는다 — <see cref="EnemyController"/> 가 런타임에 자동으로 달아 주므로
/// <b>프리팹 3종을 손댈 것이 없다</b>.
///
/// <para><b>여기에는 <see cref="AudioSource"/> 가 없다.</b> 재생은 전부
/// <see cref="SfxPlayer"/> 가 맡는다 — 적이 죽어서 풀로 돌아가는 순간 자기
/// AudioSource 를 갖고 있으면 <b>사망음이 사망 연출과 함께 잘린다</b>. 이 컴포넌트가
/// 하는 일은 "언제 어떤 클립인가"를 고르는 것뿐이다.</para>
///
/// <para>클립이 하나도 안 꽂혀 있어도 조용할 뿐 아무것도 깨지지 않는다. 소리가
/// 게임을 멈출 이유는 없다.</para>
/// </summary>
[RequireComponent(typeof(EnemyController))]
[RequireComponent(typeof(EnemyHealth))]
public sealed class EnemyAudio : MonoBehaviour
{
    /// <summary>
    /// 소리가 나는 높이(m). 발밑(<c>transform.position</c>)에서 울리면 <b>3D 정위가
    /// 지면에 눌린다</b> — 쿼터뷰라 리스너가 위에 있어서 특히 그렇다. 가슴 높이가
    /// 기준이다.
    /// </summary>
    const float SourceHeight = 1.1f;

    EnemyController controller;
    EnemyHealth health;
    Collider bodyCollider;

    /// <summary>
    /// <c>null</c> 일 수 있다 — 정의에 셋을 안 꽂았거나, 캡슐 placeholder 처럼
    /// 애초에 소리를 붙이지 않은 대조군이다.
    /// </summary>
    EnemySfxSet Sfx => controller.Definition != null
        ? controller.Definition.sfx
        : null;

    void Awake()
    {
        controller = GetComponent<EnemyController>();
        health = GetComponent<EnemyHealth>();
        bodyCollider = GetComponent<Collider>();
    }

    void OnEnable()
    {
        health.Damaged += OnDamaged;
        health.Died += OnDied;

        controller.Aggroed += OnAggroed;
        controller.AttackStarted += OnAttackStarted;
        controller.ProjectileFired += OnProjectileFired;
        controller.ChargeWindupStarted += OnChargeWindupStarted;
        controller.ChargeStarted += OnChargeStarted;
        controller.ChargeHit += OnChargeHit;
    }

    void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;

        controller.Aggroed -= OnAggroed;
        controller.AttackStarted -= OnAttackStarted;
        controller.ProjectileFired -= OnProjectileFired;
        controller.ChargeWindupStarted -= OnChargeWindupStarted;
        controller.ChargeStarted -= OnChargeStarted;
        controller.ChargeHit -= OnChargeHit;
    }

    /// <summary>소리가 날 자리 — 몸 중심. 콜라이더가 없으면 가슴 높이로 대신한다.</summary>
    Vector3 Origin => bodyCollider != null
        ? bodyCollider.bounds.center
        : transform.position + Vector3.up * SourceHeight;

    /// <summary>
    /// 맞은 자리에서 울린다. <see cref="EnemyHitFeedback"/> 이 이펙트를 띄우는 곳과
    /// 같은 점이라 <b>소리와 불꽃이 같은 자리에서 난다</b>.
    ///
    /// <para>⚠ <see cref="DamageInfo.SourcePosition"/> 은 맞은 자리가 아니라 공격의
    /// 기준점이므로 접촉점이 있을 때만 그것을 쓴다(그쪽 주석 참조).</para>
    /// </summary>
    void OnDamaged(EnemyHealth _, DamageInfo info)
    {
        if (info.SuppressHitAudio)
            return;

        Vector3 at = info.HasContact ? info.HitPoint : Origin;

        // 물리음이 먼저, 항상. 그 위에 신음이 확률로 얹힌다 — 둘은 대체 관계가
        // 아니다(EnemySfxSet.hitVocal 주석 참조).
        Play(GetHitEntry(info), at, SfxCategory.Impact);
        if (!info.SuppressHitVocal)
            Play(Sfx?.hitVocal, Origin, SfxCategory.Vocal);
    }

    /// <summary>
    /// 죽는 타격. <b>치명타에서는 <c>Damaged</c> 가 발행되지 않으므로</b> 피격음과
    /// 겹치지 않는다 — 규칙이 이미 그렇게 되어 있어 여기서 막을 것이 없다.
    /// </summary>
    void OnDied(EnemyHealth _, DamageInfo info)
    {
        // ★ 죽는 순간, 이 적이 내던 소리를 전부 끊는다 — 돌진 중 죽으면 돌진 팔 소리가,
        // 발견 직후 죽으면 포효가 시체 없이 계속 나면 안 된다. 이 호출 <b>뒤에</b>
        // 재생하는 죽는 소리·죽는 타격음은 끊기지 않는다(순서가 핵심).
        SfxPlayer.StopOwner(gameObject.GetInstanceID());

        // 죽는 타격에도 물리음은 나간다 — 가장 통쾌해야 할 한 대다. 발성은 사망음이
        // 맡으므로 hitVocal 은 부르지 않는다(둘 다 Vocal 예산이라 서로 밀어낸다).
        if (!info.SuppressHitAudio)
        {
            Play(
                GetHitEntry(info),
                info.HasContact ? info.HitPoint : Origin,
                SfxCategory.Impact);
        }
        Play(Sfx?.death, Origin, SfxCategory.Vocal, interruptOwnVoice: true);
    }

    EnemySfxSet.Entry GetHitEntry(DamageInfo info) => info.Type switch
    {
        DamageType.Fire => Sfx?.fireHit,
        DamageType.Lightning => Sfx?.lightningHit,
        _ => Sfx?.hit,
    };

    /// <summary>
    /// 플레이어 발견 포효. <b><see cref="SfxCategory.Vocal"/> 이라 여럿이 동시에
    /// 깨어나도 한둘만 운다</b> — 배치된 적들은 플레이어가 다가가면 거의 같은 순간
    /// 어그로가 끌리는데(§6-3 사전 배치), 열 마리가 전부 포효하면 목소리가 벽이 되어
    /// 뭉갠다. 상한이 알아서 걸러 준다.
    /// </summary>
    void OnAggroed(EnemyController _) => Play(Sfx?.aggro, Origin, SfxCategory.Vocal);

    /// <summary>
    /// 공격 모션 시작. <b>유형마다 다른 소리</b>다 — 근접형·돌진형은 휘두르기
    /// (<see cref="EnemySfxSet.meleeSwing"/>), 사격형은 활 준비
    /// (<see cref="EnemySfxSet.bowDraw"/>, 시위 당기기). 발사음은 화살이 떠나는
    /// 순간(<see cref="OnProjectileFired"/>)에 따로 난다.
    ///
    /// <para>유형을 하나씩 세는 형태로 적는다(<c>!= Shooter</c> 가 아니라).
    /// <c>EnemyController.UsesMeleeArc</c> 와 같은 이유로, 부정형이면 유형이 늘
    /// 때마다 아무도 결정하지 않은 채 소리가 켜진다.</para>
    /// </summary>
    void OnAttackStarted(EnemyController _)
    {
        EnemyDefinition definition = controller.Definition;
        if (definition == null)
            return;

        switch (definition.archetype)
        {
            case EnemyDefinition.Archetype.Chaser:
            case EnemyDefinition.Archetype.Charger:
                Play(Sfx?.meleeSwing, Origin, SfxCategory.Action);
                break;

            case EnemyDefinition.Archetype.Shooter:
                Play(Sfx?.bowDraw, Origin, SfxCategory.Action);
                break;
        }
    }

    void OnProjectileFired(EnemyController _) =>
        Play(Sfx?.bowRelease, Origin, SfxCategory.Bow);

    /// <summary>
    /// 돌진 예비. <b>유일한 <see cref="SfxCategory.Signal"/></b> — 장식이 아니라
    /// "지금 비켜라"라는 정보다. 화면 밖이나 등 뒤에서 시작한 돌진은 장판도 안 보이므로
    /// 이 소리가 유일한 단서고, 안 들리면 플레이어가 맞는다. 그래서 보이스가 모자라면
    /// 다른 소리를 뺏어서라도 나간다.
    /// </summary>
    void OnChargeWindupStarted(EnemyController _) =>
        Play(Sfx?.chargeWindup, Origin, SfxCategory.Signal);

    /// <summary>
    /// 돌진 질주 시작 — 팔 휘젓는 소리(한 클립에 네 번 이어붙인 것). <b>동시에
    /// 하나만</b> 나는 <see cref="SfxCategory.ChargeMotion"/> 이라, 여러 돌진이 겹쳐도
    /// 반복 소리가 쌓이지 않는다.
    /// </summary>
    void OnChargeStarted(EnemyController _) =>
        Play(Sfx?.chargeSwing, Origin, SfxCategory.ChargeMotion);

    void OnChargeHit(EnemyController _) =>
        Play(Sfx?.chargeImpact, Origin, SfxCategory.Impact);

    /// <summary>
    /// 화살이 닿은 자리에서 울린다. <b>쏜 적이 아니라 화살이 부른다</b> —
    /// <see cref="EnemyProjectile"/> 은 발사한 적보다 오래 살아 있고, 날아가는 동안
    /// 쏜 적이 죽어 풀로 돌아갈 수도 있다.
    ///
    /// <para><paramref name="hitTarget"/> 로 소리를 나눈다 — 대상(플레이어)에 박히면
    /// 살점 소리(<see cref="EnemySfxSet.arrowImpact"/>), 벽·지형이면 나무·둔탁한 소리
    /// (<see cref="EnemySfxSet.arrowWallImpact"/>). 살점 소리를 벽에 내면 어색하다.</para>
    /// </summary>
    public void PlayArrowImpact(Vector3 position, bool hitTarget) =>
        Play(hitTarget ? Sfx?.arrowImpact : Sfx?.arrowWallImpact,
             position, SfxCategory.Impact, owned: false);

    /// <param name="owned">
    /// 이 소리를 <b>이 적의 것으로 표시할지</b>. 표시하면 적이 죽을 때
    /// <see cref="SfxPlayer.StopOwner"/> 로 함께 끊긴다(돌진 팔 소리·포효 등). 벽에
    /// 박힌 화살 소리처럼 <b>적의 몸과 무관하고 적보다 오래 사는</b> 소리는
    /// <c>false</c> 라, 쏜 적이 죽어도 계속 난다.
    /// </param>
    void Play(EnemySfxSet.Entry entry, Vector3 position, SfxCategory category,
              bool interruptOwnVoice = false, bool owned = true)
    {
        if (entry == null)
            return;

        // 얹는 층(신음 등)은 확률로 거른다. 물리음은 chance 가 1 이라 그냥 통과한다.
        if (entry.chance < 1f && Random.value > entry.chance)
            return;

        // 이 적의 식별자를 실어 둔다 — 죽는 순간 이 적의 소리를 끊기 위함
        // (StopOwner). 목소리 종류에서는 이 값이 "같은 개체 목소리 하나" 규칙에도
        // 쓰인다(그 판정은 SfxPlayer 안에서 목소리 카테고리로 한정된다).
        int ownerId = owned ? gameObject.GetInstanceID() : 0;

        SfxPlayer.Play(
            entry.Pick(), position, category,
            entry.volume, entry.pitch, entry.pitchJitter, ownerId, interruptOwnVoice);
    }
}
