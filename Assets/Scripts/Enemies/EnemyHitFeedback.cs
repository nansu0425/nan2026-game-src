using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 적이 맞았을 때의 <b>즉각 반응</b> — 머티리얼 플래시와 히트스톱. 모션
/// (<see cref="EnemyAnimator"/>)보다 먼저, 조건 없이 나간다.
///
/// <para><b>모션과 나눈 이유</b> — 피격 모션은 휘두르는 동안 재생하지 않는다
/// (공격 커밋을 끊지 않기로 한 2026-07-29 결정). 그런데 그 창에서도 <b>맞았다는
/// 신호 자체는 있어야</b> 한다. 플래시와 히트스톱은 자세를 건드리지 않으므로
/// 공격 중에도 안전하게 나갈 수 있고, 덕분에 "공격 중에는 무반응"이 되지 않는다.</para>
///
/// <para><b>왜 <c>_BaseColor</c> 를 안 쓰는가</b> — 스켈레톤 팩은 URP/Lit 이 아니라
/// 전용 Shader Graph 를 쓰고, 그 셰이더에는 <c>_BaseColor</c> 도 <c>_EmissionColor</c> 도
/// <b>없다</b>(<c>.mat</c> 파일에 남아 있는 <c>_BaseColor</c> 항목은 예전 URP/Lit 전환
/// 시도의 잔재라 아무 효과가 없다 — 실제로 확인함). 그래서 이름을 박지 않고
/// <b>그 셰이더가 실제로 선언한 컬러 프로퍼티를 런타임에 열거해</b> 전부 밝힌다.
/// 머티리얼이 바뀌어도, 팩이 바뀌어도 따라온다.</para>
///
/// <para><see cref="MaterialPropertyBlock"/> 을 쓰므로 <b>머티리얼이 인스턴스화되지
/// 않는다</b> — <c>renderer.material</c> 을 건드리면 적 한 마리마다 머티리얼 사본이
/// 생겨 배칭이 깨지고, 동시 40마리(§6-5)에서 그대로 비용이 된다.</para>
///
/// <para><see cref="EnemyController"/> 가 런타임에 자동으로 붙인다 —
/// <see cref="EnemyHealthBar"/> 와 같은 방식이라 프리팹마다 손댈 것이 없다.</para>
/// </summary>
[RequireComponent(typeof(EnemyHealth))]
public sealed class EnemyHitFeedback : MonoBehaviour
{
    /// <summary>
    /// 피격 순간 덧씌울 색. <b>1 을 넘는 HDR 값이다</b> — 팩 셰이더의 컬러 프로퍼티는
    /// 최종 색을 그대로 정하지 않고 마스크·램프에 섞여 들어가므로, 1.0 으로는 화면에서
    /// 거의 안 보인다.
    ///
    /// <para>실측(2026-07-29, 스켈레톤 기사를 렌더 타깃에 찍어 평균 휘도 비교):
    /// 배율 1 → +21% · 1.5 → +37% · 2 → +53% · 3 → +67% · <b>5 → +68%(포화)</b>.
    /// 3 부근에서 더 올려도 밝아지지 않으므로 그 직전을 기본값으로 둔다.</para>
    /// </summary>
    [ColorUsage(true, true)]
    [SerializeField] Color flashColor = new(2.5f, 2.1f, 2f, 1f);

    [Tooltip("플래시 지속(초). 실제 시간으로 잰다 — 히트스톱 동안에도 흘러야 " +
             "번쩍임이 정지에 갇히지 않는다")]
    [SerializeField, Min(0f)] float flashSeconds = 0.12f;

    /// <summary>
    /// 플래시 세기의 시간 곡선(0=원래 색, 1=<see cref="flashColor"/>). <b>일정한 밝기로
    /// 켰다 끄면 "밝은 덩어리가 잠깐 붙었다"로 보인다</b> — 확 밝았다가 사그라들어야
    /// 때린 순간이 한 점으로 읽힌다. 비용은 같다(끄는 방식만 다르다).
    /// </summary>
    [SerializeField] AnimationCurve flashFalloff =
        AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

    [Tooltip("히트스톱 배율. 0 에 가까울수록 완전히 멎는다")]
    [SerializeField, Range(0f, 1f)] float hitStopScale = 0.05f;

    [Tooltip("일반 피격의 히트스톱 길이(초). 길면 조작이 끈적해진다")]
    [SerializeField, Min(0f)] float hitStopSeconds = 0.04f;

    [Tooltip("사망 타격의 히트스톱 길이(초). 마무리 일격은 조금 더 준다")]
    [SerializeField, Min(0f)] float deathHitStopSeconds = 0.09f;

    EnemyHealth health;
    Renderer[] renderers;

    /// <summary>렌더러별로, 그 셰이더가 선언한 컬러 프로퍼티 ID 목록.</summary>
    int[][] colorPropertyIds;

    /// <summary>
    /// 위 프로퍼티들의 <b>원래 값</b>. 사그라들 때 여기로 돌아간다 — 흰색으로 되돌리면
    /// 원래 색이 아니라 흰색으로 수렴해 적이 허옇게 뜬 채로 남는다.
    /// </summary>
    Color[][] originalColors;

    MaterialPropertyBlock block;
    float flashStartUnscaled;
    bool flashing;

    void Awake()
    {
        health = GetComponent<EnemyHealth>();
        block = new MaterialPropertyBlock();
        CacheColorProperties();
    }

    void OnEnable()
    {
        health.Damaged += OnDamaged;
        health.Died += OnDied;
    }

    void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;

        // 풀로 돌아가는 시체가 번쩍이는 채로 굳지 않게 한다.
        ClearFlash();
    }

    /// <summary>
    /// 각 렌더러의 셰이더에서 컬러 프로퍼티를 모아 둔다. <b>이름을 모른다</b> — 팩의
    /// Shader Graph 는 <c>Color_D7BBBF2A</c> 처럼 그래프가 생성한 이름을 쓰므로
    /// 하드코딩할 수 있는 것이 없다. 타입으로 고른다.
    /// </summary>
    void CacheColorProperties()
    {
        Renderer[] found = GetComponentsInChildren<Renderer>(true);
        List<Renderer> kept = new();
        List<int[]> ids = new();
        List<Color[]> originals = new();

        foreach (Renderer renderer in found)
        {
            Material material = renderer.sharedMaterial;
            if (material == null || material.shader == null)
                continue;

            Shader shader = material.shader;
            List<int> colorIds = new();
            List<Color> colors = new();
            for (int index = 0; index < shader.GetPropertyCount(); index++)
            {
                if (shader.GetPropertyType(index) != ShaderPropertyType.Color)
                    continue;

                int id = shader.GetPropertyNameId(index);
                colorIds.Add(id);
                colors.Add(material.GetColor(id));
            }

            if (colorIds.Count == 0)
                continue;

            kept.Add(renderer);
            ids.Add(colorIds.ToArray());
            originals.Add(colors.ToArray());
        }

        renderers = kept.ToArray();
        colorPropertyIds = ids.ToArray();
        originalColors = originals.ToArray();
    }

    void OnDamaged(EnemyHealth _, DamageInfo info)
    {
        Flash();
        HitStopDriver.Request(hitStopScale, hitStopSeconds);
    }

    void OnDied(EnemyHealth _, DamageInfo info)
    {
        Flash();
        HitStopDriver.Request(hitStopScale, deathHitStopSeconds);
    }

    void Flash()
    {
        if (renderers.Length == 0 || flashSeconds <= 0f)
            return;

        // 실제 시간으로 잰다 — 히트스톱이 걸린 동안 게임 시간은 거의 멎으므로,
        // 스케일된 시간으로 재면 플래시가 정지에 갇혀 훨씬 길게 남는다.
        flashStartUnscaled = Time.unscaledTime;
        flashing = true;
        ApplyFlash(flashFalloff.Evaluate(0f));
    }

    void LateUpdate()
    {
        if (!flashing)
            return;

        float progress = (Time.unscaledTime - flashStartUnscaled) / flashSeconds;
        if (progress >= 1f)
        {
            // 곡선이 정확히 0 으로 끝나지 않을 수도 있으므로, 끝은 블록을 통째로
            // 걷어내 원래 머티리얼 값으로 되돌린다 — 미세한 잔상이 누적되지 않는다.
            ClearFlash();
            return;
        }

        ApplyFlash(flashFalloff.Evaluate(progress));
    }

    /// <summary>
    /// <paramref name="intensity"/> 만큼 원래 색과 플래시 색을 섞어 덮어쓴다.
    /// 0 이면 원래 색 그대로, 1 이면 완전히 플래시 색.
    /// </summary>
    void ApplyFlash(float intensity)
    {
        for (int index = 0; index < renderers.Length; index++)
        {
            Renderer renderer = renderers[index];
            if (renderer == null)
                continue;

            int[] ids = colorPropertyIds[index];
            Color[] originals = originalColors[index];

            renderer.GetPropertyBlock(block);
            for (int slot = 0; slot < ids.Length; slot++)
            {
                block.SetColor(
                    ids[slot],
                    Color.LerpUnclamped(originals[slot], flashColor, intensity));
            }
            renderer.SetPropertyBlock(block);
        }
    }

    void ClearFlash()
    {
        if (!flashing)
            return;

        flashing = false;
        if (renderers == null)
            return;

        foreach (Renderer renderer in renderers)
        {
            if (renderer != null)
                renderer.SetPropertyBlock(null);
        }
    }
}
