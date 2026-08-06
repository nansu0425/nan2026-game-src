using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Returns an expired Temple Bell to its owner and replays a pooled set of
/// editor-baked mesh fragments.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellShatterVfx : MonoBehaviour
{
    const string FragmentPrefabResourcePath =
        "VFX/TempleBell/Generated/MonkTempleBellFragments";

    static GameObject fragmentPrefab;
    static bool loadAttempted;
    static Queue<MonkTempleBellFragmentBurst> availableFragments = new();
    static List<MonkTempleBellFragmentBurst> allFragments = new();

    float remainingLifetime;
    bool armed;
    bool shattered;
    Action<MonkTempleBellShatterVfx> releaseToPool;

    public bool IsArmed => armed;
    public bool HasFragmentPrefab => LoadFragmentPrefab() != null;
    public bool HasShattered => shattered;
    public static int FragmentPoolSize => allFragments.Count;

    public static void PreloadAssets()
    {
        GameObject prefab = LoadFragmentPrefab();
        if (prefab == null || allFragments.Count > 0)
            return;
        MonkTempleBellFragmentBurst burst = CreateFragmentBurst(prefab);
        if (burst != null)
            ReturnFragmentBurst(burst);
    }

    public void Initialize(
        float lifetime,
        Action<MonkTempleBellShatterVfx> releaseAction = null)
    {
        remainingLifetime = Mathf.Max(0.05f, lifetime);
        releaseToPool = releaseAction;
        shattered = false;
        armed = true;
        LoadFragmentPrefab();
    }

    public void StopForPool()
    {
        armed = false;
        shattered = false;
        remainingLifetime = 0f;
        releaseToPool = null;
    }

    void Update()
    {
        if (!armed || shattered)
            return;

        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0f)
            Shatter();
    }

    void Shatter()
    {
        if (shattered)
            return;

        shattered = true;
        armed = false;
        GameObject prefab = LoadFragmentPrefab();
        if (prefab != null)
            SpawnFragments(prefab);
        else
        {
            Debug.LogWarning(
                "[MonkTempleBellShatterVfx] Baked Temple Bell fragment " +
                "prefab is missing.");
        }

        Action<MonkTempleBellShatterVfx> release = releaseToPool;
        if (release != null)
            release(this);
        else
            Destroy(gameObject);
    }

    void SpawnFragments(GameObject prefab)
    {
        MonkTempleBellFragmentBurst burst = AcquireFragmentBurst(prefab);
        if (burst == null)
            return;
        burst.Play(
            transform.position,
            transform.rotation,
            transform.lossyScale,
            gameObject.layer);
        MonkTempleBellImpactVfx.Play(burst.BurstCenter, Vector3.up);
    }

    static MonkTempleBellFragmentBurst AcquireFragmentBurst(GameObject prefab)
    {
        while (availableFragments.Count > 0)
        {
            MonkTempleBellFragmentBurst burst =
                availableFragments.Dequeue();
            if (burst == null)
                continue;
            burst.gameObject.SetActive(true);
            return burst;
        }

        MonkTempleBellFragmentBurst created = CreateFragmentBurst(prefab);
        if (created != null)
            created.gameObject.SetActive(true);
        return created;
    }

    static MonkTempleBellFragmentBurst CreateFragmentBurst(GameObject prefab)
    {
        GameObject fragmentRoot = Instantiate(prefab);
        if (fragmentRoot == null)
            return null;
        fragmentRoot.name = "MonkTempleBellShatterFragments_Pooled";
        fragmentRoot.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(fragmentRoot);
        fragmentRoot.SetActive(true);
        MonkTempleBellFragmentBurst burst =
            fragmentRoot.GetComponent<MonkTempleBellFragmentBurst>();
        if (burst == null)
            burst = fragmentRoot.AddComponent<MonkTempleBellFragmentBurst>();
        if (!burst.Prepare(ReturnFragmentBurst))
        {
            Destroy(fragmentRoot);
            return null;
        }
        allFragments.Add(burst);
        return burst;
    }

    static void ReturnFragmentBurst(MonkTempleBellFragmentBurst burst)
    {
        if (burst == null || !burst.gameObject.activeSelf)
            return;
        burst.StopForPool();
        burst.gameObject.SetActive(false);
        availableFragments.Enqueue(burst);
    }

    static GameObject LoadFragmentPrefab()
    {
        if (!loadAttempted)
        {
            loadAttempted = true;
            fragmentPrefab = Resources.Load<GameObject>(
                FragmentPrefabResourcePath);
        }
        return fragmentPrefab;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        fragmentPrefab = null;
        loadAttempted = false;
        availableFragments = new Queue<MonkTempleBellFragmentBurst>();
        allFragments = new List<MonkTempleBellFragmentBurst>();
    }
}

[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellFragmentBurst : MonoBehaviour
{
    const float RootLifetime = 3.4f;

    sealed class Fragment
    {
        public Transform Transform;
        public MeshRenderer Renderer;
        public Rigidbody Body;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public Vector3 LocalScale;
        public float Lifetime;
        public float ShrinkDuration;
    }

    readonly List<Fragment> fragments = new();
    Action<MonkTempleBellFragmentBurst> releaseToPool;
    float elapsed;
    bool playing;

    public Vector3 BurstCenter { get; private set; }

    public bool Prepare(Action<MonkTempleBellFragmentBurst> releaseAction)
    {
        releaseToPool = releaseAction;
        if (fragments.Count > 0)
            return true;

        MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
        for (int index = 0; index < filters.Length; index++)
        {
            MeshFilter filter = filters[index];
            if (filter == null || filter.sharedMesh == null)
                continue;
            GameObject fragmentObject = filter.gameObject;
            MeshRenderer renderer = fragmentObject.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }

            Rigidbody body = fragmentObject.GetComponent<Rigidbody>();
            if (body == null)
                body = fragmentObject.AddComponent<Rigidbody>();
            Bounds meshBounds = filter.sharedMesh.bounds;
            float approximateVolume = Mathf.Max(
                0.025f,
                meshBounds.size.x * meshBounds.size.y * meshBounds.size.z);
            body.mass = Mathf.Clamp(approximateVolume * 1.8f, 0.12f, 1.4f);
            body.linearDamping = 0.28f;
            body.angularDamping = 0.34f;
            body.maxAngularVelocity = 18f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.detectCollisions = false;
            body.isKinematic = true;

            fragments.Add(new Fragment
            {
                Transform = filter.transform,
                Renderer = renderer,
                Body = body,
                LocalPosition = filter.transform.localPosition,
                LocalRotation = filter.transform.localRotation,
                LocalScale = filter.transform.localScale,
            });
        }
        return fragments.Count > 0;
    }

    public void Play(
        Vector3 position,
        Quaternion rotation,
        Vector3 scale,
        int layer)
    {
        transform.SetPositionAndRotation(position, rotation);
        transform.localScale = scale;
        elapsed = 0f;
        playing = true;

        RestoreFragments();
        BurstCenter = ResolveBurstCenter();
        for (int index = 0; index < fragments.Count; index++)
        {
            Fragment fragment = fragments[index];
            fragment.Transform.gameObject.layer = layer;
            fragment.Lifetime = UnityEngine.Random.Range(2.15f, 2.85f);
            fragment.ShrinkDuration = UnityEngine.Random.Range(0.62f, 0.9f);

            Vector3 outward = fragment.Renderer != null
                ? fragment.Renderer.bounds.center - BurstCenter
                : fragment.Transform.position - BurstCenter;
            outward.y = 0f;
            if (outward.sqrMagnitude <= 0.0001f)
            {
                float angle = index * (360f / Mathf.Max(1, fragments.Count));
                outward = Quaternion.AngleAxis(angle, Vector3.up) *
                    Vector3.forward;
            }
            outward.Normalize();
            Vector3 launchDirection =
                (outward * UnityEngine.Random.Range(0.72f, 1.18f) +
                 Vector3.up * UnityEngine.Random.Range(0.58f, 1.05f)).normalized;
            fragment.Body.isKinematic = false;
            fragment.Body.AddForce(
                launchDirection * UnityEngine.Random.Range(2.4f, 4.8f),
                ForceMode.VelocityChange);
            fragment.Body.AddTorque(
                UnityEngine.Random.onUnitSphere *
                    UnityEngine.Random.Range(5f, 12f),
                ForceMode.VelocityChange);
        }
    }

    void Update()
    {
        if (!playing)
            return;
        elapsed += Time.deltaTime;
        for (int index = 0; index < fragments.Count; index++)
        {
            Fragment fragment = fragments[index];
            float shrinkProgress = Mathf.InverseLerp(
                fragment.Lifetime - fragment.ShrinkDuration,
                fragment.Lifetime,
                elapsed);
            if (shrinkProgress > 0f)
            {
                float scale = Mathf.Pow(1f - shrinkProgress, 0.72f);
                fragment.Transform.localScale = fragment.LocalScale * scale;
            }
        }
        if (elapsed >= RootLifetime)
            releaseToPool?.Invoke(this);
    }

    public void StopForPool()
    {
        playing = false;
        elapsed = 0f;
        RestoreFragments();
    }

    void RestoreFragments()
    {
        for (int index = 0; index < fragments.Count; index++)
        {
            Fragment fragment = fragments[index];
            if (!fragment.Body.isKinematic)
            {
                fragment.Body.linearVelocity = Vector3.zero;
                fragment.Body.angularVelocity = Vector3.zero;
                fragment.Body.isKinematic = true;
            }
            fragment.Transform.localPosition = fragment.LocalPosition;
            fragment.Transform.localRotation = fragment.LocalRotation;
            fragment.Transform.localScale = fragment.LocalScale;
        }
    }

    Vector3 ResolveBurstCenter()
    {
        bool hasBounds = false;
        Bounds bounds = default;
        for (int index = 0; index < fragments.Count; index++)
        {
            MeshRenderer renderer = fragments[index].Renderer;
            if (renderer == null)
                continue;
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }
        return hasBounds ? bounds.center : transform.position;
    }
}
