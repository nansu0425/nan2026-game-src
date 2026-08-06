using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public sealed class MannyMarkerSyncedLocomotion : MonoBehaviour
{
    const int WalkDirectionCount = 8;
    const int RunDirectionCount = 3;
    const int RollDirectionCount = 8;
    public const int BasicAttackFollowUpIndex = 3;
    const int AttackClipCount = BasicAttackFollowUpIndex;
    const int IdleInputIndex = 0;
    const int WalkInputOffset = 1;
    const int JogInputOffset = WalkInputOffset + WalkDirectionCount;
    const int MixerInputCount =
        1 + WalkDirectionCount + RunDirectionCount;
    const int LocomotionPoseInputIndex = 0;
    const int RollActionInputIndex = 1;
    const int AttackActionInputIndex = 2;
    const int RoarActionInputIndex = 3;
    const int DeathActionInputIndex = 4;
    const int FullBodyMixerInputCount = 5;
    const int UpperBodyBasePoseInputIndex = 0;
    const int UpperBodyPelvisAccentInputIndex = 1;
    const int UpperBodyAttackInputIndex = 2;
    const int UpperBodyLayerMixerInputCount = 3;
    const int UpperBodyIdleBasePoseInputIndex = 0;
    const int UpperBodyIdleOverrideInputIndex = 1;
    const int UpperBodyIdleLayerMixerInputCount = 2;
    const float WalkGroundSpeed = 400f;
    const float JogGroundSpeed = 600f;
    const float MaximumRunDirectionAngle = 67.5f;
    public const float UpperBodySkillReleaseTime = 0.33f;

    // Matches the source clip order in MannyAnimationSetup.
    static readonly float[] DirectionAngles =
    {
        0f,
        -45f,
        -90f,
        -135f,
        180f,
        135f,
        90f,
        45f
    };

    // The run profile stores only F / FL / FR, in that order. Walking and
    // rolling retain the full eight-direction layout.
    static readonly int[] RunAnchorDirectionIndexes = { 0, 1, 7 };

    static readonly string[] UnrealSpineBoneNames =
    {
        "spine_01",
        "spine_02",
        "spine_03",
        "spine_04",
        "spine_05"
    };

    static readonly string[] MixamoSpineBoneNames =
    {
        "mixamorig:Spine",
        "mixamorig:Spine1",
        "mixamorig:Spine2"
    };

    static readonly string[] SwordGripBoneNames =
    {
        "index_01_r",
        "index_02_r",
        "index_03_r",
        "middle_01_r",
        "middle_02_r",
        "middle_03_r",
        "ring_01_r",
        "ring_02_r",
        "ring_03_r",
        "pinky_01_r",
        "pinky_02_r",
        "pinky_03_r",
        "thumb_01_r",
        "thumb_02_r",
        "thumb_03_r"
    };

    [Header("Marker-synchronised locomotion")]
    [SerializeField] MannyLocomotionSyncProfile syncProfile;
    [SerializeField] float targetWeightInterpolationSpeed = 5f;
    [SerializeField, Min(0.01f)] float worldMovementDistanceScale = 1f;
    [SerializeField] float[] directionalWorldMovementDistanceScales =
        Array.Empty<float>();
    [SerializeField, Min(0.01f)] float walkCadenceMultiplier = 4f / 3f;
    [SerializeField, Min(0.01f)] float runCadenceMultiplier = 1.2f;

    [Header("Directional stability")]
    [SerializeField] float directionSectorHysteresis = 6f;

    [Header("Orientation warping")]
    [SerializeField] float maxOrientationWarpAngle = 30f;
    [SerializeField] float orientationWarpSmoothTime = 0.08f;
    [SerializeField] float orientationWarpMaxSpeed = 720f;

    [Header("Full-body action slot")]
    [SerializeField] AnimationClip[] rollClips =
        Array.Empty<AnimationClip>();
    [SerializeField] AnimationClip[] attackClips =
        Array.Empty<AnimationClip>();
    [SerializeField] AnimationClip basicAttackFollowUpClip;
    [SerializeField] AnimationClip roarClip;
    [SerializeField, Range(0.1f, 1f)]
    float combo3PlaybackEndNormalized = 0.65f;
    [SerializeField]
    Vector2Int basicAttackSourceFrameRange = new(-1, -1);
    [SerializeField]
    Vector2Int basicAttackFollowUpSourceFrameRange = new(-1, -1);
    [SerializeField]
    Vector2Int skillAttackSourceFrameRange = new(-1, -1);
    [SerializeField, Min(0.1f)]
    float primaryAttackPlaybackSpeedMultiplier = 1f;
    [SerializeField, Min(0.1f)]
    float combo5PlaybackDuration = 1.3f;
    [SerializeField, Min(1)]
    int roarPlaybackEndFrame = 100;
    [SerializeField, Min(0.1f)]
    float roarPlaybackDuration = 1.5f;
    [SerializeField, Min(0)]
    int roarAcceleratedEndFrame = 50;
    [SerializeField, Min(1f)]
    float roarEarlySpeedMultiplier = 2f;
    [SerializeField] float fullBodyActionBlendInDuration = 0.06f;
    [SerializeField] float fullBodyActionBlendOutDuration = 0.1f;
    [SerializeField] float attackToRollBlendDuration = 0.08f;
    [SerializeField] bool useInPlaceAttackRoot = true;
    [SerializeField] bool useUpperBodyBasicAttacks;
    [SerializeField, Range(0f, 1f)]
    float upperBodyBasicAttackPelvisWeight = 0.2f;

    [Header("Optional upper-body action slot")]
    [SerializeField] AnimationClip upperBodyAttackClip;
    [SerializeField] string upperBodyRootBoneName = "mixamorig:Spine";
    [SerializeField, Min(0f)] float upperBodyActionBlendInDuration = 0.06f;
    [SerializeField, Min(0f)] float upperBodyActionBlendOutDuration = 0.1f;

    [Header("Optional upper-body idle slot")]
    [SerializeField] AnimationClip upperBodyIdleClip;
    [SerializeField, Min(0.01f)]
    float upperBodyIdlePlaybackSpeed = 1f;

    Animator animator;
    PlayableGraph playableGraph;
    AnimationMixerPlayable mixer;
    AnimationMixerPlayable fullBodyMixer;
    AnimationMixerPlayable rollActionMixer;
    AnimationMixerPlayable attackActionMixer;
    AnimationMixerPlayable roarActionMixer;
    AnimationLayerMixerPlayable upperBodyLayerMixer;
    AnimationLayerMixerPlayable upperBodyIdleLayerMixer;
    AnimationScriptPlayable lowerBodyWarpPlayable;
    AnimationScriptPlayable upperBodyAimPlayable;
    AnimationScriptPlayable attackInPlacePlayable;
    AnimationScriptPlayable swordGripPlayable;
    AnimationClipPlayable idlePlayable;
    AnimationClipPlayable roarPlayable;
    AnimationClipPlayable overrideRoarPlayable;
    AnimationClip overrideRoarClip;
    AnimationClip activeRoarClip;
    AnimationClip deathClip;
    AnimationClipPlayable deathPlayable;
    AnimationClipPlayable upperBodyAttackPlayable;
    AnimationClipPlayable upperBodyIdlePlayable;
    AnimationMixerPlayable upperBodyAttackSelectionMixer;
    AnimationClipPlayable pelvisAccentAttackPlayable;
    AnimationMixerPlayable pelvisAccentAttackSelectionMixer;
    AnimationClipPlayable overrideUpperBodyAttackPlayable;
    AnimationClipPlayable overridePelvisAccentAttackPlayable;
    AnimationClip overrideUpperBodyAttackClip;
    AnimationClip activeUpperBodyAttackClip;
    bool upperBodyAttackUsesOverride;
    RuntimeClip[] walkRuntimeClips = Array.Empty<RuntimeClip>();
    RuntimeClip[] jogRuntimeClips = Array.Empty<RuntimeClip>();
    AnimationClipPlayable[] rollPlayables =
        Array.Empty<AnimationClipPlayable>();
    AnimationClipPlayable[] attackPlayables =
        Array.Empty<AnimationClipPlayable>();
    // The imported Generic clips keep locomotion on the animated "root"
    // transform instead of Unity's Animator root-motion stream. This shared
    // state carries that sampled curve safely out of the animation job.
    NativeArray<AttackRootMotionState> attackRootMotionState;
    float[] currentMixerWeights = Array.Empty<float>();
    float[] targetMixerWeights = Array.Empty<float>();
    Transform rootBone;
    Transform pelvis;
    Transform ikFootRoot;
    Transform upperBodyRoot;
    Transform[] spineBones = Array.Empty<Transform>();
    Transform[] swordGripBones = Array.Empty<Transform>();
    bool hasSwordSocket;
    int anchorDirectionIndex = -1;
    double locomotionCycle;
    float requestedDirection;
    float requestedGroundSpeed;
    float currentVisualBaseAngle;
    float currentOrientationWarpAngle;
    float orientationWarpVelocity;
    float currentLocomotionWeight;
    int directionSectorSwitchCount;
    int activeRollDirectionIndex = -1;
    float rollElapsed;
    float activeRollDuration;
    int activeAttackIndex = -1;
    float attackElapsed;
    float actionSpeedMultiplier = 1f;
    float activeAttackDuration;
    float roarElapsed;
    float activeRoarDuration;
    float deathElapsed;
    float activeDeathDuration;
    float deathBlendInDuration;
    float upperBodyAttackElapsed;
    float activeUpperBodyAttackDuration;
    float attackToRollBlendElapsed;
    float fullBodyActionWeight;
    Vector3 capturedAttackRootMotionDelta;
    float requestedUpperBodyAimYaw;
    float requestedUpperBodyAimWeight;
    float appliedOrientationWarpAngle;
    float appliedUpperBodyAimYaw;
    bool requestedMoving;
    bool rollPlaying;
    bool attackPlaying;
    bool roarPlaying;
    bool roarUsesOverride;
    bool roarUsesDefaultSourceTiming;
    bool deathPlaying;
    bool deathPoseHeld;
    bool upperBodyAttackPlaying;
    bool attackUsesUpperBodyLayer;
    bool attackFinalSamplePending;
    bool attackToRollBlending;
    bool graphReady;
    AvatarMask runtimeUpperBodyAttackMask;
    AvatarMask runtimePelvisAccentAttackMask;
    AvatarMask runtimeUpperBodyIdleMask;

    public MannyLocomotionSyncProfile SyncProfile => syncProfile;
    public float WorldMovementDistanceScale =>
        Mathf.Max(worldMovementDistanceScale, 0.01f);
    public bool HasDirectionalWorldMovementDistanceScales =>
        directionalWorldMovementDistanceScales != null &&
        directionalWorldMovementDistanceScales.Length ==
            WalkDirectionCount &&
        directionalWorldMovementDistanceScales.All(scale => scale > 0f);
    public bool IsGraphReady => graphReady;
    public bool HasValidSyncProfile =>
        syncProfile != null && syncProfile.IsValid;
    public float CurrentMarkerPhase =>
        Mathf.Repeat((float)locomotionCycle, 1f);
    public float CurrentAnchorAngle =>
        anchorDirectionIndex >= 0
            ? DirectionAngles[anchorDirectionIndex]
            : 0f;
    public float CurrentVisualBaseAngle => currentVisualBaseAngle;
    public float CurrentOrientationWarpAngle =>
        currentOrientationWarpAngle;
    public float CurrentLowerBodyDirectionAngle =>
        NormalizeAngle(
            currentVisualBaseAngle +
            currentOrientationWarpAngle);
    public float CurrentDirectionError =>
        Mathf.Abs(
            Mathf.DeltaAngle(
                CurrentLowerBodyDirectionAngle,
                requestedDirection));
    public float CurrentLocomotionWeight => currentLocomotionWeight;
    public int CurrentAnchorDirectionIndex => anchorDirectionIndex;
    public int DirectionSectorSwitchCount => directionSectorSwitchCount;
    public int CurrentActiveDirectionalClipCount =>
        CountActiveDirectionalClips();
    public bool HasValidRollClips =>
        rollClips != null &&
        rollClips.Length == RollDirectionCount &&
        rollClips.All(clip => clip != null);
    public bool HasValidAttackClips =>
        attackClips != null &&
        attackClips.Length == AttackClipCount &&
        attackClips.All(clip => clip != null);
    public bool HasAnyValidAttackClip =>
        attackClips != null &&
        attackClips.Length == AttackClipCount &&
        attackClips.Any(clip => clip != null);
    public bool HasValidBasicAttackFollowUpClip =>
        basicAttackFollowUpClip != null;
    public bool HasValidRoarClip => roarClip != null;
    public bool HasValidDeathClip => deathClip != null;
    public bool HasValidUpperBodyAttackClip => upperBodyAttackClip != null;
    public bool HasValidUpperBodyIdleClip => upperBodyIdleClip != null;
    public bool CanPlayRoll =>
        graphReady &&
        HasValidRollClips &&
        !IsPlayingFullBodyAction;
    public bool CanPlayAttack =>
        graphReady &&
        HasAnyValidAttackClip &&
        attackActionMixer.IsValid() &&
        (!useInPlaceAttackRoot ||
         (attackInPlacePlayable.IsValid() &&
          attackRootMotionState.IsCreated)) &&
        !IsPlayingFullBodyAction;
    public bool CanPlayRoar =>
        graphReady &&
        HasValidRoarClip &&
        roarPlayable.IsValid() &&
        roarActionMixer.IsValid() &&
        fullBodyMixer.IsValid() &&
        !IsPlayingFullBodyAction;
    public bool CanPlayDeath =>
        graphReady &&
        HasValidDeathClip &&
        deathPlayable.IsValid() &&
        fullBodyMixer.IsValid();
    public bool CanPlayUpperBodyAttack =>
        graphReady &&
        HasValidUpperBodyAttackClip &&
        upperBodyAttackPlayable.IsValid() &&
        upperBodyAttackSelectionMixer.IsValid() &&
        upperBodyLayerMixer.IsValid() &&
        upperBodyRoot != null &&
        !IsPlayingFullBodyAction;
    public bool CanTransitionAttackToRoll =>
        graphReady &&
        attackPlaying &&
        !rollPlaying &&
        HasValidRollClips &&
        rollPlayables.Length == RollDirectionCount &&
        rollActionMixer.IsValid() &&
        attackActionMixer.IsValid() &&
        fullBodyMixer.IsValid();
    public bool IsPlayingFullBodyAction =>
        rollPlaying || attackPlaying || roarPlaying || deathPlaying;
    public bool IsRolling => rollPlaying;
    public bool IsAttacking => attackPlaying;
    public bool IsCurrentAttackUpperBodyOnly =>
        attackPlaying && attackUsesUpperBodyLayer;
    public bool IsRoaring => roarPlaying;
    public bool IsPlayingDeath => deathPlaying;
    public bool IsDeathPoseHeld => deathPlaying && deathPoseHeld;
    public bool IsPlayingUpperBodyAttack => upperBodyAttackPlaying;
    public bool IsUpperBodySkillInputLocked =>
        upperBodyAttackPlaying &&
        upperBodyAttackElapsed + 0.0001f <
        Mathf.Min(
            UpperBodySkillReleaseTime,
            activeUpperBodyAttackDuration);
    public bool IsAttackToRollBlending => attackToRollBlending;
    public int CurrentRollDirectionIndex => activeRollDirectionIndex;
    public int CurrentAttackIndex => activeAttackIndex;
    public float CurrentRollDuration =>
        rollPlaying ? activeRollDuration : 0f;
    public float CurrentAttackDuration =>
        attackPlaying ? activeAttackDuration : 0f;
    public float SecondaryAttackPlaybackDuration =>
        Mathf.Max(0.1f, combo5PlaybackDuration);
    public float CurrentAttackSourceDuration =>
        attackPlaying && activeAttackIndex >= 0
            ? GetAttackSourceDuration(activeAttackIndex)
            : 0f;
    public float CurrentAttackSourceTime =>
        attackPlaying && activeAttackIndex >= 0
            ? GetAttackSourceStartTime(activeAttackIndex) +
              AttackNormalizedTime * CurrentAttackSourceDuration
            : 0f;
    public float ActionSpeedMultiplier => actionSpeedMultiplier;
    public float CurrentRoarDuration =>
        roarPlaying ? activeRoarDuration : 0f;
    public float CurrentDeathDuration =>
        deathPlaying ? activeDeathDuration : 0f;
    public AnimationClip[] RollClips => rollClips;
    public AnimationClip[] AttackClips => attackClips;
    public AnimationClip BasicAttackFollowUpClip =>
        basicAttackFollowUpClip;
    public Vector2Int BasicAttackSourceFrameRange =>
        basicAttackSourceFrameRange;
    public Vector2Int BasicAttackFollowUpSourceFrameRange =>
        basicAttackFollowUpSourceFrameRange;
    public Vector2Int SkillAttackSourceFrameRange =>
        skillAttackSourceFrameRange;
    public float PrimaryAttackPlaybackSpeedMultiplier =>
        Mathf.Max(0.1f, primaryAttackPlaybackSpeedMultiplier);
    public AnimationClip RoarClip => roarClip;
    public AnimationClip DeathClip => deathClip;
    public AnimationClip UpperBodyAttackClip => upperBodyAttackClip;
    public AnimationClip UpperBodyIdleClip => upperBodyIdleClip;
    public float UpperBodyIdlePlaybackSpeed =>
        Mathf.Max(0.01f, upperBodyIdlePlaybackSpeed);
    public int RoarPlaybackEndFrame =>
        Mathf.Max(1, roarPlaybackEndFrame);
    public float FullBodyActionWeight => fullBodyActionWeight;
    public float UpperBodyAttackWeight =>
        upperBodyLayerMixer.IsValid()
            ? upperBodyLayerMixer.GetInputWeight(
                UpperBodyAttackInputIndex)
            : 0f;
    public float UpperBodyIdleWeight =>
        upperBodyIdleLayerMixer.IsValid()
            ? upperBodyIdleLayerMixer.GetInputWeight(
                UpperBodyIdleOverrideInputIndex)
            : 0f;
    public float UpperBodyBasicAttackPelvisWeight =>
        Mathf.Clamp01(upperBodyBasicAttackPelvisWeight);
    public bool UsesUpperBodyAttackLayer =>
        graphReady &&
        upperBodyLayerMixer.IsValid() &&
        runtimeUpperBodyAttackMask != null &&
        runtimePelvisAccentAttackMask != null;
    public bool UsesUpperBodyBasicAttacks =>
        useUpperBodyBasicAttacks;
    public Vector3 CapturedAttackRootMotionDelta =>
        capturedAttackRootMotionDelta;
    public bool UsesAnimationJobsForBodySeparation =>
        graphReady &&
        lowerBodyWarpPlayable.IsValid() &&
        upperBodyAimPlayable.IsValid();
    public int ProceduralSpineBoneCount => spineBones.Length;
    public bool UsesInPlaceAttackRoot =>
        graphReady &&
        useInPlaceAttackRoot &&
        attackInPlacePlayable.IsValid() &&
        attackRootMotionState.IsCreated;
    public float CurrentLocomotionBranchOrientationWarpAngle =>
        appliedOrientationWarpAngle;
    public float CurrentLocomotionBranchUpperBodyAimYaw =>
        appliedUpperBodyAimYaw;
    public float RollNormalizedTime =>
        rollPlaying
            ? Mathf.Clamp01(
                rollElapsed /
                Mathf.Max(activeRollDuration, 0.01f))
            : 0f;
    public float AttackNormalizedTime =>
        attackPlaying
            ? Mathf.Clamp01(
                attackElapsed /
                Mathf.Max(activeAttackDuration, 0.01f))
            : 0f;
    public float RoarNormalizedTime =>
        roarPlaying
            ? GetActiveRoarNormalizedTime()
            : 0f;
    public float DeathNormalizedTime =>
        deathPlaying
            ? Mathf.Clamp01(
                deathElapsed /
                Mathf.Max(activeDeathDuration, 0.01f))
            : 0f;

    public static bool IsRunDirectionSupported(float directionDegrees)
    {
        return Mathf.Abs(
                   Mathf.DeltaAngle(
                       0f,
                       directionDegrees)) <=
               MaximumRunDirectionAngle + 0.001f;
    }

    public void Configure(MannyLocomotionSyncProfile profile)
    {
        Configure(profile, rollClips, attackClips, roarClip);
    }

    public void SetActionSpeedMultiplier(float multiplier)
    {
        actionSpeedMultiplier = Mathf.Max(0.1f, multiplier);
    }

    public void Configure(
        MannyLocomotionSyncProfile profile,
        AnimationClip[] directionalRollClips)
    {
        Configure(
            profile,
            directionalRollClips,
            attackClips,
            roarClip);
    }

    public void Configure(
        MannyLocomotionSyncProfile profile,
        AnimationClip[] directionalRollClips,
        AnimationClip[] fullBodyAttackClips)
    {
        Configure(
            profile,
            directionalRollClips,
            fullBodyAttackClips,
            roarClip);
    }

    public void Configure(
        MannyLocomotionSyncProfile profile,
        AnimationClip[] directionalRollClips,
        AnimationClip[] fullBodyAttackClips,
        AnimationClip fullBodyRoarClip)
    {
        Configure(
            profile,
            directionalRollClips,
            fullBodyAttackClips,
            fullBodyRoarClip,
            upperBodyAttackClip);
    }

    public void Configure(
        MannyLocomotionSyncProfile profile,
        AnimationClip[] directionalRollClips,
        AnimationClip[] fullBodyAttackClips,
        AnimationClip fullBodyRoarClip,
        AnimationClip optionalUpperBodyAttackClip)
    {
        syncProfile = profile;
        rollClips =
            directionalRollClips != null
                ? directionalRollClips.ToArray()
                : Array.Empty<AnimationClip>();
        attackClips =
            fullBodyAttackClips != null
                ? fullBodyAttackClips.ToArray()
                : Array.Empty<AnimationClip>();
        roarClip = fullBodyRoarClip;
        upperBodyAttackClip = optionalUpperBodyAttackClip;
        CacheBones();

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
    }

    public void ConfigureRoarPlayback(
        int playbackEndFrame,
        float playbackDuration,
        int acceleratedEndFrame,
        float earlySpeedMultiplier)
    {
        roarPlaybackEndFrame = Mathf.Max(1, playbackEndFrame);
        roarPlaybackDuration = Mathf.Max(0.1f, playbackDuration);
        roarAcceleratedEndFrame = Mathf.Clamp(
            acceleratedEndFrame,
            0,
            roarPlaybackEndFrame);
        roarEarlySpeedMultiplier = Mathf.Max(1f, earlySpeedMultiplier);
    }

    public void ConfigureDeathClip(AnimationClip clip)
    {
        if (deathClip == clip)
            return;

        deathClip = clip;
        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
    }

    public void ConfigureBasicAttackFollowUp(AnimationClip followUpClip)
    {
        basicAttackFollowUpClip = followUpClip;

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
    }

    public void ConfigureUpperBodyIdle(AnimationClip idleClip)
    {
        upperBodyIdleClip = idleClip;
        CacheBones();

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
    }

    public void ConfigureUpperBodyIdlePlaybackSpeed(float multiplier)
    {
        upperBodyIdlePlaybackSpeed = Mathf.Max(0.01f, multiplier);
        if (upperBodyIdlePlayable.IsValid())
        {
            upperBodyIdlePlayable.SetSpeed(
                UpperBodyIdlePlaybackSpeed);
        }
    }

    public void ConfigureBasicAttackSourceFrameRanges(
        Vector2Int firstAttackFrames,
        Vector2Int followUpFrames)
    {
        basicAttackSourceFrameRange =
            NormalizeSourceFrameRange(firstAttackFrames);
        basicAttackFollowUpSourceFrameRange =
            NormalizeSourceFrameRange(followUpFrames);
    }

    public void ConfigureSkillAttackSourceFrameRange(
        Vector2Int skillAttackFrames)
    {
        skillAttackSourceFrameRange =
            NormalizeSourceFrameRange(skillAttackFrames);
    }

    public void ConfigurePrimaryAttackPlaybackSpeed(float multiplier)
    {
        primaryAttackPlaybackSpeedMultiplier =
            Mathf.Max(0.1f, multiplier);
    }

    public void ConfigureSecondaryAttackPlaybackDuration(float duration)
    {
        combo5PlaybackDuration = Mathf.Max(0.1f, duration);
    }

    public void ConfigureAttackInPlaceRoot(bool enabled)
    {
        useInPlaceAttackRoot = enabled;

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
    }

    public void ConfigureBasicAttacksAsUpperBody(bool enabled)
    {
        useUpperBodyBasicAttacks = enabled;

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
    }

    public void ConfigureUpperBodyBasicAttackPelvisWeight(float weight)
    {
        upperBodyBasicAttackPelvisWeight = Mathf.Clamp01(weight);
    }

    public void ConfigureWorldMovementDistanceScale(float scale)
    {
        worldMovementDistanceScale = Mathf.Max(scale, 0.01f);
    }

    public void ConfigureDirectionalWorldMovementDistanceScales(
        float[] scales)
    {
        if (scales == null || scales.Length == 0)
        {
            directionalWorldMovementDistanceScales = Array.Empty<float>();
            return;
        }
        if (scales.Length != WalkDirectionCount)
        {
            throw new ArgumentException(
                $"Expected {WalkDirectionCount} directional movement " +
                $"scales, received {scales.Length}.",
                nameof(scales));
        }

        directionalWorldMovementDistanceScales = scales
            .Select(scale => Mathf.Max(scale, 0.01f))
            .ToArray();
    }

    public float GetWorldMovementDistanceScale(float directionDegrees)
    {
        if (!HasDirectionalWorldMovementDistanceScales)
            return WorldMovementDistanceScale;

        // DirectionAngles advance counter-clockwise in -45 degree steps:
        // F, FL, L, BL, B, BR, R, FR. Interpolating adjacent entries keeps
        // controller speed continuous while the animation anchor changes.
        float directionalIndex = Mathf.Repeat(
            -NormalizeAngle(directionDegrees) / 45f,
            WalkDirectionCount);
        int fromIndex = Mathf.FloorToInt(directionalIndex);
        int toIndex = (fromIndex + 1) % WalkDirectionCount;
        return Mathf.Lerp(
            directionalWorldMovementDistanceScales[fromIndex],
            directionalWorldMovementDistanceScales[toIndex],
            directionalIndex - fromIndex);
    }

    public bool TryPlayRoll(
        float directionDegrees,
        out float duration)
    {
        return TryPlayRoll(
            directionDegrees,
            requestedDuration: 0f,
            out duration);
    }

    public bool TryPlayRoll(
        float directionDegrees,
        float requestedDuration,
        out float duration)
    {
        duration = 0f;
        if (!CanPlayRoll ||
            rollPlayables.Length != RollDirectionCount ||
            !rollActionMixer.IsValid() ||
            !fullBodyMixer.IsValid())
        {
            return false;
        }

        StopUpperBodyAttack();

        activeRollDirectionIndex =
            FindNearestDirectionIndex(
                NormalizeAngle(directionDegrees));
        for (int index = 0;
             index < rollPlayables.Length;
             index++)
        {
            rollPlayables[index].SetTime(0d);
            rollActionMixer.SetInputWeight(
                index,
                index == activeRollDirectionIndex ? 1f : 0f);
        }

        activeRollDuration =
            requestedDuration > 0f
                ? requestedDuration
                : rollClips[activeRollDirectionIndex].length;
        activeRollDuration =
            Mathf.Max(activeRollDuration, 0.01f);
        rollElapsed = 0f;
        rollPlaying = true;
        SetFullBodyActionWeight(0f);
        duration = activeRollDuration;
        return true;
    }

    public bool TryPlayAttack(
        int attackIndex,
        out float duration)
    {
        if (attackIndex < 0 || attackIndex >= AttackClipCount)
        {
            duration = 0f;
            return false;
        }

        return TryPlayAttackInternal(attackIndex, out duration);
    }

    public bool TryPlayBasicAttackFollowUp(out float duration)
    {
        if (!HasValidBasicAttackFollowUpClip)
        {
            duration = 0f;
            return false;
        }

        return TryPlayAttackInternal(
            BasicAttackFollowUpIndex,
            out duration);
    }

    bool TryPlayAttackInternal(int attackIndex, out float duration)
    {
        duration = 0f;
        AnimationClip attackClip = GetAttackClip(attackIndex);
        bool playAsUpperBody =
            useUpperBodyBasicAttacks &&
            IsBasicAttackIndex(attackIndex);
        if (IsUpperBodySkillInputLocked ||
            !CanPlayAttack ||
            attackIndex < 0 ||
            attackIndex >= GetRuntimeAttackClipCount() ||
            attackPlayables.Length != GetRuntimeAttackClipCount() ||
            attackClip == null ||
            !attackPlayables[attackIndex].IsValid() ||
            !attackActionMixer.IsValid() ||
            !fullBodyMixer.IsValid() ||
            (playAsUpperBody &&
             (!UsesUpperBodyAttackLayer ||
              attackClip == null)))
        {
            return false;
        }

        StopUpperBodyAttack();

        if (playAsUpperBody &&
            !TrySelectUpperBodyBasicAttackClip(
                attackIndex,
                attackClip))
        {
            return false;
        }

        activeAttackIndex = attackIndex;
        attackUsesUpperBodyLayer = playAsUpperBody;
        for (int index = 0;
             index < attackPlayables.Length;
             index++)
        {
            bool selected = index == activeAttackIndex;
            bool valid = attackPlayables[index].IsValid();
            if (valid)
            {
                attackPlayables[index].SetTime(
                    selected
                        ? GetAttackSourceStartTime(activeAttackIndex)
                        : 0d);
            }
            attackActionMixer.SetInputWeight(
                index,
                selected && valid ? 1f : 0f);
        }

        activeAttackDuration =
            Mathf.Max(
                GetAttackPlaybackDuration(
                    activeAttackIndex),
                0.01f);
        attackElapsed = 0f;
        capturedAttackRootMotionDelta = Vector3.zero;
        attackFinalSamplePending = false;
        if (!attackUsesUpperBodyLayer)
            BeginAttackRootMotionCapture();
        attackPlaying = true;
        SetFullBodyActionWeight(0f);
        if (attackUsesUpperBodyLayer)
            SetUpperBodyAttackWeight(0f);
        duration = activeAttackDuration;
        return true;
    }

    bool TrySelectUpperBodyBasicAttackClip(
        int attackIndex,
        AnimationClip clip)
    {
        if (clip == null ||
            !upperBodyAttackSelectionMixer.IsValid() ||
            !upperBodyAttackPlayable.IsValid())
        {
            return false;
        }

        bool useOverride = clip != upperBodyAttackClip;
        if (useOverride && !TryPrepareOverrideUpperBodyAttack(clip))
            return false;

        AnimationClipPlayable playable = useOverride
            ? overrideUpperBodyAttackPlayable
            : upperBodyAttackPlayable;
        AnimationClipPlayable pelvisPlayable = useOverride
            ? overridePelvisAccentAttackPlayable
            : pelvisAccentAttackPlayable;
        if (!playable.IsValid() || !pelvisPlayable.IsValid())
            return false;

        double sourceStartTime =
            GetAttackSourceStartTime(attackIndex);
        playable.SetTime(sourceStartTime);
        pelvisPlayable.SetTime(sourceStartTime);
        upperBodyAttackSelectionMixer.SetInputWeight(
            0,
            useOverride ? 0f : 1f);
        upperBodyAttackSelectionMixer.SetInputWeight(
            1,
            useOverride ? 1f : 0f);
        SetPelvisAccentSelectionWeights(useOverride);
        return true;
    }

    public bool TryPlayRoar(out float duration)
    {
        duration = 0f;
        if (IsUpperBodySkillInputLocked ||
            !CanPlayRoar)
            return false;

        return StartRoar(
            roarClip,
            GetRoarPlaybackDuration(),
            useOverride: false,
            useDefaultSourceTiming: true,
            out duration);
    }

    public bool TryPlayRoarClipForDuration(
        AnimationClip requestedClip,
        float playbackDuration,
        out float duration)
    {
        duration = 0f;
        if (IsUpperBodySkillInputLocked ||
            !CanPlayRoar ||
            requestedClip == null)
        {
            return false;
        }

        bool useOverride = requestedClip != roarClip;
        if (useOverride && !TryPrepareOverrideRoar(requestedClip))
            return false;

        return StartRoar(
            requestedClip,
            Mathf.Max(playbackDuration, 0.01f),
            useOverride,
            useDefaultSourceTiming: false,
            out duration);
    }

    bool StartRoar(
        AnimationClip requestedClip,
        float playbackDuration,
        bool useOverride,
        bool useDefaultSourceTiming,
        out float duration)
    {
        StopUpperBodyAttack();

        AnimationClipPlayable playable = useOverride
            ? overrideRoarPlayable
            : roarPlayable;
        playable.SetTime(0d);
        roarActionMixer.SetInputWeight(0, useOverride ? 0f : 1f);
        roarActionMixer.SetInputWeight(1, useOverride ? 1f : 0f);
        activeRoarClip = requestedClip;
        activeRoarDuration = Mathf.Max(playbackDuration, 0.01f);
        roarElapsed = 0f;
        roarUsesOverride = useOverride;
        roarUsesDefaultSourceTiming = useDefaultSourceTiming;
        roarPlaying = true;
        SetFullBodyActionWeight(0f);
        duration = activeRoarDuration;
        return true;
    }

    bool TryPrepareOverrideRoar(AnimationClip requestedClip)
    {
        if (overrideRoarPlayable.IsValid())
            return overrideRoarClip == requestedClip;
        if (!playableGraph.IsValid() || !roarActionMixer.IsValid())
            return false;

        overrideRoarClip = requestedClip;
        overrideRoarPlayable =
            AnimationClipPlayable.Create(
                playableGraph,
                requestedClip);
        overrideRoarPlayable.SetApplyFootIK(false);
        overrideRoarPlayable.SetApplyPlayableIK(false);
        overrideRoarPlayable.SetSpeed(0d);
        playableGraph.Connect(
            overrideRoarPlayable,
            0,
            roarActionMixer,
            1);
        roarActionMixer.SetInputWeight(1, 0f);
        return true;
    }

    /// <summary>
    /// Interrupts the current action and plays the configured full-body death
    /// clip once. The final frame remains held until <see cref="CancelDeath"/>
    /// is called or the animation graph is rebuilt.
    /// </summary>
    public bool TryPlayDeath(
        float blendInDuration,
        out float duration)
    {
        duration = 0f;
        if (!CanPlayDeath)
            return false;

        if (deathPlaying)
        {
            duration = activeDeathDuration;
            return true;
        }

        CancelFullBodyAction();
        StopUpperBodyAttack();
        deathPlayable.SetTime(0d);
        deathElapsed = 0f;
        activeDeathDuration = Mathf.Max(deathClip.length, 0.01f);
        deathBlendInDuration = Mathf.Max(0f, blendInDuration);
        deathPoseHeld = false;
        deathPlaying = true;
        SetFullBodyActionWeight(0f);
        duration = activeDeathDuration;
        return true;
    }

    public void CancelDeath()
    {
        if (!deathPlaying && !deathPoseHeld)
            return;

        deathPlaying = false;
        deathPoseHeld = false;
        deathElapsed = 0f;
        activeDeathDuration = 0f;
        deathBlendInDuration = 0f;
        if (deathPlayable.IsValid())
            deathPlayable.SetTime(0d);
        SetFullBodyActionWeight(0f);
    }

    public bool TryPlayUpperBodyAttack(out float duration)
    {
        float clipDuration =
            upperBodyAttackClip != null
                ? upperBodyAttackClip.length
                : 0f;
        return TryPlayUpperBodyAttackForDuration(
            clipDuration,
            out duration);
    }

    public bool TryPlayUpperBodyAttackForDuration(
        float playbackDuration,
        out float duration)
    {
        return TryPlayUpperBodyAttackClipForDuration(
            upperBodyAttackClip,
            playbackDuration,
            out duration);
    }

    public bool TryPlayUpperBodyAttackClipForDuration(
        AnimationClip requestedClip,
        float playbackDuration,
        out float duration)
    {
        duration = 0f;
        if (!CanPlayUpperBodyAttack || requestedClip == null)
            return false;

        if (upperBodyAttackPlaying)
        {
            if (IsUpperBodySkillInputLocked)
                return false;

            StopUpperBodyAttack();
        }

        bool useOverride = requestedClip != upperBodyAttackClip;
        if (useOverride &&
            !TryPrepareOverrideUpperBodyAttack(requestedClip))
        {
            return false;
        }

        upperBodyAttackUsesOverride = useOverride;
        activeUpperBodyAttackClip = requestedClip;
        AnimationClipPlayable playable = useOverride
            ? overrideUpperBodyAttackPlayable
            : upperBodyAttackPlayable;
        playable.SetTime(0d);
        upperBodyAttackSelectionMixer.SetInputWeight(
            0,
            useOverride ? 0f : 1f);
        upperBodyAttackSelectionMixer.SetInputWeight(
            1,
            useOverride ? 1f : 0f);
        SetPelvisAccentSelectionWeights(useOverride);
        upperBodyAttackElapsed = 0f;
        activeUpperBodyAttackDuration =
            Mathf.Max(playbackDuration, 0.01f);
        upperBodyAttackPlaying = true;
        SetUpperBodyAttackWeight(0f);
        duration = activeUpperBodyAttackDuration;
        return true;
    }

    bool TryPrepareOverrideUpperBodyAttack(AnimationClip requestedClip)
    {
        if (overrideUpperBodyAttackPlayable.IsValid())
        {
            return
                overrideUpperBodyAttackClip == requestedClip &&
                overridePelvisAccentAttackPlayable.IsValid();
        }
        if (!playableGraph.IsValid() ||
            !upperBodyAttackSelectionMixer.IsValid() ||
            !pelvisAccentAttackSelectionMixer.IsValid())
        {
            return false;
        }

        overrideUpperBodyAttackClip = requestedClip;
        overrideUpperBodyAttackPlayable =
            AnimationClipPlayable.Create(
                playableGraph,
                requestedClip);
        overrideUpperBodyAttackPlayable.SetApplyFootIK(false);
        overrideUpperBodyAttackPlayable.SetApplyPlayableIK(false);
        overrideUpperBodyAttackPlayable.SetSpeed(0d);
        playableGraph.Connect(
            overrideUpperBodyAttackPlayable,
            0,
            upperBodyAttackSelectionMixer,
            1);
        overridePelvisAccentAttackPlayable =
            AnimationClipPlayable.Create(
                playableGraph,
                requestedClip);
        overridePelvisAccentAttackPlayable.SetApplyFootIK(false);
        overridePelvisAccentAttackPlayable.SetApplyPlayableIK(false);
        overridePelvisAccentAttackPlayable.SetSpeed(0d);
        playableGraph.Connect(
            overridePelvisAccentAttackPlayable,
            0,
            pelvisAccentAttackSelectionMixer,
            1);
        upperBodyAttackSelectionMixer.SetInputWeight(1, 0f);
        pelvisAccentAttackSelectionMixer.SetInputWeight(1, 0f);
        return true;
    }

    void SetPelvisAccentSelectionWeights(bool useOverride)
    {
        if (!pelvisAccentAttackSelectionMixer.IsValid())
            return;

        pelvisAccentAttackSelectionMixer.SetInputWeight(
            0,
            useOverride ? 0f : 1f);
        pelvisAccentAttackSelectionMixer.SetInputWeight(
            1,
            useOverride ? 1f : 0f);
    }

    public bool TryCancelAttackIntoRoll(
        float directionDegrees,
        out float duration)
    {
        duration = 0f;
        if (!CanTransitionAttackToRoll)
            return false;

        activeRollDirectionIndex =
            FindNearestDirectionIndex(
                NormalizeAngle(directionDegrees));
        for (int index = 0;
             index < rollPlayables.Length;
             index++)
        {
            rollPlayables[index].SetTime(0d);
            rollActionMixer.SetInputWeight(
                index,
                index == activeRollDirectionIndex ? 1f : 0f);
        }

        activeRollDuration =
            Mathf.Max(
                rollClips[activeRollDirectionIndex].length,
                0.01f);
        rollElapsed = 0f;
        rollPlaying = true;
        attackFinalSamplePending = false;
        EndAttackRootMotionCapture();
        if (attackUsesUpperBodyLayer)
        {
            SetUpperBodyAttackWeight(0f);
            ClearAttackBranchState();
            attackToRollBlendElapsed = 0f;
            attackToRollBlending = false;
            SetFullBodyActionWeight(0f);
            duration = activeRollDuration;
            return true;
        }

        attackToRollBlendElapsed = 0f;
        attackToRollBlending = true;
        SetAttackToRollBlendWeights(0f);
        duration = activeRollDuration;
        return true;
    }

    public void CancelFullBodyAction()
    {
        // Death is terminal presentation state. Normal attack/roar cleanup
        // may still arrive from the controller after health reached zero, so
        // it must not clear the held death pose.
        if (deathPlaying)
            return;

        StopRoll();
        StopAttack();
        StopRoar();
        StopUpperBodyAttack();
    }

    public Vector3 ConsumeAttackRootMotionDelta()
    {
        if (!attackRootMotionState.IsCreated)
            return Vector3.zero;

        AttackRootMotionState state = attackRootMotionState[0];
        Vector3 localDelta = state.PendingLocalDelta;
        state.PendingLocalDelta = Vector3.zero;
        attackRootMotionState[0] = state;

        if (!IsFinite(localDelta) ||
            localDelta.sqrMagnitude <= 0f)
        {
            return Vector3.zero;
        }

        Transform motionSpace =
            rootBone != null
                ? rootBone.parent
                : transform;
        Vector3 worldDelta =
            motionSpace != null
                ? motionSpace.TransformVector(localDelta)
                : transform.TransformVector(localDelta);
        worldDelta.y = 0f;
        if (!IsFinite(worldDelta))
            return Vector3.zero;

        capturedAttackRootMotionDelta += worldDelta;
        return worldDelta;
    }

    void Awake()
    {
        animator = GetComponent<Animator>();
        CacheBones();
    }

    void OnEnable()
    {
        if (!Application.isPlaying)
            return;

        if (animator == null)
            animator = GetComponent<Animator>();
        CacheBones();
        RebuildGraph();
    }

    void OnDisable()
    {
        DestroyGraph();
    }

    public void SetLocomotion(
        float directionDegrees,
        float groundSpeed,
        bool isMoving,
        float deltaTime)
    {
        requestedDirection = NormalizeAngle(directionDegrees);
        requestedGroundSpeed = Mathf.Clamp(
            groundSpeed,
            0f,
            JogGroundSpeed);
        requestedMoving = isMoving;

        if (!graphReady)
        {
            if (Application.isPlaying)
                RebuildGraph();
            if (!graphReady)
                return;
        }

        float safeDeltaTime = Mathf.Max(0f, deltaTime);
        UpdateDirectionAnchor();
        BuildTargetWeights();
        InterpolateMixerWeights(safeDeltaTime);
        AdvanceAndSampleLocomotion(safeDeltaTime);
        UpdateOrientationWarp(safeDeltaTime);
        UpdateProceduralBodyJobData();
    }

    public void SetUpperBodyAim(float yawDegrees, float weight)
    {
        requestedUpperBodyAimYaw =
            NormalizeAngle(yawDegrees);
        requestedUpperBodyAimWeight =
            Mathf.Clamp01(weight);
        UpdateProceduralBodyJobData();
    }

    public void ClearProceduralBodyInput()
    {
        requestedUpperBodyAimYaw = 0f;
        requestedUpperBodyAimWeight = 0f;
        currentOrientationWarpAngle = 0f;
        orientationWarpVelocity = 0f;
        UpdateProceduralBodyJobData();
    }

    void RebuildGraph()
    {
        DestroyGraph();
        if (animator == null ||
            syncProfile == null ||
            !syncProfile.IsValid)
        {
            return;
        }

        playableGraph = PlayableGraph.Create(
            $"{name} Marker Synced Locomotion");
        playableGraph.SetTimeUpdateMode(
            DirectorUpdateMode.GameTime);
        mixer = AnimationMixerPlayable.Create(
            playableGraph,
            MixerInputCount);
        fullBodyMixer = AnimationMixerPlayable.Create(
            playableGraph,
            FullBodyMixerInputCount);
        rollActionMixer = AnimationMixerPlayable.Create(
            playableGraph,
            RollDirectionCount);
        attackActionMixer = AnimationMixerPlayable.Create(
            playableGraph,
            GetRuntimeAttackClipCount());
        roarActionMixer = AnimationMixerPlayable.Create(
            playableGraph,
            2);

        idlePlayable = AnimationClipPlayable.Create(
            playableGraph,
            syncProfile.IdleClip);
        idlePlayable.SetApplyFootIK(false);
        idlePlayable.SetApplyPlayableIK(false);
        playableGraph.Connect(
            idlePlayable,
            0,
            mixer,
            IdleInputIndex);

        walkRuntimeClips = CreateRuntimeClips(
            syncProfile.WalkClips,
            WalkInputOffset);
        jogRuntimeClips = CreateRuntimeClips(
            syncProfile.JogClips,
            JogInputOffset);
        rollPlayables = CreateRollPlayables();
        attackPlayables = CreateAttackPlayables();
        roarPlayable = CreateRoarPlayable();
        deathPlayable = CreateDeathPlayable();

        if (TryCreateProceduralBodyPipeline())
        {
            playableGraph.Connect(
                upperBodyAimPlayable,
                0,
                fullBodyMixer,
                LocomotionPoseInputIndex);
        }
        else
        {
            playableGraph.Connect(
                mixer,
                0,
                fullBodyMixer,
                LocomotionPoseInputIndex);
        }
        playableGraph.Connect(
            rollActionMixer,
            0,
            fullBodyMixer,
            RollActionInputIndex);
        if (useInPlaceAttackRoot && TryCreateAttackInPlacePipeline())
        {
            playableGraph.Connect(
                attackInPlacePlayable,
                0,
                fullBodyMixer,
                AttackActionInputIndex);
        }
        else
        {
            playableGraph.Connect(
                attackActionMixer,
                0,
                fullBodyMixer,
                AttackActionInputIndex);
        }
        if (roarPlayable.IsValid())
        {
            playableGraph.Connect(
                roarPlayable,
                0,
                roarActionMixer,
                0);
            roarActionMixer.SetInputWeight(0, 1f);
            roarActionMixer.SetInputWeight(1, 0f);
            playableGraph.Connect(
                roarActionMixer,
                0,
                fullBodyMixer,
                RoarActionInputIndex);
        }
        if (deathPlayable.IsValid())
        {
            playableGraph.Connect(
                deathPlayable,
                0,
                fullBodyMixer,
                DeathActionInputIndex);
            fullBodyMixer.SetInputWeight(DeathActionInputIndex, 0f);
        }
        SetFullBodyActionWeight(0f);

        bool hasSwordGripPipeline = TryCreateSwordGripPipeline();
        Playable basePosePlayable =
            hasSwordGripPipeline
                ? swordGripPlayable
                : fullBodyMixer;
        bool hasUpperBodyAttackLayer =
            TryCreateUpperBodyAttackLayer(basePosePlayable);
        Playable upperBodyActionPosePlayable =
            hasUpperBodyAttackLayer
                ? upperBodyLayerMixer
                : basePosePlayable;
        bool hasUpperBodyIdleLayer =
            TryCreateUpperBodyIdleLayer(upperBodyActionPosePlayable);

        AnimationPlayableOutput output =
            AnimationPlayableOutput.Create(
                playableGraph,
                "Marker Synced Locomotion + Actions",
                animator);
        if (hasUpperBodyIdleLayer)
            output.SetSourcePlayable(upperBodyIdleLayerMixer);
        else if (hasUpperBodyAttackLayer)
            output.SetSourcePlayable(upperBodyLayerMixer);
        else
            output.SetSourcePlayable(basePosePlayable);

        currentMixerWeights = new float[MixerInputCount];
        targetMixerWeights = new float[MixerInputCount];
        currentMixerWeights[IdleInputIndex] = 1f;
        targetMixerWeights[IdleInputIndex] = 1f;
        ApplyMixerWeights();

        anchorDirectionIndex = -1;
        locomotionCycle = 0d;
        currentVisualBaseAngle = 0f;
        currentOrientationWarpAngle = 0f;
        orientationWarpVelocity = 0f;
        currentLocomotionWeight = 0f;
        directionSectorSwitchCount = 0;
        activeRollDirectionIndex = -1;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        rollPlaying = false;
        activeAttackIndex = -1;
        attackElapsed = 0f;
        activeAttackDuration = 0f;
        roarElapsed = 0f;
        activeRoarDuration = 0f;
        activeRoarClip = null;
        roarUsesOverride = false;
        roarUsesDefaultSourceTiming = false;
        deathElapsed = 0f;
        activeDeathDuration = 0f;
        deathBlendInDuration = 0f;
        deathPlaying = false;
        deathPoseHeld = false;
        upperBodyAttackElapsed = 0f;
        activeUpperBodyAttackDuration = 0f;
        attackToRollBlendElapsed = 0f;
        attackPlaying = false;
        roarPlaying = false;
        upperBodyAttackPlaying = false;
        attackUsesUpperBodyLayer = false;
        attackToRollBlending = false;
        requestedUpperBodyAimYaw = 0f;
        requestedUpperBodyAimWeight = 0f;
        appliedOrientationWarpAngle = 0f;
        appliedUpperBodyAimYaw = 0f;
        graphReady = true;
        SetUpperBodyAttackWeight(0f);
        UpdateUpperBodyIdleWeight();
        UpdateProceduralBodyJobData();
        playableGraph.Play();
    }

    bool TryCreateProceduralBodyPipeline()
    {
        if (animator == null ||
            pelvis == null ||
            (spineBones.Length != UnrealSpineBoneNames.Length &&
             spineBones.Length != MixamoSpineBoneNames.Length))
        {
            return false;
        }

        bool usesMixamoSpine =
            spineBones.Length == MixamoSpineBoneNames.Length;

        LowerBodyOrientationWarpJob lowerBodyJob = new()
        {
            Pelvis = animator.BindStreamTransform(pelvis),
            IkFootRoot =
                ikFootRoot != null
                    ? animator.BindStreamTransform(ikFootRoot)
                    : default,
            SpineRoot =
                animator.BindStreamTransform(spineBones[0]),
            AppliedAngle = 0f
        };
        lowerBodyWarpPlayable =
            AnimationScriptPlayable.Create(
                playableGraph,
                lowerBodyJob,
                1);
        lowerBodyWarpPlayable.SetProcessInputs(true);
        playableGraph.Connect(
            mixer,
            0,
            lowerBodyWarpPlayable,
            0);
        lowerBodyWarpPlayable.SetInputWeight(0, 1f);

        UpperBodyAimJob upperBodyJob = new()
        {
            Spine01 = animator.BindStreamTransform(spineBones[0]),
            Spine02 = animator.BindStreamTransform(spineBones[1]),
            Spine03 = animator.BindStreamTransform(spineBones[2]),
            Spine04 = usesMixamoSpine
                ? default
                : animator.BindStreamTransform(spineBones[3]),
            Spine05 = usesMixamoSpine
                ? default
                : animator.BindStreamTransform(spineBones[4]),
            Spine01Weight = usesMixamoSpine ? 0.2f : 0.1f,
            Spine02Weight = usesMixamoSpine ? 0.3f : 0.15f,
            Spine03Weight = usesMixamoSpine ? 0.5f : 0.2f,
            Spine04Weight = usesMixamoSpine ? 0f : 0.25f,
            Spine05Weight = usesMixamoSpine ? 0f : 0.3f,
            AppliedYaw = 0f
        };
        upperBodyAimPlayable =
            AnimationScriptPlayable.Create(
                playableGraph,
                upperBodyJob,
                1);
        upperBodyAimPlayable.SetProcessInputs(true);
        playableGraph.Connect(
            lowerBodyWarpPlayable,
            0,
            upperBodyAimPlayable,
            0);
        upperBodyAimPlayable.SetInputWeight(0, 1f);
        animator.ResolveAllStreamHandles();
        return true;
    }

    bool TryCreateAttackInPlacePipeline()
    {
        if (animator == null || rootBone == null)
            return false;

        attackRootMotionState =
            new NativeArray<AttackRootMotionState>(
                1,
                Allocator.Persistent,
                NativeArrayOptions.ClearMemory);
        InPlaceRootJob inPlaceRootJob = new()
        {
            Root = animator.BindStreamTransform(rootBone),
            LocalPosition = rootBone.localPosition,
            LocalRotation = rootBone.localRotation,
            RootMotionState = attackRootMotionState
        };
        attackInPlacePlayable =
            AnimationScriptPlayable.Create(
                playableGraph,
                inPlaceRootJob,
                1);
        attackInPlacePlayable.SetProcessInputs(true);
        playableGraph.Connect(
            attackActionMixer,
            0,
            attackInPlacePlayable,
            0);
        attackInPlacePlayable.SetInputWeight(0, 1f);
        animator.ResolveAllStreamHandles();
        return true;
    }

    bool TryCreateSwordGripPipeline()
    {
        if (animator == null ||
            !hasSwordSocket ||
            swordGripBones.Length != SwordGripBoneNames.Length ||
            swordGripBones.Any(bone => bone == null))
        {
            return false;
        }

        SwordGripJob gripJob = new()
        {
            Index01 = animator.BindStreamTransform(swordGripBones[0]),
            Index02 = animator.BindStreamTransform(swordGripBones[1]),
            Index03 = animator.BindStreamTransform(swordGripBones[2]),
            Middle01 = animator.BindStreamTransform(swordGripBones[3]),
            Middle02 = animator.BindStreamTransform(swordGripBones[4]),
            Middle03 = animator.BindStreamTransform(swordGripBones[5]),
            Ring01 = animator.BindStreamTransform(swordGripBones[6]),
            Ring02 = animator.BindStreamTransform(swordGripBones[7]),
            Ring03 = animator.BindStreamTransform(swordGripBones[8]),
            Pinky01 = animator.BindStreamTransform(swordGripBones[9]),
            Pinky02 = animator.BindStreamTransform(swordGripBones[10]),
            Pinky03 = animator.BindStreamTransform(swordGripBones[11]),
            Thumb01 = animator.BindStreamTransform(swordGripBones[12]),
            Thumb02 = animator.BindStreamTransform(swordGripBones[13]),
            Thumb03 = animator.BindStreamTransform(swordGripBones[14]),
            FingerProximalOffset =
                Quaternion.Euler(0f, 28f, 0f),
            FingerMiddleOffset =
                Quaternion.Euler(0f, 58f, 0f),
            FingerDistalOffset =
                Quaternion.Euler(0f, 55f, 0f),
            ThumbProximalOffset =
                Quaternion.Euler(0f, 18f, 0f),
            ThumbMiddleOffset =
                Quaternion.Euler(0f, 38f, 0f),
            ThumbDistalOffset =
                Quaternion.Euler(0f, 30f, 0f)
        };
        swordGripPlayable =
            AnimationScriptPlayable.Create(
                playableGraph,
                gripJob,
                1);
        swordGripPlayable.SetProcessInputs(true);
        playableGraph.Connect(
            fullBodyMixer,
            0,
            swordGripPlayable,
            0);
        swordGripPlayable.SetInputWeight(0, 1f);
        animator.ResolveAllStreamHandles();
        return true;
    }

    bool TryCreateUpperBodyAttackLayer(Playable basePosePlayable)
    {
        if (!basePosePlayable.IsValid() ||
            !HasValidUpperBodyAttackClip ||
            upperBodyRoot == null ||
            pelvis == null)
        {
            return false;
        }

        runtimeUpperBodyAttackMask = CreateUpperBodyAttackMask();
        runtimePelvisAccentAttackMask =
            CreatePelvisAccentAttackMask();
        if (runtimeUpperBodyAttackMask == null ||
            runtimePelvisAccentAttackMask == null)
        {
            return false;
        }

        upperBodyLayerMixer =
            AnimationLayerMixerPlayable.Create(
                playableGraph,
                UpperBodyLayerMixerInputCount);
        upperBodyAttackPlayable =
            AnimationClipPlayable.Create(
                playableGraph,
                upperBodyAttackClip);
        upperBodyAttackPlayable.SetApplyFootIK(false);
        upperBodyAttackPlayable.SetApplyPlayableIK(false);
        upperBodyAttackPlayable.SetSpeed(0d);
        upperBodyAttackSelectionMixer =
            AnimationMixerPlayable.Create(
                playableGraph,
                2);
        pelvisAccentAttackPlayable =
            AnimationClipPlayable.Create(
                playableGraph,
                upperBodyAttackClip);
        pelvisAccentAttackPlayable.SetApplyFootIK(false);
        pelvisAccentAttackPlayable.SetApplyPlayableIK(false);
        pelvisAccentAttackPlayable.SetSpeed(0d);
        pelvisAccentAttackSelectionMixer =
            AnimationMixerPlayable.Create(
                playableGraph,
                2);

        playableGraph.Connect(
            basePosePlayable,
            0,
            upperBodyLayerMixer,
            UpperBodyBasePoseInputIndex);
        playableGraph.Connect(
            pelvisAccentAttackPlayable,
            0,
            pelvisAccentAttackSelectionMixer,
            0);
        playableGraph.Connect(
            pelvisAccentAttackSelectionMixer,
            0,
            upperBodyLayerMixer,
            UpperBodyPelvisAccentInputIndex);
        playableGraph.Connect(
            upperBodyAttackPlayable,
            0,
            upperBodyAttackSelectionMixer,
            0);
        playableGraph.Connect(
            upperBodyAttackSelectionMixer,
            0,
            upperBodyLayerMixer,
            UpperBodyAttackInputIndex);
        pelvisAccentAttackSelectionMixer.SetInputWeight(0, 1f);
        pelvisAccentAttackSelectionMixer.SetInputWeight(1, 0f);
        upperBodyAttackSelectionMixer.SetInputWeight(0, 1f);
        upperBodyAttackSelectionMixer.SetInputWeight(1, 0f);
        upperBodyLayerMixer.SetInputWeight(
            UpperBodyBasePoseInputIndex,
            1f);
        upperBodyLayerMixer.SetInputWeight(
            UpperBodyPelvisAccentInputIndex,
            0f);
        upperBodyLayerMixer.SetInputWeight(
            UpperBodyAttackInputIndex,
            0f);
        upperBodyLayerMixer.SetLayerAdditive(
            UpperBodyPelvisAccentInputIndex,
            false);
        upperBodyLayerMixer.SetLayerMaskFromAvatarMask(
            UpperBodyPelvisAccentInputIndex,
            runtimePelvisAccentAttackMask);
        upperBodyLayerMixer.SetLayerAdditive(
            UpperBodyAttackInputIndex,
            false);
        upperBodyLayerMixer.SetLayerMaskFromAvatarMask(
            UpperBodyAttackInputIndex,
            runtimeUpperBodyAttackMask);
        return true;
    }

    bool TryCreateUpperBodyIdleLayer(Playable basePosePlayable)
    {
        if (!basePosePlayable.IsValid() ||
            !HasValidUpperBodyIdleClip ||
            upperBodyRoot == null)
        {
            return false;
        }

        runtimeUpperBodyIdleMask = CreateUpperBodyAttackMask();
        if (runtimeUpperBodyIdleMask == null)
            return false;
        runtimeUpperBodyIdleMask.name = $"{name} Upper Body Idle Mask";

        upperBodyIdleLayerMixer =
            AnimationLayerMixerPlayable.Create(
                playableGraph,
                UpperBodyIdleLayerMixerInputCount);
        upperBodyIdlePlayable =
            AnimationClipPlayable.Create(
                playableGraph,
                upperBodyIdleClip);
        upperBodyIdlePlayable.SetApplyFootIK(false);
        upperBodyIdlePlayable.SetApplyPlayableIK(false);
        upperBodyIdlePlayable.SetSpeed(UpperBodyIdlePlaybackSpeed);

        playableGraph.Connect(
            basePosePlayable,
            0,
            upperBodyIdleLayerMixer,
            UpperBodyIdleBasePoseInputIndex);
        playableGraph.Connect(
            upperBodyIdlePlayable,
            0,
            upperBodyIdleLayerMixer,
            UpperBodyIdleOverrideInputIndex);
        upperBodyIdleLayerMixer.SetInputWeight(
            UpperBodyIdleBasePoseInputIndex,
            1f);
        upperBodyIdleLayerMixer.SetInputWeight(
            UpperBodyIdleOverrideInputIndex,
            0f);
        upperBodyIdleLayerMixer.SetLayerAdditive(
            UpperBodyIdleOverrideInputIndex,
            false);
        upperBodyIdleLayerMixer.SetLayerMaskFromAvatarMask(
            UpperBodyIdleOverrideInputIndex,
            runtimeUpperBodyIdleMask);
        return true;
    }

    AvatarMask CreateUpperBodyAttackMask()
    {
        if (upperBodyRoot == null)
            return null;

        Transform[] transforms =
            GetComponentsInChildren<Transform>(true);
        AvatarMask mask = new()
        {
            name = $"{name} Upper Body Attack Mask"
        };
        mask.transformCount = transforms.Length;
        for (int index = 0; index < transforms.Length; index++)
        {
            Transform candidate = transforms[index];
            mask.SetTransformPath(
                index,
                GetRelativeTransformPath(transform, candidate));
            mask.SetTransformActive(
                index,
                candidate == upperBodyRoot ||
                candidate.IsChildOf(upperBodyRoot));
        }

        return mask;
    }

    AvatarMask CreatePelvisAccentAttackMask()
    {
        if (pelvis == null)
            return null;

        Transform[] transforms =
            GetComponentsInChildren<Transform>(true);
        AvatarMask mask = new()
        {
            name = $"{name} Pelvis Attack Accent Mask"
        };
        mask.transformCount = transforms.Length;
        for (int index = 0; index < transforms.Length; index++)
        {
            Transform candidate = transforms[index];
            mask.SetTransformPath(
                index,
                GetRelativeTransformPath(transform, candidate));
            mask.SetTransformActive(index, candidate == pelvis);
        }

        return mask;
    }

    static string GetRelativeTransformPath(
        Transform root,
        Transform target)
    {
        if (target == root)
            return string.Empty;

        List<string> names = new();
        Transform current = target;
        while (current != null && current != root)
        {
            names.Add(current.name);
            current = current.parent;
        }

        if (current != root)
            return string.Empty;

        names.Reverse();
        return string.Join("/", names);
    }

    RuntimeClip[] CreateRuntimeClips(
        MannyLocomotionSyncClip[] entries,
        int inputOffset)
    {
        RuntimeClip[] runtimeClips =
            new RuntimeClip[entries.Length];
        for (int index = 0; index < entries.Length; index++)
        {
            MannyLocomotionSyncClip entry = entries[index];
            AnimationClipPlayable playable =
                AnimationClipPlayable.Create(
                    playableGraph,
                    entry.Clip);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            playable.SetSpeed(0d);
            playableGraph.Connect(
                playable,
                0,
                mixer,
                inputOffset + index);
            runtimeClips[index] =
                new RuntimeClip(entry, playable);
        }

        return runtimeClips;
    }

    AnimationClipPlayable[] CreateRollPlayables()
    {
        if (!HasValidRollClips)
            return Array.Empty<AnimationClipPlayable>();

        AnimationClipPlayable[] playables =
            new AnimationClipPlayable[RollDirectionCount];
        for (int index = 0; index < RollDirectionCount; index++)
        {
            AnimationClipPlayable playable =
                AnimationClipPlayable.Create(
                    playableGraph,
                    rollClips[index]);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            playable.SetSpeed(0d);
            playableGraph.Connect(
                playable,
                0,
                rollActionMixer,
                index);
            rollActionMixer.SetInputWeight(index, 0f);
            playables[index] = playable;
        }

        return playables;
    }

    AnimationClipPlayable[] CreateAttackPlayables()
    {
        if (!HasAnyValidAttackClip)
            return Array.Empty<AnimationClipPlayable>();

        int clipCount = GetRuntimeAttackClipCount();
        AnimationClipPlayable[] playables =
            new AnimationClipPlayable[clipCount];
        for (int index = 0; index < clipCount; index++)
        {
            AnimationClip clip = GetAttackClip(index);
            if (clip == null)
            {
                attackActionMixer.SetInputWeight(index, 0f);
                continue;
            }

            AnimationClipPlayable playable =
                AnimationClipPlayable.Create(
                    playableGraph,
                    clip);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            playable.SetSpeed(0d);
            playableGraph.Connect(
                playable,
                0,
                attackActionMixer,
                index);
            attackActionMixer.SetInputWeight(index, 0f);
            playables[index] = playable;
        }

        return playables;
    }

    AnimationClipPlayable CreateRoarPlayable()
    {
        if (!HasValidRoarClip)
            return default;

        AnimationClipPlayable playable =
            AnimationClipPlayable.Create(
                playableGraph,
                roarClip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        playable.SetSpeed(0d);
        return playable;
    }

    AnimationClipPlayable CreateDeathPlayable()
    {
        if (!HasValidDeathClip)
            return default;

        AnimationClipPlayable playable =
            AnimationClipPlayable.Create(
                playableGraph,
                deathClip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        playable.SetSpeed(0d);
        return playable;
    }

    void DestroyGraph()
    {
        graphReady = false;
        if (playableGraph.IsValid())
            playableGraph.Destroy();
        if (attackRootMotionState.IsCreated)
            attackRootMotionState.Dispose();
        lowerBodyWarpPlayable = default;
        upperBodyAimPlayable = default;
        attackInPlacePlayable = default;
        swordGripPlayable = default;
        roarPlayable = default;
        deathPlayable = default;
        roarActionMixer = default;
        overrideRoarPlayable = default;
        overrideRoarClip = null;
        activeRoarClip = null;
        roarUsesOverride = false;
        roarUsesDefaultSourceTiming = false;
        deathElapsed = 0f;
        activeDeathDuration = 0f;
        deathBlendInDuration = 0f;
        deathPlaying = false;
        deathPoseHeld = false;
        upperBodyLayerMixer = default;
        upperBodyIdleLayerMixer = default;
        upperBodyAttackPlayable = default;
        upperBodyIdlePlayable = default;
        upperBodyAttackSelectionMixer = default;
        pelvisAccentAttackPlayable = default;
        pelvisAccentAttackSelectionMixer = default;
        overrideUpperBodyAttackPlayable = default;
        overridePelvisAccentAttackPlayable = default;
        overrideUpperBodyAttackClip = null;
        activeUpperBodyAttackClip = null;
        upperBodyAttackUsesOverride = false;
        if (runtimeUpperBodyAttackMask != null)
        {
            if (Application.isPlaying)
                Destroy(runtimeUpperBodyAttackMask);
            else
                DestroyImmediate(runtimeUpperBodyAttackMask);
            runtimeUpperBodyAttackMask = null;
        }
        if (runtimePelvisAccentAttackMask != null)
        {
            if (Application.isPlaying)
                Destroy(runtimePelvisAccentAttackMask);
            else
                DestroyImmediate(runtimePelvisAccentAttackMask);
            runtimePelvisAccentAttackMask = null;
        }
        if (runtimeUpperBodyIdleMask != null)
        {
            if (Application.isPlaying)
                Destroy(runtimeUpperBodyIdleMask);
            else
                DestroyImmediate(runtimeUpperBodyIdleMask);
            runtimeUpperBodyIdleMask = null;
        }

        walkRuntimeClips = Array.Empty<RuntimeClip>();
        jogRuntimeClips = Array.Empty<RuntimeClip>();
        rollPlayables = Array.Empty<AnimationClipPlayable>();
        attackPlayables = Array.Empty<AnimationClipPlayable>();
        currentMixerWeights = Array.Empty<float>();
        targetMixerWeights = Array.Empty<float>();
        activeRollDirectionIndex = -1;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        activeAttackIndex = -1;
        attackElapsed = 0f;
        activeAttackDuration = 0f;
        roarElapsed = 0f;
        activeRoarDuration = 0f;
        activeRoarClip = null;
        upperBodyAttackElapsed = 0f;
        activeUpperBodyAttackDuration = 0f;
        attackToRollBlendElapsed = 0f;
        fullBodyActionWeight = 0f;
        capturedAttackRootMotionDelta = Vector3.zero;
        requestedUpperBodyAimYaw = 0f;
        requestedUpperBodyAimWeight = 0f;
        appliedOrientationWarpAngle = 0f;
        appliedUpperBodyAimYaw = 0f;
        rollPlaying = false;
        attackPlaying = false;
        roarPlaying = false;
        upperBodyAttackPlaying = false;
        attackUsesUpperBodyLayer = false;
        attackFinalSamplePending = false;
        attackToRollBlending = false;
    }

    void UpdateDirectionAnchor()
    {
        if (!requestedMoving ||
            requestedGroundSpeed <= 0.01f)
        {
            return;
        }

        if (anchorDirectionIndex < 0)
        {
            anchorDirectionIndex =
                FindNearestDirectionIndex(requestedDirection);
            return;
        }

        float currentAnchor =
            DirectionAngles[anchorDirectionIndex];
        float switchThreshold =
            22.5f + Mathf.Max(0f, directionSectorHysteresis);
        if (Mathf.Abs(
                Mathf.DeltaAngle(
                    currentAnchor,
                    requestedDirection)) >
            switchThreshold)
        {
            int nextDirectionIndex =
                FindNearestDirectionIndex(requestedDirection);
            if (nextDirectionIndex != anchorDirectionIndex)
            {
                anchorDirectionIndex = nextDirectionIndex;
                directionSectorSwitchCount++;
            }
        }
    }

    void BuildTargetWeights()
    {
        Array.Clear(
            targetMixerWeights,
            0,
            targetMixerWeights.Length);

        if (!requestedMoving ||
            requestedGroundSpeed <= 0.01f ||
            anchorDirectionIndex < 0)
        {
            targetMixerWeights[IdleInputIndex] = 1f;
            return;
        }

        float idleWeight = 0f;
        float walkWeight;
        float jogWeight;
        // Run eligibility follows the requested direction directly. The
        // walking anchor intentionally has hysteresis, so using that anchor
        // here could briefly pair run speed with a lateral walk clip at the
        // F/FL/FR boundary.
        int runClipIndex =
            IsRunDirectionSupported(requestedDirection)
                ? FindRunClipIndex(
                    FindNearestDirectionIndex(requestedDirection))
                : -1;
        if (requestedGroundSpeed <= WalkGroundSpeed)
        {
            walkWeight = Mathf.Clamp01(
                requestedGroundSpeed / WalkGroundSpeed);
            jogWeight = 0f;
            idleWeight = 1f - walkWeight;
        }
        else if (runClipIndex >= 0)
        {
            jogWeight = Mathf.Clamp01(
                (requestedGroundSpeed - WalkGroundSpeed) /
                (JogGroundSpeed - WalkGroundSpeed));
            walkWeight = 1f - jogWeight;
        }
        else
        {
            // A high requested speed must never select a forward run clip
            // while the character is moving sideways or backward.
            walkWeight = 1f;
            jogWeight = 0f;
        }

        targetMixerWeights[IdleInputIndex] = idleWeight;
        targetMixerWeights[
            WalkInputOffset + anchorDirectionIndex] = walkWeight;
        if (runClipIndex >= 0)
        {
            targetMixerWeights[
                JogInputOffset + runClipIndex] = jogWeight;
        }
    }

    void InterpolateMixerWeights(float deltaTime)
    {
        float maxDelta =
            Mathf.Max(0.01f, targetWeightInterpolationSpeed) *
            deltaTime;
        float sum = 0f;
        for (int index = 0;
             index < currentMixerWeights.Length;
             index++)
        {
            currentMixerWeights[index] = Mathf.MoveTowards(
                currentMixerWeights[index],
                targetMixerWeights[index],
                maxDelta);
            sum += currentMixerWeights[index];
        }

        if (sum <= 0.0001f)
        {
            currentMixerWeights[IdleInputIndex] = 1f;
            sum = 1f;
        }

        float inverseSum = 1f / sum;
        for (int index = 0;
             index < currentMixerWeights.Length;
             index++)
        {
            currentMixerWeights[index] *= inverseSum;
        }

        ApplyMixerWeights();
        currentLocomotionWeight =
            1f - currentMixerWeights[IdleInputIndex];
        currentVisualBaseAngle =
            CalculateVisualBaseAngle();
        UpdateUpperBodyIdleWeight();
    }

    void ApplyMixerWeights()
    {
        for (int index = 0;
             index < currentMixerWeights.Length;
             index++)
        {
            mixer.SetInputWeight(
                index,
                currentMixerWeights[index]);
        }
    }

    void AdvanceAndSampleLocomotion(float deltaTime)
    {
        float cadence = CalculateCurrentCadence();
        if (requestedMoving &&
            requestedGroundSpeed > 0.01f &&
            cadence > 0f)
        {
            locomotionCycle += cadence * deltaTime;
        }

        foreach (RuntimeClip clip in walkRuntimeClips)
            clip.Sample(locomotionCycle);
        foreach (RuntimeClip clip in jogRuntimeClips)
            clip.Sample(locomotionCycle);
    }

    public void UpdateFullBodyAction(float deltaTime)
    {
        if (deathPlaying)
        {
            UpdateDeath(deltaTime);
            return;
        }

        UpdateUpperBodyAttack(deltaTime);

        if (attackToRollBlending)
        {
            UpdateAttackToRollBlend(deltaTime);
            return;
        }

        if (rollPlaying)
        {
            UpdateRoll(deltaTime);
            return;
        }

        if (attackPlaying)
        {
            UpdateAttack(deltaTime);
            return;
        }

        if (roarPlaying)
        {
            UpdateRoar(deltaTime);
            return;
        }

        SetFullBodyActionWeight(0f);
    }

    void UpdateDeath(float deltaTime)
    {
        if (!deathPlayable.IsValid() || deathClip == null)
        {
            CancelDeath();
            return;
        }

        if (!deathPoseHeld)
        {
            deathElapsed = Mathf.Min(
                deathElapsed + Mathf.Max(0f, deltaTime),
                activeDeathDuration);
            double sourceTime = Mathf.Min(
                deathElapsed,
                Mathf.Max(0f, deathClip.length - 0.0001f));
            deathPlayable.SetTime(sourceTime);
            if (deathElapsed >= activeDeathDuration)
                deathPoseHeld = true;
        }

        float blendWeight = deathBlendInDuration <= 0f
            ? 1f
            : Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(
                    deathElapsed / deathBlendInDuration));
        SetFullBodyActionWeight(blendWeight);
    }

    void UpdateUpperBodyAttack(float deltaTime)
    {
        if (!upperBodyAttackPlaying)
        {
            if (!attackUsesUpperBodyLayer)
                SetUpperBodyAttackWeight(0f);
            return;
        }

        AnimationClipPlayable activePlayable =
            upperBodyAttackUsesOverride
                ? overrideUpperBodyAttackPlayable
                : upperBodyAttackPlayable;
        if (!activePlayable.IsValid() ||
            activeUpperBodyAttackClip == null ||
            IsPlayingFullBodyAction)
        {
            StopUpperBodyAttack();
            return;
        }

        upperBodyAttackElapsed = Mathf.Min(
            upperBodyAttackElapsed + Mathf.Max(0f, deltaTime),
            activeUpperBodyAttackDuration);
        float normalizedTime = Mathf.Clamp01(
            upperBodyAttackElapsed /
            Mathf.Max(activeUpperBodyAttackDuration, 0.01f));
        activePlayable.SetTime(
            normalizedTime * activeUpperBodyAttackClip.length);

        float blendIn = Mathf.Clamp01(
            upperBodyAttackElapsed /
            Mathf.Max(upperBodyActionBlendInDuration, 0.001f));
        float blendOut = Mathf.Clamp01(
            (activeUpperBodyAttackDuration - upperBodyAttackElapsed) /
            Mathf.Max(upperBodyActionBlendOutDuration, 0.001f));
        SetUpperBodyAttackWeight(Mathf.Min(blendIn, blendOut));

        if (upperBodyAttackElapsed >= activeUpperBodyAttackDuration)
            StopUpperBodyAttack();
    }

    void UpdateAttackToRollBlend(float deltaTime)
    {
        if (!rollPlaying ||
            !attackPlaying ||
            activeRollDirectionIndex < 0 ||
            activeRollDirectionIndex >= rollPlayables.Length ||
            activeAttackIndex < 0 ||
            activeAttackIndex >= attackPlayables.Length)
        {
            StopRoll();
            StopAttack();
            return;
        }

        rollElapsed = Mathf.Min(
            rollElapsed + deltaTime,
            activeRollDuration);
        float rollNormalizedTime =
            Mathf.Clamp01(
                rollElapsed /
                Mathf.Max(activeRollDuration, 0.01f));
        rollPlayables[activeRollDirectionIndex].SetTime(
            rollNormalizedTime *
            rollClips[activeRollDirectionIndex].length);

        attackToRollBlendElapsed += Mathf.Max(0f, deltaTime);
        float linearBlend = Mathf.Clamp01(
            attackToRollBlendElapsed /
            Mathf.Max(attackToRollBlendDuration, 0.001f));
        float smoothedBlend =
            linearBlend * linearBlend *
            (3f - 2f * linearBlend);
        SetAttackToRollBlendWeights(smoothedBlend);

        if (linearBlend < 1f)
            return;

        attackToRollBlending = false;
        ClearAttackBranchState();
        UpdateFullBodyActionWeight(
            rollElapsed,
            activeRollDuration);
    }

    void UpdateRoll(float deltaTime)
    {
        if (activeRollDirectionIndex < 0 ||
            activeRollDirectionIndex >= rollPlayables.Length)
        {
            StopRoll();
            return;
        }

        rollElapsed = Mathf.Min(
            rollElapsed + deltaTime,
            activeRollDuration);
        float normalizedTime =
            Mathf.Clamp01(
                rollElapsed /
                Mathf.Max(activeRollDuration, 0.01f));
        rollPlayables[activeRollDirectionIndex].SetTime(
            normalizedTime *
            rollClips[activeRollDirectionIndex].length);

        UpdateFullBodyActionWeight(
            rollElapsed,
            activeRollDuration);

        if (rollElapsed >= activeRollDuration)
            StopRoll();
    }

    void UpdateAttack(float deltaTime)
    {
        if (activeAttackIndex < 0 ||
            activeAttackIndex >= attackPlayables.Length)
        {
            StopAttack();
            return;
        }

        if (attackFinalSamplePending)
        {
            StopAttack();
            return;
        }

        float previousActionWeight = attackUsesUpperBodyLayer
            ? UpperBodyAttackWeight
            : fullBodyActionWeight;
        attackElapsed = Mathf.Min(
            attackElapsed + deltaTime,
            activeAttackDuration);
        float normalizedTime =
            Mathf.Clamp01(
                attackElapsed /
                Mathf.Max(activeAttackDuration, 0.01f));
        float sourceTime =
            GetAttackSourceStartTime(activeAttackIndex) +
            normalizedTime *
            GetAttackSourceDuration(activeAttackIndex);
        attackPlayables[activeAttackIndex].SetTime(sourceTime);

        if (attackUsesUpperBodyLayer)
        {
            AnimationClip attackClip = GetAttackClip(activeAttackIndex);
            AnimationClipPlayable upperBodyPlayable =
                attackClip == upperBodyAttackClip
                    ? upperBodyAttackPlayable
                    : overrideUpperBodyAttackPlayable;
            AnimationClipPlayable pelvisPlayable =
                attackClip == upperBodyAttackClip
                    ? pelvisAccentAttackPlayable
                    : overridePelvisAccentAttackPlayable;
            if (!upperBodyPlayable.IsValid() ||
                !pelvisPlayable.IsValid())
            {
                StopAttack();
                return;
            }

            upperBodyPlayable.SetTime(sourceTime);
            pelvisPlayable.SetTime(sourceTime);
            UpdateUpperBodyBasicAttackWeight(
                attackElapsed,
                activeAttackDuration);
        }
        else
        {
            UpdateFullBodyActionWeight(
                attackElapsed,
                activeAttackDuration);
        }

        if (attackElapsed >= activeAttackDuration)
        {
            // Keep the branch evaluable for one final animation pass. The
            // controller consumes that last root sample on the next Update.
            attackFinalSamplePending = true;
            if (attackUsesUpperBodyLayer)
            {
                SetUpperBodyAttackWeight(
                    Mathf.Max(previousActionWeight, 0.0001f));
            }
            else
            {
                SetFullBodyActionWeight(
                    Mathf.Max(previousActionWeight, 0.0001f));
            }
        }
    }

    void UpdateRoar(float deltaTime)
    {
        AnimationClipPlayable playable = roarUsesOverride
            ? overrideRoarPlayable
            : roarPlayable;
        if (!playable.IsValid() || activeRoarClip == null)
        {
            StopRoar();
            return;
        }

        roarElapsed = Mathf.Min(
            roarElapsed + deltaTime,
            activeRoarDuration);
        float sourceTime = roarUsesDefaultSourceTiming
            ? GetRoarSourceTime(roarElapsed)
            : GetActiveRoarNormalizedTime() * activeRoarClip.length;
        playable.SetTime(sourceTime);

        UpdateFullBodyActionWeight(
            roarElapsed,
            activeRoarDuration);

        if (roarElapsed >= activeRoarDuration)
            StopRoar();
    }

    void UpdateFullBodyActionWeight(
        float elapsed,
        float duration)
    {
        float blendIn = Mathf.Clamp01(
            elapsed /
            Mathf.Max(fullBodyActionBlendInDuration, 0.001f));
        float blendOut = Mathf.Clamp01(
            (duration - elapsed) /
            Mathf.Max(fullBodyActionBlendOutDuration, 0.001f));
        SetFullBodyActionWeight(Mathf.Min(blendIn, blendOut));
    }

    void UpdateUpperBodyBasicAttackWeight(
        float elapsed,
        float duration)
    {
        float blendIn = Mathf.Clamp01(
            elapsed /
            Mathf.Max(upperBodyActionBlendInDuration, 0.001f));
        float blendOut = Mathf.Clamp01(
            (duration - elapsed) /
            Mathf.Max(upperBodyActionBlendOutDuration, 0.001f));
        SetUpperBodyAttackWeight(Mathf.Min(blendIn, blendOut));
    }

    void StopRoll()
    {
        if (rollActionMixer.IsValid() &&
            activeRollDirectionIndex >= 0 &&
            activeRollDirectionIndex <
                rollActionMixer.GetInputCount())
        {
            rollActionMixer.SetInputWeight(
                activeRollDirectionIndex,
                0f);
        }

        activeRollDirectionIndex = -1;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        rollPlaying = false;
        SetFullBodyActionWeight(0f);
    }

    void StopAttack()
    {
        bool wasUpperBodyAttack = attackUsesUpperBodyLayer;
        ClearAttackBranchState();
        attackToRollBlending = false;
        attackToRollBlendElapsed = 0f;
        SetFullBodyActionWeight(0f);
        if (wasUpperBodyAttack)
            SetUpperBodyAttackWeight(0f);
    }

    void StopRoar()
    {
        roarElapsed = 0f;
        activeRoarDuration = 0f;
        roarPlaying = false;
        activeRoarClip = null;
        roarUsesOverride = false;
        roarUsesDefaultSourceTiming = false;
        if (roarActionMixer.IsValid())
        {
            roarActionMixer.SetInputWeight(0, 1f);
            roarActionMixer.SetInputWeight(1, 0f);
        }
        SetFullBodyActionWeight(0f);
    }

    void StopUpperBodyAttack()
    {
        upperBodyAttackElapsed = 0f;
        activeUpperBodyAttackDuration = 0f;
        upperBodyAttackPlaying = false;
        activeUpperBodyAttackClip = null;
        upperBodyAttackUsesOverride = false;
        if (upperBodyAttackSelectionMixer.IsValid())
        {
            upperBodyAttackSelectionMixer.SetInputWeight(0, 1f);
            upperBodyAttackSelectionMixer.SetInputWeight(1, 0f);
        }
        if (pelvisAccentAttackSelectionMixer.IsValid())
        {
            pelvisAccentAttackSelectionMixer.SetInputWeight(0, 1f);
            pelvisAccentAttackSelectionMixer.SetInputWeight(1, 0f);
        }
        SetUpperBodyAttackWeight(0f);
    }

    void ClearAttackBranchState()
    {
        if (attackActionMixer.IsValid() &&
            activeAttackIndex >= 0 &&
            activeAttackIndex <
                attackActionMixer.GetInputCount())
        {
            attackActionMixer.SetInputWeight(
                activeAttackIndex,
                0f);
        }

        activeAttackIndex = -1;
        attackElapsed = 0f;
        activeAttackDuration = 0f;
        attackPlaying = false;
        attackUsesUpperBodyLayer = false;
        attackFinalSamplePending = false;
        EndAttackRootMotionCapture();
    }

    void BeginAttackRootMotionCapture()
    {
        if (!attackRootMotionState.IsCreated)
            return;

        attackRootMotionState[0] =
            new AttackRootMotionState
            {
                PreviousLocalPosition =
                    rootBone != null
                        ? rootBone.localPosition
                        : Vector3.zero,
                PendingLocalDelta = Vector3.zero,
                HasPrevious = 1,
                CaptureEnabled = 1,
                SampleSequence = 0
            };
    }

    void EndAttackRootMotionCapture()
    {
        if (!attackRootMotionState.IsCreated)
            return;

        AttackRootMotionState state = attackRootMotionState[0];
        state.CaptureEnabled = 0;
        state.HasPrevious = 0;
        state.PendingLocalDelta = Vector3.zero;
        attackRootMotionState[0] = state;
    }

    void SetFullBodyActionWeight(float weight)
    {
        fullBodyActionWeight = Mathf.Clamp01(weight);
        if (fullBodyMixer.IsValid())
        {
            fullBodyMixer.SetInputWeight(
                LocomotionPoseInputIndex,
                1f - fullBodyActionWeight);
            fullBodyMixer.SetInputWeight(
                RollActionInputIndex,
                rollPlaying
                    ? fullBodyActionWeight
                    : 0f);
            fullBodyMixer.SetInputWeight(
                AttackActionInputIndex,
                attackPlaying
                    ? fullBodyActionWeight
                    : 0f);
            fullBodyMixer.SetInputWeight(
                RoarActionInputIndex,
                roarPlaying
                    ? fullBodyActionWeight
                    : 0f);
            fullBodyMixer.SetInputWeight(
                DeathActionInputIndex,
                deathPlaying
                    ? fullBodyActionWeight
                    : 0f);
        }

        UpdateProceduralBodyJobData();
        UpdateUpperBodyIdleWeight();
    }

    void SetUpperBodyAttackWeight(float weight)
    {
        if (!upperBodyLayerMixer.IsValid())
            return;

        float clampedWeight = Mathf.Clamp01(weight);
        upperBodyLayerMixer.SetInputWeight(
            UpperBodyBasePoseInputIndex,
            1f);
        upperBodyLayerMixer.SetInputWeight(
            UpperBodyPelvisAccentInputIndex,
            attackUsesUpperBodyLayer
                ? clampedWeight *
                  UpperBodyBasicAttackPelvisWeight
                : 0f);
        upperBodyLayerMixer.SetInputWeight(
            UpperBodyAttackInputIndex,
            clampedWeight);
        UpdateUpperBodyIdleWeight();
    }

    void UpdateUpperBodyIdleWeight()
    {
        if (!upperBodyIdleLayerMixer.IsValid())
            return;

        float upperBodyActionWeight =
            upperBodyLayerMixer.IsValid()
                ? upperBodyLayerMixer.GetInputWeight(
                    UpperBodyAttackInputIndex)
                : 0f;
        float weight =
            (1f - Mathf.Clamp01(currentLocomotionWeight)) *
            (1f - Mathf.Clamp01(fullBodyActionWeight)) *
            (1f - Mathf.Clamp01(upperBodyActionWeight));
        upperBodyIdleLayerMixer.SetInputWeight(
            UpperBodyIdleBasePoseInputIndex,
            1f);
        upperBodyIdleLayerMixer.SetInputWeight(
            UpperBodyIdleOverrideInputIndex,
            weight);
    }

    void SetAttackToRollBlendWeights(float rollWeight)
    {
        float clampedRollWeight = Mathf.Clamp01(rollWeight);
        fullBodyActionWeight = 1f;
        if (fullBodyMixer.IsValid())
        {
            fullBodyMixer.SetInputWeight(
                LocomotionPoseInputIndex,
                0f);
            fullBodyMixer.SetInputWeight(
                RollActionInputIndex,
                clampedRollWeight);
            fullBodyMixer.SetInputWeight(
                AttackActionInputIndex,
                1f - clampedRollWeight);
            fullBodyMixer.SetInputWeight(
                RoarActionInputIndex,
                0f);
            fullBodyMixer.SetInputWeight(
                DeathActionInputIndex,
                0f);
        }

        UpdateProceduralBodyJobData();
    }

    void UpdateProceduralBodyJobData()
    {
        // These jobs belong only to the locomotion branch. The full-body
        // mixer naturally fades that entire branch under an action, so the
        // correction itself stays continuous throughout roll transitions.
        bool correctionsEnabled = graphReady;

        appliedOrientationWarpAngle =
            correctionsEnabled
                ? currentOrientationWarpAngle *
                  currentLocomotionWeight
                : 0f;
        if (lowerBodyWarpPlayable.IsValid())
        {
            LowerBodyOrientationWarpJob job =
                lowerBodyWarpPlayable
                    .GetJobData<LowerBodyOrientationWarpJob>();
            job.AppliedAngle =
                appliedOrientationWarpAngle;
            lowerBodyWarpPlayable.SetJobData(job);
        }

        appliedUpperBodyAimYaw =
            correctionsEnabled
                ? requestedUpperBodyAimYaw *
                  requestedUpperBodyAimWeight
                : 0f;
        if (upperBodyAimPlayable.IsValid())
        {
            UpperBodyAimJob job =
                upperBodyAimPlayable
                    .GetJobData<UpperBodyAimJob>();
            job.AppliedYaw = appliedUpperBodyAimYaw;
            upperBodyAimPlayable.SetJobData(job);
        }
    }

    float CalculateCurrentCadence()
    {
        if (walkRuntimeClips.Length != WalkDirectionCount ||
            jogRuntimeClips.Length != RunDirectionCount)
        {
            return 0f;
        }

        float weightedHalfCycleDuration = 0f;
        float locomotionWeight = 0f;
        float jogLocomotionWeight = 0f;
        for (int index = 0; index < WalkDirectionCount; index++)
        {
            float walkWeight =
                currentMixerWeights[WalkInputOffset + index];
            weightedHalfCycleDuration +=
                walkRuntimeClips[index].GetHalfCycleDuration(
                    locomotionCycle) *
                walkWeight;
            locomotionWeight += walkWeight;
        }

        for (int index = 0; index < RunDirectionCount; index++)
        {
            float jogWeight =
                currentMixerWeights[JogInputOffset + index];
            weightedHalfCycleDuration +=
                jogRuntimeClips[index].GetHalfCycleDuration(
                    locomotionCycle) *
                jogWeight;
            locomotionWeight += jogWeight;
            jogLocomotionWeight += jogWeight;
        }

        if (locomotionWeight <= 0.0001f)
            return 0f;

        weightedHalfCycleDuration /= locomotionWeight;
        float cadence =
            0.5f /
            Mathf.Max(weightedHalfCycleDuration, 0.01f);
        float normalizedJogWeight = Mathf.Clamp01(
            jogLocomotionWeight / locomotionWeight);
        cadence *= Mathf.Lerp(
            Mathf.Max(walkCadenceMultiplier, 0.01f),
            Mathf.Max(runCadenceMultiplier, 0.01f),
            normalizedJogWeight);
        if (requestedGroundSpeed < WalkGroundSpeed)
        {
            cadence *= Mathf.Clamp01(
                requestedGroundSpeed / WalkGroundSpeed);
        }

        return cadence;
    }

    void UpdateOrientationWarp(float deltaTime)
    {
        float targetWarp = 0f;
        if (requestedMoving &&
            requestedGroundSpeed > 0.01f &&
            currentLocomotionWeight > 0.0001f)
        {
            targetWarp = Mathf.Clamp(
                Mathf.DeltaAngle(
                    currentVisualBaseAngle,
                    requestedDirection),
                -Mathf.Abs(maxOrientationWarpAngle),
                Mathf.Abs(maxOrientationWarpAngle));
        }

        currentOrientationWarpAngle = Mathf.SmoothDampAngle(
            currentOrientationWarpAngle,
            targetWarp,
            ref orientationWarpVelocity,
            Mathf.Max(0.0001f, orientationWarpSmoothTime),
            Mathf.Max(0f, orientationWarpMaxSpeed),
            deltaTime);
    }

    float CalculateVisualBaseAngle()
    {
        float vectorX = 0f;
        float vectorY = 0f;
        float directionalWeight = 0f;
        for (int index = 0; index < WalkDirectionCount; index++)
        {
            float weight =
                currentMixerWeights[WalkInputOffset + index];
            if (weight <= 0f)
                continue;

            float radians =
                DirectionAngles[index] * Mathf.Deg2Rad;
            vectorX += Mathf.Sin(radians) * weight;
            vectorY += Mathf.Cos(radians) * weight;
            directionalWeight += weight;
        }

        for (int index = 0; index < RunDirectionCount; index++)
        {
            float weight =
                currentMixerWeights[JogInputOffset + index];
            if (weight <= 0f)
                continue;

            int directionIndex =
                RunAnchorDirectionIndexes[index];
            float radians =
                DirectionAngles[directionIndex] * Mathf.Deg2Rad;
            vectorX += Mathf.Sin(radians) * weight;
            vectorY += Mathf.Cos(radians) * weight;
            directionalWeight += weight;
        }

        if (directionalWeight <= 0.0001f ||
            new Vector2(vectorX, vectorY).sqrMagnitude <= 0.000001f)
        {
            return CurrentAnchorAngle;
        }

        return NormalizeAngle(
            Mathf.Atan2(vectorX, vectorY) *
            Mathf.Rad2Deg);
    }

    int FindNearestDirectionIndex(float angle)
    {
        int bestIndex = 0;
        float bestDifference = float.PositiveInfinity;
        for (int index = 0; index < DirectionAngles.Length; index++)
        {
            float difference = Mathf.Abs(
                Mathf.DeltaAngle(
                    DirectionAngles[index],
                    angle));
            if (difference < bestDifference - 0.0001f)
            {
                bestDifference = difference;
                bestIndex = index;
            }
            else if (Mathf.Abs(difference - bestDifference) <= 0.0001f &&
                     Mathf.Abs(DirectionAngles[index]) <
                     Mathf.Abs(DirectionAngles[bestIndex]))
            {
                // At exact half-sector boundaries prefer the less-turned
                // clip. For +112.5 this deterministically selects Right
                // (+90), leaving +22.5 degrees for orientation warping.
                bestIndex = index;
            }
        }

        return bestIndex;
    }

    static int FindRunClipIndex(int anchorIndex)
    {
        for (int index = 0;
             index < RunAnchorDirectionIndexes.Length;
             index++)
        {
            if (RunAnchorDirectionIndexes[index] == anchorIndex)
                return index;
        }

        return -1;
    }

    int CountActiveDirectionalClips()
    {
        if (currentMixerWeights.Length != MixerInputCount)
            return 0;

        int count = 0;
        for (int index = WalkInputOffset;
             index < MixerInputCount;
             index++)
        {
            if (currentMixerWeights[index] > 0.001f)
                count++;
        }

        return count;
    }

    void CacheBones()
    {
        Transform[] transforms =
            GetComponentsInChildren<Transform>(true);
        rootBone = transforms.FirstOrDefault(candidate =>
            string.Equals(
                candidate.name,
                "root",
                StringComparison.OrdinalIgnoreCase));
        pelvis = transforms.FirstOrDefault(candidate =>
            candidate.name == "pelvis");
        // Mixamo rigs have neither UE's `root` nor `pelvis`: Hips is their
        // animated top-level body transform. Treating it as both lets the same
        // in-place attack job capture authored attack travel and hand it to the
        // common CharacterController without changing UE mannequin behaviour.
        Transform mixamoHips = transforms.FirstOrDefault(candidate =>
            candidate.name == "mixamorig:Hips");
        rootBone ??= mixamoHips;
        pelvis ??= mixamoHips;
        ikFootRoot = transforms.FirstOrDefault(candidate =>
            candidate.name == "ik_foot_root");
        upperBodyRoot = transforms.FirstOrDefault(candidate =>
            candidate.name == upperBodyRootBoneName);
        spineBones = FindCompleteBoneChain(
            transforms,
            UnrealSpineBoneNames);
        if (spineBones.Length == 0)
        {
            spineBones = FindCompleteBoneChain(
                transforms,
                MixamoSpineBoneNames);
        }
        swordGripBones = SwordGripBoneNames
            .Select(name =>
                transforms.FirstOrDefault(candidate =>
                    candidate.name == name))
            .ToArray();
        hasSwordSocket = transforms.Any(candidate =>
            candidate.name == "RightHandSwordSocket");
    }

    static Transform[] FindCompleteBoneChain(
        Transform[] transforms,
        string[] boneNames)
    {
        Transform[] result = boneNames
            .Select(name =>
                transforms.FirstOrDefault(candidate =>
                    candidate.name == name))
            .ToArray();
        return result.All(candidate => candidate != null)
            ? result
            : Array.Empty<Transform>();
    }

    static float NormalizeAngle(float angle)
    {
        return Mathf.DeltaAngle(0f, angle);
    }

    static bool IsFinite(Vector3 value)
    {
        return !float.IsNaN(value.x) &&
               !float.IsInfinity(value.x) &&
               !float.IsNaN(value.y) &&
               !float.IsInfinity(value.y) &&
               !float.IsNaN(value.z) &&
               !float.IsInfinity(value.z);
    }

    float GetAttackPlaybackEndNormalized(int attackIndex)
    {
        return attackIndex == 0
            ? Mathf.Clamp(
                combo3PlaybackEndNormalized,
                0.1f,
                1f)
            : 1f;
    }

    float GetAttackSourceEndTime(int attackIndex)
    {
        AnimationClip clip = GetAttackClip(attackIndex);
        if (clip == null)
            return 0.01f;

        if (TryGetAttackSourceFrameRange(
                attackIndex,
                out Vector2Int frameRange))
        {
            return Mathf.Clamp(
                frameRange.y / Mathf.Max(clip.frameRate, 1f),
                0.01f,
                Mathf.Max(clip.length, 0.01f));
        }

        return Mathf.Max(
            clip.length *
            GetAttackPlaybackEndNormalized(attackIndex),
            0.01f);
    }

    float GetAttackSourceStartTime(int attackIndex)
    {
        AnimationClip clip = GetAttackClip(attackIndex);
        if (clip == null ||
            !TryGetAttackSourceFrameRange(
                attackIndex,
                out Vector2Int frameRange))
        {
            return 0f;
        }

        return Mathf.Clamp(
            frameRange.x / Mathf.Max(clip.frameRate, 1f),
            0f,
            Mathf.Max(clip.length, 0f));
    }

    float GetAttackSourceDuration(int attackIndex)
    {
        return Mathf.Max(
            GetAttackSourceEndTime(attackIndex) -
            GetAttackSourceStartTime(attackIndex),
            0.01f);
    }

    bool TryGetAttackSourceFrameRange(
        int attackIndex,
        out Vector2Int frameRange)
    {
        frameRange = attackIndex switch
        {
            0 => basicAttackSourceFrameRange,
            2 => skillAttackSourceFrameRange,
            BasicAttackFollowUpIndex =>
                basicAttackFollowUpSourceFrameRange,
            _ => new Vector2Int(-1, -1),
        };
        AnimationClip clip = GetAttackClip(attackIndex);
        if (clip == null ||
            frameRange.x < 0 ||
            frameRange.y <= frameRange.x)
        {
            return false;
        }

        int maximumFrame = Mathf.Max(
            1,
            Mathf.RoundToInt(
                clip.length * Mathf.Max(clip.frameRate, 1f)));
        frameRange.x = Mathf.Clamp(
            frameRange.x,
            0,
            maximumFrame - 1);
        frameRange.y = Mathf.Clamp(
            frameRange.y,
            frameRange.x + 1,
            maximumFrame);
        return true;
    }

    static Vector2Int NormalizeSourceFrameRange(Vector2Int frameRange)
    {
        if (frameRange.x < 0 || frameRange.y <= frameRange.x)
            return new Vector2Int(-1, -1);

        return new Vector2Int(
            Mathf.Max(0, frameRange.x),
            Mathf.Max(frameRange.x + 1, frameRange.y));
    }

    int GetRuntimeAttackClipCount() =>
        AttackClipCount +
        (HasValidBasicAttackFollowUpClip ? 1 : 0);

    static bool IsBasicAttackIndex(int attackIndex)
    {
        return attackIndex == 0 ||
               attackIndex == BasicAttackFollowUpIndex;
    }

    AnimationClip GetAttackClip(int attackIndex)
    {
        if (attackIndex == BasicAttackFollowUpIndex)
            return basicAttackFollowUpClip;

        if (attackClips == null ||
            attackIndex < 0 ||
            attackIndex >= attackClips.Length)
        {
            return null;
        }

        return attackClips[attackIndex];
    }

    float GetAttackPlaybackDuration(int attackIndex)
    {
        float baseDuration = attackIndex == 1
            ? Mathf.Max(0.1f, combo5PlaybackDuration)
            : GetAttackSourceDuration(attackIndex);
        float clipSpeedMultiplier = attackIndex == 0
            ? PrimaryAttackPlaybackSpeedMultiplier
            : 1f;
        return Mathf.Max(
            baseDuration /
            (actionSpeedMultiplier * clipSpeedMultiplier),
            0.01f);
    }

    float GetRoarSourceEndTime()
    {
        if (roarClip == null)
            return 0.01f;

        float sampleRate = Mathf.Max(roarClip.frameRate, 1f);
        float requestedEndTime =
            Mathf.Max(1, roarPlaybackEndFrame) / sampleRate;
        return Mathf.Clamp(
            requestedEndTime,
            0.01f,
            Mathf.Max(roarClip.length, 0.01f));
    }

    float GetRoarPlaybackDuration()
    {
        return Mathf.Max(
            GetRoarBasePlaybackDuration() / actionSpeedMultiplier,
            0.01f);
    }

    float GetRoarBasePlaybackDuration()
    {
        float baseDuration =
            Mathf.Max(roarPlaybackDuration, 0.1f);
        float earlyFraction = GetRoarEarlySourceFraction();
        float earlySpeed =
            Mathf.Max(roarEarlySpeedMultiplier, 1f);
        return Mathf.Max(
            baseDuration *
            (earlyFraction / earlySpeed +
             (1f - earlyFraction)),
            0.1f);
    }

    float GetRoarSourceTime(float playbackTime)
    {
        return
            GetRoarSourceNormalizedTime(playbackTime) *
            GetRoarSourceEndTime();
    }

    float GetActiveRoarNormalizedTime()
    {
        if (!roarPlaying)
            return 0f;

        return roarUsesDefaultSourceTiming
            ? GetRoarSourceNormalizedTime(roarElapsed)
            : Mathf.Clamp01(
                roarElapsed /
                Mathf.Max(activeRoarDuration, 0.01f));
    }

    float GetRoarSourceNormalizedTime(float playbackTime)
    {
        float baseDuration =
            Mathf.Max(roarPlaybackDuration, 0.1f);
        float earlyFraction = GetRoarEarlySourceFraction();
        float earlyPlaybackDuration =
            baseDuration *
            earlyFraction /
            Mathf.Max(roarEarlySpeedMultiplier, 1f);
        float lateFraction = 1f - earlyFraction;
        float latePlaybackDuration =
            baseDuration * lateFraction;
        float clampedPlaybackTime =
            Mathf.Clamp(
                playbackTime * actionSpeedMultiplier,
                0f,
                GetRoarBasePlaybackDuration());

        if (earlyFraction > 0f &&
            clampedPlaybackTime <= earlyPlaybackDuration)
        {
            return Mathf.Clamp01(
                clampedPlaybackTime /
                Mathf.Max(earlyPlaybackDuration, 0.0001f) *
                earlyFraction);
        }

        if (lateFraction <= 0f)
            return 1f;

        float lateProgress =
            (clampedPlaybackTime - earlyPlaybackDuration) /
            Mathf.Max(latePlaybackDuration, 0.0001f);
        return Mathf.Clamp01(
            earlyFraction +
            Mathf.Clamp01(lateProgress) * lateFraction);
    }

    float GetRoarEarlySourceFraction()
    {
        int endFrame = Mathf.Max(1, roarPlaybackEndFrame);
        int acceleratedEndFrame =
            Mathf.Clamp(
                roarAcceleratedEndFrame,
                0,
                endFrame);
        return acceleratedEndFrame / (float)endFrame;
    }

    struct AttackRootMotionState
    {
        public Vector3 PreviousLocalPosition;
        public Vector3 PendingLocalDelta;
        public int HasPrevious;
        public int CaptureEnabled;
        public int SampleSequence;
    }

    struct InPlaceRootJob : IAnimationJob
    {
        public TransformStreamHandle Root;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public NativeArray<AttackRootMotionState> RootMotionState;

        public void ProcessAnimation(AnimationStream stream)
        {
            if (!Root.IsValid(stream))
                return;

            Vector3 sampledLocalPosition =
                Root.GetLocalPosition(stream);
            if (RootMotionState.IsCreated)
            {
                AttackRootMotionState state =
                    RootMotionState[0];
                if (state.CaptureEnabled != 0)
                {
                    if (state.HasPrevious != 0)
                    {
                        Vector3 delta =
                            sampledLocalPosition -
                            state.PreviousLocalPosition;
                        // All three attacks author height on the pelvis. Root
                        // Y is import noise and would distort grounded motion.
                        delta.y = 0f;
                        if (IsSafeDelta(delta))
                            state.PendingLocalDelta += delta;
                    }

                    state.PreviousLocalPosition =
                        sampledLocalPosition;
                    state.HasPrevious = 1;
                    state.SampleSequence++;
                    RootMotionState[0] = state;
                }
            }

            Root.SetLocalPosition(stream, LocalPosition);
            Root.SetLocalRotation(stream, LocalRotation);
        }

        public void ProcessRootMotion(AnimationStream stream)
        {
        }

        static bool IsSafeDelta(Vector3 delta)
        {
            return
                !float.IsNaN(delta.x) &&
                !float.IsInfinity(delta.x) &&
                !float.IsNaN(delta.z) &&
                !float.IsInfinity(delta.z) &&
                delta.sqrMagnitude <= 4f;
        }
    }

    struct LowerBodyOrientationWarpJob : IAnimationJob
    {
        public TransformStreamHandle Pelvis;
        public TransformStreamHandle IkFootRoot;
        public TransformStreamHandle SpineRoot;
        public float AppliedAngle;

        public void ProcessAnimation(AnimationStream stream)
        {
            if (Mathf.Abs(AppliedAngle) <= 0.001f ||
                !Pelvis.IsValid(stream) ||
                !SpineRoot.IsValid(stream))
            {
                return;
            }

            Quaternion preservedSpineRotation =
                SpineRoot.GetRotation(stream);
            Quaternion lowerBodyRotation =
                Quaternion.AngleAxis(
                    AppliedAngle,
                    Vector3.up);
            Pelvis.SetRotation(
                stream,
                lowerBodyRotation *
                Pelvis.GetRotation(stream));

            if (IkFootRoot.IsValid(stream))
            {
                IkFootRoot.SetRotation(
                    stream,
                    lowerBodyRotation *
                    IkFootRoot.GetRotation(stream));
            }

            // The pelvis and legs take the travel correction. Restoring the
            // spine root in world space keeps the clip's upper-body pose as
            // the stable base for the next, upper-body-only job.
            SpineRoot.SetRotation(
                stream,
                preservedSpineRotation);
        }

        public void ProcessRootMotion(AnimationStream stream)
        {
        }
    }

    struct UpperBodyAimJob : IAnimationJob
    {
        public TransformStreamHandle Spine01;
        public TransformStreamHandle Spine02;
        public TransformStreamHandle Spine03;
        public TransformStreamHandle Spine04;
        public TransformStreamHandle Spine05;
        public float Spine01Weight;
        public float Spine02Weight;
        public float Spine03Weight;
        public float Spine04Weight;
        public float Spine05Weight;
        public float AppliedYaw;

        public void ProcessAnimation(AnimationStream stream)
        {
            if (Mathf.Abs(AppliedYaw) <= 0.001f)
                return;

            ApplyWorldYaw(
                stream,
                Spine01,
                AppliedYaw * Spine01Weight);
            ApplyWorldYaw(
                stream,
                Spine02,
                AppliedYaw * Spine02Weight);
            ApplyWorldYaw(
                stream,
                Spine03,
                AppliedYaw * Spine03Weight);
            ApplyWorldYaw(
                stream,
                Spine04,
                AppliedYaw * Spine04Weight);
            ApplyWorldYaw(
                stream,
                Spine05,
                AppliedYaw * Spine05Weight);
        }

        public void ProcessRootMotion(AnimationStream stream)
        {
        }

        static void ApplyWorldYaw(
            AnimationStream stream,
            TransformStreamHandle bone,
            float yaw)
        {
            if (!bone.IsValid(stream))
                return;

            bone.SetRotation(
                stream,
                Quaternion.AngleAxis(yaw, Vector3.up) *
                bone.GetRotation(stream));
        }
    }

    struct SwordGripJob : IAnimationJob
    {
        public TransformStreamHandle Index01;
        public TransformStreamHandle Index02;
        public TransformStreamHandle Index03;
        public TransformStreamHandle Middle01;
        public TransformStreamHandle Middle02;
        public TransformStreamHandle Middle03;
        public TransformStreamHandle Ring01;
        public TransformStreamHandle Ring02;
        public TransformStreamHandle Ring03;
        public TransformStreamHandle Pinky01;
        public TransformStreamHandle Pinky02;
        public TransformStreamHandle Pinky03;
        public TransformStreamHandle Thumb01;
        public TransformStreamHandle Thumb02;
        public TransformStreamHandle Thumb03;
        public Quaternion FingerProximalOffset;
        public Quaternion FingerMiddleOffset;
        public Quaternion FingerDistalOffset;
        public Quaternion ThumbProximalOffset;
        public Quaternion ThumbMiddleOffset;
        public Quaternion ThumbDistalOffset;

        public void ProcessAnimation(AnimationStream stream)
        {
            ApplyOffset(
                stream,
                Index01,
                FingerProximalOffset);
            ApplyOffset(
                stream,
                Index02,
                FingerMiddleOffset);
            ApplyOffset(
                stream,
                Index03,
                FingerDistalOffset);
            ApplyOffset(
                stream,
                Middle01,
                FingerProximalOffset);
            ApplyOffset(
                stream,
                Middle02,
                FingerMiddleOffset);
            ApplyOffset(
                stream,
                Middle03,
                FingerDistalOffset);
            ApplyOffset(
                stream,
                Ring01,
                FingerProximalOffset);
            ApplyOffset(
                stream,
                Ring02,
                FingerMiddleOffset);
            ApplyOffset(
                stream,
                Ring03,
                FingerDistalOffset);
            ApplyOffset(
                stream,
                Pinky01,
                FingerProximalOffset);
            ApplyOffset(
                stream,
                Pinky02,
                FingerMiddleOffset);
            ApplyOffset(
                stream,
                Pinky03,
                FingerDistalOffset);
            ApplyOffset(
                stream,
                Thumb01,
                ThumbProximalOffset);
            ApplyOffset(
                stream,
                Thumb02,
                ThumbMiddleOffset);
            ApplyOffset(
                stream,
                Thumb03,
                ThumbDistalOffset);
        }

        public void ProcessRootMotion(AnimationStream stream)
        {
        }

        static void ApplyOffset(
            AnimationStream stream,
            TransformStreamHandle bone,
            Quaternion offset)
        {
            if (!bone.IsValid(stream))
                return;

            bone.SetLocalRotation(
                stream,
                bone.GetLocalRotation(stream) * offset);
        }
    }

    sealed class RuntimeClip
    {
        readonly AnimationClip clip;
        readonly AnimationClipPlayable playable;
        readonly GaitCycle[] cycles;

        public RuntimeClip(
            MannyLocomotionSyncClip entry,
            AnimationClipPlayable clipPlayable)
        {
            clip = entry.Clip;
            playable = clipPlayable;
            cycles = BuildCycles(entry);
        }

        public void Sample(double totalCycle)
        {
            if (cycles.Length == 0)
                return;

            double completedCycles = Math.Floor(totalCycle);
            float phase = Mathf.Repeat(
                (float)(totalCycle - completedCycles),
                1f);
            int cycleIndex = PositiveModulo(
                (long)completedCycles,
                cycles.Length);
            GaitCycle cycle = cycles[cycleIndex];
            float unwrappedTime =
                phase < 0.5f
                    ? Mathf.Lerp(
                        cycle.LeftTime,
                        cycle.RightTime,
                        phase * 2f)
                    : Mathf.Lerp(
                        cycle.RightTime,
                        cycle.NextLeftTime,
                        (phase - 0.5f) * 2f);
            double sampleTime = Mathf.Repeat(
                unwrappedTime,
                Mathf.Max(clip.length, 0.01f));
            playable.SetTime(sampleTime);
        }

        public float GetHalfCycleDuration(double totalCycle)
        {
            if (cycles.Length == 0)
            {
                return Mathf.Max(
                    clip.length * 0.5f,
                    0.01f);
            }

            double completedCycles = Math.Floor(totalCycle);
            float phase = Mathf.Repeat(
                (float)(totalCycle - completedCycles),
                1f);
            int cycleIndex = PositiveModulo(
                (long)completedCycles,
                cycles.Length);
            GaitCycle cycle = cycles[cycleIndex];
            return Mathf.Max(
                phase < 0.5f
                    ? cycle.RightTime - cycle.LeftTime
                    : cycle.NextLeftTime - cycle.RightTime,
                0.01f);
        }

        static GaitCycle[] BuildCycles(
            MannyLocomotionSyncClip entry)
        {
            MannyFootSyncMarker[] markers = entry.Markers
                .OrderBy(marker => marker.Time)
                .ToArray();
            if (markers.Length < 2)
            {
                return new[]
                {
                    new GaitCycle(
                        0f,
                        entry.Clip.length * 0.5f,
                        entry.Clip.length)
                };
            }

            float duration = Mathf.Max(entry.Clip.length, 0.01f);
            List<GaitCycle> gaitCycles = new();
            for (int leftIndex = 0;
                 leftIndex < markers.Length;
                 leftIndex++)
            {
                if (markers[leftIndex].Side != MannyFootSide.Left)
                    continue;

                float leftTime = markers[leftIndex].Time;
                int rightIndex = FindNextMarker(
                    markers,
                    leftIndex,
                    MannyFootSide.Right);
                int nextLeftIndex = FindNextMarker(
                    markers,
                    rightIndex,
                    MannyFootSide.Left);
                if (rightIndex < 0 || nextLeftIndex < 0)
                    continue;

                float rightTime = UnwrapMarkerTime(
                    markers[rightIndex].Time,
                    leftTime,
                    duration);
                float nextLeftTime = UnwrapMarkerTime(
                    markers[nextLeftIndex].Time,
                    rightTime,
                    duration);
                if (rightTime <= leftTime ||
                    nextLeftTime <= rightTime)
                {
                    continue;
                }

                gaitCycles.Add(
                    new GaitCycle(
                        leftTime,
                        rightTime,
                        nextLeftTime));
            }

            if (gaitCycles.Count > 0)
                return gaitCycles.ToArray();

            return new[]
            {
                new GaitCycle(
                    0f,
                    duration * 0.5f,
                    duration)
            };
        }

        static int FindNextMarker(
            MannyFootSyncMarker[] markers,
            int startIndex,
            MannyFootSide side)
        {
            if (startIndex < 0)
                return -1;

            for (int offset = 1;
                 offset <= markers.Length;
                 offset++)
            {
                int index =
                    (startIndex + offset) % markers.Length;
                if (markers[index].Side == side)
                    return index;
            }

            return -1;
        }

        static float UnwrapMarkerTime(
            float markerTime,
            float minimumExclusive,
            float duration)
        {
            float result = markerTime;
            while (result <= minimumExclusive)
                result += duration;
            return result;
        }

        static int PositiveModulo(long value, int modulus)
        {
            long result = value % modulus;
            if (result < 0)
                result += modulus;
            return (int)result;
        }
    }

    readonly struct GaitCycle
    {
        public readonly float LeftTime;
        public readonly float RightTime;
        public readonly float NextLeftTime;

        public GaitCycle(
            float leftTime,
            float rightTime,
            float nextLeftTime)
        {
            LeftTime = leftTime;
            RightTime = rightTime;
            NextLeftTime = nextLeftTime;
        }
    }
}
