using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Element-less Monk E feedback. It reuses only the IceSpike directional
/// 8x8 SubUV smoke, preserving the triangular spread and travel timing without
/// creating crystals, ground decals, sparks, damage, or freeze.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkElementNoneSmokeVfx : MonoBehaviour
{
    const float EndpointOuterHalfWidth = 1.225f;
    const float SmokeExtraFullConeAngle = 20f;
    const float SmokeTailLifetime = 1f;

    readonly List<ScheduledPuff> scheduledPuffs = new();
    ParticleSystem smokeParticles;
    Vector3 direction;
    float coneHalfAngle;
    float elapsed;
    float effectLifetime;
    float latestSpawnTime;
    Action<MonkElementNoneSmokeVfx> releaseToPool;
    bool prepared;
    bool initialized;

    public int ScheduledPuffCount => scheduledPuffs.Count;
    public int EmittedPuffCount { get; private set; }
    public bool IsPlaying => initialized;
    public bool HasValidEmitter => smokeParticles != null;

    public void SetPoolRelease(
        Action<MonkElementNoneSmokeVfx> releaseAction)
    {
        releaseToPool = releaseAction;
    }

    public void StopForPool()
    {
        initialized = false;
        if (smokeParticles != null)
        {
            smokeParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    public bool Prepare()
    {
        if (prepared)
            return smokeParticles != null;

        smokeParticles =
            MonkTempleBellRadialSmoke.CreateDirectionalEmitter(transform);
        prepared = smokeParticles != null;
        return prepared;
    }

    public bool Initialize(
        Vector3 worldDirection,
        float distance,
        float travelDuration,
        float primarySpacing,
        int endpointCount,
        LayerMask groundLayers,
        float groundOffset)
    {
        if (!Prepare())
            return false;

        initialized = false;
        scheduledPuffs.Clear();
        elapsed = 0f;
        effectLifetime = 0f;
        latestSpawnTime = 0f;
        EmittedPuffCount = 0;
        smokeParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        smokeParticles.Play(true);

        direction = Vector3.ProjectOnPlane(worldDirection, Vector3.up);
        if (direction.sqrMagnitude <= 0.0001f)
            direction = transform.forward;
        if (direction.sqrMagnitude <= 0.0001f)
            direction = Vector3.forward;
        direction.Normalize();
        transform.rotation = Quaternion.LookRotation(direction, Vector3.up);

        float safeDistance = Mathf.Max(0.5f, distance);
        float safeTravelDuration = Mathf.Max(0.04f, travelDuration);
        float safeSpacing = Mathf.Max(0.04f, primarySpacing);
        coneHalfAngle =
            Mathf.Atan2(EndpointOuterHalfWidth, safeDistance) *
            Mathf.Rad2Deg + SmokeExtraFullConeAngle * 0.5f;

        System.Random random = new(
            unchecked(GetInstanceID() * 397 ^
                      Mathf.RoundToInt(transform.position.sqrMagnitude * 73f)));
        int primaryCount = Mathf.Max(
            4,
            Mathf.CeilToInt(safeDistance / safeSpacing));
        for (int index = 0; index < primaryCount; index++)
        {
            float lineProgress = (index + 1f) / (primaryCount + 1f);
            float coneHalfWidth = Mathf.Lerp(
                0.04f,
                1.2f,
                Mathf.Pow(lineProgress, 0.92f));
            float coneSample =
                Mathf.Repeat(index * 0.6180339f, 1f) * 2f - 1f;
            coneSample = Mathf.Lerp(
                coneSample,
                RandomRange(random, -1f, 1f),
                0.72f);
            float lateral = coneHalfWidth * Mathf.Clamp(
                coneSample + RandomRange(random, -0.05f, 0.05f),
                -1f,
                1f);
            float longitudinal = Mathf.Clamp(
                safeDistance * lineProgress +
                    RandomRange(
                        random,
                        -safeSpacing * 0.7f,
                        safeSpacing * 0.7f),
                0.02f,
                safeDistance - safeSpacing * 0.35f);
            Vector3 position = ProjectToGround(
                transform.TransformPoint(
                    new Vector3(lateral, 0f, longitudinal)),
                groundLayers,
                groundOffset);
            float spawnTime = Mathf.Clamp(
                Mathf.Lerp(0.03f, safeTravelDuration, lineProgress) +
                    RandomRange(random, -0.012f, 0.018f),
                0.01f,
                safeTravelDuration);
            float growth = Mathf.Clamp01(
                EvaluateSize(longitudinal, safeDistance) *
                RandomRange(random, 0.72f, 1.08f));
            SchedulePuff(position, spawnTime, growth, false);
        }

        int safeEndpointCount = Mathf.Clamp(endpointCount, 2, 10);
        int endpointColumns = Mathf.CeilToInt(safeEndpointCount * 0.5f);
        for (int index = 0; index < safeEndpointCount; index++)
        {
            int row = index / endpointColumns;
            int column = index % endpointColumns;
            float columnProgress = endpointColumns <= 1
                ? 0.5f
                : column / (endpointColumns - 1f);
            float rowHalfWidth = row == 0
                ? EndpointOuterHalfWidth
                : 1.025f;
            float lateral = Mathf.Clamp(
                Mathf.Lerp(
                    -rowHalfWidth,
                    rowHalfWidth,
                    columnProgress) +
                    RandomRange(random, -0.14f, 0.14f),
                -rowHalfWidth,
                rowHalfWidth);
            float longitudinal = Mathf.Clamp(
                safeDistance - (row == 0 ? 0f : 0.38f) +
                    RandomRange(random, -0.12f, 0.04f),
                0f,
                safeDistance);
            Vector3 position = ProjectToGround(
                transform.TransformPoint(
                    new Vector3(lateral, 0f, longitudinal)),
                groundLayers,
                groundOffset);
            float spawnTime = safeTravelDuration +
                RandomRange(random, 0f, 0.12f);
            float growth = Mathf.Clamp01(
                EvaluateSize(longitudinal, safeDistance) *
                RandomRange(random, 0.78f, 1.06f));
            SchedulePuff(position, spawnTime, growth, true);
        }

        effectLifetime = latestSpawnTime + SmokeTailLifetime;
        initialized = true;
        return true;
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        for (int index = 0; index < scheduledPuffs.Count; index++)
        {
            ScheduledPuff puff = scheduledPuffs[index];
            if (puff.Emitted || elapsed + 0.0001f < puff.SpawnTime)
                continue;

            MonkTempleBellRadialSmoke.EmitDirectionalPuff(
                smokeParticles,
                puff.Position,
                direction,
                puff.Growth,
                puff.Endpoint,
                coneHalfAngle);
            puff.Emitted = true;
            scheduledPuffs[index] = puff;
            EmittedPuffCount++;
        }

        if (elapsed < effectLifetime)
            return;

        initialized = false;
        if (releaseToPool != null)
            releaseToPool(this);
        else
            Destroy(gameObject);
    }

    void SchedulePuff(
        Vector3 position,
        float spawnTime,
        float growth,
        bool endpoint)
    {
        scheduledPuffs.Add(new ScheduledPuff
        {
            Position = position,
            SpawnTime = spawnTime,
            Growth = growth,
            Endpoint = endpoint,
        });
        latestSpawnTime = Mathf.Max(latestSpawnTime, spawnTime);
    }

    static float EvaluateSize(float distance, float maximumDistance)
    {
        float normalizedDistance = Mathf.Clamp01(
            distance / Mathf.Max(0.01f, maximumDistance));
        return Mathf.Lerp(
            0.4f,
            1f,
            normalizedDistance * normalizedDistance);
    }

    static Vector3 ProjectToGround(
        Vector3 worldPosition,
        LayerMask layers,
        float offset)
    {
        Ray ray = new(worldPosition + Vector3.up * 8f, Vector3.down);
        if (Physics.Raycast(
                ray,
                out RaycastHit hit,
                16f,
                layers,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + hit.normal * offset;
        }
        return worldPosition;
    }

    static float RandomRange(
        System.Random random,
        float minimum,
        float maximum)
    {
        return Mathf.Lerp(
            minimum,
            maximum,
            (float)random.NextDouble());
    }

    struct ScheduledPuff
    {
        public Vector3 Position;
        public float SpawnTime;
        public float Growth;
        public bool Endpoint;
        public bool Emitted;
    }
}
