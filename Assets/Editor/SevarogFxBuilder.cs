using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Builds Unity ParticleSystem prefabs from the exported UE FX sources.</summary>
public static class SevarogFxBuilder
{
    const string Root = "Assets/VFX/Sevarog/";
    const string MaterialDir = Root + "Materials/";
    const string PrefabDir = Root + "Prefabs/";
    const string VisualPath = "Assets/Characters/Sevarog/Prefabs/Default/SevarogBossVisual.prefab";
    const string CompositePath = "Assets/Characters/Sevarog/Prefabs/Default/SevarogBossVisualFx.prefab";

    static readonly Color SoulGreen = new(0.08f, 1f, 0.42f, 1f);
    static readonly Color SoulCyan = new(0.05f, 0.82f, 0.9f, 1f);

    [MenuItem("Tools/NAN2026/Sevarog/Build FX")]
    public static void Build()
    {
        Directory.CreateDirectory(MaterialDir);
        Directory.CreateDirectory(PrefabDir);

        SevarogCascadeImporter.CompositeSet cascade = SevarogCascadeImporter.BuildCompositeSet();
        GameObject fallingStrike = BuildDetachedSmokeSource(
            "FX_Sevarog_SoulFallingStrike",
            cascade.siphonFallingHand);

        // Final gameplay wiring deliberately contains only converted Unreal
        // source systems.  Do not layer hand-authored "visibility" particles
        // on top: fidelity work belongs in the source emitter/material mapping.
        // The repeated falling zone uses only the original GhostHand system's
        // black-fog emitters. Its hand meshes and soul embers belong to the
        // Soul Siphon presentation and must not appear in this ground strike.
        BuildComposite(cascade.ambient, cascade.intro, cascade.weapon,
            cascade.melee, cascade.dash, cascade.siphonCast,
            cascade.siphonImpact, fallingStrike,
            cascade.subjugateCharge, cascade.subjugate,
            cascade.ultimateCharge, cascade.ultimateRelease, null);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Sevarog FX] Original Cascade-only visual rebuilt.");
    }

    static GameObject BuildDetachedSmokeSource(string name, GameObject source)
    {
        string path = PrefabDir + name + ".prefab";
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        try
        {
            instance.name = name;
            foreach (SevarogParticleSocketBinding binding in
                     instance.GetComponentsInChildren<SevarogParticleSocketBinding>(true))
            {
                UnityEngine.Object.DestroyImmediate(binding);
            }

            ParticleSystem[] systems =
                instance.GetComponentsInChildren<ParticleSystem>(true);
            foreach (ParticleSystem system in systems)
            {
                ParticleSystemRenderer renderer =
                    system.GetComponent<ParticleSystemRenderer>();
                Material material = renderer != null
                    ? renderer.sharedMaterial
                    : null;
                bool isOriginalBlackFog = material != null &&
                    material.name.StartsWith(
                        "M_ShadowSwirls",
                        StringComparison.OrdinalIgnoreCase);
                if (!isOriginalBlackFog)
                    UnityEngine.Object.DestroyImmediate(system.gameObject);
            }

            return PrefabUtility.SaveAsPrefabAsset(instance, path);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    static Material Material(string assetName, string textureName, bool alpha,
                             Color tint, float intensity)
    {
        Shader shader = Shader.Find(alpha ? "NAN2026/VFX/Sevarog Alpha"
                                          : "NAN2026/VFX/Sevarog Additive");
        if (shader == null)
            throw new InvalidOperationException("Sevarog FX shader is not compiled.");

        string path = MaterialDir + assetName + ".mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = assetName };
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
        }

        Texture2D texture = Find<Texture2D>(textureName);
        mat.SetTexture("_BaseMap", texture);
        mat.SetColor("_Tint", tint);
        if (mat.HasProperty("_Intensity"))
            mat.SetFloat("_Intensity", intensity);
        mat.SetFloat("_MaskMode", alpha ? 1f : 0f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material SoulMeshMaterial()
    {
        Shader shader = Shader.Find("NAN2026/VFX/Sevarog Soul Mesh");
        if (shader == null)
            throw new InvalidOperationException("Sevarog soul mesh shader is not compiled.");

        string path = MaterialDir + "M_Sevarog_GameplayHand.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = "M_Sevarog_GameplayHand" };
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
        }
        mat.SetColor("_Tint", new Color(0.018f, 0.36f, 0.07f, 1f));
        mat.SetFloat("_Intensity", 0.85f);
        mat.SetFloat("_Opacity", 0.58f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static T Find<T>(string name) where T : UnityEngine.Object
    {
        string[] guids = AssetDatabase.FindAssets(name + " t:" + typeof(T).Name,
            new[] { Root });
        T fallback = null;
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path).Equals(name,
                    StringComparison.OrdinalIgnoreCase))
            {
                T asset = AssetDatabase.LoadAssetAtPath<T>(path);
                fallback ??= asset;
                // The UE export contains an "Inky" duplicate whose RGB is
                // intentionally almost black. It is useful for the original
                // layered material, but becomes invisible in our single-pass
                // WebGL particle shader. Prefer the full-range source atlas.
                if (!path.Replace('\\', '/').Contains("/Inky/"))
                    return asset;
            }
        }
        if (fallback != null)
            return fallback;
        throw new FileNotFoundException($"Sevarog FX asset not found: {name}");
    }

    static GameObject BuildAmbient(Material smoke, Material spark, Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_Ambient");
        ParticleSystem shadow = Particle(root.transform, "Shadow Swirls", smoke, true,
            2.1f, 6f, 0, new Vector2(1.4f, 2.4f), new Vector2(0.6f, 1.15f),
            0.65f, ParticleSystemShapeType.Sphere, new Color(0.12f, 0.55f, 0.25f, 0.4f));
        ConfigureSheet(shadow, 8, 8);
        Particle(root.transform, "Soul Embers", spark, true, 1.35f, 14f, 0,
            new Vector2(0.035f, 0.11f), new Vector2(0.35f, 1.1f), 0.85f,
            ParticleSystemShapeType.Sphere, SoulGreen);
        Particle(root.transform, "Chest Pulse", flare, true, 1.25f, 1.2f, 0,
            new Vector2(0.18f, 0.36f), Vector2.zero, 0.18f,
            ParticleSystemShapeType.Sphere, SoulCyan);
        return Save(root);
    }

    static GameObject BuildWeaponTrail(Material spark, Material smoke)
    {
        GameObject root = NewRoot("FX_Sevarog_WeaponTrail");
        // P_SevarogTrails is four overlapping Weapon_01 spark emitters in UE,
        // each at 100/s, 0.25-0.5 s lifetime, 3-6 cm size and a 20 cm sphere.
        for (int i = 0; i < 4; i++)
        {
            Color tint = i == 3
                ? new Color(0.18f, 1f, 0.28f, 0.92f)
                : new Color(0.08f, 0.86f, 0.2f, 0.82f);
            ParticleSystem weaponEmbers = Particle(
                root.transform, $"Weapon Trail Layer {i + 1}", spark, true,
                0.5f, 100f, 0, new Vector2(0.03f, 0.06f),
                new Vector2(0.05f, 0.28f), 0.2f,
                ParticleSystemShapeType.Sphere, tint);
            ParticleSystem.MainModule main = weaponEmbers.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
            weaponEmbers.transform.localPosition =
                new Vector3(0f, 0f, 0.45f + i * 0.5f);
            ConfigureSparkShape(weaponEmbers);
        }
        root.SetActive(false);
        return Save(root);
    }

    static GameObject BuildIntro(Material smoke, Material spark, Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_LevelStart_Gameplay");
        // Unreal P_Sevarog_LevelStart consists entirely of weapon-bound layers:
        // four soul-ember emitters, two long black smoke emitters and one impact
        // flash. Reproduce that topology instead of erupting from the body.
        for (int i = 0; i < 4; i++)
        {
            ParticleSystem souls = Particle(
                root.transform, $"Weapon Soul Embers {i + 1}", spark, false,
                3f, 60f, 40, new Vector2(0.08f, 0.13f),
                new Vector2(0.18f, 0.8f), 0.32f,
                ParticleSystemShapeType.Sphere,
                new Color(0.08f, 0.95f, 0.24f, 0.9f));
            ParticleSystem.MainModule soulsMain = souls.main;
            soulsMain.startLifetime = new ParticleSystem.MinMaxCurve(2f, 3f);
            SetSingleBurst(souls, 0.4f, 20, 60);
            ConfigureSparkShape(souls);
            BindSocket(souls, "weapon_r", Vector3.zero);
        }

        for (int i = 0; i < 2; i++)
        {
            ParticleSystem weaponSmoke = Particle(
                root.transform, $"Weapon Black Smoke {i + 1}", smoke, false,
                3f, 0f, 7, new Vector2(0.4f, 0.6f),
                new Vector2(0.05f, 0.28f), 0.18f,
                ParticleSystemShapeType.Sphere, Color.white);
            ParticleSystem.MainModule smokeMain = weaponSmoke.main;
            smokeMain.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 3f);
            smokeMain.startSize3D = true;
            smokeMain.startSizeX = new ParticleSystem.MinMaxCurve(1.5f, 3f);
            smokeMain.startSizeY = new ParticleSystem.MinMaxCurve(0.4f, 0.6f);
            smokeMain.startSizeZ = new ParticleSystem.MinMaxCurve(0.4f, 0.6f);
            SetSingleBurst(weaponSmoke, 0.45f, 6, 8);
            ConfigureSheet(weaponSmoke, 8, 8);
            BindSocket(weaponSmoke, "weapon_r", Vector3.zero);
        }

        ParticleSystem impact = Particle(
            root.transform, "Weapon Impact Light", flare, false, 3f, 0f, 1,
            new Vector2(0.7f, 1.15f), Vector2.zero, 0f,
            ParticleSystemShapeType.Sphere,
            new Color(0.48f, 1f, 0.08f, 0.9f));
        SetSingleBurst(impact, 1.2f, 1, 1);
        BindSocket(impact, "Impact", new Vector3(0f, 0f, 0.5f));
        return Save(root);
    }

    static GameObject BuildFallingSoulStrike(
        Material hand,
        Material smoke,
        Material spark,
        Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_SoulFallingStrike_Gameplay");

        // The gameplay strike is based on Sevarog's vertical soul mass rather
        // than the detached GhostHand preview mesh.  The original Siphon and
        // Spiral meshes form a dense descending core while the Shuriken layers
        // reproduce Cascade's black wake and green soul motes on WebGL.
        string[] soulMeshes =
        {
            "SM_Sevarog_Comet_v1",
            "SM_Sevarog_Siphon_v1",
            "SM_Sevarog_Spiral_v1",
        };
        for (int i = 0; i < soulMeshes.Length; i++)
        {
            Mesh mesh = FindMeshAsset(soulMeshes[i]);
            if (mesh == null)
                continue;
            GameObject soulObject = new($"Descending Soul Mass {i + 1}");
            soulObject.transform.SetParent(root.transform, false);
            soulObject.transform.localPosition = i == 0
                ? new Vector3(0f, -0.7f, 0f)
                : Vector3.zero;
            soulObject.transform.localRotation = Quaternion.Euler(
                i == 0 ? 180f : 0f, i * 67f, 0f);
            soulObject.transform.localScale = i == 0
                ? new Vector3(2.5f, 3.6f, 2.5f)
                : i == 1
                    ? new Vector3(5.2f, 7.2f, 5.2f)
                    : new Vector3(7.5f, 5.5f, 7.5f);
            soulObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = soulObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = hand;
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        for (int i = 0; i < 3; i++)
        {
            ParticleSystem wake = Particle(
                root.transform, $"Descending Black Wake {i + 1}", smoke, true,
                0.9f + i * 0.18f, 18f, 7,
                new Vector2(0.65f, 1.45f), new Vector2(0.15f, 0.75f),
                0.7f + i * 0.22f, ParticleSystemShapeType.Sphere,
                new Color(0.3f, 0.38f, 0.32f, 0.92f));
            ParticleSystem.MainModule wakeMain = wake.main;
            wakeMain.startSize3D = true;
            wakeMain.startSizeX = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            wakeMain.startSizeY = new ParticleSystem.MinMaxCurve(1.8f, 3.8f);
            wakeMain.startSizeZ = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            ConfigureSheet(wake, 8, 8);
        }

        ParticleSystem shards = Particle(
            root.transform, "Descending Soul Shards", spark, true,
            0.55f, 42f, 14, new Vector2(0.035f, 0.11f),
            new Vector2(0.8f, 2.4f), 0.9f,
            ParticleSystemShapeType.Sphere, SoulGreen);
        ConfigureSparkShape(shards);

        ParticleSystem core = Particle(
            root.transform, "Descending Soul Core", flare, true,
            0.28f, 5f, 2, new Vector2(0.5f, 0.9f),
            Vector2.zero, 0.12f, ParticleSystemShapeType.Sphere,
            new Color(0.12f, 1f, 0.28f, 0.9f));
        core.transform.localPosition = new Vector3(0f, -0.45f, 0f);

        AddFallingSoulTrail(root.transform, spark);
        return Save(root);
    }

    static GameObject BuildSoulSiphonImpact(
        Material smoke,
        Material spark,
        Material flare,
        Material shockwave)
    {
        GameObject root = NewRoot("FX_Sevarog_SoulSiphonImpact_Gameplay");
        Particle(root.transform, "Impact Core", flare, false, 0.4f, 0f, 3,
            new Vector2(0.65f, 1.15f), Vector2.zero, 0.05f,
            ParticleSystemShapeType.Sphere,
            new Color(0.16f, 1f, 0.3f, 0.95f));
        Particle(root.transform, "Ground Soul Ring", shockwave, false, 0.8f,
            0f, 2, new Vector2(1.7f, 2.5f), Vector2.zero, 0f,
            ParticleSystemShapeType.Circle,
            new Color(0.07f, 0.78f, 0.2f, 0.72f), true);
        ParticleSystem smokeBurst = Particle(
            root.transform, "Impact Black Smoke", smoke, false,
            1.1f, 0f, 16, new Vector2(0.75f, 1.65f),
            new Vector2(1.2f, 3.8f), 0.8f,
            ParticleSystemShapeType.Hemisphere,
            new Color(0.28f, 0.34f, 0.29f, 0.9f));
        ConfigureSheet(smokeBurst, 8, 8);
        ParticleSystem debris = Particle(
            root.transform, "Impact Soul Debris", spark, false,
            0.75f, 0f, 44, new Vector2(0.025f, 0.1f),
            new Vector2(3.5f, 8.5f), 0.65f,
            ParticleSystemShapeType.Hemisphere, SoulGreen);
        ConfigureSparkShape(debris);
        return Save(root);
    }

    static GameObject BuildLongChargePrep(
        Material smoke,
        Material spark,
        Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_LongChargePrep");
        ParticleSystem gathering = Particle(
            root.transform, "Gathering Shadow", smoke, true, 0.8f, 24f, 8,
            new Vector2(0.35f, 0.9f), new Vector2(0.15f, 0.8f), 1.15f,
            ParticleSystemShapeType.Sphere,
            new Color(0.012f, 0.035f, 0.02f, 0.82f));
        ConfigureSheet(gathering, 8, 8);
        ParticleSystem chargeSparks = Particle(root.transform, "Charge Sparks", spark, true, 0.42f, 32f, 10,
            new Vector2(0.025f, 0.085f), new Vector2(0.2f, 1.4f), 0.85f,
            ParticleSystemShapeType.Sphere, SoulGreen);
        ConfigureSparkShape(chargeSparks);
        ParticleSystem core = Particle(
            root.transform, "Charge Core", flare, true, 0.38f, 3f, 1,
            new Vector2(0.42f, 0.68f), Vector2.zero, 0.08f,
            ParticleSystemShapeType.Sphere, SoulGreen);
        core.transform.localPosition = new Vector3(0f, 1.35f, 0.15f);
        return Save(root);
    }

    static GameObject BuildCounterCharge(
        Material smoke,
        Material spark,
        Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_CounterCharge");
        for (int i = 0; i < 2; i++)
        {
            ParticleSystem shadow = Particle(
                root.transform, $"Blade Charge Smoke {i + 1}", smoke, true,
                1.1f + i * 0.18f, 13f, 4,
                new Vector2(0.3f, 0.72f), new Vector2(0.04f, 0.22f),
                0.22f, ParticleSystemShapeType.Sphere, Color.white);
            ConfigureSheet(shadow, 8, 8);
            BindSocket(shadow, "HammerCenter", new Vector3(0f, 0f, 1.2f));

            ParticleSystem embers = Particle(
                root.transform, $"Blade Charge Embers {i + 1}", spark, true,
                0.55f, 38f, 8, new Vector2(0.035f, 0.075f),
                new Vector2(0.12f, 0.7f), 0.28f,
                ParticleSystemShapeType.Sphere,
                new Color(0.07f, 0.9f, 0.2f, 0.85f));
            ConfigureSparkShape(embers);
            BindSocket(embers, "HammerCenter", new Vector3(0f, 0f, 1.2f));
        }

        ParticleSystem core = Particle(
            root.transform, "Blade Charge Core", flare, true,
            0.4f, 2.5f, 1, new Vector2(0.2f, 0.34f),
            Vector2.zero, 0.03f, ParticleSystemShapeType.Sphere,
            new Color(0.1f, 0.9f, 0.24f, 0.78f));
        BindSocket(core, "HammerCenter", new Vector3(0f, 0f, 1.2f));
        return Save(root);
    }

    static GameObject BuildCounterRelease(
        Material smoke,
        Material spark,
        Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_CounterRelease");
        ParticleSystem flash = Particle(
            root.transform, "Heavy Swing Flash", flare, false,
            0.32f, 0f, 2, new Vector2(0.55f, 0.95f),
            Vector2.zero, 0.04f, ParticleSystemShapeType.Sphere,
            new Color(0.1f, 0.78f, 0.22f, 0.75f));
        flash.transform.localPosition = new Vector3(0f, 1.05f, 0.9f);

        ParticleSystem debris = Particle(
            root.transform, "Heavy Swing Soul Debris", spark, false,
            0.72f, 0f, 30, new Vector2(0.035f, 0.09f),
            new Vector2(3f, 7f), 0.35f,
            ParticleSystemShapeType.Hemisphere,
            new Color(0.06f, 0.82f, 0.18f, 0.78f));
        debris.transform.localPosition = new Vector3(0f, 0.9f, 0.9f);
        ConfigureSparkShape(debris);

        ParticleSystem shadow = Particle(
            root.transform, "Heavy Swing Shadow", smoke, false,
            0.9f, 0f, 9, new Vector2(0.45f, 1.05f),
            new Vector2(0.5f, 1.6f), 0.42f,
            ParticleSystemShapeType.Hemisphere, Color.white);
        shadow.transform.localPosition = new Vector3(0f, 0.75f, 0.75f);
        ConfigureSheet(shadow, 8, 8);
        return Save(root);
    }

    static GameObject BuildMeleeImpact(Material spark, Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_MeleeImpact");
        Particle(root.transform, "Impact Flash", flare, false, 0.35f, 0f, 2,
            new Vector2(0.4f, 0.75f), Vector2.zero, 0.05f,
            ParticleSystemShapeType.Sphere, SoulCyan);
        ParticleSystem impactSparks = Particle(root.transform, "Impact Sparks", spark, false, 0.65f, 0f, 24,
            new Vector2(0.025f, 0.075f), new Vector2(3.5f, 7f), 0.18f,
            ParticleSystemShapeType.Hemisphere, SoulGreen);
        ConfigureSparkShape(impactSparks);
        return Save(root);
    }

    static GameObject BuildDash(Material smoke, Material spark)
    {
        GameObject root = NewRoot("FX_Sevarog_Dash");
        ParticleSystem shadow = Particle(root.transform, "Dash Shadow", smoke, false,
            0.8f, 22f, 6, new Vector2(0.7f, 1.25f), new Vector2(0.1f, 0.6f),
            0.45f, ParticleSystemShapeType.Hemisphere, new Color(0.08f, 0.5f, 0.2f, 0.55f));
        ConfigureSheet(shadow, 8, 8);
        Particle(root.transform, "Dash Embers", spark, false, 0.55f, 0f, 18,
            new Vector2(0.025f, 0.065f), new Vector2(1.8f, 4f), 0.35f,
            ParticleSystemShapeType.Hemisphere, SoulGreen);
        return Save(root);
    }

    static GameObject BuildSoulSiphon(Material sigil, Material smoke, Material spark)
    {
        GameObject root = NewRoot("FX_Sevarog_SoulSiphon");
        Particle(root.transform, "Siphon Sigil", sigil, false, 1.3f, 0f, 1,
            new Vector2(2.2f, 2.2f), Vector2.zero, 0f,
            ParticleSystemShapeType.Circle, SoulCyan, true);
        ParticleSystem shadow = Particle(root.transform, "Siphon Souls", smoke, false,
            1.6f, 18f, 8, new Vector2(0.35f, 0.8f), new Vector2(0.8f, 2.4f),
            1.15f, ParticleSystemShapeType.Cone, SoulGreen);
        ConfigureSheet(shadow, 8, 8);
        Particle(root.transform, "Siphon Embers", spark, false, 1.2f, 20f, 12,
            new Vector2(0.025f, 0.08f), new Vector2(0.8f, 2.8f), 0.8f,
            ParticleSystemShapeType.Cone, SoulGreen);
        return Save(root);
    }

    static GameObject BuildSubjugate(Material sigil, Material shockwave, Material smoke, Material spark)
    {
        GameObject root = NewRoot("FX_Sevarog_SubjugateBlast");
        // The red gameplay telegraph already communicates the affected ring.
        // Keep the impact itself physical and shadow-heavy instead of drawing a
        // second bright cyan/green circle over the warning.
        ParticleSystem shadow = Particle(root.transform, "Blast Smoke", smoke, false,
            1.25f, 0f, 18, new Vector2(0.9f, 1.9f), new Vector2(1.8f, 4.6f),
            1.3f, ParticleSystemShapeType.Hemisphere,
            new Color(0.025f, 0.04f, 0.03f, 0.86f));
        ConfigureSheet(shadow, 8, 8);
        ParticleSystem blastEmbers = Particle(root.transform, "Blast Embers", spark, false, 0.9f, 0f, 36,
            new Vector2(0.025f, 0.095f), new Vector2(3f, 7.5f), 0.55f,
            ParticleSystemShapeType.Hemisphere, SoulGreen);
        ConfigureSparkShape(blastEmbers);
        return Save(root);
    }

    static GameObject BuildUltimate(Material sigil, Material shockwave, Material smoke,
                                    Material spark, Material flare)
    {
        GameObject root = NewRoot("FX_Sevarog_Ultimate");
        Particle(root.transform, "Ultimate Sigil", sigil, false, 1.7f, 0f, 1,
            new Vector2(5.2f, 5.2f), Vector2.zero, 0f,
            ParticleSystemShapeType.Circle, SoulCyan, true);
        Particle(root.transform, "Ultimate Rings", shockwave, false, 1.1f, 0f, 4,
            new Vector2(1.4f, 5.5f), Vector2.zero, 0f,
            ParticleSystemShapeType.Circle, SoulGreen, true);
        Particle(root.transform, "Ultimate Flash", flare, false, 0.55f, 0f, 4,
            new Vector2(0.8f, 1.6f), Vector2.zero, 0.1f,
            ParticleSystemShapeType.Sphere, SoulCyan);
        ParticleSystem shadow = Particle(root.transform, "Ultimate Souls", smoke, false,
            1.8f, 28f, 18, new Vector2(0.75f, 1.8f), new Vector2(1.5f, 5f),
            1.5f, ParticleSystemShapeType.Hemisphere, SoulGreen);
        ConfigureSheet(shadow, 8, 8);
        Particle(root.transform, "Ultimate Embers", spark, false, 1.4f, 0f, 72,
            new Vector2(0.025f, 0.1f), new Vector2(4f, 10f), 0.9f,
            ParticleSystemShapeType.Hemisphere, SoulGreen);
        return Save(root);
    }

    static ParticleSystem Particle(Transform parent, string name, Material material,
        bool loop, float lifetime, float rate, int burst, Vector2 size, Vector2 speed,
        float radius, ParticleSystemShapeType shapeType, Color color, bool horizontal = false)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = loop;
        main.duration = loop ? 2f : Mathf.Max(0.1f, lifetime * 0.75f);
        main.playOnAwake = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.7f, lifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startColor = color;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = loop ? 96 : Mathf.Max(16, burst * 2);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = rate;
        if (burst > 0)
        {
            ParticleSystem.Burst b = new() { time = 0f, minCount = (short)burst,
                maxCount = (short)burst, cycleCount = 1, probability = 1f };
            emission.SetBursts(new[] { b });
        }

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = radius > 0f;
        shape.shapeType = shapeType;
        shape.radius = radius;
        if (shapeType == ParticleSystemShapeType.Cone)
            shape.angle = 22f;

        ParticleSystem.ColorOverLifetimeModule colorLife = ps.colorOverLifetime;
        colorLife.enabled = true;
        colorLife.color = new ParticleSystem.MinMaxGradient(ColorGradient(color,
            new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 0f)));

        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = horizontal ? ParticleSystemRenderMode.HorizontalBillboard
                                         : ParticleSystemRenderMode.Billboard;
        renderer.sortingFudge = horizontal ? -1f : 0f;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    static void ConfigureSheet(ParticleSystem ps, int x, int y)
    {
        ParticleSystem.TextureSheetAnimationModule sheet = ps.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.numTilesX = x;
        sheet.numTilesY = y;
        sheet.cycleCount = 1;
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1f,
            AnimationCurve.Linear(0f, 0f, 1f, 1f));
    }

    static void SetSingleBurst(
        ParticleSystem ps,
        float time,
        short minCount,
        short maxCount)
    {
        ParticleSystem.EmissionModule emission = ps.emission;
        ParticleSystem.Burst burst = new()
        {
            time = time,
            minCount = minCount,
            maxCount = maxCount,
            cycleCount = 1,
            probability = 1f,
        };
        emission.SetBursts(new[] { burst });
    }

    static void BindSocket(
        ParticleSystem ps,
        string sourceSocket,
        Vector3 localOffset)
    {
        ps.gameObject.AddComponent<SevarogParticleSocketBinding>()
            .Configure(new[] { sourceSocket }, localOffset, true, false);
    }

    static void ConfigureSparkShape(ParticleSystem ps)
    {
        ParticleSystem.MainModule main = ps.main;
        main.startSize3D = false;

        // UE's soul embers use PSA_Velocity. A fixed tall billboard produced
        // vertical green bars regardless of travel direction; Unity's
        // stretched billboard is the direct behavioural equivalent.
        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.08f;
        renderer.lengthScale = 1.15f;
        renderer.cameraVelocityScale = 0f;
    }

    static Gradient ColorGradient(Color start, Color end)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[] { new GradientColorKey(start, 0f), new GradientColorKey(end, 1f) },
            new[] { new GradientAlphaKey(start.a, 0f), new GradientAlphaKey(end.a, 1f) });
        return gradient;
    }

    static GameObject NewRoot(string name) => new(name);

    static GameObject Save(GameObject root)
    {
        string path = PrefabDir + root.name + ".prefab";
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        UnityEngine.Object.DestroyImmediate(root);
        return prefab;
    }

    static GameObject MergePrefabs(
        string name,
        params GameObject[] sources)
    {
        GameObject root = NewRoot(name);
        foreach (GameObject source in sources)
        {
            if (source == null)
                continue;
            GameObject child = (GameObject)PrefabUtility.InstantiatePrefab(
                source, root.transform);
            child.transform.SetLocalPositionAndRotation(
                Vector3.zero, Quaternion.identity);
        }
        return Save(root);
    }

    static void BuildComposite(GameObject ambient, GameObject intro,
        GameObject weapon, GameObject melee,
        GameObject dash, GameObject siphonCast, GameObject siphonImpact,
        GameObject siphonFallingHand,
        GameObject subjugateCharge,
        GameObject subjugate, GameObject ultimateCharge,
        GameObject ultimateRelease, GameObject longChargePrep)
    {
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(VisualPath);
        if (source == null)
            throw new FileNotFoundException("Sevarog visual prefab missing", VisualPath);

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        try
        {
            instance.name = "SevarogBossVisualFx";
            Transform pelvis = FindChild(instance.transform, "pelvis") ?? instance.transform;
            Transform weaponBone = FindChild(instance.transform, "weapon_r") ??
                                   FindChild(instance.transform, "root_weapon_r") ??
                                   instance.transform;
            GameObject ambientInstance = (GameObject)PrefabUtility.InstantiatePrefab(ambient, pelvis);
            ambientInstance.transform.localPosition = Vector3.zero;
            GameObject weaponInstance = (GameObject)PrefabUtility.InstantiatePrefab(weapon, weaponBone);
            weaponInstance.transform.localPosition = Vector3.zero;
            weaponInstance.transform.localRotation = Quaternion.identity;

            GameObject sweepObject = new("Weapon Socket Sweep Trail");
            sweepObject.transform.SetParent(instance.transform, false);
            SevarogWeaponSweepTrail sweep =
                sweepObject.AddComponent<SevarogWeaponSweepTrail>();
            sweep.Configure(
                AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/VFX/Sevarog/Materials/Cascade/M_PrimaryTrails.mat"),
                0.22f,
                0.06f);

            SevarogFxController controller = instance.GetComponent<SevarogFxController>() ??
                                             instance.AddComponent<SevarogFxController>();
            SerializedObject so = new(controller);
            so.FindProperty("introPrefab").objectReferenceValue = intro;
            so.FindProperty("meleeImpactPrefab").objectReferenceValue = melee;
            so.FindProperty("dashPrefab").objectReferenceValue = dash;
            so.FindProperty("soulSiphonCastPrefab").objectReferenceValue = siphonCast;
            so.FindProperty("soulSiphonImpactPrefab").objectReferenceValue = siphonImpact;
            so.FindProperty("soulSiphonFallingStrikePrefab").objectReferenceValue =
                siphonFallingHand;
            so.FindProperty("donutGroundDecalMaterial").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/VFX/Sevarog/Materials/Decals/" +
                    "M_SevarogDonutCrackedGround.mat");
            so.FindProperty("subjugateChargePrefab").objectReferenceValue = subjugateCharge;
            so.FindProperty("subjugatePrefab").objectReferenceValue = subjugate;
            so.FindProperty("ultimateChargePrefab").objectReferenceValue = ultimateCharge;
            so.FindProperty("ultimateReleasePrefab").objectReferenceValue = ultimateRelease;
            so.FindProperty("longChargePrepPrefab").objectReferenceValue =
                longChargePrep;
            so.FindProperty("weaponTrail").objectReferenceValue = weaponInstance;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(instance, CompositePath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    static void AddFallingSoulTrail(Transform root, Material material)
    {
        GameObject trailObject = new("Falling Soul Trail");
        trailObject.transform.SetParent(root, false);
        trailObject.transform.localPosition = new Vector3(0f, 0.8f, 0f);

        TrailRenderer trail = trailObject.AddComponent<TrailRenderer>();
        trail.time = 0.48f;
        trail.minVertexDistance = 0.025f;
        trail.widthMultiplier = 1.55f;
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.22f),
            new Keyframe(0.18f, 1f),
            new Keyframe(1f, 0f));
        Gradient color = new();
        color.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.1f, 1f, 0.28f), 0f),
                new GradientColorKey(new Color(0.015f, 0.14f, 0.035f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0.82f, 0f),
                new GradientAlphaKey(0f, 1f),
            });
        trail.colorGradient = color;
        trail.sharedMaterial = material;
        trail.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = true;
    }

    static Transform FindChild(Transform root, string name)
    {
        if (root.name == name)
            return root;
        foreach (Transform child in root)
        {
            Transform found = FindChild(child, name);
            if (found != null)
                return found;
        }
        return null;
    }

    static Mesh FindMeshAsset(string name)
    {
        foreach (string guid in AssetDatabase.FindAssets(
                     name + " t:Model", new[] { Root + "Models" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Mesh mesh)
                    return mesh;
            }
        }
        return null;
    }
}
