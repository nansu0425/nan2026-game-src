using UnityEngine;

/// <summary>
/// Unity counterpart of Cascade's ParticleModuleAttractorPointGravity.
/// Cascade applies the authored acceleration inside Radius and inverse-square
/// falloff outside it.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
public sealed class SevarogParticlePointAttractor : MonoBehaviour
{
    ParticleSystem system;
    ParticleSystem.Particle[] particles;
    Vector3 localPosition;
    float radiusSquared;
    float acceleration;

    public void Configure(
        Vector3 sourceLocalPosition,
        float sourceRadius,
        float sourceAcceleration)
    {
        localPosition = sourceLocalPosition;
        radiusSquared = sourceRadius * sourceRadius;
        acceleration = sourceAcceleration;
    }

    void Awake()
    {
        system = GetComponent<ParticleSystem>();
    }

    void LateUpdate()
    {
        if (system == null || acceleration == 0f)
            return;

        ParticleSystem.MainModule main = system.main;
        int capacity = Mathf.Max(1, main.maxParticles);
        if (particles == null || particles.Length < capacity)
            particles = new ParticleSystem.Particle[capacity];

        int count = system.GetParticles(particles);
        float deltaTime = Time.deltaTime * main.simulationSpeed;
        bool local = main.simulationSpace ==
            ParticleSystemSimulationSpace.Local;
        Vector3 attractor = local
            ? localPosition
            : transform.TransformPoint(localPosition);
        for (int i = 0; i < count; i++)
        {
            Vector3 offset = attractor - particles[i].position;
            float distanceSquared = Mathf.Max(
                offset.sqrMagnitude,
                radiusSquared);
            if (distanceSquared <= 0f)
                continue;
            float falloff = radiusSquared / distanceSquared;
            particles[i].velocity +=
                offset.normalized * acceleration * falloff * deltaTime;
        }
        system.SetParticles(particles, count);
    }
}
