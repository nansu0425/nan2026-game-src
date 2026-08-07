using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>Converts normalized Unreal Cascade LOD0 data to Unity ParticleSystem prefabs.</summary>
public static class SevarogCascadeImporter
{
    const string DataPath = "Assets/Editor/SevarogCascadeData.json";
    const string Root = "Assets/VFX/Sevarog/";
    const string MaterialDir = Root + "Materials/Cascade/";
    const string SourcePrefabDir = Root + "Prefabs/Cascade/";
    const string CompositePrefabDir = Root + "Prefabs/";
    const string ParticleLightPath = SourcePrefabDir + "CascadeParticleLight.prefab";
    const float UnrealToUnity = 0.01f;

    static Light particleLightPrefab;

    static readonly Color SoulGreen = new(0.06f, 1.15f, 0.36f, 1f);
    static readonly Color SoulCyan = new(0.08f, 0.85f, 1.15f, 1f);
    static readonly Regex NumberRegex = new(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[Ee][-+]?\d+)?", RegexOptions.Compiled);

    public readonly struct CompositeSet
    {
        public readonly GameObject ambient;
        public readonly GameObject intro;
        public readonly GameObject weapon;
        public readonly GameObject melee;
        public readonly GameObject dash;
        public readonly GameObject siphonCast;
        public readonly GameObject siphonImpact;
        public readonly GameObject siphonFallingHand;
        public readonly GameObject subjugateCharge;
        public readonly GameObject subjugate;
        public readonly GameObject ultimateCharge;
        public readonly GameObject ultimateRelease;

        public CompositeSet(GameObject ambient, GameObject intro,
            GameObject weapon, GameObject melee,
            GameObject dash, GameObject siphonCast, GameObject siphonImpact,
            GameObject siphonFallingHand,
            GameObject subjugateCharge,
            GameObject subjugate, GameObject ultimateCharge,
            GameObject ultimateRelease)
        {
            this.ambient = ambient;
            this.intro = intro;
            this.weapon = weapon;
            this.melee = melee;
            this.dash = dash;
            this.siphonCast = siphonCast;
            this.siphonImpact = siphonImpact;
            this.siphonFallingHand = siphonFallingHand;
            this.subjugateCharge = subjugateCharge;
            this.subjugate = subjugate;
            this.ultimateCharge = ultimateCharge;
            this.ultimateRelease = ultimateRelease;
        }
    }

    [Serializable] sealed class CascadeData { public int systemCount; public int emitterCount; public CascadeSystem[] systems; }
    [Serializable] sealed class CascadeSystem { public string name; public string source; public int emitterCount; public CascadeEmitter[] emitters; }
    [Serializable] sealed class CascadeEmitter { public int index; public string name; public string typeData; public CascadeObject[] objects; }
    [Serializable] sealed class CascadeObject { public string name; public string @class; public CascadeProperty[] properties; }
    [Serializable] sealed class CascadeProperty { public string key; public string value; }

    public static CompositeSet BuildCompositeSet()
    {
        Directory.CreateDirectory(MaterialDir);
        Directory.CreateDirectory(SourcePrefabDir);
        Directory.CreateDirectory(CompositePrefabDir);
        particleLightPrefab = BuildParticleLightPrefab();

        TextAsset source = AssetDatabase.LoadAssetAtPath<TextAsset>(DataPath);
        if (source == null)
            throw new FileNotFoundException("Normalized Cascade data is missing", DataPath);
        CascadeData data = JsonUtility.FromJson<CascadeData>(source.text);
        if (data?.systems == null || data.systems.Length != 35)
            throw new InvalidDataException("Sevarog Cascade manifest must contain all 35 source systems.");

        Dictionary<string, GameObject> systems = new(StringComparer.OrdinalIgnoreCase);
        foreach (CascadeSystem system in data.systems)
            systems[system.name] = BuildSystem(system);

        CompositeSet result = new(
            Composite("FX_Sevarog_Ambient", systems,
                "P_ShadowTrails", "P_SoulStageEmbers"),
            Composite("FX_Sevarog_LevelStart", systems,
                "P_Sevarog_LevelStart"),
            Composite("FX_Sevarog_WeaponTrail", systems,
                "P_SevarogComet"),
            Composite("FX_Sevarog_MeleeImpact", systems,
                "P_Sevarog_Melee_SucessfulImpact"),
            Composite("FX_Sevarog_Dash", systems,
                "P_SevarogSpeedBlur", "P_Sevarog_Relentless_Dustkick", "P_SevarogTrailsDash"),
            Composite("FX_Sevarog_SoulSiphonCast", systems,
                "P_SiphonCasting", "P_SoulCastTrails", "P_SoulSwirls"),
            Composite("FX_Sevarog_SoulSiphonImpact", systems,
                "P_SiphonImpact"),
            CompositeDetached("FX_Sevarog_SoulFallingHand", systems,
                "P_GhostHand"),
            Composite("FX_Sevarog_SubjugateCharge", systems,
                "P_Sub_Cast", "P_SubjugateSwirls"),
            Composite("FX_Sevarog_SubjugateBlast", systems,
                "P_Sevarog_Subjugate_Blast"),
            Composite("FX_Sevarog_UltimateCharge", systems,
                "P_Ult_GreenFlames", "P_UltActivate",
                "P_UltimateLooping"),
            Composite("FX_Sevarog_UltimateRelease", systems,
                "P_SevarogUltTrails", "P_UltDamageTrails",
                "P_UltMeshArc_Expanding", "P_UltSmokeTrail"));

        AssetDatabase.SaveAssets();
        Debug.Log($"[Sevarog FX] Rebuilt {data.systemCount} Cascade systems / {data.emitterCount} LOD0 emitters and 12 composites.");
        return result;
    }

    static GameObject BuildSystem(CascadeSystem system)
    {
        GameObject root = new(system.name);
        foreach (CascadeEmitter emitter in system.emitters)
            BuildEmitter(root.transform, emitter);
        string path = SourcePrefabDir + system.name + ".prefab";
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        UnityEngine.Object.DestroyImmediate(root);
        return prefab;
    }

    static void BuildEmitter(Transform parent, CascadeEmitter emitter)
    {
        CascadeObject required = (emitter.objects ?? Array.Empty<CascadeObject>())
            .FirstOrDefault(item => item.@class == "ParticleModuleRequired");
        CascadeObject spawn = ObjectOf(emitter, "ParticleModuleSpawn");
        // ParticleModuleRequired inherits ParticleModule.bEnabled, but that flag
        // does not disable its owning emitter. Cascade still renders these LODs.
        if (required == null || spawn == null)
            return;

        GameObject go = new($"Emitter {emitter.index:00} - {emitter.name}");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = UnrealVector(
            Vector(required, "EmitterOrigin", Vector3.zero));
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        CascadeObject lifetime = ObjectOf(emitter, "ParticleModuleLifetime");
        CascadeObject size = ObjectOf(emitter, "ParticleModuleSize");
        CascadeObject velocity = ObjectOf(emitter, "ParticleModuleVelocity");
        CascadeObject color = ObjectOf(emitter, "ParticleModuleColor");
        CascadeObject sphere = ObjectOf(emitter, "ParticleModuleLocationPrimitiveSphere");
        CascadeObject cylinder = ObjectOf(emitter, "ParticleModuleLocationPrimitiveCylinder");
        CascadeObject boneSocket = ObjectOf(emitter, "ParticleModuleLocationBoneSocket");
        CascadeObject typeData = emitter.objects?.FirstOrDefault(item => item.name == emitter.typeData);
        bool meshEmitter = typeData?.@class == "ParticleModuleTypeDataMesh";

        (float lifeMin, float lifeMax) = Range(lifetime, "Lifetime", 0.45f, 0.8f);
        (Vector3 sizeMin, Vector3 sizeMax) = VectorRange(size, "StartSize", Vector3.one * 12f, Vector3.one * 22f);
        if (meshEmitter)
        {
            sizeMin = new Vector3(sizeMin.x, sizeMin.z, sizeMin.y);
            sizeMax = new Vector3(sizeMax.x, sizeMax.z, sizeMax.y);
        }
        int loops = Int(required, "EmitterLoops", 0);
        float duration = Float(required, "EmitterDuration", Mathf.Max(0.1f, lifeMax));

        ParticleSystem.MainModule main = ps.main;
        main.duration = Mathf.Max(0.05f, duration);
        main.loop = loops == 0;
        main.playOnAwake = true;
        main.startDelay = Mathf.Max(0f, Float(required, "EmitterDelay", 0f));
        main.simulationSpace = Bool(required, "bUseLocalSpace", false)
            ? ParticleSystemSimulationSpace.Local : ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = 0f;
        main.startSize3D = true;
        // Sprite dimensions are authored in Unreal centimetres. Imported FX meshes
        // have already been converted by the FBX importer, so applying 0.01 a
        // second time made hands/arcs one hundred times too small.
        float sizeScale = meshEmitter ? 1f : UnrealToUnity;
        main.startSizeX = new ParticleSystem.MinMaxCurve(
            sizeMin.x * sizeScale, sizeMax.x * sizeScale);
        main.startSizeY = new ParticleSystem.MinMaxCurve(
            sizeMin.y * sizeScale, sizeMax.y * sizeScale);
        main.startSizeZ = new ParticleSystem.MinMaxCurve(
            sizeMin.z * sizeScale, sizeMax.z * sizeScale);
        main.startColor = StartColorRange(color);
        main.maxParticles = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(16f, Rate(spawn) * Mathf.Max(duration, lifeMax) * 2f + BurstMax(spawn) * 3f)), 16, 512);

        ConfigureEmission(ps, spawn);
        ConfigureSpawnPerDistance(ps, emitter);
        ConfigureVelocity(ps, velocity);
        ConfigureInheritedVelocity(ps, emitter, boneSocket);
        ConfigureSourceMovement(go, emitter);
        ConfigureAcceleration(ps, emitter);
        ConfigurePointAttractor(go, emitter);
        ConfigureShape(ps, sphere, cylinder);
        ConfigureInitialLocation(go, emitter);
        ConfigureLifeModules(ps, emitter, meshEmitter);
        ConfigureParticleLight(ps, emitter, color);
        ConfigureSizeBySpeed(ps, emitter);
        ConfigureRenderer(ps, emitter, required, typeData);
        ConfigureDynamicParameters(ps, emitter);
        ConfigureExactShadowParticleData(
            ps,
            emitter,
            color,
            required);
        ConfigureHdrStartColor(ps, color, required);
        ConfigureMeshRotation(ps, emitter);
        ConfigureCometMovementOrientation(ps);
        ConfigureSubUv(ps, required, emitter);
        ConfigureSocketBinding(go, boneSocket);
    }

    static void ConfigureHdrStartColor(
        ParticleSystem ps,
        CascadeObject color,
        CascadeObject required)
    {
        string materialName = AssetName(Property(required, "Material"));
        if (!materialName.Equals(
                "M_hardSpark_Alpha_GPU_Random",
                StringComparison.OrdinalIgnoreCase) &&
            !materialName.Equals(
                "M_Hotdog_Spark_VLerp_DOF_Rand_Master",
                StringComparison.OrdinalIgnoreCase))
            return;

        (Vector3 minimum, Vector3 maximum) = VectorRange(
            color,
            "StartColor",
            Vector3.one,
            Vector3.one);
        Vector3 scale = new(
            Mathf.Max(1f, Mathf.Abs(minimum.x), Mathf.Abs(maximum.x)),
            Mathf.Max(1f, Mathf.Abs(minimum.y), Mathf.Abs(maximum.y)),
            Mathf.Max(1f, Mathf.Abs(minimum.z), Mathf.Abs(maximum.z)));
        (float alphaMin, float alphaMax) = Range(
            color,
            "StartAlpha",
            1f,
            1f);
        Color minColor = new(
            minimum.x / scale.x,
            minimum.y / scale.y,
            minimum.z / scale.z,
            alphaMin);
        Color maxColor = new(
            maximum.x / scale.x,
            maximum.y / scale.y,
            maximum.z / scale.z,
            alphaMax);
        ParticleSystem.MainModule main = ps.main;
        main.startColor = new ParticleSystem.MinMaxGradient(minColor, maxColor);
        SevarogParticleMaterialProperties properties =
            ps.GetComponent<SevarogParticleMaterialProperties>() ??
            ps.gameObject.AddComponent<SevarogParticleMaterialProperties>();
        properties.Configure(1f, scale);
    }

    static Light BuildParticleLightPrefab()
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(
            ParticleLightPath);
        if (existing != null)
            AssetDatabase.DeleteAsset(ParticleLightPath);

        GameObject root = new("Cascade Particle Light");
        Light light = root.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = Color.white;
        light.intensity = 1f;
        light.range = 1f;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.Auto;
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(
            root,
            ParticleLightPath);
        UnityEngine.Object.DestroyImmediate(root);
        return prefab.GetComponent<Light>();
    }

    static void ConfigureDynamicParameters(
        ParticleSystem ps,
        CascadeEmitter emitter)
    {
        CascadeObject dynamic = ObjectOf(
            emitter,
            "ParticleModuleParameterDynamic");
        if (dynamic == null)
            return;

        ParticleSystem.CustomDataModule custom = ps.customData;
        custom.enabled = true;
        custom.SetMode(
            ParticleSystemCustomData.Custom1,
            ParticleSystemCustomDataMode.Vector);
        bool assigned = false;
        for (int component = 0; component < 4; component++)
        {
            string value = Property(dynamic, $"DynamicParams({component})");
            if (string.IsNullOrEmpty(value))
                continue;
            float[] table = TableValues(value);
            if (table.Length == 0)
                continue;

            int op = NamedInt(value, "Op", 1);
            int entryCount = NamedInt(value, "EntryCount", table.Length);
            int entryStride = NamedInt(value, "EntryStride", 1);
            ParticleSystem.MinMaxCurve curve;
            if (op == 2 && entryCount == 1 && entryStride >= 2)
            {
                curve = new ParticleSystem.MinMaxCurve(
                    table.Min(),
                    table.Max());
            }
            else
            {
                AnimationCurve sampled = SampleCurve(
                    value,
                    0,
                    32,
                    false);
                curve = new ParticleSystem.MinMaxCurve(1f, sampled);
            }
            custom.SetVector(
                ParticleSystemCustomData.Custom1,
                component,
                curve);
            assigned = true;
        }

        if (!assigned)
            return;
        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        List<ParticleSystemVertexStream> streams = new();
        renderer.GetActiveVertexStreams(streams);
        if (renderer.sharedMaterial != null &&
            (renderer.sharedMaterial.name == "M_SoulHand4" ||
             renderer.sharedMaterial.name == "M_UltArc_Expanding") &&
            !streams.Contains(ParticleSystemVertexStream.UV2))
        {
            streams.Add(ParticleSystemVertexStream.UV2);
        }
        if (!streams.Contains(ParticleSystemVertexStream.Custom1XYZW))
        {
            streams.Add(ParticleSystemVertexStream.Custom1XYZW);
            renderer.SetActiveVertexStreams(streams);
        }
    }

    static void ConfigureSourceMovement(
        GameObject emitterObject,
        CascadeEmitter emitter)
    {
        CascadeObject source = ObjectOf(
            emitter,
            "ParticleModuleSourceMovement");
        if (source == null)
            return;

        string value = Property(source, "SourceMovementScale");
        AnimationCurve ueX = SampleVectorCurve(value, 0, 32);
        AnimationCurve ueY = SampleVectorCurve(value, 1, 32);
        AnimationCurve ueZ = SampleVectorCurve(value, 2, 32);
        SevarogParticleSourceMovement movement =
            emitterObject.AddComponent<SevarogParticleSourceMovement>();
        movement.Configure(
            ueX ?? AnimationCurve.Constant(0f, 1f, 1f),
            ueZ ?? AnimationCurve.Constant(0f, 1f, 1f),
            ueY ?? AnimationCurve.Constant(0f, 1f, 1f));
    }

    static void ConfigureExactShadowParticleData(
        ParticleSystem ps,
        CascadeEmitter emitter,
        CascadeObject initialColor,
        CascadeObject required)
    {
        string materialName = AssetName(Property(required, "Material"));
        bool isV1 = materialName.Equals(
            "M_ShadowSwirls_v1",
            StringComparison.OrdinalIgnoreCase);
        bool isV2 = materialName.Equals(
            "M_ShadowSwirls_v2",
            StringComparison.OrdinalIgnoreCase);
        bool isColorSmoke = materialName.Equals(
                "M_ShadowSwirls_v4",
                StringComparison.OrdinalIgnoreCase) ||
            materialName.Equals(
                "M_ShadowSwirls_BrightColors",
                StringComparison.OrdinalIgnoreCase);
        if (!isV1 && !isV2 && !isColorSmoke)
        {
            return;
        }

        (float alphaMin, float alphaMax) = Range(
            initialColor,
            "StartAlpha",
            1f,
            1f);
        float initialAlpha = (alphaMin + alphaMax) * 0.5f;
        CascadeObject absolute = ObjectOf(
            emitter,
            "ParticleModuleColorOverLife");
        AnimationCurve absoluteAlpha = absolute == null
            ? null
            : SampleCurve(
                Property(absolute, "AlphaOverLife"),
                0,
                32,
                false);
        List<AnimationCurve> scales = ObjectsOf(
                emitter,
                "ParticleModuleColorScaleOverLife")
            .Select(item => SampleCurve(
                Property(item, "AlphaScaleOverLife"),
                0,
                32,
                false))
            .Where(curve => curve != null)
            .ToList();
        AnimationCurve[] absoluteRgb = absolute == null
            ? null
            : new[]
            {
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 0, 32),
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 1, 32),
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 2, 32),
            };
        List<AnimationCurve>[] rgbScales =
        {
            new(), new(), new(),
        };
        foreach (CascadeObject scale in ObjectsOf(
                     emitter,
                     "ParticleModuleColorScaleOverLife"))
        {
            string rgbValue = Property(scale, "ColorScaleOverLife");
            for (int axis = 0; axis < 3; axis++)
            {
                AnimationCurve curve = SampleVectorCurve(rgbValue, axis, 32);
                if (curve != null)
                    rgbScales[axis].Add(curve);
            }
        }
        (Vector3 initialRgbMin, Vector3 initialRgbMax) = VectorRange(
            initialColor,
            "StartColor",
            Vector3.one,
            Vector3.one);
        Vector3 initialRgb = (initialRgbMin + initialRgbMax) * 0.5f;

        const int SampleCount = 32;
        Keyframe[] keys = new Keyframe[SampleCount];
        Vector3[] sampledRgb = new Vector3[SampleCount];
        Vector3 colorScale = Vector3.one;
        for (int i = 0; i < SampleCount; i++)
        {
            float time = i / (float)(SampleCount - 1);
            float value = absoluteAlpha?.Evaluate(time) ?? initialAlpha;
            foreach (AnimationCurve curve in scales)
                value *= curve.Evaluate(time);
            keys[i] = new Keyframe(time, value);
            Vector3 rgb = absoluteRgb == null
                ? initialRgb
                : new Vector3(
                    absoluteRgb[0]?.Evaluate(time) ?? 1f,
                    absoluteRgb[1]?.Evaluate(time) ?? 1f,
                    absoluteRgb[2]?.Evaluate(time) ?? 1f);
            for (int axis = 0; axis < 3; axis++)
            {
                float component = rgb[axis];
                foreach (AnimationCurve curve in rgbScales[axis])
                    component *= curve.Evaluate(time);
                rgb[axis] = component;
                colorScale[axis] = Mathf.Max(
                    colorScale[axis],
                    Mathf.Abs(component));
            }
            sampledRgb[i] = rgb;
        }

        float alphaScale = keys.Max(key => key.value);
        if (alphaScale <= 0f)
            alphaScale = 1f;

        ParticleSystem.ColorOverLifetimeModule colorOverLife =
            ps.colorOverLifetime;
        Gradient sourceGradient = colorOverLife.color.gradient;
        const int GradientKeyCount = 8;
        GradientColorKey[] colorKeys =
            new GradientColorKey[GradientKeyCount];
        GradientAlphaKey[] alphaKeys =
            new GradientAlphaKey[GradientKeyCount];
        AnimationCurve alphaCurve = new(keys);
        for (int i = 0; i < GradientKeyCount; i++)
        {
            float time = i / (float)(GradientKeyCount - 1);
            Color sampled = isColorSmoke
                ? new Color(
                    sampledRgb[Mathf.RoundToInt(time * (SampleCount - 1))].x /
                        colorScale.x,
                    sampledRgb[Mathf.RoundToInt(time * (SampleCount - 1))].y /
                        colorScale.y,
                    sampledRgb[Mathf.RoundToInt(time * (SampleCount - 1))].z /
                        colorScale.z,
                    1f)
                : sourceGradient != null
                    ? sourceGradient.Evaluate(time)
                    : Color.white;
            Color packed = isV1
                ? new Color(time, 1f, 1f, 1f)
                : sampled;
            colorKeys[i] = new GradientColorKey(packed, time);
            alphaKeys[i] = new GradientAlphaKey(
                Mathf.Clamp01(alphaCurve.Evaluate(time) / alphaScale),
                time);
        }
        Gradient normalizedGradient = new();
        normalizedGradient.SetKeys(colorKeys, alphaKeys);
        colorOverLife.enabled = true;
        colorOverLife.color = normalizedGradient;

        ParticleSystem.MainModule main = ps.main;
        if (isV1 || isV2)
        {
            // These two original graphs leave ParticleColor.B unused. Carry
            // Cascade's ParticleRandom there, while V1 additionally carries
            // ParticleRelativeTime in R through the gradient above.
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 1f, 0f, 1f),
                new Color(1f, 1f, 1f, 1f));
        }
        else
        {
            main.startColor = Color.white;
        }

        SevarogParticleMaterialProperties materialProperties =
            ps.gameObject.AddComponent<SevarogParticleMaterialProperties>();
        materialProperties.Configure(
            alphaScale,
            isColorSmoke ? colorScale : Vector3.one);
    }

    static void ConfigureInitialLocation(GameObject emitterObject, CascadeEmitter emitter)
    {
        CascadeObject location = ObjectOf(emitter, "ParticleModuleLocation");
        if (location == null)
            return;

        (Vector3 minimum, Vector3 maximum) = VectorRange(
            location,
            "StartLocation",
            Vector3.zero,
            Vector3.zero);
        emitterObject.transform.localPosition +=
            UnrealVector((minimum + maximum) * 0.5f);
    }

    static void ConfigureMeshRotation(ParticleSystem ps, CascadeEmitter emitter)
    {
        CascadeObject rotation = ObjectOf(emitter, "ParticleModuleMeshRotation");
        if (rotation != null)
        {
            (Vector3 ueMin, Vector3 ueMax) = VectorRange(
                rotation,
                "StartRotation",
                Vector3.zero,
                Vector3.zero);
            Vector3 min = new(ueMin.x, ueMin.z, ueMin.y);
            Vector3 max = new(ueMax.x, ueMax.z, ueMax.y);
            ParticleSystem.MainModule main = ps.main;
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(
                min.x * Mathf.PI * 2f,
                max.x * Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(
                min.y * Mathf.PI * 2f,
                max.y * Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(
                min.z * Mathf.PI * 2f,
                max.z * Mathf.PI * 2f);
        }

        CascadeObject rotationRate = ObjectOf(
            emitter,
            "ParticleModuleMeshRotationRate") ?? ObjectOf(
            emitter,
            "ParticleModuleMeshRotationRate_Seeded");
        if (rotationRate == null)
            return;
        (Vector3 ueRateMin, Vector3 ueRateMax) = VectorRange(
            rotationRate,
            "StartRotationRate",
            Vector3.zero,
            Vector3.zero);
        Vector3 rateMin = new(ueRateMin.x, ueRateMin.z, ueRateMin.y);
        Vector3 rateMax = new(ueRateMax.x, ueRateMax.z, ueRateMax.y);
        ParticleSystem.RotationOverLifetimeModule rate = ps.rotationOverLifetime;
        rate.enabled = true;
        rate.separateAxes = true;
        rate.x = new ParticleSystem.MinMaxCurve(
            rateMin.x * Mathf.PI * 2f,
            rateMax.x * Mathf.PI * 2f);
        rate.y = new ParticleSystem.MinMaxCurve(
            rateMin.y * Mathf.PI * 2f,
            rateMax.y * Mathf.PI * 2f);
        rate.z = new ParticleSystem.MinMaxCurve(
            rateMin.z * Mathf.PI * 2f,
            rateMax.z * Mathf.PI * 2f);
    }

    static void ConfigureCometMovementOrientation(ParticleSystem ps)
    {
        ParticleSystemRenderer renderer =
            ps.GetComponent<ParticleSystemRenderer>();
        if (renderer.mesh == null || !renderer.mesh.name.Equals(
                "SM_Sevarog_Comet_v1",
                StringComparison.OrdinalIgnoreCase))
            return;

        // The alignment component maps the mesh's longest local axis (Y) to
        // HammerCenter's measured movement direction. Remove Cascade's fixed
        // quarter-turn so forward and reverse swings can choose their own
        // signed tangent instead of sharing one handle-relative orientation.
        ParticleSystem.MainModule main = ps.main;
        main.startRotation3D = true;
        main.startRotationX = 0f;
        main.startRotationY = 0f;
        main.startRotationZ = 0f;
    }

    static void ConfigureSpawnPerDistance(ParticleSystem ps, CascadeEmitter emitter)
    {
        CascadeObject source = ObjectOf(emitter, "ParticleModuleSpawnPerUnit");
        if (source == null)
            return;

        float particlesPerUnit = Range(source, "SpawnPerUnit", 0f, 0f).max;
        float unitScalar = Mathf.Max(1f, Float(source, "UnitScalar", 100f));
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverDistance = Mathf.Max(
            0f,
            particlesPerUnit * 100f / unitScalar);
    }

    static void ConfigureInheritedVelocity(
        ParticleSystem ps,
        CascadeEmitter emitter,
        CascadeObject boneSocket)
    {
        bool inheritsSocketVelocity =
            Bool(boneSocket, "bInheritBoneVelocity", false);
        CascadeObject parentVelocity = ObjectOf(
            emitter,
            "ParticleModuleVelocityInheritParent");
        bool inheritsParentVelocity = parentVelocity != null;
        if (!inheritsSocketVelocity && !inheritsParentVelocity)
            return;

        ParticleSystem.InheritVelocityModule inherit = ps.inheritVelocity;
        inherit.enabled = true;
        inherit.mode = ParticleSystemInheritVelocityMode.Current;
        if (inheritsParentVelocity)
        {
            (Vector3 minimum, Vector3 maximum) = VectorRange(
                parentVelocity,
                "Scale",
                Vector3.one,
                Vector3.one);
            inherit.curve = new ParticleSystem.MinMaxCurve(
                minimum.x,
                maximum.x);
        }
        else inherit.curve = 1f;
    }

    static void ConfigureSocketBinding(GameObject emitterObject, CascadeObject socket)
    {
        if (socket == null)
            return;

        List<string> names = new();
        foreach (CascadeProperty property in socket.properties ??
                 Array.Empty<CascadeProperty>())
        {
            if (!property.key.StartsWith("SourceLocations(",
                    StringComparison.Ordinal))
                continue;
            Match match = Regex.Match(
                property.value ?? string.Empty,
                "BoneSocketName=\\\"([^\\\"]+)\\\"");
            if (match.Success)
                names.Add(match.Groups[1].Value);
        }

        if (names.Count == 0)
            return;

        SevarogParticleSocketBinding binding =
            emitterObject.AddComponent<SevarogParticleSocketBinding>();
        binding.Configure(
            names.ToArray(),
            BoneLocalVector(Vector(socket, "UniversalOffset", Vector3.zero)),
            Bool(socket, "bUpdatePositionEachFrame", true),
            string.Equals(
                Property(socket, "SelectionMethod"),
                "BONESOCKETSEL_Random",
                StringComparison.OrdinalIgnoreCase));
    }

    static void ConfigureEmission(ParticleSystem ps, CascadeObject spawn)
    {
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = Mathf.Max(0f, Rate(spawn));
        List<ParticleSystem.Burst> bursts = new();
        foreach (CascadeProperty property in spawn.properties ?? Array.Empty<CascadeProperty>())
        {
            if (!property.key.StartsWith("BurstList(", StringComparison.Ordinal))
                continue;
            int high = NamedInt(property.value, "Count", 0);
            int low = NamedInt(property.value, "CountLow", high);
            float time = NamedFloat(property.value, "Time", 0f);
            if (high > 0)
                bursts.Add(new ParticleSystem.Burst(time, (short)Mathf.Max(0, low), (short)high));
        }
        if (bursts.Count > 0)
            emission.SetBursts(bursts.ToArray());
    }

    static void ConfigureVelocity(ParticleSystem ps, CascadeObject velocity)
    {
        if (velocity == null)
            return;
        (Vector3 min, Vector3 max) = VectorRange(velocity, "StartVelocity", Vector3.zero, Vector3.zero);
        ParticleSystem.VelocityOverLifetimeModule module = ps.velocityOverLifetime;
        module.enabled = min != Vector3.zero || max != Vector3.zero;
        module.space = Bool(velocity, "bInWorldSpace", false)
            ? ParticleSystemSimulationSpace.World
            : ParticleSystemSimulationSpace.Local;
        module.x = new ParticleSystem.MinMaxCurve(min.x * UnrealToUnity, max.x * UnrealToUnity);
        module.y = new ParticleSystem.MinMaxCurve(min.z * UnrealToUnity, max.z * UnrealToUnity);
        module.z = new ParticleSystem.MinMaxCurve(min.y * UnrealToUnity, max.y * UnrealToUnity);
    }

    static void ConfigureAcceleration(ParticleSystem ps, CascadeEmitter emitter)
    {
        CascadeObject acceleration = ObjectOf(emitter, "ParticleModuleAccelerationConstant");
        if (acceleration != null)
        {
            Vector3 ue = Vector(acceleration, "Acceleration", Vector3.zero);
            ParticleSystem.ForceOverLifetimeModule force = ps.forceOverLifetime;
            force.enabled = ue != Vector3.zero;
            force.space = Bool(acceleration, "bAlwaysInWorldSpace", false)
                ? ParticleSystemSimulationSpace.World
                : ParticleSystemSimulationSpace.Local;
            force.x = ue.x * UnrealToUnity;
            force.y = ue.z * UnrealToUnity;
            force.z = ue.y * UnrealToUnity;
        }
        CascadeObject drag = ObjectOf(emitter, "ParticleModuleAccelerationDrag");
        if (drag != null)
        {
            (float minimum, float maximum) = Range(
                drag,
                "DragCoefficient",
                0f,
                0f);
            if (maximum > 0f)
            {
                ParticleSystem.LimitVelocityOverLifetimeModule limit = ps.limitVelocityOverLifetime;
                limit.enabled = true;
                limit.limit = float.MaxValue;
                limit.dampen = 0f;
                limit.drag = new ParticleSystem.MinMaxCurve(
                    minimum,
                    maximum);
                limit.multiplyDragByParticleSize = false;
                limit.multiplyDragByParticleVelocity = false;
            }
        }
    }

    static void ConfigurePointAttractor(
        GameObject emitterObject,
        CascadeEmitter emitter)
    {
        CascadeObject source = ObjectOf(
            emitter,
            "ParticleModuleAttractorPointGravity");
        if (source == null)
            return;

        Vector3 position = UnrealVector(
            Vector(source, "Position", Vector3.zero));
        float radius = Mathf.Max(0f, Float(source, "Radius", 0f)) *
            UnrealToUnity;
        (float strengthMin, float strengthMax) = Range(
            source,
            "StrengthRaw",
            1f,
            1f);
        float strength = (strengthMin + strengthMax) * 0.5f *
            UnrealToUnity;
        SevarogParticlePointAttractor attractor =
            emitterObject.AddComponent<SevarogParticlePointAttractor>();
        attractor.Configure(position, radius, strength);
    }

    static void ConfigureShape(ParticleSystem ps, CascadeObject sphere, CascadeObject cylinder)
    {
        ParticleSystem.ShapeModule shape = ps.shape;
        if (sphere != null)
        {
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = Range(sphere, "StartRadius", 0f, 0f).max * UnrealToUnity;
            shape.radiusThickness = Bool(sphere, "SurfaceOnly", false) ? 0f : 1f;
            shape.position = UnrealVector(Vector(sphere, "StartLocation", Vector3.zero));
            if (Bool(sphere, "Velocity", false))
            {
                ParticleSystem.MainModule main = ps.main;
                (float radialMin, float radialMax) = Range(
                    sphere,
                    "VelocityScale",
                    0f,
                    0f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(
                    radialMin * UnrealToUnity,
                    radialMax * UnrealToUnity);
            }
        }
        else if (cylinder != null)
        {
            shape.enabled = true;
            // Shuriken has no cylinder primitive; a zero-angle cone preserves
            // the source cylinder's axial volume and WebGL compatibility.
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 0f;
            shape.radius = Range(cylinder, "StartRadius", 0f, 0f).max * UnrealToUnity;
            shape.length = Range(cylinder, "StartHeight", 0f, 0f).max * UnrealToUnity;
            shape.position = UnrealVector(Vector(cylinder, "StartLocation", Vector3.zero));
            if (Bool(cylinder, "Velocity", false))
            {
                ParticleSystem.MainModule main = ps.main;
                (float radialMin, float radialMax) = Range(
                    cylinder,
                    "VelocityScale",
                    0f,
                    0f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(
                    radialMin * UnrealToUnity,
                    radialMax * UnrealToUnity);
            }
        }
        else
        {
            shape.enabled = false;
        }
    }

    static void ConfigureLifeModules(
        ParticleSystem ps,
        CascadeEmitter emitter,
        bool meshEmitter)
    {
        CascadeObject[] sizeLifeModules = ObjectsOf(
            emitter,
            "ParticleModuleSizeMultiplyLife").ToArray();
        if (sizeLifeModules.Length > 0)
        {
            int[] sourceAxes = meshEmitter
                ? new[] { 0, 2, 1 }
                : new[] { 0, 1, 2 };
            AnimationCurve sizeX = MultiplyVectorCurves(
                sizeLifeModules,
                "LifeMultiplier",
                sourceAxes[0]);
            AnimationCurve sizeY = MultiplyVectorCurves(
                sizeLifeModules,
                "LifeMultiplier",
                sourceAxes[1]);
            AnimationCurve sizeZ = MultiplyVectorCurves(
                sizeLifeModules,
                "LifeMultiplier",
                sourceAxes[2]);
            if (sizeX != null)
            {
                ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
                size.enabled = true;
                size.separateAxes = true;
                size.x = new ParticleSystem.MinMaxCurve(1f, sizeX);
                size.y = new ParticleSystem.MinMaxCurve(1f, sizeY);
                size.z = new ParticleSystem.MinMaxCurve(1f, sizeZ);
            }
        }

        ConfigureColorOverLife(ps, emitter, ObjectOf(
            emitter,
            "ParticleModuleColor"));

        CascadeObject rotation = ObjectOf(emitter, "ParticleModuleRotation");
        CascadeObject rotationRate = ObjectOf(emitter, "ParticleModuleRotationRate");
        if (rotation != null)
        {
            (float min, float max) = Range(rotation, "StartRotation", 0f, 1f);
            ParticleSystem.MainModule main = ps.main;
            main.startRotation = new ParticleSystem.MinMaxCurve(min * Mathf.PI * 2f, max * Mathf.PI * 2f);
        }
        if (rotationRate != null)
        {
            (float min, float max) = Range(rotationRate, "StartRotationRate", 0f, 0f);
            ParticleSystem.RotationOverLifetimeModule rate = ps.rotationOverLifetime;
            rate.enabled = min != 0f || max != 0f;
            rate.z = new ParticleSystem.MinMaxCurve(min * Mathf.PI * 2f, max * Mathf.PI * 2f);
        }
    }

    static void ConfigureParticleLight(
        ParticleSystem ps,
        CascadeEmitter emitter,
        CascadeObject initialColor)
    {
        CascadeObject source = ObjectOf(emitter, "ParticleModuleLight");
        if (source == null || particleLightPrefab == null)
            return;

        AnimationCurve brightness = SampleCurve(
            Property(source, "BrightnessOverLife"),
            0,
            64,
            false) ?? AnimationCurve.Constant(0f, 1f, 1f);
        AnimationCurve[] lightColor =
        {
            SampleVectorCurve(Property(source, "ColorScaleOverLife"), 0, 64),
            SampleVectorCurve(Property(source, "ColorScaleOverLife"), 1, 64),
            SampleVectorCurve(Property(source, "ColorScaleOverLife"), 2, 64),
        };
        CascadeObject absolute = ObjectOf(
            emitter,
            "ParticleModuleColorOverLife");
        AnimationCurve[] particleColor = absolute == null
            ? null
            : new[]
            {
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 0, 64),
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 1, 64),
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 2, 64),
            };
        (Vector3 initialMin, Vector3 initialMax) = VectorRange(
            initialColor,
            "StartColor",
            Vector3.one,
            Vector3.one);
        Vector3 initial = (initialMin + initialMax) * 0.5f;

        const int KeyCount = 8;
        Vector3[] rgb = new Vector3[KeyCount];
        float[] sampledBrightness = new float[KeyCount];
        float intensityScale = 0f;
        for (int i = 0; i < KeyCount; i++)
        {
            float time = i / (float)(KeyCount - 1);
            Vector3 value = particleColor == null
                ? initial
                : new Vector3(
                    particleColor[0]?.Evaluate(time) ?? 1f,
                    particleColor[1]?.Evaluate(time) ?? 1f,
                    particleColor[2]?.Evaluate(time) ?? 1f);
            value = Vector3.Scale(value, new Vector3(
                lightColor[0]?.Evaluate(time) ?? 1f,
                lightColor[1]?.Evaluate(time) ?? 1f,
                lightColor[2]?.Evaluate(time) ?? 1f));
            rgb[i] = value;
            sampledBrightness[i] = Mathf.Max(0f, brightness.Evaluate(time));
            intensityScale = Mathf.Max(
                intensityScale,
                sampledBrightness[i] * Mathf.Max(value.x, value.y, value.z));
        }
        intensityScale = Mathf.Max(0.0001f, intensityScale);

        GradientColorKey[] colorKeys = new GradientColorKey[KeyCount];
        GradientAlphaKey[] alphaKeys = new GradientAlphaKey[KeyCount];
        for (int i = 0; i < KeyCount; i++)
        {
            float time = i / (float)(KeyCount - 1);
            float peak = Mathf.Max(rgb[i].x, rgb[i].y, rgb[i].z);
            Vector3 chroma = peak > 0f ? rgb[i] / peak : Vector3.zero;
            colorKeys[i] = new GradientColorKey(
                new Color(chroma.x, chroma.y, chroma.z),
                time);
            alphaKeys[i] = new GradientAlphaKey(
                Mathf.Clamp01(sampledBrightness[i] * peak / intensityScale),
                time);
        }
        Gradient gradient = new();
        gradient.SetKeys(colorKeys, alphaKeys);
        ParticleSystem.MainModule main = ps.main;
        main.startColor = Color.white;
        ParticleSystem.ColorOverLifetimeModule colorOverLife =
            ps.colorOverLifetime;
        colorOverLife.enabled = true;
        colorOverLife.color = gradient;

        ParticleSystem.LightsModule lights = ps.lights;
        lights.enabled = true;
        lights.light = particleLightPrefab;
        lights.ratio = 1f;
        lights.useRandomDistribution = false;
        lights.useParticleColor = true;
        lights.alphaAffectsIntensity = true;
        lights.sizeAffectsRange = true;
        lights.intensityMultiplier = intensityScale;
        lights.rangeMultiplier = Mathf.Max(
            0f,
            Range(source, "RadiusScale", 1f, 1f).max);
        lights.maxLights = Mathf.Clamp(ps.main.maxParticles, 1, 64);
    }

    static void ConfigureSizeBySpeed(
        ParticleSystem ps,
        CascadeEmitter emitter)
    {
        CascadeObject source = ObjectOf(
            emitter,
            "ParticleModuleSizeScaleBySpeed");
        if (source == null)
            return;

        Vector2 speedScale = Vector2Value(
            source,
            "SpeedScale",
            Vector2.zero);
        Vector2 maxScale = Vector2Value(
            source,
            "MaxScale",
            Vector2.one);
        float maxSpeed = Mathf.Max(
            SaturationSpeed(speedScale.x, maxScale.x),
            SaturationSpeed(speedScale.y, maxScale.y));
        if (maxSpeed <= 0f)
            return;

        AnimationCurve x = SpeedScaleCurve(
            speedScale.x,
            maxScale.x,
            maxSpeed);
        AnimationCurve y = SpeedScaleCurve(
            speedScale.y,
            maxScale.y,
            maxSpeed);
        ParticleSystem.SizeBySpeedModule module = ps.sizeBySpeed;
        module.enabled = true;
        module.separateAxes = true;
        module.range = new Vector2(0f, maxSpeed);
        module.x = new ParticleSystem.MinMaxCurve(1f, x);
        module.y = new ParticleSystem.MinMaxCurve(1f, y);
        module.z = new ParticleSystem.MinMaxCurve(1f, y);
    }

    static float SaturationSpeed(float speedScale, float maxScale) =>
        speedScale > 0f
            ? Mathf.Max(0f, maxScale) / (speedScale * 100f)
            : 0f;

    static AnimationCurve SpeedScaleCurve(
        float speedScale,
        float maxScale,
        float maxSpeed)
    {
        const int SampleCount = 16;
        Keyframe[] keys = new Keyframe[SampleCount];
        for (int i = 0; i < SampleCount; i++)
        {
            float time = i / (float)(SampleCount - 1);
            float speed = time * maxSpeed;
            float value = Mathf.Min(
                Mathf.Max(0f, maxScale),
                Mathf.Max(
                    1f,
                    speed * 100f * Mathf.Max(0f, speedScale)));
            keys[i] = new Keyframe(time, value);
        }
        return new AnimationCurve(keys);
    }

    static void ConfigureColorOverLife(
        ParticleSystem ps,
        CascadeEmitter emitter,
        CascadeObject initialColor)
    {
        CascadeObject absolute = ObjectOf(
            emitter,
            "ParticleModuleColorOverLife");
        CascadeObject[] scales = ObjectsOf(
            emitter,
            "ParticleModuleColorScaleOverLife").ToArray();
        ParticleSystem.ColorOverLifetimeModule module = ps.colorOverLifetime;
        if (absolute == null && scales.Length == 0)
        {
            module.enabled = false;
            return;
        }

        AnimationCurve[] absoluteRgb = absolute == null
            ? null
            : new[]
            {
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 0, 32),
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 1, 32),
                SampleVectorCurve(Property(absolute, "ColorOverLife"), 2, 32),
            };
        AnimationCurve absoluteAlpha = absolute == null
            ? null
            : SampleCurve(Property(absolute, "AlphaOverLife"), 0, 32, false);
        List<AnimationCurve>[] scaleRgb = new List<AnimationCurve>[3]
        {
            new(), new(), new(),
        };
        List<AnimationCurve> scaleAlpha = new();
        foreach (CascadeObject scale in scales)
        {
            string rgbValue = Property(scale, "ColorScaleOverLife");
            for (int axis = 0; axis < 3; axis++)
            {
                AnimationCurve curve = SampleVectorCurve(rgbValue, axis, 32);
                if (curve != null)
                    scaleRgb[axis].Add(curve);
            }
            AnimationCurve alpha = SampleCurve(
                Property(scale, "AlphaScaleOverLife"),
                0,
                32,
                false);
            if (alpha != null)
                scaleAlpha.Add(alpha);
        }

        if (absolute != null)
        {
            ParticleSystem.MainModule main = ps.main;
            main.startColor = Color.white;
        }

        float foldedStartAlpha = 1f;
        if (absolute == null && initialColor != null)
        {
            (float alphaMin, float alphaMax) = Range(
                initialColor,
                "StartAlpha",
                1f,
                1f);
            if (Mathf.Approximately(alphaMin, alphaMax))
            {
                foldedStartAlpha = alphaMax;
                ParticleSystem.MainModule main = ps.main;
                main.startColor = StartColorRange(initialColor, 1f);
            }
        }

        const int KeyCount = 8;
        GradientColorKey[] colorKeys = new GradientColorKey[KeyCount];
        GradientAlphaKey[] alphaKeys = new GradientAlphaKey[KeyCount];
        for (int i = 0; i < KeyCount; i++)
        {
            float time = i / (float)(KeyCount - 1);
            float[] rgb = { 1f, 1f, 1f };
            for (int axis = 0; axis < 3; axis++)
            {
                if (absoluteRgb != null && absoluteRgb[axis] != null)
                    rgb[axis] = absoluteRgb[axis].Evaluate(time);
                foreach (AnimationCurve curve in scaleRgb[axis])
                    rgb[axis] *= curve.Evaluate(time);
            }
            float alpha = absoluteAlpha?.Evaluate(time) ?? 1f;
            foreach (AnimationCurve curve in scaleAlpha)
                alpha *= curve.Evaluate(time);
            alpha *= foldedStartAlpha;
            colorKeys[i] = new GradientColorKey(
                new Color(rgb[0], rgb[1], rgb[2]),
                time);
            alphaKeys[i] = new GradientAlphaKey(
                Mathf.Clamp01(alpha),
                time);
        }

        Gradient gradient = new();
        gradient.SetKeys(colorKeys, alphaKeys);
        module.enabled = true;
        module.color = gradient;
    }

    static void ConfigureRenderer(ParticleSystem ps, CascadeEmitter emitter,
        CascadeObject required, CascadeObject typeData)
    {
        string materialRef = Property(required, "Material");
        CascadeObject meshMaterial = ObjectOf(emitter, "ParticleModuleMeshMaterial");
        materialRef = Property(meshMaterial, "MeshMaterials(0)") ?? materialRef;
        Material material = CascadeMaterial(materialRef);
        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (AssetName(materialRef).Equals(
                "M_hardSpark_Alpha_GPU_Random",
                StringComparison.OrdinalIgnoreCase) ||
            AssetName(materialRef).Equals(
                "M_Hotdog_Spark_VLerp_DOF_Rand_Master",
                StringComparison.OrdinalIgnoreCase))
        {
            ConfigureParticleRandomStream(
                ps,
                renderer,
                AssetName(materialRef).Equals(
                    "M_Hotdog_Spark_VLerp_DOF_Rand_Master",
                    StringComparison.OrdinalIgnoreCase));
        }
        if (AssetName(Property(required, "Material")) == "DefaultParticle" &&
            ObjectOf(emitter, "ParticleModuleLight") != null)
        {
            renderer.enabled = false;
        }

        if (typeData?.@class == "ParticleModuleTypeDataMesh")
        {
            string meshRef = Property(typeData, "Mesh");
            Mesh mesh = FindMesh(AssetName(meshRef));
            if (mesh != null)
            {
                renderer.renderMode = ParticleSystemRenderMode.Mesh;
                renderer.mesh = mesh;
                if (mesh.name.Equals(
                        "SM_Sevarog_Comet_v1",
                        StringComparison.OrdinalIgnoreCase))
                {
                    // Cascade evaluates this local-space mesh in the attached
                    // HammerCenter socket frame. Unity's default View
                    // alignment keeps it camera-facing, making its direction
                    // look fixed while the hammer swings.
                    renderer.alignment = ParticleSystemRenderSpace.Local;
                }
            }
        }
        else if (typeData != null && (typeData.@class.Contains("Trail", StringComparison.OrdinalIgnoreCase) ||
                                      typeData.@class.Contains("Ribbon", StringComparison.OrdinalIgnoreCase)))
        {
            // Cascade AnimTrail is a ribbon swept between two skeletal
            // sockets. A Shuriken per-particle trail has no socket pair and
            // produced detached circular crescents around the boss. The
            // gameplay visual builds an explicit two-socket ribbon instead.
            renderer.enabled = false;
        }
        else
        {
            string alignment = Property(required, "ScreenAlignment");
            if (alignment == "PSA_Velocity")
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.025f;
                renderer.lengthScale = 0.18f;
                renderer.cameraVelocityScale = 0f;
            }
            else renderer.renderMode = ParticleSystemRenderMode.Billboard;
        }
    }

    static void ConfigureParticleRandomStream(
        ParticleSystem ps,
        ParticleSystemRenderer renderer,
        bool includeVelocity)
    {
        ParticleSystem.CustomDataModule custom = ps.customData;
        custom.enabled = true;
        custom.SetMode(
            ParticleSystemCustomData.Custom1,
            ParticleSystemCustomDataMode.Vector);
        custom.SetVectorComponentCount(ParticleSystemCustomData.Custom1, 1);
        custom.SetVector(
            ParticleSystemCustomData.Custom1,
            0,
            new ParticleSystem.MinMaxCurve(0f, 1f));
        List<ParticleSystemVertexStream> streams = new()
        {
            ParticleSystemVertexStream.Position,
            ParticleSystemVertexStream.Normal,
            ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV,
            ParticleSystemVertexStream.Custom1XYZW,
        };
        if (includeVelocity)
            streams.Add(ParticleSystemVertexStream.Velocity);
        renderer.SetActiveVertexStreams(streams);
    }

    static void ConfigureSubUv(ParticleSystem ps, CascadeObject required, CascadeEmitter emitter)
    {
        int x = Int(required, "SubImages_Horizontal", 1);
        int y = Int(required, "SubImages_Vertical", 1);
        if (x <= 1 && y <= 1 && ObjectOf(emitter, "ParticleModuleSubUV") == null)
            return;
        ParticleSystem.TextureSheetAnimationModule sheet = ps.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.numTilesX = Mathf.Max(1, x);
        sheet.numTilesY = Mathf.Max(1, y);
        sheet.cycleCount = 1;
        CascadeObject subUv = ObjectOf(emitter, "ParticleModuleSubUV");
        float[] frameValues = TableValues(Property(subUv, "SubImageIndex"));
        float lastFrame = frameValues.Length > 0
            ? Mathf.Max(0f, frameValues.Max())
            : x * y - 1f;
        float normalizedLastFrame = Mathf.Clamp01(
            lastFrame / Mathf.Max(1f, x * y - 1f));
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.Linear(0f, 0f, 1f, normalizedLastFrame));
    }

    static Material CascadeMaterial(string reference)
    {
        string original = AssetName(reference);
        if (string.IsNullOrEmpty(original) || original == "WorldGridMaterial")
            original = "M_SoulEmbers";
        string safe = string.Concat(original.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_'));
        string path = MaterialDir + safe + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (original.Equals("M_SevarogWeaponEnergy", StringComparison.OrdinalIgnoreCase))
            return WeaponEnergyMaterial(path, safe);
        if (original.Equals("M_SoulEmbers", StringComparison.OrdinalIgnoreCase))
            return SoulEmbersMaterial(path, safe);
        if (original.Equals("M_FaceDark", StringComparison.OrdinalIgnoreCase))
            return FaceDarkMaterial(path, safe);
        if (original.Equals("M_SiphonImpact", StringComparison.OrdinalIgnoreCase))
            return SiphonImpactMaterial(path, safe);
        if (original.Equals("M_SoulHand4", StringComparison.OrdinalIgnoreCase))
            return SoulHandMaterial(path, safe);
        if (original.Equals("M_ArrowFlare", StringComparison.OrdinalIgnoreCase))
            return ArrowFlareMaterial(path, safe);
        if (original.Equals("M_Spark_VelocityLerp", StringComparison.OrdinalIgnoreCase))
            return SparkVelocityMaterial(path, safe);
        if (original.Equals("M_hardSpark_Alpha_GPU_Random", StringComparison.OrdinalIgnoreCase))
            return HardSparkMaterial(path, safe);
        if (original.Equals("M_Hotdog_Spark_VLerp_DOF_Rand_Master", StringComparison.OrdinalIgnoreCase))
            return HotdogSparkMaterial(path, safe);
        if (original.Equals("M_PrimaryTrails", StringComparison.OrdinalIgnoreCase))
            return PrimaryTrailsMaterial(path, safe);
        if (original.Equals("M_UltArc_Expanding", StringComparison.OrdinalIgnoreCase))
            return UltimateArcMaterial(path, safe);
        if (original.Equals("M_ImpactShockwave", StringComparison.OrdinalIgnoreCase))
            return ImpactShockwaveMaterial(path, safe);
        if (original.Equals("M_ShockwaveFlame", StringComparison.OrdinalIgnoreCase))
            return ShockwaveFlameMaterial(path, safe);
        if (original.Equals("M_Shockwave", StringComparison.OrdinalIgnoreCase))
            return ShockwaveMaterial(path, safe);
        if (original.Equals("M_SpeedBlur", StringComparison.OrdinalIgnoreCase))
            return SpeedBlurMaterial(path, safe);
        if (original.Equals("M_SevarogSpeed", StringComparison.OrdinalIgnoreCase))
            return SevarogSpeedMaterial(path, safe, false);
        if (original.Equals("M_SevarogSpeed2", StringComparison.OrdinalIgnoreCase))
            return SevarogSpeedMaterial(path, safe, true);
        if (original.Equals("M_ShadowSwirls_Masked", StringComparison.OrdinalIgnoreCase))
            return ShadowSwirlsMaskedMaterial(path, safe);
        if (original.Equals("M_SiphonSouls", StringComparison.OrdinalIgnoreCase))
            return SiphonSoulsMaterial(path, safe);
        if (original.Equals("M_SteelImpactRefraction", StringComparison.OrdinalIgnoreCase))
            return SteelImpactRefractionMaterial(path, safe);
        if (original.Equals("M_PrimaryComet", StringComparison.OrdinalIgnoreCase))
            return PrimaryCometMaterial(path, safe);
        if (original.Contains("ShadowSwirls", StringComparison.OrdinalIgnoreCase))
            return ShadowSwirlsMaterial(path, safe, original);

        bool alpha = original.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
                     original.Contains("Smoke", StringComparison.OrdinalIgnoreCase) ||
                     original.Contains("Swirl", StringComparison.OrdinalIgnoreCase);
        Shader shader = Shader.Find(alpha ? "NAN2026/VFX/Sevarog Alpha" : "NAN2026/VFX/Sevarog Additive");
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;

        Texture2D texture = FindTexture(TextureFor(original));
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_Tint", TintFor(original, alpha));
        if (material.HasProperty("_Scroll"))
            material.SetVector("_Scroll", ScrollFor(original));
        if (material.HasProperty("_NoiseMap"))
        {
            material.SetTexture("_NoiseMap", FindTexture(NoiseTextureFor(original)));
            material.SetFloat("_NoiseStrength", alpha ? 0.018f : 0f);
        }
        if (material.HasProperty("_Intensity"))
            material.SetFloat("_Intensity", IntensityFor(original));
        // Exported Paragon FX textures store opacity in luminance (their PNG
        // alpha is commonly solid), so alpha masking would reveal the quad.
        material.SetFloat("_MaskMode", 0f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material WeaponEnergyMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Weapon Energy");
        if (shader == null)
            throw new InvalidOperationException("Sevarog weapon-energy shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_TendrilsMap",
            FindTexture("T_Sevarog_Poster_Tendrils_v1_Seamless"));
        material.SetTexture("_SoftNoiseMap", FindTexture("T_Soft_Noise"));
        material.SetTexture("_FalloffMap", FindTexture("T_falloff_circle"));
        material.SetColor("_BrightColor", new Color(1.25f, 1.5f, 0f, 1f));
        material.SetColor("_DarkColor", new Color(0.05f, 0.1f, 0f, 1f));
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ArrowFlareMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Arrow Flare");
        if (shader == null)
            throw new InvalidOperationException("Sevarog arrow-flare shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_FlareMap", FindTexture("T_Flare_Spikeball"));
        material.SetFloat("_DepthFadeDistance", 2f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SparkVelocityMaterial(string path, string safe)
    {
        Shader shader = Shader.Find(
            "NAN2026/VFX/Sevarog Spark Velocity Lerp");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog spark velocity shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_SparkMap", FindTexture("T_Snow01_Packed"));
        material.SetTexture("_NoiseMap", FindTexture("T_TilingNoise12"));
        material.SetColor(
            "_ColorEdge",
            new Color(2.5132761f, 0.729604f, 0f, 1f));
        material.SetColor(
            "_ColorCore",
            new Color(4f, 3.17358f, 2.332908f, 1f));
        material.SetFloat("_ParticleSpeed", 700f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material HardSparkMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Hard Spark");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog hard-spark shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_DetailMap", FindTexture("T_Swirly_Noise"));
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material HotdogSparkMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Hotdog Spark");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog hotdog-spark shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_SparkMap", FindTexture("T_SparkSingle"));
        material.SetTexture("_BokehMap", FindTexture("Bokeh"));
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material PrimaryTrailsMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Primary Trails");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog primary-trails shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetTexture("_FlameMask", FindTexture("T_EngineFlameMask"));
        material.SetTexture("_WaterNormal", FindTexture("T_Water_N"));
        material.SetFloat("_DepthFadeDistance", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material UltimateArcMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Ultimate Arc");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog ultimate-arc shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetTexture(
            "_SquareGradient",
            FindTexture("T_Square_Gradient_M"));
        material.SetTexture("_NoisyMask", FindTexture("T_NoisyMask"));
        material.SetColor(
            "_Color0",
            new Color(0.066667f, 0.16f, 0f, 1f));
        material.SetColor("_Color1", new Color(2.5f, 3f, 0f, 1f));
        material.SetFloat("_ExpansionDistance", 2.5f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ImpactShockwaveMaterial(string path, string safe)
    {
        Shader shader = Shader.Find(
            "NAN2026/VFX/Sevarog Impact Shockwave");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog impact-shockwave shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetFloat("_DepthFadeDistance", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ShockwaveFlameMaterial(string path, string safe)
    {
        Shader shader = Shader.Find(
            "NAN2026/VFX/Sevarog Shockwave Flame");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog shockwave-flame shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetFloat("_DepthFadeDistance", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ShockwaveMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Shockwave");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog shockwave shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetTexture("_SmokeNormal", FindTexture("T_SmokeRend_N"));
        material.SetTexture("_SoftEdge", FindTexture("T_SoftEdge_M"));
        material.SetTexture("_NoisyRamp", FindTexture("T_NoisyRamp"));
        material.SetColor("_ColorMult", Color.white);
        material.SetFloat("_DepthFadeDistance", 1f);
        material.SetFloat("_WpoDistance", 0.25f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SpeedBlurMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Speed Blur");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog speed-blur shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetColor(
            "_Color",
            new Color(0.9166666f, 1f, 0f, 1f));
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SevarogSpeedMaterial(
        string path,
        string safe,
        bool secondVariant)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Speed");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog speed shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_Tendrils",
            FindTexture(secondVariant
                ? "T_Plasma_Aurora_Seamless"
                : "T_Sevarog_Poster_Tendrils_v2_Seamless"));
        material.SetTexture("_SoftEdge", FindTexture("T_SoftEdge_M"));
        material.SetTexture("_SoftNoise", FindTexture("T_Soft_Noise"));
        material.SetTexture(
            "_LaserGradient",
            FindTexture("T_GradientLaserSoft_M"));
        material.SetTexture("_LineMask", FindTexture("T_MaglevFX_Line"));
        material.SetFloat("_DepthFadeDistance", 1f);
        material.SetFloat("_GradientStrength", secondVariant ? 50f : 1f);
        material.SetFloat("_HdrStrength", secondVariant ? 1500f : 100f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ShadowSwirlsMaskedMaterial(string path, string safe)
    {
        Shader shader = Shader.Find(
            "NAN2026/VFX/Sevarog Shadow Swirls Masked");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog masked shadow-swirls shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_BaseMap", FindTexture("T_ShadowSwirls_v2B"));
        material.SetTexture("_NormalMap", FindTexture("T_ShadowSwirls_v2_N"));
        material.SetColor(
            "_LightColor",
            new Color(0.013f, 0.015f, 0.009f, 1f));
        material.SetColor(
            "_DarkColor",
            new Color(0.001666667f, 0.002f, 0.001f, 1f));
        material.SetFloat("_ColorScale", 0.325f);
        material.SetFloat("_Cutoff", 0.3333f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SiphonSoulsMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Siphon Souls");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog siphon-souls shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetTexture("_SoftNoise", FindTexture("T_Soft_Noise"));
        material.SetTexture("_LerpMask", FindTexture("T_FireBall_LerpMask"));
        material.SetTexture("_LineMask", FindTexture("T_MaglevFX_Line"));
        material.SetFloat("_DepthFadeDistance", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SteelImpactRefractionMaterial(string path, string safe)
    {
        Shader shader = Shader.Find(
            "NAN2026/VFX/Sevarog Steel Impact Refraction");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog steel-impact refraction shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_LerpMask",
            FindTexture("T_FireBall_LerpMask"));
        material.SetTexture("_SphereNormal", FindTexture("T_Sphere_N"));
        material.SetFloat("_DepthFadeDistance", 1f);
        material.SetFloat("_RefractionScale", 0.02f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material PrimaryCometMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Primary Comet");
        if (shader == null)
            throw new InvalidOperationException(
                "Sevarog primary-comet shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture(
            "_PlasmaMap",
            FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetTexture("_FlameMask", FindTexture("T_EngineFlameMask"));
        material.SetTexture("_WaterNormal", FindTexture("T_Water_N"));
        material.SetTexture("_NormalNoise", FindTexture("T_NormalNoise"));
        material.SetFloat("_DepthFadeDistance", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material ShadowSwirlsMaterial(
        string path,
        string safe,
        string original)
    {
        bool exactV1 = original.Equals(
            "M_ShadowSwirls_v1",
            StringComparison.OrdinalIgnoreCase);
        bool exactV2 = original.Equals(
            "M_ShadowSwirls_v2",
            StringComparison.OrdinalIgnoreCase);
        bool exactColor = original.Equals(
                "M_ShadowSwirls_v4",
                StringComparison.OrdinalIgnoreCase) ||
            original.Equals(
                "M_ShadowSwirls_BrightColors",
                StringComparison.OrdinalIgnoreCase);
        Shader shader = Shader.Find(exactV1
            ? "NAN2026/VFX/Sevarog Shadow Swirls V1"
            : exactV2
                ? "NAN2026/VFX/Sevarog Shadow Swirls V2"
                : exactColor
                    ? "NAN2026/VFX/Sevarog Shadow Swirls Color"
                    : "NAN2026/VFX/Sevarog Shadow Swirls");
        if (shader == null)
            throw new InvalidOperationException("Sevarog shadow-swirl shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;

        if (exactV1)
        {
            material.SetTexture("_SwirlsMap", FindTexture("T_ShadowSwirls_v2B"));
            material.SetTexture("_DetailMap", FindTexture("T_Swirly_Noise"));
            material.SetFloat("_DepthFadeDistance", 2f);
        }
        else if (exactV2)
        {
            material.SetTexture("_WispsMap", FindTexture("T_Plasma_Wisps"));
            material.SetTexture("_NormalMap", FindTexture("T_Plasma_Soft_N"));
            material.SetTexture(
                "_DetailMap",
                FindTexture("T_Sevarog_Poster_Tendrils_v2_Seamless"));
            material.SetFloat("_DepthFadeDistance", 2f);
            material.SetFloat("_CameraFadeDistance", 0.75f);
        }
        else if (exactColor)
        {
            material.SetTexture("_SwirlsMap", FindTexture("T_ShadowSwirls_v2B"));
            (Color light, Color dark) = ShadowColors(original);
            material.SetColor("_LightColor", light);
            material.SetColor("_DarkColor", dark);
            material.SetFloat("_DepthFadeDistance", 2f);
        }
        else
        {
            material.SetTexture("_BaseMap", FindTexture(TextureFor(original)));
            material.SetTexture("_NoiseMap", FindTexture(NoiseTextureFor(original)));
            (Color light, Color dark) = ShadowColors(original);
            material.SetColor("_LightColor", light);
            material.SetColor("_DarkColor", dark);
            material.SetFloat("_NoiseStrength", 0.018f);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SoulEmbersMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Soul Embers");
        if (shader == null)
            throw new InvalidOperationException("Sevarog soul-embers shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_NoiseMap", FindTexture("T_AtmosphericCloudNoise03"));
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material FaceDarkMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Face Dark");
        if (shader == null)
            throw new InvalidOperationException("Sevarog face-dark shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetFloat("_DepthFadeDistance", 0.1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SiphonImpactMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Siphon Impact");
        if (shader == null)
            throw new InvalidOperationException("Sevarog siphon-impact shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_PlasmaMap", FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetTexture("_SoftEdgeMap", FindTexture("T_SoftEdge_M"));
        material.SetTexture("_GradientMap", FindTexture("T_GradientLaserSoft_M"));
        material.SetTexture("_LineMap", FindTexture("T_MaglevFX_Line"));
        material.SetTexture("_SoftNoiseMap", FindTexture("T_Soft_Noise"));
        material.SetFloat("_DepthFadeDistance", 0.5f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material SoulHandMaterial(string path, string safe)
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Soul Hand");
        if (shader == null)
            throw new InvalidOperationException("Sevarog soul-hand shader is not compiled.");
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader) { name = safe };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetTexture("_PlasmaMap", FindTexture("T_Plasma_Aurora_Seamless"));
        material.SetFloat("_DepthFadeDistance", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static (Color light, Color dark) ShadowColors(string material) => material switch
    {
        "M_ShadowSwirls_BrightColors" =>
            (new Color(0.8333333f, 1f, 0f, 1f),
             new Color(0.1041667f, 0.25f, 0f, 1f)),
        "M_ShadowSwirls_Masked" =>
            (new Color(0.013f, 0.015f, 0.009f, 1f),
             new Color(0.0016667f, 0.002f, 0.001f, 1f)),
        "M_ShadowSwirls_v2" =>
            (new Color(0.0086667f, 0.01f, 0.006f, 1f), Color.black),
        "M_ShadowSwirls_v4" =>
            (new Color(0.25f, 0.25f, 1f, 1f),
             new Color(0f, 0f, 0.25f, 1f)),
        _ =>
            (new Color(0.0277333f, 0.032f, 0.0192f, 1f), Color.black),
    };

    static string TextureFor(string material) => material switch
    {
        "M_ArrowFlare" => "T_Flare_Spikeball",
        "M_FaceRays" => "T_RayBeams_Packed",
        "M_hardSpark_Alpha_GPU_Random" => "T_Swirly_Noise",
        "M_Hotdog_Spark_VLerp_DOF_Rand_Master" => "T_SparkSingle",
        "M_ImpactShockwave" => "T_Plasma_Aurora_Seamless",
        "M_PrimaryTrails" => "T_EngineFlameMask",
        "M_SevarogSpeed" => "T_GradientLaserSoft_M",
        "M_SevarogSpeed2" => "T_GradientLaserSoft_M",
        "M_ShadowSwirls_BrightColors" => "T_ShadowSwirls_v2B",
        "M_ShadowSwirls_Masked" => "T_ShadowSwirls_v2B",
        "M_ShadowSwirls_v1" => "T_ShadowSwirls_v2B",
        "M_ShadowSwirls_v2" => "T_ShadowSwirls_v2B",
        "M_ShadowSwirls_v4" => "T_ShadowSwirls_v2B",
        "M_Shockwave" => "T_NoisyRamp",
        "M_ShockwaveFlame" => "T_Plasma_Aurora_Seamless",
        "M_SiphonImpact" => "T_GradientLaserSoft_M",
        "M_SiphonSouls" => "T_FireBall_LerpMask",
        "M_SoulEmbers" => "T_AtmosphericCloudNoise03",
        "M_Spark_VelocityLerp" => "T_Snow01_Packed",
        "M_SpeedBlur" => "T_Plasma_Aurora_Seamless",
        "M_SteelImpactRefraction" => "T_Shockwave",
        "M_UltArc_Expanding" => "T_NoisyMask",
        _ => "T_SparkSingle",
    };

    static string NoiseTextureFor(string material) => material switch
    {
        "M_ShadowSwirls_Masked" => "T_ShadowSwirls_v2_N",
        "M_ShadowSwirls_v1" => "T_ShadowSwirls_v2_N",
        "M_ShadowSwirls_v2" => "T_Sevarog_Poster_Tendrils_v2_Seamless",
        _ => "T_Swirly_Noise",
    };

    static Color TintFor(string material, bool alpha)
    {
        if (material.Equals("M_PrimaryTrails", StringComparison.OrdinalIgnoreCase))
            return new Color(0.02f, 0.02f, 0.02f, 1f);
        if (material.Equals("M_SiphonImpact", StringComparison.OrdinalIgnoreCase))
            return new Color(0.5f, 1f, 0f, 1f);
        if (material.Equals("M_SiphonSouls", StringComparison.OrdinalIgnoreCase))
            return new Color(0.75f, 1f, 0f, 1f);
        if (material.Equals("M_SpeedBlur", StringComparison.OrdinalIgnoreCase))
            return new Color(0.9166666f, 1f, 0f, 1f);
        if (material.Equals("M_SevarogSpeed", StringComparison.OrdinalIgnoreCase) ||
            material.Equals("M_SevarogSpeed2", StringComparison.OrdinalIgnoreCase))
            return new Color(0.95f, 1f, 0.9f, 1f);
        if (material.Equals("M_UltArc_Expanding", StringComparison.OrdinalIgnoreCase))
            return new Color(2.5f, 3f, 0f, 1f);
        if (material.Equals("M_ImpactShockwave", StringComparison.OrdinalIgnoreCase) ||
            material.Equals("M_Shockwave", StringComparison.OrdinalIgnoreCase) ||
            material.Equals("M_ShockwaveFlame", StringComparison.OrdinalIgnoreCase))
            return Color.white;
        if (material.Contains("BrightColors", StringComparison.OrdinalIgnoreCase))
            return new Color(0.055f, 0.82f, 0.18f, alpha ? 0.88f : 1f);
        if (material.Contains("Shadow", StringComparison.OrdinalIgnoreCase) ||
            material.Contains("Smoke", StringComparison.OrdinalIgnoreCase))
            return new Color(0.045f, 0.052f, 0.047f, alpha ? 0.86f : 1f);
        if (material.Contains("Ember", StringComparison.OrdinalIgnoreCase))
            return new Color(0.025f, 0.58f, 0.13f, 0.62f);
        if (material.Contains("Shock", StringComparison.OrdinalIgnoreCase) || material.Contains("Rune", StringComparison.OrdinalIgnoreCase))
            return SoulCyan;
        return SoulGreen;
    }

    static Vector4 ScrollFor(string material) => material switch
    {
        "M_PrimaryTrails" => new Vector4(0.25f, 0f, 0f, 0f),
        "M_ImpactShockwave" => new Vector4(0f, -1f, 0f, 0f),
        "M_Shockwave" => new Vector4(0f, 1f, 0f, 0f),
        "M_ShockwaveFlame" => new Vector4(0f, -1f, 0f, 0f),
        "M_SiphonImpact" => new Vector4(0f, -0.2f, 0f, 0f),
        "M_SiphonSouls" => new Vector4(0f, -0.2f, 0f, 0f),
        "M_SoulEmbers" => new Vector4(0.2f, 0.2f, 0f, 0f),
        "M_SpeedBlur" => new Vector4(0f, -0.325f, 0f, 0f),
        "M_UltArc_Expanding" => new Vector4(0.25f, -0.3f, 0f, 0f),
        "M_SevarogSpeed" => new Vector4(0f, -0.2f, 0f, 0f),
        "M_SevarogSpeed2" => new Vector4(0f, -0.2f, 0f, 0f),
        _ => Vector4.zero,
    };

    static float IntensityFor(string material) => material switch
    {
        "M_PrimaryTrails" => 1f,
        "M_SoulEmbers" => 1f,
        "M_UltArc_Expanding" => 1f,
        var value when value.Contains("Spark", StringComparison.OrdinalIgnoreCase) => 1f,
        _ => 1f,
    };

    static GameObject Composite(string name, Dictionary<string, GameObject> systems, params string[] names)
    {
        GameObject root = new(name);
        foreach (string systemName in names)
        {
            if (!systems.TryGetValue(systemName, out GameObject source))
                throw new KeyNotFoundException($"Cascade composite source is absent: {systemName}");
            GameObject child = (GameObject)PrefabUtility.InstantiatePrefab(source, root.transform);
            child.transform.localPosition = Vector3.zero;
            child.transform.localRotation = Quaternion.identity;
            AddSystemSocketFallback(child, systemName);
            if (systemName.Equals(
                    "P_SevarogFaceGlowActivate",
                    StringComparison.OrdinalIgnoreCase))
            {
                ConfigureFaceGlowForUnity(child);
            }
            if (systemName.Equals(
                    "P_Sevarog_Melee_SucessfulImpact",
                    StringComparison.OrdinalIgnoreCase))
            {
                ConfigureMeleeImpactPalette(child);
            }
        }
        string path = CompositePrefabDir + name + ".prefab";
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        UnityEngine.Object.DestroyImmediate(root);
        return prefab;
    }

    static GameObject CompositeDetached(
        string name,
        Dictionary<string, GameObject> systems,
        params string[] names)
    {
        GameObject root = new(name);
        foreach (string systemName in names)
        {
            if (!systems.TryGetValue(systemName, out GameObject source))
                throw new KeyNotFoundException(
                    $"Cascade composite source is absent: {systemName}");
            GameObject child = (GameObject)PrefabUtility.InstantiatePrefab(
                source, root.transform);
            child.transform.SetLocalPositionAndRotation(
                Vector3.zero, Quaternion.identity);
            foreach (SevarogParticleSocketBinding binding in
                     child.GetComponentsInChildren<SevarogParticleSocketBinding>(true))
            {
                UnityEngine.Object.DestroyImmediate(binding);
            }
        }
        string path = CompositePrefabDir + name + ".prefab";
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        UnityEngine.Object.DestroyImmediate(root);
        return prefab;
    }

    static void AddSystemSocketFallback(GameObject system, string systemName)
    {
        string socket = systemName switch
        {
            "P_FaceDark" => "head",
            "P_SevarogFaceGlowActivate" => "FX_Head",
            "P_SevarogComet" => "HammerCenter",
            "P_SevarogTrailsDash" => "HammerCenter",
            _ => null,
        };
        if (socket == null)
            return;

        SevarogParticleSocketBinding binding =
            system.AddComponent<SevarogParticleSocketBinding>();
        binding.Configure(
            new[] { socket },
            Vector3.zero,
            true,
            false,
            true,
            systemName.Equals(
                "P_SevarogComet",
                StringComparison.OrdinalIgnoreCase));
    }

    static void ConfigureMeleeImpactPalette(GameObject system)
    {
        const string VariantPath =
            MaterialDir + "M_ShadowSwirls_v4_MeleeGreen.mat";
        Material greenSmoke = AssetDatabase.LoadAssetAtPath<Material>(
            VariantPath);

        foreach (ParticleSystem particles in
                 system.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystemRenderer renderer =
                particles.GetComponent<ParticleSystemRenderer>();
            Material source = renderer != null
                ? renderer.sharedMaterial
                : null;
            if (source == null)
                continue;

            if (source.name.Equals(
                    "M_ShadowSwirls_v4",
                    StringComparison.OrdinalIgnoreCase))
            {
                if (greenSmoke == null)
                {
                    greenSmoke = new Material(source)
                    {
                        name = "M_ShadowSwirls_v4_MeleeGreen",
                    };
                    AssetDatabase.CreateAsset(greenSmoke, VariantPath);
                }
                else greenSmoke.CopyPropertiesFromMaterial(source);

                greenSmoke.SetColor(
                    "_LightColor",
                    new Color(0.42f, 1f, 0f, 1f));
                greenSmoke.SetColor(
                    "_DarkColor",
                    new Color(0.035f, 0.2f, 0f, 1f));
                EditorUtility.SetDirty(greenSmoke);
                renderer.sharedMaterial = greenSmoke;
            }
            else if (source.name.Equals(
                         "M_ImpactShockwave",
                         StringComparison.OrdinalIgnoreCase))
            {
                ParticleSystem.MainModule main = particles.main;
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(4.1667f, 10f, 0f, 1f));
            }
        }
    }

    static void ConfigureFaceGlowForUnity(GameObject system)
    {
        // UE's legacy particle-light brightness is not numerically equivalent
        // to a URP point-light intensity. Copying the raw HDR product made the
        // face pulse flood the entire torso. Keep the original single light and
        // ray mesh, but normalize the light to the compact glow seen in Cascade.
        foreach (ParticleSystem particles in
                 system.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystemRenderer renderer =
                particles.GetComponent<ParticleSystemRenderer>();
            if (renderer != null &&
                renderer.renderMode == ParticleSystemRenderMode.Mesh)
            {
                ParticleSystem.MainModule main = particles.main;
                ParticleSystem.MinMaxCurve source = main.startRotationX;
                main.startRotationX = new ParticleSystem.MinMaxCurve(
                    -source.constantMax,
                    -source.constantMin);
            }

            ParticleSystem.LightsModule lights = particles.lights;
            if (!lights.enabled)
                continue;
            lights.intensityMultiplier = 2.25f;
            lights.rangeMultiplier = 0.55f;
            lights.maxLights = 1;
        }
    }

    static CascadeObject ObjectOf(CascadeEmitter emitter, string className) =>
        emitter.objects?.FirstOrDefault(item =>
            item.@class == className && ModuleEnabled(item));

    static IEnumerable<CascadeObject> ObjectsOf(
        CascadeEmitter emitter,
        string className) =>
        (emitter.objects ?? Array.Empty<CascadeObject>())
            .Where(item => item.@class == className && ModuleEnabled(item));

    static bool ModuleEnabled(CascadeObject module) =>
        !string.Equals(
            Property(module, "bEnabled"),
            "False",
            StringComparison.OrdinalIgnoreCase);

    static string Property(CascadeObject obj, string key) =>
        obj?.properties?.FirstOrDefault(item => item.key == key)?.value;

    static bool Bool(CascadeObject obj, string key, bool fallback)
    {
        string value = Property(obj, key);
        return value == null ? fallback : value.Equals("True", StringComparison.OrdinalIgnoreCase);
    }

    static int Int(CascadeObject obj, string key, int fallback) =>
        int.TryParse(Property(obj, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

    static float Float(CascadeObject obj, string key, float fallback) =>
        float.TryParse(Property(obj, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : fallback;

    static float Rate(CascadeObject spawn)
    {
        float[] values = TableValues(Property(spawn, "Rate"));
        return values.Length > 0 ? Mathf.Max(0f, values.Max()) : 0f;
    }

    static int BurstMax(CascadeObject spawn) => (spawn?.properties ?? Array.Empty<CascadeProperty>())
        .Where(item => item.key.StartsWith("BurstList(", StringComparison.Ordinal))
        .Select(item => NamedInt(item.value, "Count", 0)).DefaultIfEmpty(0).Max();

    static (float min, float max) Range(CascadeObject obj, string key, float fallbackMin, float fallbackMax)
    {
        string value = Property(obj, key);
        if (value == null) return (fallbackMin, fallbackMax);
        float min = NamedFloat(value, "MinValue", float.NaN);
        float max = NamedFloat(value, "MaxValue", float.NaN);
        float[] table = TableValues(value);
        if (float.IsNaN(min)) min = table.Length > 0 ? table.Min() : fallbackMin;
        if (float.IsNaN(max)) max = table.Length > 0 ? table.Max() : fallbackMax;
        return (Mathf.Min(min, max), Mathf.Max(min, max));
    }

    static (Vector3 min, Vector3 max) VectorRange(CascadeObject obj, string key, Vector3 fallbackMin, Vector3 fallbackMax)
    {
        string value = Property(obj, key);
        if (value == null) return (fallbackMin, fallbackMax);
        Vector3 min = NamedVector(value, "MinValueVec", fallbackMin);
        Vector3 max = NamedVector(value, "MaxValueVec", fallbackMax);
        float[] table = TableValues(value);
        if (!value.Contains("MinValueVec=", StringComparison.Ordinal) && table.Length >= 3)
            min = new Vector3(table[0], table[1], table[2]);
        if (!value.Contains("MaxValueVec=", StringComparison.Ordinal) && table.Length >= 6)
            max = new Vector3(table[^3], table[^2], table[^1]);
        return (Vector3.Min(min, max), Vector3.Max(min, max));
    }

    static Vector3 Vector(CascadeObject obj, string key, Vector3 fallback)
    {
        string value = Property(obj, key);
        if (value == null) return fallback;
        float[] table = TableValues(value);
        return table.Length >= 3
            ? new Vector3(table[0], table[1], table[2])
            : fallback;
    }

    static Vector2 Vector2Value(
        CascadeObject obj,
        string key,
        Vector2 fallback)
    {
        string value = Property(obj, key);
        if (string.IsNullOrEmpty(value))
            return fallback;
        Match match = Regex.Match(
            value,
            $@"X=({NumberRegex}),Y=({NumberRegex})");
        return match.Success
            ? new Vector2(
                Parse(match.Groups[1].Value),
                Parse(match.Groups[2].Value))
            : fallback;
    }

    static ParticleSystem.MinMaxGradient StartColorRange(
        CascadeObject color,
        float? alphaOverride = null)
    {
        if (color == null)
            return new ParticleSystem.MinMaxGradient(Color.white);
        (Vector3 minimum, Vector3 maximum) = VectorRange(
            color,
            "StartColor",
            Vector3.one,
            Vector3.one);
        (float alphaMin, float alphaMax) = Range(
            color,
            "StartAlpha",
            1f,
            1f);
        Color minColor = new(
            minimum.x,
            minimum.y,
            minimum.z,
            alphaOverride ?? Mathf.Clamp01(alphaMin));
        Color maxColor = new(
            maximum.x,
            maximum.y,
            maximum.z,
            alphaOverride ?? Mathf.Clamp01(alphaMax));
        return new ParticleSystem.MinMaxGradient(minColor, maxColor);
    }

    static float[] TableValues(string value)
    {
        if (string.IsNullOrEmpty(value)) return Array.Empty<float>();
        int start = value.IndexOf("Values=(", StringComparison.Ordinal);
        if (start < 0) return Array.Empty<float>();
        start += 8;
        int end = value.IndexOf(')', start);
        if (end < 0) return Array.Empty<float>();
        return NumberRegex.Matches(value[start..end]).Select(match =>
            float.Parse(match.Value, CultureInfo.InvariantCulture)).ToArray();
    }

    static AnimationCurve SampleCurve(string value, int component, int maxKeys, bool saturate)
    {
        float[] values = TableValues(value);
        if (values.Length == 0) return null;
        int stride = Mathf.Max(1, NamedInt(value, "EntryStride", 1));
        int entries = Mathf.Max(1, values.Length / stride);
        component = Mathf.Clamp(component, 0, stride - 1);
        int keyCount = Mathf.Clamp(entries, 2, maxKeys);
        Keyframe[] keys = new Keyframe[keyCount];
        for (int i = 0; i < keyCount; i++)
        {
            float time = keyCount == 1 ? 0f : i / (float)(keyCount - 1);
            int sourceIndex = Mathf.RoundToInt(time * (entries - 1)) * stride + component;
            float sample = values[Mathf.Clamp(sourceIndex, 0, values.Length - 1)];
            keys[i] = new Keyframe(time, saturate ? Mathf.Clamp01(sample) : Mathf.Max(0f, sample));
        }
        return new AnimationCurve(keys);
    }

    static AnimationCurve SampleVectorCurve(string value, int component, int maxKeys)
    {
        float[] values = TableValues(value);
        if (values.Length == 0) return null;
        int stride = Mathf.Max(1, NamedInt(value, "EntryStride", 3));
        int entries = Mathf.Max(1, NamedInt(value, "EntryCount", values.Length / stride));
        component = Mathf.Clamp(component, 0, stride - 1);
        int keyCount = Mathf.Clamp(entries, 2, maxKeys);
        Keyframe[] keys = new Keyframe[keyCount];
        for (int i = 0; i < keyCount; i++)
        {
            float time = keyCount == 1 ? 0f : i / (float)(keyCount - 1);
            int sourceEntry = entries == 1
                ? 0
                : Mathf.RoundToInt(time * (entries - 1));
            int sourceIndex = sourceEntry * stride + component;
            keys[i] = new Keyframe(
                time,
                values[Mathf.Clamp(sourceIndex, 0, values.Length - 1)]);
        }
        return new AnimationCurve(keys);
    }

    static AnimationCurve MultiplyVectorCurves(
        IEnumerable<CascadeObject> modules,
        string property,
        int component)
    {
        List<AnimationCurve> curves = modules
            .Select(module => SampleVectorCurve(
                Property(module, property),
                component,
                32))
            .Where(curve => curve != null)
            .ToList();
        if (curves.Count == 0)
            return null;

        const int SampleCount = 32;
        Keyframe[] keys = new Keyframe[SampleCount];
        for (int i = 0; i < SampleCount; i++)
        {
            float time = i / (float)(SampleCount - 1);
            float value = 1f;
            foreach (AnimationCurve curve in curves)
                value *= curve.Evaluate(time);
            keys[i] = new Keyframe(time, value);
        }
        return new AnimationCurve(keys);
    }

    static float NamedFloat(string value, string name, float fallback)
    {
        if (string.IsNullOrEmpty(value)) return fallback;
        Match match = Regex.Match(value, $@"(?:^|[,\(]){Regex.Escape(name)}=({NumberRegex})");
        return match.Success && float.TryParse(match.Groups[1].Value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out float result) ? result : fallback;
    }

    static int NamedInt(string value, string name, int fallback) =>
        Mathf.RoundToInt(NamedFloat(value, name, fallback));

    static Vector3 NamedVector(string value, string name, Vector3 fallback)
    {
        Match match = Regex.Match(value ?? string.Empty,
            $@"{Regex.Escape(name)}=\(X=({NumberRegex}),Y=({NumberRegex}),Z=({NumberRegex})\)");
        if (!match.Success) return fallback;
        return new Vector3(Parse(match.Groups[1].Value), Parse(match.Groups[2].Value), Parse(match.Groups[3].Value));
    }

    static float Parse(string value) => float.Parse(value, CultureInfo.InvariantCulture);
    static Vector3 UnrealVector(Vector3 value) => new(value.x * UnrealToUnity, value.z * UnrealToUnity, value.y * UnrealToUnity);
    static Vector3 BoneLocalVector(Vector3 value) => value * UnrealToUnity;

    static string AssetName(string reference)
    {
        if (string.IsNullOrEmpty(reference)) return string.Empty;
        Match match = Regex.Match(reference, @"'([^']+)'" );
        string value = match.Success ? match.Groups[1].Value : reference.Trim('"');
        return value[(value.LastIndexOf('.') + 1)..];
    }

    static Texture2D FindTexture(string name)
    {
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Texture2D", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        return Texture2D.whiteTexture;
    }

    static Mesh FindMesh(string name)
    {
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Model", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().FirstOrDefault();
        }
        return null;
    }
}
