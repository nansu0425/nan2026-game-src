using UnityEngine;

/// <summary>
/// 돌진 예비 동작 동안 지면에 <b>지나갈 경로</b>를 띠로 그린다. 플레이어에게 보여
/// 주는 것이므로 <b>빌드에서도 그려져야 한다</b>.
///
/// <para><b>왜 <see cref="CombatArcDebugRenderer"/> 를 쓰지 않는가</b> — 그쪽은 그리는
/// 메서드 본문이 전부 <c>#if UNITY_EDITOR</c> 라 빌드에서 아무것도 그리지 않고,
/// <c>CombatHitboxDebugSettings.ShowAllCombatHitboxes</c> 전역 스위치에 묶여 있어
/// 디버그를 끄면 사라진다. <b>게임의 일부인 표시를 디버그 스위치에 묶으면 안 된다</b> —
/// 예비 동작을 보고 비키는 것이 돌진형에 대한 유일한 대응이므로(§6-3), 이 띠가 안
/// 보이는 순간 그 유형은 피할 수 없는 공격이 된다.</para>
///
/// <para>지면에 붙이는 높이는 부채꼴 디버그와 같은 방식이다 — 콜라이더 바닥에서
/// 3.5cm. 0 이면 지면과 z-fighting 하고, 높이면 띠가 공중에 뜬 것처럼 보인다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class ChargePathTelegraph : MonoBehaviour
{
    /// <summary>
    /// 띠 하나에 필요한 점의 수 — 사각형을 닫으려면 첫 점을 마지막에 한 번 더 찍는다.
    /// </summary>
    const int OutlinePointCount = 5;

    /// <summary>
    /// 모든 인스턴스가 공유하는 머티리얼. 색은 <b>정점 색</b>으로 넣으므로 적이 수십
    /// 마리여도 머티리얼은 하나면 된다.
    /// </summary>
    static Material sharedMaterial;

    /// <summary>테두리. 경계가 어디까지인지 읽히게 한다.</summary>
    LineRenderer outlineRenderer;

    /// <summary>
    /// 내부 채움. <b>선 하나를 띠 폭만큼 굵게 그린 것</b>이다 — 메시를 따로 만들지
    /// 않아도 <see cref="LineRenderer"/> 가 폭만큼의 사각형을 채워 준다.
    /// </summary>
    LineRenderer fillRenderer;

    /// <summary>
    /// 채움의 불투명도 배수. 테두리와 같은 알파로 칠하면 지면이 안 보여 캐릭터의
    /// 발밑을 가린다 — 어디까지 오는지만 읽히면 된다.
    /// F2 부채꼴 텔레그래프(SevarogBossAreaTelegraph)의 채움 농도와 맞춘 값.
    /// </summary>
    const float FillAlphaScale = 0.23f;

    /// <summary>테두리 두께. 모든 예고 표시가 F2 스타일(0.03)로 통일돼 있다.</summary>
    const float OutlineWidth = 0.03f;

    public static ChargePathTelegraph Create(Transform parent, string objectName)
    {
        GameObject telegraphObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave
        };
        telegraphObject.transform.SetParent(parent, false);
        return telegraphObject.AddComponent<ChargePathTelegraph>();
    }

    /// <summary>
    /// 경로를 그린다. <paramref name="progress"/> 는 예비 동작의 진행도(0~1)로,
    /// <b>임박했다는 것이 색으로 읽히게</b> 한다 — 띠가 언제 켜졌는지 놓친 플레이어도
    /// 진해지는 것을 보고 반응할 수 있다.
    /// </summary>
    public void Show(
        Vector3 origin,
        Vector3 forward,
        float length,
        float width,
        Color color,
        float progress)
    {
        EnsureRenderers();
        if (outlineRenderer == null || fillRenderer == null)
            return;

        // ⚠ 매 프레임 다시 세운다. 이 오브젝트는 적의 자식이고 예비 동작 중에는
        // 적이 계속 도는데, 폭 방향(로컬 Z)이 함께 돌면 채움이 지면에서 일어선다.
        transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        outlineRenderer.widthMultiplier = OutlineWidth *
            (1f / Mathf.Max(0.0001f, transform.lossyScale.x));

        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        // ⚠ <see cref="LineRenderer"/> 는 <b>위치는 월드 좌표로 받지만 두께는
        // 트랜스폼 스케일을 곱한다.</b> 이 오브젝트는 적의 자식이라, 적을 키우면
        // (보스 1.25배) 위치로 그리는 테두리는 그대로인데 두께로 그리는 채움만
        // 커져 <b>내부가 테두리 밖으로 삐져나온다.</b> 두께 쪽만 스케일을 상쇄한다.
        float lossyScale = Mathf.Max(0.0001f, transform.lossyScale.x);
        float widthScale = 1f / lossyScale;

        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float safeLength = Mathf.Max(0.01f, length);
        float safeWidth = Mathf.Max(0.01f, width);
        float halfWidth = safeWidth * 0.5f;

        Vector3 nearLeft = origin - right * halfWidth;
        Vector3 nearRight = origin + right * halfWidth;
        Vector3 farLeft = nearLeft + forward * safeLength;
        Vector3 farRight = nearRight + forward * safeLength;

        outlineRenderer.positionCount = OutlinePointCount;
        outlineRenderer.SetPosition(0, nearLeft);
        outlineRenderer.SetPosition(1, farLeft);
        outlineRenderer.SetPosition(2, farRight);
        outlineRenderer.SetPosition(3, nearRight);
        outlineRenderer.SetPosition(4, nearLeft);

        // 채움은 중앙선 하나를 띠 폭만큼 굵게 그린 것이다.
        //
        // ⚠ 폭을 그대로 쓰면 <b>채움이 테두리를 덮는다</b>. 테두리 선은 경계선을
        // 가운데 두고 그려지므로 그 절반이 이미 띠 안쪽에 들어와 있고, 채움이
        // 경계까지 꽉 차면 남는 바깥 절반과 겹쳐 보여 "내부가 더 바깥"으로 읽힌다.
        // 테두리 두께만큼 안쪽으로 물려 그린다 — 길이 방향도 같다.
        float fillInset = OutlineWidth;
        fillRenderer.widthMultiplier =
            Mathf.Max(0.01f, safeWidth - fillInset * 2f) * widthScale;
        fillRenderer.positionCount = 2;
        float fillLength = Mathf.Max(0.01f, safeLength - fillInset * 2f);
        fillRenderer.SetPosition(0, origin + forward * fillInset);
        fillRenderer.SetPosition(1, origin + forward * (fillInset + fillLength));

        // 진행도가 찰수록 진해진다. 시작부터 완전히 불투명하면 "곧 온다"가 아니라
        // "이미 왔다"로 읽힌다.
        Color ramped = color;
        ramped.a = color.a * Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(progress));
        outlineRenderer.startColor = ramped;
        outlineRenderer.endColor = ramped;

        Color fill = ramped;
        fill.a = ramped.a * FillAlphaScale;
        fillRenderer.startColor = fill;
        fillRenderer.endColor = fill;

        outlineRenderer.enabled = true;
        fillRenderer.enabled = true;
    }

    public void Hide()
    {
        if (outlineRenderer != null)
            outlineRenderer.enabled = false;
        if (fillRenderer != null)
            fillRenderer.enabled = false;
    }

    void EnsureRenderers()
    {
        if (outlineRenderer != null)
            return;

        outlineRenderer = CreateRenderer(gameObject, OutlineWidth);

        // ⚠ 한 GameObject 에 Renderer 는 하나뿐이다 — 채움은 자식으로 나눠야 한다.
        GameObject fillObject = new("Fill") { hideFlags = HideFlags.DontSave };
        fillObject.transform.SetParent(transform, false);
        fillRenderer = CreateRenderer(fillObject, 1f);

        // 테두리를 채움보다 뒤에 그리면 반투명 채움에 먹힌다.
        if (fillRenderer != null)
            fillRenderer.sortingOrder = short.MaxValue - 1;
    }

    static LineRenderer CreateRenderer(GameObject host, float width)
    {
        LineRenderer renderer = host.AddComponent<LineRenderer>();
        renderer.hideFlags = HideFlags.DontSave;
        renderer.useWorldSpace = true;
        renderer.loop = false;
        renderer.widthMultiplier = width;
        renderer.numCapVertices = 0;
        renderer.numCornerVertices = 2;
        renderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingOrder = short.MaxValue;

        // ⚠ 기본값(View)은 선의 폭을 <b>카메라 쪽으로</b> 눕힌다. 얇은 테두리는
        // 티가 안 나지만 폭 1.4m 의 채움은 지면이 아니라 <b>화면을 향해 선 판때기</b>가
        // 된다. 폭 방향을 이 오브젝트의 로컬 Z 로 고정하고, 그 Z 를 위로 세운다.
        renderer.alignment = LineAlignment.TransformZ;

        renderer.sharedMaterial = GetSharedMaterial();
        return renderer;
    }

    /// <summary>
    /// 셰이더를 못 찾으면 <c>null</c> 을 돌려준다 — 그 경우 Unity 기본 머티리얼로
    /// 그려진다. 띠가 분홍색으로 나오더라도 <b>보이는 쪽</b>이 안 보이는 것보다 낫다.
    /// </summary>
    static Material GetSharedMaterial()
    {
        if (sharedMaterial != null)
            return sharedMaterial;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            return null;

        sharedMaterial = new Material(shader)
        {
            name = "ChargePathTelegraph_Shared",
            hideFlags = HideFlags.DontSave
        };
        return sharedMaterial;
    }
}
