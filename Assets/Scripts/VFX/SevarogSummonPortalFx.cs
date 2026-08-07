using UnityEngine;

/// <summary>
/// 소환 패턴의 스폰 지점 예고 소환진. 아케인 서클 텍스처를 <b>가산 블렌딩</b>
/// 지면 쿼드로 깔아 천천히 회전시키고, 위로 떠오르는 혼 입자를 곁들인다.
/// 소환 순간 <see cref="Burst"/> 로 확산·소멸하면서 소울 임팩트 파티클을 남긴다.
///
/// <para><b>왜 데칼이 아니라 가산 쿼드인가</b> — 지면 데칼 셰이더
/// (SevarogGroundDecal)는 알베도 교체 방식이라 발광 문양이 바닥색에 씻겨
/// 흐릿해진다. 가산이면 텍스처의 검은 배경은 자동으로 사라지고 발광부만
/// 그대로 얹힌다.</para>
/// </summary>
public sealed class SevarogSummonPortalFx : MonoBehaviour
{
    const string PortalTexturePath = "VFX/Sevarog/SummonPortal/T_SummonPortal";
    const float PortalDiameter = 1.9f;
    const float GrowDuration = 0.3f;
    const float SpinDegreesPerSecond = 42f;
    const float PulseFrequency = 1.4f;
    const float PulseDepth = 0.18f;
    const float Brightness = 1.35f;
    const float BurstDuration = 0.3f;
    const float BurstScale = 1.55f;
    const float ImpactPrefabScale = 0.42f;
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Color");
    static readonly Color SoulColor = new(0.25f, 1f, 0.45f, 0.85f);
    static Texture2D cachedPortalTexture;
    static Mesh sharedCircleMesh;
    static bool missingAssetsLogged;

    MeshRenderer circleRenderer;
    Material circleMaterial;
    Transform circleTransform;
    ParticleSystem motes;
    float age;
    float lastFade;
    bool bursting;
    float burstStartedAt;
    float scheduledBurstAt = -1f;
    GameObject scheduledImpactPrefab;

    public static SevarogSummonPortalFx Spawn(
        Vector3 position, Material decalTemplate, Material moteMaterial)
    {
        GameObject host = new("Sevarog Summon Portal")
        {
            hideFlags = HideFlags.DontSave,
        };
        host.transform.position = position + Vector3.up * 0.03f;
        SevarogSummonPortalFx portal =
            host.AddComponent<SevarogSummonPortalFx>();
        portal.Build(moteMaterial);
        return portal;
    }

    /// <summary>
    /// 미니언이 땅에서 다 올라온 뒤에 소환진이 걷히도록 확산을 예약한다.
    /// 이후에는 소환진이 스스로 사라지므로 호출자는 잊어도 된다.
    /// </summary>
    public void ScheduleBurst(float delaySeconds, GameObject impactPrefab)
    {
        if (bursting)
            return;
        if (delaySeconds <= 0f)
        {
            Burst(impactPrefab);
            return;
        }
        scheduledBurstAt = Time.time + delaySeconds;
        scheduledImpactPrefab = impactPrefab;
    }

    /// <summary>소환이 발동됐다. 확산하며 사라지고 임팩트 파티클을 남긴다.</summary>
    public void Burst(GameObject impactPrefab)
    {
        if (bursting)
            return;
        bursting = true;
        burstStartedAt = Time.time;
        if (motes != null)
            motes.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        SpawnFilteredImpact(impactPrefab);
    }

    void Build(Material moteMaterial)
    {
        if (cachedPortalTexture == null)
        {
            cachedPortalTexture =
                Resources.Load<Texture2D>(PortalTexturePath);
        }

        // 텔레그래프들과 같은 Sprites/Default — 텍스처 알파를 그대로 존중하는
        // 확실한 알파 블렌딩이라 투명 배경이 흰 판으로 남지 않는다.
        Shader circleShader = Shader.Find("Sprites/Default");
        if (cachedPortalTexture != null && circleShader != null)
        {
            circleMaterial = new Material(circleShader)
            {
                name = "Sevarog Summon Portal (Runtime)",
                hideFlags = HideFlags.HideAndDontSave,
            };
            circleMaterial.SetTexture(MainTexId, cachedPortalTexture);
            circleMaterial.SetColor(TintId, Color.clear);

            GameObject circleObject = new("Portal Circle")
            {
                hideFlags = HideFlags.DontSave,
            };
            circleObject.transform.SetParent(transform, false);
            circleTransform = circleObject.transform;
            circleObject.AddComponent<MeshFilter>().sharedMesh =
                GetCircleMesh();
            circleRenderer = circleObject.AddComponent<MeshRenderer>();
            circleRenderer.hideFlags = HideFlags.DontSave;
            circleRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            circleRenderer.receiveShadows = false;
            circleRenderer.sortingOrder = short.MaxValue - 3;
            circleRenderer.sharedMaterial = circleMaterial;
        }
        else if (!missingAssetsLogged)
        {
            missingAssetsLogged = true;
            Debug.LogWarning(
                "[Sevarog] 소환진 재료가 없어 입자만 표시합니다. 텍스처: " +
                $"Resources/{PortalTexturePath}", this);
        }

        if (moteMaterial != null)
            motes = CreateMotes(moteMaterial);
    }

    /// <summary>지면에 눕힌 단위 사각형(1×1, XZ 평면, 위를 향한 단면).</summary>
    static Mesh GetCircleMesh()
    {
        if (sharedCircleMesh != null)
            return sharedCircleMesh;

        sharedCircleMesh = new Mesh
        {
            name = "SevarogSummonPortal_Quad",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, -0.5f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        sharedCircleMesh.RecalculateNormals();
        return sharedCircleMesh;
    }

    ParticleSystem CreateMotes(Material material)
    {
        GameObject holder = new("Soul Motes")
        {
            hideFlags = HideFlags.DontSave,
        };
        holder.transform.SetParent(transform, false);
        // 콘의 +Z 를 위로 세워 원판에서 위로 떠오르는 혼 입자를 만든다.
        holder.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        ParticleSystem particles = holder.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.playOnAwake = false;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.55f, 1f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.13f);
        main.startColor = SoulColor;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 24;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = true;
        emission.rateOverTime = 9f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 6f;
        shape.radius = PortalDiameter * 0.33f;
        shape.radiusThickness = 0.4f;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.42f, 1f, 0.55f), 0f),
                new GradientColorKey(new Color(0.1f, 0.72f, 0.3f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.85f, 0.18f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sharedMaterial = material;
        particles.Play(false);
        return particles;
    }

    void SpawnFilteredImpact(GameObject prefab)
    {
        if (prefab == null)
            return;

        GameObject instance = SevarogVfxPool.Spawn(
            prefab, transform.position, Quaternion.identity, 2f);
        if (instance == null)
            return;
        instance.transform.localScale = Vector3.one * ImpactPrefabScale;
        foreach (ParticleSystem particles in
                 instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystemRenderer renderer =
                particles.GetComponent<ParticleSystemRenderer>();
            string materialName = renderer != null &&
                renderer.sharedMaterial != null
                    ? renderer.sharedMaterial.name
                    : string.Empty;
            // 도넛 임팩트와 같은 필터 — 어두운 소용돌이와 스파크만 남긴다.
            bool keepLayer = materialName.Contains("ShadowSwirls") ||
                materialName.Contains("hardSpark");
            if (!keepLayer)
            {
                particles.gameObject.SetActive(false);
                continue;
            }
            particles.gameObject.SetActive(true);
            ParticleSystem.MainModule main = particles.main;
            main.loop = false;
            particles.Clear(true);
            particles.Play(true);
        }
    }

    void Update()
    {
        age += Time.deltaTime;
        if (!bursting && scheduledBurstAt >= 0f &&
            Time.time >= scheduledBurstAt)
            Burst(scheduledImpactPrefab);
        if (circleTransform != null)
        {
            circleTransform.localRotation = Quaternion.Euler(
                0f, age * SpinDegreesPerSecond, 0f);
        }

        if (bursting)
        {
            float t = (Time.time - burstStartedAt) / BurstDuration;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            if (circleTransform != null)
            {
                float scale =
                    PortalDiameter * Mathf.Lerp(1f, BurstScale, t);
                circleTransform.localScale =
                    new Vector3(scale, 1f, scale);
                ApplyBrightness(lastFade * (1f - t));
            }
            return;
        }

        if (circleTransform == null)
            return;

        float grow = Mathf.SmoothStep(
            0f, 1f, Mathf.Clamp01(age / GrowDuration));
        float pulse = 1f - PulseDepth *
            (0.5f + 0.5f * Mathf.Sin(age * PulseFrequency * Mathf.PI * 2f));
        lastFade = grow * pulse;
        ApplyBrightness(lastFade);
        float growScale = PortalDiameter * Mathf.Lerp(0.55f, 1f, grow);
        circleTransform.localScale = new Vector3(growScale, 1f, growScale);
    }

    void ApplyBrightness(float fade)
    {
        if (circleMaterial == null)
            return;
        float level = Mathf.Min(1f, Mathf.Clamp01(fade) * Brightness);
        circleMaterial.SetColor(
            TintId, new Color(1f, 1f, 1f, level));
    }

    void OnDestroy()
    {
        if (circleMaterial != null)
            Destroy(circleMaterial);
    }
}
