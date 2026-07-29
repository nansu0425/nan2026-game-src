using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 컨트롤러가 어떤 클립을 어느 변형 인덱스에 넣었는지 <b>명시로</b> 적어 둔 목록.
/// 셋업(<c>EnemyControllerBuilder</c>)이 컨트롤러를 만들면서 같은 값으로
/// 채우고, 런타임의 <see cref="EnemyAnimator"/> 가 클립 길이를 캐시할 때 읽는다.
///
/// <para><b>왜 있는가 — 이름 규칙을 걷어내기 위해서다.</b> 예전에는 런타임이
/// 클립 이름으로 역산했다: <c>"Attack"</c>/<c>"Shoot"</c> 를 담으면 공격 클립,
/// <c>"Death"</c> 를 담으면 사망 클립이고 <b>마지막 글자</b> <c>A</c>/<c>B</c>/<c>C</c>
/// 가 곧 변형 인덱스였다. 그래서 다른 팩의 클립(<c>HumanM@Death02</c>)을 섞는 순간
/// 끝글자가 <c>2</c> 라 조용히 인덱스 -1 로 빠져, <b>길이 캐시에 들어가지 않고
/// 폴백 0.8초로 떨어졌다</b>(시체가 클립보다 먼저 사라진다). 증상이 "가끔 시체가
/// 일찍 사라진다"라서 원인까지 거리가 멀다.</para>
///
/// <para>목록의 <b>순서가 곧 변형 인덱스</b>이고, 그 인덱스가 그대로 Animator 의
/// <c>DeathVariant</c>/<c>DamageVariant</c> 값이 된다 — 컨트롤러의 전이 조건과
/// 여기 배열이 같은 소스에서 나오므로 갈라질 수 없다.</para>
///
/// <para>Visual 프리팹(Animator 가 붙은 그 오브젝트)에 함께 붙는다.
/// <see cref="EnemyAnimator"/> 는 적 루트에 있으므로 자식에서 찾는다 — Animator 를
/// 찾는 방식과 같다.</para>
/// </summary>
public sealed class EnemyAnimationClipManifest : MonoBehaviour
{
    [Tooltip("Attack 트리거로 재생되는 클립. 타격 지연·재생 배율 계산의 기준이 된다")]
    [SerializeField] string attackClipName;

    [Tooltip("피격 변형. 순서가 곧 DamageVariant 값이다")]
    [SerializeField] string[] damageClipNames = Array.Empty<string>();

    [Tooltip("사망 변형. 순서가 곧 DeathVariant 값이다")]
    [SerializeField] string[] deathClipNames = Array.Empty<string>();

    [Tooltip("돌진 예비 동작 클립(돌진형만). 런타임이 이 길이로 재생 배율을 계산해 " +
             "예비 모션을 chargeWindupSeconds 에 정확히 맞춘다")]
    [SerializeField] string chargeWindupClipName;

    [Tooltip("돌진 중 상체를 덮는 레이어 이름(돌진형만). 런타임이 이름으로 레이어 " +
             "인덱스를 찾아 weight 를 올린다 — 인덱스를 박으면 레이어가 하나 늘 때 " +
             "조용히 엉뚱한 레이어를 켠다")]
    [SerializeField] string[] chargeUpperLayerNames = Array.Empty<string>();

    public string AttackClipName => attackClipName;
    public IReadOnlyList<string> DamageClipNames => damageClipNames;
    public IReadOnlyList<string> DeathClipNames => deathClipNames;
    public string ChargeWindupClipName => chargeWindupClipName;
    public IReadOnlyList<string> ChargeUpperLayerNames => chargeUpperLayerNames;

#if UNITY_EDITOR
    /// <summary>
    /// 셋업 전용. 컨트롤러를 만든 <b>그 코드</b>가 같은 값으로 채워야 하므로
    /// 손으로 맞추는 인스펙터 필드가 아니라 이 경로로만 쓴다.
    /// </summary>
    public void EditorWrite(
        string attackClip,
        string[] damageClips,
        string[] deathClips,
        string chargeWindupClip,
        string[] chargeUpperLayers)
    {
        attackClipName = attackClip;
        damageClipNames = damageClips ?? Array.Empty<string>();
        deathClipNames = deathClips ?? Array.Empty<string>();
        chargeWindupClipName = chargeWindupClip;
        chargeUpperLayerNames = chargeUpperLayers ?? Array.Empty<string>();
    }
#endif
}
