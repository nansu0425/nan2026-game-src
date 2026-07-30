using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 타격 이펙트(<see cref="HitImpactVfx"/>)의 머티리얼과 프리팹을 만든다.
/// 다른 셋업(규칙 18)과 같은 멱등 생성 패턴이며, <b>에셋 파일과 GUID 를 유지한 채
/// 내용만 갈아끼운다</b> — 재실행할 때마다 GUID 가 바뀌면 에디터 메모리에 남은 옛
/// 참조가 끊긴다.
///
/// <para><b>Shuriken 을 코드로 구성하는 이유</b> — 파티클 설정을 손으로 만들면 그 값이
/// 왜 그런지가 아무 데도 남지 않는다. 여기 적어 두면 값과 근거가 같은 파일에 있고,
/// 팀원이 조정한 뒤에도 재실행으로 되돌릴 기준선이 생긴다.</para>
///
/// <para><b>텍스처를 쓰지 않는다.</b> 스파크는 <c>Stretched Billboard</c> 로 늘린
/// 흰 사각형이면 충분하고, 텍스처가 없으면 반입할 에셋도 라이선스 등재도 없다
/// (§9 의 이펙트 예산에서 가장 싼 선택지다).</para>
/// </summary>
public static class HitImpactVfxSetup
{
    const string Root = "Assets/Resources/VFX/HitImpact/";
    const string MaterialPath = Root + "M_HitImpact.mat";
    const string FlareMaterialPath = Root + "M_HitImpactFlare.mat";
    const string RingMaterialPath = Root + "M_HitImpactRing.mat";
    const string BurstMaterialPath = Root + "M_HitImpactBurst.mat";
    const string BloodParticleMaterialPath =
        Root + "M_BloodParticles.mat";
    const string PrefabPath = Root + "HitImpact.prefab";
    const string TexturePath = Root + "T_Spark.png";
    const string BurstTexturePath = Root + "Textures/T_HitImpactBurst.png";
    const string BloodParticleAtlasPath =
        Root + "Textures/T_BloodParticleAtlas.png";
    const string FlareShaderName = "NAN2026/VFX/HitImpactFlare";
    const string SpriteShaderName = "NAN2026/VFX/HitImpactSprite";
    static bool autoBuildQueued;

    /// <summary>
    /// 스파크 텍스처 한 변의 픽셀 수. 화면에서 10픽셀 안팎으로 그려지는 점이라
    /// 32면 충분하고, 그 이상은 빌드 용량만 된다.
    /// </summary>
    const int TextureSize = 32;

    /// <summary>
    /// 스파크 색. <b>1 을 넘는 HDR</b> — 블룸이 걸리는 밝은 점이라야 쿼터뷰 거리에서
    /// 튀는 것이 보인다.
    ///
    /// <para><b>검기와 같은 계열로 맞춘다</b>(2026-07-29) — 플레이어의 검은 <b>붉은
    /// 작열</b>이 시그니처다: E 스킬의 <c>slashColor (8, 0.18, 0.018)</c> ·
    /// <c>hotEdgeColor (5.2, 0.055, 0.004)</c>, 기본 공격 LUT 도 검정 → 심적색 →
    /// 순적색 코어로 간다. 타격 스파크만 흰색이면 <b>같은 검이 낸 결과로 보이지
    /// 않는다.</b></para>
    ///
    /// <para>완전한 순적색으로 가지 않고 주황을 조금 섞은 이유 — 화면에서 5~9픽셀인
    /// 점은 채도가 높을수록 어두워 보인다. 코어를 주황 쪽으로 들어 올려야 어두운 맵
    /// 위에서 <b>불꽃</b>으로 읽힌다.</para>
    /// </summary>
    static readonly Color SparkColor = new(8f, 0.18f, 0.018f, 1f);

    /// <summary>
    /// 스파크 수. <b>적을수록 좋다</b> — 동시 40마리(§6-5)가 서로 때리는 상황에서
    /// 타격마다 수십 개를 뿌리면 그대로 드로우콜과 GC 가 된다. 3레이어 합계
    /// 19개(플래시 1 + 스파크 12 + 잔불 6)가 이 이펙트의 전체 예산이다.
    /// </summary>
    const int SparkCount = 12;

    [InitializeOnLoadMethod]
    static void QueueReferenceStyleUpgrade()
    {
        if (autoBuildQueued)
            return;

        autoBuildQueued = true;
        EditorApplication.delayCall += () =>
        {
            GameObject prefab =
                AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Material burstMaterial =
                AssetDatabase.LoadAssetAtPath<Material>(BurstMaterialPath);
            ParticleSystem bloodDrops = prefab != null
                ? prefab.transform.Find("BloodDrops")
                    ?.GetComponent<ParticleSystem>()
                : null;
            if (prefab != null &&
                prefab.transform.Find("ImpactBurst") != null &&
                prefab.transform.Find("BloodMist") != null &&
                prefab.transform.Find("BloodStreaks") != null &&
                prefab.transform.Find("BloodDrops") != null &&
                prefab.transform.Find("BloodDroplets") != null &&
                bloodDrops != null &&
                bloodDrops.main.startDelay.constant >= 0.075f &&
                bloodDrops.main.startLifetime.constantMax >= 1.2f &&
                burstMaterial != null &&
                burstMaterial.HasProperty("_PaletteStrength") &&
                burstMaterial.GetFloat("_Opacity") > 0.98f &&
                burstMaterial.GetColor("_HighlightColor").b < 0.1f)
            {
                return;
            }

            Run();
        };
    }

    [MenuItem("NAN2026/VFX/타격 이펙트 생성")]
    public static void Run()
    {
        try
        {
            EnemySetupShared.EnsureFolder(Root[..^1]);

            Texture2D spark = CreateSparkTexture();
            Material sparkMaterial = CreateMaterial();
            sparkMaterial.SetTexture("_BaseMap", spark);
            EditorUtility.SetDirty(sparkMaterial);

            // 코어·링은 텍스처가 아니라 절차적 셰이더다 — 검기와 같은 방법.
            Material flareMaterial =
                CreateFlareMaterial(FlareMaterialPath, ringMode: 0f);

            Texture2D burstTexture = ConfigureVfxTexture(BurstTexturePath);
            Texture2D bloodParticleAtlas =
                ConfigureVfxTexture(BloodParticleAtlasPath);
            Material burstMaterial =
                CreateSpriteMaterial(
                    BurstMaterialPath, burstTexture, softBurst: true);
            Material bloodParticleMaterial =
                CreateSpriteMaterial(
                    BloodParticleMaterialPath,
                    bloodParticleAtlas,
                    softBurst: false);

            GameObject prefab =
                CreatePrefab(
                    sparkMaterial,
                    flareMaterial,
                    burstMaterial,
                    bloodParticleMaterial);

            AssetDatabase.SaveAssets();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);

            Debug.Log(
                "[HitImpactVfx] 셋업 완료.\n" +
                $"  머티리얼: {MaterialPath}\n" +
                $"  프리팹:   {PrefabPath}");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[HitImpactVfx] 셋업 실패: {exception}");
            throw;
        }
    }

    /// <summary>
    /// 부드러운 점 텍스처를 <b>만들어서</b> 쓴다. 반입이 아니라 생성이므로 라이선스
    /// 등재 대상이 아니고(규칙 1), 32×32 라 빌드 용량도 사실상 0 이다.
    ///
    /// <para><b>왜 필요한가</b> — 텍스처 없이 쓰면 파티클이 <b>흰 사각형</b>으로
    /// 그려진다. 가산 합성에서 사각형 여러 개가 겹치면 스파크가 아니라 <b>흰 덩어리</b>
    /// 가 되어 적의 상체를 덮는다(실제로 그렇게 나와서 화면으로 확인했다). 가장자리로
    /// 갈수록 투명해지는 점이라야 여러 개가 겹쳐도 알갱이로 읽힌다.</para>
    /// </summary>
    static Texture2D CreateSparkTexture()
    {
        Texture2D texture = new(TextureSize, TextureSize, TextureFormat.RGBA32, false)
        {
            name = "T_Spark",
        };

        float center = (TextureSize - 1) * 0.5f;
        for (int y = 0; y < TextureSize; y++)
        {
            for (int x = 0; x < TextureSize; x++)
            {
                float distance =
                    Mathf.Sqrt((x - center) * (x - center) +
                               (y - center) * (y - center)) / center;

                // 가운데를 넓게 밝히고 바깥을 빠르게 떨어뜨린다. 선형으로 떨어뜨리면
                // 심지가 없어 흐릿한 원반처럼 보인다.
                float alpha = Mathf.Clamp01(1f - distance);
                alpha *= alpha;

                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        texture.Apply();
        System.IO.File.WriteAllBytes(TexturePath, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceUpdate);

        TextureImporter importer =
            AssetImporter.GetAtPath(TexturePath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = TextureSize;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
    }

    /// <summary>
    /// 플레어 셰이더 머티리얼. <paramref name="ringMode"/> 0 은 방사 스파이크 별,
    /// 1 은 얇은 링 — 같은 셰이더의 두 얼굴이다.
    /// </summary>
    static Material CreateFlareMaterial(string path, float ringMode)
    {
        Shader shader = Shader.Find(FlareShaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                $"{FlareShaderName} 셰이더를 찾지 못했습니다. " +
                "HitImpactFlare.shader 가 컴파일됐는지 확인하세요.");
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

        material.SetFloat("_RingMode", ringMode);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Texture2D ConfigureVfxTexture(string path)
    {
        if (!System.IO.File.Exists(path))
            throw new System.IO.FileNotFoundException(
                $"Hit impact texture is missing: {path}");

        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        TextureImporter importer =
            AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 512;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.compressionQuality = 70;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material CreateSpriteMaterial(
        string path, Texture2D texture, bool softBurst)
    {
        Shader shader = Shader.Find(SpriteShaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                $"{SpriteShaderName} shader was not found.");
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

        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Opacity", 1f);
        material.SetFloat("_PaletteStrength", softBurst ? 1f : 0f);
        material.SetColor(
            "_ShadowColor",
            softBurst
                ? new Color(
                    0.00672698f,
                    0f,
                    0.125f,
                    1f)
                : Color.white);
        material.SetColor(
            "_HighlightColor",
            softBurst
                ? new Color(8f, 0.18f, 0.018f, 1f)
                : Color.white);
        material.SetFloat("_LumaAlpha", softBurst ? 0.28f : 0f);
        material.SetFloat("_RadialFade", softBurst ? 0.16f : 0f);
        material.SetFloat("_RadialFadeStart", 0.56f);
        material.renderQueue = 3000;
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// 가산 합성 Unlit. <b>URP/Particles/Unlit 을 쓴다</b> — 파티클 전용 셰이더라야
    /// 파티클 시스템이 넘기는 정점 색(수명에 따른 색·알파)이 반영된다.
    /// </summary>
    static Material CreateMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            throw new InvalidOperationException(
                "URP Particles/Unlit 셰이더를 찾지 못했습니다.");
        }

        Material material =
            AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, MaterialPath);
        }
        else
        {
            material.shader = shader;
        }

        // 가산 합성 — 어두운 갑옷 위에서도 밝게 남는다.
        material.SetFloat("_Surface", 1f);            // Transparent

        // ⚠ <b>URP 파티클의 <c>_Blend</c> 는 0=Alpha · 1=Premultiply · 2=Additive ·
        // 3=Multiply 다.</b> 1 을 "가산"으로 알고 넣었다가 One/OneMinusSrcAlpha
        // (프리멀티플라이 알파)로 그려졌다 — 머티리얼의 실제 블렌드 상태를 찍어 보고
        // 알았다.
        material.SetFloat("_Blend", 2f);              // Additive

        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_ColorMode", 0f);          // Multiply (정점 색 반영)
        material.SetColor("_BaseColor", Color.white);

        // 실제 블렌드 상태(_SrcBlend/_DstBlend)는 URP 가 _Blend 로부터 계산해
        // 넣는다 — 여기서 직접 쓰면 임포트 때 덮어써진다.
        material.renderQueue = 3000;
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// 이펙트는 <b>3레이어</b>다(2026-07-29 개선 — 단일 스파크는 검기 대비 빈약하다는
    /// 피드백). 타격감 표현의 정석 구성이며, 각 레이어의 역할이 다르다:
    ///
    /// <list type="bullet">
    /// <item><b>Flash(자식)</b> — 닿는 순간 확 터졌다 사라지는 <b>방사 스파이크 별</b>
    /// 한 장(플레어 셰이더). 이것이 타격의 무게다.</item>
    /// <item><b>Ring(자식)</b> — 빠르게 팽창하며 사라지는 얇은 충격파 링(같은 셰이더의
    /// 링 모드). 별과 겹치면 "터졌다"의 규모가 생긴다.</item>
    /// <item><b>스파크(루트)</b> — 휘두른 방향으로 튀는 빠른 선. 방향 정보 담당.</item>
    /// <item><b>Embers(자식)</b> — 중력을 받아 떨어지는 잔불 몇 점. 플래시·스파크가
    /// 사라진 뒤 0.5초쯤 <b>여운</b>을 남긴다 — 이게 없으면 이펙트가 뚝 끊긴다.</item>
    /// </list>
    ///
    /// <para>전부 합쳐 입자 20개 — 동시 40마리 교전(§6-5)에서도 예산 안이다.</para>
    /// </summary>
    static GameObject CreatePrefab(
        Material sparkMaterial,
        Material flareMaterial,
        Material burstMaterial,
        Material bloodParticleMaterial)
    {
        GameObject root = new("HitImpact");
        try
        {
            ParticleSystem sparks = root.AddComponent<ParticleSystem>();
            ConfigureSparks(sparks);

            ParticleSystemRenderer sparkRenderer =
                root.GetComponent<ParticleSystemRenderer>();

            // 속도 방향으로 늘려 점이 아니라 <b>선</b>으로 보이게 한다. 짧은 수명에서
            // 점은 그냥 깜빡임이지만 선은 방향이 읽힌다.
            sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            sparkRenderer.velocityScale = 0.08f;
            sparkRenderer.lengthScale = 2.8f;
            ApplyCommonRendererSettings(sparkRenderer, sparkMaterial);

            ParticleSystem flash =
                CreateChild(root, "CoreFlash", flareMaterial);
            ConfigureFlash(flash);
            SetSortingOrder(flash, 114);

            ParticleSystem burst =
                CreateChild(root, "ImpactBurst", burstMaterial);
            ConfigureImpactBurst(burst);
            SetSortingOrder(burst, 102);

            ParticleSystem bloodMist =
                CreateChild(root, "BloodMist", bloodParticleMaterial);
            ConfigureBloodMist(bloodMist);
            SetSortingOrder(bloodMist, 96);

            ParticleSystem bloodStreaks =
                CreateChild(root, "BloodStreaks", bloodParticleMaterial);
            ConfigureBloodStreaks(bloodStreaks);
            ParticleSystemRenderer bloodStreakRenderer =
                bloodStreaks.GetComponent<ParticleSystemRenderer>();
            bloodStreakRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            bloodStreakRenderer.velocityScale = 0.055f;
            bloodStreakRenderer.lengthScale = 1.25f;
            bloodStreakRenderer.sortingOrder = 106;

            ParticleSystem bloodDrops =
                CreateChild(root, "BloodDrops", bloodParticleMaterial);
            ConfigureBloodDrops(bloodDrops);
            SetSortingOrder(bloodDrops, 108);

            ParticleSystem bloodDroplets =
                CreateChild(root, "BloodDroplets", bloodParticleMaterial);
            ConfigureBloodDroplets(bloodDroplets);
            SetSortingOrder(bloodDroplets, 110);

            root.AddComponent<HitImpactVfx>();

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

    static ParticleSystem CreateChild(
        GameObject root, string name, Material material)
    {
        GameObject child = new(name);
        child.transform.SetParent(root.transform, false);

        ParticleSystem particles = child.AddComponent<ParticleSystem>();
        ParticleSystemRenderer renderer =
            child.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        ApplyCommonRendererSettings(renderer, material);

        return particles;
    }

    static void ApplyCommonRendererSettings(
        ParticleSystemRenderer renderer, Material material)
    {
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingOrder = 100;
    }

    static void SetSortingOrder(ParticleSystem particles, int sortingOrder)
    {
        particles.GetComponent<ParticleSystemRenderer>().sortingOrder =
            sortingOrder;
    }

    /// <summary>
    /// 세 레이어가 공유하는 기본 꼴 — <b>한 번 터지고 끝난다.</b> 루프도 프리워밍도
    /// 없다. 재생은 풀에서 꺼낼 때 <see cref="HitImpactVfx.OnTakenFromPool"/> 이
    /// 루트에서 자식까지 한꺼번에 시작한다.
    /// </summary>
    static void ConfigureOneShotBase(ParticleSystem particles, int burstCount)
    {
        // ⚠ 갓 붙인 ParticleSystem 은 에디터에서 이미 재생 중이라 duration 설정이
        // 거부된다("Setting the duration while system is still playing"). 먼저 세운다.
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.4f;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = burstCount * 2;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, burstCount) });

        // ⚠ 기본은 <b>반경 1짜리 콘이 켜져</b> 있다 — 그대로 두면 플래시·링이
        // 타격점이 아니라 반경 1m 안 아무 데서나 태어난다(실측: 플래시가 0.8m 위,
        // 링이 0.5m 아래에서 나왔다). 점 방출이 기본이고, 퍼뜨릴 레이어(스파크·잔불)
        // 만 자기 shape 를 다시 켠다.
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        // 충돌·라이트·트레일은 전부 끈다. WebGL 예산에서 타격마다 낼 비용이 아니다.
        ParticleSystem.CollisionModule collision = particles.collision;
        collision.enabled = false;
        ParticleSystem.TrailModule trails = particles.trails;
        trails.enabled = false;
        ParticleSystem.LightsModule lights = particles.lights;
        lights.enabled = false;
    }

    /// <summary>
    /// <b>임팩트 플래시</b> — 닿는 순간의 코어 한 장. 커지면서 사라진다(팝).
    /// 작게 태어나 커지는 쪽이 큰 채로 줄어드는 쪽보다 "터졌다"로 읽힌다.
    /// </summary>
    static void ConfigureFlash(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 1);

        ParticleSystem.MainModule main = particles.main;

        // 스파이크 별의 형태가 한 프레임이라도 눈에 남으려면 0.08초로는 짧다 —
        // 0.11초면 60fps 에서 6~7프레임, "무슨 모양이었는지"까지 남는다.
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.095f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f);

        // 스파이크는 얇아서 실제 면적이 쿼드보다 훨씬 작다 — 점 텍스처 시절보다
        // 크게 잡아야 같은 존재감이 나온다.
        main.startSize = new ParticleSystem.MinMaxCurve(0.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        // 검기 코어와 같은 계열의 가장 뜨거운 지점. 흰 코어는 셰이더가 만든다.
        main.startColor = new Color(10f, 0.22f, 0.025f, 1f);

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 1.35f));

        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f) },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    static void ConfigureImpactBurst(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 1);

        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.48f, 1.76f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -8f * Mathf.Deg2Rad,
            8f * Mathf.Deg2Rad);
        main.startColor = new Color(1f, 1f, 1f, 0.92f);

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.42f, 0f, 8f),
                new Keyframe(0.22f, 1f, 1f, 0f),
                new Keyframe(1f, 1.16f, 0f, 0f)));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f) },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.75f, 0.5f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    static void ConfigureBloodAtlasRow(
        ParticleSystem particles, int rowIndex)
    {
        ParticleSystem.TextureSheetAnimationModule atlas =
            particles.textureSheetAnimation;
        atlas.enabled = true;
        atlas.mode = ParticleSystemAnimationMode.Grid;
        atlas.numTilesX = 4;
        atlas.numTilesY = 4;
        atlas.animation = ParticleSystemAnimationType.SingleRow;
        atlas.rowMode = ParticleSystemAnimationRowMode.Custom;
        atlas.rowIndex = rowIndex;
        atlas.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
        atlas.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.999f);
        atlas.cycleCount = 1;
    }

    static void ConfigureBloodMist(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 3);
        ConfigureBloodAtlasRow(particles, 0);

        ParticleSystem.MainModule main = particles.main;
        main.startDelay = new ParticleSystem.MinMaxCurve(0.055f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.75f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 0.9f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f, Mathf.PI * 2f);
        main.startColor = new Color(2.4f, 0.025f, 0.012f, 0.68f);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 24f;
        shape.radius = 0.025f;

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.35f, 0f, 6f),
                new Keyframe(0.3f, 1f, 1f, 0f),
                new Keyframe(1f, 1.15f, 0f, 0f)));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f) },
            new[]
            {
                new GradientAlphaKey(0.72f, 0f),
                new GradientAlphaKey(0.42f, 0.45f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    static void ConfigureBloodStreaks(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 14);
        ConfigureBloodAtlasRow(particles, 1);

        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.26f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 6.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.075f, 0.15f);
        main.startColor = new Color(4.2f, 0.018f, 0.008f, 0.96f);
        main.gravityModifier = new ParticleSystem.MinMaxCurve(0.15f);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 12f;
        shape.radius = 0.025f;

        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.speedModifier = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.35f));

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.55f, 0.04f, 0.02f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.75f, 0.5f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    static void ConfigureBloodDrops(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 6);
        ConfigureBloodAtlasRow(particles, 2);

        ParticleSystem.MainModule main = particles.main;
        main.startDelay = new ParticleSystem.MinMaxCurve(0.08f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.25f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.11f, 0.23f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f, Mathf.PI * 2f);
        main.startColor = new Color(3.5f, 0.012f, 0.006f, 1f);
        main.gravityModifier = new ParticleSystem.MinMaxCurve(1.35f);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 18f;
        shape.radius = 0.035f;

        ConfigureBloodDropFade(particles, 0.3f);
    }

    static void ConfigureBloodDroplets(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 16);
        ConfigureBloodAtlasRow(particles, 3);

        ParticleSystem.MainModule main = particles.main;
        main.startDelay = new ParticleSystem.MinMaxCurve(0.12f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.09f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f, Mathf.PI * 2f);
        main.startColor = new Color(3f, 0.01f, 0.004f, 1f);
        main.gravityModifier = new ParticleSystem.MinMaxCurve(1.5f);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 26f;
        shape.radius = 0.045f;

        ConfigureBloodDropFade(particles, 0.18f);
    }

    static void ConfigureBloodDropFade(
        ParticleSystem particles, float finalSize)
    {
        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 1f, 1f, finalSize));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.45f, 0.025f, 0.01f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.9f, 0.7f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    /// <summary>
    /// <b>충격파 링</b> — 빠르게 팽창하며 사라지는 얇은 원. 별(Flash)이 "맞은 점"이라면
    /// 링은 <b>"터진 규모"</b>다. 별보다 조금 오래 살아 팽창이 눈에 남는다.
    /// </summary>
    static void ConfigureRing(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 1);

        ParticleSystem.MainModule main = particles.main;

        // 링은 <b>순간</b>이어야 한다(2026-07-29 피드백 — 0.16초는 원이 화면에
        // "남아 있는" 것으로 읽혔다). 팽창을 보여줄 최소 시간만 준다.
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.1f);

        // 별보다 어둡다 — 링까지 최대 밝기면 어디가 타격점인지 흐려진다.
        main.startColor = new Color(4.5f, 0.6f, 0.1f, 1f);

        // 작게 태어나 빠르게 팽창하고 끝에서 감속한다 — 충격파의 형태 전개는
        // 셰이더가 아니라 이 크기 곡선이 만든다.
        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.25f, 0f, 8f),
                new Keyframe(0.5f, 0.85f, 1f, 1f),
                new Keyframe(1f, 1f, 0.3f, 0f)));

        // 태어나자마자 사라지기 시작한다 — 중간에 밝기를 붙잡아 두면 "원이 남아
        // 있다"로 읽힌다. 팽창(크기 곡선)과 소멸(알파)이 동시에 진행돼야 충격파다.
        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f) },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.25f, 0.5f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    /// <summary>
    /// <b>잔불</b> — 중력을 받아 떨어지는 작은 점들. 플래시·스파크가 사라진 뒤의
    /// 여운 담당이라 <b>느리고 오래 산다.</b> 스파크와 수명·속도가 겹치면 레이어를
    /// 나눈 의미가 없다.
    /// </summary>
    static void ConfigureEmbers(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, 6);

        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.55f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.09f);
        main.gravityModifier = new ParticleSystem.MinMaxCurve(1.5f);

        // 식은 검기의 심적색 — 밝기를 낮춰 스파크보다 어둡게. 잔불이 스파크만큼
        // 밝으면 여운이 아니라 이펙트가 두 번 터진 것처럼 보인다.
        main.startColor = new Color(2.4f, 0.35f, 0.06f, 1f);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 55f;
        shape.radius = 0.06f;
        shape.rotation = new Vector3(-30f, 0f, 0f);

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.55f, 0.2f), 0f),
                new GradientColorKey(new Color(1f, 0.1f, 0.02f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.7f, 0.6f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);
    }

    /// <summary>
    /// <b>스파크</b> — 휘두른 방향으로 튀는 빠른 선. 방향 정보 담당.
    /// </summary>
    static void ConfigureSparks(ParticleSystem particles)
    {
        ConfigureOneShotBase(particles, SparkCount);

        ParticleSystem.MainModule main = particles.main;

        // 수명이 짧아야 타격의 "순간"으로 읽힌다. 여운은 잔불(Embers) 레이어의
        // 몫이다 — 여기가 길어지면 두 레이어가 섞여 둘 다 흐려진다.
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 8f);

        // ⚠ 쿼터뷰 카메라(높이 13.9m·거리 17m·FOV 45)에서 <b>1m 는 약 39픽셀</b>이다.
        // 처음에 0.05~0.11 로 잡았더니 스파크가 2~4픽셀이라 화면에서 사실상 안 보였다.
        main.startSize = new ParticleSystem.MinMaxCurve(0.11f, 0.21f);
        main.startColor = SparkColor;
        main.gravityModifier = new ParticleSystem.MinMaxCurve(1.1f);

        // 프리팹의 정면(+Z)이 곧 튀는 방향이다 — 재생하는 쪽이 몸 바깥쪽을 보도록
        // 회전을 준다(EnemyHitFeedback.PlayImpact).
        //
        // ⚠ <b>Cone 은 shape 의 로컬 +Z 로 쏜다.</b> 여기에 X 축 −90° 를 주면 그 +Z 가
        // +Y 로 돌아가 <b>스파크가 전부 하늘로 솟는다</b>(한 번 그렇게 만들었고
        // 입자 속도 방향을 찍어 보고 알았다). 살짝만 들어 올린다 — 정확히 수평이면
        // 중력에 눌려 바로 가라앉아 튀는 맛이 없다.
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 38f;

        // 한 점에서 나오면 태어난 순간 전부 겹쳐 덩어리로 보인다. 조금 벌려 둔다.
        shape.radius = 0.09f;
        shape.rotation = new Vector3(-18f, 0f, 0f);

        // 빠르게 튀어 나갔다가 급히 죽는다. 감속이 없으면 스파크가 일정한 속도로
        // 날아가 불꽃이 아니라 파편처럼 보인다.
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.speedModifier = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

        // 끝에서 사라지게 한다. 알파를 안 내리면 파티클이 <b>툭 끊기며</b> 없어져
        // 눈에 남는다.
        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(BuildFadeGradient());

        // 켜 두면 파티클마다 회전 계산이 붙는데, 늘린 빌보드는 진행 방향으로 정렬돼
        // 있어 회전이 보이지 않는다 — 비용만 남는다.
        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = false;
    }

    /// <summary>
    /// 수명에 따른 색·투명도. 색은 <see cref="SparkColor"/> 에 <b>곱해지므로</b>
    /// 여기 값은 1 이하의 색조다.
    ///
    /// <para>튀는 순간은 주황빛으로 가장 밝고, 식으면서 검기의 <b>심적색</b>으로
    /// 내려간다 — 불티가 식는 방향이자 검의 색으로 수렴하는 방향이다.</para>
    /// </summary>
    static Gradient BuildFadeGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.85f, 0.6f), 0f),
                new GradientColorKey(new Color(1f, 0.45f, 0.12f), 0.45f),
                new GradientColorKey(new Color(1f, 0.12f, 0.03f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.55f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }
}
