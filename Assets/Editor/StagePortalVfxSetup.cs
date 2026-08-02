using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 스테이지 출구 포탈(<c>Interactions/StagePortal</c>)의 겉모습을 만든다 —
/// <b>세로로 선 보라·파랑 소용돌이 원반</b>. 녹색 큐브 발판 placeholder 를 대체한다.
///
/// <para><b>코드로 굽는 이유</b>(<see cref="HitImpactVfxSetup"/> 와 같다) — 파티클
/// 설정을 인스펙터에서 손으로 만들면 그 값이 왜 그런지가 아무 데도 남지 않는다.
/// 여기 적어 두면 값과 근거가 같은 파일에 있고, 팀원이 조정한 뒤에도 재실행으로
/// 되돌릴 기준선이 생긴다(규칙 18 의 멱등 생성).</para>
///
/// <para><b>에셋 파일과 GUID 를 유지한 채 내용만 갈아끼운다.</b> 재실행마다 GUID 가
/// 바뀌면 씬에 남은 프리팹 인스턴스 참조가 끊긴다.</para>
///
/// <para><b>구조 — <c>Closed</c> / <c>Open</c> 두 갈래.</b> GAME_DESIGN §4-3 이
/// "배치된 적 전멸 = 클리어"로 정하므로 출구는 전멸 전에 발동하면 안 되고, 그 상태가
/// 눈에 보여야 한다. <c>Closed</c>(바닥 룬 원)는 늘 켜져 출구 위치를 알려 주고,
/// <c>Open</c>(소용돌이 전체)은 <see cref="TempStageTrigger.Unlock"/> 이 켠다 —
/// 그쪽 <c>unlockedVisual</c> 배선을 그대로 쓰므로 런타임 코드는 건드리지 않는다.</para>
/// </summary>
public static class StagePortalVfxSetup
{
    const string Root = "Assets/VFX/StagePortal";
    const string ShaderFolder = Root + "/Shaders";
    const string MaterialFolder = Root + "/Materials";
    const string TextureFolder = Root + "/Textures";

    const string PrefabPath = Root + "/StagePortal.prefab";

    const string VortexMaterialPath =
        MaterialFolder + "/M_StagePortal_Vortex.mat";
    const string RuneMaterialPath = MaterialFolder + "/M_StagePortal_Rune.mat";
    const string GroundMaterialPath =
        MaterialFolder + "/M_StagePortal_GroundGlow.mat";
    const string MistMaterialPath = MaterialFolder + "/M_StagePortal_Mist.mat";
    const string EmberMaterialPath = MaterialFolder + "/M_StagePortal_Ember.mat";

    const string EmberTexturePath = TextureFolder + "/T_StagePortal_Ember.png";

    /// <summary>
    /// 안개 결 텍스처. <b>새로 만들지 않고 전리품 오브의 것을 쓴다</b> — 부드러운
    /// 연기 결이라 용도가 같고, 이미 장부에 등재되어 규칙 16(fal <c>flux-2</c>
    /// Commercial use 배지) 확인이 끝난 에셋이다. 새로 뽑으면 반입·등재가 한 건 더
    /// 생긴다. 색은 머티리얼 tint 가 입히므로 원본이 파랑이어도 무관하다.
    /// </summary>
    const string WispTexturePath =
        "Assets/VFX/LootOrb/Textures/T_LootOrb_Wisp.png";

    /// <summary>소용돌이 본체. 중심만 검고 나머지가 전부 채워진 원반이다.</summary>
    const string VortexShaderName = "NAN2026/VFX/StagePortalVortex";

    /// <summary>
    /// 바닥 룬 원·지면 글로우 전용. 본체가 소용돌이로 바뀐 뒤에도 <b>이 둘은 여전히
    /// 반경 기반 고리·원판</b>이라 그대로 쓴다.
    /// </summary>
    const string RingShaderName = "NAN2026/VFX/StagePortalRing";

    const string ParticleShaderName = "NAN2026/VFX/StagePortalParticle";

    // ---- 치수 ---------------------------------------------------------------
    //
    // 포탈은 <b>통과하는 문</b>이라 사람 크기가 기준이다. 플레이어가 약 1.8m 이므로
    // 원반이 그보다 넉넉해야 "지나갈 수 있는 것"으로 읽힌다.

    /// <summary>
    /// 원반 쿼드의 가로·세로(m). 레퍼런스는 거의 정원이지만 세로를 조금 남긴다 —
    /// 문으로서 서 있다는 인상이 여기서 나온다.
    /// </summary>
    static readonly Vector2 DiscSize = new(4.2f, 4.6f);

    /// <summary>
    /// 원반 중심 높이(m). 쿼드 세로의 <b>절반</b>이라 하단이 정확히 지면에 닿는다 —
    /// 띄우면 공중에 뜬 원반이 되고, 묻으면 아래쪽이 잘린다. 값을 따로 적지 않고
    /// 계산하는 이유는 크기만 바꾸고 이 값을 잊는 사고를 막기 위해서다.
    /// </summary>
    static float DiscCenterHeight => DiscSize.y * 0.5f;

    /// <summary>
    /// 가장자리 안개가 태어나는 반경(m). 원반 알파가 빠지기 시작하는 자리에 둬
    /// <b>셰이더가 끝나는 경계를 지운다</b> — 안개가 없으면 아무리 부드럽게
    /// 페이드해도 원형 윤곽이 남는다.
    ///
    /// <para><b>타원이 아니라 정원으로 뿌린다</b> — Shuriken 의 Circle shape 은
    /// 정원만 만들고, 타원으로 만들려면 비균등 스케일이 필요한데 그러면 파티클
    /// 크기까지 눌려 찌그러진다. 가로·세로 차이가 10% 뿐이라 안개에 묻힌다.</para>
    /// </summary>
    const float MistRadius = 1.55f;

    // ---- 색 -----------------------------------------------------------------
    //
    // 레퍼런스는 <b>보라가 지배하고 바깥에서 파랑으로 넘어간다.</b> 중심은 검정.
    //
    // premultiplied·가산 합성에서 파티클이 겹칠수록 채널이 더해져 흰색으로
    // 포화되므로(LootOrb 에서 파랑이 먹혀 되돌린 이력), 세 채널을 동시에 높이지
    // 않는다. 보라는 R·B 를 올리고 <b>G 를 눌러</b> 만든다 — G 까지 따라 올라가면
    // 겹치는 순간 흰 덩어리가 된다.

    static readonly Color VortexCore = new(0.010f, 0.006f, 0.030f, 1f);
    static readonly Color VortexMid = new(0.62f, 0.10f, 1.45f, 1f);
    static readonly Color VortexEdge = new(0.26f, 0.30f, 1.60f, 1f);
    static readonly Color VortexHalo = new(0.48f, 0.44f, 1.15f, 1f);

    static readonly Color MistTint = new(0.45f, 0.16f, 1.30f, 1f);
    static readonly Color EmberTint = new(0.85f, 0.60f, 1.90f, 1f);
    static readonly Color RuneColor = new(0.30f, 0.08f, 0.70f, 1f);
    static readonly Color GroundGlowColor = new(0.38f, 0.14f, 1.00f, 1f);
    static readonly Color PortalLightColor = new(0.55f, 0.35f, 1.00f);

    const int EmberTextureSize = 32;

    [MenuItem("NAN2026/VFX/스테이지 포탈 생성")]
    public static void Run()
    {
        try
        {
            EnemySetupShared.EnsureFolder(Root);
            EnemySetupShared.EnsureFolder(ShaderFolder);
            EnemySetupShared.EnsureFolder(MaterialFolder);
            EnemySetupShared.EnsureFolder(TextureFolder);

            Texture2D wisp = LoadWispTexture();
            Texture2D ember = CreateEmberTexture();

            Material vortex = CreateVortexMaterial();
            Material rune = CreateRuneMaterial();
            Material groundGlow = CreateGroundGlowMaterial();

            // 안개는 알파를 과하게 깎지 않는다. 한 번 bias 를 0.7 대로 뒀다가
            // 30% 만 남아 배경에 완전히 묻힌 적이 있다.
            Material mist = CreateParticleMaterial(
                MistMaterialPath, wisp, MistTint,
                lumaAlpha: 0.40f, additiveBias: 0.72f);
            Material embers = CreateParticleMaterial(
                EmberMaterialPath, ember, EmberTint,
                lumaAlpha: 0f, additiveBias: 0.45f);

            GameObject prefab =
                CreatePrefab(vortex, rune, groundGlow, mist, embers);

            AssetDatabase.SaveAssets();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);

            Debug.Log(
                "[StagePortalVfx] 셋업 완료.\n" +
                $"  프리팹: {PrefabPath}\n" +
                $"  원반:   {DiscSize.x:0.0} × {DiscSize.y:0.0}m " +
                $"(중심 높이 {DiscCenterHeight:0.0}m)");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[StagePortalVfx] 셋업 실패: {exception}");
            throw;
        }
    }

    // ---- 텍스처 -------------------------------------------------------------

    static Texture2D LoadWispTexture()
    {
        Texture2D wisp = AssetDatabase.LoadAssetAtPath<Texture2D>(WispTexturePath);
        if (wisp == null)
        {
            throw new System.IO.FileNotFoundException(
                $"안개 결 텍스처를 찾지 못했습니다: {WispTexturePath}. " +
                "LootOrb VFX 가 임포트되어 있는지 확인하세요.");
        }

        return wisp;
    }

    /// <summary>
    /// 잔불용 부드러운 점. <b>만들어 쓰므로 반입이 아니고 라이선스 등재 대상도
    /// 아니다</b>(규칙 1). 32×32 라 빌드 용량은 사실상 0 이다.
    ///
    /// <para>텍스처 없이 쓰면 파티클이 <b>흰 사각형</b>으로 그려지고, 가산 합성에서
    /// 사각형이 겹치면 알갱이가 아니라 흰 덩어리가 된다.</para>
    /// </summary>
    static Texture2D CreateEmberTexture()
    {
        Texture2D texture =
            new(EmberTextureSize, EmberTextureSize, TextureFormat.RGBA32, false)
            {
                name = "T_StagePortal_Ember",
            };

        float center = (EmberTextureSize - 1) * 0.5f;
        for (int y = 0; y < EmberTextureSize; y++)
        {
            for (int x = 0; x < EmberTextureSize; x++)
            {
                float distance =
                    Mathf.Sqrt((x - center) * (x - center) +
                               (y - center) * (y - center)) / center;

                // 가운데를 넓게 밝히고 바깥을 빠르게 떨어뜨린다. 선형이면 심지가
                // 없어 흐릿한 원반처럼 보인다.
                float alpha = Mathf.Clamp01(1f - distance);
                alpha *= alpha;

                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        texture.Apply();
        System.IO.File.WriteAllBytes(EmberTexturePath, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(EmberTexturePath, ImportAssetOptions.ForceUpdate);

        if (AssetImporter.GetAtPath(EmberTexturePath) is TextureImporter importer)
        {
            importer.textureType = TextureImporterType.Default;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = EmberTextureSize;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(EmberTexturePath);
    }

    // ---- 머티리얼 -----------------------------------------------------------

    static Material EnsureMaterial(string path, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                $"{shaderName} 셰이더를 찾지 못했습니다. " +
                $"{ShaderFolder} 의 .shader 가 컴파일됐는지 확인하세요.");
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        else
        {
            material.shader = shader;
        }

        return material;
    }

    /// <summary>열린 포탈의 본체 — 보라·파랑 소용돌이 원반.</summary>
    static Material CreateVortexMaterial()
    {
        Material material = EnsureMaterial(VortexMaterialPath, VortexShaderName);

        material.SetColor("_CoreColor", VortexCore);
        material.SetColor("_MidColor", VortexMid);
        material.SetColor("_EdgeColor", VortexEdge);
        material.SetColor("_HaloColor", VortexHalo);

        // 검은 코어는 <b>작아야 한다</b>. 넓게 잡았더니 원반 절반이 검은 원이 되어
        // 소용돌이가 들어설 자리가 없었다(1차 소용돌이 렌더). 레퍼런스의 검정은
        // 빨려 드는 중심점이지 구멍이 아니다.
        material.SetFloat("_CoreRadius", 0.09f);
        material.SetFloat("_MidRadius", 0.32f);
        // 파랑을 일찍 시작해 바깥 절반을 넘긴다 — 보라 일색이면 레퍼런스의
        // 보라→파랑 전환이 사라진다.
        material.SetFloat("_EdgeRadius", 0.62f);

        // 이르게 페이드를 시작해야 가장자리가 넓고 부드럽게 사라진다 —
        // 레퍼런스에는 원의 윤곽선이 아예 없다.
        material.SetFloat("_FadeStart", 0.50f);

        material.SetFloat("_SpiralTightness", 4.2f);
        material.SetFloat("_SwirlSpeed", 0.28f);
        // 결을 촘촘하게. 덩어리가 크면 나선이 아니라 얼룩으로 읽힌다.
        material.SetFloat("_NoiseScale", 5.5f);
        material.SetFloat("_NoiseStrength", 0.88f);
        material.SetFloat("_CoreAlpha", 1f);
        material.SetFloat("_BodyAlpha", 0.55f);
        material.SetFloat("_Opacity", 1f);

        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// 닫힌 포탈의 바닥 룬 원. <b>구멍을 그리지 않는다</b>(<c>_ApertureFill = 0</c>) —
    /// 아직 뚫리지 않았다는 것이 이 상태의 의미다. 어둡고 낮게 깔려 "여기가 출구지만
    /// 아직 아니다"만 전한다.
    /// </summary>
    static Material CreateRuneMaterial()
    {
        Material material = EnsureMaterial(RuneMaterialPath, RingShaderName);

        material.SetColor("_ApertureColor", Color.black);
        material.SetColor("_RimColor", RuneColor);
        material.SetColor("_GlowColor", RuneColor * 0.25f);
        material.SetFloat("_InnerRadius", 0.62f);
        material.SetFloat("_RimWidth", 0.030f);
        material.SetFloat("_ApertureSoftness", 0.04f);
        material.SetFloat("_OuterFade", 0.10f);
        material.SetFloat("_ApertureFill", 0f);
        material.SetFloat("_SwirlSpeed", 0.06f);
        material.SetFloat("_SwirlTwist", 1.0f);
        material.SetFloat("_NoiseScale", 6.0f);
        material.SetFloat("_NoiseStrength", 0.35f);
        material.SetFloat("_PulseSpeed", 0.22f);
        material.SetFloat("_PulseAmount", 0.10f);
        material.SetFloat("_Opacity", 0.85f);
        material.SetFloat("_EdgeCutStart", 0.90f);

        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// 원반 하단이 지면과 만나는 자리의 번짐. <c>_InnerRadius = 0</c> 이라 테두리
    /// 가우시안이 중심에서 최대가 되어 <b>채워진 방사 글로우</b>가 된다 — 같은
    /// 셰이더의 다른 얼굴이다.
    /// </summary>
    static Material CreateGroundGlowMaterial()
    {
        Material material = EnsureMaterial(GroundMaterialPath, RingShaderName);

        material.SetColor("_ApertureColor", Color.black);
        material.SetColor("_RimColor", GroundGlowColor * 0.55f);
        material.SetColor("_GlowColor", GroundGlowColor * 0.20f);
        material.SetFloat("_InnerRadius", 0f);
        material.SetFloat("_RimWidth", 0.42f);
        // 안쪽 반경이 0 이므로 페더 폭을 최소로 둔다 — 넓으면 글로우의 안쪽 컷이
        // 중심까지 먹어 채워진 원이 아니라 도넛이 된다.
        material.SetFloat("_ApertureSoftness", 0.02f);
        material.SetFloat("_OuterFade", 0.55f);
        material.SetFloat("_ApertureFill", 0f);
        material.SetFloat("_SwirlSpeed", 0.10f);
        material.SetFloat("_SwirlTwist", 0.8f);
        material.SetFloat("_NoiseScale", 3.0f);
        material.SetFloat("_NoiseStrength", 0.45f);
        material.SetFloat("_PulseSpeed", 0.55f);
        material.SetFloat("_PulseAmount", 0.20f);
        material.SetFloat("_Opacity", 0.9f);
        material.SetFloat("_EdgeCutStart", 0.72f);

        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateParticleMaterial(
        string path,
        Texture2D texture,
        Color tint,
        float lumaAlpha,
        float additiveBias)
    {
        Material material = EnsureMaterial(path, ParticleShaderName);

        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_Opacity", 1f);
        material.SetFloat("_LumaAlpha", lumaAlpha);
        material.SetFloat("_AdditiveBias", additiveBias);

        EditorUtility.SetDirty(material);
        return material;
    }

    // ---- 프리팹 -------------------------------------------------------------

    static GameObject CreatePrefab(
        Material vortex,
        Material rune,
        Material groundGlow,
        Material mist,
        Material embers)
    {
        GameObject root = new("StagePortal");
        try
        {
            // ① 늘 보이는 쪽 — 출구가 어디인지는 처음부터 알아야 동선을 정할 수
            //    있다(GAME_DESIGN §4-3 "어느 무리와 언제 싸울지를 플레이어가 정한다").
            GameObject closed = CreateChild(root.transform, "Closed");
            CreateQuad(
                closed.transform, "RuneRing", rune,
                localPosition: new Vector3(0f, 0.02f, 0f),
                localEuler: new Vector3(90f, 0f, 0f),
                size: new Vector2(4.2f, 4.2f),
                sortingOrder: 90);

            // ② 전멸 후에만 켜지는 쪽. TempStageTrigger 의 unlockedVisual 이 된다.
            GameObject open = CreateChild(root.transform, "Open");

            CreateQuad(
                open.transform, "Vortex", vortex,
                localPosition: new Vector3(0f, DiscCenterHeight, 0f),
                localEuler: Vector3.zero,
                size: DiscSize,
                sortingOrder: 100);

            CreateQuad(
                open.transform, "GroundGlow", groundGlow,
                localPosition: new Vector3(0f, 0.04f, 0f),
                localEuler: new Vector3(90f, 0f, 0f),
                size: new Vector2(5.0f, 5.0f),
                sortingOrder: 95);

            ParticleSystem mistParticles =
                CreateParticles(open.transform, "Mist", mist, sortingOrder: 105);
            mistParticles.transform.localPosition =
                new Vector3(0f, DiscCenterHeight, 0f);
            ConfigureMist(mistParticles);

            ParticleSystem emberParticles =
                CreateParticles(open.transform, "Embers", embers, sortingOrder: 108);
            emberParticles.transform.localPosition =
                new Vector3(0f, 0.35f, 0f);
            ConfigureEmbers(emberParticles);

            ConfigureLight(CreateChild(open.transform, "PortalLight"));

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            if (prefab == null)
                throw new InvalidOperationException($"{PrefabPath} 저장 실패.");

            return prefab;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    static GameObject CreateChild(Transform parent, string name)
    {
        GameObject child = new(name);
        child.transform.SetParent(parent, false);
        return child;
    }

    /// <summary>
    /// 셰이더가 모양을 만들므로 <b>메시는 전부 기본 쿼드 한 종류</b>다 — 소용돌이·
    /// 룬 원·바닥 글로우가 같은 쿼드에 다른 머티리얼을 입은 것이다. 원반 메시를 따로
    /// 만들면 반경·두께를 바꿀 때마다 메시를 다시 구워야 한다.
    /// </summary>
    static void CreateQuad(
        Transform parent,
        string name,
        Material material,
        Vector3 localPosition,
        Vector3 localEuler,
        Vector2 size,
        int sortingOrder)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        quad.transform.SetParent(parent, false);
        quad.transform.localPosition = localPosition;
        quad.transform.localEulerAngles = localEuler;
        quad.transform.localScale = new Vector3(size.x, size.y, 1f);

        // 콜라이더는 반드시 뗀다 — 밟는 판정은 포탈 루트의 트리거가 하고, NavMesh 는
        // 콜라이더 기준으로 구워지므로 여기 남으면 <b>적이 포탈을 장애물로 돌아간다.</b>
        UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());

        MeshRenderer renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = sortingOrder;
    }

    static ParticleSystem CreateParticles(
        Transform parent, string name, Material material, int sortingOrder)
    {
        GameObject child = CreateChild(parent, name);

        ParticleSystem particles = child.AddComponent<ParticleSystem>();

        ParticleSystemRenderer renderer =
            child.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingOrder = sortingOrder;

        return particles;
    }

    /// <summary>
    /// 두 파티클이 공유하는 기본 꼴 — 포탈은 <b>계속 돌므로</b> 루프다
    /// (타격 이펙트의 일회성 버스트와 정반대).
    ///
    /// <para><b><c>simulationSpace = Local</c> 이 이 작업의 핵심이다.</b> World 로
    /// 두면 파티클이 부모의 회전을 따라가지 않아, 포탈 방향(<c>PortalYaw</c>)을
    /// 돌렸을 때 <b>원반만 돌고 안개는 제자리에 남는다.</b> 궤도 속도
    /// (<c>orbitalZ</c>)도 로컬 축을 기준으로 하므로 Local 이라야 원반 평면을 따라
    /// 돈다. yaw 90° 렌더로 확인한 사항이다.</para>
    /// </summary>
    static void ConfigureLoopBase(
        ParticleSystem particles, int maxParticles, float rate)
    {
        // ⚠ 갓 붙인 ParticleSystem 은 에디터에서 이미 재생 중이라 duration 설정이
        // 거부된다("Setting the duration while system is still playing").
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.duration = 4f;
        main.loop = true;
        main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = maxParticles;
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = true;
        emission.rateOverTime = rate;

        ParticleSystem.CollisionModule collision = particles.collision;
        collision.enabled = false;
        ParticleSystem.TrailModule trails = particles.trails;
        trails.enabled = false;
        ParticleSystem.LightsModule lights = particles.lights;
        lights.enabled = false;
    }

    /// <summary>
    /// 원반 가장자리의 안개. <b>모양을 만드는 것이 아니라 경계를 지우는 것</b>이
    /// 역할이다 — 소용돌이는 셰이더가 그리고, 파티클은 그 셰이더가 끝나는 자리에
    /// 겹쳐 원형 윤곽을 흐린다. 그래서 크고 느리고 흐릿하며, 수가 적다.
    ///
    /// <para><b>Stretched billboard 를 쓰지 않는다.</b> 한 번 시도했다가 되돌렸다 —
    /// 늘어나는 방향은 속도 방향인데 여기서 지배적인 속도 성분은 접선이 아니라
    /// <b>반경 방향</b>이라, 부드러운 안개가 아니라 중심으로 뻗는 <b>방사
    /// 스파이크</b>가 나왔다.</para>
    /// </summary>
    static void ConfigureMist(ParticleSystem particles)
    {
        // <b>적게 뿌린다.</b> 처음에 두 배로 뿌렸더니 안개가 셰이더 소용돌이를
        // 통째로 덮어 나선이 보이지 않았다 — 주연은 셰이더고 이쪽은 경계를 지우는
        // 조연이다.
        ConfigureLoopBase(particles, maxParticles: 30, rate: 14f);

        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.20f, 2.20f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.16f);

        // 크게 잡는다 — 작은 파티클을 많이 뿌리면 안개가 아니라 알갱이가 보인다.
        main.startSize = new ParticleSystem.MinMaxCurve(0.90f, 1.70f);
        main.startRotation =
            new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = MistRadius;
        shape.radiusThickness = 0.70f;
        shape.arc = 360f;
        shape.arcMode = ParticleSystemShapeMultiModeValue.Random;
        shape.alignToDirection = false;

        // 소용돌이와 <b>같은 방향으로</b> 천천히 돈다. 반대로 돌면 셰이더의 나선과
        // 어긋나 두 개의 다른 효과가 겹친 것처럼 보인다.
        //
        // ⚠ <b>세 축을 모두 같은 모드로 설정해야 한다.</b> 한 축만
        // <c>MinMaxCurve(min, max)</c>(TwoConstants)로 주고 나머지를 기본값
        // (Constant)으로 두면 Unity 가 <i>"Particle Velocity curves must all be in
        // the same mode"</i> 로 거부한다. 쓰지 않는 축도 <c>(0, 0)</c> 을 명시한다.
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;

        velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.05f, 0.30f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        velocity.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalZ = new ParticleSystem.MinMaxCurve(0.30f, 0.65f);

        // 알파를 0 에서 시작해 페이드 인 한다 — 방출 지점에서 <b>톡 튀어나오는
        // 것</b>이 보이면 안개가 아니라 파티클로 읽힌다.
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.72f, 0.45f, 1.00f), 0.00f),
                new GradientColorKey(new Color(0.45f, 0.22f, 1.00f), 0.50f),
                new GradientColorKey(new Color(0.24f, 0.26f, 0.95f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(0.85f, 0.25f),
                new GradientAlphaKey(0.55f, 0.65f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.50f, 1f),
                new Keyframe(1f, 0.70f)));

        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(
            -35f * Mathf.Deg2Rad, 35f * Mathf.Deg2Rad);
    }

    /// <summary>
    /// 위로 떠오르는 잔불. 레퍼런스에는 없지만 <b>게임에서 포탈을 찾는 데 쓴다</b> —
    /// 쿼터뷰 17.5m 에서 프롭에 가려도 위로 새는 알갱이가 위치를 알려 준다.
    /// <b>수가 적어야 한다</b> — 알갱이는 개수가 아니라 대비로 읽히고, WebGL
    /// 예산에서 상시 재생되는 파티클은 비싸다.
    /// </summary>
    static void ConfigureEmbers(ParticleSystem particles)
    {
        ConfigureLoopBase(particles, maxParticles: 40, rate: 13f);

        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.20f, 2.40f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.17f);
        main.startColor = Color.white;

        // 원반 안쪽 <b>볼륨</b>에서 뿌린다(radiusThickness = 1). 표면에만 뿌리면
        // 고리 모양으로 줄지어 올라가 인공적으로 보인다.
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 1.35f;
        shape.radiusThickness = 1f;
        shape.arc = 360f;
        shape.arcMode = ParticleSystemShapeMultiModeValue.Random;

        // 세 축을 같은 모드로 — 위 ConfigureMist 의 경고 참조.
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;

        velocity.x = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.55f, 1.45f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        velocity.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);

        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.88f, 0.70f, 1.00f), 0.00f),
                new GradientColorKey(new Color(0.55f, 0.30f, 1.00f), 1.00f),
            },
            new[]
            {
                new GradientAlphaKey(0.00f, 0.00f),
                new GradientAlphaKey(1.00f, 0.15f),
                new GradientAlphaKey(0.00f, 1.00f),
            });

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    /// <summary>
    /// 포탈 빛. <b>가림을 오히려 신호로 바꾼다</b> — 프롭 뒤에 가려도 주변 지형이
    /// 보라로 물들어 "저기 뭔가 있다"가 읽힌다(LootOrb 에서 확인한 효과).
    /// 그림자는 끈다 — 상시 켜진 그림자 라이트는 WebGL 예산에서 낼 값이 아니다.
    /// </summary>
    static void ConfigureLight(GameObject target)
    {
        target.transform.localPosition = new Vector3(0f, 1.6f, 0f);

        Light light = target.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = PortalLightColor;
        light.intensity = 5.0f;
        light.range = 10f;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForceVertex;

        target.AddComponent<UniversalAdditionalLightData>();
    }
}
