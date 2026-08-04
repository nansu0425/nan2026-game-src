using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Replaces an expired Temple Bell with editor-baked mesh fragments and gives
/// each fragment a short physical burst before it shrinks away.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellShatterVfx : MonoBehaviour
{
    const string FragmentPrefabResourcePath =
        "VFX/TempleBell/Generated/MonkTempleBellFragments";
    const float FragmentRootLifetime = 3.4f;

    static GameObject fragmentPrefab;
    static bool loadAttempted;

    float remainingLifetime;
    bool armed;
    bool shattered;

    public bool IsArmed => armed;
    public bool HasFragmentPrefab => LoadFragmentPrefab() != null;
    public bool HasShattered => shattered;

    public void Initialize(float lifetime)
    {
        remainingLifetime = Mathf.Max(0.05f, lifetime);
        armed = true;
        LoadFragmentPrefab();
    }

    void Update()
    {
        if (!armed || shattered)
            return;

        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime > 0f)
            return;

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
            Debug.LogWarning(
                "[MonkTempleBellShatterVfx] Baked Temple Bell fragment " +
                "prefab is missing.");

        Destroy(gameObject);
    }

    void SpawnFragments(GameObject prefab)
    {
        GameObject fragmentRoot = Instantiate(
            prefab,
            transform.position,
            transform.rotation);
        fragmentRoot.name = "MonkTempleBellShatterFragments";
        fragmentRoot.hideFlags = HideFlags.DontSave;
        fragmentRoot.transform.localScale = transform.lossyScale;

        MeshFilter[] filters =
            fragmentRoot.GetComponentsInChildren<MeshFilter>(true);
        if (filters.Length == 0)
        {
            Destroy(fragmentRoot);
            return;
        }

        Vector3 burstCenter = ResolveFragmentCenter(filters);
        MonkTempleBellImpactVfx.Play(burstCenter, Vector3.up);
        for (int index = 0; index < filters.Length; index++)
        {
            MeshFilter filter = filters[index];
            if (filter == null || filter.sharedMesh == null)
                continue;

            GameObject fragment = filter.gameObject;
            fragment.layer = gameObject.layer;
            MeshRenderer renderer = fragment.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }

            BoxCollider fragmentCollider =
                fragment.AddComponent<BoxCollider>();
            Bounds meshBounds = filter.sharedMesh.bounds;
            fragmentCollider.center = meshBounds.center;
            fragmentCollider.size = new Vector3(
                Mathf.Max(0.05f, meshBounds.size.x * 0.82f),
                Mathf.Max(0.05f, meshBounds.size.y * 0.82f),
                Mathf.Max(0.05f, meshBounds.size.z * 0.82f));

            Rigidbody body = fragment.AddComponent<Rigidbody>();
            float approximateVolume = Mathf.Max(
                0.025f,
                meshBounds.size.x *
                meshBounds.size.y *
                meshBounds.size.z);
            body.mass = Mathf.Clamp(approximateVolume * 1.8f, 0.12f, 1.4f);
            body.linearDamping = 0.28f;
            body.angularDamping = 0.34f;
            body.maxAngularVelocity = 18f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;

            Vector3 outward = renderer != null
                ? renderer.bounds.center - burstCenter
                : fragment.transform.position - burstCenter;
            outward.y = 0f;
            if (outward.sqrMagnitude <= 0.0001f)
            {
                float angle = index * (360f / Mathf.Max(1, filters.Length));
                outward = Quaternion.AngleAxis(angle, Vector3.up) *
                    Vector3.forward;
            }
            outward.Normalize();
            Vector3 launchDirection =
                (outward * Random.Range(0.72f, 1.18f) +
                 Vector3.up * Random.Range(0.58f, 1.05f)).normalized;
            body.AddForce(
                launchDirection * Random.Range(2.4f, 4.8f),
                ForceMode.VelocityChange);
            body.AddTorque(
                Random.onUnitSphere * Random.Range(5f, 12f),
                ForceMode.VelocityChange);

            MonkTempleBellFragmentLifetime fragmentLifetime =
                fragment.AddComponent<MonkTempleBellFragmentLifetime>();
            fragmentLifetime.Initialize(
                Random.Range(2.15f, 2.85f),
                Random.Range(0.62f, 0.9f));
        }

        Destroy(fragmentRoot, FragmentRootLifetime);
    }

    static Vector3 ResolveFragmentCenter(MeshFilter[] filters)
    {
        bool hasBounds = false;
        Bounds bounds = default;
        for (int index = 0; index < filters.Length; index++)
        {
            MeshRenderer renderer = filters[index] != null
                ? filters[index].GetComponent<MeshRenderer>()
                : null;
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
        return hasBounds ? bounds.center : Vector3.zero;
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
    }
}

[DisallowMultipleComponent]
[AddComponentMenu("")]
sealed class MonkTempleBellFragmentLifetime : MonoBehaviour
{
    float lifetime;
    float shrinkDuration;
    float elapsed;
    Vector3 initialScale;
    Collider fragmentCollider;
    bool initialized;

    public void Initialize(float duration, float finalShrinkDuration)
    {
        lifetime = Mathf.Max(0.2f, duration);
        shrinkDuration = Mathf.Clamp(
            finalShrinkDuration,
            0.1f,
            lifetime);
        initialScale = transform.localScale;
        fragmentCollider = GetComponent<Collider>();
        initialized = true;
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        float shrinkProgress = Mathf.InverseLerp(
            lifetime - shrinkDuration,
            lifetime,
            elapsed);
        if (shrinkProgress > 0f)
        {
            float scale = Mathf.Pow(1f - shrinkProgress, 0.72f);
            transform.localScale = initialScale * scale;
            if (fragmentCollider != null && shrinkProgress >= 0.42f)
                fragmentCollider.enabled = false;
        }

        if (elapsed >= lifetime)
            Destroy(gameObject);
    }
}
