using UnityEngine;

/// <summary>
/// Plays the Dark Knight death clip and releases the sword from the animated
/// hand into a reusable Rigidbody. Reviving or disabling the visual restores
/// the sword to its socket and clears the held death pose.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(526)]
[AddComponentMenu("NAN2026/Characters/Dark Knight Death Presentation")]
public sealed class DarkKnightDeathPresentation : MonoBehaviour
{
    [Header("Death Animation")]
    [SerializeField] AnimationClip deathClip;
    [SerializeField, Min(0f)] float animationBlendInDuration = 0.08f;

    [Header("Sword Drop")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField, Min(0f)] float swordReleaseDelay = 0.12f;
    [SerializeField, Min(0.01f)] float swordMass = 2.5f;
    [SerializeField, Min(0f)] float swordLinearDamping = 0.08f;
    [SerializeField, Min(0f)] float swordAngularDamping = 0.12f;
    [SerializeField]
    Vector3 releaseLocalVelocity = new(0.45f, 0.2f, 0.25f);
    [SerializeField]
    Vector3 releaseLocalAngularVelocity = new(3.5f, 1.25f, -4.5f);

    PlayerHealth playerHealth;
    MannyMarkerSyncedLocomotion locomotion;
    Transform sword;
    Transform swordOriginalParent;
    Vector3 swordOriginalLocalPosition;
    Quaternion swordOriginalLocalRotation;
    Vector3 swordOriginalLocalScale;
    int swordOriginalLayer;
    Rigidbody swordBody;
    BoxCollider swordCollider;
    float deathElapsed;
    bool subscribed;
    bool deathStarted;
    bool deathAnimationStarted;
    bool swordReleased;

    public AnimationClip DeathClip => deathClip;
    public bool HasValidDeathClip => deathClip != null;
    public bool IsDeathStarted => deathStarted;
    public bool IsDeathAnimationPlaying =>
        deathStarted &&
        deathAnimationStarted &&
        locomotion != null &&
        locomotion.IsPlayingDeath;
    public bool IsSwordReleased => swordReleased;
    public Transform SwordTransform => sword;
    public Transform SwordOriginalParent => swordOriginalParent;
    public Rigidbody SwordRigidbody => swordBody;
    public Collider SwordCollider => swordCollider;
    public int DeathPlayCount { get; private set; }

    void Awake()
    {
        ResolveReferences();
        CacheSword();
        PrepareSwordPhysics();
        ConfigureDeathAnimation();
    }

    void OnEnable()
    {
        ResolveReferences();
        CacheSword();
        PrepareSwordPhysics();
        ConfigureDeathAnimation();
        Subscribe();

        if (playerHealth != null && playerHealth.IsDead)
            BeginDeath();
        else
            ResetPresentation();
    }

    void OnDisable()
    {
        Unsubscribe();
        ResetPresentation(gameObject.activeInHierarchy);
    }

    void Update()
    {
        if (!deathStarted || swordReleased)
            return;

        deathElapsed += Mathf.Max(0f, Time.deltaTime);
        if (deathElapsed + 0.0001f >= swordReleaseDelay)
            ReleaseSword();
    }

    void OnValidate()
    {
        animationBlendInDuration = Mathf.Max(0f, animationBlendInDuration);
        swordReleaseDelay = Mathf.Max(0f, swordReleaseDelay);
        swordMass = Mathf.Max(0.01f, swordMass);
        swordLinearDamping = Mathf.Max(0f, swordLinearDamping);
        swordAngularDamping = Mathf.Max(0f, swordAngularDamping);

        if (Application.isPlaying)
            ConfigureDeathAnimation();
    }

    public void Configure(AnimationClip clip)
    {
        deathClip = clip;
        ConfigureDeathAnimation();
    }

    void ResolveReferences()
    {
        if (playerHealth == null)
            playerHealth = GetComponentInParent<PlayerHealth>();
        if (locomotion == null)
            locomotion = GetComponent<MannyMarkerSyncedLocomotion>();
    }

    void ConfigureDeathAnimation()
    {
        if (locomotion == null)
            locomotion = GetComponent<MannyMarkerSyncedLocomotion>();
        locomotion?.ConfigureDeathClip(deathClip);
    }

    void Subscribe()
    {
        if (subscribed || playerHealth == null)
            return;

        playerHealth.Died += OnPlayerDied;
        playerHealth.HealthChanged += OnHealthChanged;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (playerHealth != null)
        {
            playerHealth.Died -= OnPlayerDied;
            playerHealth.HealthChanged -= OnHealthChanged;
        }
        subscribed = false;
    }

    void OnPlayerDied(PlayerHealth _, DamageInfo __)
    {
        BeginDeath();
    }

    void OnHealthChanged(float _, float __)
    {
        if (deathStarted && playerHealth != null && !playerHealth.IsDead)
            ResetPresentation();
    }

    void BeginDeath()
    {
        if (deathStarted)
            return;

        ResolveReferences();
        ConfigureDeathAnimation();
        CacheSword();
        PrepareSwordPhysics();

        deathStarted = true;
        deathElapsed = 0f;
        swordReleased = false;
        deathAnimationStarted = locomotion != null &&
            locomotion.TryPlayDeath(
                animationBlendInDuration,
                out _);
        if (!deathAnimationStarted)
        {
            Debug.LogWarning(
                "[DarkKnightDeathPresentation] Death animation could not " +
                "start.",
                this);
        }

        DeathPlayCount++;
        if (swordReleaseDelay <= 0f)
            ReleaseSword();
    }

    void CacheSword()
    {
        if (sword != null)
            return;

        sword = FindDescendantByName(transform, swordObjectName);
        if (sword == null)
            return;

        swordOriginalParent = sword.parent;
        swordOriginalLocalPosition = sword.localPosition;
        swordOriginalLocalRotation = sword.localRotation;
        swordOriginalLocalScale = sword.localScale;
        swordOriginalLayer = sword.gameObject.layer;
    }

    void PrepareSwordPhysics()
    {
        if (sword == null)
            return;

        if (swordCollider == null)
            swordCollider = sword.GetComponent<BoxCollider>();
        if (swordCollider == null)
        {
            swordCollider = sword.gameObject.AddComponent<BoxCollider>();
            ConfigureSwordColliderBounds();
        }
        swordCollider.enabled = false;

        if (swordBody == null)
            swordBody = sword.GetComponent<Rigidbody>();
        if (swordBody == null)
            swordBody = sword.gameObject.AddComponent<Rigidbody>();
        swordBody.mass = swordMass;
        swordBody.linearDamping = swordLinearDamping;
        swordBody.angularDamping = swordAngularDamping;
        swordBody.maxAngularVelocity = 16f;
        if (!swordBody.isKinematic)
        {
            swordBody.linearVelocity = Vector3.zero;
            swordBody.angularVelocity = Vector3.zero;
        }
        swordBody.useGravity = false;
        swordBody.isKinematic = true;
        swordBody.detectCollisions = false;
        swordBody.collisionDetectionMode = CollisionDetectionMode.Discrete;
        swordBody.interpolation = RigidbodyInterpolation.None;
        swordBody.Sleep();

        Collider[] ownerColliders =
            GetComponentsInParent<Collider>(true);
        for (int index = 0; index < ownerColliders.Length; index++)
        {
            Collider ownerCollider = ownerColliders[index];
            if (ownerCollider != null && ownerCollider != swordCollider)
                Physics.IgnoreCollision(swordCollider, ownerCollider, true);
        }
    }

    void ConfigureSwordColliderBounds()
    {
        Renderer[] renderers = sword.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            swordCollider.center = new Vector3(0f, 0f, 0.6f);
            swordCollider.size = new Vector3(0.12f, 0.12f, 1.2f);
            return;
        }

        Bounds worldBounds = renderers[0].bounds;
        for (int index = 1; index < renderers.Length; index++)
            worldBounds.Encapsulate(renderers[index].bounds);

        Vector3 minimum = new(float.PositiveInfinity, float.PositiveInfinity,
            float.PositiveInfinity);
        Vector3 maximum = new(float.NegativeInfinity, float.NegativeInfinity,
            float.NegativeInfinity);
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 worldCorner = worldBounds.center + new Vector3(
                (corner & 1) == 0
                    ? -worldBounds.extents.x
                    : worldBounds.extents.x,
                (corner & 2) == 0
                    ? -worldBounds.extents.y
                    : worldBounds.extents.y,
                (corner & 4) == 0
                    ? -worldBounds.extents.z
                    : worldBounds.extents.z);
            Vector3 localCorner = sword.InverseTransformPoint(worldCorner);
            minimum = Vector3.Min(minimum, localCorner);
            maximum = Vector3.Max(maximum, localCorner);
        }

        swordCollider.center = (minimum + maximum) * 0.5f;
        swordCollider.size = Vector3.Max(
            maximum - minimum,
            new Vector3(0.04f, 0.04f, 0.04f));
    }

    void ReleaseSword()
    {
        if (swordReleased || sword == null ||
            swordBody == null || swordCollider == null)
        {
            return;
        }

        sword.SetParent(transform, true);
        sword.gameObject.layer = 0;
        swordCollider.enabled = true;
        swordBody.isKinematic = false;
        swordBody.useGravity = true;
        swordBody.detectCollisions = true;
        swordBody.collisionDetectionMode =
            CollisionDetectionMode.ContinuousDynamic;
        swordBody.interpolation = RigidbodyInterpolation.Interpolate;
        swordBody.linearVelocity =
            transform.TransformDirection(releaseLocalVelocity);
        swordBody.angularVelocity =
            transform.TransformDirection(releaseLocalAngularVelocity);
        swordBody.WakeUp();
        swordReleased = true;
    }

    void ResetPresentation(bool restoreSwordParent = true)
    {
        locomotion?.CancelDeath();

        if (sword != null)
        {
            if (swordBody != null)
            {
                if (!swordBody.isKinematic)
                {
                    swordBody.linearVelocity = Vector3.zero;
                    swordBody.angularVelocity = Vector3.zero;
                }
                swordBody.useGravity = false;
                swordBody.detectCollisions = false;
                swordBody.isKinematic = true;
                swordBody.collisionDetectionMode =
                    CollisionDetectionMode.Discrete;
                swordBody.interpolation = RigidbodyInterpolation.None;
                swordBody.Sleep();
            }
            if (swordCollider != null)
                swordCollider.enabled = false;

            if (restoreSwordParent && swordOriginalParent != null)
            {
                sword.SetParent(swordOriginalParent, false);
                sword.localPosition = swordOriginalLocalPosition;
                sword.localRotation = swordOriginalLocalRotation;
                sword.localScale = swordOriginalLocalScale;
            }
            sword.gameObject.layer = swordOriginalLayer;
        }

        deathElapsed = 0f;
        deathStarted = false;
        deathAnimationStarted = false;
        swordReleased = false;
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root == null || string.IsNullOrWhiteSpace(objectName))
            return null;

        Transform[] descendants =
            root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < descendants.Length; index++)
        {
            if (descendants[index].name == objectName)
                return descendants[index];
        }
        return null;
    }
}
