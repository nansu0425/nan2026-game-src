using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;   // SetSourcePlayable 은 이 네임스페이스의 확장 메서드다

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
    /// <summary>캡슐 구성. 원인이 확정된 뒤의 처방 후보들이다.</summary>
    public enum CapsuleMode
    {
        /// <summary>프리팹 그대로 — 다리 4개 + pelvis.</summary>
        Keep,
        /// <summary>전부 제거. Sevarog 는 <b>다리가 없다</b>(본체 메시가 y=0.90 에서 끝난다)
        /// — 하반신은 전부 천이라, 감쌀 몸이 없는 캡슐은 천이 있어야 할 자리를 차지한다.</summary>
        None,
        /// <summary>pelvis 하나만, 얇게. 몸이 실제로 있는 유일한 자리다.</summary>
        PelvisOnly,
        /// <summary>처방 <b>전</b>의 캡슐 구성을 런타임에 되살린다 — 다리 4개(thigh 0.17 ·
        /// calf 0.13) + pelvis 0.26. 프리팹을 되돌리지 않고 before/after 를 한 실행에서
        /// 나란히 뽑기 위한 것이다.</summary>
        LegacyLegs,
    }

    struct LegacySpec
    {
        public string Bone, To;
        public float Radius;
    }

    static readonly LegacySpec[] LegacyCapsules =
    {
        new LegacySpec { Bone = "thigh_l", To = "calf_l", Radius = 0.17f },
        new LegacySpec { Bone = "thigh_r", To = "calf_r", Radius = 0.17f },
        new LegacySpec { Bone = "calf_l",  To = "foot_l", Radius = 0.13f },
        new LegacySpec { Bone = "calf_r",  To = "foot_r", Radius = 0.13f },
        new LegacySpec { Bone = "pelvis",  To = "spine_01", Radius = 0.26f },
    };

    /// <summary>한 조건 = 한 번의 재초기화 + 고정 길이 측정.</summary>
    sealed class Condition
    {
        public string Name;
        public string Clip = "Idle";
        public bool Motion = true;
        public CapsuleMode Capsules = CapsuleMode.Keep;
        public float PelvisRadius = 0.20f;
        public int Frames = 300;
    }

    /// <summary>
    /// 처방 A/B. 클립을 넓혔다 — 앞선 실험은 Idle·Jog_Fwd·Swing1_Medium 3개뿐이었는데,
    /// 하반신이 가장 크게 흔들리는 것은 회전·강타·피격이다.
    /// 각 클립마다 현재(Keep) · 전부제거(None) · pelvis만(PelvisOnly) 셋을 나란히 돌린다.
    /// 마지막 한 줄은 <b>결정성 검사</b>(첫 조건 재실행)다.
    /// </summary>
    static readonly string[] Clips =
    {
        "Idle", "Jog_Fwd", "Walk_Left", "Turn_Rt_90",
        "Swing1_Medium", "Ultimate_Swing_120fps", "Knock_back",
    };

    /// <summary>
    /// 스냅샷 모드: 조건 둘만 돌리고 <b>최악 프레임의 천 형상</b>을 파일로 떠낸다.
    /// 그 파일을 edit mode 에서 렌더해 before/after 그림을 만든다.
    /// </summary>
    static Condition[] BuildSnapshotPlan()
    {
        return new[]
        {
            new Condition { Name = "BEFORE", Clip = "Turn_Rt_90", Capsules = CapsuleMode.LegacyLegs, Frames = 200 },
            new Condition { Name = "AFTER",  Clip = "Turn_Rt_90", Capsules = CapsuleMode.Keep,       Frames = 200 },
        };
    }

    static Condition[] BuildPlan()
    {
        var list = new List<Condition>();

        // 정지 기준선 — 관성 없이 "시작부터 깨지는가"만 본다
        foreach (CapsuleMode m in new[] { CapsuleMode.Keep, CapsuleMode.None, CapsuleMode.PelvisOnly })
            list.Add(new Condition
            {
                Name = "STATIC/" + m, Clip = "Idle", Motion = false, Capsules = m, Frames = 150,
            });

        foreach (string clip in Clips)
            foreach (CapsuleMode m in new[] { CapsuleMode.Keep, CapsuleMode.None, CapsuleMode.PelvisOnly })
                list.Add(new Condition { Name = clip + "/" + m, Clip = clip, Capsules = m });

        list.Add(new Condition { Name = "Jog_Fwd/Keep(재실행)", Clip = "Jog_Fwd", Capsules = CapsuleMode.Keep });
        return list.ToArray();
    }

    /// <summary>
    /// 관찰 모드 — <b>측정하지 않고 눈으로 본다.</b> 클립을 버튼으로 고르고, 캡슐 구성을
    /// 실행 중에 바꿔 처방 전/후를 그 자리에서 비교한다. 자동 종료도 하지 않는다.
    ///
    /// <para>프리뷰 씬의 <see cref="SpringBoneClothPreview"/> 는 Animator controller 의
    /// 상태만 재생할 수 있어 3개(Idle·Jog_Fwd·Swing1_Medium)로 묶여 있다. 이 모드는
    /// <see cref="UnityEngine.Playables.PlayableGraph"/> 로 클립을 직접 먹이므로 프로젝트에
    /// 들어온 클립 전부를 볼 수 있다.</para>
    /// </summary>
    [Header("관찰 모드 (측정 없이 클립을 눈으로 본다)")]
    public bool watchMode;

    [Header("스냅샷 모드 (before/after 렌더용 — 조건 2개만 돌고 형상을 떠낸다)")]
    public bool snapshotMode;

    /// <summary>스냅샷을 뜰 프레임. 두 조건이 같은 포즈여야 비교가 성립한다.</summary>
    const int SnapshotFrame = 150;

    Condition[] plan;

    [Header("클립 (에디터 스크립트가 채운다 — clipNames[i] 가 clips[i] 의 논리 이름)")]
    public AnimationClip[] clips = new AnimationClip[0];
    public string[] clipNames = new string[0];

    [Header("대응 (에디터 스크립트가 edit mode 에서 계산해 넣는다)")]
    public int[] clothToMesh = new int[0];
    public int[] meshToCloth = new int[0];
    public string correspondenceNote = "";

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
    int[] edgeA, edgeB;         // cloth 공간 고유 모서리
    int[][] ring;               // cloth 정점 1-ring
    int[] triA, triB, triC;     // cloth 공간 삼각형
    int[] edgeTri0, edgeTri1;   // 모서리에 붙은 삼각형 (없으면 -1)

    ClothSkinningCoefficient[] pristine;
    CapsuleCollider[] pristineCapsules;
    float[] pristineRadii;
    float pristineSolver, pristineAccel;
    Vector3 startPos;
    Quaternion startRot;

    float[] appliedMaxDistance;
    Vector3[] prevVerts;
    readonly List<string> csv = new List<string>();
    readonly List<string> summary = new List<string>();
    readonly List<string> clipLog = new List<string>();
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

        // <b>Cloth 를 가진 캐릭터의 Animator</b>여야 한다. 프리뷰 씬에는 캐릭터가 둘 있고
        // (Sevarog_SPRING_ON / _OFF), FindFirstObjectByType 은 어느 쪽을 줄지 보장하지 않는다.
        // 그걸로 잡으면 한 캐릭터에 클립을 먹이고 다른 캐릭터의 천을 재게 된다 — 실측으로
        // 모든 클립이 같은 포즈를 내놓았다(inside 가 클립과 무관하게 98 로 고정).
        animator = cloth.GetComponentInParent<Animator>();
        if (animator == null)
        {
            Debug.LogError("[ClothDiagnostics] Cloth 의 상위에서 Animator 를 찾지 못했다.");
            enabled = false;
            return;
        }

        // 측정 대상이 아닌 캐릭터는 꺼 둔다 — 측정에도 렌더에도 끼어들지 않게.
        foreach (Animator other in FindObjectsByType<Animator>(FindObjectsSortMode.None))
            if (other != animator) other.gameObject.SetActive(false);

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
        pristineRadii = new float[pristineCapsules.Length];
        for (int i = 0; i < pristineCapsules.Length; i++)
            pristineRadii[i] = pristineCapsules[i] != null ? pristineCapsules[i].radius : 0f;
        pristineSolver = cloth.clothSolverFrequency;
        pristineAccel = cloth.worldAccelerationScale;

        // 클립은 PlayableGraph 로 직접 먹인다. 컨트롤러가 같이 돌면 이중 구동이 된다.
        animator.runtimeAnimatorController = null;

        if (watchMode)
        {
            // 실시간으로 본다 — captureDeltaTime 을 걸면 렌더에 프레임이 묶여 뚝뚝 끊긴다.
            watchCapsules = CapsuleMode.Keep;
            if (clipNames.Length > 0) PlayClip(clipNames[0]);
            return;
        }

        if (deterministic)
            Time.captureDeltaTime = Dt;

        csv.Add("condition,frame,phase,devMax,violMax,violCount," +
                "spikeMax,spikeP99,refSpikeMax,dihedralMax,refDihedralMax,dihedralOver120," +
                "stretchMax,stretchP99,inside,pinnedInside,moveMax,spread,refSpread,nan");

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

    string calibrationFailed = "";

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
        BuildReference();
        for (int i = 0; i < 5; i++)
            yield return new WaitForEndOfFrame();

        // 대응은 <b>런타임에서 만들지 않는다.</b> 에디터 스크립트가 edit mode 에서 계산해
        // 넣어 준다(잔차 0.00000 m). 런타임 보정 자세(전 정점 고정 + 콜라이더 제거)로
        // 만들려던 시도는 실패했다 — 시뮬레이션이 완전히 수렴해 멈춘 뒤에도(40프레임 총
        // 변위 0.15 mm) 천이 순수 스킨에서 평균 1.6 cm 떨어진 자리에 서기 때문이다.
        // 그 자세로 만든 대응은 어긋남을 흡수해 위상을 부쉈다(모서리 5,837 → 4,254).
        if (clothToMesh == null || clothToMesh.Length != cloth.vertices.Length ||
            meshToCloth == null || meshToCloth.Length != dressRenderer.sharedMesh.vertexCount)
        {
            calibrationFailed = string.Format(CultureInfo.InvariantCulture,
                "!! 대응 배열이 없거나 길이가 안 맞는다 — 조건을 돌리지 않았다. " +
                "clothToMesh={0}/{1} meshToCloth={2}/{3}. " +
                "Tools/NAN2026/Sevarog/Run Cloth Experiment 로 실행할 것.",
                clothToMesh == null ? -1 : clothToMesh.Length, cloth.vertices.Length,
                meshToCloth == null ? -1 : meshToCloth.Length,
                dressRenderer.sharedMesh.vertexCount);
            Debug.LogWarning("[ClothDiagnostics] " + calibrationFailed);
            WriteReport();
            yield break;
        }

        spaceCheck = CheckClothSpace();
        BuildTopology();

        int isolated = CountIsolated();
        if (edgeA.Length == 0 || isolated > 60)
        {
            calibrationFailed = string.Format(CultureInfo.InvariantCulture,
                "!! 위상이 부실하다 — 조건을 돌리지 않았다. 고아 정점={0} (기준 60) 모서리={1}",
                isolated, edgeA.Length);
            Debug.LogWarning("[ClothDiagnostics] " + calibrationFailed);
            WriteReport();
            yield break;
        }

        plan = snapshotMode ? BuildSnapshotPlan() : BuildPlan();
        for (int c = 0; c < plan.Length; c++)
            yield return StartCoroutine(RunCondition(plan[c]));

        WriteReport();
    }

    IEnumerator RunCondition(Condition cond)
    {
        // --- 재초기화: 조건마다 완전히 같은 출발점에서 시작한다 ---
        cloth.enabled = false;

        cloth.capsuleColliders = BuildCapsuleSet(cond);
        cloth.clothSolverFrequency = pristineSolver;
        cloth.worldAccelerationScale = pristineAccel;

        ClothSkinningCoefficient[] co = new ClothSkinningCoefficient[pristine.Length];
        for (int i = 0; i < co.Length; i++) co[i] = pristine[i];

        cloth.coefficients = co;
        appliedMaxDistance = new float[co.Length];
        for (int i = 0; i < co.Length; i++) appliedMaxDistance[i] = co[i].maxDistance;

        subject.SetPositionAndRotation(startPos, startRot);
        PlayClip(cond.Clip);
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

        if (snapshotMode && snapCloth != null && snapRef != null)
        {
            WriteSnapshot(cond.Name, snapCloth, snapRef);
            snapCloth = null;
            snapRef = null;
        }
    }

    Vector3[] snapCloth, snapRef;

    UnityEngine.Playables.PlayableGraph graph;
    bool graphReady;

    /// <summary>
    /// Animator controller 를 거치지 않고 클립을 직접 먹인다. 컨트롤러에는 상태가 3개뿐인데
    /// 프로젝트에는 클립이 24개 있고, 하반신이 가장 크게 흔들리는 것은 회전·강타·피격이다.
    /// </summary>
    void PlayClip(string name) { PlayClip(name, false); }

    /// <param name="frozen">true 면 클립을 t=0 에 세워 둔다. 보정 자세용 —
    /// 포즈가 계속 움직이면 고정된 천이 스킨을 따라가지 못해(실측 1.6 cm 지연)
    /// 대응이 그 지연을 흡수하고 위상이 부서진다.</param>
    void PlayClip(string name, bool frozen)
    {
        AnimationClip clip = null;
        for (int i = 0; i < clipNames.Length && i < clips.Length; i++)
            if (clipNames[i] == name) { clip = clips[i]; break; }

        if (clip == null)
        {
            clipLog.Add("  [실패] " + name + " — clips=" + clips.Length + " names=" + clipNames.Length);
            return;
        }

        clipLog.Add(string.Format(CultureInfo.InvariantCulture,
            "  {0} len={1:F2}s animator={2}", name, clip.length,
            animator != null ? animator.gameObject.name : "null"));
        watchClip = name;

        if (graphReady) { graph.Destroy(); graphReady = false; }
        graph = UnityEngine.Playables.PlayableGraph.Create("ClothDiagnostics");
        var output = UnityEngine.Animations.AnimationPlayableOutput.Create(graph, "out", animator);
        var playable = UnityEngine.Animations.AnimationClipPlayable.Create(graph, clip);
        playable.SetApplyFootIK(false);
        output.SetSourcePlayable(playable);
        graph.Play();
        if (frozen) playable.SetSpeed(0d);
        graphReady = true;
    }

    /// <summary>
    /// 조건에 맞는 캡슐 집합. 매번 프리팹 반지름으로 되돌린 뒤 적용하므로 조건이
    /// 서로 오염되지 않는다.
    /// </summary>
    CapsuleCollider[] BuildCapsuleSet(Condition cond)
    {
        return BuildCapsuleSet(cond.Capsules, cond.PelvisRadius);
    }

    CapsuleCollider[] BuildCapsuleSet(CapsuleMode mode, float pelvisRadius)
    {
        for (int i = 0; i < pristineCapsules.Length; i++)
            if (pristineCapsules[i] != null) pristineCapsules[i].radius = pristineRadii[i];

        if (mode == CapsuleMode.None)
            return new CapsuleCollider[0];
        if (mode == CapsuleMode.Keep)
            return pristineCapsules;

        if (mode == CapsuleMode.LegacyLegs)
            return BuildLegacyCapsules();

        var list = new List<CapsuleCollider>();
        for (int i = 0; i < pristineCapsules.Length; i++)
        {
            CapsuleCollider cc = pristineCapsules[i];
            if (cc == null || cc.transform.parent == null || cc.transform.parent.name != "pelvis")
                continue;

            cc.radius = pelvisRadius;
            list.Add(cc);
        }

        return list.ToArray();
    }

    readonly List<GameObject> legacyObjects = new List<GameObject>();

    /// <summary>처방 전 캡슐을 런타임에 되살린다(옛 셋업의 역산 방식 그대로).</summary>
    CapsuleCollider[] BuildLegacyCapsules()
    {
        foreach (GameObject go in legacyObjects)
            if (go != null) Destroy(go);
        legacyObjects.Clear();

        var bones = new Dictionary<string, Transform>();
        foreach (Transform t in animator.GetComponentsInChildren<Transform>(true))
            bones[t.name] = t;

        var result = new List<CapsuleCollider>();
        foreach (LegacySpec spec in LegacyCapsules)
        {
            if (!bones.TryGetValue(spec.Bone, out Transform bone) ||
                !bones.TryGetValue(spec.To, out Transform to))
                continue;

            var go = new GameObject("__legacy_" + spec.Bone);
            go.transform.SetParent(bone, false);
            legacyObjects.Add(go);

            var cc = go.AddComponent<CapsuleCollider>();
            Vector3 localTo = bone.InverseTransformPoint(to.position);
            cc.center = localTo * 0.5f;
            cc.height = localTo.magnitude + spec.Radius * 2f;
            cc.radius = spec.Radius;
            float x = Mathf.Abs(localTo.x), y = Mathf.Abs(localTo.y), z = Mathf.Abs(localTo.z);
            cc.direction = x >= y && x >= z ? 0 : y >= z ? 1 : 2;
            cc.isTrigger = true;
            result.Add(cc);
        }

        return result.ToArray();
    }

    /// <summary>최악 프레임의 천 형상과 참조 형상을 OBJ 로 떠낸다(edit mode 렌더용).</summary>
    void WriteSnapshot(string name, Vector3[] clothLocal, Vector3[] refMesh)
    {
        Matrix4x4 toWorld = rootBone.localToWorldMatrix;
        Mesh src = dressRenderer.sharedMesh;

        // cloth 정점 → 메시 정점으로 펼쳐서 원래 삼각형을 그대로 쓴다
        var full = new Vector3[src.vertexCount];
        for (int v = 0; v < full.Length; v++)
            full[v] = toWorld.MultiplyPoint3x4(clothLocal[meshToCloth[v]]);

        WriteObj(name + "-cloth.obj", full, src);
        WriteObj(name + "-ref.obj", Transform(refMesh, refRenderer.transform.localToWorldMatrix), src);
    }

    void WriteObj(string rel, Vector3[] verts, Mesh src)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < verts.Length; i++)
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "v {0:F5} {1:F5} {2:F5}", verts[i].x, verts[i].y, verts[i].z));

        for (int s = 0; s < src.subMeshCount; s++)
        {
            int[] t = src.GetTriangles(s);
            for (int i = 0; i < t.Length; i += 3)
                sb.AppendLine(string.Format("f {0} {1} {2}", t[i] + 1, t[i + 1] + 1, t[i + 2] + 1));
        }

        WriteFile("Temp/" + rel, sb.ToString());
    }

    void FollowCamera()
    {
        if (cameraRig == null) return;
        cameraRig.position = subject.position + new Vector3(0f, 1.3f, -6.2f);
        cameraRig.LookAt(subject.position + new Vector3(0f, 1.8f, 0f));
    }

    // ---------------------------------------------------------------- 관찰 모드

    CapsuleMode watchCapsules = CapsuleMode.Keep;
    string watchClip = "";
    bool watchMotion = true;
    float watchPhaseTime, watchYaw;
    int watchPhase;
    Vector2 watchScroll;

    void Update()
    {
        if (!watchMode || !watchMotion) return;

        float dt = Time.deltaTime;
        watchPhaseTime += dt;
        switch (watchPhase)
        {
            case 0:
                subject.position += subject.forward * (MoveSpeed * dt);
                if (watchPhaseTime >= MoveDuration) { watchPhase = 1; watchPhaseTime = 0f; }
                break;
            case 1:
                if (watchPhaseTime >= SettleDuration) { watchPhase = 2; watchPhaseTime = 0f; }
                break;
            case 2:
                watchYaw += 180f / TurnDuration * dt;
                subject.rotation = Quaternion.Euler(0f, watchYaw, 0f);
                if (watchPhaseTime >= TurnDuration)
                {
                    watchYaw = Mathf.Round(watchYaw / 180f) * 180f;
                    subject.rotation = Quaternion.Euler(0f, watchYaw, 0f);
                    watchPhase = 3; watchPhaseTime = 0f;
                }

                break;
            default:
                if (watchPhaseTime >= SettleDuration) { watchPhase = 0; watchPhaseTime = 0f; }
                break;
        }

        FollowCamera();
    }

    void ApplyWatchCapsules(CapsuleMode mode)
    {
        watchCapsules = mode;
        cloth.enabled = false;
        cloth.capsuleColliders = BuildCapsuleSet(mode, 0.20f);
        cloth.enabled = true;
    }

    void OnGUI()
    {
        if (!watchMode) return;

        GUILayout.BeginArea(new Rect(12f, 12f, 300f, Screen.height - 24f), GUI.skin.box);
        GUILayout.Label("<b>Sevarog Cloth — 관찰</b>", new GUIStyle(GUI.skin.label) { richText = true });
        GUILayout.Label("클립: " + (watchClip.Length > 0 ? watchClip : "-"));

        GUILayout.Space(4f);
        // 이름을 분명히 한다. "처방전"은 처방 문서로 읽혀 어느 쪽이 고친 것인지 헷갈렸다.
        GUILayout.Label("캡슐 구성 (실행 중 전환)");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(watchCapsules == CapsuleMode.Keep ? "▶ 프리팹(pelvis 1)" : "프리팹(pelvis 1)"))
            ApplyWatchCapsules(CapsuleMode.Keep);
        if (GUILayout.Button(watchCapsules == CapsuleMode.LegacyLegs ? "▶ 옛 구성(다리 4)" : "옛 구성(다리 4)"))
            ApplyWatchCapsules(CapsuleMode.LegacyLegs);
        if (GUILayout.Button(watchCapsules == CapsuleMode.None ? "▶ 없음" : "없음"))
            ApplyWatchCapsules(CapsuleMode.None);
        GUILayout.EndHorizontal();

        if (GUILayout.Button(watchMotion ? "이동 멈추기" : "이동 시작"))
            watchMotion = !watchMotion;

        if (GUILayout.Button("제자리로"))
        {
            subject.SetPositionAndRotation(startPos, startRot);
            watchPhase = 0; watchPhaseTime = 0f; watchYaw = 0f;
            FollowCamera();
        }

        GUILayout.Space(6f);
        GUILayout.Label("클립 (" + clipNames.Length + ")");
        watchScroll = GUILayout.BeginScrollView(watchScroll);
        for (int i = 0; i < clipNames.Length; i++)
        {
            if (!GUILayout.Button((clipNames[i] == watchClip ? "▶ " : "   ") + clipNames[i]))
                continue;

            watchClip = clipNames[i];
            PlayClip(clipNames[i]);
        }

        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    // ---------------------------------------------------------------- 측정

    sealed class Accumulator
    {
        public readonly string Name;
        public float SpikeMax, SpikeFirst, RefSpikeMax;
        public float DevMax, ViolMax, DihedralMax, RefDihedralMax, StretchMax, MoveMax;
        public float SpreadMax, RefSpreadMax;
        public Vector3 FirstCentroid;
        public float PoseDelta;          // 참조(순수 스킨) 중심의 이동량 — 포즈가 실제로 바뀌었나
        public int InsideMax, PinnedInsideMax, NaNFrames, DihedralOver120Max;
        public int SpikeMaxFrame = -1;
        public float SpikeAt1 = -1f, SpikeAt10 = -1f, SpikeAt60 = -1f;

        public Accumulator(string name) { Name = name; }

        public string Format()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0,-28} spike max={1:F4} (f{2})  f0={3:F4}  ref={4:F4}   포즈이동={5:F3} m\n" +
                "{6,-28} 바깥으로 밀려난 양 p95 max={7:F4} m  (참조 반경 {8:F3} m)\n" +
                "{9,-28} inside={10}  pinnedInside={11}  stretch={12:F2}  viol={13:F3}  " +
                "프레임간변위={14:F4}  NaN={15}",
                Name, SpikeMax, SpikeMaxFrame, SpikeFirst, RefSpikeMax, PoseDelta,
                "", SpreadMax, RefSpreadMax,
                "", InsideMax, PinnedInsideMax, StretchMax, ViolMax, MoveMax, NaNFrames);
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

        // 실루엣: 캐릭터 수직축에서의 수평 거리. Sevarog 는 다리 없이 떠 있고 하반신이
        // <b>좁은 수직 다발</b>로 모여 있는 것이 정답이다(UE 원본). 캡슐이 천을 바깥으로
        // 밀면 이 값이 참조보다 커진다 — 부풀었다는 뜻이다.
        //
        // 축은 <b>캐릭터 자신의 루트</b>다. 프리뷰 부모를 쓰면 캐릭터가 옆으로 오프셋된
        // 만큼 절대값이 통째로 부풀어 읽을 수 없다(실측: p95 가 1.78 m 로 나왔다).
        // 그리고 cloth 와 참조의 p95 를 따로 내서 빼면 안 된다 — 같은 정점끼리
        // <b>짝지어</b> 뺀 뒤 분위수를 내야 "얼마나 밀려났나"가 된다.
        scratch.Clear();
        Matrix4x4 clothToWorld = rootBone.localToWorldMatrix;
        Vector3 axis = animator.transform.position;
        float refSpread = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 wc = clothToWorld.MultiplyPoint3x4(cv[i]);
            Vector3 wr = clothToWorld.MultiplyPoint3x4(refCloth[i]);
            float rc = new Vector2(wc.x - axis.x, wc.z - axis.z).magnitude;
            float rr = new Vector2(wr.x - axis.x, wr.z - axis.z).magnitude;
            scratch.Add(rc - rr);
            if (rr > refSpread) refSpread = rr;
        }

        float spread = Percentile(scratch, 0.95f);   // 바깥으로 밀려난 양 p95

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

        // 스냅샷은 <b>고정 프레임</b>에서 뜬다. 최악 프레임을 쓰면 조건마다 다른 포즈가
        // 잡혀 비교가 안 된다 — 실측으로 BEFORE 는 f75, AFTER 는 f0(켠 직후 전이)이 잡혔다.
        if (snapshotMode && frame == SnapshotFrame)
        {
            snapCloth = (Vector3[])cv.Clone();
            snapRef = (Vector3[])mv.Clone();
        }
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
        if (spread > acc.SpreadMax) acc.SpreadMax = spread;
        if (refSpread > acc.RefSpreadMax) acc.RefSpreadMax = refSpread;
        if (nan > 0) acc.NaNFrames++;

        // 포즈가 실제로 바뀌는지 — 참조(순수 스킨) 중심이 얼마나 움직였나.
        // 클립 재생이 안 걸리면 이 값이 0 에 붙는다.
        Vector3 refCentroid = Vector3.zero;
        for (int i = 0; i < n; i++) refCentroid += refCloth[i];
        refCentroid /= n;
        if (frame == 0) acc.FirstCentroid = refCentroid;
        float poseDelta = (refCentroid - acc.FirstCentroid).magnitude;
        if (poseDelta > acc.PoseDelta) acc.PoseDelta = poseDelta;

        csv.Add(string.Format(CultureInfo.InvariantCulture,
            "{0},{1},{2},{3:F4},{4:F4},{5},{6:F4},{7:F4},{8:F4},{9:F1},{10:F1},{11},{12:F3},{13:F3},{14},{15},{16:F4},{17:F4},{18:F4},{19}",
            cond.Name, frame, phase,
            devMax, violMax, violCount,
            spikeMax, spikeP99, refSpikeMax,
            dihMax, refDihMax, over120,
            stretchMax, stretchP99,
            inside, pinnedInside, moveMax,
            spread, refSpread, nan));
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
        if (calibrationFailed.Length > 0)
        {
            sb.AppendLine(calibrationFailed);
            sb.AppendLine();
        }

        sb.AppendLine(spaceCheck);
        sb.AppendLine(correspondenceNote);
        sb.AppendLine(topologyReport);
        sb.AppendLine();
        sb.AppendLine("클립 재생 로그 (조건 순서):");
        for (int i = 0; i < clipLog.Count; i++) sb.AppendLine(clipLog[i]);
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
        if (graphReady) { graph.Destroy(); graphReady = false; }
        if (refRenderer != null) Destroy(refRenderer.gameObject);
        if (refBake != null) Destroy(refBake);
    }
}
