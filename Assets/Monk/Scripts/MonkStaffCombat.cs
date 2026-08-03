using System;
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
    const int PrimaryAttackIndex = 0;
    const int HitBufferSize = 32;

    [Header("Primary attack animation frames")]
    [SerializeField, Min(1f)] float attackFrameRate = 60f;
    [SerializeField, Min(0)] int firstHitStartFrame = 11;
    [SerializeField, Min(1)] int firstHitEndFrame = 26;
    [SerializeField, Min(0)] int secondHitStartFrame = 31;
    [SerializeField, Min(1)] int secondHitEndFrame = 46;

    [Header("Primary attack per-hit damage")]
    [SerializeField, Min(0f)] float firstHitDamage = 14f;
    [SerializeField, Min(0f)] float secondHitDamage = 14f;

    [Header("Attack windows (normalized)")]
    [SerializeField] Vector2[] hitWindows =
    {
        new(0.12f, 0.68f),
        new(0.22f, 0.72f),
        new(0.2f, 0.7f),
        new(0.32f, 0.88f),
    };
    [SerializeField] float[] damage = { 14f, 22f, 18f, 16f };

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
    int activeHitWindow = -1;
    float previousAttackSourceTime;
    float previousNormalizedTime;
    bool wasAttacking;
    bool hasPreviousStaffPose;
    Vector3 previousStaffBase;
    Vector3 previousStaffTip;

    public int HitCount { get; private set; }
    public bool HasStaff => ResolveStaff();
    public int AttackProfileCount => Mathf.Min(
        hitWindows?.Length ?? 0,
        damage?.Length ?? 0);
    public float PrimaryAttackFrameRate =>
        Mathf.Max(attackFrameRate, 1f);
    public Vector2Int FirstHitFrames =>
        new(firstHitStartFrame, firstHitEndFrame);
    public Vector2Int SecondHitFrames =>
        new(secondHitStartFrame, secondHitEndFrame);
    public float FirstHitDamage => Mathf.Max(0f, firstHitDamage);
    public float SecondHitDamage => Mathf.Max(0f, secondHitDamage);

    public void ConfigurePrimaryAttackHitFrames(
        float frameRate,
        Vector2Int firstHitFrames,
        Vector2Int secondHitFrames,
        float firstDamage,
        float secondDamage)
    {
        attackFrameRate = Mathf.Max(1f, frameRate);
        firstHitStartFrame = Mathf.Max(0, firstHitFrames.x);
        firstHitEndFrame = Mathf.Max(
            firstHitStartFrame + 1,
            firstHitFrames.y);
        secondHitStartFrame = Mathf.Max(
            firstHitEndFrame + 1,
            secondHitFrames.x);
        secondHitEndFrame = Mathf.Max(
            secondHitStartFrame + 1,
            secondHitFrames.y);
        firstHitDamage = Mathf.Max(0f, firstDamage);
        secondHitDamage = Mathf.Max(0f, secondDamage);
    }

    public void ConfigureBasicAttackFollowUp(
        Vector2 hitWindow,
        float hitDamage)
    {
        int index = MannyMarkerSyncedLocomotion.BasicAttackFollowUpIndex;
        if (hitWindows == null)
            hitWindows = Array.Empty<Vector2>();
        if (damage == null)
            damage = Array.Empty<float>();
        if (hitWindows.Length <= index)
            Array.Resize(ref hitWindows, index + 1);
        if (damage.Length <= index)
            Array.Resize(ref damage, index + 1);

        hitWindows[index] = new Vector2(
            Mathf.Clamp01(hitWindow.x),
            Mathf.Clamp01(hitWindow.y));
        damage[index] = Mathf.Max(0f, hitDamage);
    }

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
        float sourceTime = attackSource.CurrentAttackSourceTime;
        bool restarted =
            !wasAttacking ||
            attackIndex != previousAttackIndex ||
            sourceTime + 0.0001f < previousAttackSourceTime ||
            normalizedTime + 0.0001f < previousNormalizedTime;
        if (restarted)
        {
            activeHitWindow = -1;
            hitEnemies.Clear();
            hasPreviousStaffPose = false;
        }

        int hitWindow = GetHitWindow(
            attackIndex,
            sourceTime,
            normalizedTime);
        if (hitWindow != activeHitWindow)
        {
            activeHitWindow = hitWindow;
            hitEnemies.Clear();
            hasPreviousStaffPose = false;
        }

        if (hitWindow < 0)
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
                DamageFor(attackIndex, hitWindow));
            previousStaffBase = currentBase;
            previousStaffTip = currentTip;
            hasPreviousStaffPose = true;
        }

        wasAttacking = true;
        previousAttackIndex = attackIndex;
        previousAttackSourceTime = sourceTime;
        previousNormalizedTime = normalizedTime;
    }

    void OnDisable() => EndAttack();

    void OnValidate()
    {
        usableStaffLength = Mathf.Clamp(usableStaffLength, 0.5f, 1f);
        hitRadius = Mathf.Max(0.01f, hitRadius);
        maximumSweepStep = Mathf.Max(0.01f, maximumSweepStep);
        attackFrameRate = Mathf.Max(1f, attackFrameRate);
        firstHitStartFrame = Mathf.Max(0, firstHitStartFrame);
        firstHitEndFrame = Mathf.Max(
            firstHitStartFrame + 1,
            firstHitEndFrame);
        secondHitStartFrame = Mathf.Max(
            firstHitEndFrame + 1,
            secondHitStartFrame);
        secondHitEndFrame = Mathf.Max(
            secondHitStartFrame + 1,
            secondHitEndFrame);
        firstHitDamage = Mathf.Max(0f, firstHitDamage);
        secondHitDamage = Mathf.Max(0f, secondHitDamage);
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

    int GetHitWindow(
        int attackIndex,
        float sourceTime,
        float normalizedTime)
    {
        if (attackIndex == PrimaryAttackIndex)
        {
            float frame = sourceTime * PrimaryAttackFrameRate;
            if (frame >= firstHitStartFrame && frame <= firstHitEndFrame)
                return 0;
            if (frame >= secondHitStartFrame && frame <= secondHitEndFrame)
                return 1;
            return -1;
        }

        if (hitWindows == null ||
            attackIndex < 0 ||
            attackIndex >= hitWindows.Length)
        {
            return -1;
        }

        Vector2 window = hitWindows[attackIndex];
        return normalizedTime >= Mathf.Clamp01(window.x) &&
               normalizedTime <= Mathf.Clamp01(window.y)
            ? 0
            : -1;
    }

    float DamageFor(int attackIndex, int hitWindow)
    {
        if (attackIndex == PrimaryAttackIndex)
        {
            float baseDamage = hitWindow == 0
                ? FirstHitDamage
                : hitWindow == 1
                    ? SecondHitDamage
                    : 0f;
            return playerController != null
                ? playerController.ScaleOutgoingDamage(baseDamage)
                : baseDamage;
        }

        if (damage == null ||
            attackIndex < 0 ||
            attackIndex >= damage.Length)
        {
            return 0f;
        }

        float fallbackDamage = Mathf.Max(0f, damage[attackIndex]);
        return playerController != null
            ? playerController.ScaleOutgoingDamage(fallbackDamage)
            : fallbackDamage;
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
        activeHitWindow = -1;
        previousAttackSourceTime = 0f;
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
