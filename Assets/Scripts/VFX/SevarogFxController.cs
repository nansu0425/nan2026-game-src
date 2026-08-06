using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Stable gameplay-facing entry points for Sevarog's reconstructed Unity FX.
/// Boss logic calls these methods; it never needs to know particle hierarchy.
/// </summary>
public sealed class SevarogFxController : MonoBehaviour
{
    [Header("One-shot prefabs")]
    [SerializeField] GameObject introPrefab;
    [SerializeField] GameObject meleeImpactPrefab;
    [SerializeField] GameObject dashPrefab;
    [SerializeField] GameObject soulSiphonCastPrefab;
    [SerializeField] GameObject soulSiphonImpactPrefab;
    [FormerlySerializedAs("soulSiphonFallingHandPrefab")]
    [SerializeField] GameObject soulSiphonFallingStrikePrefab;
    [SerializeField] GameObject subjugateChargePrefab;
    [SerializeField] GameObject subjugatePrefab;
    [SerializeField] GameObject ultimateChargePrefab;
    [SerializeField] GameObject ultimateReleasePrefab;
    [SerializeField] GameObject longChargePrepPrefab;

    [Header("Triple donut impact")]
    [SerializeField] Material donutGroundDecalMaterial;
    [SerializeField] Material donutSmokeMaterial;
    [SerializeField] Material donutEmberMaterial;

    [Header("Attached effects")]
    [SerializeField] GameObject weaponTrail;

    [Header("Soul siphon visual tuning")]
    [SerializeField, Range(0.1f, 1f)] float soulCastEmissionMultiplier = 0.4f;
    [SerializeField, Min(0.1f)] float fallingStrikeReferenceRadius = 2.1f;
    [SerializeField, Range(0.5f, 3f)] float fallingStrikeRadiusScale = 1.9f;
    [SerializeField, Range(0.5f, 3f)] float fallingStrikeDensity = 2.8f;
    [SerializeField, Range(0.5f, 3f)] float fallingStrikeOpacity = 2.4f;
    [SerializeField, Min(0f)] float fallingStrikeLinger = 0f;

    GameObject activeSubjugateCharge;
    GameObject activeUltimateCharge;
    GameObject activeSoulSiphonCast;
    GameObject activeLongChargePrep;
    float counterWeaponEffectScale = 1f;
    readonly List<GameObject> activeOneShots = new();

    void Awake()
    {
        if (weaponTrail != null)
            weaponTrail.SetActive(true);
        SetWeaponTrail(false);
        BindSocketEffects(gameObject);
    }

    void OnDisable()
    {
        ResetTransientEffects();
    }

    public void SetWeaponTrail(bool active)
    {
        if (weaponTrail == null)
            return;

        weaponTrail.SetActive(true);
        foreach (TrailRenderer ribbon in
                 weaponTrail.GetComponentsInChildren<TrailRenderer>(true))
        {
            if (active)
                ribbon.Clear();
            ribbon.emitting = active;
        }
        foreach (ParticleSystem particles in
                 weaponTrail.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (active)
            {
                particles.Clear(true);
                particles.Play(true);
            }
            else
            {
                particles.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmitting);
            }
        }
        foreach (LineRenderer bladeGlow in
                 weaponTrail.GetComponentsInChildren<LineRenderer>(true))
        {
            bladeGlow.enabled = active;
        }
        foreach (SevarogWeaponSweepTrail sweep in
                 GetComponentsInChildren<SevarogWeaponSweepTrail>(true))
        {
            sweep.SetEmitting(active);
        }
    }

    public void SetWeaponTrailLifetime(float seconds)
    {
        foreach (SevarogWeaponSweepTrail sweep in
                 GetComponentsInChildren<SevarogWeaponSweepTrail>(true))
        {
            sweep.SetLifetime(seconds);
        }
    }

    public GameObject PlayMeleeImpact(Vector3 position, Quaternion rotation) =>
        Spawn(meleeImpactPrefab, position, rotation);

    public GameObject PlayIntro() =>
        Spawn(introPrefab, transform.position, transform.rotation);

    public GameObject PlayDash(Vector3 position, Quaternion rotation) =>
        Spawn(dashPrefab, position, rotation);

    public void BeginSoulSiphonCast()
    {
        EndSoulSiphonCast();
        activeSoulSiphonCast = SpawnAttached(soulSiphonCastPrefab);
        ApplyEmissionMultiplier(
            activeSoulSiphonCast, soulCastEmissionMultiplier);
    }

    public void EndSoulSiphonCast() =>
        StopAttached(ref activeSoulSiphonCast);

    public GameObject PlaySoulSiphonImpact(
        Vector3 position,
        Quaternion rotation) =>
        Spawn(soulSiphonImpactPrefab, position, rotation);

    public GameObject PlaySoulFallingStrike(
        Vector3 impactPoint,
        float height,
        float duration,
        float areaRadius)
    {
        GameObject instance = Spawn(
            soulSiphonFallingStrikePrefab,
            impactPoint + Vector3.up * height,
            Quaternion.identity,
            duration + fallingStrikeLinger + 2f);
        if (instance != null)
        {
            float visualScale = areaRadius /
                Mathf.Max(0.1f, fallingStrikeReferenceRadius) *
                fallingStrikeRadiusScale;
            instance.AddComponent<SevarogFallingFogEffect>()
                .Configure(
                    impactPoint,
                    height,
                    duration,
                    visualScale,
                    fallingStrikeDensity,
                    fallingStrikeOpacity,
                    fallingStrikeLinger);
        }
        return instance;
    }

    static void ApplyEmissionMultiplier(GameObject effectRoot, float multiplier)
    {
        if (effectRoot == null)
            return;
        float clamped = Mathf.Clamp01(multiplier);
        foreach (ParticleSystem particles in
                 effectRoot.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.rateOverTimeMultiplier *= clamped;
            ParticleSystem.Burst[] bursts =
                new ParticleSystem.Burst[emission.burstCount];
            int count = emission.GetBursts(bursts);
            for (int index = 0; index < count; index++)
            {
                ParticleSystem.Burst burst = bursts[index];
                burst.probability = Mathf.Clamp01(
                    burst.probability * clamped);
                emission.SetBurst(index, burst);
            }
        }
    }

    public GameObject PlaySubjugate(Vector3 position, Quaternion rotation) =>
        Spawn(subjugatePrefab, position, rotation);

    public GameObject PlaySubjugate(
        Vector3 position,
        Quaternion rotation,
        float scale)
    {
        GameObject instance = Spawn(subjugatePrefab, position, rotation);
        if (instance != null)
            instance.transform.localScale = Vector3.one * Mathf.Max(0.1f, scale);
        return instance;
    }

    public GameObject PlayDonutWave(
        Vector3 position,
        float innerRadius,
        float outerRadius)
    {
        GameObject instance = SevarogDonutWaveFx.Play(
            position,
            innerRadius,
            outerRadius,
            donutGroundDecalMaterial,
            donutSmokeMaterial,
            donutEmberMaterial,
            soulSiphonFallingStrikePrefab,
            soulSiphonImpactPrefab);
        activeOneShots.RemoveAll(item => item == null);
        activeOneShots.Add(instance);
        return instance;
    }

    public void BeginSubjugateCharge()
    {
        EndSubjugateCharge();
        activeSubjugateCharge = SpawnAttached(subjugateChargePrefab);
    }

    public void EndSubjugateCharge() =>
        StopAttached(ref activeSubjugateCharge);

    public void BeginUltimateCharge()
    {
        EndUltimateCharge();
        activeUltimateCharge = SpawnAttached(ultimateChargePrefab);
        PrepareCounterWeaponParticles(activeUltimateCharge);
        ApplyCounterWeaponEffectScale();
    }

    public void EndUltimateCharge() =>
        StopAttached(ref activeUltimateCharge);

    public void SetCounterWeaponEffectScale(float scale)
    {
        counterWeaponEffectScale = Mathf.Max(1f, scale);
        PrepareCounterWeaponParticles(weaponTrail);
        ApplyCounterWeaponEffectScale();
    }

    public GameObject PlayUltimateRelease(
        Vector3 position,
        Quaternion rotation) =>
        Spawn(ultimateReleasePrefab, position, rotation);

    public void BeginLongChargePrep()
    {
        EndLongChargePrep();
        activeLongChargePrep = SpawnAttached(longChargePrepPrefab);
    }

    public void EndLongChargePrep() =>
        StopAttached(ref activeLongChargePrep);

    GameObject Spawn(
        GameObject prefab,
        Vector3 position,
        Quaternion rotation,
        float minimumLifetime = 0f)
    {
        if (prefab == null)
            return null;

        GameObject instance = Instantiate(prefab, position, rotation);
        activeOneShots.RemoveAll(item => item == null);
        activeOneShots.Add(instance);
        BindSocketEffects(instance);
        float lifetime = 0f;
        foreach (ParticleSystem ps in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = ps.main;
            lifetime = Mathf.Max(lifetime,
                main.duration + main.startDelay.constantMax + main.startLifetime.constantMax);
            ps.Play(true);
        }
        Destroy(instance, Mathf.Max(minimumLifetime, Mathf.Max(0.25f, lifetime + 0.25f)));
        return instance;
    }

    public void ResetTransientEffects()
    {
        if (activeSoulSiphonCast != null)
        {
            activeSoulSiphonCast.SetActive(false);
            Destroy(activeSoulSiphonCast);
        }
        if (activeSubjugateCharge != null)
        {
            activeSubjugateCharge.SetActive(false);
            Destroy(activeSubjugateCharge);
        }
        if (activeUltimateCharge != null)
        {
            activeUltimateCharge.SetActive(false);
            Destroy(activeUltimateCharge);
        }
        if (activeLongChargePrep != null)
        {
            activeLongChargePrep.SetActive(false);
            Destroy(activeLongChargePrep);
        }
        activeSoulSiphonCast = null;
        activeSubjugateCharge = null;
        activeUltimateCharge = null;
        activeLongChargePrep = null;
        counterWeaponEffectScale = 1f;
        foreach (GameObject instance in activeOneShots)
        {
            if (instance != null)
            {
                instance.SetActive(false);
                Destroy(instance);
            }
        }
        activeOneShots.Clear();
        SetWeaponTrail(false);
    }

    void ApplyCounterWeaponEffectScale()
    {
        if (activeUltimateCharge != null)
        {
            activeUltimateCharge.transform.localScale =
                Vector3.one * counterWeaponEffectScale;
        }
    }

    static void PrepareCounterWeaponParticles(GameObject effectRoot)
    {
        if (effectRoot == null)
            return;
        foreach (ParticleSystem particles in
                 effectRoot.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = particles.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        }
    }

    GameObject SpawnAttached(GameObject prefab)
    {
        if (prefab == null)
            return null;

        GameObject instance = Instantiate(prefab, transform);
        instance.transform.SetLocalPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);
        BindSocketEffects(instance);
        foreach (ParticleSystem particles in
                 instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            particles.Clear(true);
            particles.Play(true);
        }
        return instance;
    }

    void StopAttached(ref GameObject instance)
    {
        if (instance == null)
            return;

        float tailLifetime = 0f;
        foreach (ParticleSystem particles in
                 instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = particles.main;
            tailLifetime = Mathf.Max(
                tailLifetime,
                main.startLifetime.constantMax);
            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmitting);
        }
        Destroy(instance, Mathf.Max(0.2f, tailLifetime + 0.1f));
        instance = null;
    }

    void BindSocketEffects(GameObject effectRoot)
    {
        if (effectRoot == null)
            return;

        foreach (SevarogParticleSocketBinding binding in
                 effectRoot.GetComponentsInChildren<
                     SevarogParticleSocketBinding>(true))
        {
            binding.Bind(transform);
        }
        foreach (SevarogWeaponSweepTrail sweep in
                 effectRoot.GetComponentsInChildren<
                     SevarogWeaponSweepTrail>(true))
        {
            sweep.Bind(transform);
        }
    }
}
