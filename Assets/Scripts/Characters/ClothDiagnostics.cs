using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Sevarog 천(<see cref="Cloth"/>)이 깨지는 원인을 <b>A/B 로 확정하는 실험 러너</b>다.
/// <c>Assets/Scenes/SevarogClothPreview.unity</c> 의 play mode 전용 —
/// <c>Tools/NAN2026/Sevarog/Run Cloth Experiment</c> 가 붙이고 돌린다.
///
/// <para><b>무엇을 가르는 실험인가.</b> 대조군(소서리스 Cloak)과의 실측 비교로 후보가
/// 둘로 좁혀졌다. ① 캡슐 콜라이더 침투 — Sevarog 는 천 정점의 25.6%(534/2086)가 캡슐
/// <i>안에서</i> 시작하고 그중 79개는 고정(maxDistance=0)인데, 소서리스는 1.9%에
/// 고정 침투가 <b>0</b>이다. ② 솔버 여유 — Sevarog 는 솔버를 절반으로 돌리며
/// (120 vs 240) 외부 가속을 2.5배(1.0 vs 0.4) 먹인다.</para>
///
/// <para><b>정지 실험이 먼저인 이유.</b> 증상이 "play mode 시작부터 깨져 있고 떨림이
/// 없다"이다. 관성 계열(②)은 운동에 비례하므로 정지 상태에서 나타날 수 없고, 나타나면
/// 진동으로 보인다. 그래서 <b>Idle·이동 없음</b>에서 프레임 0부터 재면 ②를 통째로
/// 배제하거나 확정할 수 있다. 워밍업을 버리지 않는 이유도 이것이다 — 버리면 "시작부터"
/// 라는 증거가 사라진다.</para>
///
/// <para><b>지표를 전부 <see cref="Cloth.vertices"/> 에서 낸다.</b>
/// <see cref="SkinnedMeshRenderer.BakeMesh(Mesh)"/> 가 cloth 결과를 반영하는지는
/// 미확인이라, 그 의존을 없앴다. 렌더 메시 삼각형을 cloth 정점으로 사상해 cloth 공간
/// 위상(모서리·1-ring·이면각)을 만든다 — 이 대응은 edit mode 실측에서 미대응 0,
/// 잔차 0.00000 m 로 정확함이 확인됐다.</para>
///
/// <para><b>참조는 조건이 아니라 동반 측정이다.</b> 대상과 같은 메시·본·rootBone 을
/// 쓰되 <see cref="Cloth"/> 가 없는 렌더러를 만들어 매 프레임 굽는다. 그것이 "천이
/// 없었다면 있었을 모양"이고, 모든 지표를 그 프레임의 참조와 나란히 내므로 cloth 가
/// <b>더한 양</b>이 바로 읽힌다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class ClothDiagnostics : MonoBehaviour
{
    /// <summary>한 조건 = 한 번의 재초기화 + 고정 길이 측정.</summary>
    sealed class Condition
    {
        public string Name;
        public string Clip = "Idle";
        public bool Motion;
        public bool RemoveColliders;
        public float SolverFrequency = -1f;    // -1 = 프리팹 값 유지
        public float WorldAcceleration = -1f;  // -1 = 프리팹 값 유지
        public float MaxDistanceScale = 1f;
        public int Frames = 120;
    }

    /// <summary>
    /// 1단계는 정지(Idle·이동 없음)에서 프레임 0부터, 2단계는 운동(Jog_Fwd)에서.
    /// 2단계 끝의 <c>M_A'</c> 는 <b>결정성 검사</b>다 — <c>M_A</c> 와 다르면
    /// 조건 간 차이보다 실행 간 편차가 크다는 뜻이라 실험 전체가 무효다.
    /// </summary>
    static readonly Condition[] Plan =
    {
        // --- 1단계: 정지 ---
        new Condition { Name = "S_A  현재",              Clip = "Idle", Motion = false },
        new Condition { Name = "S_B  콜라이더제거",      Clip = "Idle", Motion = false, RemoveColliders = true },
        new Condition { Name = "S_E  maxDist x0.25",     Clip = "Idle", Motion = false, MaxDistanceScale = 0.25f },
        new Condition { Name = "S_BE 콜라이더+maxDist",  Clip = "Idle", Motion = false, RemoveColliders = true, MaxDistanceScale = 0.25f },

        // --- 2단계: 운동 ---
        new Condition { Name = "M_A  현재",              Clip = "Jog_Fwd", Motion = true, Frames = 420 },
        new Condition { Name = "M_B  콜라이더제거",      Clip = "Jog_Fwd", Motion = true, Frames = 420, RemoveColliders = true },
        new Condition { Name = "M_C  솔버240/가속0.4",   Clip = "Jog_Fwd", Motion = true, Frames = 420, SolverFrequency = 240f, WorldAcceleration = 0.4f },
        new Condition { Name = "M_D  콜라이더+솔버",     Clip = "Jog_Fwd", Motion = true, Frames = 420, RemoveColliders = true, SolverFrequency = 240f, WorldAcceleration = 0.4f },
        new Condition { Name = "M_E  maxDist x0.25",     Clip = "Jog_Fwd", Motion = true, Frames = 420, MaxDistanceScale = 0.25f },
        new Condition { Name = "M_A' 현재(재실행)",      Clip = "Jog_Fwd", Motion = true, Frames = 420 },
    };

    [Header("Target (null 이면 씬에서 자동 탐색)")]
    public Cloth cloth;

    [Header("Output (프로젝트 루트 기준)")]
    public string reportPath = "Temp/sevarog-cloth-experiment.txt";
    public string csvPath = "Temp/sevarog-cloth-experiment.csv";

    [Header("결정성")]
    public bool deterministic = true;
    public bool autoStopPlaymode = true;

    // SpringBoneClothPreview 와 같은 운동 프로파일. 조건마다 동일한 궤적을 재현해야
    // worldVelocityScale/worldAccelerationScale 이 받는 입력이 같아진다.
    const float MoveDuration = 2.0f;
    const float SettleDuration = 1.5f;
    const float TurnDuration = 1.0f;
    const float MoveSpeed = 3.5f;
    const float Dt = 1f / 60f;

    SkinnedMeshRenderer dressRenderer;
    SkinnedMeshRenderer refRenderer;
    Transform rootBone;
    Animator animator;
    Transform subject;          // 운동시킬 루트 (프리뷰 드라이버가 움직이던 것)
    Transform cameraRig;
    Behaviour previewDriver;    // SpringBoneClothPreview — 이중 구동 방지로 끈다

    Mesh refBake;
    int[] clothToMesh;          // cloth 정점 → 참조 메시 정점 하나
    int[] edgeA, edgeB;         // cloth 공간 고유 모서리
    int[][] ring;               // cloth 정점 1-ring
    int[] triA, triB, triC;     // cloth 공간 삼각형
    int[] edgeTri0, edgeTri1;   // 모서리에 붙은 삼각형 (없으면 -1)

    ClothSkinningCoefficient[] pristine;
    CapsuleCollider[] pristineCapsules;
    float pristineSolver, pristineAccel;
    Vector3 startPos;
    Quaternion startRot;

    float[] appliedMaxDistance;
    Vector3[] prevVerts;
    readonly List<string> csv = new List<string>();
    readonly List<string> summary = new List<string>();
    string spaceCheck = "";

    void Start()
    {
        if (cloth == null)
            cloth = FindFirstObjectByType<Cloth>();
        if (cloth == null)
        {
            Debug.LogError("[ClothDiagnostics] Cloth 를 찾지 못했다.");
            enabled = false;
            return;
        }

        dressRenderer = cloth.GetComponent<SkinnedMeshRenderer>();
        rootBone = dressRenderer.rootBone;

        animator = FindFirstObjectByType<Animator>();
        if (animator == null)
        {
            Debug.LogError("[ClothDiagnostics] Animator 를 찾지 못했다.");
            enabled = false;
            return;
        }

        // 프리뷰 드라이버가 움직이던 루트를 그대로 실험 대상으로 삼는다.
        previewDriver = FindFirstObjectByType<SpringBoneClothPreview>();
        subject = previewDriver != null ? previewDriver.transform : animator.transform.root;
        if (previewDriver != null)
        {
            cameraRig = Camera.main != null ? Camera.main.transform : null;
            previewDriver.enabled = false;   // 이중 구동 방지
        }

        startPos = subject.position;
        startRot = subject.rotation;

        pristine = cloth.coefficients;
        pristineCapsules = cloth.capsuleColliders;
        pristineSolver = cloth.clothSolverFrequency;
        pristineAccel = cloth.worldAccelerationScale;

        if (deterministic)
            Time.captureDeltaTime = Dt;

        csv.Add("condition,frame,clipTime,phase,devMax,violMax,violCount," +
                "spikeMax,spikeP99,refSpikeMax,dihedralMax,refDihedralMax,dihedralOver120," +
                "stretchMax,stretchP99,inside,pinnedInside,moveMax,nan");

        StartCoroutine(RunAll());
    }

    /// <summary>대상과 같은 메시·본·rootBone 을 쓰되 Cloth 없는 참조 렌더러.</summary>
    void BuildReference()
    {
        GameObject go = new GameObject("__ClothRef");
        go.transform.SetParent(dressRenderer.transform.parent, false);
        go.transform.localPosition = dressRenderer.transform.localPosition;
        go.transform.localRotation = dressRenderer.transform.localRotation;
        go.transform.localScale = dressRenderer.transform.localScale;

        refRenderer = go.AddComponent<SkinnedMeshRenderer>();
        refRenderer.sharedMesh = dressRenderer.sharedMesh;
        refRenderer.bones = dressRenderer.bones;
        refRenderer.rootBone = dressRenderer.rootBone;
        refRenderer.updateWhenOffscreen = true;

        // 렌더는 끄되 컴포넌트는 살려 둔다. disabled 렌더러의 BakeMesh 가 제 포즈를
        // 내놓는지는 미확인이라, 그 변수를 없앤다.
        refRenderer.enabled = true;
        refRenderer.forceRenderingOff = true;

        refBake = new Mesh();
    }

    /// <summary>렌더러 로컬 → rootBone 로컬. <see cref="Cloth.vertices"/> 가 사는 공간.</summary>
    Matrix4x4 RefToClothSpace()
    {
        return rootBone.worldToLocalMatrix * refRenderer.transform.localToWorldMatrix;
    }

    /// <summary>
    /// <see cref="Cloth.vertices"/> 가 rootBone 로컬인지 렌더러 로컬인지 <b>런타임에서
    /// 직접 가른다</b>. edit mode 에서 rootBone(=pelvis) 로컬이 잔차 0 이었으나, 그건
    /// 정지 포즈에서의 확인이다. 여기서 틀리면 이후 모든 수치가 측정 오차이므로
    /// 리포트 맨 앞에 박아 둔다.
    /// </summary>
    string CheckClothSpace()
    {
        refRenderer.BakeMesh(refBake, true);
        Vector3[] mv = refBake.vertices;
        Vector3[] cv = cloth.vertices;

        Mesh dressBake = new Mesh();
        dressRenderer.BakeMesh(dressBake, true);
        Vector3[] dv = dressBake.vertices;

        var sb = new StringBuilder();
        sb.AppendLine("space check (frame " + Time.frameCount + "):");
        sb.AppendLine("  cloth.vertices   " + Describe(cv));
        sb.AppendLine("  refBake(원본)     " + Describe(mv));
        sb.AppendLine("  dressBake(원본)   " + Describe(dv) + "  <- BakeMesh 가 도는지");
        sb.AppendLine("  bindpose mesh    " + Describe(dressRenderer.sharedMesh.vertices));

        Matrix4x4 toCloth = RefToClothSpace();
        Vector3[] mvRoot = Transform(mv, toCloth);
        sb.AppendLine("  refBake→rootBone " + Describe(mvRoot)
                      + "  " + Residual(cv, mvRoot));
        sb.AppendLine("  refBake→그대로   " + Describe(mv)
                      + "  " + Residual(cv, mv));

        Destroy(dressBake);
        return sb.ToString().TrimEnd();
    }

    static Vector3[] Transform(Vector3[] v, Matrix4x4 m)
    {
        Vector3[] r = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++) r[i] = m.MultiplyPoint3x4(v[i]);
        return r;
    }

    static string Describe(Vector3[] v)
    {
        if (v == null || v.Length == 0) return "n=0";
        Vector3 c = Vector3.zero, lo = v[0], hi = v[0];
        for (int i = 0; i < v.Length; i++)
        {
            c += v[i];
            lo = Vector3.Min(lo, v[i]);
            hi = Vector3.Max(hi, v[i]);
        }

        c /= v.Length;
        return string.Format(CultureInfo.InvariantCulture,
            "n={0} centroid=({1:F2},{2:F2},{3:F2}) size=({4:F2},{5:F2},{6:F2})",
            v.Length, c.x, c.y, c.z, hi.x - lo.x, hi.y - lo.y, hi.z - lo.z);
    }

    /// <summary>격자 없이 전수 탐색한다 — 반경 밖이면 조용히 실패하던 경로를 없앤다.</summary>
    static string Residual(Vector3[] from, Vector3[] to)
    {
        float worst = 0f; double sum = 0; int n = 0;
        int step = Mathf.Max(1, from.Length / 300);
        for (int i = 0; i < from.Length; i += step)
        {
            float best = float.MaxValue;
            for (int j = 0; j < to.Length; j++)
            {
                float d = (to[j] - from[i]).sqrMagnitude;
                if (d < best) best = d;
            }

            float r = Mathf.Sqrt(best);
            if (r > worst) worst = r;
            sum += r; n++;
        }

        return string.Format(CultureInfo.InvariantCulture,
            "최근접잔차 평균={0:F5} 최대={1:F5} m", n > 0 ? sum / n : 0, worst);
    }

    /// <summary>
    /// cloth 정점 ↔ 참조 메시 정점 (양방향). <b>전수 탐색</b>이다 — 2,086 × 3,008 은
    /// 한 번뿐이라 비용이 무의미하고, 격자 반경 밖에서 조용히 실패하는 경로를 없애는
    /// 값이 훨씬 크다. 잔차가 크면 그대로 리포트에 나오게 둔다.
    /// </summary>
    void BuildCorrespondence()
    {
        refRenderer.BakeMesh(refBake, true);
        Vector3[] mvL = Transform(refBake.vertices, RefToClothSpace());
        Vector3[] cv = cloth.vertices;

        clothToMesh = new int[cv.Length];
        meshToCloth = new int[mvL.Length];

        float worstCloth = 0f;
        double sumCloth = 0;
        for (int i = 0; i < cv.Length; i++)
        {
            float best = float.MaxValue; int bestIndex = 0;
            for (int j = 0; j < mvL.Length; j++)
            {
                float d = (mvL[j] - cv[i]).sqrMagnitude;
                if (d < best) { best = d; bestIndex = j; }
            }

            clothToMesh[i] = bestIndex;
            float r = Mathf.Sqrt(best);
            sumCloth += r;
            if (r > worstCloth) worstCloth = r;
        }

        // 역방향: 메시 정점마다 담당 cloth 정점 (Cloth 가 정점을 병합하므로 필요)
        float worstMesh = 0f;
        int far = 0;
        for (int v = 0; v < mvL.Length; v++)
        {
            float best = float.MaxValue; int bestIndex = 0;
            for (int i = 0; i < cv.Length; i++)
            {
                float d = (cv[i] - mvL[v]).sqrMagnitude;
                if (d < best) { best = d; bestIndex = i; }
            }

            meshToCloth[v] = bestIndex;
            float r = Mathf.Sqrt(best);
            if (r > worstMesh) worstMesh = r;
            if (r > 0.01f) far++;
        }

        correspondenceReport = string.Format(CultureInfo.InvariantCulture,
            "corr: clothVerts={0} meshVerts={1}  cloth→mesh 잔차 평균={2:F5} 최대={3:F5} m  " +
            "mesh→cloth 최대={4:F5} m  1cm 초과={5}",
            cv.Length, mvL.Length, sumCloth / cv.Length, worstCloth, worstMesh, far);
    }

    int[] meshToCloth;
    string correspondenceReport = "";

    /// <summary>렌더 메시 삼각형을 cloth 정점으로 사상해 cloth 공간 위상을 만든다.</summary>
    void BuildTopology()
    {
        Mesh m = dressRenderer.sharedMesh;
        var ta = new List<int>(); var tb = new List<int>(); var tc = new List<int>();
        var seenTri = new HashSet<long>();

        for (int s = 0; s < m.subMeshCount; s++)
        {
            int[] t = m.GetTriangles(s);
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = meshToCloth[t[i]], b = meshToCloth[t[i + 1]], c = meshToCloth[t[i + 2]];
                if (a < 0 || b < 0 || c < 0) continue;
                if (a == b || b == c || a == c) continue;   // 병합으로 퇴화한 삼각형

                int lo = Mathf.Min(a, Mathf.Min(b, c));
                int hi = Mathf.Max(a, Mathf.Max(b, c));
                int mid = a + b + c - lo - hi;
                long key = ((long)lo * 4093 + mid) * 4093 + hi;
                if (!seenTri.Add(key)) continue;

                ta.Add(a); tb.Add(b); tc.Add(c);
            }
        }

        triA = ta.ToArray(); triB = tb.ToArray(); triC = tc.ToArray();

        // 고유 모서리 + 모서리에 붙은 삼각형 2개까지
        var edgeIndex = new Dictionary<long, int>();
        var ea = new List<int>(); var eb = new List<int>();
        var e0 = new List<int>(); var e1 = new List<int>();
        var rings = new List<HashSet<int>>();
        int clothCount = cloth.vertices.Length;
        for (int i = 0; i < clothCount; i++) rings.Add(new HashSet<int>());

        for (int t = 0; t < triA.Length; t++)
        {
            AddEdge(triA[t], triB[t], t, edgeIndex, ea, eb, e0, e1, rings);
            AddEdge(triB[t], triC[t], t, edgeIndex, ea, eb, e0, e1, rings);
            AddEdge(triC[t], triA[t], t, edgeIndex, ea, eb, e0, e1, rings);
        }

        edgeA = ea.ToArray(); edgeB = eb.ToArray();
        edgeTri0 = e0.ToArray(); edgeTri1 = e1.ToArray();

        ring = new int[clothCount][];
        for (int i = 0; i < clothCount; i++)
        {
            ring[i] = new int[rings[i].Count];
            rings[i].CopyTo(ring[i]);
        }

        topologyReport = string.Format(CultureInfo.InvariantCulture,
            "topo: cloth 삼각형={0} 모서리={1} 이웃없는정점={2}",
            triA.Length, edgeA.Length, CountIsolated());
    }

    string topologyReport = "";

    int CountIsolated()
    {
        int n = 0;
        for (int i = 0; i < ring.Length; i++)
            if (ring[i].Length == 0) n++;
        return n;
    }

    static void AddEdge(int u, int v, int tri, Dictionary<long, int> index,
                        List<int> ea, List<int> eb, List<int> e0, List<int> e1,
                        List<HashSet<int>> rings)
    {
        rings[u].Add(v);
        rings[v].Add(u);

        long key = u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;
        if (index.TryGetValue(key, out int at))
        {
            if (e1[at] < 0) e1[at] = tri;
            return;
        }

        index[key] = ea.Count;
        ea.Add(u); eb.Add(v); e0.Add(tri); e1.Add(-1);
    }

    // ---------------------------------------------------------------- 실행

    IEnumerator RunAll()
    {
        // 대응은 <b>첫 포즈가 적용된 뒤에</b> 만든다. Start() 시점에 구웠더니 참조
        // 렌더러가 아직 제 포즈를 내놓지 않아 2084/2086 이 미대응이 됐다(실측).
        BuildReference();
        for (int i = 0; i < 5; i++)
            yield return new WaitForEndOfFrame();

        // --- 보정 자세 ---
        // 전 정점 고정(maxDistance=0) + 콜라이더 제거면 cloth 는 순수 스킨과 <b>같아야</b>
        // 한다. 그 자세에서 대응을 만들어야 edit mode 와 같은 정확도가 나온다. 시뮬레이션이
        // 이미 어긋난 프레임에서 만들면 대응이 그 어긋남을 흡수해 위상이 부서진다(실측:
        // 프레임 5 에서 만들었더니 모서리 6,700 → 4,614, 고아 정점 419).
        // 그리고 여기서 나오는 잔차가 곧 <b>측정계 자체의 자기검사</b>다.
        cloth.enabled = false;
        cloth.capsuleColliders = new CapsuleCollider[0];
        // Unity 는 <b>전 정점 고정을 거부한다</b>: "Attempted to set all particles of an
        // already simulating cloth instance as 'fixed'". 그래서 0.1 mm 를 가진 정점 8개를
        // 남긴다 — 대응 정밀도에는 영향이 없고 규칙에는 걸리지 않는다.
        ClothSkinningCoefficient[] pin = new ClothSkinningCoefficient[pristine.Length];
        int freeStride = Mathf.Max(1, pin.Length / 8);
        for (int i = 0; i < pin.Length; i++)
        {
            pin[i] = pristine[i];   // collisionSphereDistance 는 프리팹 값(=비활성) 유지
            pin[i].maxDistance = i % freeStride == 0 ? 1e-4f : 0f;
        }

        cloth.coefficients = pin;
        subject.SetPositionAndRotation(startPos, startRot);
        animator.Play("Idle", 0, 0f);
        yield return new WaitForEndOfFrame();
        cloth.enabled = true;
        for (int i = 0; i < 15; i++)
            yield return new WaitForEndOfFrame();

        spaceCheck = CheckClothSpace();
        BuildCorrespondence();
        BuildTopology();

        if (edgeA.Length == 0)
        {
            Debug.LogError("[ClothDiagnostics] cloth 위상이 비었다 — 대응 실패. 리포트만 쓴다.\n"
                           + spaceCheck + "\n" + correspondenceReport);
            WriteReport();
            yield break;
        }

        for (int c = 0; c < Plan.Length; c++)
        {
            Condition cond = Plan[c];
            yield return StartCoroutine(RunCondition(cond));
        }

        WriteReport();
    }

    IEnumerator RunCondition(Condition cond)
    {
        // --- 재초기화: 조건마다 완전히 같은 출발점에서 시작한다 ---
        cloth.enabled = false;

        cloth.capsuleColliders = cond.RemoveColliders
            ? new CapsuleCollider[0]
            : pristineCapsules;
        cloth.clothSolverFrequency = cond.SolverFrequency > 0f ? cond.SolverFrequency : pristineSolver;
        cloth.worldAccelerationScale = cond.WorldAcceleration >= 0f ? cond.WorldAcceleration : pristineAccel;

        ClothSkinningCoefficient[] co = new ClothSkinningCoefficient[pristine.Length];
        for (int i = 0; i < co.Length; i++)
        {
            co[i] = pristine[i];
            co[i].maxDistance = pristine[i].maxDistance * cond.MaxDistanceScale;
        }

        cloth.coefficients = co;
        appliedMaxDistance = new float[co.Length];
        for (int i = 0; i < co.Length; i++) appliedMaxDistance[i] = co[i].maxDistance;

        subject.SetPositionAndRotation(startPos, startRot);
        animator.Play(cond.Clip, 0, 0f);
        yield return new WaitForEndOfFrame();

        cloth.enabled = true;
        prevVerts = null;

        // --- 측정: 프레임 0 부터. 워밍업을 버리지 않는다 ---
        float phaseTime = 0f, yaw = 0f;
        int phase = 0;
        var acc = new Accumulator(cond.Name);

        for (int f = 0; f < cond.Frames; f++)
        {
            yield return new WaitForEndOfFrame();
            Measure(cond, f, phase, acc);

            if (!cond.Motion)
            {
                FollowCamera();
                continue;
            }

            phaseTime += Dt;
            switch (phase)
            {
                case 0:
                    subject.position += subject.forward * (MoveSpeed * Dt);
                    if (phaseTime >= MoveDuration) { phase = 1; phaseTime = 0f; }
                    break;
                case 1:
                    if (phaseTime >= SettleDuration) { phase = 2; phaseTime = 0f; }
                    break;
                case 2:
                    yaw += 180f / TurnDuration * Dt;
                    subject.rotation = Quaternion.Euler(0f, yaw, 0f);
                    if (phaseTime >= TurnDuration)
                    {
                        yaw = Mathf.Round(yaw / 180f) * 180f;
                        subject.rotation = Quaternion.Euler(0f, yaw, 0f);
                        phase = 3; phaseTime = 0f;
                    }

                    break;
                default:
                    if (phaseTime >= SettleDuration) { phase = 0; phaseTime = 0f; }
                    break;
            }

            FollowCamera();
        }

        summary.Add(acc.Format());
    }

    void FollowCamera()
    {
        if (cameraRig == null) return;
        cameraRig.position = subject.position + new Vector3(0f, 1.3f, -6.2f);
        cameraRig.LookAt(subject.position + new Vector3(0f, 1.8f, 0f));
    }

    // ---------------------------------------------------------------- 측정

    sealed class Accumulator
    {
        public readonly string Name;
        public float SpikeMax, SpikeFirst, RefSpikeMax;
        public float DevMax, ViolMax, DihedralMax, RefDihedralMax, StretchMax, MoveMax;
        public int InsideMax, PinnedInsideMax, NaNFrames, DihedralOver120Max;
        public int SpikeMaxFrame = -1;
        public float SpikeAt1 = -1f, SpikeAt10 = -1f, SpikeAt60 = -1f;

        public Accumulator(string name) { Name = name; }

        public string Format()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0,-24} spike max={1:F4} (f{2})  f0={3:F4} f1={4:F4} f10={5:F4} f60={6:F4}  " +
                "ref spike max={7:F4}\n" +
                "{8,-24} dev max={9:F4}  viol max={10:F4}  dihedral max={11:F0}° (ref {12:F0}°) >120°={13}  " +
                "stretch max={14:F2}\n" +
                "{15,-24} inside max={16}  pinnedInside max={17}  프레임간 최대변위={18:F4} m  NaN프레임={19}",
                Name, SpikeMax, SpikeMaxFrame, SpikeFirst, SpikeAt1, SpikeAt10, SpikeAt60, RefSpikeMax,
                "", DevMax, ViolMax, DihedralMax, RefDihedralMax, DihedralOver120Max, StretchMax,
                "", InsideMax, PinnedInsideMax, MoveMax, NaNFrames);
        }
    }

    readonly List<float> scratch = new List<float>();

    void Measure(Condition cond, int frame, int phase, Accumulator acc)
    {
        refRenderer.BakeMesh(refBake, true);
        Vector3[] mv = refBake.vertices;
        Matrix4x4 m = RefToClothSpace();
        Vector3[] cv = cloth.vertices;

        int n = cv.Length;
        Vector3[] refCloth = new Vector3[n];
        int nan = 0;
        for (int i = 0; i < n; i++)
        {
            refCloth[i] = m.MultiplyPoint3x4(mv[clothToMesh[i]]);
            Vector3 a = cv[i];
            if (float.IsNaN(a.x) || float.IsNaN(a.y) || float.IsNaN(a.z) ||
                float.IsInfinity(a.x) || float.IsInfinity(a.y) || float.IsInfinity(a.z))
                nan++;
        }

        // 이탈 · 제약 위반
        float devMax = 0f, violMax = 0f; int violCount = 0;
        for (int i = 0; i < n; i++)
        {
            float dev = (cv[i] - refCloth[i]).magnitude;
            if (dev > devMax) devMax = dev;
            float viol = dev - appliedMaxDistance[i];
            if (viol > 0.01f) violCount++;
            if (viol > violMax) violMax = viol;
        }

        // 스파이크: 1-ring 평균과의 거리. 같은 프레임 참조와의 차이가 cloth 가 더한 뾰족함.
        scratch.Clear();
        float spikeMax = 0f, refSpikeMax = 0f;
        for (int i = 0; i < n; i++)
        {
            int[] r = ring[i];
            if (r.Length < 2) continue;

            Vector3 sc = Vector3.zero, sr = Vector3.zero;
            for (int k = 0; k < r.Length; k++) { sc += cv[r[k]]; sr += refCloth[r[k]]; }
            sc /= r.Length; sr /= r.Length;

            float lc = (cv[i] - sc).magnitude;
            float lr = (refCloth[i] - sr).magnitude;
            float delta = lc - lr;
            scratch.Add(delta);
            if (delta > spikeMax) spikeMax = delta;
            if (lr > refSpikeMax) refSpikeMax = lr;
        }

        float spikeP99 = Percentile(scratch, 0.99f);

        // 이면각 · 신장
        float dihMax = 0f, refDihMax = 0f; int over120 = 0;
        for (int e = 0; e < edgeA.Length; e++)
        {
            if (edgeTri1[e] < 0) continue;
            float d = Dihedral(cv, edgeTri0[e], edgeTri1[e]);
            float dr = Dihedral(refCloth, edgeTri0[e], edgeTri1[e]);
            if (d > dihMax) dihMax = d;
            if (dr > refDihMax) refDihMax = dr;
            if (d > 120f) over120++;
        }

        scratch.Clear();
        float stretchMax = 0f;
        for (int e = 0; e < edgeA.Length; e++)
        {
            float rest = (refCloth[edgeA[e]] - refCloth[edgeB[e]]).magnitude;
            if (rest < 1e-4f) continue;
            float cur = (cv[edgeA[e]] - cv[edgeB[e]]).magnitude / rest;
            scratch.Add(cur);
            if (cur > stretchMax) stretchMax = cur;
        }

        float stretchP99 = Percentile(scratch, 0.99f);

        // 캡슐 침투 — H1 의 직접 증거
        int inside = 0, pinnedInside = 0;
        CapsuleCollider[] caps = cloth.capsuleColliders;
        if (caps != null && caps.Length > 0)
        {
            Matrix4x4 toWorld = rootBone.localToWorldMatrix;
            for (int i = 0; i < n; i++)
            {
                Vector3 w = toWorld.MultiplyPoint3x4(refCloth[i]);   // 스킨 위치 기준
                if (!InsideAny(caps, w)) continue;
                inside++;
                if (appliedMaxDistance[i] <= 0.001f) pinnedInside++;
            }
        }

        // 떨림 판별: 프레임 간 정점 최대 변위
        float moveMax = 0f;
        if (prevVerts != null && prevVerts.Length == n)
            for (int i = 0; i < n; i++)
            {
                float d = (cv[i] - prevVerts[i]).magnitude;
                if (d > moveMax) moveMax = d;
            }

        prevVerts = cv;

        // 누적
        if (frame == 0) acc.SpikeFirst = spikeMax;
        if (frame == 1) acc.SpikeAt1 = spikeMax;
        if (frame == 10) acc.SpikeAt10 = spikeMax;
        if (frame == 60) acc.SpikeAt60 = spikeMax;
        if (spikeMax > acc.SpikeMax) { acc.SpikeMax = spikeMax; acc.SpikeMaxFrame = frame; }
        if (refSpikeMax > acc.RefSpikeMax) acc.RefSpikeMax = refSpikeMax;
        if (devMax > acc.DevMax) acc.DevMax = devMax;
        if (violMax > acc.ViolMax) acc.ViolMax = violMax;
        if (dihMax > acc.DihedralMax) acc.DihedralMax = dihMax;
        if (refDihMax > acc.RefDihedralMax) acc.RefDihedralMax = refDihMax;
        if (over120 > acc.DihedralOver120Max) acc.DihedralOver120Max = over120;
        if (stretchMax > acc.StretchMax) acc.StretchMax = stretchMax;
        if (inside > acc.InsideMax) acc.InsideMax = inside;
        if (pinnedInside > acc.PinnedInsideMax) acc.PinnedInsideMax = pinnedInside;
        if (moveMax > acc.MoveMax) acc.MoveMax = moveMax;
        if (nan > 0) acc.NaNFrames++;

        AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
        csv.Add(string.Format(CultureInfo.InvariantCulture,
            "{0},{1},{2:F3},{3},{4:F4},{5:F4},{6},{7:F4},{8:F4},{9:F4},{10:F1},{11:F1},{12},{13:F3},{14:F3},{15},{16},{17:F4},{18}",
            cond.Name, frame, st.normalizedTime, phase,
            devMax, violMax, violCount,
            spikeMax, spikeP99, refSpikeMax,
            dihMax, refDihMax, over120,
            stretchMax, stretchP99,
            inside, pinnedInside, moveMax, nan));
    }

    float Dihedral(Vector3[] v, int t0, int t1)
    {
        Vector3 n0 = Vector3.Cross(v[triB[t0]] - v[triA[t0]], v[triC[t0]] - v[triA[t0]]);
        Vector3 n1 = Vector3.Cross(v[triB[t1]] - v[triA[t1]], v[triC[t1]] - v[triA[t1]]);
        if (n0.sqrMagnitude < 1e-12f || n1.sqrMagnitude < 1e-12f) return 0f;
        return Vector3.Angle(n0, n1);
    }

    static bool InsideAny(CapsuleCollider[] caps, Vector3 world)
    {
        for (int c = 0; c < caps.Length; c++)
        {
            CapsuleCollider cc = caps[c];
            if (cc == null) continue;

            Transform t = cc.transform;
            Vector3 axis = cc.direction == 0 ? Vector3.right
                         : cc.direction == 1 ? Vector3.up : Vector3.forward;
            float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
            Vector3 p0 = t.TransformPoint(cc.center - axis * half);
            Vector3 p1 = t.TransformPoint(cc.center + axis * half);
            Vector3 ab = p1 - p0;
            float k = ab.sqrMagnitude > 1e-9f
                ? Mathf.Clamp01(Vector3.Dot(world - p0, ab) / ab.sqrMagnitude) : 0f;
            if ((world - (p0 + ab * k)).magnitude < cc.radius) return true;
        }

        return false;
    }

    // ---------------------------------------------------------------- 출력

    void WriteReport()
    {
        // 프리팹 값으로 되돌려 놓는다 — play mode 를 나가도 인스턴스가 남을 수 있다.
        cloth.capsuleColliders = pristineCapsules;
        cloth.clothSolverFrequency = pristineSolver;
        cloth.worldAccelerationScale = pristineAccel;
        cloth.coefficients = pristine;
        if (deterministic) Time.captureDeltaTime = 0f;

        var sb = new StringBuilder();
        sb.AppendLine("=== Sevarog Cloth 원인 확정 실험 ===");
        sb.AppendLine(spaceCheck);
        sb.AppendLine(correspondenceReport);
        sb.AppendLine(topologyReport);
        sb.AppendLine();
        sb.AppendLine("지표: spike = |정점 - 1ring평균| 을 같은 프레임 참조(천 없는 순수 스킨)와");
        sb.AppendLine("      뺀 값. 0 이면 cloth 가 뾰족함을 더하지 않은 것이다.");
        sb.AppendLine("      f0/f1/f10/f60 은 그 프레임의 spike — '시작부터 깨졌는가'를 본다.");
        sb.AppendLine("      프레임간 최대변위가 작은데 spike 가 크면 '정적 변형', 둘 다 크면 '진동'.");
        sb.AppendLine();

        for (int i = 0; i < summary.Count; i++)
        {
            sb.AppendLine(summary[i]);
            sb.AppendLine();
        }

        WriteFile(reportPath, sb.ToString());
        WriteFile(csvPath, string.Join("\n", csv));
        Debug.Log("[ClothDiagnostics] 실험 완료.\n" + sb);

#if UNITY_EDITOR
        if (autoStopPlaymode)
            UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    void WriteFile(string rel, string content)
    {
        string root = Path.GetDirectoryName(Application.dataPath);
        string full = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllText(full, content);
    }

    static float Percentile(List<float> v, float p)
    {
        if (v.Count == 0) return 0f;
        v.Sort();
        return v[Mathf.Clamp((int)(v.Count * p), 0, v.Count - 1)];
    }

    static Vector3Int Cell(Vector3 p, float s) => new Vector3Int(
        Mathf.RoundToInt(p.x / s), Mathf.RoundToInt(p.y / s), Mathf.RoundToInt(p.z / s));

    void OnDestroy()
    {
        if (refRenderer != null) Destroy(refRenderer.gameObject);
        if (refBake != null) Destroy(refBake);
    }
}
