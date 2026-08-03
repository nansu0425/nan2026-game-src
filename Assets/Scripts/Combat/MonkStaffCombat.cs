using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Applies Monk melee damage along the staff's animated path. The hit shape is
/// derived from the authored staff mesh, so it continues to follow the weapon
/// when a different Monk attack clip is assigned.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(610)]
public sealed class MonkStaffCombat : MonoBehaviour
{
    const int HitBufferSize = 32;

    [Header("Attack windows (normalized)")]
    [SerializeField] Vector2[] hitWindows =
    {
        new(0.12f, 0.68f),
        new(0.22f, 0.72f),
        new(0.2f, 0.7f),
    };
    [SerializeField] float[] damage = { 14f, 22f, 18f };

    [Header("Staff sweep")]
    [SerializeField] string staffObjectName = "MonkStaff";
    [SerializeField, Range(0.5f, 1f)] float usableStaffLength = 0.9f;
    [SerializeField, Min(0.01f)] float hitRadius = 0.13f;
    [SerializeField, Min(0.01f)] float maximumSweepStep = 0.08f;

    [Header("Targeting")]
    [SerializeField] LayerMask targetLayers = 1 << 8;

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> hitEnemies = new();

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    Transform staff;
    MeshFilter staffMeshFilter;
    int previousAttackIndex = -1;
    float previousNormalizedTime;
    bool wasAttacking;
    bool hasPreviousStaffPose;
    Vector3 previousStaffBase;
    Vector3 previousStaffTip;

    public int HitCount { get; private set; }
    public bool HasStaff => ResolveStaff();

    void Awake() => ResolveDependencies();

    void LateUpdate()
    {
        ResolveDependencies();
        if (attackSource == null ||
            playerController == null ||
            !ResolveStaff() ||
            !attackSource.IsAttacking)
        {
            EndAttack();
            return;
        }

        int attackIndex = attackSource.CurrentAttackIndex;
        float normalizedTime = attackSource.AttackNormalizedTime;
        bool restarted =
            !wasAttacking ||
            attackIndex != previousAttackIndex ||
            normalizedTime + 0.0001f < previousNormalizedTime;
        if (restarted)
        {
            hitEnemies.Clear();
            hasPreviousStaffPose = false;
        }

        if (!IsInsideHitWindow(attackIndex, normalizedTime))
        {
            hasPreviousStaffPose = false;
        }
        else if (TryGetStaffSegment(
                     out Vector3 currentBase,
                     out Vector3 currentTip))
        {
            ApplySweep(
                hasPreviousStaffPose ? previousStaffBase : currentBase,
                hasPreviousStaffPose ? previousStaffTip : currentTip,
                currentBase,
                currentTip,
                DamageFor(attackIndex));
            previousStaffBase = currentBase;
            previousStaffTip = currentTip;
            hasPreviousStaffPose = true;
        }

        wasAttacking = true;
        previousAttackIndex = attackIndex;
        previousNormalizedTime = normalizedTime;
    }

    void OnDisable() => EndAttack();

    void OnValidate()
    {
        usableStaffLength = Mathf.Clamp(usableStaffLength, 0.5f, 1f);
        hitRadius = Mathf.Max(0.01f, hitRadius);
        maximumSweepStep = Mathf.Max(0.01f, maximumSweepStep);
    }

    void ResolveDependencies()
    {
        attackSource ??= GetComponent<MannyMarkerSyncedLocomotion>();
        playerController ??=
            GetComponentInParent<WebGLTestPlayerController>();
        ResolveStaff();
    }

    bool ResolveStaff()
    {
        if (staff != null && staffMeshFilter != null)
            return true;

        staff = FindDescendantByName(transform, staffObjectName);
        if (staff == null)
            return false;

        staffMeshFilter = staff.GetComponentInChildren<MeshFilter>(true);
        return staffMeshFilter != null && staffMeshFilter.sharedMesh != null;
    }

    bool TryGetStaffSegment(out Vector3 staffBase, out Vector3 staffTip)
    {
        staffBase = Vector3.zero;
        staffTip = Vector3.zero;
        if (!ResolveStaff())
            return false;

        Bounds bounds = staffMeshFilter.sharedMesh.bounds;
        Vector3 extents = bounds.extents;
        int longestAxis =
            extents.x >= extents.y && extents.x >= extents.z
                ? 0
                : extents.y >= extents.z
                    ? 1
                    : 2;
        Vector3 axis = longestAxis switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };
        float halfLength = Mathf.Max(
            longestAxis switch
            {
                0 => extents.x,
                1 => extents.y,
                _ => extents.z,
            } * usableStaffLength,
            0.1f);

        staffBase = staffMeshFilter.transform.TransformPoint(
            bounds.center - axis * halfLength);
        staffTip = staffMeshFilter.transform.TransformPoint(
            bounds.center + axis * halfLength);
        return
            IsFinite(staffBase) &&
            IsFinite(staffTip) &&
            Vector3.Distance(staffBase, staffTip) > 0.1f;
    }

    bool IsInsideHitWindow(int attackIndex, float normalizedTime)
    {
        if (hitWindows == null ||
            attackIndex < 0 ||
            attackIndex >= hitWindows.Length)
        {
            return false;
        }

        Vector2 window = hitWindows[attackIndex];
        return normalizedTime >= Mathf.Clamp01(window.x) &&
               normalizedTime <= Mathf.Clamp01(window.y);
    }

    float DamageFor(int attackIndex)
    {
        if (damage == null ||
            attackIndex < 0 ||
            attackIndex >= damage.Length)
        {
            return 0f;
        }

        return Mathf.Max(0f, damage[attackIndex]);
    }

    void ApplySweep(
        Vector3 previousBase,
        Vector3 previousTip,
        Vector3 currentBase,
        Vector3 currentTip,
        float attackDamage)
    {
        if (attackDamage <= 0f)
            return;

        float greatestMotion = Mathf.Max(
            Vector3.Distance(previousBase, currentBase),
            Vector3.Distance(previousTip, currentTip));
        int sampleCount = Mathf.Clamp(
            Mathf.CeilToInt(
                greatestMotion / Mathf.Max(maximumSweepStep, 0.01f)),
            1,
            48);

        for (int sample = 1; sample <= sampleCount; sample++)
        {
            float interpolation = sample / (float)sampleCount;
            Vector3 staffBase = Vector3.Lerp(
                previousBase,
                currentBase,
                interpolation);
            Vector3 staffTip = Vector3.Lerp(
                previousTip,
                currentTip,
                interpolation);
            int hitCount = Physics.OverlapCapsuleNonAlloc(
                staffBase,
                staffTip,
                hitRadius,
                hitBuffer,
                targetLayers,
                QueryTriggerInteraction.Ignore);

            for (int index = 0; index < hitCount; index++)
            {
                Collider candidate = hitBuffer[index];
                hitBuffer[index] = null;
                if (candidate == null ||
                    candidate.transform.IsChildOf(playerController.transform))
                {
                    continue;
                }

                EnemyHealth enemy =
                    candidate.GetComponentInParent<EnemyHealth>();
                if (enemy == null || !hitEnemies.Add(enemy))
                    continue;

                HitCount++;
                Vector3 direction = currentTip - previousTip;
                if (direction.sqrMagnitude <= 0.0001f)
                    direction = currentTip - currentBase;
                enemy.TakeDamage(
                    attackDamage,
                    new DamageInfo(
                        playerController.gameObject,
                        currentTip,
                        candidate.ClosestPoint(currentTip),
                        direction));
            }
        }
    }

    void EndAttack()
    {
        wasAttacking = false;
        previousAttackIndex = -1;
        previousNormalizedTime = 0f;
        hasPreviousStaffPose = false;
        hitEnemies.Clear();
    }

    static Transform FindDescendantByName(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0; index < root.childCount; index++)
        {
            Transform found = FindDescendantByName(
                root.GetChild(index),
                objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static bool IsFinite(Vector3 value) =>
        !float.IsNaN(value.x) &&
        !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) &&
        !float.IsInfinity(value.y) &&
        !float.IsNaN(value.z) &&
        !float.IsInfinity(value.z);
}
