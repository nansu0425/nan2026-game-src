using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds the meteor fire field from several instances of the Unity-native
/// Vefects VFX_Fire_01_Big_Smoke prefab.
/// </summary>
public sealed class SorceressVefectsFireGroundVfx : MonoBehaviour
{
    const int InstanceCount = 12;
    const float VisualTailDuration = 1.6f;
    const float PerInstanceEmissionMultiplier = 0.52f;
    const float FieldFillScale = 2f;
    const string PrefabResourcePath =
        "VFX/Meteor/Imported/VFX_Fire_01_Big_Smoke/Particles/" +
        "VFX_Fire_01_Big_Smoke";

    static readonly Vector2[] PlacementPattern =
    {
        new(0f, 0f),
        new(0.63f, 0.02f),
        new(0.52f, 0.34f),
        new(0.25f, 0.58f),
        new(-0.09f, 0.63f),
        new(-0.42f, 0.48f),
        new(-0.61f, 0.17f),
        new(-0.59f, -0.18f),
        new(-0.4f, -0.48f),
        new(-0.08f, -0.62f),
        new(0.27f, -0.57f),
        new(0.53f, -0.33f)
    };

    static readonly float[] ScalePattern =
    {
        0.7f,
        0.54f,
        0.58f,
        0.52f,
        0.6f,
        0.55f,
        0.57f,
        0.53f,
        0.59f,
        0.51f,
        0.56f,
        0.54f
    };

    static bool loadAttempted;
    static bool missingPrefabLogged;
    static GameObject firePrefab;

    readonly List<ParticleSystem> particles = new(InstanceCount * 11);

    float duration;
    float startedAt;
    bool emissionStopped;

    public static float TailDuration => VisualTailDuration;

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
        // Prevent Play On Awake audio and particles from starting before all
        // twelve prefab instances have been configured.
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
            ConfigureInstance(instance, index);
        }

        fieldRoot.SetActive(true);
    }

    void Update()
    {
        if (emissionStopped || Time.time < startedAt + duration)
            return;

        emissionStopped = true;
        foreach (ParticleSystem particle in particles)
        {
            if (particle == null)
                continue;
            particle.Stop(
                true,
                ParticleSystemStopBehavior.StopEmitting);
        }
    }

    void ConfigureInstance(GameObject instance, int instanceIndex)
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

            particles.Add(particle);
        }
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
