using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 봉쇄 연출을 <b>배치 모드에서</b> 눈으로 확인하기 위한 도구. 에디터를 띄우지 않고
/// 씬을 열어 봉쇄 전/후를 같은 카메라로 찍는다.
///
/// <para><b>씬을 저장하지 않는다.</b> 봉쇄 상태는 흉내만 내고 찍은 뒤 되돌린다.</para>
/// </summary>
public static class BossHallLockdownPreview
{
    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string StageRoot = "Stage Areas/Stage_03";

    static string OutputFolder =>
        System.Environment.GetEnvironmentVariable("NAN2026_PREVIEW_DIR")
        ?? Path.Combine(Path.GetTempPath(), "nan2026-preview");

    public static void Run()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        Directory.CreateDirectory(OutputFolder);

        GameObject area = GameObject.Find(StageRoot);
        GameObject seal = GameObject.Find(StageRoot + "/Interactions/BossSeal");
        GameObject bossGround = GameObject.Find(StageRoot + "/Ground_BossHall");
        GameObject fullGround = GameObject.Find(StageRoot + "/Ground");
        Transform slab = seal != null ? seal.transform.Find("Slab") : null;
        Transform visual = slab != null ? slab.Find("Visual") : null;
        // 검은 판은 방이 서쪽으로 옮겨 가며 없어졌다(EnsureBossSeal) — 없으면 null.
        Transform shadeTransform = seal != null ? seal.transform.Find("Shade") : null;
        MeshRenderer shade = shadeTransform != null
            ? shadeTransform.GetComponent<MeshRenderer>() : null;

        Debug.Log(
            "NAN2026_BOSSHALL_STATE: " +
            $"seal={seal != null} slabVisual={visual != null} " +
            $"bossGround={bossGround != null} " +
            $"bossGroundVerts={(bossGround != null ? bossGround.GetComponent<MeshFilter>().sharedMesh.vertexCount : -1)} " +
            $"fullGroundVerts={(fullGround != null ? fullGround.GetComponent<MeshFilter>().sharedMesh.vertexCount : -1)}");

        Vector3 origin = area.transform.position;
        Vector2 center = BattleStageLayouts.BossHallCenter;
        float radius = BattleStageLayouts.BossHallRadius;

        Shoot(area, origin, "pre");

        // ---- 봉쇄 흉내 ----
        Vector3 slabDown = slab.localPosition;
        slab.localPosition = slabDown + Vector3.up * 4.4f;
        if (shade != null)
            shade.enabled = true;
        if (fullGround != null) fullGround.GetComponent<MeshRenderer>().enabled = false;
        if (bossGround != null) bossGround.GetComponent<MeshRenderer>().enabled = true;

        List<Renderer> offRenderers = new();
        List<Light> offLights = new();
        List<KeyValuePair<Light, Color>> tinted = new();
        List<KeyValuePair<Light, float>> boosted = new();
        List<KeyValuePair<ParticleSystem, Color>> flames = new();
        Color soul = new(0.80f, 1.00f, 0.15f, 1f);
        const float soulBoost = 1.6f;   // BossHallLockdown.soulIntensityBoost 와 같은 값

        foreach (Transform child in area.GetComponentsInChildren<Transform>(true))
        {
            if (!child.name.StartsWith("Soul_"))
                continue;
            foreach (Light light in child.GetComponentsInChildren<Light>(true))
            {
                tinted.Add(new KeyValuePair<Light, Color>(light, light.color));
                boosted.Add(new KeyValuePair<Light, float>(light, light.intensity));
                light.color = soul;
                light.intensity *= soulBoost;
            }
            foreach (ParticleSystem flame in child.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = flame.main;
                flames.Add(new KeyValuePair<ParticleSystem, Color>(flame, main.startColor.color));
                main.startColor = soul;
            }
        }

        // 방 <b>안</b>의 주황 불은 꺼진다 — 런타임의 <c>BossHallLockdown.CacheDoused</c> 와
        // 같은 규칙이다: 프롭 컨테이너 안, 방 안, <c>Soul_</c> 아님. 포탈은 컨테이너가
        // 달라(<c>Interactions</c>) 여기 걸리지 않는다 — 꺼지면 출구가 사라진다.
        //
        // 런타임은 돌문 바깥면(<c>doorOuterX</c>)으로 한 번 더 자르지만 여기는 원만 본다.
        // 그 차이에 걸리는 것은 문턱 등불뿐이고, 그쪽은 런타임에서 "방 밖"으로 꺼지므로
        // <b>화면에 남는 그림은 같다</b> — 아래 로그의 doused 수만 달라진다.
        List<Light> dousedLights = new();
        List<Renderer> dousedFlames = new();
        Transform dressing = area.transform.Find("Dressing");
        if (dressing != null)
        {
            foreach (Transform prop in dressing)
            {
                if (prop.name.StartsWith("Soul_"))
                    continue;

                Vector3 propLocal = prop.position - origin;
                if (new Vector2(propLocal.x - center.x, propLocal.z - center.y).magnitude
                    > radius + 1.5f)
                    continue;

                foreach (Light light in prop.GetComponentsInChildren<Light>(true))
                {
                    if (!light.enabled)
                        continue;
                    light.enabled = false;
                    dousedLights.Add(light);
                }
                foreach (ParticleSystemRenderer flame in
                         prop.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (!flame.enabled)
                        continue;
                    flame.enabled = false;
                    dousedFlames.Add(flame);
                }
            }
        }

        foreach (Renderer renderer in area.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || renderer == shade)
                continue;
            if (bossGround != null && renderer.gameObject == bossGround)
                continue;
            Vector3 local = renderer.bounds.center - origin;
            if (new Vector2(local.x - center.x, local.z - center.y).magnitude > radius + 1.5f)
            {
                renderer.enabled = false;
                offRenderers.Add(renderer);
            }
        }

        foreach (Light light in area.GetComponentsInChildren<Light>(true))
        {
            if (!light.enabled)
                continue;
            Vector3 local = light.transform.position - origin;
            if (new Vector2(local.x - center.x, local.z - center.y).magnitude > radius + 1.5f)
            {
                light.enabled = false;
                offLights.Add(light);
            }
        }

        Debug.Log($"NAN2026_BOSSHALL_LOCK: soulLights={tinted.Count} flames={flames.Count} " +
                  $"dousedLights={dousedLights.Count} dousedFlames={dousedFlames.Count} " +
                  $"hiddenRenderers={offRenderers.Count} hiddenLights={offLights.Count}");

        Shoot(area, origin, "post");

        // ---- 되돌리기 ----
        slab.localPosition = slabDown;
        if (shade != null)
            shade.enabled = false;
        if (fullGround != null) fullGround.GetComponent<MeshRenderer>().enabled = true;
        if (bossGround != null) bossGround.GetComponent<MeshRenderer>().enabled = false;
        foreach (KeyValuePair<Light, Color> pair in tinted) pair.Key.color = pair.Value;
        foreach (KeyValuePair<Light, float> pair in boosted) pair.Key.intensity = pair.Value;
        foreach (KeyValuePair<ParticleSystem, Color> pair in flames)
        {
            ParticleSystem.MainModule main = pair.Key.main;
            main.startColor = pair.Value;
        }
        foreach (Light light in dousedLights) light.enabled = true;
        foreach (Renderer flame in dousedFlames) flame.enabled = true;
        foreach (Renderer renderer in offRenderers) renderer.enabled = true;
        foreach (Light light in offLights) light.enabled = true;

        Debug.Log("NAN2026_BOSSHALL_PREVIEW: PASS - " + OutputFolder);
    }

    /// <summary>
    /// NavMesh 를 다시 굽고 원형 방의 통행을 확인한다. 배치 모드 전용 — 에디터를 띄우지 않는다.
    /// </summary>
    public static void Verify()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        typeof(BattleStageGreyboxSetup)
            .GetMethod("BakeNavMesh",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Invoke(null, null);
        EditorSceneManager.SaveScene(scene);

        GameObject area = GameObject.Find(StageRoot);
        Vector3 origin = area.transform.position;
        Vector2 center = BattleStageLayouts.BossHallCenter;

        int walkable = 0;
        List<string> blocked = new();
        for (float ring = 0f; ring <= 9f; ring += 3f)
        {
            for (float degrees = 0f; degrees < 360f; degrees += 45f)
            {
                Vector2 point = center + new Vector2(
                    Mathf.Cos(degrees * Mathf.Deg2Rad),
                    Mathf.Sin(degrees * Mathf.Deg2Rad)) * ring;

                bool hit = UnityEngine.AI.NavMesh.SamplePosition(
                    origin + new Vector3(point.x, 0.5f, point.y),
                    out _, 1.2f, UnityEngine.AI.NavMesh.AllAreas);

                if (hit) walkable++;
                else blocked.Add($"r{ring}/{degrees}");
                if (ring == 0f) break;
            }
        }

        // 통로 시작점은 문 중심에서 방 반대쪽(예배당 쪽) 1.3m — 좌표를 적으면 낡는다.
        Vector2 doorCenter = BattleStageLayouts.BossHallDoorCenter;
        Vector2 corridorSpot = doorCenter + (doorCenter - center).normalized * 1.3f;
        UnityEngine.AI.NavMeshPath toCenter = new();
        bool corridorLinked = UnityEngine.AI.NavMesh.CalculatePath(
            origin + new Vector3(corridorSpot.x, 0.2f, corridorSpot.y),
            origin + new Vector3(center.x, 0.2f, center.y),
            UnityEngine.AI.NavMesh.AllAreas, toCenter);

        // 포탈 자리는 데이터에서 온다 — 좌표를 여기 또 적으면 문을 옮길 때 낡는다.
        Vector3 portalSpot = BattleStageLayouts.Get(3).Portal;
        UnityEngine.AI.NavMeshPath toPortal = new();
        bool portalLinked = UnityEngine.AI.NavMesh.CalculatePath(
            origin + new Vector3(center.x, 0.2f, center.y),
            origin + new Vector3(portalSpot.x, 0.2f, portalSpot.z),
            UnityEngine.AI.NavMesh.AllAreas, toPortal);

        Debug.Log(
            $"NAN2026_BOSSHALL_VERIFY: walkable={walkable}/25 blocked=[{string.Join(",", blocked)}] " +
            $"corridorToCenter={(corridorLinked ? toCenter.status.ToString() : "none")} " +
            $"centerToPortal={(portalLinked ? toPortal.status.ToString() : "none")}");

        BattleStageSceneDiff.DiffFromBatchMode();
    }

    /// <summary>스팟은 전부 데이터에서 온다 — 좌표를 여기 또 적으면 방을 옮길 때 낡는다.</summary>
    static Vector3[] Spots
    {
        get
        {
            Vector2 center = BattleStageLayouts.BossHallCenter;
            Vector3 mid = new(center.x, 0f, center.y);
            Vector2 doorCenter = BattleStageLayouts.BossHallDoorCenter;
            Vector3 door = new(doorCenter.x, 0f, doorCenter.y);
            Vector3 portal = BattleStageLayouts.Get(3).Portal;
            Vector3 flatPortal = new(portal.x, 0f, portal.z);

            return new[]
            {
                mid,                                                // 아레나 한복판
                door + (mid - door).normalized * 6.7f,              // 문 안쪽
                flatPortal + (mid - flatPortal).normalized * 5f,    // 마지막 성문 앞
            };
        }
    }

    static readonly string[] SpotNames = { "center", "door", "gate" };

    static void Shoot(GameObject area, Vector3 origin, string tag)
    {
        Camera source = GameObject.Find("Main Camera").GetComponent<Camera>();

        GameObject heroObject = new("__PreviewHeroLight");
        Light hero = heroObject.AddComponent<Light>();
        hero.type = LightType.Point;
        hero.color = new Color(0.68f, 0.76f, 0.95f);
        hero.intensity = 15f;
        hero.range = 18f;
        hero.shadows = LightShadows.None;
        hero.lightmapBakeType = LightmapBakeType.Realtime;
        hero.renderingLayerMask = -1;
        heroObject.AddComponent<UniversalAdditionalLightData>().renderingLayers = -1;

        GameObject cameraObject = new("__PreviewCamera");
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.CopyFrom(source);
        camera.targetTexture = null;
        camera.fieldOfView = BattleStageLayouts.CameraFieldOfView;

        RenderTexture target = new(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            antiAliasing = 2,
        };

        Vector3 eye = BattleStageLayouts.CameraEye;
        float lift = BattleStageLayouts.CameraFocusLift;

        Vector3[] spots = Spots;
        for (int i = 0; i < spots.Length; i++)
        {
            Vector3 spot = origin + spots[i];
            heroObject.transform.position = spot + new Vector3(0f, 2.32f, 0f);

            Vector3 focus = spot + Vector3.up * lift;
            cameraObject.transform.position = focus + eye;
            cameraObject.transform.LookAt(focus);

            camera.targetTexture = target;
            camera.Render();

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            Texture2D shot = new(1280, 720, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0f, 0f, 1280f, 720f), 0, 0);
            shot.Apply();
            RenderTexture.active = previous;

            File.WriteAllBytes(
                Path.Combine(OutputFolder, $"{tag}_{SpotNames[i]}.jpg"),
                shot.EncodeToJPG(85));
            Object.DestroyImmediate(shot);
        }

        camera.targetTexture = null;
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(cameraObject);
        Object.DestroyImmediate(heroObject);
    }
}
