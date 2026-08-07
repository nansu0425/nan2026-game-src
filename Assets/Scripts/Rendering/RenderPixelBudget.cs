using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 3D 렌더 타깃의 <b>픽셀 수에 상한</b>을 두고, 그 상한을 URP <c>renderScale</c> 로 맞춘다.
///
/// <para><b>왜 필요한가 — 스테이지 1 숲이 fillrate 로 죽는다.</b> 2560×1600 기준으로 잰
/// 프레임 시간은 숲 시점 <b>14.0ms</b>, 식생 없는 개활지 <b>3.5ms</b> 였다. 그 10.5ms 차이는
/// 전부 식생에서 나오고(잎 렌더러를 전부 끄면 3.65ms 로 떨어진다), <b>해상도에 거의
/// 정비례</b>한다 — 4.10Mpx 10.7ms · 2.05Mpx 5.75ms · 1.02Mpx 3.64ms · 0.26Mpx 1.47ms.
/// alpha-test 잎 카드가 겹겹이 쌓여 fragment 를 갈아 먹는 구조라, 그림자(전부 꺼도 −3ms)나
/// 드로우콜을 손대는 것보다 <b>픽셀 수를 줄이는 쪽이 압도적으로 크다.</b></para>
///
/// <para><b>왜 캔버스를 캡하지 않고 renderScale 인가.</b> ① 창 비율을 그대로 쓰므로
/// 레터박스도 잘림도 없다 — 화면 구성이 안 바뀐다. ② <b>UI 는 네이티브 해상도로 남는다</b>
/// (renderScale 은 3D 패스만 축소한다). 캔버스 backing 을 캡하면 HUD 글자까지 같이 뭉개진다.
/// ③ 템플릿과 무관하게 런타임에서 닫힌다 — 캔버스 크기를 정하는 쪽(WebGL 템플릿)을 고쳐도
/// 이 예산은 그대로 먹는다. ④ 창 크기가 달라도 매번 예산에 맞춰진다.</para>
///
/// <para><b>웹 빌드는 창을 전부 채운다</b>(<c>Assets/WebGLTemplates/FullWindow</c>). 그래서
/// 캔버스가 예전 960×600 고정이 아니라 창 크기 × devicePixelRatio 다 — 여기서 3D 픽셀을
/// 캡하지 않으면 창을 키우는 만큼 숲의 fillrate 비용이 그대로 따라 올라간다.</para>
///
/// <para><b>디스크의 URP 에셋은 건드리지 않는다.</b> <c>renderScale</c> 은 파이프라인 에셋의
/// 필드라, 실행 중에 그대로 쓰면 <b>에디터에서 <c>PC_RPAsset.asset</c> 이 더럽혀져 저장된다.</b>
/// 그래서 시작할 때 사본을 한 장 떠서 그쪽만 고치고, 끝날 때 원본을 되돌린다.</para>
/// </summary>
public sealed class RenderPixelBudget : MonoBehaviour
{
    /// <summary>
    /// 3D 렌더 픽셀 예산. 1920×1080 상당이다 — 비율이 아니라 <b>넓이</b>로 잡아야 16:9 창과
    /// 16:10 창이 같은 비용을 쓴다. 긴 변만 1920 으로 캡하면 16:10 에서 1920×1200 = 2.30Mpx
    /// 가 되어 11% 더 든다.
    /// </summary>
    public const int BudgetPixels = 1920 * 1080;

    /// <summary>
    /// 아무리 창이 커도 이 아래로는 안 내린다. 0.5 면 픽셀이 1/4 이라 이미 눈에 띄게 흐리다 —
    /// 그보다 낮출 상황이면 해상도가 아니라 다른 것을 줄여야 한다.
    /// </summary>
    const float MinScale = 0.5f;

    static RenderPixelBudget instance;

    /// <summary>우리가 만든 사본. 이것만 고친다.</summary>
    UniversalRenderPipelineAsset clone;

    /// <summary>원래 <see cref="QualitySettings.renderPipeline"/>. 끝날 때 되돌릴 값.</summary>
    RenderPipelineAsset restoreTo;

    bool restoreToCaptured;
    int appliedWidth;
    int appliedHeight;

    /// <summary>HUD 가 실제 렌더 해상도를 표시할 수 있게 열어 둔다.</summary>
    public static float CurrentScale => instance != null && instance.clone != null
        ? instance.clone.renderScale
        : 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (instance != null)
            return;

        // <b>hideFlags 를 주지 않는다.</b> HideFlags.DontSave 를 달면 play mode 를 나가도
        // 파괴되지 않아 <b>세션마다 하나씩 쌓이고</b>, 남은 것들이 저마다 renderScale 을
        // 건드린다. DontDestroyOnLoad 전용 씬은 play mode 종료 때 통째로 정리된다.
        GameObject host = new(nameof(RenderPixelBudget));
        DontDestroyOnLoad(host);
        instance = host.AddComponent<RenderPixelBudget>();
    }

    /// <summary>
    /// "Enter Play Mode Options" 로 도메인 리로드를 끄면 static 이 이전 플레이의 파괴된
    /// 인스턴스를 물고 있다(<see cref="PlayerBlockerExemptions"/> 과 같은 이유).
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    void Update() => Apply();

    void Apply()
    {
        int width = Screen.width;
        int height = Screen.height;
        if (width <= 0 || height <= 0)
            return;

        // 파이프라인이 우리 사본이 아니게 됐으면(품질 레벨 전환 등) 다시 뜬다.
        bool pipelineChanged = clone == null
            || !ReferenceEquals(QualitySettings.renderPipeline, clone);

        if (!pipelineChanged && width == appliedWidth && height == appliedHeight)
            return;

        if (pipelineChanged && !EnsureClone())
            return;

        appliedWidth = width;
        appliedHeight = height;

        // 픽셀 수가 renderScale 의 제곱으로 줄므로 예산 비율의 제곱근이 배율이다.
        float ratio = BudgetPixels / (float)(width * height);
        clone.renderScale = ratio >= 1f
            ? 1f
            : Mathf.Clamp(Mathf.Sqrt(ratio), MinScale, 1f);
    }

    /// <summary>원본 URP 에셋의 사본을 만들어 활성 파이프라인으로 건다.</summary>
    bool EnsureClone()
    {
        RenderPipelineAsset active = QualitySettings.renderPipeline;

        // 이미 우리 사본이 걸려 있는데 clone 참조만 잃은 경우는 없다 — 사본은 여기서만 만든다.
        if (active is not UniversalRenderPipelineAsset source)
        {
            // 품질 레벨에 에셋이 없으면 프로젝트 기본값을 쓴다.
            if (GraphicsSettings.defaultRenderPipeline is not UniversalRenderPipelineAsset fallback)
                return false;

            source = fallback;
        }

        if (!restoreToCaptured)
        {
            restoreTo = QualitySettings.renderPipeline;
            restoreToCaptured = true;
        }

        UniversalRenderPipelineAsset made = Instantiate(source);
        made.name = source.name + " (pixel budget)";
        made.hideFlags = HideFlags.HideAndDontSave;

        if (clone != null)
            Destroy(clone);

        clone = made;
        QualitySettings.renderPipeline = clone;
        return true;
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;

        if (!restoreToCaptured)
            return;

        // 사본을 물고 있는 채로 끝내면 에디터가 다음 플레이까지 그것을 쓴다.
        if (ReferenceEquals(QualitySettings.renderPipeline, clone))
            QualitySettings.renderPipeline = restoreTo;

        if (clone != null)
            DestroyImmediate(clone);

        clone = null;
        restoreToCaptured = false;
    }
}
