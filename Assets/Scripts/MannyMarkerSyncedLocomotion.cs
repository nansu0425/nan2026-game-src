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
    const int DirectionCount = 8;
    const int IdleInputIndex = 0;
    const int WalkInputOffset = 1;
    const int JogInputOffset = WalkInputOffset + DirectionCount;
    const int MixerInputCount = 1 + DirectionCount * 2;
    const float WalkGroundSpeed = 300f;
    const float JogGroundSpeed = 600f;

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

    static readonly string[] SpineBoneNames =
    {
        "spine_01",
        "spine_02",
        "spine_03",
        "spine_04",
        "spine_05"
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

    Animator animator;
    PlayableGraph playableGraph;
    AnimationMixerPlayable mixer;
    AnimationClipPlayable idlePlayable;
    RuntimeClip[] walkRuntimeClips = Array.Empty<RuntimeClip>();
    RuntimeClip[] jogRuntimeClips = Array.Empty<RuntimeClip>();
    float[] currentMixerWeights = Array.Empty<float>();
    float[] targetMixerWeights = Array.Empty<float>();
    Transform pelvis;
    Transform ikFootRoot;
    Transform[] spineBones = Array.Empty<Transform>();
    int anchorDirectionIndex = -1;
    double locomotionCycle;
    float requestedDirection;
    float requestedGroundSpeed;
    float currentVisualBaseAngle;
    float currentOrientationWarpAngle;
    float orientationWarpVelocity;
    float currentLocomotionWeight;
    int directionSectorSwitchCount;
    bool requestedMoving;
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

    public void Configure(MannyLocomotionSyncProfile profile)
    {
        syncProfile = profile;
        CacheBones();

        if (Application.isPlaying && isActiveAndEnabled)
            RebuildGraph();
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
    }

    // Called explicitly by WebGLTestPlayerController before upper-body aim.
    public void ApplyOrientationWarp()
    {
        if (!graphReady ||
            currentLocomotionWeight <= 0.0001f ||
            pelvis == null)
        {
            return;
        }

        float appliedAngle =
            currentOrientationWarpAngle *
            currentLocomotionWeight;
        if (Mathf.Abs(appliedAngle) <= 0.001f)
            return;

        Quaternion preservedSpineRotation =
            spineBones.Length > 0
                ? spineBones[0].rotation
                : Quaternion.identity;
        Quaternion lowerBodyRotation =
            Quaternion.AngleAxis(appliedAngle, Vector3.up);
        pelvis.rotation = lowerBodyRotation * pelvis.rotation;

        if (ikFootRoot != null)
        {
            ikFootRoot.rotation =
                lowerBodyRotation * ikFootRoot.rotation;
        }

        // This is the Generic-rig equivalent of a mesh-space rotation
        // blend: the pelvis/legs take the residual travel yaw while the
        // entire upper-body subtree keeps the pose produced by the clip.
        // WebGLTestPlayerController then applies aim on top of that pose.
        if (spineBones.Length > 0)
        {
            spineBones[0].rotation = preservedSpineRotation;
        }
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

        AnimationPlayableOutput output =
            AnimationPlayableOutput.Create(
                playableGraph,
                "Marker Synced Manny Pose",
                animator);
        output.SetSourcePlayable(mixer);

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
        graphReady = true;
        playableGraph.Play();
    }

    RuntimeClip[] CreateRuntimeClips(
        MannyLocomotionSyncClip[] entries,
        int inputOffset)
    {
        RuntimeClip[] runtimeClips =
            new RuntimeClip[DirectionCount];
        for (int index = 0; index < DirectionCount; index++)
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

    void DestroyGraph()
    {
        graphReady = false;
        if (playableGraph.IsValid())
            playableGraph.Destroy();

        walkRuntimeClips = Array.Empty<RuntimeClip>();
        jogRuntimeClips = Array.Empty<RuntimeClip>();
        currentMixerWeights = Array.Empty<float>();
        targetMixerWeights = Array.Empty<float>();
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
        if (requestedGroundSpeed <= WalkGroundSpeed)
        {
            walkWeight = Mathf.Clamp01(
                requestedGroundSpeed / WalkGroundSpeed);
            jogWeight = 0f;
            idleWeight = 1f - walkWeight;
        }
        else
        {
            jogWeight = Mathf.Clamp01(
                (requestedGroundSpeed - WalkGroundSpeed) /
                (JogGroundSpeed - WalkGroundSpeed));
            walkWeight = 1f - jogWeight;
        }

        targetMixerWeights[IdleInputIndex] = idleWeight;
        targetMixerWeights[
            WalkInputOffset + anchorDirectionIndex] = walkWeight;
        targetMixerWeights[
            JogInputOffset + anchorDirectionIndex] = jogWeight;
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

    float CalculateCurrentCadence()
    {
        if (walkRuntimeClips.Length != DirectionCount ||
            jogRuntimeClips.Length != DirectionCount)
        {
            return 0f;
        }

        float weightedHalfCycleDuration = 0f;
        float locomotionWeight = 0f;
        for (int index = 0; index < DirectionCount; index++)
        {
            float walkWeight =
                currentMixerWeights[WalkInputOffset + index];
            float jogWeight =
                currentMixerWeights[JogInputOffset + index];
            weightedHalfCycleDuration +=
                walkRuntimeClips[index].GetHalfCycleDuration(
                    locomotionCycle) *
                walkWeight;
            weightedHalfCycleDuration +=
                jogRuntimeClips[index].GetHalfCycleDuration(
                    locomotionCycle) *
                jogWeight;
            locomotionWeight += walkWeight + jogWeight;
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
        for (int index = 0; index < DirectionCount; index++)
        {
            float weight =
                currentMixerWeights[WalkInputOffset + index] +
                currentMixerWeights[JogInputOffset + index];
            if (weight <= 0f)
                continue;

            float radians =
                DirectionAngles[index] * Mathf.Deg2Rad;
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
    }

    static float NormalizeAngle(float angle)
    {
        return Mathf.DeltaAngle(0f, angle);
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
