using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 바닥에 놓인 체력 물약이 <b>멀리서도 보이게</b> 하는 붉은 글로우를 만든다.
///
/// <para><b>왜 필요한가</b> — 물약 메시만 놓으면 쿼터뷰 17.5m 에서 프롭에 묻혀 보이지
/// 않는다. 전리품 오브(<c>Assets/VFX/LootOrb</c>)는 파티클 3계층 + <c>intensity 2.2 /
/// range 4.5</c> 의 파란 빛으로 그 문제를 이미 풀었는데, 물약에는
/// <c>intensity 0.65 / range 2.4</c> 짜리 점광 하나뿐이었다. 세기 1/3.4, 반경 1/1.9 다.</para>
///
/// <para><b>블룸이 안 걸리던 것이 직접 원인이다.</b> 전투 씬 프로필은 threshold 0.95
/// (<see cref="BattleStageDressing"/>) — <b>HDR 1 초과인 것만</b> 번진다. 기존 물약은
/// 어느 채널도 1 을 넘지 않아 후처리 단계에서 아예 걸러졌다. 여기 색을 HDR 로 올리는
/// 이유가 이것이고, 임의로 "밝게" 한 것이 아니다.</para>
///
/// <para><b>코드로 굽는다</b>(<see cref="StagePortalVfxSetup"/> 와 같은 이유) — 파티클
/// 값을 인스펙터에서 만들면 왜 그 값인지가 아무 데도 남지 않는다. 여기 적으면 값과
/// 근거가 한 파일에 있고 재실행으로 되돌릴 기준선이 생긴다(규칙 18 의 멱등 생성).</para>
///
/// <para><b>새 셰이더·새 텍스처 반입을 하지 않는다.</b> 원판 셰이더와 파티클 셰이더는
/// 포탈 것이 이미 범용이고(반경 기반 원판 / premultiplied 스프라이트), 스프라이트는
/// 여기서 굽는 32×32 점 하나로 충분하다 — 만들어 쓰므로 라이선스 등재 대상이
/// 아니다(규칙 1).</para>
///
/// <para><b>"빛나는 것"은 파티클이 아니라 액체 메시다.</b> 병 속에 발광 파티클
/// (Core)을 넣는 안을 두 번 시도했다가 버렸다 — 액체 메시는 <c>불투명</c>
/// (queue 2000)이라, 액체 <b>안</b>에 둔 파티클은 depth test 에서 잘려
/// <b>화면에 아예 그려지지 않는다</b>(play mode 에서 6개가 재생 중인데 보이지
/// 않는 것을 확인했다). 액체 <b>위</b>로 올리면 이번엔 액체가 없는 병목이
/// 빛난다. 액체가 빛나 보이려면 액체 메시 자체가 발광해야 한다.</para>
///
/// <para><b>안개 계층도 뺐다.</b> 병을 감싸고 도는 붉은 안개(전리품 오브의 wisp
/// 텍스처 재사용)를 넣어 봤지만 바닥 번짐과 점광이 이미 그 자리를 채운 뒤라
/// 분간되지 않았다 — tint 를 1.15 → 1.9 로 올려도 마찬가지였다. 상시 재생
/// 파티클은 WebGL 예산에서 비싸므로 보이지 않는 계층은 지웠다.</para>
/// </summary>
public static class HealthPotionVfxSetup
{
    const string Root = "Assets/VFX/HealthPotion";
    const string MaterialFolder = Root + "/Materials";
    const string TextureFolder = Root + "/Textures";

    const string GroundMaterialPath =
        MaterialFolder + "/M_HealthPotion_GroundGlow.mat";
    const string EmberMaterialPath = MaterialFolder + "/M_HealthPotion_Ember.mat";

    /// <summary>
    /// 시도했다가 뺀 계층들의 머티리얼. 남아 있으면 지운다 — 위 클래스 주석 참조.
    /// </summary>
    static readonly string[] LegacyMaterialPaths =
    {
        MaterialFolder + "/M_HealthPotion_Halo.mat",
        MaterialFolder + "/M_HealthPotion_Core.mat",
    };

    const string EmberTexturePath = TextureFolder + "/T_HealthPotion_Ember.png";

    /// <summary>
    /// 물약 <b>액체</b>의 머티리얼. VFX 폴더 밖(모델 임포트 산출물)이지만 여기서
    /// 값을 대입한다 — "물약이 빛난다"를 만드는 값이 이 클래스와 그 머티리얼에
    /// <b>나뉘어 있으면</b> 한쪽만 고치는 사고가 난다. 발광 세기는 아래 참조.
    /// </summary>
    const string LiquidMaterialPath =
        "Assets/Props/HealthPotion/Materials/Default/M_HealthPotion_Liquid.mat";

    const string RingShaderName = "NAN2026/VFX/StagePortalRing";
    const string ParticleShaderName = "NAN2026/VFX/StagePortalParticle";

    /// <summary>글로우 계층 전체를 담는 컨테이너 이름. 물약 프리팹 루트의 직계 자식이다.</summary>
    public const string GlowObjectName = "Glow";

    // ---- 치수 ---------------------------------------------------------------
    //
    // 물약 메시는 높이 1m·원점 바닥 중앙으로 구워져 있다(HealthPotionSetup.VisualScale).
    // 아래 값은 전부 그 1m 를 기준으로 잡았다.

    /// <summary>
    /// 바닥 번짐 원판의 지름(m). 물약 자체(폭 ~0.4m)보다 <b>4배 넓다</b> — 신호는
    /// 물건 크기가 아니라 <b>바닥에 물든 면적</b>으로 읽힌다. 포탈의 5m 원판을 그대로
    /// 쓰면 물약이 출구인 줄 알게 되므로 그보다 확실히 작게 둔다.
    /// </summary>
    const float GroundGlowDiameter = 1.8f;

    /// <summary>
    /// 잔불이 태어나는 반경(m). 병목 언저리라 <b>병에서 피어오르는</b> 것으로
    /// 읽힌다. 넓히면 물약이 아니라 그 자리 바닥이 타는 것처럼 보인다.
    /// </summary>
    const float EmitterRadius = 0.26f;

    // ---- 액체 메시 실측 -----------------------------------------------------
    //
    // SM_HealthPotion_Liquid 의 로컬 바운드: y 0.030~0.440 (중심 0.235), 폭 0.619.
    // 병 전체는 y 0~1.0 이므로 <b>"병 중간"과 "액체 중심"은 다른 자리다.</b> 병 절반
    // 높이(0.45)는 이미 액체 위 빈 공간이고, 거기에 광원을 두면 액체가 아니라 병목이
    // 빛난다 — 이 작업에서 두 번 밟은 함정이다(아래 LightHeight 참조).
    // 메시를 다시 구우면 이 값들을 다시 재야 한다.

    // ---- 색 -----------------------------------------------------------------
    //
    // 기준은 액체 머티리얼의 emission (1.05, 0.045, 0.035) — 물약 안의 빛과 밖으로
    // 새는 빛이 같은 색이어야 "이 병이 빛난다"로 읽힌다.
    //
    // <b>R 만 올린다.</b> premultiplied·가산 합성에서 세 채널을 같이 올리면 파티클이
    // 겹치는 순간 흰 덩어리로 포화된다(StagePortalVfxSetup 에 기록된 LootOrb 실측).
    // 빨강은 R 하나로 밝기를 얻을 수 있어 이 함정을 자연히 피한다.

    /// <summary>바닥 번짐의 기준색. R 이 1 을 넘어야 블룸 threshold 0.95 를 통과한다.</summary>
    static readonly Color GroundGlowColor = new(1.30f, 0.10f, 0.08f, 1f);

    /// <summary>
    /// 잔불 tint. <b>G 를 조금 남겨 주황으로 민다</b> — 순수 빨강은 휘도가 낮아
    /// (Rec.709 에서 R 가중치가 0.2126) 작은 알갱이로 만들면 어둡게 가라앉는다.
    /// 불씨로 읽히는 편이 회복 아이템의 인상과도 맞는다.
    /// </summary>
    static readonly Color EmberTint = new(2.40f, 0.42f, 0.26f, 1f);

    /// <summary>
    /// 액체 메시 자체의 발광. <b>이 값 하나가 "액체가 빛난다"를 만든다</b> — 파티클로는
    /// 안 된다는 것이 클래스 주석의 depth test 문제다. 임포트 기본값
    /// <c>(1.05, 0.045, 0.035)</c> 은 Bloom threshold 0.95 를 R 하나로 겨우 넘어
    /// 병 안이 <b>붉은 색</b>일 뿐 <b>광원</b>으로 읽히지 않았다.
    ///
    /// <para><b>상한은 톤매핑이 정한다.</b> play mode 실측 — 9 에서는 완전히 타서
    /// 흰 덩어리가 되고, 4.5 에서도 채도가 날아가 베이지가 된다. 2.0 은 붉지만
    /// 발광으로 읽히지 않는다. <b>붉음과 발광감이 함께 서는 구간이 3.1 근처</b>다.
    /// 더 밝게 하고 싶으면 여기가 아니라 바닥 번짐·점광을 올려야 한다.</para>
    /// </summary>
    static readonly Color LiquidEmission = new(3.10f, 0.095f, 0.07f, 1f);

    static readonly Color PotionLightColor = new(1.00f, 0.14f, 0.10f);

    /// <summary>
    /// 점광 세기. 전리품 오브(2.2)와 <b>같은 급</b>으로 맞춘다 — 물약이 전리품보다
    /// 덜 중요한 픽업이 아니고, 오히려 저체력에서 찾는 물건이라 가시성이 더 급하다.
    /// 2.4 에서 조금 내린 것은 점광을 병 아래로 낮추면서 병 껍질에 닿는 각도가
    /// 달라져 금속 테가 과하게 튀었기 때문이다.
    /// </summary>
    const float LightIntensity = 1.9f;

    /// <summary>
    /// 점광 높이(m). <b>액체 하단(0.030) 바로 위</b>다. 왜 이렇게 낮은지는
    /// <see cref="ConfigureLight"/> 주석 참조 — 이 값이 "빈 공간이 빛나는" 현상을
    /// 만들었다 되돌린 자리다.
    /// </summary>
    const float LightHeight = 0.12f;

    /// <summary>
    /// 점광 반경(m). 전리품(4.5)보다 조금 좁다 — 물약은 스테이지당 1~2개가 <b>동선
    /// 위에</b> 놓이므로, 넓히면 주변 지형까지 붉게 물들어 저체력 비네트 연출과 섞인다.
    /// </summary>
    const float LightRange = 4.2f;

    const int EmberTextureSize = 32;

    [MenuItem("NAN2026/VFX/체력 물약 글로우 생성")]
    public static void Run()
    {
        try
        {
            EnsureAssets();

            // VFX 만 다시 굽고 끝내면 씬의 물약은 낡은 채로 남는다. 프리팹·씬 반영까지
            // 이어 돌려 "메뉴 한 번 = 눈에 보이는 결과"가 되게 한다.
            HealthPotionSetup.SyncFromMenu();

            Debug.Log(
                "[HealthPotionVfx] 셋업 완료.\n" +
                $"  머티리얼: {MaterialFolder}\n" +
                $"  바닥 번짐: 지름 {GroundGlowDiameter:0.0}m · " +
                $"점광 {LightIntensity:0.0} / {LightRange:0.0}m");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[HealthPotionVfx] 셋업 실패: {exception}");
            throw;
        }
    }

    /// <summary>
    /// 머티리얼·텍스처를 보장한다. <see cref="BuildGlow"/> 보다 먼저 한 번 돌아야
    /// 하며, 여러 번 돌아도 같은 에셋을 갱신할 뿐이다(GUID 유지 — 재실행마다 새로
    /// 만들면 프리팹에 남은 참조가 끊긴다).
    /// </summary>
    public static void EnsureAssets()
    {
        EnemySetupShared.EnsureFolder(Root);
        EnemySetupShared.EnsureFolder(MaterialFolder);
        EnemySetupShared.EnsureFolder(TextureFolder);

        CreateGroundGlowMaterial();

        Texture2D ember = CreateEmberTexture();
        CreateParticleMaterial(
            EmberMaterialPath, ember, EmberTint,
            lumaAlpha: 0f, additiveBias: 0.42f);

        // 뺀 계층들의 머티리얼을 치운다. 남겨 두면 다음 사람이 쓰이는 줄 알고
        // 값을 만지게 된다.
        foreach (string path in LegacyMaterialPaths)
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null)
                AssetDatabase.DeleteAsset(path);
        }

        ConfigureLiquidEmission();

        AssetDatabase.SaveAssets();
    }

    /// <summary>
    /// <paramref name="parent"/> 아래에 글로우 계층을 짓고 그 컨테이너를 돌려준다.
    ///
    /// <para><b>물약의 <c>Visual</c> 이 아니라 픽업 루트에 붙인다.</b>
    /// <see cref="HealthPotionPickup"/> 이 <c>Visual</c> 을 초당 42° 돌리고 ±8cm 로
    /// 위아래 흔들기 때문이다 — 그 아래 두면 <b>바닥 번짐 원판이 주기적으로 지면
    /// 아래로 파묻힌다.</b> 대신 획득 시 함께 꺼지도록 픽업이 이 컨테이너를 따로
    /// 참조한다(<c>HealthPotionPickup.glow</c>).</para>
    /// </summary>
    public static GameObject BuildGlow(Transform parent)
    {
        GameObject glow = new(GlowObjectName);
        glow.transform.SetParent(parent, false);

        CreateGroundQuad(glow.transform);

        ParticleSystem embers = CreateParticles(
            glow.transform, "Embers", LoadMaterial(EmberMaterialPath), sortingOrder: 104);
        embers.transform.localPosition = new Vector3(0f, 0.18f, 0f);
        ConfigureEmbers(embers);

        ConfigureLight(glow.transform);

        return glow;
    }

    /// <summary>
    /// 액체 메시를 발광체로 만든다. 값의 근거는 <see cref="LiquidEmission"/> 참조.
    ///
    /// <para><c>_EMISSION</c> 키워드를 명시적으로 켠다 — 색만 넣고 키워드가 꺼져
    /// 있으면 URP 셰이더가 발광 항을 <b>통째로 건너뛴다.</b> 임포트 시점에 켜져
    /// 있더라도 여기서 다시 켜 두는 편이 재임포트에 안전하다.</para>
    /// </summary>
    static void ConfigureLiquidEmission()
    {
        Material liquid = AssetDatabase.LoadAssetAtPath<Material>(LiquidMaterialPath);
        if (liquid == null)
        {
            throw new System.IO.FileNotFoundException(
                $"물약 액체 머티리얼을 찾지 못했습니다: {LiquidMaterialPath}. " +
                "SM_HealthPotion 이 임포트되어 있는지 확인하세요.");
        }

        liquid.SetColor("_EmissionColor", LiquidEmission);
        liquid.EnableKeyword("_EMISSION");
        liquid.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(liquid);
    }

    // ---- 텍스처 -------------------------------------------------------------

    /// <summary>
    /// 잔불용 부드러운 점. <b>만들어 쓰므로 반입이 아니고 라이선스 등재 대상도
    /// 아니다</b>(규칙 1). 32×32 라 빌드 용량은 사실상 0 이다.
    ///
    /// <para>텍스처 없이 쓰면 파티클이 <b>흰 사각형</b>으로 그려지고, 가산 합성에서
    /// 사각형이 겹치면 알갱이가 아니라 흰 덩어리가 된다.</para>
    /// </summary>
    static Texture2D CreateEmberTexture()
    {
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(EmberTexturePath) is Texture2D cached)
            return cached;

        Texture2D texture =
            new(EmberTextureSize, EmberTextureSize, TextureFormat.RGBA32, false)
            {
                name = "T_HealthPotion_Ember",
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

    static Material LoadMaterial(string path)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            throw new InvalidOperationException(
                $"{path} 가 없습니다. EnsureAssets 를 먼저 호출하세요.");
        }

        return material;
    }

    static Material EnsureMaterial(string path, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                $"{shaderName} 셰이더를 찾지 못했습니다. " +
                "Assets/VFX/StagePortal/Shaders 의 .shader 가 컴파일됐는지 확인하세요.");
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

    /// <summary>
    /// 바닥 번짐. <c>_InnerRadius = 0</c> 이라 테두리 가우시안이 중심에서 최대가 되어
    /// <b>채워진 방사 글로우</b>가 된다 — 포탈의 지면 글로우와 같은 얼굴이다.
    ///
    /// <para><b>맥동을 포탈보다 뚜렷하게 준다</b>(0.20 → 0.30). 포탈은 늘 거기 있는
    /// 지형지물이지만 물약은 <b>집어야 하는 것</b>이라, 숨 쉬듯 밝기가 오르내리는
    /// 편이 시선을 끈다. 정지한 붉은 원은 바닥 텍스처로 오인되기 쉽다.</para>
    /// </summary>
    static Material CreateGroundGlowMaterial()
    {
        Material material = EnsureMaterial(GroundMaterialPath, RingShaderName);

        material.SetColor("_ApertureColor", Color.black);
        material.SetColor("_RimColor", GroundGlowColor * 0.85f);
        material.SetColor("_GlowColor", GroundGlowColor * 0.30f);

        // 구멍을 그리지 않는다 — 물약 발밑은 뚫린 곳이 아니다.
        material.SetFloat("_ApertureFill", 0f);
        material.SetFloat("_InnerRadius", 0f);
        material.SetFloat("_RimWidth", 0.40f);
        // 안쪽 반경이 0 이므로 페더 폭을 최소로 둔다 — 넓으면 안쪽 컷이 중심까지
        // 먹어 채워진 원이 아니라 도넛이 된다.
        material.SetFloat("_ApertureSoftness", 0.02f);
        material.SetFloat("_OuterFade", 0.50f);
        material.SetFloat("_SwirlSpeed", 0.12f);
        material.SetFloat("_SwirlTwist", 0.7f);
        material.SetFloat("_NoiseScale", 3.5f);
        material.SetFloat("_NoiseStrength", 0.40f);
        material.SetFloat("_PulseSpeed", 0.90f);
        material.SetFloat("_PulseAmount", 0.30f);
        material.SetFloat("_Opacity", 0.85f);
        material.SetFloat("_EdgeCutStart", 0.70f);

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

    // ---- 계층 ---------------------------------------------------------------

    static void CreateGroundQuad(Transform parent)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "GroundGlow";
        quad.transform.SetParent(parent, false);

        // 3cm 띄운다. 0 이면 지면과 z-fighting 이 나고, 더 띄우면 쿼터뷰에서 원판이
        // 바닥에 붙어 있지 않고 떠 보인다.
        quad.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        quad.transform.localEulerAngles = new Vector3(90f, 0f, 0f);
        quad.transform.localScale =
            new Vector3(GroundGlowDiameter, GroundGlowDiameter, 1f);

        // 콜라이더는 반드시 뗀다 — NavMesh 는 콜라이더 기준으로 구워지므로 남으면
        // <b>적이 물약을 장애물로 돌아간다.</b>
        UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());

        MeshRenderer renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = LoadMaterial(GroundMaterialPath);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = 92;
    }

    static ParticleSystem CreateParticles(
        Transform parent, string name, Material material, int sortingOrder)
    {
        GameObject child = new(name);
        child.transform.SetParent(parent, false);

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
    /// 두 파티클이 공유하는 기본 꼴. 물약은 주워 갈 때까지 계속 있으므로 루프다.
    ///
    /// <para><b><c>simulationSpace = Local</c>.</b> 글로우 컨테이너는 픽업 루트에
    /// 붙어 있어 스스로 움직이지 않으므로 Local·World 가 겉보기로는 같다. Local 을
    /// 고르는 이유는 <b>물약이 씬마다 다른 자리에 인스턴스화</b>되기 때문이다 —
    /// World 로 두면 좌표 원점이 프리팹 배치에 따라 흔들려, 배치를 옮길 때마다
    /// 파티클 궤적을 다시 확인해야 한다.</para>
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
    /// 방출 원을 <b>눕힌다.</b> Shuriken 의 Circle 은 기본이 XY 평면(세로)이라, 포탈처럼
    /// 세로로 선 원반에는 맞지만 바닥에 놓인 물약에 그대로 쓰면 파티클이 <b>병 옆으로
    /// 부채처럼 퍼진다.</b> x −90° 로 돌려 XZ 평면(수평)에서 뿌린다.
    /// </summary>
    static void ConfigureFlatCircle(ParticleSystem particles, float radius, float thickness)
    {
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius;
        shape.radiusThickness = thickness;
        shape.arc = 360f;
        shape.arcMode = ParticleSystemShapeMultiModeValue.Random;
        shape.alignToDirection = false;
        shape.rotation = new Vector3(-90f, 0f, 0f);
    }

    /// <summary>
    /// 위로 떠오르는 붉은 알갱이. <b>가림을 신호로 바꾸는 장치</b>다 — 쿼터뷰 17.5m
    /// 에서 프롭 뒤에 물약이 숨어도 위로 새는 알갱이가 위치를 알려 준다.
    ///
    /// <para><b>수가 적어야 한다.</b> 알갱이는 개수가 아니라 대비로 읽히고, 상시
    /// 재생되는 파티클은 WebGL 예산에서 비싸다. 포탈 잔불(40개)보다 적은 것은 물약이
    /// <b>스테이지마다 여러 개</b> 깔리기 때문이다.</para>
    /// </summary>
    static void ConfigureEmbers(ParticleSystem particles)
    {
        ConfigureLoopBase(particles, maxParticles: 30, rate: 11f);

        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.10f, 2.00f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f);

        // <b>병 크기에 맞춘 값(0.045~0.11)에서 올렸다.</b> 물약이 1m 라 그쪽이
        // 비례로는 맞지만, 실제 게임 거리인 쿼터뷰 21m 렌더에서 알갱이가 4px 이
        // 되어 아예 사라졌다(실측). 파티클 크기는 물건 대비가 아니라 화면 대비로
        // 정해야 한다.
        //
        // 다만 0.10~0.24 까지 키웠더니 이번엔 병목 앞을 지나는 알갱이가 겹쳐
        // <b>병 상단이 밝은 덩어리</b>로 보였다 — 액체가 아니라 빈 공간이 빛나는
        // 인상에 이쪽도 한몫했다. 둘 사이를 갈라 여기서 멈춘다.
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
        main.startColor = Color.white;

        // 병목 안쪽 <b>볼륨</b>에서 뿌린다(thickness = 1). 표면에만 뿌리면 고리 모양으로
        // 줄지어 올라가 인공적으로 보인다.
        ConfigureFlatCircle(particles, EmitterRadius, thickness: 1f);

        // ⚠ 세 축을 모두 같은 모드로 설정해야 한다. 한 축만 TwoConstants 로 주고
        // 나머지를 기본값(Constant)으로 두면 Unity 가 "Particle Velocity curves must
        // all be in the same mode" 로 거부한다. 쓰지 않는 축도 (0, 0) 을 명시한다.
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;

        // 위로 더 높이 밀어 올린다 — 프롭에 가려도 위로 새는 알갱이가 위치를 알려
        // 주는 것이 이 계층의 존재 이유이므로, 병 높이(1m) 언저리에서 꺼지면 의미가 없다.
        velocity.x = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);

        velocity.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalZ = new ParticleSystem.MinMaxCurve(0f, 0f);

        // 태어날 때 밝은 살구빛, 오르면서 핏빛으로 식는다 — 불씨가 식는 방향이라야
        // 위로 흩어지는 움직임과 맞아떨어진다.
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1.00f, 0.72f, 0.55f), 0.00f),
                new GradientColorKey(new Color(1.00f, 0.22f, 0.16f), 1.00f),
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
    /// 물약 빛. <b>가림을 오히려 신호로 바꾼다</b> — 프롭 뒤에 가려도 주변 지형이
    /// 붉게 물들어 "저기 뭔가 있다"가 읽힌다(전리품 오브에서 확인한 효과).
    /// 그림자는 끈다 — 상시 켜진 그림자 라이트는 WebGL 예산에서 낼 값이 아니다.
    ///
    /// <para><b>높이가 이 함수에서 가장 중요한 값이다.</b> 점광은 전방향이라
    /// <b>병 안에 두면 병을 안쪽에서 비춘다</b> — 처음에 0.55 로 뒀더니 그 자리가
    /// 액체 상단(0.440)보다 위, 즉 <b>액체가 없는 빈 공간</b>이라 병목과 코르크가
    /// 가장 밝아졌다. "액체가 아니라 빈 공간이 빛난다"고 지적된 현상의 주범이
    /// 이것이었고, 끄자마자 그 밝은 점이 사라지는 것으로 확인했다.</para>
    ///
    /// <para>그래서 액체 하단 가까이(0.12) 낮춘다. 액체 중심(0.235)도 시도했지만
    /// 여전히 코르크가 밝았다 — 점광 감쇠는 거리 제곱이므로 <b>낮출수록</b> 위쪽
    /// 몫이 빠르게 준다. 이 높이에서도 바닥을 물들이는 본래 역할은 그대로다.</para>
    /// </summary>
    static void ConfigureLight(Transform parent)
    {
        GameObject target = new("PotionLight");
        target.transform.SetParent(parent, false);
        target.transform.localPosition = new Vector3(0f, LightHeight, 0f);

        Light light = target.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = PotionLightColor;
        light.intensity = LightIntensity;
        light.range = LightRange;
        light.shadows = LightShadows.None;

        // renderingLayerMask 는 기본값(1)을 유지한다 — 기존 물약 점광이 쓰던 값이고,
        // 여기서 바꾸면 배틀 씬의 렌더 레이어 배선과 어긋난다.
        light.renderingLayerMask = 1;

        target.AddComponent<UniversalAdditionalLightData>();
    }
}
