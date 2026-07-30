using UnityEngine;

/// <summary>
/// 적 한 종의 데이터 정의. 증강(<c>AugmentDefinition</c>, GAME_DESIGN.md §5-9)과 같은
/// 철학이다 — <b>적 종류를 늘리는 일이 코드 수정이 아니라 에셋 하나 만드는 일</b>이
/// 되게 한다. 밸런스 수치(§7-1 난이도 곡선)를 마감 직전에 만져도 코드가 안전하다.
///
/// <para><b>추격·사격·돌진 3종(§6-3)은 클래스 상속이 아니라 이 데이터의
/// <see cref="Archetype"/> 필드로 갈린다.</b> 세 유형의 차이는 "어느 거리를 유지하려
/// 하는가"와 "어떻게 때리는가"뿐이라, 유형마다 클래스를 만들면 공통 로직(추적·피격·
/// 사망·풀 반환)이 세 벌로 복제된다. <see cref="EnemyController"/> 하나가 이 값을 읽어
/// 분기한다.</para>
///
/// <para><b>엘리트는 여기에 없다.</b> 엘리트는 별도 정의가 아니라 일반 적의
/// 스케일·색조·체력 배율 변형이다(§6-3 — "새 에셋 없이"). 배율 적용은 스폰하는 쪽의
/// 몫으로 남겨 둔다.</para>
/// </summary>
[CreateAssetMenu(menuName = "NAN2026/Enemy Definition", fileName = "Enemy_")]
public sealed class EnemyDefinition : ScriptableObject
{
    /// <summary>§6-3 의 3유형. 셋 다 구현돼 있다.</summary>
    public enum Archetype
    {
        /// <summary>추격형 — 플레이어에게 접근해 근접 공격. 물량 담당.</summary>
        Chaser,

        /// <summary>사격형 — 일정 거리를 유지하며 투사체 발사.</summary>
        Shooter,

        /// <summary>
        /// 돌진형 — 예비 동작 후 직선 돌진. 쿨다운 중에는 추격형처럼 근접 공격한다
        /// (그러지 않으면 코앞의 플레이어를 두고 3초간 가만히 서 있는다).
        /// </summary>
        Charger,
    }

    [Header("정체")]
    public string displayName;
    public Archetype archetype = Archetype.Chaser;

    [Header("스탯")]
    [Min(1f)] public float maxHealth = 30f;
    [Min(0.1f)] public float moveSpeed = 3.5f;

    [Header("인지")]
    [Tooltip("이 거리 안에 플레이어가 들어오면 추격을 시작한다(어그로). 사전 배치 " +
             "방식(2026-07-28 결정)에서 적은 스폰 즉시 쫓아오지 않고 이 반경으로 " +
             "교전 시작 시점이 갈린다")]
    [Min(0.1f)] public float aggroRange = 8f;

    [Header("공격 (근접 — Chaser)")]
    [Min(0f)] public float attackDamage = 5f;

    [Tooltip("이 거리 안에 들어오면 멈추고 때린다")]
    [Min(0.1f)] public float attackRange = 1.6f;

    [Tooltip("근접 공격 타격 프레임에 사용하는 정면 부채꼴의 전체 각도(도).")]
    [Range(1f, 360f)] public float attackArcDegrees = 110f;

    [Tooltip("공격과 공격 사이 간격(초)")]
    [Min(0.1f)] public float attackInterval = 1.2f;

    [Header("Shooter 전용")]
    [Tooltip("화살 프리팹 — 사격형만 채운다. 발사는 공유 풀(EnemyProjectile.Fire)")]
    public EnemyProjectile projectilePrefab;

    [Tooltip("화살 비행 속도(m/s). 느릴수록 옆걸음으로 피하기 쉽다")]
    [Min(1f)] public float projectileSpeed = 12f;

    [Header("Charger 전용")]
    [Tooltip("이 거리 안에 대상이 들어오면 돌진을 건다. attackRange 보다 충분히 " +
             "멀어야 의미가 있다 — 붙고 나서 걸면 피할 거리가 없다. aggroRange(8) " +
             "안이어야 추격이 시작된 뒤에 걸린다")]
    [Min(0.1f)] public float chargeTriggerRange = 7f;

    [Tooltip("돌진 전 예비 동작 시간(초). 회피 유도가 이 유형의 존재 이유다(§6-3) — " +
             "이 시간이 곧 플레이어가 '읽고 비킬' 시간이다")]
    [Min(0f)] public float chargeWindupSeconds = 0.8f;

    [Min(0f)] public float chargeSpeed = 12f;

    [Tooltip("한 번의 돌진으로 나아가는 거리(m). 트리거 거리보다 길어야 대상을 " +
             "지나쳐 간다 — 딱 맞으면 대상 앞에 정확히 멈춰 서서 후딜을 얻어맞는다")]
    [Min(0.1f)] public float chargeDistance = 9f;

    [Tooltip("돌진에 스치는 판정 폭(m). 넓으면 옆으로 비켜도 맞아 회피가 무의미해지고, " +
             "좁으면 정면으로 서 있어도 지나쳐 간다")]
    [Min(0.1f)] public float chargeWidth = 1.4f;

    [Tooltip("돌진이 끝난 뒤 무방비로 서 있는 시간(초). 이것이 플레이어의 반격 창이다 — " +
             "0 이면 피해도 얻는 것이 없어 비킬 이유가 사라진다")]
    [Min(0f)] public float chargeRecoverSeconds = 1f;

    [Tooltip("돌진과 돌진 사이의 최소 간격(초). §6-3 의 '간헐적' — 계속 돌진하면 " +
             "붙어서 때릴 틈이 없다")]
    [Min(0f)] public float chargeCooldownSeconds = 3f;

    [Header("소리")]
    [Tooltip("이 종이 내는 효과음 묶음. 비워 두면 조용할 뿐 동작에는 영향이 없다 — " +
             "캡슐 placeholder 처럼 소리를 붙이지 않은 대조군도 그대로 돌아간다")]
    public EnemySfxSet sfx;
}
