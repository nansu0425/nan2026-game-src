using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Applies Monk melee damage along a virtual staff driven by the animated hand
/// positions. The visible staff is aligned to that virtual segment during the
/// primary attack, but its authored local transform is restored afterwards.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(610)]
public sealed class MonkStaffCombat :
    MonoBehaviour,
    IWeaponSweepSegmentSource
{
    const int PrimaryAttackIndex = 0;
    const int ElementSkillAttackIndex = 2;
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

    [Header("Primary attack audio")]
    [Tooltip("몽크 사운드 데이터 에셋. 넣으면 아래 클립·음량을 덮어쓴다.")]
    [SerializeField] MonkSfxSet sfxSet;
    [SerializeField] AudioClip firstSwingClip;
    [SerializeField] AudioClip secondSwingClip;
    [SerializeField, Range(0f, 1f)] float swingVolume = 0.8f;
    [SerializeField] AudioClip impactClip;
    [SerializeField] AudioClip alternateImpactClip;
    [SerializeField, Range(0f, 1f)] float impactVolume = 0.45f;

    [Header("Attack windows (normalized)")]
    [SerializeField] Vector2[] hitWindows =
    {
        new(0.12f, 0.68f),
        new(0.22f, 0.72f),
        new(0.2f, 0.7f),
        new(0.32f, 0.88f),
    };
    [SerializeField] float[] damage = { 14f, 22f, 18f, 16f };

    [Header("Hand-driven primary sweep")]
    [SerializeField] string leftHandObjectName = "mixamorig:LeftHand";
    [SerializeField] string rightHandObjectName = "mixamorig:RightHand";
    [SerializeField, Min(0.1f)] float virtualStaffLength = 2f;

    [Header("Visual staff and fallback sweep")]
    [SerializeField] string staffObjectName = "MonkStaff";
    [SerializeField, Range(0.5f, 1f)] float usableStaffLength = 0.9f;
    [SerializeField, Min(0.01f)] float hitRadius = 0.26f;
    [SerializeField, Min(0.01f)] float maximumSweepStep = 0.08f;

    [Header("Targeting")]
    [SerializeField] LayerMask targetLayers = 1 << 8;

    [Header("PIE debug")]
    [SerializeField] bool showAttackHitboxes;
    [SerializeField] Color firstHitDebugColor =
        new(0.1f, 0.8f, 1f, 1f);
    [SerializeField] Color secondHitDebugColor =
        new(1f, 0.32f, 0.08f, 1f);

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> hitEnemies = new();
    readonly HashSet<MonkTempleBellTarget> hitBells = new();
    readonly List<Vector3> debugBaseSamples = new();
    readonly List<Vector3> debugTipSamples = new();

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    MonkDamageResonance damageResonance;
    Transform leftHand;
    Transform rightHand;
    Transform staff;
    MeshFilter staffMeshFilter;
    CombatArcDebugRenderer debugRenderer;
    Vector3 staffRestLocalPosition;
    Quaternion staffRestLocalRotation;
    Vector3 staffRestLocalScale;
    bool staffRestCaptured;
    bool staffVisualOverridden;
    int previousAttackIndex = -1;
    int activeHitWindow = -1;
    float previousAttackSourceTime;
    float previousNormalizedTime;
    bool wasAttacking;
    bool firstSwingSoundPlayed;
    bool secondSwingSoundPlayed;
    bool impactSoundPlayedInWindow;
    bool resonanceRolledInWindow;
    AudioClip lastImpactClip;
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
    public bool HasValidPrimarySwingClips =>
        firstSwingClip != null && secondSwingClip != null;
    public AudioClip FirstSwingClip => firstSwingClip;
    public AudioClip SecondSwingClip => secondSwingClip;
    public float SwingVolume => Mathf.Clamp01(swingVolume);
    public AudioClip ImpactClip => impactClip;
    public AudioClip AlternateImpactClip => alternateImpactClip;
    public float ImpactVolume => Mathf.Clamp01(impactVolume);
    public bool HasValidPrimaryImpactClips =>
        impactClip != null && alternateImpactClip != null;
    public float PrimaryAttackStaffLength =>
        Mathf.Max(0.1f, virtualStaffLength);
    public float HitRadius => Mathf.Max(0.01f, hitRadius);

    public bool TryGetWeaponSweepSegment(
        out Vector3 staffBase,
        out Vector3 staffTip)
    {
        return TryGetHandDrivenStaffSegment(
            alignVisualStaff: false,
            out staffBase,
            out staffTip);
    }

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

    public void ConfigurePrimaryAttackAudio(
        AudioClip firstClip,
        AudioClip secondClip,
        float volume)
    {
        firstSwingClip = firstClip;
        secondSwingClip = secondClip;
        swingVolume = Mathf.Clamp01(volume);
    }

    public void ConfigurePrimaryAttackImpactAudio(
        AudioClip firstClip,
        AudioClip secondClip,
        float volume)
    {
        impactClip = firstClip;
        alternateImpactClip = secondClip;
        impactVolume = Mathf.Clamp01(volume);
        lastImpactClip = null;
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

    void Awake()
    {
        ApplySfxSet();
        ResolveDependencies();
    }

    /// <summary>데이터 에셋이 있으면 그 값이 프리팹에 굳은 값을 이긴다.</summary>
    void ApplySfxSet()
    {
        if (sfxSet == null)
            return;

        MonkSfxSet.Apply(
            sfxSet.primarySwing,
            ref firstSwingClip,
            ref secondSwingClip,
            ref swingVolume);
        MonkSfxSet.Apply(
            sfxSet.primaryImpact,
            ref impactClip,
            ref alternateImpactClip,
            ref impactVolume);
        lastImpactClip = null;
    }

    void LateUpdate()
    {
        ResolveDependencies();
        if (attackSource == null ||
            playerController == null ||
            !attackSource.IsAttacking)
        {
            EndAttack();
            return;
        }

        int attackIndex = attackSource.CurrentAttackIndex;
        bool isPrimaryAttack = attackIndex == PrimaryAttackIndex;
        if (!isPrimaryAttack)
            RestoreVisualStaff();

        Vector3 currentBase;
        Vector3 currentTip;
        bool hasCurrentSegment = isPrimaryAttack
            ? TryGetHandDrivenStaffSegment(
                alignVisualStaff: true,
                out currentBase,
                out currentTip)
            : TryGetStaffSegment(out currentBase, out currentTip);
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
            firstSwingSoundPlayed = false;
            secondSwingSoundPlayed = false;
            impactSoundPlayedInWindow = false;
            resonanceRolledInWindow = false;
            hitEnemies.Clear();
            hitBells.Clear();
            hasPreviousStaffPose = false;
            ClearDebugSweepTrail();
        }

        if (isPrimaryAttack)
        {
            PlayPrimarySwingSounds(
                sourceTime,
                hasCurrentSegment
                    ? (currentBase + currentTip) * 0.5f
                    : transform.position);
        }

        int hitWindow = GetHitWindow(
            attackIndex,
            sourceTime,
            normalizedTime);
        if (hitWindow != activeHitWindow)
        {
            activeHitWindow = hitWindow;
            hitEnemies.Clear();
            hitBells.Clear();
            impactSoundPlayedInWindow = false;
            resonanceRolledInWindow = false;
            hasPreviousStaffPose = false;
            ClearDebugSweepTrail();
        }

        if (hitWindow < 0)
        {
            hasPreviousStaffPose = false;
            ClearDebugSweepTrail();
            HideDebugSweep();
        }
        else if (hasCurrentSegment)
        {
            ApplySweep(
                hasPreviousStaffPose ? previousStaffBase : currentBase,
                hasPreviousStaffPose ? previousStaffTip : currentTip,
                currentBase,
                currentTip,
                DamageFor(attackIndex, hitWindow),
                isPrimaryAttack,
                attackIndex);
            previousStaffBase = currentBase;
            previousStaffTip = currentTip;
            hasPreviousStaffPose = true;
            AddDebugSweepSample(currentBase, currentTip);
            ShowDebugSweep(
                hitWindow == 0
                    ? firstHitDebugColor
                    : secondHitDebugColor);
        }

        wasAttacking = true;
        previousAttackIndex = attackIndex;
        previousAttackSourceTime = sourceTime;
        previousNormalizedTime = normalizedTime;
    }

    void OnDisable() => EndAttack();

    void OnValidate()
    {
        virtualStaffLength = Mathf.Max(0.1f, virtualStaffLength);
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
        swingVolume = Mathf.Clamp01(swingVolume);
        impactVolume = Mathf.Clamp01(impactVolume);
    }

    void ResolveDependencies()
    {
        attackSource ??= GetComponent<MannyMarkerSyncedLocomotion>();
        playerController ??=
            GetComponentInParent<WebGLTestPlayerController>();
        damageResonance ??=
            GetComponent<MonkDamageResonance>() ??
            gameObject.AddComponent<MonkDamageResonance>();
        ResolveHands();
        ResolveStaff();
    }

    bool ResolveHands()
    {
        leftHand ??= FindDescendantByName(transform, leftHandObjectName);
        rightHand ??= FindDescendantByName(transform, rightHandObjectName);
        return leftHand != null && rightHand != null;
    }

    bool ResolveStaff()
    {
        if (staff != null && staffMeshFilter != null)
            return true;

        staff = FindDescendantByName(transform, staffObjectName);
        if (staff == null)
            return false;

        staffMeshFilter = staff.GetComponentInChildren<MeshFilter>(true);
        bool resolved =
            staffMeshFilter != null && staffMeshFilter.sharedMesh != null;
        if (resolved && !staffRestCaptured)
            CaptureVisualStaffRest();
        return resolved;
    }

    bool TryGetHandDrivenStaffSegment(
        bool alignVisualStaff,
        out Vector3 staffBase,
        out Vector3 staffTip)
    {
        staffBase = Vector3.zero;
        staffTip = Vector3.zero;
        if (!ResolveHands())
            return false;

        Vector3 handAxis = rightHand.position - leftHand.position;
        if (!IsFinite(handAxis) || handAxis.sqrMagnitude <= 0.0001f)
            return false;

        handAxis.Normalize();
        Vector3 centre = (leftHand.position + rightHand.position) * 0.5f;
        float halfLength = Mathf.Max(0.1f, virtualStaffLength) * 0.5f;
        staffBase = centre - handAxis * halfLength;
        staffTip = centre + handAxis * halfLength;

        if (alignVisualStaff)
            AlignVisualStaff(centre, handAxis);

        return
            IsFinite(staffBase) &&
            IsFinite(staffTip) &&
            Vector3.Distance(staffBase, staffTip) > 0.1f;
    }

    bool TryGetStaffSegment(out Vector3 staffBase, out Vector3 staffTip)
    {
        staffBase = Vector3.zero;
        staffTip = Vector3.zero;
        if (!ResolveStaff())
            return false;

        GetStaffMeshGeometry(
            out Bounds bounds,
            out Vector3 axis,
            out float meshHalfLength);
        float halfLength = Mathf.Max(
            meshHalfLength * usableStaffLength,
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

    void AlignVisualStaff(Vector3 centre, Vector3 handAxis)
    {
        if (!ResolveStaff() || handAxis.sqrMagnitude <= 0.0001f)
            return;

        GetStaffMeshGeometry(
            out Bounds bounds,
            out Vector3 meshAxisLocal,
            out _);
        Vector3 currentAxis = staffMeshFilter.transform
            .TransformDirection(meshAxisLocal)
            .normalized;
        Vector3 targetAxis = handAxis.normalized;
        if (Vector3.Dot(currentAxis, targetAxis) < 0f)
            targetAxis = -targetAxis;

        staff.rotation =
            Quaternion.FromToRotation(currentAxis, targetAxis) *
            staff.rotation;
        Vector3 currentCentre =
            staffMeshFilter.transform.TransformPoint(bounds.center);
        staff.position += centre - currentCentre;
        staffVisualOverridden = true;
    }

    void CaptureVisualStaffRest()
    {
        if (staff == null)
            return;

        staffRestLocalPosition = staff.localPosition;
        staffRestLocalRotation = staff.localRotation;
        staffRestLocalScale = staff.localScale;
        staffRestCaptured = true;
    }

    void RestoreVisualStaff()
    {
        if (!staffVisualOverridden || !staffRestCaptured || staff == null)
            return;

        staff.localPosition = staffRestLocalPosition;
        staff.localRotation = staffRestLocalRotation;
        staff.localScale = staffRestLocalScale;
        staffVisualOverridden = false;
    }

    void GetStaffMeshGeometry(
        out Bounds bounds,
        out Vector3 axis,
        out float halfLength)
    {
        bounds = staffMeshFilter.sharedMesh.bounds;
        Vector3 extents = bounds.extents;
        int longestAxis =
            extents.x >= extents.y && extents.x >= extents.z
                ? 0
                : extents.y >= extents.z
                    ? 1
                    : 2;
        axis = longestAxis switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };
        halfLength = longestAxis switch
        {
            0 => extents.x,
            1 => extents.y,
            _ => extents.z,
        };
    }

    int GetHitWindow(
        int attackIndex,
        float sourceTime,
        float normalizedTime)
    {
        if (attackIndex == ElementSkillAttackIndex)
            return -1;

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

    void PlayPrimarySwingSounds(float sourceTime, Vector3 position)
    {
        float frame = sourceTime * PrimaryAttackFrameRate;
        if (!firstSwingSoundPlayed && frame >= firstHitStartFrame)
        {
            firstSwingSoundPlayed = true;
            PlaySwingSound(firstSwingClip, position);
        }
        if (!secondSwingSoundPlayed && frame >= secondHitStartFrame)
        {
            secondSwingSoundPlayed = true;
            PlaySwingSound(secondSwingClip, position);
        }
    }

    void PlaySwingSound(AudioClip clip, Vector3 position)
    {
        if (clip == null || SwingVolume <= 0f)
            return;

        SfxPlayer.Play(
            clip,
            position,
            SfxCategory.Action,
            SwingVolume,
            1f,
            0.025f,
            gameObject.GetInstanceID());
    }

    void ApplySweep(
        Vector3 previousBase,
        Vector3 previousTip,
        Vector3 currentBase,
        Vector3 currentTip,
        float attackDamage,
        bool isPrimaryAttack,
        int attackIndex)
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
                QueryTriggerInteraction.Collide);

            for (int index = 0; index < hitCount; index++)
            {
                Collider candidate = hitBuffer[index];
                hitBuffer[index] = null;
                if (candidate == null ||
                    candidate.transform.IsChildOf(playerController.transform))
                {
                    continue;
                }

                MonkTempleBellTarget bell =
                    candidate.GetComponentInParent<MonkTempleBellTarget>();
                if (bell != null)
                {
                    if (hitBells.Add(bell))
                    {
                        Vector3 bellHitDirection = currentTip - previousTip;
                        if (bellHitDirection.sqrMagnitude <= 0.0001f)
                            bellHitDirection = currentTip - currentBase;
                        bell.Strike(
                            candidate.ClosestPoint(currentTip),
                            bellHitDirection);
                    }
                    continue;
                }

                // Enemy trigger volumes were excluded before bell support;
                // preserve that behaviour while allowing the bell receiver.
                if (candidate.isTrigger)
                    continue;

                EnemyHealth enemy =
                    candidate.GetComponentInParent<EnemyHealth>();
                if (enemy == null || !hitEnemies.Add(enemy))
                    continue;

                HitCount++;
                Vector3 direction = currentTip - previousTip;
                if (direction.sqrMagnitude <= 0.0001f)
                    direction = currentTip - currentBase;
                Vector3 hitPoint = candidate.ClosestPoint(currentTip);
                if (!impactSoundPlayedInWindow)
                {
                    PlayStaffImpactSound(hitPoint, attackIndex);
                    impactSoundPlayedInWindow = true;
                }
                enemy.TakeDamage(
                    attackDamage,
                    new DamageInfo(
                        playerController.gameObject,
                        currentTip,
                        hitPoint,
                        direction,
                        DamageType.Physical,
                        suppressHitAudio: true));
                if (isPrimaryAttack && !resonanceRolledInWindow)
                {
                    resonanceRolledInWindow =
                        damageResonance != null &&
                        damageResonance.TryRollOnPrimaryHit(enemy, hitPoint);
                }
            }
        }
    }

    void PlayStaffImpactSound(Vector3 position, int attackIndex)
    {
        // 좌클릭은 연타라 두 소리를 <b>번갈아</b> 낸다 — 같은 소리가 두 번
        // 이어지면 타격이 하나로 뭉쳐 들린다. 우클릭 돌진은 단발이라 번갈아 낼
        // 상대가 없으므로 둘 중 하나를 무작위로 고른다.
        AudioClip selectedClip =
            attackIndex == MonkTargetRushSkill.RushAttackIndex
                ? PickRandomImpactClip()
                : SelectImpactClip();
        if (selectedClip == null || ImpactVolume <= 0f)
            return;

        SfxPlayer.Play(
            selectedClip,
            position,
            SfxCategory.Impact,
            ImpactVolume,
            1f,
            0.025f,
            gameObject.GetInstanceID());
    }

    AudioClip PickRandomImpactClip()
    {
        if (impactClip == null)
            return alternateImpactClip;
        if (alternateImpactClip == null)
            return impactClip;
        return UnityEngine.Random.value < 0.5f
            ? impactClip
            : alternateImpactClip;
    }

    AudioClip SelectImpactClip()
    {
        if (impactClip == null)
            return alternateImpactClip;
        if (alternateImpactClip == null || alternateImpactClip == impactClip)
            return impactClip;

        AudioClip selectedClip;
        if (lastImpactClip == null)
        {
            selectedClip = UnityEngine.Random.value < 0.5f
                ? impactClip
                : alternateImpactClip;
        }
        else
        {
            selectedClip = lastImpactClip == impactClip
                ? alternateImpactClip
                : impactClip;
        }

        lastImpactClip = selectedClip;
        return selectedClip;
    }

    void EndAttack()
    {
        RestoreVisualStaff();
        wasAttacking = false;
        previousAttackIndex = -1;
        activeHitWindow = -1;
        firstSwingSoundPlayed = false;
        secondSwingSoundPlayed = false;
        impactSoundPlayedInWindow = false;
        resonanceRolledInWindow = false;
        previousAttackSourceTime = 0f;
        previousNormalizedTime = 0f;
        hasPreviousStaffPose = false;
        hitEnemies.Clear();
        hitBells.Clear();
        ClearDebugSweepTrail();
        HideDebugSweep();
    }

    void ShowDebugSweep(Color color)
    {
#if UNITY_EDITOR
        if (!showAttackHitboxes)
        {
            HideDebugSweep();
            return;
        }

        if (debugRenderer == null)
        {
            debugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "MonkAttackHitboxDebug");
        }

        debugRenderer.ShowSweepTrail(
            debugBaseSamples,
            debugTipSamples,
            color,
            hitRadius * 2f);
#endif
    }

    void AddDebugSweepSample(Vector3 staffBase, Vector3 staffTip)
    {
        const int maximumDebugSamples = 48;
        if (debugBaseSamples.Count >= maximumDebugSamples)
        {
            debugBaseSamples.RemoveAt(0);
            debugTipSamples.RemoveAt(0);
        }

        debugBaseSamples.Add(staffBase);
        debugTipSamples.Add(staffTip);
    }

    void ClearDebugSweepTrail()
    {
        debugBaseSamples.Clear();
        debugTipSamples.Clear();
    }

    void HideDebugSweep()
    {
        debugRenderer?.Hide();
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
