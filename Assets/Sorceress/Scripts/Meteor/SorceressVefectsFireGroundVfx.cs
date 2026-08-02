using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds the meteor fire field from several instances of the Unity-native
/// Vefects VFX_Fire_01_Big_Smoke prefab.
/// </summary>
public sealed class SorceressVefectsFireGroundVfx : MonoBehaviour
{
    const int InstanceCount = 8;
    const int MaximumParticlesPerSystem = 128;
    const float VisualTailDuration = 1.6f;
    const float PerInstanceEmissionMultiplier = 0.62f;
    const float FieldFillScale = 2f;
    const string PrefabResourcePath =
        "VFX/Meteor/Imported/VFX_Fire_01_Big_Smoke/Particles/" +
        "VFX_Fire_01_Big_Smoke";

    static readonly Vector2[] PlacementPattern =
    {
        new(0f, 0f),
        new(0.63f, 0f),
        new(0.393f, 0.493f),
        new(-0.14f, 0.614f),
        new(-0.568f, 0.273f),
        new(-0.568f, -0.273f),
        new(-0.14f, -0.614f),
        new(0.393f, -0.493f)
    };

    static readonly float[] ScalePattern =
    {
        0.72f,
        0.59f,
        0.57f,
        0.58f,
        0.56f,
        0.6f,
        0.57f,
        0.59f
    };

    static bool loadAttempted;
    static bool missingPrefabLogged;
    static GameObject firePrefab;

    readonly List<ParticleSystem> instanceRoots = new(InstanceCount);

    float duration;
    float startedAt;
    bool emissionStopped;

    public static float TailDuration => VisualTailDuration;

    public static void PreloadAssets()
    {
        EnsurePrefab();
    }

    public void Initialize(float effectRadius, float effectDuration)
    {
        float radius = Mathf.Max(0.1f, effectRadius);
        duration = Mathf.Max(0.1f, effectDuration);
        startedAt = Time.time;
        if (!EnsurePrefab())
            return;

        GameObject fieldRoot = new("VFX_Fire_01_Big_Smoke_Field");
        fieldRoot.transform.SetParent(transform, false);
        fieldRoot.transform.localPosition = Vector3.up * 0.055f;
        // Keep every system inactive until prewarm and expensive duplicate
        // layers have been disabled.
        fieldRoot.SetActive(false);

        float effectScale = Mathf.Max(0.45f, radius / 3.5f);
        for (int index = 0; index < InstanceCount; index++)
        {
            GameObject instance = Instantiate(
                firePrefab,
                fieldRoot.transform,
                false);
            instance.name = $"VFX_Fire_01_Big_Smoke_Field_{index + 1:00}";
            Vector2 offset = PlacementPattern[index] * radius;
            instance.transform.localPosition = new Vector3(
                offset.x,
                0f,
                offset.y);
            instance.transform.localRotation = Quaternion.Euler(
                0f,
                19f + index * 57f,
                0f);
            float instanceScale =
                ScalePattern[index] * effectScale * FieldFillScale;
            instance.transform.localScale = Vector3.one * instanceScale;
            ParticleSystem instanceRoot = ConfigureInstance(instance, index);
            if (instanceRoot != null)
                instanceRoots.Add(instanceRoot);
        }

        fieldRoot.SetActive(true);
        foreach (ParticleSystem instanceRoot in instanceRoots)
        {
            if (instanceRoot != null &&
                instanceRoot.gameObject.activeInHierarchy)
            {
                instanceRoot.Play(true);
            }
        }
    }

    void Update()
    {
        if (emissionStopped || Time.time < startedAt + duration)
            return;

        emissionStopped = true;
        foreach (ParticleSystem instanceRoot in instanceRoots)
        {
            if (instanceRoot == null)
                continue;
            instanceRoot.Stop(
                true,
                ParticleSystemStopBehavior.StopEmitting);
        }
    }

    ParticleSystem ConfigureInstance(GameObject instance, int instanceIndex)
    {
        foreach (Light light in instance.GetComponentsInChildren<Light>(true))
            light.enabled = instanceIndex == 0;

        ParticleSystem[] instanceParticles =
            instance.GetComponentsInChildren<ParticleSystem>(true);
        for (int particleIndex = 0;
             particleIndex < instanceParticles.Length;
             particleIndex++)
        {
            ParticleSystem particle = instanceParticles[particleIndex];
            particle.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            particle.useAutoRandomSeed = false;
            particle.randomSeed = CreateSeed(instanceIndex, particleIndex);

            ParticleSystem.MainModule main = particle.main;
            main.stopAction = ParticleSystemStopAction.None;
            main.prewarm = false;
            main.playOnAwake = false;
            main.maxParticles = Mathf.Min(
                main.maxParticles,
                MaximumParticlesPerSystem);

            if (!ShouldEnableSystem(particle, instanceIndex))
            {
                particle.gameObject.SetActive(false);
                continue;
            }

            ParticleSystem.EmissionModule emission = particle.emission;
            if (emission.enabled)
            {
                emission.rateOverTimeMultiplier *=
                    PerInstanceEmissionMultiplier;
                emission.rateOverDistanceMultiplier *=
                    PerInstanceEmissionMultiplier;
            }

            // The source prefab uses a particle-light module. Retaining it on
            // every copy would multiply real-time lights by seven.
            ParticleSystem.LightsModule lights = particle.lights;
            if (instanceIndex != 0 && lights.enabled)
                lights.enabled = false;

        }

        return instance.GetComponent<ParticleSystem>();
    }

    static bool ShouldEnableSystem(
        ParticleSystem particle,
        int instanceIndex)
    {
        if (particle == null || instanceIndex == 0)
            return particle != null;

        string systemName = particle.gameObject.name;
        return systemName != "Heat Distortion" &&
               systemName != "Light" &&
               systemName != "Smoke Column";
    }

    static uint CreateSeed(int instanceIndex, int particleIndex)
    {
        unchecked
        {
            uint seed =
                0x51F15EEDu +
                (uint)(instanceIndex + 1) * 0x9E3779B9u +
                (uint)(particleIndex + 1) * 0x85EBCA6Bu;
            return seed == 0u ? 1u : seed;
        }
    }

    static bool EnsurePrefab()
    {
        if (loadAttempted)
            return firePrefab != null;
        loadAttempted = true;
        firePrefab = Resources.Load<GameObject>(PrefabResourcePath);
        if (firePrefab != null)
        {
            missingPrefabLogged = false;
            return true;
        }

        if (!missingPrefabLogged)
        {
            Debug.LogWarning(
                "[SorceressVefectsFireGroundVfx] " +
                "VFX_Fire_01_Big_Smoke could not be loaded.");
            missingPrefabLogged = true;
        }
        return false;
    }
}
