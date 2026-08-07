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

    // 히트스톱은 뺐다(2026-07-29 결정 — tesh). Time.timeScale 을 잠깐 낮추는
    // 방식이라 내 타격마다 게임 전체가 멎는데, 다대일 교전이 기본인 이 게임에서는
    // 타격이 잦아 끊김이 리듬이 아니라 렉처럼 읽혔다. 타격의 무게는 플래시와
    // 타격 이펙트(HitImpactVfx)가 맡는다.

    EnemyHealth health;
    Collider bodyCollider;
    RendererState[] rendererStates;

    /// <summary>렌더러별로, 그 셰이더가 선언한 컬러 프로퍼티 ID 목록.</summary>
    sealed class RendererState
    {
        public Renderer Renderer;
        public MaterialSlotState[] Slots;
    }

    /// <summary>
    /// 위 프로퍼티들의 <b>원래 값</b>. 사그라들 때 여기로 돌아간다 — 흰색으로 되돌리면
    /// 원래 색이 아니라 흰색으로 수렴해 적이 허옇게 뜬 채로 남는다.
    /// </summary>
    sealed class MaterialSlotState
    {
        public int[] ColorPropertyIds;
        public Color[] OriginalColors;
    }

    MaterialPropertyBlock block;
    float flashStartUnscaled;
    float activeFlashSeconds;
    Color activeFlashColor;
    bool flashing;
    Color activeStatusTint;
    float activeStatusTintStrength;
    float statusTintUntil;
    bool statusTintActive;

    void Awake()
    {
        health = GetComponent<EnemyHealth>();

        // 타격 이펙트가 튈 방향의 기준. 없어도 동작한다 — 그때는 발밑(transform)이
        // 기준이 되어 방향이 조금 위로 치우칠 뿐이다.
        bodyCollider = GetComponent<Collider>();

        block = new MaterialPropertyBlock();
        CacheColorProperties();
    }

    void OnEnable()
    {
        health ??= GetComponent<EnemyHealth>();
        bodyCollider ??= GetComponent<Collider>();
        block ??= new MaterialPropertyBlock();
        if (rendererStates == null || rendererStates.Length == 0)
            CacheColorProperties();

        health.Damaged += OnDamaged;
        health.Died += OnDied;
    }

    void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;

        // 풀로 돌아가는 시체가 번쩍이는 채로 굳지 않게 한다.
        ClearVisualState();
    }

    /// <summary>
    /// 각 렌더러의 셰이더에서 컬러 프로퍼티를 모아 둔다. <b>이름을 모른다</b> — 팩의
    /// Shader Graph 는 <c>Color_D7BBBF2A</c> 처럼 그래프가 생성한 이름을 쓰므로
    /// 하드코딩할 수 있는 것이 없다. 타입으로 고른다.
    /// </summary>
    void CacheColorProperties()
    {
        Renderer[] found = GetComponentsInChildren<Renderer>(true);
        List<RendererState> states = new();

        foreach (Renderer renderer in found)
        {
            // Hit feedback belongs to the character body. Boss prefabs also
            // contain persistent particles, weapon trails and telegraphs;
            // flashing those renderers makes the whole effect hierarchy blink.
            if (renderer is not SkinnedMeshRenderer &&
                renderer is not MeshRenderer)
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            MaterialSlotState[] slots =
                new MaterialSlotState[materials.Length];
            bool hasColorProperties = false;
            for (int materialIndex = 0;
                 materialIndex < materials.Length;
                 materialIndex++)
            {
                Material material = materials[materialIndex];
                if (material == null || material.shader == null)
                    continue;

                Shader shader = material.shader;
                List<int> colorIds = new();
                List<Color> colors = new();
                for (int propertyIndex = 0;
                     propertyIndex < shader.GetPropertyCount();
                     propertyIndex++)
                {
                    if (shader.GetPropertyType(propertyIndex) !=
                        ShaderPropertyType.Color)
                    {
                        continue;
                    }

                    int id = shader.GetPropertyNameId(propertyIndex);
                    colorIds.Add(id);
                    colors.Add(material.GetColor(id));
                }

                if (colorIds.Count == 0)
                    continue;

                slots[materialIndex] = new MaterialSlotState
                {
                    ColorPropertyIds = colorIds.ToArray(),
                    OriginalColors = colors.ToArray(),
                };
                hasColorProperties = true;
            }

            if (!hasColorProperties)
                continue;

            states.Add(new RendererState
            {
                Renderer = renderer,
                Slots = slots,
            });
        }

        rendererStates = states.ToArray();
    }

    void OnDamaged(EnemyHealth _, DamageInfo info)
    {
        Flash();
        PlayImpact(info, largeGroundBlood: false);
    }

    /// <summary>
    /// 죽는 타격에도 이펙트를 낸다. <b>치명타에서는 <c>Damaged</c> 가 발행되지
    /// 않으므로</b>(사망 연출 위에 피격이 겹치는 것을 막는 규칙) 여기서 부르지 않으면
    /// <b>마지막 한 대만 아무것도 안 튀는</b> 그림이 된다 — 가장 통쾌해야 할 타격이다.
    /// </summary>
    void OnDied(EnemyHealth _, DamageInfo info)
    {
        statusTintActive = false;
        Flash();
        PlayImpact(info, largeGroundBlood: true);
    }

    /// <summary>
    /// 맞은 자리에서 <b>몸 바깥쪽으로</b> 튀게 한다.
    ///
    /// <para>⚠ <b><see cref="DamageInfo.SourcePosition"/> 을 그대로 쓰면 안 된다.</b>
    /// 그 값은 "맞은 자리"가 아니라 <b>공격의 기준점</b>이다 — 기본 공격은
    /// <c>bladeTip</c>(칼끝)을 넘기는데 판정은 칼 전체를 훑는 캡슐이라 <b>칼끝이 적을
    /// 지나쳐 허공에 있을 수 있고</b>, E 스킬은 파동 중심·충격파 원점을 넘기므로
    /// <b>여러 적이 전부 같은 한 점에서</b> 튄다.</para>
    ///
    /// <para>그래서 <b>맞은 쪽이 자기 몸 표면으로 끌어온다</b> —
    /// <see cref="Collider.ClosestPoint"/> 는 콜라이더 밖의 점을 표면으로,
    /// 안의 점은 그대로 돌려주므로 두 경우가 한 번에 처리된다. 이 보정은 공격 쪽
    /// 코드를 건드리지 않는다(플레이어는 트랙 A 소유 — §12-1).</para>
    ///
    /// <para>법선은 없으므로 <b>몸 중심 → 표면점</b> 방향을 튀는 방향으로 쓴다.
    /// 정확히 중심에서 터진 경우에는 방향이 없고,
    /// <see cref="HitImpactVfx.Play"/> 가 그 경우를 위로 튀는 것으로 처리한다.</para>
    /// </summary>
    void PlayImpact(DamageInfo info, bool largeGroundBlood)
    {
        Vector3 center = bodyCollider != null
            ? bodyCollider.bounds.center
            : transform.position;

        // 때린 쪽이 접촉점을 넘겼으면 그것이 진실이다. 안 넘긴 경로(적의 공격 등)는
        // 기준점을 몸 표면으로 끌어와 대신 쓴다.
        Vector3 hitPoint = info.HasContact
            ? info.HitPoint
            : bodyCollider != null
                ? bodyCollider.ClosestPoint(info.SourcePosition)
                : info.SourcePosition;

        Vector3 outward = hitPoint - center;
        if (outward.sqrMagnitude > 0.0001f)
        {
            outward.Normalize();

            // 표면에 딱 붙이면 몸에 반쯤 파묻혀 보인다. 바깥으로 살짝 띄운다.
            hitPoint += outward * SurfaceOffset;
        }

        // 튀는 방향은 <b>몸 바깥</b>과 <b>칼이 지나간 쪽</b>을 섞는다. 바깥만 쓰면
        // 어느 공격이든 똑같이 방사형으로 퍼져 벤 방향이 안 보이고, 진행 방향만
        // 쓰면 스파크가 몸을 파고드는 각도로 나간다.
        Vector3 spray = info.HasContact
            ? (outward + info.HitDirection * StrikeDirectionWeight).normalized
            : outward;

        HitImpactVfx.Play(hitPoint, spray, largeGroundBlood);
    }

    /// <summary>타격 이펙트를 몸 표면에서 띄우는 거리(m).</summary>
    const float SurfaceOffset = 0.14f;

    /// <summary>
    /// 튀는 방향에서 <b>칼이 지나간 방향</b>이 차지하는 비중. 1 이면 바깥 방향과
    /// 반반이다. 이보다 크게 잡으면 스파크가 몸을 뚫고 들어가는 각도가 된다.
    /// </summary>
    const float StrikeDirectionWeight = 0.9f;

    void Flash()
    {
        PlayColorFlash(flashColor, flashSeconds);
    }

    /// <summary>
    /// 원소 공격처럼 일반 피격과 다른 색이 필요한 경우 같은 플래시 경로를
    /// 재사용한다. 기존 프로퍼티 블록을 소유한 이 컴포넌트가 처리하므로 서로 다른
    /// 피격 이펙트가 적 머티리얼 값을 덮어쓰고 남기는 일을 피할 수 있다.
    /// </summary>
    public void PlayColorFlash(Color color, float duration)
    {
        if (rendererStates == null || rendererStates.Length == 0)
            CacheColorProperties();

        if (!isActiveAndEnabled ||
            rendererStates == null ||
            rendererStates.Length == 0 ||
            duration <= 0f)
        {
            return;
        }

        activeFlashColor = color;
        activeFlashSeconds = Mathf.Max(0.01f, duration);
        flashStartUnscaled = Time.unscaledTime;
        flashing = true;
        ApplyVisualState(flashFalloff.Evaluate(0f));
    }

    /// <summary>
    /// 감속처럼 일정 시간 유지되는 상태를 몸 색으로 표시한다. 짧은 피격 플래시는
    /// 이 색 위에 합성되고, 플래시가 끝나면 상태 색으로 돌아온다.
    /// </summary>
    public void PlayStatusTint(
        Color color,
        float duration,
        float strength = 0.7f)
    {
        if (!isActiveAndEnabled ||
            rendererStates == null ||
            rendererStates.Length == 0 ||
            duration <= 0f)
        {
            return;
        }

        activeStatusTint = color;
        activeStatusTintStrength = Mathf.Clamp01(strength);
        statusTintUntil = Mathf.Max(
            statusTintUntil,
            Time.time + duration);
        statusTintActive = true;
        ApplyVisualState(CurrentFlashIntensity());
    }

    void LateUpdate()
    {
        if (!flashing && !statusTintActive)
            return;

        if (statusTintActive && Time.time >= statusTintUntil)
            statusTintActive = false;

        float flashIntensity = CurrentFlashIntensity();
        if (flashing &&
            Time.unscaledTime - flashStartUnscaled >= activeFlashSeconds)
        {
            flashing = false;
            flashIntensity = 0f;
        }

        if (!flashing && !statusTintActive)
        {
            ClearPropertyBlocks();
            return;
        }

        ApplyVisualState(flashIntensity);
    }

    /// <summary>
    /// 상태 색을 먼저 적용한 뒤 <paramref name="flashIntensity"/> 만큼 피격 색을
    /// 합성한다. 0이면 상태 색, 1이면 완전히 피격 색이다.
    /// </summary>
    float CurrentFlashIntensity()
    {
        if (!flashing || activeFlashSeconds <= 0f)
            return 0f;

        float progress = Mathf.Clamp01(
            (Time.unscaledTime - flashStartUnscaled) /
            activeFlashSeconds);
        return flashFalloff.Evaluate(progress);
    }

    void ApplyVisualState(float flashIntensity)
    {
        foreach (RendererState state in rendererStates)
        {
            Renderer renderer = state.Renderer;
            if (renderer == null)
                continue;

            for (int materialIndex = 0;
                 materialIndex < state.Slots.Length;
                 materialIndex++)
            {
                MaterialSlotState slot = state.Slots[materialIndex];
                if (slot == null)
                    continue;

                block.Clear();
                renderer.GetPropertyBlock(block, materialIndex);
                for (int propertyIndex = 0;
                     propertyIndex < slot.ColorPropertyIds.Length;
                     propertyIndex++)
                {
                    Color baseColor = statusTintActive
                        ? Color.LerpUnclamped(
                            slot.OriginalColors[propertyIndex],
                            activeStatusTint,
                            activeStatusTintStrength)
                        : slot.OriginalColors[propertyIndex];
                    block.SetColor(
                        slot.ColorPropertyIds[propertyIndex],
                        Color.LerpUnclamped(
                            baseColor,
                            activeFlashColor,
                            flashIntensity));
                }
                renderer.SetPropertyBlock(block, materialIndex);
            }
        }
    }

    void ClearVisualState()
    {
        flashing = false;
        statusTintActive = false;
        statusTintUntil = 0f;
        ClearPropertyBlocks();
    }

    void ClearPropertyBlocks()
    {
        if (rendererStates == null)
            return;

        foreach (RendererState state in rendererStates)
        {
            Renderer renderer = state.Renderer;
            if (renderer == null)
                continue;

            for (int materialIndex = 0;
                 materialIndex < state.Slots.Length;
                 materialIndex++)
            {
                MaterialSlotState slot = state.Slots[materialIndex];
                if (slot == null)
                    continue;

                block.Clear();
                renderer.GetPropertyBlock(block, materialIndex);
                for (int propertyIndex = 0;
                     propertyIndex < slot.ColorPropertyIds.Length;
                     propertyIndex++)
                {
                    block.SetColor(
                        slot.ColorPropertyIds[propertyIndex],
                        slot.OriginalColors[propertyIndex]);
                }
                renderer.SetPropertyBlock(block, materialIndex);
            }
        }
    }
}
