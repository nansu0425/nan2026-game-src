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
    readonly List<SevarogSummonPortalFx> activeSummonPortals = new();

    void Awake()
    {
        if (weaponTrail != null)
        {
            weaponTrail.SetActive(true);
            MarkOutlineExcluded(weaponTrail);
        }
        SetWeaponTrail(false);
        BindSocketEffects(gameObject);

        // 스윙 트레일은 자체 MeshRenderer 라 호버 아웃라인이 몸통으로 오인한다.
        // 테두리는 보스 스켈레톤 메시에만 잡혀야 한다.
        foreach (SevarogWeaponSweepTrail sweep in
                 GetComponentsInChildren<SevarogWeaponSweepTrail>(true))
        {
            MarkOutlineExcluded(sweep.gameObject);
        }
    }

    static void MarkOutlineExcluded(GameObject target)
    {
        if (!target.TryGetComponent<EnemyHoverOutlineExclude>(out _))
            target.AddComponent<EnemyHoverOutlineExclude>();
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
            // ⚠ 풀에서 재사용되므로 AddComponent 를 그대로 두면 꺼낼 때마다
            // 컴포넌트가 쌓인다. 있으면 다시 쓴다.
            if (!instance.TryGetComponent(
                    out SevarogFallingFogEffect fog))
            {
                fog = instance.AddComponent<SevarogFallingFogEffect>();
            }
            fog.Configure(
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

    public GameObject PlayCounterCastArea(Vector3 position, float radius)
    {
        GameObject instance = SevarogDonutWaveFx.PlayCounterCast(
            position,
            radius,
            donutGroundDecalMaterial,
            donutSmokeMaterial,
            donutEmberMaterial,
            soulSiphonFallingStrikePrefab,
            soulSiphonImpactPrefab);
        activeOneShots.RemoveAll(item => item == null);
        activeOneShots.Add(instance);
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

        // 수명은 프리팹의 파티클 설정에서 읽는다 — 인스턴스를 만들기 전에 재야
        // 풀에 넘길 반납 시각을 정할 수 있다.
        float lifetime = 0f;
        foreach (ParticleSystem ps in
                 prefab.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = ps.main;
            lifetime = Mathf.Max(lifetime,
                main.duration + main.startDelay.constantMax +
                main.startLifetime.constantMax);
        }
        float totalLifetime = Mathf.Max(
            minimumLifetime, Mathf.Max(0.25f, lifetime + 0.25f));

        GameObject instance = SevarogVfxPool.Spawn(
            prefab, position, rotation, totalLifetime);
        if (instance == null)
            return null;

        activeOneShots.RemoveAll(item => item == null);
        activeOneShots.Add(instance);
        BindSocketEffects(instance);
        foreach (ParticleSystem ps in
                 instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            ps.Play(true);
        }
        return instance;
    }

    /// <summary>소환 캐스팅 시작 — 각 스폰 지점에 소환진을 미리 그린다.</summary>
    public void BeginSummonPortals(IEnumerable<Vector3> positions)
    {
        CancelSummonPortals();
        foreach (Vector3 position in positions)
        {
            activeSummonPortals.Add(SevarogSummonPortalFx.Spawn(
                position, donutGroundDecalMaterial, donutEmberMaterial));
        }
    }

    /// <summary>
    /// 소환 발동 — <paramref name="delaySeconds"/>(미니언이 땅에서 올라오는 시간)
    /// 만큼 소환진을 유지했다가 확산·소멸시킨다. 예약 이후의 수명은 소환진이
    /// 스스로 관리하므로 목록에서 놓아 준다.
    /// </summary>
    public void BurstSummonPortals(float delaySeconds = 0f)
    {
        foreach (SevarogSummonPortalFx portal in activeSummonPortals)
        {
            if (portal != null)
                portal.ScheduleBurst(delaySeconds, soulSiphonImpactPrefab);
        }
        activeSummonPortals.Clear();
    }

    /// <summary>소환이 중단됐다(그로기·사망) — 소환진을 즉시 걷는다.</summary>
    public void CancelSummonPortals()
    {
        foreach (SevarogSummonPortalFx portal in activeSummonPortals)
        {
            if (portal != null)
                Destroy(portal.gameObject);
        }
        activeSummonPortals.Clear();
    }

    public void ResetTransientEffects()
    {
        CancelSummonPortals();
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
                // 파괴하면 풀에서 영영 빠진다 — 돌려보내야 다음에 재사용된다.
                SevarogVfxPool.Despawn(instance);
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
