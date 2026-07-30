using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 일반 피격과 적 사망 지점의 바닥에 오래 남는 피 얼룩을 배치한다.
/// URP Decal Projector 대신 공유 Quad와 MaterialPropertyBlock을 사용해
/// WebGL에서도 추가 Renderer Feature 없이 동작한다.
/// </summary>
public sealed class BloodDecalVfx : MonoBehaviour
{
    const string ShaderResourcePath = "VFX/BloodDecal/BloodDecal";
    const string SmallAtlasResourcePath =
        "VFX/BloodDecal/Textures/T_BloodDecalAtlas";
    const string LargeAtlasResourcePath =
        "VFX/BloodDecal/Textures/T_BloodDecalLargeAtlas";

    const int SmallAtlasColumns = 4;
    const int SmallAtlasRows = 4;
    const int SmallAtlasPrimaryVariantCount = 12;
    const int AccentVariantCount = 4;
    const int LargeAtlasColumns = 2;
    const int LargeAtlasRows = 2;
    const int LargeVariantCount = 4;
    const int LargeDirectionalVariantStart = 2;
    const int MaxDecals = 32;

    const float RayStartHeight = 1.5f;
    const float RayDistance = 4f;
    const float SurfaceOffset = 0.018f;
    const float AccentChance = 0.45f;
    const float FadeSeconds = 4f;
    const float DecalScaleMultiplier = 2f;
    const float LargeDecalScale = 0.7f;

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int DarkColorId = Shader.PropertyToID("_DarkColor");
    static readonly int WetColorId = Shader.PropertyToID("_WetColor");
    static readonly int AtlasStId = Shader.PropertyToID("_AtlasST");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly RaycastHit[] GroundHits = new RaycastHit[16];

    static BloodDecalVfx instance;
    static bool missingAssetLogged;

    readonly List<DecalSlot> slots = new(MaxDecals);
    readonly int[] largeShuffleBag = new int[LargeVariantCount];
    readonly int[] accentShuffleBag = new int[AccentVariantCount];

    Material sharedMaterial;
    Mesh sharedQuad;
    Texture2D smallAtlas;
    Texture2D largeAtlas;
    int groundMask;
    int nextSlot;
    int largeShuffleCursor = LargeVariantCount;
    int accentShuffleCursor = AccentVariantCount;

    sealed class DecalSlot
    {
        public GameObject GameObject;
        public Transform Transform;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float BaseOpacity;
        public float FadeStartsAt;
        public float ExpiresAt;
    }

    /// <summary>
    /// 피격 위치 아래의 바닥을 찾아 작은 얼룩 또는 큰 피 웅덩이를 생성한다.
    /// <paramref name="hitDirection"/>은 방향성 변형의 회전에 사용한다.
    /// </summary>
    public static void Play(
        Vector3 hitPosition,
        Vector3 hitDirection,
        bool large)
    {
        BloodDecalVfx manager = GetOrCreate();
        if (manager == null)
            return;

        if (large)
            manager.Spawn(hitPosition, hitDirection);
        else
            manager.SpawnSmall(hitPosition, hitDirection);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        missingAssetLogged = false;
    }

    static BloodDecalVfx GetOrCreate()
    {
        if (instance != null)
            return instance;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        Texture2D loadedSmallAtlas =
            Resources.Load<Texture2D>(SmallAtlasResourcePath);
        Texture2D loadedLargeAtlas =
            Resources.Load<Texture2D>(LargeAtlasResourcePath);
        if (shader == null ||
            loadedSmallAtlas == null ||
            loadedLargeAtlas == null)
        {
            if (!missingAssetLogged)
            {
                missingAssetLogged = true;
                Debug.LogWarning(
                    "[BloodDecalVfx] BloodDecal shader 또는 " +
                    "피 데칼 아틀라스를 Resources에서 찾지 못했습니다.");
            }

            return null;
        }

        GameObject root = new("BloodDecalVfxPool");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<BloodDecalVfx>();
        instance.Initialize(shader, loadedSmallAtlas, loadedLargeAtlas);
        return instance;
    }

    void Initialize(
        Shader shader,
        Texture2D loadedSmallAtlas,
        Texture2D loadedLargeAtlas)
    {
        smallAtlas = loadedSmallAtlas;
        largeAtlas = loadedLargeAtlas;
        sharedMaterial = new Material(shader)
        {
            name = "M_BloodDecal_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        sharedMaterial.SetTexture(BaseMapId, smallAtlas);
        sharedMaterial.SetColor(
            DarkColorId,
            new Color(0.12f, 0.0004f, 0.0002f, 1f));
        sharedMaterial.SetColor(
            WetColorId,
            new Color(1.2f, 0.0041f, 0.0021f, 1f));

        sharedQuad = CreateQuadMesh();
        int groundLayer = LayerMask.NameToLayer("Ground");
        groundMask = groundLayer >= 0 ? 1 << groundLayer : 0;

        for (int index = 0; index < MaxDecals; index++)
            slots.Add(CreateSlot(index));
    }

    void Update()
    {
        float now = Time.time;
        foreach (DecalSlot slot in slots)
        {
            if (!slot.GameObject.activeSelf)
                continue;

            if (now >= slot.ExpiresAt)
            {
                slot.GameObject.SetActive(false);
                continue;
            }

            if (now <= slot.FadeStartsAt)
                continue;

            float fade = 1f - Mathf.InverseLerp(
                slot.FadeStartsAt,
                slot.ExpiresAt,
                now);
            slot.Properties.SetFloat(
                OpacityId,
                slot.BaseOpacity * fade);
            slot.Renderer.SetPropertyBlock(slot.Properties);
        }
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;

        if (sharedMaterial != null)
            Destroy(sharedMaterial);
        if (sharedQuad != null)
            Destroy(sharedQuad);
    }

    void Spawn(Vector3 deathPosition, Vector3 hitDirection)
    {
        if (!TryFindGround(deathPosition, out RaycastHit ground))
            return;

        int primaryVariant = NextLargeVariant();
        bool directional =
            primaryVariant >= LargeDirectionalVariantStart;
        Quaternion rotation = BuildRotation(
            ground.normal,
            directional ? hitDirection : Vector3.zero);

        float size = directional
            ? Random.Range(1.25f, 1.85f)
            : Random.Range(1.15f, 1.7f);
        float aspect = directional
            ? Random.Range(1.05f, 1.35f)
            : Random.Range(0.82f, 1.22f);

        ActivateSlot(
            ground.point + ground.normal * SurfaceOffset,
            rotation,
            new Vector2(
                size * aspect * LargeDecalScale,
                size / aspect * LargeDecalScale),
            largeAtlas,
            LargeAtlasColumns,
            LargeAtlasRows,
            primaryVariant,
            Random.Range(0.76f, 0.92f),
            Random.Range(18f, 25f));

        if (Random.value > AccentChance)
            return;

        Vector3 surfaceRight = rotation * Vector3.right;
        Vector3 surfaceUp = rotation * Vector3.up;
        float angle = Random.Range(0f, Mathf.PI * 2f);
        float distance = Random.Range(0.38f, 0.68f);
        Vector3 accentOffset =
            (surfaceRight * Mathf.Cos(angle) +
             surfaceUp * Mathf.Sin(angle)) * distance;
        Quaternion accentRotation =
            Quaternion.AngleAxis(Random.Range(0f, 360f), ground.normal) *
            Quaternion.FromToRotation(Vector3.forward, ground.normal);
        float accentSize = Random.Range(0.38f, 0.68f);

        ActivateSlot(
            ground.point +
            accentOffset +
            ground.normal * (SurfaceOffset + 0.003f),
            accentRotation,
            new Vector2(
                accentSize * Random.Range(0.85f, 1.2f),
                accentSize),
            smallAtlas,
            SmallAtlasColumns,
            SmallAtlasRows,
            SmallAtlasPrimaryVariantCount + NextAccentVariant(),
            Random.Range(0.58f, 0.76f),
            Random.Range(15f, 22f));
    }

    void SpawnSmall(Vector3 hitPosition, Vector3 hitDirection)
    {
        if (!TryFindGround(hitPosition, out RaycastHit ground))
            return;

        Quaternion rotation = BuildRotation(
            ground.normal,
            hitDirection);
        float splashSize = Random.Range(0.28f, 0.48f);
        ActivateSlot(
            ground.point + ground.normal * SurfaceOffset,
            rotation,
            new Vector2(
                splashSize * Random.Range(0.75f, 1.35f),
                splashSize),
            smallAtlas,
            SmallAtlasColumns,
            SmallAtlasRows,
            SmallAtlasPrimaryVariantCount + NextAccentVariant(),
            Random.Range(0.62f, 0.8f),
            Random.Range(12f, 18f));
    }

    bool TryFindGround(Vector3 position, out RaycastHit ground)
    {
        Vector3 rayOrigin = position + Vector3.up * RayStartHeight;

        if (groundMask != 0 &&
            TryFindGroundInMask(rayOrigin, groundMask, out ground))
        {
            return true;
        }

        return TryFindGroundInMask(
            rayOrigin,
            Physics.DefaultRaycastLayers,
            out ground);
    }

    static bool TryFindGroundInMask(
        Vector3 rayOrigin,
        int layerMask,
        out RaycastHit ground)
    {
        int hitCount = Physics.RaycastNonAlloc(
            rayOrigin,
            Vector3.down,
            GroundHits,
            RayDistance,
            layerMask,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        int nearestIndex = -1;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit candidate = GroundHits[index];
            if (candidate.collider == null ||
                candidate.normal.y < 0.35f ||
                candidate.collider.GetComponentInParent<EnemyController>() !=
                null)
            {
                continue;
            }

            if (candidate.distance >= nearestDistance)
                continue;

            nearestDistance = candidate.distance;
            nearestIndex = index;
        }

        if (nearestIndex >= 0)
        {
            ground = GroundHits[nearestIndex];
            return true;
        }

        ground = default;
        return false;
    }

    void ActivateSlot(
        Vector3 position,
        Quaternion rotation,
        Vector2 size,
        Texture2D atlas,
        int atlasColumns,
        int atlasRows,
        int atlasIndex,
        float opacity,
        float holdSeconds)
    {
        DecalSlot slot = slots[nextSlot];
        nextSlot = (nextSlot + 1) % slots.Count;

        slot.Transform.SetPositionAndRotation(position, rotation);
        slot.Transform.localScale = new Vector3(
            size.x * DecalScaleMultiplier,
            size.y * DecalScaleMultiplier,
            1f);

        int column = atlasIndex % atlasColumns;
        int rowFromTop = atlasIndex / atlasColumns;
        float tileWidth = 1f / atlasColumns;
        float tileHeight = 1f / atlasRows;
        float offsetY = (atlasRows - 1 - rowFromTop) * tileHeight;

        slot.Properties.Clear();
        slot.Properties.SetTexture(BaseMapId, atlas);
        slot.Properties.SetVector(
            AtlasStId,
            new Vector4(
                tileWidth,
                tileHeight,
                column * tileWidth,
                offsetY));
        slot.Properties.SetColor(
            TintId,
            new Color(
                Random.Range(0.82f, 1.08f),
                Random.Range(0.72f, 0.94f),
                Random.Range(0.68f, 0.9f),
                1f));
        slot.Properties.SetFloat(OpacityId, opacity);
        slot.Renderer.SetPropertyBlock(slot.Properties);

        slot.BaseOpacity = opacity;
        slot.FadeStartsAt = Time.time + holdSeconds;
        slot.ExpiresAt = slot.FadeStartsAt + FadeSeconds;
        slot.GameObject.SetActive(true);
    }

    static Quaternion BuildRotation(
        Vector3 surfaceNormal,
        Vector3 hitDirection)
    {
        Vector3 tangent = Vector3.ProjectOnPlane(
            hitDirection,
            surfaceNormal);
        if (tangent.sqrMagnitude > 0.0001f)
        {
            tangent.Normalize();
            Vector3 localUp =
                Vector3.Cross(surfaceNormal, tangent).normalized;
            Quaternion aligned =
                Quaternion.LookRotation(surfaceNormal, localUp);
            return Quaternion.AngleAxis(
                Random.Range(-16f, 16f),
                surfaceNormal) * aligned;
        }

        return Quaternion.AngleAxis(
            Random.Range(0f, 360f),
            surfaceNormal) *
            Quaternion.FromToRotation(Vector3.forward, surfaceNormal);
    }

    int NextLargeVariant()
    {
        if (largeShuffleCursor >= largeShuffleBag.Length)
        {
            FillAndShuffle(largeShuffleBag, 0);
            largeShuffleCursor = 0;
        }

        return largeShuffleBag[largeShuffleCursor++];
    }

    int NextAccentVariant()
    {
        if (accentShuffleCursor >= accentShuffleBag.Length)
        {
            FillAndShuffle(accentShuffleBag, 0);
            accentShuffleCursor = 0;
        }

        return accentShuffleBag[accentShuffleCursor++];
    }

    static void FillAndShuffle(int[] bag, int firstValue)
    {
        for (int index = 0; index < bag.Length; index++)
            bag[index] = firstValue + index;

        for (int index = bag.Length - 1; index > 0; index--)
        {
            int swapIndex = Random.Range(0, index + 1);
            (bag[index], bag[swapIndex]) =
                (bag[swapIndex], bag[index]);
        }
    }

    DecalSlot CreateSlot(int index)
    {
        GameObject decal = new($"BloodDecal_{index:00}");
        decal.transform.SetParent(transform, false);

        MeshFilter filter = decal.AddComponent<MeshFilter>();
        filter.sharedMesh = sharedQuad;

        MeshRenderer renderer = decal.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = sharedMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.allowOcclusionWhenDynamic = false;
        renderer.sortingOrder = 4;

        decal.SetActive(false);
        return new DecalSlot
        {
            GameObject = decal,
            Transform = decal.transform,
            Renderer = renderer,
            Properties = new MaterialPropertyBlock(),
        };
    }

    static Mesh CreateQuadMesh()
    {
        Mesh mesh = new()
        {
            name = "BloodDecalQuad",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            },
            triangles = new[]
            {
                0, 1, 2,
                0, 2, 3,
            },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
