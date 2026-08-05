using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// <see cref="ClothDiagnostics"/> 실험을 한 번에 돌린다.
/// 메뉴 <c>Tools/NAN2026/Sevarog/Run Cloth Experiment</c>.
///
/// <para>프리뷰 씬을 열고, 러너를 붙이고, play mode 에 들어간다. 러너가 조건들을
/// 순서대로 돌린 뒤 <c>Temp/sevarog-cloth-experiment.txt</c> · <c>.csv</c> 를 쓰고
/// 스스로 play mode 를 나온다. 씬은 저장하지 않는다 — 러너는 실험 도구지 씬의
/// 일부가 아니다.</para>
/// </summary>
public static class SevarogClothExperiment
{
    const string ScenePath = "Assets/Scenes/SevarogClothPreview.unity";

    /// <summary>
    /// 측정 없이 <b>눈으로 보는</b> 모드. 프로젝트에 들어온 Sevarog 클립을 전부 싣고
    /// play mode 에 들어간다. 화면 왼쪽 GUI 에서 클립을 고르고 캡슐 구성(현재/처방전/없음)을
    /// 실행 중에 전환할 수 있다. 자동으로 play mode 를 나가지 않는다.
    /// </summary>
    [MenuItem("Tools/NAN2026/Sevarog/Watch Cloth (play)")]
    public static void Watch() { Run(false, true); }

    [MenuItem("Tools/NAN2026/Sevarog/Run Cloth Snapshot (before/after)")]
    public static void RunSnapshot() { Run(true, false); }

    [MenuItem("Tools/NAN2026/Sevarog/Run Cloth Experiment")]
    public static void Run() { Run(false, false); }

    public static void Run(bool snapshot) { Run(snapshot, false); }

    public static void Run(bool snapshot, bool watch)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[SevarogClothExperiment] 이미 play mode 다.");
            return;
        }

        if (EditorSceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        ClothDiagnostics runner = Object.FindFirstObjectByType<ClothDiagnostics>();
        if (runner == null)
        {
            GameObject go = new GameObject("__ClothExperiment");
            runner = go.AddComponent<ClothDiagnostics>();
        }

        Cloth cloth = Object.FindFirstObjectByType<Cloth>();
        if (cloth == null)
        {
            Debug.LogError("[SevarogClothExperiment] 씬에서 Cloth 를 찾지 못했다.");
            return;
        }

        runner.cloth = cloth;
        runner.snapshotMode = snapshot;
        runner.watchMode = watch;
        LoadClips(runner, watch);

        // 관찰 모드는 재지 않으므로 대응이 필요 없다.
        if (!watch && !BuildCorrespondence(runner, cloth))
            return;
        Debug.Log("[SevarogClothExperiment] 실험 시작 — 끝나면 자동으로 play mode 를 나온다.");
        EditorApplication.isPlaying = true;
    }

    /// <summary>
    /// cloth 정점 ↔ 렌더 메시 정점 대응을 <b>edit mode 에서</b> 만들어 하네스에 넘긴다.
    ///
    /// <para><b>왜 런타임에서 만들지 않나.</b> 런타임 보정 자세(전 정점 <c>maxDistance=0</c> +
    /// 콜라이더 제거)에서 천이 순수 스킨과 일치할 것이라 가정했는데, <b>일치하지 않는다</b> —
    /// 시뮬레이션이 완전히 수렴해 멈춘 뒤에도(40프레임 동안 총 변위 0.15 mm) 스킨에서 평균
    /// 1.6 cm 떨어진 자리에 선다. 그 자세에서 대응을 만들면 어긋남을 흡수해 위상이 부서졌다
    /// (모서리 5,837 → 4,254, 고아 정점 25 → 576).</para>
    ///
    /// <para>edit mode 에서는 같은 계산이 <b>잔차 0.00000 m · 미대응 0</b> 으로 정확히 맞는다.
    /// Cloth 정점 순서는 메시가 정하므로 play mode 에서도 그대로 유효하다.</para>
    /// </summary>
    static bool BuildCorrespondence(ClothDiagnostics runner, Cloth cloth)
    {
        SkinnedMeshRenderer dress = cloth.GetComponent<SkinnedMeshRenderer>();
        if (dress == null || dress.rootBone == null)
        {
            Debug.LogError("[SevarogClothExperiment] dress 렌더러/rootBone 이 없다.");
            return false;
        }

        var baked = new Mesh();
        dress.BakeMesh(baked, true);
        Vector3[] mv = baked.vertices;
        Vector3[] cv = cloth.vertices;

        // cloth 정점은 rootBone 로컬, BakeMesh 결과는 렌더러 로컬이다.
        Matrix4x4 rel = dress.transform.worldToLocalMatrix * dress.rootBone.localToWorldMatrix;
        var cvL = new Vector3[cv.Length];
        for (int i = 0; i < cv.Length; i++) cvL[i] = rel.MultiplyPoint3x4(cv[i]);

        var clothToMesh = new int[cv.Length];
        double sum = 0; float worst = 0f;
        for (int i = 0; i < cv.Length; i++)
        {
            float best = float.MaxValue; int at = 0;
            for (int j = 0; j < mv.Length; j++)
            {
                float d = (mv[j] - cvL[i]).sqrMagnitude;
                if (d < best) { best = d; at = j; }
            }

            clothToMesh[i] = at;
            float r = Mathf.Sqrt(best);
            sum += r;
            if (r > worst) worst = r;
        }

        var meshToCloth = new int[mv.Length];
        float worstMesh = 0f;
        for (int j = 0; j < mv.Length; j++)
        {
            float best = float.MaxValue; int at = 0;
            for (int i = 0; i < cv.Length; i++)
            {
                float d = (cvL[i] - mv[j]).sqrMagnitude;
                if (d < best) { best = d; at = i; }
            }

            meshToCloth[j] = at;
            float r = Mathf.Sqrt(best);
            if (r > worstMesh) worstMesh = r;
        }

        Object.DestroyImmediate(baked);

        float mean = (float)(sum / cv.Length);
        runner.clothToMesh = clothToMesh;
        runner.meshToCloth = meshToCloth;
        runner.correspondenceNote = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "corr(edit mode 사전계산): cloth={0} mesh={1} 잔차 평균={2:F5} 최대={3:F5} m " +
            "mesh→cloth 최대={4:F5} m",
            cv.Length, mv.Length, mean, worst, worstMesh);

        Debug.Log("[SevarogClothExperiment] " + runner.correspondenceNote);
        if (mean > 0.003f)
        {
            Debug.LogError("[SevarogClothExperiment] 대응 잔차가 크다 — 실험을 시작하지 않는다.");
            return false;
        }

        return true;
    }

    const string ClipDir = "Assets/Characters/Sevarog/Animations/Default";

    /// <summary><c>Sevarog@X.fbx</c> 에서 X 를 모아 정렬해 돌려준다.</summary>
    static string[] AllClipNames()
    {
        var names = new System.Collections.Generic.List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { ClipDir }))
        {
            string file = System.IO.Path.GetFileNameWithoutExtension(
                AssetDatabase.GUIDToAssetPath(guid));
            int at = file.IndexOf('@');
            if (at >= 0 && at + 1 < file.Length)
                names.Add(file.Substring(at + 1));
        }

        names.Sort();
        return names.ToArray();
    }

    /// <summary>
    /// 하네스가 쓸 클립을 FBX 서브에셋에서 꺼내 넣는다.
    ///
    /// <para>Animator controller 에는 상태가 3개뿐인데(Idle·Jog_Fwd·Swing1_Medium) 프로젝트에는
    /// 클립이 24개 있다. Sevarog 는 다리 없이 떠다니는 캐릭터라 하반신이 가장 크게 흔들리는
    /// 것은 회전·강타·피격이고, 그 3개로는 최악을 보지 못한다. 그래서 컨트롤러를 고치는 대신
    /// 클립을 직접 넘겨 <see cref="UnityEngine.Playables.PlayableGraph"/> 로 재생시킨다.</para>
    /// </summary>
    static void LoadClips(ClothDiagnostics runner, bool all)
    {
        // 측정은 고정된 7개로 한다(조건 간 비교가 성립해야 하므로). 관찰은 전부 싣는다.
        string[] names = all
            ? AllClipNames()
            : new[]
            {
                "Idle", "Jog_Fwd", "Walk_Left", "Turn_Rt_90",
                "Swing1_Medium", "Ultimate_Swing_120fps", "Knock_back",
            };

        var clips = new System.Collections.Generic.List<AnimationClip>();
        var used = new System.Collections.Generic.List<string>();
        var missing = new System.Collections.Generic.List<string>();

        foreach (string n in names)
        {
            string path = $"{ClipDir}/Sevarog@{n}.fbx";
            AnimationClip found = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                AnimationClip c = o as AnimationClip;
                // FBX 는 __preview__ 로 시작하는 내부 클립도 들고 있다. 그건 건너뛴다.
                if (c == null || c.name.StartsWith("__")) continue;
                found = c;
                break;
            }

            if (found == null) { missing.Add(n); continue; }

            clips.Add(found);
            used.Add(n);
        }

        runner.clips = clips.ToArray();
        runner.clipNames = used.ToArray();

        if (missing.Count > 0)
            Debug.LogWarning("[SevarogClothExperiment] 클립 없음: " + string.Join(", ", missing));
        Debug.Log($"[SevarogClothExperiment] 클립 {used.Count}개 로드: {string.Join(", ", used)}");
    }
}
