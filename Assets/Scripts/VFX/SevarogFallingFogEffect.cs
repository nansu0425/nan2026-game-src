using UnityEngine;

/// <summary>
/// Drives the original black-fog emitters used by Sevarog's falling strike.
/// The gameplay warning owns the target area; this component only presents the
/// vertical descent and stops exactly when the damage event is resolved.
/// </summary>
[DisallowMultipleComponent]
public sealed class SevarogFallingFogEffect : MonoBehaviour
{
    static readonly int ParticleAlphaScale =
        Shader.PropertyToID("_ParticleAlphaScale");
    Vector3 start;
    Vector3 target;
    float duration;
    float elapsed;
    ParticleSystem[] particles;
    bool landed;
    float lingerDuration;
    Vector3 landingScale;

    public void Configure(Vector3 impactPoint, float height, float fallDuration,
        float visualScale, float densityMultiplier, float opacityMultiplier,
        float linger)
    {
        target = impactPoint;
        start = impactPoint + Vector3.up * Mathf.Max(0.1f, height);
        duration = Mathf.Max(0.05f, fallDuration);
        elapsed = 0f;
        landed = false;
        lingerDuration = Mathf.Max(0f, linger);
        transform.position = start;
        transform.localScale = Vector3.one * Mathf.Max(0.1f, visualScale);
        landingScale = transform.localScale;
        particles = GetComponentsInChildren<ParticleSystem>(true);
        float sourceTimeline = SourceTimeline(particles);
        float playbackScale = sourceTimeline > 0f
            ? sourceTimeline / duration
            : 1f;
        foreach (ParticleSystem system in particles)
        {
            ParticleSystem.MainModule main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.simulationSpeed = playbackScale;
            main.loop = true;
            ParticleSystem.MinMaxGradient color = main.startColor;
            Color minimum = color.colorMin;
            Color maximum = color.colorMax;
            minimum.a = Mathf.Clamp01(minimum.a * opacityMultiplier);
            maximum.a = Mathf.Clamp01(maximum.a * opacityMultiplier);
            main.startColor = new ParticleSystem.MinMaxGradient(
                minimum, maximum);
            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTimeMultiplier *= Mathf.Max(0.1f,
                densityMultiplier);
            system.Clear(true);
            system.Play(true);
        }
        foreach (ParticleSystemRenderer renderer in
                 GetComponentsInChildren<ParticleSystemRenderer>(true))
        {
            Material material = renderer.sharedMaterial;
            if (material == null || !material.HasProperty(ParticleAlphaScale))
                continue;
            MaterialPropertyBlock block = new();
            renderer.GetPropertyBlock(block);
            block.SetFloat(
                ParticleAlphaScale,
                material.GetFloat(ParticleAlphaScale) * opacityMultiplier);
            renderer.SetPropertyBlock(block);
        }
    }

    static float SourceTimeline(ParticleSystem[] systems)
    {
        float timeline = 0f;
        foreach (ParticleSystem system in systems)
        {
            ParticleSystem.MainModule main = system.main;
            float lastSpawn = main.startDelay.constantMax;
            ParticleSystem.EmissionModule emission = system.emission;
            ParticleSystem.Burst[] bursts =
                new ParticleSystem.Burst[emission.burstCount];
            int count = emission.GetBursts(bursts);
            for (int i = 0; i < count; i++)
                lastSpawn = Mathf.Max(lastSpawn, bursts[i].time);
            timeline = Mathf.Max(
                timeline,
                lastSpawn + main.startLifetime.constantMax);
        }
        return timeline;
    }

    void Update()
    {
        // Fast-enter-play/domain reload can briefly restore a runtime-created
        // component without its non-serialized Configure state.
        if (particles == null || duration <= 0f)
        {
            enabled = false;
            return;
        }

        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / duration);
        float eased = t * t;
        transform.position = Vector3.LerpUnclamped(start, target, eased);
        if (t < 1f)
            return;

        if (!landed)
        {
            landed = true;
            foreach (ParticleSystem system in particles)
            {
                ParticleSystem.MainModule main = system.main;
                main.simulationSpeed = 1f;
            }
        }
        if (lingerDuration > 0f)
        {
            float lingerT = Mathf.Clamp01(
                (elapsed - duration) / lingerDuration);
            transform.localScale = Vector3.Lerp(
                landingScale, landingScale * 1.12f, lingerT);
        }
        if (elapsed < duration + lingerDuration)
            return;

        foreach (ParticleSystem system in particles)
        {
            ParticleSystem.MainModule main = system.main;
            main.loop = false;
            system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        enabled = false;
    }
}
