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

    /// <summary>
    /// 이 오브젝트가 풀에서 처음 나왔을 때의 방출량·시작색. <see cref="Configure"/> 가
    /// 배수를 <b>여기에</b> 곱한다.
    ///
    /// <para><b>왜 필요한가</b> — <see cref="SevarogVfxPool"/> 이 오브젝트를 재사용하므로
    /// <see cref="ParticleSystem"/> 의 설정이 이전 사용분을 그대로 들고 나온다. 배수를
    /// 현재 값에 곱하면 꺼낼 때마다 누적된다(밀도 2.8 → 7.84 → 21.9…). 기준값을 붙잡아
    /// 두고 매번 거기서 계산해야 몇 번째로 꺼냈든 같은 그림이 된다.</para>
    /// </summary>
    float[] baseEmissionRates;
    Color[] baseStartColorMin;
    Color[] baseStartColorMax;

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
        CacheBaseValues();

        // 풀에서 재사용될 때 이 컴포넌트는 <b>꺼진 채로</b> 나온다 — 지난번 재생이 끝나며
        // Update 가 스스로 껐기 때문이다. 여기서 켜지 않으면 Configure 를 불러도 낙하가
        // 시작되지 않아 연기가 통째로 안 나온다(2026-08-09 확인: 첫 발만 나오고 그 뒤로
        // 사라지는 증상이 이것이었다).
        enabled = true;

        float sourceTimeline = SourceTimeline(particles);
        float playbackScale = sourceTimeline > 0f
            ? sourceTimeline / duration
            : 1f;
        for (int i = 0; i < particles.Length; i++)
        {
            ParticleSystem system = particles[i];
            ParticleSystem.MainModule main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.simulationSpeed = playbackScale;
            main.loop = true;

            // 기준값에서 계산한다 — 현재 값에 곱하면 재사용마다 누적된다
            // (baseEmissionRates 주석).
            Color minimum = baseStartColorMin[i];
            Color maximum = baseStartColorMax[i];
            minimum.a = Mathf.Clamp01(minimum.a * opacityMultiplier);
            maximum.a = Mathf.Clamp01(maximum.a * opacityMultiplier);
            main.startColor = new ParticleSystem.MinMaxGradient(
                minimum, maximum);

            ParticleSystem.EmissionModule emission = system.emission;

            // ★ 방출 모듈을 반드시 다시 켠다. F9(3중 도넛)의
            // <c>SevarogDonutWaveFx.CreateExactF7SmokeCircle</c> 이 <b>같은 프리팹을 같은
            // 풀에서</b> 꺼내 쓰면서 파티클을 직접 심어 놓고 <c>emission.enabled = false</c>
            // 로 방출을 끈다. 그 인스턴스가 풀로 돌아오면 방출이 꺼진 상태로 남아, 이후
            // F7 이 그것을 꺼내 써도 파티클이 하나도 나오지 않는다 — "F9 를 한 번 쓰면
            // 그 뒤로 F7 의 검은 연기가 사라진다"가 이 한 줄이었다(2026-08-09).
            emission.enabled = true;

            emission.rateOverTimeMultiplier =
                baseEmissionRates[i] * Mathf.Max(0.1f, densityMultiplier);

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

    /// <summary>
    /// 첫 <see cref="Configure"/> 때 한 번만 기준값을 찍어 둔다. 파티클 구성이 바뀌어
    /// 개수가 달라지면 다시 찍는다.
    /// </summary>
    void CacheBaseValues()
    {
        if (baseEmissionRates != null &&
            baseEmissionRates.Length == particles.Length)
        {
            return;
        }

        baseEmissionRates = new float[particles.Length];
        baseStartColorMin = new Color[particles.Length];
        baseStartColorMax = new Color[particles.Length];
        for (int i = 0; i < particles.Length; i++)
        {
            ParticleSystem.MainModule main = particles[i].main;
            baseEmissionRates[i] =
                particles[i].emission.rateOverTimeMultiplier;
            baseStartColorMin[i] = main.startColor.colorMin;
            baseStartColorMax[i] = main.startColor.colorMax;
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
