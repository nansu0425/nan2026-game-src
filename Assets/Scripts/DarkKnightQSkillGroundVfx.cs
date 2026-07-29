using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Q(AS_HK_Combo5) 초반에 공중의 붉은 리본들이 움직이는 3D 검의 중앙으로
/// 빨려 들어가는 charge-up 효과를 그린다.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(521)]
public sealed class DarkKnightQSkillGroundVfx : MonoBehaviour
{
    const string ShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkQChargeRibbon";
    const string TextureResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_QChargeInwardEnergy";
    const string SwordGlowShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkSwordGlowShell";

    [Header("AS_HK_Combo5 normalized timing")]
    [SerializeField, Min(0)] int skillAttackIndex = 1;
    [SerializeField, Range(0.01f, 0.99f)]
    float chargeEndNormalized = 20f / 70f;
    [SerializeField, Range(0.01f, 0.99f)]
    float swordGlowStartNormalized = 20f / 70f;
    [SerializeField, Range(0.01f, 1f)]
    float swordGlowEndNormalized = 36.5f / 70f;

    [Header("3D converging ribbons")]
    [SerializeField, Range(4, 32)] int ribbonCount = 20;
    [SerializeField, Range(6, 24)] int ribbonSegments = 14;
    [SerializeField, Min(0.5f)] float outerRadius = 8f;
    [SerializeField, Range(0.05f, 0.65f)]
    float normalizedTailLength = 0.3f;
    [SerializeField, Min(0.005f)] float outerWidth = 0.03f;
    [SerializeField, Min(0.01f)] float centerWidth = 0.09f;
    [SerializeField, Range(0.05f, 1.5f)] float curveAmount = 0.72f;
    [SerializeField, Range(0f, 0.95f)]
    float ribbonStartProgressSpread = 0.18f;

    [Header("Emissive red")]
    [SerializeField, ColorUsage(true, true)]
    Color emissionColor = new(4f, 0f, 0f, 1f);
    [SerializeField, Range(0.1f, 12f)] float emissionIntensity = 4f;

    [Header("Sword convergence glow")]
    [SerializeField, Range(0f, 1f)] float swordBaseTintStrength = 0.72f;
    [SerializeField, Range(0f, 12f)] float swordGlowEmissionIntensity = 5f;
    [SerializeField, Min(1f)] float swordGlowZScale = 2f;
    [SerializeField, Range(0f, 1f)] float swordGlowShellOpacity = 0.42f;

    [Header("Sword target")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField] Vector3 swordCenterLocalPosition = new(0f, 0f, 0.57f);

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    Transform sword;
    Camera targetCamera;
    GameObject ribbonObject;
    Mesh ribbonMesh;
    MeshRenderer ribbonRenderer;
    Material ribbonMaterial;
    Material swordGlowShellMaterial;
    RibbonPath[] paths;
    Vector3[] vertices;
    Vector2[] uvs;
    Color[] colors;
    int[] indices;
    bool effectActive;
    bool wasQAttacking;
    bool swordGlowActive;
    readonly List<SwordMaterialState> swordMaterialStates = new();
    readonly List<GameObject> swordGlowShellObjects = new();
    readonly List<MeshRenderer> swordGlowShellRenderers = new();

    static readonly Color SwordGlowDarkRed =
        new(0.18f, 0f, 0f, 1f);
    static readonly Color SwordGlowBrightRed =
        new(1f, 0f, 0f, 1f);
    static readonly Color SwordGlowHotRed =
        new(4f, 0f, 0f, 1f);

    struct RibbonPath
    {
        public Vector3 Start;
        public Vector3 ControlA;
        public Vector3 ControlB;
        public Vector3 End;
        public float Delay;
        public float WidthScale;
    }

    sealed class SwordMaterialState
    {
        public Material Material;
        public bool HasBaseColor;
        public bool HasLegacyColor;
        public bool HasEmissionColor;
        public Color BaseColor;
        public Color LegacyColor;
        public Color EmissionColor;
    }

    public float ChargeEndNormalized =>
        chargeEndNormalized;
    public float SwordGlowStartNormalized =>
        swordGlowStartNormalized;
    public float SwordGlowEndNormalized =>
        swordGlowEndNormalized;
    public bool IsChargeEffectActive => effectActive;
    public bool IsSwordGlowActive => swordGlowActive;

    void OnValidate()
    {
        chargeEndNormalized =
            Mathf.Clamp(
                chargeEndNormalized,
                0.01f,
                0.99f);
        swordGlowStartNormalized =
            Mathf.Clamp(
                swordGlowStartNormalized,
                0.01f,
                0.99f);
        swordGlowEndNormalized =
            Mathf.Clamp(
                swordGlowEndNormalized,
                swordGlowStartNormalized + 0.001f,
                1f);
        ribbonStartProgressSpread =
            Mathf.Clamp(
                ribbonStartProgressSpread,
                0f,
                0.95f);
    }

    void Awake()
    {
        attackSource = GetComponentInParent<MannyMarkerSyncedLocomotion>();
        playerController = GetComponentInParent<WebGLTestPlayerController>();
        sword = FindDescendantByName(transform.root, swordObjectName);
        PrepareSwordMaterials();
        CreateRuntimeObjects();
    }

    void OnEnable()
    {
        StopEffect();
        StopSwordGlow();
    }

    void OnDisable()
    {
        StopEffect();
        if (swordGlowActive)
        {
            swordGlowActive = false;
            RestoreSwordMaterials();
        }
    }

    void LateUpdate()
    {
        if (!Application.isPlaying)
            return;

        if (attackSource == null || ribbonMesh == null)
            return;

        bool qAttacking = attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == skillAttackIndex;
        if (qAttacking && !wasQAttacking)
        {
            StopSwordGlow();
            BeginEffect();
        }

        if (!qAttacking)
        {
            StopEffect();
            StopSwordGlow();
            wasQAttacking = false;
            return;
        }

        float normalizedTime =
            attackSource.AttackNormalizedTime;
        if (normalizedTime >= chargeEndNormalized)
            StopEffect();
        else
            UpdateRibbonMesh(normalizedTime);

        UpdateSwordGlow(normalizedTime);

        wasQAttacking = true;
    }

    void OnDestroy()
    {
        RestoreSwordMaterials();
        if (ribbonMaterial != null)
            Destroy(ribbonMaterial);
        if (swordGlowShellMaterial != null)
            Destroy(swordGlowShellMaterial);
        foreach (GameObject shellObject in swordGlowShellObjects)
        {
            if (shellObject != null)
                Destroy(shellObject);
        }
        if (ribbonMesh != null)
            Destroy(ribbonMesh);
        if (ribbonObject != null)
            Destroy(ribbonObject);
    }

    void PrepareSwordMaterials()
    {
        if (sword == null)
            return;

        foreach (Renderer swordRenderer in
                 sword.GetComponentsInChildren<Renderer>(true))
        {
            // renderer.materials creates runtime-only copies, so the source
            // sword material asset is never modified.
            foreach (Material material in swordRenderer.materials)
            {
                if (material == null)
                    continue;

                SwordMaterialState state = new()
                {
                    Material = material,
                    HasBaseColor = material.HasProperty("_BaseColor"),
                    HasLegacyColor = material.HasProperty("_Color"),
                    HasEmissionColor = material.HasProperty("_EmissionColor")
                };
                if (state.HasBaseColor)
                    state.BaseColor = material.GetColor("_BaseColor");
                if (state.HasLegacyColor)
                    state.LegacyColor = material.GetColor("_Color");
                if (state.HasEmissionColor)
                {
                    state.EmissionColor = material.GetColor("_EmissionColor");
                    material.EnableKeyword("_EMISSION");
                }
                swordMaterialStates.Add(state);
            }
        }
    }

    void UpdateSwordGlow(float attackNormalizedTime)
    {
        float start = Mathf.Clamp01(
            swordGlowStartNormalized);
        float end = Mathf.Clamp(
            swordGlowEndNormalized,
            start + 0.001f,
            1f);
        if (attackNormalizedTime < start ||
            attackNormalizedTime >= end)
        {
            StopSwordGlow();
            return;
        }

        swordGlowActive = true;
        float normalized =
            Mathf.InverseLerp(
                start,
                end,
                attackNormalizedTime);
        ApplySwordGlow(normalized);
    }

    void StopSwordGlow()
    {
        if (!swordGlowActive)
            return;

        swordGlowActive = false;
        RestoreSwordMaterials();
    }

    void ApplySwordGlow(float normalized)
    {
        Color paletteColor = normalized < 0.18f
            ? Color.Lerp(
                SwordGlowDarkRed,
                SwordGlowHotRed,
                normalized / 0.18f)
            : Color.Lerp(
                SwordGlowHotRed,
                SwordGlowBrightRed,
                (normalized - 0.18f) / 0.82f);
        float fade = 1f - Mathf.SmoothStep(0.52f, 1f, normalized);
        float tintWeight = swordBaseTintStrength * fade;
        Color baseTint = new(
            Mathf.Clamp01(paletteColor.r),
            0f,
            0f,
            1f);

        foreach (SwordMaterialState state in swordMaterialStates)
        {
            if (state.Material == null)
                continue;

            if (state.HasBaseColor)
            {
                Color tinted = Color.Lerp(
                    state.BaseColor,
                    baseTint,
                    tintWeight);
                tinted.a = state.BaseColor.a;
                state.Material.SetColor("_BaseColor", tinted);
            }
            if (state.HasLegacyColor)
            {
                Color tinted = Color.Lerp(
                    state.LegacyColor,
                    baseTint,
                    tintWeight);
                tinted.a = state.LegacyColor.a;
                state.Material.SetColor("_Color", tinted);
            }
            if (state.HasEmissionColor)
            {
                state.Material.SetColor(
                    "_EmissionColor",
                    state.EmissionColor +
                    SwordGlowHotRed *
                    swordGlowEmissionIntensity * fade);
            }
        }

        if (swordGlowShellMaterial != null)
        {
            swordGlowShellMaterial.SetFloat(
                "_Opacity",
                swordGlowShellOpacity * fade);
            foreach (MeshRenderer shellRenderer in swordGlowShellRenderers)
            {
                if (shellRenderer != null)
                    shellRenderer.enabled = fade > 0.001f;
            }
        }
    }

    void RestoreSwordMaterials()
    {
        foreach (SwordMaterialState state in swordMaterialStates)
        {
            if (state.Material == null)
                continue;
            if (state.HasBaseColor)
                state.Material.SetColor("_BaseColor", state.BaseColor);
            if (state.HasLegacyColor)
                state.Material.SetColor("_Color", state.LegacyColor);
            if (state.HasEmissionColor)
                state.Material.SetColor("_EmissionColor", state.EmissionColor);
        }
        if (swordGlowShellMaterial != null)
            swordGlowShellMaterial.SetFloat("_Opacity", 0f);
        foreach (MeshRenderer shellRenderer in swordGlowShellRenderers)
        {
            if (shellRenderer != null)
                shellRenderer.enabled = false;
        }
    }

    void CreateRuntimeObjects()
    {
        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        Shader swordGlowShader = Resources.Load<Shader>(
            SwordGlowShaderResourcePath);
        Texture2D texture = Resources.Load<Texture2D>(TextureResourcePath);
        if (shader == null || swordGlowShader == null || texture == null)
        {
            Debug.LogError("Q charge ribbon resources are missing.", this);
            enabled = false;
            return;
        }

        ribbonMaterial = new Material(shader)
        {
            name = "MI_DarkQChargeRibbon_Runtime",
            renderQueue = 3010
        };
        ribbonMaterial.SetTexture("_MainTex", texture);
        ribbonMaterial.SetColor("_EmissionColor", emissionColor);
        ribbonMaterial.SetFloat("_EmissionIntensity", emissionIntensity);

        CreateSwordGlowShell(swordGlowShader);

        ribbonObject = new GameObject("DarkKnightQChargeRibbons");
        // 발동 순간의 월드 위치에 남아 있도록 캐릭터의 자식으로 두지 않는다.
        ribbonObject.transform.SetParent(null, false);
        MeshFilter filter = ribbonObject.AddComponent<MeshFilter>();
        ribbonRenderer = ribbonObject.AddComponent<MeshRenderer>();
        ribbonMesh = new Mesh
        {
            name = "DarkQChargeRibbons_RuntimeMesh",
            indexFormat = IndexFormat.UInt16
        };
        ribbonMesh.MarkDynamic();
        filter.sharedMesh = ribbonMesh;
        ribbonRenderer.sharedMaterial = ribbonMaterial;
        ribbonRenderer.shadowCastingMode = ShadowCastingMode.Off;
        ribbonRenderer.receiveShadows = false;
        ribbonRenderer.lightProbeUsage = LightProbeUsage.Off;
        ribbonRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        ribbonRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        ribbonRenderer.sortingOrder = 15;
        ribbonRenderer.enabled = false;
        AllocateMeshBuffers();
    }

    void CreateSwordGlowShell(Shader shader)
    {
        if (sword == null)
            return;

        swordGlowShellMaterial = new Material(shader)
        {
            name = "MI_DarkSwordGlowShell_Runtime",
            renderQueue = 3020
        };
        swordGlowShellMaterial.SetColor("_EmissionColor", SwordGlowHotRed);
        swordGlowShellMaterial.SetFloat(
            "_EmissionIntensity",
            swordGlowEmissionIntensity);
        swordGlowShellMaterial.SetFloat("_Opacity", 0f);

        MeshRenderer[] sourceRenderers =
            sword.GetComponentsInChildren<MeshRenderer>(true);
        foreach (MeshRenderer sourceRenderer in sourceRenderers)
        {
            MeshFilter sourceFilter = sourceRenderer.GetComponent<MeshFilter>();
            if (sourceFilter == null || sourceFilter.sharedMesh == null)
                continue;

            GameObject shellObject = new(
                sourceRenderer.gameObject.name + "_GlowShell");
            Transform shellTransform = shellObject.transform;
            shellTransform.SetParent(sourceRenderer.transform, false);
            shellTransform.localPosition = Vector3.zero;
            shellTransform.localRotation = Quaternion.identity;
            shellTransform.localScale = new Vector3(
                1f,
                1f,
                Mathf.Max(1f, swordGlowZScale));

            MeshFilter shellFilter = shellObject.AddComponent<MeshFilter>();
            shellFilter.sharedMesh = sourceFilter.sharedMesh;
            MeshRenderer shellRenderer =
                shellObject.AddComponent<MeshRenderer>();
            shellRenderer.sharedMaterial = swordGlowShellMaterial;
            shellRenderer.shadowCastingMode = ShadowCastingMode.Off;
            shellRenderer.receiveShadows = false;
            shellRenderer.lightProbeUsage = LightProbeUsage.Off;
            shellRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            shellRenderer.motionVectorGenerationMode =
                MotionVectorGenerationMode.ForceNoMotion;
            shellRenderer.sortingOrder = 18;
            shellRenderer.enabled = false;
            swordGlowShellObjects.Add(shellObject);
            swordGlowShellRenderers.Add(shellRenderer);
        }
    }

    void AllocateMeshBuffers()
    {
        int count = Mathf.Clamp(ribbonCount, 4, 32);
        int segments = Mathf.Clamp(ribbonSegments, 6, 24);
        int rowsPerRibbon = segments + 1;
        vertices = new Vector3[count * rowsPerRibbon * 2];
        uvs = new Vector2[vertices.Length];
        colors = new Color[vertices.Length];
        indices = new int[count * segments * 6];
        paths = new RibbonPath[count];
    }

    void BeginEffect()
    {
        if (sword == null)
            return;

        if (paths == null || paths.Length != Mathf.Clamp(ribbonCount, 4, 32))
            AllocateMeshBuffers();

        Vector3 end = GetSwordCenter();
        int count = paths.Length;
        for (int index = 0; index < count; index++)
        {
            // 검 중앙을 중심으로 한 반지름 outerRadius의 구 표면에서
            // 방향을 균일하게 뽑는다. 수평 원이 아니라 상하좌우 전체 3D다.
            Vector3 radial = Random.onUnitSphere;
            Vector3 start = end + radial * outerRadius;
            Vector3 tangent = Vector3.Cross(radial, Random.onUnitSphere).normalized;
            if (tangent.sqrMagnitude < 0.001f)
                tangent = Vector3.Cross(radial, Vector3.up).normalized;
            Vector3 secondTangent = Vector3.Cross(radial, tangent).normalized;
            float firstCurve = Random.Range(-curveAmount, curveAmount);
            float secondCurve = Random.Range(-curveAmount, curveAmount) * 0.55f;
            paths[index] = new RibbonPath
            {
                Start = start,
                ControlA = Vector3.Lerp(start, end, 0.3f) +
                    tangent * firstCurve +
                    secondTangent * Random.Range(-curveAmount, curveAmount),
                ControlB = Vector3.Lerp(start, end, 0.72f) +
                    tangent * secondCurve +
                    secondTangent * Random.Range(-curveAmount, curveAmount) * 0.55f,
                End = end,
                Delay =
                    Random.Range(
                        0f,
                        ribbonStartProgressSpread),
                WidthScale = Random.Range(0.78f, 1.22f)
            };
        }

        effectActive = true;
        ribbonRenderer.enabled = true;
        UpdateRibbonMesh(0f);
    }

    void UpdateRibbonMesh(float attackNormalizedTime)
    {
        if (!effectActive || paths == null)
            return;

        targetCamera = Camera.main;
        Vector3 cameraPosition = targetCamera != null
            ? targetCamera.transform.position
            : transform.position + Vector3.up * 4f - transform.forward * 6f;
        int segments = Mathf.Clamp(ribbonSegments, 6, 24);
        int rowsPerRibbon = segments + 1;
        float chargeProgress =
            Mathf.Clamp01(
                attackNormalizedTime /
                Mathf.Max(chargeEndNormalized, 0.001f));
        int vertexCount = 0;
        int indexCount = 0;

        for (int pathIndex = 0; pathIndex < paths.Length; pathIndex++)
        {
            RibbonPath path = paths[pathIndex];
            // 애니메이션 중 검이 이동하므로 처음 위치에 고정하지 않고
            // 현재 3D 검 중앙을 매 프레임 종착점으로 사용한다.
            Vector3 currentEnd = GetSwordCenter();
            Vector3 endDelta = currentEnd - path.End;
            path.ControlA += endDelta * 0.2f;
            path.ControlB += endDelta * 0.72f;
            path.End = currentEnd;
            float travelDuration =
                Mathf.Max(0.02f, 1f - path.Delay);
            float rawHead =
                Mathf.Clamp01(
                    (chargeProgress - path.Delay) /
                    travelDuration);
            if (chargeProgress < path.Delay || rawHead <= 0f)
                continue;

            float rawTail = Mathf.Max(0f, rawHead - normalizedTailLength);
            int ribbonVertexStart = vertexCount;
            for (int row = 0; row <= segments; row++)
            {
                float rowT = row / (float)segments;
                float rawT = Mathf.Lerp(rawTail, rawHead, rowT);
                float pathT = EaseIn(rawT);
                Vector3 center = CubicBezier(path, pathT);
                Vector3 tangent = CubicBezierTangent(path, pathT).normalized;
                Vector3 view = (cameraPosition - center).normalized;
                Vector3 side = Vector3.Cross(tangent, view).normalized;
                if (side.sqrMagnitude < 0.001f)
                    side = Vector3.Cross(tangent, Vector3.up).normalized;

                float width = Mathf.Lerp(outerWidth, centerWidth, pathT) *
                    path.WidthScale;
                float tailFade = Mathf.SmoothStep(0f, 1f, rowT);
                float startFade = Mathf.SmoothStep(0f, 0.08f, rawHead);
                Color vertexColor = new(1f, 0f, 0f, tailFade * startFade);
                int left = vertexCount++;
                int right = vertexCount++;
                vertices[left] = center - side * width * 0.5f;
                vertices[right] = center + side * width * 0.5f;
                uvs[left] = new Vector2(0f, rowT);
                uvs[right] = new Vector2(1f, rowT);
                colors[left] = vertexColor;
                colors[right] = vertexColor;
            }

            for (int row = 0; row < segments; row++)
            {
                int nearLeft = ribbonVertexStart + row * 2;
                int nearRight = nearLeft + 1;
                int farLeft = nearLeft + 2;
                int farRight = nearLeft + 3;
                indices[indexCount++] = nearLeft;
                indices[indexCount++] = farLeft;
                indices[indexCount++] = nearRight;
                indices[indexCount++] = nearRight;
                indices[indexCount++] = farLeft;
                indices[indexCount++] = farRight;
            }
        }

        ribbonMesh.Clear(false);
        if (vertexCount == 0 || indexCount == 0)
            return;

        ribbonMesh.SetVertices(vertices, 0, vertexCount);
        ribbonMesh.SetUVs(0, uvs, 0, vertexCount);
        ribbonMesh.SetColors(colors, 0, vertexCount);
        ribbonMesh.SetIndices(indices, 0, indexCount, MeshTopology.Triangles, 0, true);
        ribbonMesh.RecalculateBounds();
    }

    void StopEffect()
    {
        effectActive = false;
        if (ribbonRenderer != null)
            ribbonRenderer.enabled = false;
        if (ribbonMesh != null)
            ribbonMesh.Clear(false);
    }

    Vector3 GetSwordCenter() =>
        sword != null
            ? sword.TransformPoint(swordCenterLocalPosition)
            : transform.position;

    static float EaseIn(float value) =>
        1f - Mathf.Pow(1f - Mathf.Clamp01(value), 2.35f);

    static Vector3 CubicBezier(RibbonPath path, float t)
    {
        float inverse = 1f - t;
        return inverse * inverse * inverse * path.Start +
            3f * inverse * inverse * t * path.ControlA +
            3f * inverse * t * t * path.ControlB +
            t * t * t * path.End;
    }

    static Vector3 CubicBezierTangent(RibbonPath path, float t)
    {
        float inverse = 1f - t;
        return 3f * inverse * inverse * (path.ControlA - path.Start) +
            6f * inverse * t * (path.ControlB - path.ControlA) +
            3f * t * t * (path.End - path.ControlB);
    }

    static Transform FindDescendantByName(Transform root, string objectName)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == objectName)
                return child;
        }
        return null;
    }
}
