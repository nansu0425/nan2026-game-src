using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 보스 일회성 이펙트의 프리팹별 인스턴스 풀. 매번 <c>Instantiate</c>/<c>Destroy</c>
/// 하면 WebGL 에서 GC 스파이크가 그대로 프레임 드랍이 된다(GAME_DESIGN.md §6-6).
///
/// <para><b>왜 <see cref="ObjectPool{T}"/> 를 쓰지 않는가</b> — 그쪽은 컴포넌트
/// 타입 하나에 풀 하나다. 보스 이펙트는 <see cref="GameObject"/> 프리팹이 십수 종이라
/// <b>프리팹을 키로</b> 잡아야 하고, 반납 시점도 파티클 수명이 끝난 뒤라 지연 반납이
/// 필요하다.</para>
///
/// <para><b>씬 하나에 인스턴스 하나.</b> 보스가 여럿일 이유가 없고, 풀을 보스마다
/// 두면 보스가 죽어 사라질 때 데워 둔 인스턴스가 함께 버려진다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class SevarogVfxPool : MonoBehaviour
{
    /// <summary>
    /// 풀에서 나온 인스턴스가 <b>자기 출처를 기억</b>하게 하는 표식. 반납할 때
    /// 어느 스택으로 돌아가야 하는지 이것으로 찾는다.
    /// </summary>
    sealed class PooledVfx : MonoBehaviour
    {
        public GameObject Prefab;
        public float ReturnAt;
        public bool Active;
    }

    /// <summary>
    /// 프리팹이 원래 가지고 있던 파티클 모듈 설정. 반납할 때 이 값으로 되돌린다.
    /// </summary>
    readonly struct ParticleBaseline
    {
        public readonly bool EmissionEnabled;
        public readonly float EmissionRate;
        public readonly bool Loop;
        public readonly float SimulationSpeed;
        public readonly int MaxParticles;
        public readonly ParticleSystemSimulationSpace Space;
        public readonly ParticleSystem.MinMaxGradient StartColor;

        public ParticleBaseline(ParticleSystem source)
        {
            ParticleSystem.MainModule main = source.main;
            EmissionEnabled = source.emission.enabled;
            EmissionRate = source.emission.rateOverTimeMultiplier;
            Loop = main.loop;
            SimulationSpeed = main.simulationSpeed;
            MaxParticles = main.maxParticles;
            Space = main.simulationSpace;
            StartColor = main.startColor;
        }

        public void ApplyTo(ParticleSystem target)
        {
            ParticleSystem.MainModule main = target.main;
            main.loop = Loop;
            main.simulationSpeed = SimulationSpeed;
            main.maxParticles = MaxParticles;
            main.simulationSpace = Space;
            main.startColor = StartColor;

            ParticleSystem.EmissionModule emission = target.emission;
            emission.enabled = EmissionEnabled;
            emission.rateOverTimeMultiplier = EmissionRate;
        }
    }

    static readonly int ParticleAlphaScaleId =
        Shader.PropertyToID("_ParticleAlphaScale");

    static SevarogVfxPool instance;

    readonly Dictionary<GameObject, Stack<GameObject>> idle = new();
    readonly List<PooledVfx> active = new();

    /// <summary>프리팹별 파티클 기준값. 프리팹을 매번 훑지 않도록 한 번만 찍는다.</summary>
    readonly Dictionary<GameObject, ParticleBaseline[]> baselines = new();

    Transform poolRoot;

    public int IdleCount
    {
        get
        {
            int total = 0;
            foreach (Stack<GameObject> stack in idle.Values)
                total += stack.Count;
            return total;
        }
    }

    public int ActiveCount => active.Count;

    public static SevarogVfxPool Instance
    {
        get
        {
            if (instance != null)
                return instance;

            instance = FindFirstObjectByType<SevarogVfxPool>();
            if (instance != null)
                return instance;

            // 플래그 없이 만든다 — DontSave 는 플레이 종료 시 파괴까지 막아
            // 에디터에 풀이 계속 쌓인다.
            GameObject host = new("Sevarog VFX Pool");
            instance = host.AddComponent<SevarogVfxPool>();
            return instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetRuntimeState()
    {
        instance = null;
    }

    /// <summary>
    /// 프리팹 인스턴스를 꺼내 배치한다. <paramref name="lifetime"/> 이 지나면
    /// 자동으로 반납된다 — 부르는 쪽이 반납을 기억하지 않아도 된다.
    /// </summary>
    public static GameObject Spawn(
        GameObject prefab,
        Vector3 position,
        Quaternion rotation,
        float lifetime,
        Transform parent = null)
    {
        if (prefab == null)
            return null;
        return Instance.SpawnInternal(
            prefab, position, rotation, lifetime, parent);
    }

    GameObject SpawnInternal(
        GameObject prefab,
        Vector3 position,
        Quaternion rotation,
        float lifetime,
        Transform parent)
    {
        EnsureRoot();
        if (!idle.TryGetValue(prefab, out Stack<GameObject> stack))
        {
            stack = new Stack<GameObject>();
            idle[prefab] = stack;
        }

        GameObject item = null;
        while (stack.Count > 0 && item == null)
            item = stack.Pop();

        if (item == null)
        {
            item = Instantiate(prefab);
            PooledVfx tag = item.AddComponent<PooledVfx>();
            tag.Prefab = prefab;
        }

        Transform itemTransform = item.transform;
        itemTransform.SetParent(parent, false);
        if (parent == null)
            itemTransform.SetPositionAndRotation(position, rotation);
        else
        {
            itemTransform.localPosition = Vector3.zero;
            itemTransform.localRotation = Quaternion.identity;
        }
        itemTransform.localScale = prefab.transform.localScale;
        item.SetActive(true);

        PooledVfx pooled = item.GetComponent<PooledVfx>();
        pooled.ReturnAt = Time.time + Mathf.Max(0.05f, lifetime);
        if (!pooled.Active)
        {
            pooled.Active = true;
            active.Add(pooled);
        }
        return item;
    }

    /// <summary>수명을 기다리지 않고 지금 돌려보낸다(패턴 취소·사망).</summary>
    public static void Despawn(GameObject item)
    {
        if (item == null || instance == null)
            return;

        var pooled = item.GetComponent<PooledVfx>();
        if (pooled == null)
        {
            Destroy(item);
            return;
        }
        instance.Return(pooled);
    }

    void Update()
    {
        for (int index = active.Count - 1; index >= 0; index--)
        {
            PooledVfx pooled = active[index];
            if (pooled == null)
            {
                active.RemoveAt(index);
                continue;
            }
            if (Time.time < pooled.ReturnAt)
                continue;
            Return(pooled);
        }
    }

    void Return(PooledVfx pooled)
    {
        if (pooled == null || !pooled.Active)
            return;

        pooled.Active = false;
        active.Remove(pooled);

        GameObject item = pooled.gameObject;
        // ⚠ 남은 파티클을 지우지 않으면 다음에 꺼낼 때 <b>이전 판의 잔해가 그대로
        // 튀어나온다</b>. 트레일도 마찬가지로 끊어 준다.
        ParticleSystem[] systems =
            item.GetComponentsInChildren<ParticleSystem>(true);
        ParticleBaseline[] baseline = GetBaselines(pooled.Prefab, systems.Length);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem particles = systems[i];
            particles.Stop(
                true, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Clear(true);

            // ★ 파티클을 지우는 것만으로는 부족하다 — <b>모듈 설정</b>까지 프리팹 상태로
            // 되돌려야 한다. 이 풀은 프리팹 하나를 여러 패턴이 공유하는데
            // (F7 낙하 연기 · F9 3중 도넛 · F3 카운터 장판이 모두
            // <c>FX_Sevarog_SoulFallingStrike</c> 를 쓴다), 각 패턴이 설정을 자기 방식대로
            // 바꿔 놓는다. 특히 <c>SevarogDonutWaveFx.CreateExactF7SmokeCircle</c> 은
            // 파티클을 직접 심은 뒤 <c>emission.enabled = false</c> 로 방출을 끈다.
            // 복원하지 않으면 그 인스턴스를 다음에 꺼내 쓰는 패턴에서 연기가 아예 나오지
            // 않는다 — "F9 를 쓰면 그 뒤로 F7 의 검은 연기가 사라진다"가 이것이었다
            // (2026-08-09). 만지는 쪽마다 복구를 기억하게 하는 대신 <b>반납 지점 한 곳에서</b>
            // 되돌린다.
            if (baseline != null)
                baseline[i].ApplyTo(particles);

            // 머티리얼 프로퍼티 블록도 비운다. 각 패턴이 _ParticleAlphaScale 로 농도를
            // 조절하다가 0 근처로 끝나면, 그 값이 다음 사용자에게 그대로 넘어간다.
            ParticleSystemRenderer renderer =
                particles.GetComponent<ParticleSystemRenderer>();
            if (renderer != null &&
                renderer.sharedMaterial != null &&
                renderer.sharedMaterial.HasProperty(ParticleAlphaScaleId))
            {
                renderer.SetPropertyBlock(null);
            }
        }
        foreach (TrailRenderer trail in
                 item.GetComponentsInChildren<TrailRenderer>(true))
        {
            trail.Clear();
        }

        item.SetActive(false);
        EnsureRoot();
        item.transform.SetParent(poolRoot, false);

        if (!idle.TryGetValue(pooled.Prefab, out Stack<GameObject> stack))
        {
            stack = new Stack<GameObject>();
            idle[pooled.Prefab] = stack;
        }
        stack.Push(item);
    }

    /// <summary>
    /// 프리팹의 파티클 기준값을 돌려준다. 개수가 어긋나면(프리팹 구성이 바뀐 경우)
    /// 복원을 건너뛴다 — 엉뚱한 시스템에 값을 넣는 것보다 안전하다.
    /// </summary>
    ParticleBaseline[] GetBaselines(GameObject prefab, int expectedCount)
    {
        if (prefab == null)
            return null;

        if (!baselines.TryGetValue(prefab, out ParticleBaseline[] cached))
        {
            ParticleSystem[] sources =
                prefab.GetComponentsInChildren<ParticleSystem>(true);
            cached = new ParticleBaseline[sources.Length];
            for (int i = 0; i < sources.Length; i++)
                cached[i] = new ParticleBaseline(sources[i]);
            baselines[prefab] = cached;
        }

        return cached.Length == expectedCount ? cached : null;
    }

    void EnsureRoot()
    {
        if (poolRoot != null)
            return;
        GameObject root = new("Sevarog VFX Pool (idle)");
        poolRoot = root.transform;
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;
        if (poolRoot != null)
            Destroy(poolRoot.gameObject);
    }
}
