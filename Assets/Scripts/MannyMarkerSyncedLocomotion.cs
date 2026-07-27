using System;
using System.Collections.Generic;
using System.Linq;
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
    const int IdleInputIndex = 0;
    const int WalkInputOffset = 1;
    const int JogInputOffset = WalkInputOffset + WalkDirectionCount;
    const int MixerInputCount =
        1 + WalkDirectionCount + RunDirectionCount;
    const int LocomotionPoseInputIndex = 0;
    const int FullBodyActionInputIndex = 1;
    const int FullBodyMixerInputCount = 2;
    const float WalkGroundSpeed = 300f;
    const float JogGroundSpeed = 600f;
    const float MaximumRunDirectionAngle = 67.5f;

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

    static readonly string[] SpineBoneNames =
    {
        "spine_01",
        "spine_02",
        "spine_03",
        "spine_04",
        "spine_05"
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

    [Header("Directional stability")]
    [SerializeField] float directionSectorHysteresis = 6f;

    [Header("Orientation warping")]
    [SerializeField] float maxOrientationWarpAngle = 30f;
    [SerializeField] float orientationWarpSmoothTime = 0.08f;
    [SerializeField] float orientationWarpMaxSpeed = 720f;

    [Header("Full-body action slot")]
    [SerializeField] AnimationClip[] rollClips =
        Array.Empty<AnimationClip>();
    [SerializeField] float fullBodyActionBlendInDuration = 0.06f;
    [SerializeField] float fullBodyActionBlendOutDuration = 0.1f;

    Animator animator;
    PlayableGraph playableGraph;
    AnimationMixerPlayable mixer;
    AnimationMixerPlayable fullBodyMixer;
    AnimationMixerPlayable rollActionMixer;
    AnimationScriptPlayable lowerBodyWarpPlayable;
    AnimationScriptPlayable upperBodyAimPlayable;
    AnimationScriptPlayable swordGripPlayable;
    AnimationClipPlayable idlePlayable;
    RuntimeClip[] walkRuntimeClips = Array.Empty<RuntimeClip>();
    RuntimeClip[] jogRuntimeClips = Array.Empty<RuntimeClip>();
    AnimationClipPlayable[] rollPlayables =
        Array.Empty<AnimationClipPlayable>();
    float[] currentMixerWeights = Array.Empty<float>();
    float[] targetMixerWeights = Array.Empty<float>();
    Transform pelvis;
    Transform ikFootRoot;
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
    float fullBodyActionWeight;
    float requestedUpperBodyAimYaw;
    float requestedUpperBodyAimWeight;
    float appliedOrientationWarpAngle;
    float appliedUpperBodyAimYaw;
    bool requestedMoving;
    bool rollPlaying;
    bool graphReady;

    public MannyLocomotionSyncProfile SyncProfile => syncProfile;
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
    public bool CanPlayRoll =>
        graphReady && HasValidRollClips && !rollPlaying;
    public bool IsPlayingFullBodyAction => rollPlaying;
    public bool IsRolling => rollPlaying;
    public int CurrentRollDirectionIndex => activeRollDirectionIndex;
    public float CurrentRollDuration =>
        rollPlaying ? activeRollDuration : 0f;
    public float FullBodyActionWeight => fullBodyActionWeight;
    public bool UsesAnimationJobsForBodySeparation =>
        graphReady &&
        lowerBodyWarpPlayable.IsValid() &&
        upperBodyAimPlayable.IsValid();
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
        Configure(profile, rollClips);
    }

    public void Configure(
        MannyLocomotionSyncProfile profile,
        AnimationClip[] directionalRollClips)
    {
        syncProfile = profile;
        rollClips =
            directionalRollClips != null
                ? directionalRollClips.ToArray()
                : Array.Empty<AnimationClip>();
        CacheBones();

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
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

    public void CancelFullBodyAction()
    {
        StopRoll();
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
            FullBodyActionInputIndex);
        SetFullBodyActionWeight(0f);

        AnimationPlayableOutput output =
            AnimationPlayableOutput.Create(
                playableGraph,
                "Manny Locomotion + Full Body Action",
                animator);
        if (TryCreateSwordGripPipeline())
            output.SetSourcePlayable(swordGripPlayable);
        else
            output.SetSourcePlayable(fullBodyMixer);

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
        requestedUpperBodyAimYaw = 0f;
        requestedUpperBodyAimWeight = 0f;
        appliedOrientationWarpAngle = 0f;
        appliedUpperBodyAimYaw = 0f;
        graphReady = true;
        UpdateProceduralBodyJobData();
        playableGraph.Play();
    }

    bool TryCreateProceduralBodyPipeline()
    {
        if (animator == null ||
            pelvis == null ||
            spineBones.Length != SpineBoneNames.Length)
        {
            return false;
        }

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
            Spine04 = animator.BindStreamTransform(spineBones[3]),
            Spine05 = animator.BindStreamTransform(spineBones[4]),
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

    void DestroyGraph()
    {
        graphReady = false;
        if (playableGraph.IsValid())
            playableGraph.Destroy();
        lowerBodyWarpPlayable = default;
        upperBodyAimPlayable = default;
        swordGripPlayable = default;

        walkRuntimeClips = Array.Empty<RuntimeClip>();
        jogRuntimeClips = Array.Empty<RuntimeClip>();
        rollPlayables = Array.Empty<AnimationClipPlayable>();
        currentMixerWeights = Array.Empty<float>();
        targetMixerWeights = Array.Empty<float>();
        activeRollDirectionIndex = -1;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        fullBodyActionWeight = 0f;
        requestedUpperBodyAimYaw = 0f;
        requestedUpperBodyAimWeight = 0f;
        appliedOrientationWarpAngle = 0f;
        appliedUpperBodyAimYaw = 0f;
        rollPlaying = false;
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
        if (!rollPlaying)
        {
            SetFullBodyActionWeight(0f);
            return;
        }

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

        float blendIn = Mathf.Clamp01(
            rollElapsed /
            Mathf.Max(fullBodyActionBlendInDuration, 0.001f));
        float blendOut = Mathf.Clamp01(
            (activeRollDuration - rollElapsed) /
            Mathf.Max(fullBodyActionBlendOutDuration, 0.001f));
        SetFullBodyActionWeight(Mathf.Min(blendIn, blendOut));

        if (rollElapsed >= activeRollDuration)
            StopRoll();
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

    void SetFullBodyActionWeight(float weight)
    {
        fullBodyActionWeight = Mathf.Clamp01(weight);
        if (fullBodyMixer.IsValid())
        {
            fullBodyMixer.SetInputWeight(
                LocomotionPoseInputIndex,
                1f - fullBodyActionWeight);
            fullBodyMixer.SetInputWeight(
                FullBodyActionInputIndex,
                fullBodyActionWeight);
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
        }

        if (locomotionWeight <= 0.0001f)
            return 0f;

        weightedHalfCycleDuration /= locomotionWeight;
        float cadence =
            0.5f /
            Mathf.Max(weightedHalfCycleDuration, 0.01f);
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
        pelvis = transforms.FirstOrDefault(candidate =>
            candidate.name == "pelvis");
        ikFootRoot = transforms.FirstOrDefault(candidate =>
            candidate.name == "ik_foot_root");
        spineBones = SpineBoneNames
            .Select(name =>
                transforms.FirstOrDefault(candidate =>
                    candidate.name == name))
            .Where(candidate => candidate != null)
            .ToArray();
        swordGripBones = SwordGripBoneNames
            .Select(name =>
                transforms.FirstOrDefault(candidate =>
                    candidate.name == name))
            .ToArray();
        hasSwordSocket = transforms.Any(candidate =>
            candidate.name == "RightHandSwordSocket");
    }

    static float NormalizeAngle(float angle)
    {
        return Mathf.DeltaAngle(0f, angle);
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
        public float AppliedYaw;

        public void ProcessAnimation(AnimationStream stream)
        {
            if (Mathf.Abs(AppliedYaw) <= 0.001f)
                return;

            ApplyWorldYaw(
                stream,
                Spine01,
                AppliedYaw * 0.1f);
            ApplyWorldYaw(
                stream,
                Spine02,
                AppliedYaw * 0.15f);
            ApplyWorldYaw(
                stream,
                Spine03,
                AppliedYaw * 0.2f);
            ApplyWorldYaw(
                stream,
                Spine04,
                AppliedYaw * 0.25f);
            ApplyWorldYaw(
                stream,
                Spine05,
                AppliedYaw * 0.3f);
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
