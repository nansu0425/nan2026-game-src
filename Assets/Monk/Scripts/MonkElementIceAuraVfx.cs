using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Persistent visual indicator for the Monk's Ice element. A thin copy of
/// each body skinned mesh reveals irregular sky-blue frost patches while foot
/// mist and suspended motes keep the element readable at gameplay distance.
/// Weapon renderers are deliberately excluded.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(524)]
[AddComponentMenu("NAN2026/VFX/Monk Element Ice Aura")]
public sealed class MonkElementIceAuraVfx : MonoBehaviour
{
    [Header("Reused Ice Assets")]
    [SerializeField] Texture2D noiseTexture;
    [SerializeField] Shader frostShader;
    [SerializeField] Shader mistShader;
    [SerializeField] Shader sparkShader;

    [Header("Palette")]
    [SerializeField, ColorUsage(true, true)]
    Color surfaceColor = new(1.05f, 1.14f, 1.26f, 1f);
    [SerializeField, ColorUsage(true, true)]
    Color edgeColor = new(1.3f, 1.65f, 2.25f, 1f);
    [SerializeField, ColorUsage(true, true)]
    Color mistColor = new(0.58f, 0.88f, 1.12f, 1f);
    [SerializeField, ColorUsage(true, true)]
    Color moteColor = new(0.72f, 0.94f, 1.2f, 1f);

    const string FrostShellPrefix = "VFX_MonkIceElementFrostShell_";
    const string MistObjectName = "VFX_MonkIceElementFootMist";
    const string MoteObjectName = "VFX_MonkIceElementFrostMotes";

    static readonly int PulseId = Shader.PropertyToID("_Pulse");

    readonly List<FrostShellBinding> frostShells = new();

    MonkElementSelection elementSelection;
    Animator characterAnimator;
    Transform hips;
    Transform leftFoot;
    Transform rightFoot;
    Material frostMaterial;
    Material mistMaterial;
    Material moteMaterial;
    ParticleSystem mistParticles;
    ParticleSystem moteParticles;
    bool auraActive;
    bool subscribed;

    public Texture2D NoiseTexture => noiseTexture;
    public Shader FrostShader => frostShader;
    public Shader MistShader => mistShader;
    public Shader SparkShader => sparkShader;
    public Color SurfaceColor => surfaceColor;
    public Color EdgeColor => edgeColor;
    public Color MistColor => mistColor;
    public Color MoteColor => moteColor;
    public bool IsAuraActive => auraActive;
    public int ActivationCount { get; private set; }
    public int FrostShellRendererCount => frostShells.Count;
    public int VisibleFrostShellCount
    {
        get
        {
            int count = 0;
            for (int index = 0; index < frostShells.Count; index++)
            {
                Renderer shell = frostShells[index].Shell;
                if (shell != null &&
                    shell.enabled &&
                    shell.gameObject.activeInHierarchy)
                {
                    count++;
                }
            }
            return count;
        }
    }
    public int MistParticleCount =>
        mistParticles != null ? mistParticles.particleCount : 0;
    public int MoteParticleCount =>
        moteParticles != null ? moteParticles.particleCount : 0;
    public bool HasValidAssets =>
        noiseTexture != null &&
        frostShader != null &&
        mistShader != null &&
        sparkShader != null;
    public bool IsRuntimeReady =>
        HasValidAssets &&
        elementSelection != null &&
        characterAnimator != null &&
        frostShells.Count > 0 &&
        mistParticles != null &&
        moteParticles != null;

    public void Configure(
        Texture2D extractedNoiseTexture,
        Shader partialFrostShader,
        Shader iceMistShader,
        Shader iceSparkShader)
    {
        noiseTexture = extractedNoiseTexture;
        frostShader = partialFrostShader;
        mistShader = iceMistShader;
        sparkShader = iceSparkShader;
    }

    void Awake()
    {
        ResolveReferences();
        BuildEffectGraph();
    }

    void OnEnable()
    {
        ResolveReferences();
        Subscribe();
        BuildEffectGraph();
        ApplySelectedElement();
    }

    void OnDisable()
    {
        Unsubscribe();
        Deactivate(true);
    }

    void OnDestroy()
    {
        DestroyFrostShells();
        DestroyRuntimeObject(frostMaterial);
        DestroyRuntimeObject(mistMaterial);
        DestroyRuntimeObject(moteMaterial);
    }

    void LateUpdate()
    {
        if (!auraActive)
            return;

        UpdateFrostShells();
        UpdateFootMistPosition();
    }

    void ResolveReferences()
    {
        if (elementSelection == null)
            elementSelection = GetComponent<MonkElementSelection>();
        if (characterAnimator == null)
            characterAnimator = GetComponentInChildren<Animator>();
        if (characterAnimator == null)
            return;

        hips ??= ResolveBone(
            HumanBodyBones.Hips,
            "mixamorig:Hips");
        leftFoot ??= ResolveBone(
            HumanBodyBones.LeftFoot,
            "mixamorig:LeftFoot");
        rightFoot ??= ResolveBone(
            HumanBodyBones.RightFoot,
            "mixamorig:RightFoot");
    }

    void Subscribe()
    {
        if (subscribed || elementSelection == null)
            return;

        elementSelection.ElementChanged += HandleElementChanged;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (elementSelection != null)
            elementSelection.ElementChanged -= HandleElementChanged;
        subscribed = false;
    }

    void HandleElementChanged(MonkElement previous, MonkElement current)
    {
        if (current == MonkElement.Ice)
            Activate();
        else
            Deactivate(true);
    }

    void ApplySelectedElement()
    {
        if (elementSelection != null &&
            elementSelection.CurrentElement == MonkElement.Ice)
        {
            Activate();
        }
        else
        {
            Deactivate(true);
        }
    }

    void BuildEffectGraph()
    {
        if (!HasValidAssets || characterAnimator == null)
            return;

        BuildMaterials();
        BuildFrostShells();
        BuildMistParticles();
        BuildMoteParticles();
    }

    void BuildMaterials()
    {
        if (frostMaterial == null)
        {
            frostMaterial = new Material(frostShader)
            {
                name = "MI_Monk_IceElement_PartialFrost_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            frostMaterial.SetTexture("_NoiseMap", noiseTexture);
            frostMaterial.SetColor("_IceColor", surfaceColor);
            frostMaterial.SetColor(
                "_DeepColor",
                new Color(0.22f, 0.5f, 0.7f, 1f));
            frostMaterial.SetColor("_EdgeColor", edgeColor);
            frostMaterial.SetFloat("_Opacity", 0.94f);
            frostMaterial.SetFloat("_PatchScale", 1.65f);
            frostMaterial.SetFloat("_DetailScale", 5.1f);
            frostMaterial.SetFloat("_PatchThreshold", 0.51f);
            frostMaterial.SetFloat("_PatchSoftness", 0.09f);
            frostMaterial.SetFloat("_ShellOffset", 0.0035f);
        }

        if (mistMaterial == null)
        {
            mistMaterial = new Material(mistShader)
            {
                name = "MI_Monk_IceElement_Mist_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            mistMaterial.SetTexture("_NoiseMap", noiseTexture);
            mistMaterial.SetColor("_TintColor", mistColor);
            mistMaterial.SetFloat("_Intensity", 1.25f);
            mistMaterial.SetFloat("_Opacity", 0.46f);
        }

        if (moteMaterial == null)
        {
            moteMaterial = new Material(sparkShader)
            {
                name = "MI_Monk_IceElement_Motes_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            moteMaterial.SetColor("_TintColor", moteColor);
            moteMaterial.SetFloat("_Intensity", 1.8f);
        }
    }

    void BuildFrostShells()
    {
        if (frostShells.Count > 0 || frostMaterial == null)
            return;

        SkinnedMeshRenderer[] sources =
            characterAnimator.GetComponentsInChildren<
                SkinnedMeshRenderer>(true);
        for (int index = 0; index < sources.Length; index++)
        {
            SkinnedMeshRenderer source = sources[index];
            if (!IsEligibleBodyRenderer(source))
                continue;

            GameObject shellObject = new(FrostShellPrefix + source.name)
            {
                hideFlags = HideFlags.DontSave,
                layer = source.gameObject.layer,
            };
            Transform shellTransform = shellObject.transform;
            CopySiblingTransform(source.transform, shellTransform);

            SkinnedMeshRenderer shell =
                shellObject.AddComponent<SkinnedMeshRenderer>();
            shell.sharedMesh = source.sharedMesh;
            shell.rootBone = source.rootBone;
            shell.bones = source.bones;
            shell.localBounds = source.localBounds;
            shell.quality = source.quality;
            shell.updateWhenOffscreen = source.updateWhenOffscreen;
            shell.shadowCastingMode = ShadowCastingMode.Off;
            shell.receiveShadows = false;
            shell.lightProbeUsage = LightProbeUsage.Off;
            shell.reflectionProbeUsage = ReflectionProbeUsage.Off;
            shell.renderingLayerMask = source.renderingLayerMask;
            shell.sharedMaterials = CreateMaterialArray(
                frostMaterial,
                source.sharedMesh.subMeshCount);
            shell.enabled = false;

            frostShells.Add(new FrostShellBinding(
                source,
                shell,
                shellObject));
        }
    }

    bool IsEligibleBodyRenderer(SkinnedMeshRenderer source)
    {
        if (source == null ||
            source.sharedMesh == null ||
            source.sharedMaterial == null ||
            source.GetComponent<ParticleSystem>() != null)
        {
            return false;
        }

        for (Transform current = source.transform;
             current != null;
             current = current.parent)
        {
            string objectName = current.gameObject.name;
            if (objectName.StartsWith(
                    FrostShellPrefix,
                    StringComparison.Ordinal) ||
                ContainsIgnoreCase(objectName, "staff") ||
                ContainsIgnoreCase(objectName, "weapon") ||
                ContainsIgnoreCase(objectName, "sword") ||
                ContainsIgnoreCase(objectName, "trail") ||
                ContainsIgnoreCase(objectName, "effect") ||
                ContainsIgnoreCase(objectName, "vfx"))
            {
                return false;
            }

            if (current == transform)
                break;
        }
        return true;
    }

    void UpdateFrostShells()
    {
        float pulse = 0.92f + Mathf.Sin(Time.time * 1.7f) * 0.08f;

        for (int index = 0; index < frostShells.Count; index++)
        {
            FrostShellBinding binding = frostShells[index];
            if (binding.Shell == null)
                continue;

            binding.SynchronizeTransformAndPose();
            bool sourceVisible =
                binding.Source != null &&
                binding.Source.enabled &&
                binding.Source.gameObject.activeInHierarchy;
            binding.Shell.enabled = auraActive && sourceVisible;
            if (!binding.Shell.enabled)
                continue;

            MaterialPropertyBlock block = binding.PropertyBlock;
            block.Clear();
            block.SetFloat(PulseId, pulse);
            binding.Shell.SetPropertyBlock(block);
        }
    }

    void BuildMistParticles()
    {
        if (mistParticles != null)
            return;

        GameObject particleObject = new(MistObjectName);
        particleObject.transform.SetParent(transform, false);
        mistParticles = particleObject.AddComponent<ParticleSystem>();
        mistParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = mistParticles.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 1.5f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = 48;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.11f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.62f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.startColor = Color.white;

        ParticleSystem.EmissionModule emission = mistParticles.emission;
        emission.enabled = true;
        emission.rateOverTime = 14f;

        ParticleSystem.ShapeModule shape = mistParticles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.36f;
        shape.radiusThickness = 0.72f;
        shape.rotation = new Vector3(90f, 0f, 0f);

        ParticleSystem.ColorOverLifetimeModule color =
            mistParticles.colorOverLifetime;
        color.enabled = true;
        color.color = BuildMistGradient();

        ParticleSystem.SizeOverLifetimeModule size =
            mistParticles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.35f),
                new Keyframe(0.25f, 1f),
                new Keyframe(1f, 1.45f)));

        ParticleSystem.NoiseModule noise = mistParticles.noise;
        noise.enabled = true;
        noise.strength = new ParticleSystem.MinMaxCurve(0.05f, 0.14f);
        noise.frequency = 0.38f;
        noise.scrollSpeed = 0.08f;
        noise.damping = true;

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mistMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortingOrder = 3;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        particleObject.SetActive(true);
    }

    void BuildMoteParticles()
    {
        if (moteParticles != null)
            return;

        GameObject particleObject = new(MoteObjectName);
        particleObject.transform.SetParent(transform, false);
        particleObject.transform.localPosition = new Vector3(0f, 0.9f, 0f);
        moteParticles = particleObject.AddComponent<ParticleSystem>();
        moteParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = moteParticles.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 1.6f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = 64;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.015f, 0.08f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.065f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.startColor = Color.white;

        ParticleSystem.EmissionModule emission = moteParticles.emission;
        emission.enabled = true;
        emission.rateOverTime = 17f;

        ParticleSystem.ShapeModule shape = moteParticles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(0.95f, 1.65f, 0.68f);

        ParticleSystem.ColorOverLifetimeModule color =
            moteParticles.colorOverLifetime;
        color.enabled = true;
        color.color = BuildMoteGradient();

        ParticleSystem.VelocityOverLifetimeModule velocity =
            moteParticles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.y = new ParticleSystem.MinMaxCurve(-0.035f);

        ParticleSystem.NoiseModule noise = moteParticles.noise;
        noise.enabled = true;
        noise.strength = new ParticleSystem.MinMaxCurve(0.04f, 0.13f);
        noise.frequency = 0.46f;
        noise.scrollSpeed = 0.12f;
        noise.damping = true;

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = moteMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortingOrder = 4;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        particleObject.SetActive(true);
    }

    void Activate()
    {
        BuildEffectGraph();
        if (auraActive || !IsRuntimeReady)
            return;

        auraActive = true;
        UpdateFrostShells();
        UpdateFootMistPosition();
        mistParticles.Play(true);
        moteParticles.Play(true);
        ActivationCount++;
    }

    void Deactivate(bool clearParticles)
    {
        auraActive = false;
        SetFrostShellsEnabled(false);
        StopParticles(mistParticles, clearParticles);
        StopParticles(moteParticles, clearParticles);
    }

    void SetFrostShellsEnabled(bool enabled)
    {
        for (int index = 0; index < frostShells.Count; index++)
        {
            if (frostShells[index].Shell != null)
                frostShells[index].Shell.enabled = enabled;
        }
    }

    void DestroyFrostShells()
    {
        for (int index = 0; index < frostShells.Count; index++)
            DestroyRuntimeObject(frostShells[index].GameObject);
        frostShells.Clear();
    }

    void UpdateFootMistPosition()
    {
        if (mistParticles == null)
            return;

        Vector3 position;
        if (leftFoot != null && rightFoot != null)
            position = (leftFoot.position + rightFoot.position) * 0.5f;
        else if (hips != null)
            position = hips.position - Vector3.up * 0.85f;
        else
            position = transform.position;
        mistParticles.transform.position = position + Vector3.up * 0.045f;
    }

    Transform ResolveBone(HumanBodyBones boneId, string fallbackName)
    {
        if (characterAnimator == null)
            return null;

        Transform bone = characterAnimator.isHuman
            ? characterAnimator.GetBoneTransform(boneId)
            : null;
        return bone != null
            ? bone
            : FindDescendantByName(characterAnimator.transform, fallbackName);
    }

    static Material[] CreateMaterialArray(Material material, int count)
    {
        int safeCount = Mathf.Max(1, count);
        Material[] materials = new Material[safeCount];
        for (int index = 0; index < safeCount; index++)
            materials[index] = material;
        return materials;
    }

    static void CopySiblingTransform(Transform source, Transform target)
    {
        target.SetParent(source.parent, false);
        target.localPosition = source.localPosition;
        target.localRotation = source.localRotation;
        target.localScale = source.localScale;
    }

    static bool ContainsIgnoreCase(string value, string search)
    {
        return value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static Gradient BuildMistGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.76f, 0.95f, 1f), 0f),
                new GradientColorKey(new Color(0.36f, 0.7f, 0.9f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.62f, 0.18f),
                new GradientAlphaKey(0.34f, 0.72f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }

    static Gradient BuildMoteGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.55f, 0.86f, 1f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.14f),
                new GradientAlphaKey(0.82f, 0.72f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }

    static void StopParticles(
        ParticleSystem particles,
        bool clearParticles)
    {
        if (particles == null)
            return;
        particles.Stop(
            true,
            clearParticles
                ? ParticleSystemStopBehavior.StopEmittingAndClear
                : ParticleSystemStopBehavior.StopEmitting);
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root == null)
            return null;
        Transform[] descendants =
            root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < descendants.Length; index++)
        {
            if (descendants[index].name == objectName)
                return descendants[index];
        }
        return null;
    }

    static void DestroyRuntimeObject(UnityEngine.Object runtimeObject)
    {
        if (runtimeObject == null)
            return;
        if (Application.isPlaying)
            Destroy(runtimeObject);
        else
            DestroyImmediate(runtimeObject);
    }

    sealed class FrostShellBinding
    {
        public FrostShellBinding(
            SkinnedMeshRenderer source,
            SkinnedMeshRenderer shell,
            GameObject gameObject)
        {
            Source = source;
            Shell = shell;
            GameObject = gameObject;
            PropertyBlock = new MaterialPropertyBlock();
        }

        public SkinnedMeshRenderer Source { get; }
        public SkinnedMeshRenderer Shell { get; }
        public GameObject GameObject { get; }
        public MaterialPropertyBlock PropertyBlock { get; }

        public void SynchronizeTransformAndPose()
        {
            if (Source == null || Shell == null)
                return;

            CopySiblingTransform(Source.transform, Shell.transform);
            if (Source.sharedMesh == null)
                return;

            int blendShapeCount = Source.sharedMesh.blendShapeCount;
            for (int index = 0; index < blendShapeCount; index++)
            {
                Shell.SetBlendShapeWeight(
                    index,
                    Source.GetBlendShapeWeight(index));
            }
        }
    }
}
