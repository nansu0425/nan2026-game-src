using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class GroundScorchVfxPlayModeValidator
{
    // V9 also verifies that the impact-frame silhouette threshold uses the
    // same polar noise as its scene-color warp instead of leaving a fixed
    // black/white classification boundary.
    const string RequestPath =
        "Library/GroundScorchVfxValidation.request";
    const string ReportPath =
        "Logs/GroundScorchVfxValidation.txt";
    const string ScreenshotPath =
        "Logs/GroundScorchVfx.png";
    const string NoEffectScreenshotPath =
        "Logs/GroundScorchVfxNoEffect.png";
    const string ShockwavePeakScreenshotPath =
        "Logs/GroundScorchRadialShockwavePeak.png";
    const string NoShockwavePeakScreenshotPath =
        "Logs/GroundScorchRadialShockwavePeakNoShockwave.png";
    const string ShockwaveFadeScreenshotPath =
        "Logs/GroundScorchRadialShockwaveFade.png";
    const string NoShockwaveFadeScreenshotPath =
        "Logs/GroundScorchRadialShockwaveFadeNoShockwave.png";
    const string ImpactFrameScreenshotPath =
        "Logs/GroundScorchImpactFrame.png";
    const string ImpactFrameEarlyScreenshotPath =
        "Logs/GroundScorchImpactFrameEarly.png";
    const string ImpactFrameNoSilhouetteJitterScreenshotPath =
        "Logs/GroundScorchImpactFrameNoSilhouetteJitter.png";
    const string ImpactFrameLateScreenshotPath =
        "Logs/GroundScorchImpactFrameLate.png";
    const string NoImpactFrameScreenshotPath =
        "Logs/GroundScorchImpactFrameNoOverlay.png";
    const string ImpactDistortionScreenshotPath =
        "Logs/GroundScorchImpactDistortion.png";
    const string NoImpactDistortionScreenshotPath =
        "Logs/GroundScorchImpactDistortionNoEffect.png";
    const string ImpactFrameShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkImpactFrame";
    const string ImpactFrameShaderName =
        "NAN2026/VFX/Dark Impact Frame";
    const string ImpactDistortionShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkImpactShockwaveDistortion";
    const string ImpactDistortionShaderName =
        "NAN2026/VFX/Dark Impact Shockwave Distortion";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const int InitializationFrames = 30;
    const float StartTimeoutSeconds = 2f;
    const float ImpactTimeoutPadding = 0.25f;
    const float EndTimeoutSeconds = 6f;
    const float LifetimeTimeoutSeconds = 5f;
    const float ImpactFrameCenterTolerance = 0.005f;
    const float ImpactFrameAspectTolerance = 0.005f;

    enum Stage
    {
        Initialize,
        WaitStart,
        WaitImpact,
        Observe,
        WaitLifetime
    }

    static Stage stage;
    static int stageStartedFrame;
    static float stageStartedRealtime;
    static int lastObservedFrame;
    static GameObject player;
    static WebGLTestPlayerController playerController;
    static MannyMarkerSyncedLocomotion animationGraph;
    static DarkKnightGroundScorchVfx scorchVfx;
    static int initialSpawnCount;
    static int expectedSpawnCount;
    static int initialShockwaveSpawnCount;
    static int expectedShockwaveSpawnCount;
    static int initialImpactScreenPulseCount;
    static int expectedImpactScreenPulseCount;
    static int initialImpactFramePulseCount;
    static int expectedImpactFramePulseCount;
    static int initialImpactDistortionPulseCount;
    static int expectedImpactDistortionPulseCount;
    static float spawnedAt;
    static float spawnedAtUnscaled;
    static float lastPreImpactElapsed;
    static Vector3 castForward;
    static Vector3 fixedEffectPosition;
    static Quaternion fixedEffectRotation;
    static Quaternion fixedShockwaveRotation;
    static Transform shockwaveTransform;
    static Mesh shockwaveMesh;
    static MeshRenderer shockwaveMeshRenderer;
    static Renderer[] shockwaveRenderers;
    static Transform shockwavePoolRoot;
    static int shockwavePoolChildCount;
    static float measuredLength;
    static float measuredWidth;
    static float measuredLateralOffset;
    static float measuredAnchorOffset;
    static float measuredShockwaveAnchorOffset;
    static float measuredShockwaveMaximumRadius;
    static float measuredShockwaveHeight;
    static float previousShockwaveRadius;
    static float minimumShockwaveRadius;
    static float maximumShockwaveRadius;
    static int shockwaveVertexCount;
    static int shockwaveTriangleCount;
    static bool sawPreImpactSilence;
    static bool screenshotCaptured;
    static int changedPixelCount;
    static bool hasShockwaveRadiusSample;
    static bool sawShockwaveGrowth;
    static bool sawShockwaveMaximumRadius;
    static bool sawShockwaveReturnToPool;
    static bool shockwavePeakCaptured;
    static bool shockwaveFadeCaptured;
    static int shockwavePeakChangedPixelCount;
    static int shockwaveFadeChangedPixelCount;
    static long shockwavePeakDifferenceEnergy;
    static long shockwaveFadeDifferenceEnergy;
    static float shockwaveInitialOpacity;
    static float shockwavePeakOpacity;
    static float shockwaveFadeOpacity;
    static Canvas impactFlashCanvas;
    static Image impactFlashImage;
    static Volume impactBloomVolume;
    static VolumeProfile impactVolumeProfile;
    static Volume sceneGlobalVolume;
    static VolumeProfile sceneGlobalVolumeProfile;
    static string sceneGlobalVolumeProfileSnapshot;
    static float sceneGlobalVolumeWeight;
    static float sceneGlobalVolumePriority;
    static bool sceneGlobalVolumeEnabled;
    static bool sceneGlobalVolumeIsGlobal;
    static float sceneGlobalBloomIntensity;
    static bool sceneGlobalProfileWasDirty;
    static float maximumScreenFlashOpacity;
    static float maximumBloomPulseWeight;
    static float previousScreenFlashOpacity;
    static float previousBloomPulseWeight;
    static bool hasImpactScreenPulseSample;
    static bool sawImpactScreenPulseActive;
    static bool sawScreenFlashFade;
    static bool sawBloomPulseFade;
    static bool sawImpactScreenPulseReturnToIdle;
    static bool impactScreenPulseWebGlSafe;
    static Renderer impactFrameRenderer;
    static Material impactFrameMaterial;
    static Texture2D impactFrameNoiseTexture;
    static Texture2D impactFrameCoreTexture;
    static Camera impactFrameCamera;
    static int impactFrameRendererInstanceId;
    static int impactFrameMaterialInstanceId;
    static float previousImpactFrameProgress;
    static float previousImpactFrameOpacity;
    static float maximumImpactFrameProgress;
    static float maximumImpactFrameOpacity;
    static Vector2 impactFrameViewportCenter;
    static Vector2 expectedImpactFrameViewportCenter;
    static float impactFrameViewportCenterError;
    static float maximumImpactFrameMaterialCenterError;
    static float impactFrameAspect;
    static float expectedImpactFrameAspect;
    static float impactFrameAspectError;
    static float maximumImpactFrameMaterialAspectError;
    static bool impactFrameWorldPositionCenterValidated;
    static bool impactFrameAspectValidated;
    static bool impactFrameSwordContactValidated;
    static bool impactFrameShaderUsesDynamicCenter;
    static bool impactFrameShaderUsesAspect;
    static bool hasImpactFrameSample;
    static bool sawImpactFrameActive;
    static bool sawImpactFrameProgress;
    static bool sawImpactFrameFade;
    static bool sawImpactFrameReturnToPool;
    static bool impactFrameShaderWebGlSafe;
    static bool impactFrameScreenshotCaptured;
    static bool impactFramePhaseScreenshotsCaptured;
    static int impactFrameChangedPixelCount;
    static float impactFrameChangedPixelRatio;
    static float impactFrameDifferenceRange;
    static float impactFrameDifferenceStandardDeviation;
    static float impactFrameNeighbourDifference;
    static int impactFrameSilhouetteJitterChangedPixelCount;
    static long impactFrameSilhouetteJitterDifferenceEnergy;
    static int impactDistortionRenderedFrameCountAtSpawn;
    static int impactDistortionChangedPixelCount;
    static long impactDistortionDifferenceEnergy;
    static float maximumImpactDistortionProgress;
    static float maximumImpactDistortionCenterError;
    static bool sawImpactDistortionDelay;
    static bool sawImpactDistortionActive;
    static bool sawImpactDistortionProgress;
    static bool sawImpactDistortionReturnToIdle;
    static bool impactDistortionScreenshotCaptured;
    static bool worldFixedProbePending;
    static bool worldFixedProbePassed;
    static Vector3 playerPositionBeforeWorldFixedProbe;
    static float previousCaptureDeltaTime;
    static bool captureDeltaTimeOverridden;

    static GroundScorchVfxPlayModeValidator()
    {
        EditorApplication.playModeStateChanged -=
            OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged +=
            OnPlayModeStateChanged;
        EditorApplication.delayCall += TryStart;
    }

    [InitializeOnLoadMethod]
    static void ResumePendingValidation()
    {
        if (!File.Exists(RequestPath))
            return;

        EditorApplication.delayCall -= TryStart;
        EditorApplication.delayCall += TryStart;
    }

    [MenuItem("Tools/NAN2026/Validate E Ground Scorch VFX")]
    public static void RequestValidation()
    {
        Directory.CreateDirectory("Library");
        File.WriteAllText(RequestPath, "run");
        TryStart();
    }

    static void TryStart()
    {
        if (!File.Exists(RequestPath))
            return;

        if (EditorApplication.isCompiling ||
            EditorApplication.isUpdating)
        {
            EditorApplication.delayCall -= TryStart;
            EditorApplication.delayCall += TryStart;
            return;
        }

        if (!EditorApplication.isPlaying)
        {
            if (SceneManager.GetActiveScene().path != ScenePath)
            {
                EditorSceneManager.OpenScene(
                    ScenePath,
                    OpenSceneMode.Single);
            }

            EditorApplication.isPlaying = true;
            return;
        }

        ResetState();
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void OnPlayModeStateChanged(
        PlayModeStateChange stateChange)
    {
        if (!File.Exists(RequestPath))
            return;

        if (stateChange == PlayModeStateChange.EnteredPlayMode)
            TryStart();
    }

    static void ResetState()
    {
        stage = Stage.Initialize;
        stageStartedFrame = Time.frameCount;
        stageStartedRealtime = Time.realtimeSinceStartup;
        lastObservedFrame = -1;
        player = null;
        playerController = null;
        animationGraph = null;
        scorchVfx = null;
        initialSpawnCount = 0;
        expectedSpawnCount = 0;
        initialShockwaveSpawnCount = 0;
        expectedShockwaveSpawnCount = 0;
        initialImpactScreenPulseCount = 0;
        expectedImpactScreenPulseCount = 0;
        initialImpactFramePulseCount = 0;
        expectedImpactFramePulseCount = 0;
        initialImpactDistortionPulseCount = 0;
        expectedImpactDistortionPulseCount = 0;
        spawnedAt = 0f;
        spawnedAtUnscaled = 0f;
        lastPreImpactElapsed = -1f;
        castForward = Vector3.zero;
        fixedEffectPosition = Vector3.zero;
        fixedEffectRotation = Quaternion.identity;
        fixedShockwaveRotation = Quaternion.identity;
        shockwaveTransform = null;
        shockwaveMesh = null;
        shockwaveMeshRenderer = null;
        shockwaveRenderers = null;
        shockwavePoolRoot = null;
        shockwavePoolChildCount = 0;
        measuredLength = 0f;
        measuredWidth = 0f;
        measuredLateralOffset = 0f;
        measuredAnchorOffset = 0f;
        measuredShockwaveAnchorOffset = 0f;
        measuredShockwaveMaximumRadius = 0f;
        measuredShockwaveHeight = 0f;
        previousShockwaveRadius = 0f;
        minimumShockwaveRadius = float.PositiveInfinity;
        maximumShockwaveRadius = 0f;
        shockwaveVertexCount = 0;
        shockwaveTriangleCount = 0;
        sawPreImpactSilence = false;
        screenshotCaptured = false;
        changedPixelCount = 0;
        hasShockwaveRadiusSample = false;
        sawShockwaveGrowth = false;
        sawShockwaveMaximumRadius = false;
        sawShockwaveReturnToPool = false;
        shockwavePeakCaptured = false;
        shockwaveFadeCaptured = false;
        shockwavePeakChangedPixelCount = 0;
        shockwaveFadeChangedPixelCount = 0;
        shockwavePeakDifferenceEnergy = 0;
        shockwaveFadeDifferenceEnergy = 0;
        shockwaveInitialOpacity = 0f;
        shockwavePeakOpacity = 0f;
        shockwaveFadeOpacity = 0f;
        impactFlashCanvas = null;
        impactFlashImage = null;
        impactBloomVolume = null;
        impactVolumeProfile = null;
        sceneGlobalVolume = null;
        sceneGlobalVolumeProfile = null;
        sceneGlobalVolumeProfileSnapshot = null;
        sceneGlobalVolumeWeight = 0f;
        sceneGlobalVolumePriority = 0f;
        sceneGlobalVolumeEnabled = false;
        sceneGlobalVolumeIsGlobal = false;
        sceneGlobalBloomIntensity = 0f;
        sceneGlobalProfileWasDirty = false;
        maximumScreenFlashOpacity = 0f;
        maximumBloomPulseWeight = 0f;
        previousScreenFlashOpacity = 0f;
        previousBloomPulseWeight = 0f;
        hasImpactScreenPulseSample = false;
        sawImpactScreenPulseActive = false;
        sawScreenFlashFade = false;
        sawBloomPulseFade = false;
        sawImpactScreenPulseReturnToIdle = false;
        impactScreenPulseWebGlSafe = false;
        impactFrameRenderer = null;
        impactFrameMaterial = null;
        impactFrameNoiseTexture = null;
        impactFrameCoreTexture = null;
        impactFrameCamera = null;
        impactFrameRendererInstanceId = 0;
        impactFrameMaterialInstanceId = 0;
        previousImpactFrameProgress = 0f;
        previousImpactFrameOpacity = 0f;
        maximumImpactFrameProgress = 0f;
        maximumImpactFrameOpacity = 0f;
        impactFrameViewportCenter = Vector2.zero;
        expectedImpactFrameViewportCenter = Vector2.zero;
        impactFrameViewportCenterError = float.PositiveInfinity;
        maximumImpactFrameMaterialCenterError = 0f;
        impactFrameAspect = 0f;
        expectedImpactFrameAspect = 0f;
        impactFrameAspectError = float.PositiveInfinity;
        maximumImpactFrameMaterialAspectError = 0f;
        impactFrameWorldPositionCenterValidated = false;
        impactFrameAspectValidated = false;
        impactFrameSwordContactValidated = false;
        impactFrameShaderUsesDynamicCenter = false;
        impactFrameShaderUsesAspect = false;
        hasImpactFrameSample = false;
        sawImpactFrameActive = false;
        sawImpactFrameProgress = false;
        sawImpactFrameFade = false;
        sawImpactFrameReturnToPool = false;
        impactFrameShaderWebGlSafe = false;
        impactFrameScreenshotCaptured = false;
        impactFramePhaseScreenshotsCaptured = false;
        impactFrameChangedPixelCount = 0;
        impactFrameChangedPixelRatio = 0f;
        impactFrameDifferenceRange = 0f;
        impactFrameDifferenceStandardDeviation = 0f;
        impactFrameNeighbourDifference = 0f;
        impactFrameSilhouetteJitterChangedPixelCount = 0;
        impactFrameSilhouetteJitterDifferenceEnergy = 0;
        impactDistortionRenderedFrameCountAtSpawn = 0;
        impactDistortionChangedPixelCount = 0;
        impactDistortionDifferenceEnergy = 0;
        maximumImpactDistortionProgress = 0f;
        maximumImpactDistortionCenterError = 0f;
        sawImpactDistortionDelay = false;
        sawImpactDistortionActive = false;
        sawImpactDistortionProgress = false;
        sawImpactDistortionReturnToIdle = false;
        impactDistortionScreenshotCaptured = false;
        worldFixedProbePending = false;
        worldFixedProbePassed = false;
        playerPositionBeforeWorldFixedProbe = Vector3.zero;
        previousCaptureDeltaTime = 0f;
        captureDeltaTimeOverridden = false;
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying ||
            Time.frameCount == lastObservedFrame)
        {
            return;
        }

        lastObservedFrame = Time.frameCount;
        try
        {
            switch (stage)
            {
                case Stage.Initialize:
                    Initialize();
                    break;
                case Stage.WaitStart:
                    WaitForAttackStart();
                    break;
                case Stage.WaitImpact:
                    WaitForImpact();
                    break;
                case Stage.Observe:
                    ObserveEffect();
                    break;
                case Stage.WaitLifetime:
                    WaitForLifetimeEnd();
                    break;
            }
        }
        catch (Exception exception)
        {
            WriteFailureReport(exception);
            Cleanup();
            FinishValidation(1);
        }
    }

    static void Initialize()
    {
        if (FramesInStage < InitializationFrames)
            return;

        player = GameObject.Find("Basic Character");
        playerController =
            player != null
                ? player.GetComponent<WebGLTestPlayerController>()
                : null;
        animationGraph =
            playerController != null
                ? playerController.MarkerSyncedLocomotion
                : null;
        scorchVfx =
            animationGraph != null
                ? animationGraph
                    .GetComponent<DarkKnightGroundScorchVfx>()
                : null;

        if (player == null ||
            playerController == null ||
            animationGraph == null ||
            scorchVfx == null ||
            !scorchVfx.IsRuntimeReady)
        {
            throw new InvalidOperationException(
                "The player ground-scorch runtime was not initialized.");
        }

        if (scorchVfx.SkillAttackIndex != 2 ||
            scorchVfx.ImpactFrame != 26 ||
            Mathf.Abs(scorchVfx.ForwardLength - 15f) > 0.001f ||
            scorchVfx.GroundLayerMask != 1 << 6 ||
            !scorchVfx.CentersImpactOnForwardAxis ||
            scorchVfx.ActiveScorchCount != 0 ||
            scorchVfx.ActiveShockwaveCount != 0 ||
            !scorchVfx.HasVefectsRadialAssets ||
            scorchVfx.ShockwaveRadius <= 0f ||
            scorchVfx.ShockwaveMaximumRadius <=
                scorchVfx.ShockwaveRadius ||
            scorchVfx.ShockwaveGrowthDuration <= 0f ||
            scorchVfx.ShockwaveHoldDuration < 0f ||
            scorchVfx.ShockwaveFadeDuration <= 0f ||
            scorchVfx.ScreenFlashPeakOpacity <= 0f ||
            scorchVfx.ScreenFlashPeakOpacity > 1f ||
            scorchVfx.BloomPulseIntensity <= 0f ||
            scorchVfx.ScreenFlashAttackDuration < 0f ||
            scorchVfx.ScreenFlashHoldDuration < 0f ||
            scorchVfx.ScreenFlashFadeDuration <= 0f ||
            scorchVfx.BloomPulseHoldDuration < 0f ||
            scorchVfx.BloomPulseFadeDuration <= 0f ||
            scorchVfx.IsImpactScreenPulseActive ||
            scorchVfx.CurrentScreenFlashOpacity > 0.001f ||
            scorchVfx.CurrentBloomPulseWeight > 0.001f ||
            scorchVfx.ImpactFrameDuration <= 0f ||
            scorchVfx.IsImpactFrameActive ||
            scorchVfx.CurrentImpactFrameProgress > 0.001f ||
            scorchVfx.CurrentImpactFrameOpacity > 0.001f ||
            !scorchVfx.HasVefectsImpactDistortionAssets ||
            !scorchVfx.IsImpactDistortionRendererFeatureAvailable ||
            scorchVfx.IsImpactDistortionPending ||
            scorchVfx.IsImpactDistortionActive ||
            scorchVfx.CurrentImpactDistortionProgress > 0.001f ||
            scorchVfx.CurrentImpactDistortionOpacity > 0.001f ||
            DarkKnightImpactDistortionRuntime.HasActivePulse)
        {
            throw new InvalidOperationException(
                "The E-skill scorch, radial shockwave, or impact " +
                "configuration is invalid.");
        }

        Shader shader = Resources.Load<Shader>(
            "VFX/GroundImpact/Dark/DarkGroundScorch");
        Texture2D mask = Resources.Load<Texture2D>(
            "VFX/GroundImpact/Dark/Textures/T_GroundImpact_Mask");
        Texture2D noise = Resources.Load<Texture2D>(
            "VFX/GroundImpact/Dark/Textures/T_GroundImpact_Noise");
        Shader impactFrameShader = Resources.Load<Shader>(
            ImpactFrameShaderResourcePath);
        Shader impactDistortionShader = Resources.Load<Shader>(
            ImpactDistortionShaderResourcePath);
        if (shader == null ||
            mask == null ||
            noise == null ||
            shader.name != "NAN2026/VFX/Dark Ground Scorch" ||
            impactFrameShader == null ||
            impactFrameShader.name != ImpactFrameShaderName ||
            impactDistortionShader == null ||
            impactDistortionShader.name !=
                ImpactDistortionShaderName ||
            !impactDistortionShader.isSupported)
        {
            throw new InvalidOperationException(
                "The packed scorch, impact-frame, or distortion shader " +
                "resources are unavailable.");
        }

        impactFrameRenderer = scorchVfx.ImpactFrameRenderer;
        impactFrameMaterial = scorchVfx.ImpactFrameMaterial;
        impactFrameNoiseTexture =
            scorchVfx.ImpactFrameNoiseTexture;
        impactFrameCoreTexture =
            scorchVfx.ImpactFrameCoreTexture;
        if (impactFrameRenderer == null ||
            impactFrameMaterial == null ||
            impactFrameNoiseTexture == null ||
            impactFrameCoreTexture == null ||
            impactFrameRenderer.enabled)
        {
            throw new InvalidOperationException(
                "The pooled impact-frame renderer was not " +
                "prepared and silent before the E impact.");
        }
        impactFrameRendererInstanceId =
            impactFrameRenderer.GetInstanceID();
        impactFrameMaterialInstanceId =
            impactFrameMaterial.GetInstanceID();

        initialSpawnCount = scorchVfx.SpawnCount;
        expectedSpawnCount = initialSpawnCount + 1;
        initialShockwaveSpawnCount =
            scorchVfx.ShockwaveSpawnCount;
        expectedShockwaveSpawnCount =
            initialShockwaveSpawnCount + 1;
        initialImpactScreenPulseCount =
            scorchVfx.ImpactScreenPulseCount;
        expectedImpactScreenPulseCount =
            initialImpactScreenPulseCount + 1;
        initialImpactFramePulseCount =
            scorchVfx.ImpactFramePulseCount;
        expectedImpactFramePulseCount =
            initialImpactFramePulseCount + 1;
        initialImpactDistortionPulseCount =
            scorchVfx.ImpactDistortionPulseCount;
        expectedImpactDistortionPulseCount =
            initialImpactDistortionPulseCount + 1;
        CaptureSceneGlobalVolumeBaseline();
        previousCaptureDeltaTime = Time.captureDeltaTime;
        Time.captureDeltaTime = 1f / 60f;
        captureDeltaTimeOverridden = true;
        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorRunningOverride(false);
        playerController.SetEditorAimDirectionOverride(
            new Vector3(0.6f, 0f, 0.8f).normalized);
        playerController.RequestEditorAttack(2);
        SetStage(Stage.WaitStart);
    }

    static void WaitForAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            if (SecondsInStage > StartTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "The E JumpAttack2 action did not start.");
            }

            return;
        }

        if (!animationGraph.IsAttacking ||
            animationGraph.CurrentAttackIndex != 2 ||
            playerController.CurrentAttackIndex != 2)
        {
            throw new InvalidOperationException(
                "The E action started with the wrong attack index.");
        }

        castForward = player.transform.forward;
        castForward.y = 0f;
        castForward.Normalize();
        SetStage(Stage.WaitImpact);
    }

    static void WaitForImpact()
    {
        float elapsed =
            animationGraph.AttackNormalizedTime *
            animationGraph.CurrentAttackDuration;
        int scorchSpawnCount = scorchVfx.SpawnCount;
        int shockwaveSpawnCount =
            scorchVfx.ShockwaveSpawnCount;
        int impactScreenPulseCount =
            scorchVfx.ImpactScreenPulseCount;
        int impactFramePulseCount =
            scorchVfx.ImpactFramePulseCount;
        int impactDistortionPulseCount =
            scorchVfx.ImpactDistortionPulseCount;
        if (elapsed + 0.03f < scorchVfx.ImpactTime)
        {
            sawPreImpactSilence = true;
            if (scorchSpawnCount != initialSpawnCount ||
                shockwaveSpawnCount != initialShockwaveSpawnCount ||
                impactScreenPulseCount !=
                    initialImpactScreenPulseCount ||
                impactFramePulseCount !=
                    initialImpactFramePulseCount ||
                impactDistortionPulseCount !=
                    initialImpactDistortionPulseCount ||
                scorchVfx.IsImpactScreenPulseActive ||
                scorchVfx.IsImpactFrameActive ||
                scorchVfx.IsImpactDistortionPending ||
                scorchVfx.IsImpactDistortionActive ||
                scorchVfx.CurrentScreenFlashOpacity > 0.001f ||
                scorchVfx.CurrentBloomPulseWeight > 0.001f ||
                scorchVfx.CurrentImpactFrameProgress > 0.001f ||
                scorchVfx.CurrentImpactFrameOpacity > 0.001f)
            {
                throw new InvalidOperationException(
                    "A ground-impact effect spawned before frame 26.");
            }
        }

        bool scorchSpawned =
            scorchSpawnCount == expectedSpawnCount;
        bool shockwaveSpawned =
            shockwaveSpawnCount ==
            expectedShockwaveSpawnCount;
        bool impactScreenPulseSpawned =
            impactScreenPulseCount ==
            expectedImpactScreenPulseCount;
        bool impactFramePulseSpawned =
            impactFramePulseCount ==
            expectedImpactFramePulseCount;
        bool impactDistortionPulseSpawned =
            impactDistortionPulseCount ==
            expectedImpactDistortionPulseCount;
        if (scorchSpawned != shockwaveSpawned ||
            scorchSpawned != impactScreenPulseSpawned ||
            scorchSpawned != impactFramePulseSpawned ||
            scorchSpawned != impactDistortionPulseSpawned)
        {
            throw new InvalidOperationException(
                "The scorch, radial shockwave, screen pulse, and " +
                "impact frame did not spawn during the same " +
                "rendered frame.");
        }

        if (scorchSpawned)
        {
            if (lastPreImpactElapsed < 0f ||
                lastPreImpactElapsed >= scorchVfx.ImpactTime ||
                elapsed + 0.0001f < scorchVfx.ImpactTime)
            {
                throw new InvalidOperationException(
                    "The ground impact did not cross animation " +
                    "frame 26 when it spawned.");
            }

            ValidateSpawn();
            ValidateImpactScreenPulseSpawn();
            ValidateImpactFrameSpawn();
            ValidateImpactDistortionSpawn();
            spawnedAt = Time.time;
            spawnedAtUnscaled = Time.unscaledTime;
            fixedEffectPosition =
                scorchVfx.LastSpawnTransform.position;
            fixedEffectRotation =
                scorchVfx.LastSpawnTransform.rotation;
            fixedShockwaveRotation =
                shockwaveTransform.rotation;
            StartWorldFixedProbe();
            SetStage(Stage.Observe);
            return;
        }

        if (scorchSpawnCount != initialSpawnCount ||
            shockwaveSpawnCount != initialShockwaveSpawnCount ||
            impactScreenPulseCount != initialImpactScreenPulseCount ||
            impactFramePulseCount != initialImpactFramePulseCount ||
            impactDistortionPulseCount !=
                initialImpactDistortionPulseCount)
        {
            throw new InvalidOperationException(
                "The E action spawned duplicate or mismatched " +
                "ground-impact effects.");
        }

        lastPreImpactElapsed = elapsed;
        if (elapsed >
            scorchVfx.ImpactTime + ImpactTimeoutPadding)
        {
            throw new InvalidOperationException(
                "No synchronized ground impact spawned at frame 26.");
        }
    }

    static void ValidateSpawn()
    {
        Transform effect = scorchVfx.LastSpawnTransform;
        Mesh mesh = scorchVfx.LastSpawnMesh;
        if (effect == null ||
            mesh == null ||
            scorchVfx.ActiveScorchCount != 1 ||
            scorchVfx.LastSpawnVertexCount != 189 ||
            scorchVfx.LastSpawnTriangleCount <= 0)
        {
            throw new InvalidOperationException(
                "The projected scorch mesh was not generated.");
        }

        Vector3 effectForward = scorchVfx.LastSpawnForward;
        effectForward.y = 0f;
        effectForward.Normalize();
        if (Vector3.Dot(castForward, effectForward) < 0.995f)
        {
            throw new InvalidOperationException(
                "The ground scorch does not point along the cast direction.");
        }

        Vector3 castRight =
            Vector3.Cross(Vector3.up, castForward).normalized;
        measuredLateralOffset = Mathf.Abs(
            Vector3.Dot(
                effect.position - player.transform.position,
                castRight));
        if (measuredLateralOffset > 0.05f)
        {
            throw new InvalidOperationException(
                "The ground scorch is offset toward the sword hand.");
        }

        if (effect.parent == null ||
            effect.parent.parent != null)
        {
            throw new InvalidOperationException(
                "The scorch must live under a world-space runtime root.");
        }

        MeshRenderer renderer =
            effect.GetComponent<MeshRenderer>();
        Material material =
            renderer != null ? renderer.sharedMaterial : null;
        if (renderer == null ||
            material == null ||
            material.shader == null ||
            material.shader.name !=
                "NAN2026/VFX/Dark Ground Scorch" ||
            material.GetTexture("_PackedMask") == null ||
            material.GetTexture("_NoiseTex") == null)
        {
            throw new InvalidOperationException(
                "The scorch renderer is missing its URP material.");
        }

        Vector3[] vertices = mesh.vertices;
        int[] indices = mesh.triangles;
        HashSet<int> usedVertices = new(indices);
        float minimumForward = float.PositiveInfinity;
        float maximumForward = float.NegativeInfinity;
        float minimumSide = float.PositiveInfinity;
        float maximumSide = float.NegativeInfinity;
        Vector3 right = effect.right;
        foreach (int vertexIndex in usedVertices)
        {
            Vector3 worldVertex =
                effect.TransformPoint(vertices[vertexIndex]);
            Vector3 delta = worldVertex - effect.position;
            float forward =
                Vector3.Dot(delta, scorchVfx.LastSpawnForward);
            float side = Vector3.Dot(delta, right);
            minimumForward = Mathf.Min(minimumForward, forward);
            maximumForward = Mathf.Max(maximumForward, forward);
            minimumSide = Mathf.Min(minimumSide, side);
            maximumSide = Mathf.Max(maximumSide, side);
        }

        measuredLength = maximumForward - minimumForward;
        measuredWidth = maximumSide - minimumSide;
        if (maximumForward < 14.7f ||
            maximumForward > 15.15f ||
            minimumForward < -0.05f ||
            measuredWidth < 7.2f ||
            measuredWidth > 8.5f)
        {
            throw new InvalidOperationException(
                "The scorch footprint is not the configured 15 m fan.");
        }

        ValidateShockwaveSpawn(effect);
    }

    static void ValidateShockwaveSpawn(Transform scorchTransform)
    {
        shockwaveTransform = scorchVfx.LastShockwaveTransform;
        shockwaveMesh = scorchVfx.LastShockwaveMesh;
        if (shockwaveTransform == null ||
            shockwaveMesh == null ||
            shockwaveMesh != scorchVfx.VefectsShockwaveMesh ||
            scorchVfx.ActiveShockwaveCount != 1)
        {
            throw new InvalidOperationException(
                "The radial lightning shockwave was not generated.");
        }

        MeshFilter shockwaveMeshFilter = null;
        MeshFilter[] meshFilters =
            shockwaveTransform.GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter meshFilter in meshFilters)
        {
            if (meshFilter.sharedMesh == shockwaveMesh)
            {
                shockwaveMeshFilter = meshFilter;
                break;
            }
        }

        shockwaveMeshRenderer =
            shockwaveMeshFilter != null
                ? shockwaveMeshFilter.GetComponent<MeshRenderer>()
                : null;
        Material shockwaveMaterial =
            shockwaveMeshRenderer != null
                ? shockwaveMeshRenderer.sharedMaterial
                : null;
        if (shockwaveMeshFilter == null ||
            shockwaveMeshRenderer == null ||
            shockwaveMaterial == null ||
            shockwaveMaterial.shader == null ||
            !shockwaveMaterial.shader.isSupported ||
            !shockwaveMaterial.shader.name.StartsWith(
                "NAN2026/VFX/",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The radial lightning wall is missing its " +
                "WebGL-safe URP mesh material.");
        }

        MeshRenderer scorchRenderer =
            scorchTransform.GetComponent<MeshRenderer>();
        Renderer[] impactRenderers =
            scorchTransform.GetComponentsInChildren<Renderer>(true);
        List<Renderer> radialRenderers = new();
        foreach (Renderer renderer in impactRenderers)
        {
            if (renderer != null && renderer != scorchRenderer)
                radialRenderers.Add(renderer);
        }
        shockwaveRenderers = radialRenderers.ToArray();
        if (shockwaveRenderers.Length < 2)
        {
            throw new InvalidOperationException(
                "The radial impact is missing either its 3D " +
                "shockwave or ground-lightning renderer.");
        }

        shockwaveVertexCount = shockwaveMesh.vertexCount;
        shockwaveTriangleCount = 0;
        for (int subMesh = 0;
             subMesh < shockwaveMesh.subMeshCount;
             subMesh++)
        {
            if (shockwaveMesh.GetTopology(subMesh) !=
                MeshTopology.Triangles)
            {
                throw new InvalidOperationException(
                    "The radial lightning mesh does not use " +
                    "triangle topology.");
            }

            shockwaveTriangleCount +=
                (int)shockwaveMesh.GetIndexCount(subMesh) / 3;
        }

        Vector3 meshSize = shockwaveMesh.bounds.size;
        float largestMeshAxis = Mathf.Max(
            meshSize.x,
            Mathf.Max(meshSize.y, meshSize.z));
        float smallestMeshAxis = Mathf.Min(
            meshSize.x,
            Mathf.Min(meshSize.y, meshSize.z));
        if (shockwaveVertexCount < 8 ||
            shockwaveTriangleCount <= 0 ||
            largestMeshAxis <= 0.001f ||
            smallestMeshAxis <= 0.001f ||
            smallestMeshAxis / largestMeshAxis < 0.002f)
        {
            throw new InvalidOperationException(
                "The radial lightning wall is not a volumetric " +
                "three-axis mesh.");
        }

        Vector3 anchorNormal = scorchVfx.LastImpactAnchorNormal;
        if (anchorNormal.sqrMagnitude < 0.5f)
        {
            throw new InvalidOperationException(
                "The shared ground-impact anchor has no valid normal.");
        }
        anchorNormal.Normalize();
        Vector3 anchorPosition =
            scorchVfx.LastImpactAnchorPosition;
        measuredAnchorOffset = Vector3.ProjectOnPlane(
            scorchTransform.position - anchorPosition,
            anchorNormal).magnitude;
        measuredShockwaveAnchorOffset = Vector3.ProjectOnPlane(
            shockwaveMeshRenderer.bounds.center - anchorPosition,
            anchorNormal).magnitude;
        Vector3 castRight =
            Vector3.Cross(anchorNormal, castForward).normalized;
        float anchorLateralOffset = Mathf.Abs(
            Vector3.Dot(
                anchorPosition - player.transform.position,
                castRight));
        if (measuredAnchorOffset > 0.02f ||
            measuredShockwaveAnchorOffset > 0.02f ||
            anchorLateralOffset > 0.05f ||
            shockwaveTransform.parent != scorchTransform ||
            Vector3.Dot(shockwaveTransform.up, anchorNormal) < 0.98f)
        {
            throw new InvalidOperationException(
                "The scorch and radial lightning do not share " +
                "the centered ground anchor.");
        }

        if (shockwaveTransform.IsChildOf(player.transform))
        {
            throw new InvalidOperationException(
                "The radial lightning must not follow the player.");
        }
        shockwavePoolRoot = shockwaveTransform.parent;
        if (shockwavePoolRoot == null)
        {
            throw new InvalidOperationException(
                "The radial lightning has no world-space pool root.");
        }
        shockwavePoolChildCount = shockwavePoolRoot.childCount;

        float currentRadius = scorchVfx.CurrentShockwaveRadius;
        float startTolerance = Mathf.Max(
            0.05f,
            scorchVfx.ShockwaveRadius * 0.2f);
        if (float.IsNaN(currentRadius) ||
            float.IsInfinity(currentRadius) ||
            currentRadius <
                scorchVfx.ShockwaveRadius - startTolerance ||
            currentRadius >
                scorchVfx.ShockwaveMaximumRadius + 0.01f)
        {
            throw new InvalidOperationException(
                "The radial lightning started with an invalid radius.");
        }

        previousShockwaveRadius = currentRadius;
        minimumShockwaveRadius = currentRadius;
        maximumShockwaveRadius = currentRadius;
        hasShockwaveRadiusSample = true;
        shockwaveInitialOpacity =
            scorchVfx.CurrentShockwaveOpacity;
        if (shockwaveInitialOpacity < 0.9f)
        {
            throw new InvalidOperationException(
                "The radial lightning did not start fully visible.");
        }
    }

    static void CaptureSceneGlobalVolumeBaseline()
    {
        GameObject globalVolumeObject =
            GameObject.Find("Global Volume");
        sceneGlobalVolume =
            globalVolumeObject != null
                ? globalVolumeObject.GetComponent<Volume>()
                : null;
        sceneGlobalVolumeProfile =
            sceneGlobalVolume != null
                ? sceneGlobalVolume.sharedProfile
                : null;
        if (sceneGlobalVolume == null ||
            sceneGlobalVolumeProfile == null ||
            !sceneGlobalVolumeProfile.TryGet(out Bloom bloom))
        {
            throw new InvalidOperationException(
                "The scene global Bloom baseline is unavailable.");
        }

        sceneGlobalVolumeProfileSnapshot =
            EditorJsonUtility.ToJson(sceneGlobalVolumeProfile);
        sceneGlobalVolumeWeight = sceneGlobalVolume.weight;
        sceneGlobalVolumePriority = sceneGlobalVolume.priority;
        sceneGlobalVolumeEnabled = sceneGlobalVolume.enabled;
        sceneGlobalVolumeIsGlobal = sceneGlobalVolume.isGlobal;
        sceneGlobalBloomIntensity = bloom.intensity.value;
        sceneGlobalProfileWasDirty =
            EditorUtility.IsDirty(sceneGlobalVolumeProfile);
    }

    static void ValidateImpactScreenPulseSpawn()
    {
        impactFlashCanvas = scorchVfx.ImpactFlashCanvas;
        impactFlashImage = scorchVfx.ImpactFlashImage;
        impactBloomVolume = scorchVfx.ImpactBloomVolume;
        impactVolumeProfile = scorchVfx.ImpactVolumeProfile;

        float flashOpacity =
            scorchVfx.CurrentScreenFlashOpacity;
        float bloomWeight =
            scorchVfx.CurrentBloomPulseWeight;
        if (scorchVfx.ImpactScreenPulseCount !=
                expectedImpactScreenPulseCount ||
            !scorchVfx.IsImpactScreenPulseActive ||
            flashOpacity > 0.001f ||
            bloomWeight < 0.8f)
        {
            throw new InvalidOperationException(
                "The impact Bloom did not start at its peak, or " +
                "the replaced solid-white flash still contributed.");
        }

        if (impactFlashCanvas == null ||
            impactFlashImage == null ||
            impactFlashCanvas.renderMode !=
                RenderMode.ScreenSpaceOverlay ||
            impactFlashCanvas.enabled ||
            !impactFlashCanvas.gameObject.activeInHierarchy ||
            !impactFlashImage.enabled ||
            !impactFlashImage.gameObject.activeInHierarchy ||
            impactFlashImage.raycastTarget)
        {
            throw new InvalidOperationException(
                "The dormant fallback flash is not a pooled, " +
                "non-blocking screen-space overlay.");
        }

        RectTransform flashRect =
            impactFlashImage.rectTransform;
        Color flashColor = impactFlashImage.color;
        if (flashRect == null ||
            Vector2.Distance(flashRect.anchorMin, Vector2.zero) >
                0.001f ||
            Vector2.Distance(flashRect.anchorMax, Vector2.one) >
                0.001f ||
            flashRect.offsetMin.sqrMagnitude > 0.01f ||
            flashRect.offsetMax.sqrMagnitude > 0.01f ||
            flashColor.r < 0.8f ||
            flashColor.g < 0.8f ||
            flashColor.b < 0.8f ||
            flashColor.a > 0.001f)
        {
            throw new InvalidOperationException(
                "The replaced solid-white fallback flash is " +
                "contributing to the patterned impact frame.");
        }

        Material flashMaterial =
            impactFlashImage.materialForRendering;
        Shader flashShader =
            flashMaterial != null ? flashMaterial.shader : null;
        if (flashShader == null ||
            !flashShader.isSupported ||
            flashShader.name != "UI/Default")
        {
            throw new InvalidOperationException(
                "The impact flash does not use Unity's " +
                "WebGL-safe built-in UI shader.");
        }

        if (impactBloomVolume == null ||
            impactVolumeProfile == null ||
            !impactBloomVolume.isGlobal ||
            !impactBloomVolume.enabled ||
            !impactBloomVolume.gameObject.activeInHierarchy ||
            impactBloomVolume.priority <=
                sceneGlobalVolumePriority ||
            Mathf.Abs(impactBloomVolume.weight - bloomWeight) >
                0.02f ||
            impactBloomVolume.profile != impactVolumeProfile ||
            impactVolumeProfile == sceneGlobalVolumeProfile ||
            !string.IsNullOrEmpty(
                AssetDatabase.GetAssetPath(impactVolumeProfile)) ||
            !impactVolumeProfile.TryGet(out Bloom impactBloom) ||
            !impactBloom.active ||
            !impactBloom.intensity.overrideState ||
            Mathf.Abs(
                impactBloom.intensity.value -
                scorchVfx.BloomPulseIntensity) > 0.01f)
        {
            throw new InvalidOperationException(
                "The Bloom pulse is not isolated in a transient " +
                "high-priority URP Volume.");
        }

        ValidateSceneGlobalVolumeUnchanged();
        maximumScreenFlashOpacity = flashOpacity;
        maximumBloomPulseWeight = bloomWeight;
        previousScreenFlashOpacity = flashOpacity;
        previousBloomPulseWeight = bloomWeight;
        hasImpactScreenPulseSample = true;
        sawImpactScreenPulseActive = true;
        impactScreenPulseWebGlSafe = true;
    }

    static void ValidateImpactFrameSpawn()
    {
        MeshRenderer renderer = scorchVfx.ImpactFrameRenderer;
        Material material = scorchVfx.ImpactFrameMaterial;
        Texture2D noiseTexture =
            scorchVfx.ImpactFrameNoiseTexture;
        Texture2D coreTexture =
            scorchVfx.ImpactFrameCoreTexture;
        Camera camera = scorchVfx.LastImpactFrameCamera;
        float progress = scorchVfx.CurrentImpactFrameProgress;
        float opacity = scorchVfx.CurrentImpactFrameOpacity;

        if (scorchVfx.ImpactFramePulseCount !=
                expectedImpactFramePulseCount ||
            !scorchVfx.IsImpactFrameActive ||
            progress < -0.001f ||
            progress > 0.2f ||
            opacity < 0.8f)
        {
            throw new InvalidOperationException(
                "The patterned impact frame did not start once at " +
                "the E-impact peak.");
        }

        if (renderer == null ||
            material == null ||
            noiseTexture == null ||
            coreTexture == null ||
            camera == null ||
            renderer != impactFrameRenderer ||
            material != impactFrameMaterial ||
            noiseTexture != impactFrameNoiseTexture ||
            coreTexture != impactFrameCoreTexture ||
            renderer.GetInstanceID() !=
                impactFrameRendererInstanceId ||
            material.GetInstanceID() !=
                impactFrameMaterialInstanceId)
        {
            throw new InvalidOperationException(
                "The impact frame did not reuse its preallocated " +
                "renderer, material, and Vefects textures.");
        }

        MeshFilter meshFilter = renderer.GetComponent<MeshFilter>();
        Mesh mesh =
            meshFilter != null ? meshFilter.sharedMesh : null;
        Shader shader = material.shader;
        Shader resourceShader = Resources.Load<Shader>(
            ImpactFrameShaderResourcePath);
        if (!renderer.enabled ||
            !renderer.gameObject.activeInHierarchy ||
            mesh == null ||
            mesh.vertexCount < 4 ||
            mesh.subMeshCount != 1 ||
            mesh.GetTopology(0) != MeshTopology.Triangles ||
            mesh.GetIndexCount(0) < 6 ||
            renderer.sharedMaterial != material ||
            shader == null ||
            shader != resourceShader ||
            shader.name != ImpactFrameShaderName ||
            !shader.isSupported ||
            material.renderQueue != 3000 ||
            renderer.sortingOrder != 5)
        {
            throw new InvalidOperationException(
                "The impact frame is missing its full-screen " +
                "transparent URP mesh material or renders after " +
                "the red radial effects.");
        }

        if (!material.HasProperty("_Progress") ||
            !material.HasProperty("_Opacity") ||
            !material.HasProperty("_ImpactCenter") ||
            !material.HasProperty("_ImpactAspect") ||
            !material.HasProperty("_ImpactFieldScale") ||
            !material.HasProperty("_NoiseTex") ||
            !material.HasProperty("_CoreLUT") ||
            material.GetTexture("_NoiseTex") != noiseTexture ||
            material.GetTexture("_CoreLUT") != coreTexture ||
            Mathf.Abs(
                material.GetFloat("_Progress") - progress) > 0.02f ||
            Mathf.Abs(
                material.GetFloat("_Opacity") - opacity) > 0.02f ||
            Mathf.Abs(
                material.GetFloat("_ImpactFieldScale") -
                scorchVfx.ImpactFrameFieldScale) > 0.001f ||
            scorchVfx.ImpactFrameFieldScale <= 0f ||
            float.IsNaN(scorchVfx.ImpactFrameFieldScale) ||
            float.IsInfinity(scorchVfx.ImpactFrameFieldScale) ||
            noiseTexture.width < 16 ||
            noiseTexture.height < 16 ||
            coreTexture.width < 16 ||
            coreTexture.height < 2)
        {
            throw new InvalidOperationException(
                "The impact-frame material is not bound to its " +
                "progress, opacity, blue-noise, and core-LUT inputs.");
        }

        ValidateImpactFrameViewportCenter(
            camera,
            true,
            true);

        UniversalRenderPipelineAsset pipelineAsset =
            UniversalRenderPipeline.asset;
        UniversalAdditionalCameraData cameraData =
            camera.GetUniversalAdditionalCameraData();
        bool hasOpaqueTexture =
            cameraData.requiresColorTexture ||
            (pipelineAsset != null &&
             pipelineAsset.supportsCameraOpaqueTexture);
        if (!hasOpaqueTexture ||
            renderer.transform == camera.transform ||
            !renderer.transform.IsChildOf(camera.transform) ||
            (camera.cullingMask &
             (1 << renderer.gameObject.layer)) == 0 ||
            renderer.shadowCastingMode != ShadowCastingMode.Off ||
            renderer.receiveShadows ||
            renderer.lightProbeUsage != LightProbeUsage.Off ||
            renderer.reflectionProbeUsage !=
                ReflectionProbeUsage.Off)
        {
            throw new InvalidOperationException(
                "The impact frame is not a camera-bound, unlit " +
                "pre-postprocess renderer with opaque texture input.");
        }

        ValidateImpactFrameShaderContract(shader);
        impactFrameCamera = camera;
        previousImpactFrameProgress = progress;
        previousImpactFrameOpacity = opacity;
        maximumImpactFrameProgress = progress;
        maximumImpactFrameOpacity = opacity;
        hasImpactFrameSample = true;
        sawImpactFrameActive = true;
        CaptureImpactFrameCamera();
        impactFrameScreenshotCaptured = true;
    }

    static void ValidateImpactDistortionSpawn()
    {
        if (scorchVfx.ImpactDistortionPulseCount !=
                expectedImpactDistortionPulseCount ||
            !scorchVfx.IsImpactDistortionPending ||
            scorchVfx.IsImpactDistortionActive ||
            scorchVfx.CurrentImpactDistortionProgress > 0.001f ||
            scorchVfx.CurrentImpactDistortionOpacity > 0.001f ||
            DarkKnightImpactDistortionRuntime.HasActivePulse ||
            !scorchVfx.HasVefectsImpactDistortionAssets ||
            !scorchVfx.IsImpactDistortionRendererFeatureAvailable ||
            Mathf.Abs(
                scorchVfx.ImpactDistortionDelay - 0.2f) > 0.001f ||
            Mathf.Abs(
                scorchVfx.ImpactDistortionDuration - 1.5f) > 0.001f ||
            scorchVfx.ImpactDistortionMaximumRadius <= 0f ||
            scorchVfx.ImpactDistortionRingWidth <= 0f ||
            scorchVfx.ImpactDistortionStrength <= 0f)
        {
            throw new InvalidOperationException(
                "The third-stage shockwave distortion was not " +
                "scheduled silently at the E impact.");
        }

        impactDistortionRenderedFrameCountAtSpawn =
            scorchVfx.ImpactDistortionRenderedFrameCount;
    }

    static void ValidateImpactFrameViewportCenter(
        Camera camera,
        bool validateWorldPositionProjection,
        bool requireTestCenterInViewport)
    {
        Vector2 reportedCenter =
            scorchVfx.CurrentImpactFrameViewportCenter;
        float reportedAspect =
            scorchVfx.CurrentImpactFrameAspect;
        if (!IsFinite(reportedCenter) ||
            float.IsNaN(reportedAspect) ||
            float.IsInfinity(reportedAspect) ||
            reportedAspect <= 0f)
        {
            throw new InvalidOperationException(
                "The impact-frame distortion center or aspect " +
                "is not finite.");
        }

        if (impactFrameMaterial == null ||
            !impactFrameMaterial.HasProperty("_ImpactCenter") ||
            !impactFrameMaterial.HasProperty("_ImpactAspect"))
        {
            throw new InvalidOperationException(
                "The impact-frame material has no dynamic center " +
                "or viewport-aspect input.");
        }

        Vector4 materialValue =
            impactFrameMaterial.GetVector("_ImpactCenter");
        Vector2 materialCenter =
            new(materialValue.x, materialValue.y);
        float materialAspect =
            impactFrameMaterial.GetFloat("_ImpactAspect");
        if (!IsFinite(materialCenter) ||
            float.IsNaN(materialAspect) ||
            float.IsInfinity(materialAspect) ||
            materialAspect <= 0f)
        {
            throw new InvalidOperationException(
                "The impact-frame material received a non-finite " +
                "center or aspect.");
        }

        float materialCenterError =
            Vector2.Distance(materialCenter, reportedCenter);
        maximumImpactFrameMaterialCenterError = Mathf.Max(
            maximumImpactFrameMaterialCenterError,
            materialCenterError);
        if (materialCenterError > ImpactFrameCenterTolerance)
        {
            throw new InvalidOperationException(
                "The impact-frame material center does not match " +
                "the runtime viewport center.");
        }

        float materialAspectError = Mathf.Abs(
            materialAspect - reportedAspect);
        maximumImpactFrameMaterialAspectError = Mathf.Max(
            maximumImpactFrameMaterialAspectError,
            materialAspectError);
        if (materialAspectError > ImpactFrameAspectTolerance)
        {
            throw new InvalidOperationException(
                "The impact-frame material aspect does not match " +
                "the runtime viewport aspect.");
        }

        if (!requireTestCenterInViewport &&
            !validateWorldPositionProjection)
            return;

        if (camera == null)
        {
            throw new InvalidOperationException(
                "No camera was available to validate the impact " +
                "frame center and aspect.");
        }

        bool centerInViewport =
            reportedCenter.x >= 0f &&
            reportedCenter.x <= 1f &&
            reportedCenter.y >= 0f &&
            reportedCenter.y <= 1f;
        if (requireTestCenterInViewport &&
            (!centerInViewport ||
             !scorchVfx.IsImpactFrameCenterVisible))
        {
            throw new InvalidOperationException(
                "The controlled E-skill sword contact did not " +
                "remain visible inside the viewport.");
        }

        Rect pixelRect = camera.pixelRect;
        expectedImpactFrameAspect = pixelRect.width /
            Mathf.Max(pixelRect.height, 1f);
        impactFrameAspectError = Mathf.Abs(
            reportedAspect - expectedImpactFrameAspect);
        if (float.IsNaN(expectedImpactFrameAspect) ||
            float.IsInfinity(expectedImpactFrameAspect) ||
            expectedImpactFrameAspect <= 0f ||
            impactFrameAspectError >
                ImpactFrameAspectTolerance)
        {
            throw new InvalidOperationException(
                "The impact-frame aspect does not match the " +
                "active camera pixel rectangle.");
        }

        impactFrameViewportCenter = reportedCenter;
        impactFrameAspect = reportedAspect;
        impactFrameAspectValidated = true;
        if (!validateWorldPositionProjection)
            return;

        if (!scorchVfx.LastImpactFrameUsedSwordContact)
        {
            throw new InvalidOperationException(
                "The controlled E impact did not resolve its " +
                "impact-frame origin from the sword-tip ground raycast.");
        }

        Vector3 worldPosition =
            scorchVfx.ImpactFrameWorldPosition;
        if (!IsFinite(worldPosition))
        {
            throw new InvalidOperationException(
                "The sword-contact impact-frame world position " +
                "is not finite.");
        }

        Vector3 projectedWorldPosition =
            camera.WorldToViewportPoint(worldPosition);
        expectedImpactFrameViewportCenter =
            new Vector2(
                projectedWorldPosition.x,
                projectedWorldPosition.y);
        if (!IsFinite(projectedWorldPosition) ||
            projectedWorldPosition.z < camera.nearClipPlane ||
            projectedWorldPosition.z > camera.farClipPlane ||
            expectedImpactFrameViewportCenter.x < 0f ||
            expectedImpactFrameViewportCenter.x > 1f ||
            expectedImpactFrameViewportCenter.y < 0f ||
            expectedImpactFrameViewportCenter.y > 1f)
        {
            throw new InvalidOperationException(
                "The sword-contact impact-frame world position " +
                "did not project inside the controlled viewport.");
        }

        impactFrameViewportCenterError = Vector2.Distance(
            reportedCenter,
            expectedImpactFrameViewportCenter);
        if (impactFrameViewportCenterError >
            ImpactFrameCenterTolerance)
        {
            throw new InvalidOperationException(
                "The impact-frame distortion center does not " +
                "match its projected sword-contact world position.");
        }

        impactFrameWorldPositionCenterValidated = true;
        impactFrameSwordContactValidated = true;
    }

    static void ValidateImpactFrameShaderContract(Shader shader)
    {
        string shaderPath = AssetDatabase.GetAssetPath(shader);
        if (string.IsNullOrEmpty(shaderPath) ||
            !File.Exists(shaderPath))
        {
            throw new InvalidOperationException(
                "The custom impact-frame shader source is missing.");
        }

        string source = File.ReadAllText(shaderPath);
        MatchCollection targets = Regex.Matches(
            source,
            @"#\s*pragma\s+target\s+([0-9]+(?:\.[0-9]+)?)",
            RegexOptions.IgnoreCase);
        if (targets.Count == 0)
        {
            throw new InvalidOperationException(
                "The impact-frame shader has no explicit WebGL " +
                "shader target.");
        }

        foreach (Match target in targets)
        {
            float value = float.Parse(
                target.Groups[1].Value,
                CultureInfo.InvariantCulture);
            if (value > 3.0f + 0.001f)
            {
                throw new InvalidOperationException(
                    "The impact-frame shader exceeds target 3.0.");
            }
        }

        bool excludesGles3 = Regex.IsMatch(
            source,
            @"#\s*pragma\s+exclude_renderers[^\r\n]*\bgles3\b",
            RegexOptions.IgnoreCase);
        Match onlyRenderers = Regex.Match(
            source,
            @"#\s*pragma\s+only_renderers([^\r\n]*)",
            RegexOptions.IgnoreCase);
        bool onlyRenderersOmitsGles3 =
            onlyRenderers.Success &&
            !Regex.IsMatch(
                onlyRenderers.Groups[1].Value,
                @"\bgles3\b",
                RegexOptions.IgnoreCase);
        bool usesUnsupportedStage = Regex.IsMatch(
            source,
            @"#\s*pragma\s+(geometry|hull|domain)\b",
            RegexOptions.IgnoreCase);
        bool containsCompileError = Regex.IsMatch(
            source,
            @"#\s*error\b",
            RegexOptions.IgnoreCase);
        bool usesUnsupportedBuffer =
            source.IndexOf(
                "StructuredBuffer",
                StringComparison.OrdinalIgnoreCase) >= 0 ||
            source.IndexOf(
                "RWTexture",
                StringComparison.OrdinalIgnoreCase) >= 0;
        bool declaresImpactCenter = Regex.IsMatch(
            source,
            @"\b(?:half|float)(?:2|3|4)?\s+_ImpactCenter\b",
            RegexOptions.IgnoreCase);
        bool declaresImpactAspect = Regex.IsMatch(
            source,
            @"\b(?:half|float)\s+_ImpactAspect\b",
            RegexOptions.IgnoreCase);
        bool declaresImpactFieldScale = Regex.IsMatch(
            source,
            @"\b(?:half|float)\s+_ImpactFieldScale\b",
            RegexOptions.IgnoreCase);
        int sceneColorSampleCount = Regex.Matches(
            source,
            @"\bSampleSceneColor\s*\(",
            RegexOptions.IgnoreCase).Count;
        bool usesOriginalSingleSampleWarp =
            source.IndexOf(
                "screenUv + organicDistortion",
                StringComparison.OrdinalIgnoreCase) >= 0 &&
            source.IndexOf(
                "SelectDarkerSample",
                StringComparison.OrdinalIgnoreCase) < 0 &&
            source.IndexOf(
                "smearVector",
                StringComparison.OrdinalIgnoreCase) < 0;
        bool declaresSilhouetteThresholdJitter = Regex.IsMatch(
            source,
            @"\b(?:half|float)\s+_SilhouetteThresholdJitter\b",
            RegexOptions.IgnoreCase);
        int distortionNoiseIndex = source.IndexOf(
            "float2 distortionNoise",
            StringComparison.OrdinalIgnoreCase);
        int silhouetteNoiseIndex = source.IndexOf(
            "float sharedSilhouetteNoise",
            StringComparison.OrdinalIgnoreCase);
        int monochromeIndex = source.IndexOf(
            "float monochrome",
            StringComparison.OrdinalIgnoreCase);
        int coreCoordinateIndex = source.IndexOf(
            "float coreCoordinate",
            StringComparison.OrdinalIgnoreCase);
        int circleMaskIndex = source.IndexOf(
            "float circleMask",
            StringComparison.OrdinalIgnoreCase);
        bool usesSharedSilhouetteThresholdNoise =
            declaresSilhouetteThresholdJitter &&
            distortionNoiseIndex >= 0 &&
            silhouetteNoiseIndex > distortionNoiseIndex &&
            monochromeIndex > silhouetteNoiseIndex &&
            coreCoordinateIndex > monochromeIndex &&
            circleMaskIndex > coreCoordinateIndex &&
            source.IndexOf(
                "silhouetteThresholdOffset",
                StringComparison.OrdinalIgnoreCase) >= 0 &&
            source.IndexOf(
                "silhouetteThresholdMinimum",
                StringComparison.OrdinalIgnoreCase) >= 0 &&
            source.IndexOf(
                "silhouetteThresholdMaximum",
                StringComparison.OrdinalIgnoreCase) >= 0 &&
            Regex.IsMatch(
                source,
                @"float\s+sharedSilhouetteNoise\s*=\s*" +
                @"clamp\s*\([^;]*signedDistortionNoise[^;]*\)",
                RegexOptions.IgnoreCase |
                RegexOptions.Singleline) &&
            Regex.IsMatch(
                source,
                @"float\s+silhouetteThresholdOffset\s*=\s*" +
                @"[^;]*sharedSilhouetteNoise" +
                @"[^;]*_SilhouetteThresholdJitter" +
                @"[^;]*silhouetteJitterPhase[^;]*;",
                RegexOptions.IgnoreCase |
                RegexOptions.Singleline) &&
            Regex.IsMatch(
                source,
                @"float\s+monochrome\s*=\s*smoothstep\s*\(" +
                @"[^;]*silhouetteThresholdMinimum" +
                @"[^;]*silhouetteThresholdMaximum[^;]*\)",
                RegexOptions.IgnoreCase |
                RegexOptions.Singleline) &&
            Regex.IsMatch(
                source,
                @"float\s+circleMask\s*=\s*" +
                @"smoothstep\s*\([^;]*baseCenterFalloff[^;]*\)",
                RegexOptions.IgnoreCase |
                RegexOptions.Singleline) &&
            Regex.IsMatch(
                source,
                @"float2\s+organicDistortion\s*=\s*" +
                @"[^;]*baseCenterFalloff[^;]*;",
                RegexOptions.IgnoreCase |
                RegexOptions.Singleline);
        int gradientSampleCount = Regex.Matches(
            source,
            @"\bSAMPLE_TEXTURE2D_GRAD\s*\(",
            RegexOptions.IgnoreCase).Count;
        bool usesDoubleCoreBlend =
            source.IndexOf(
                "firstCoreBlend",
                StringComparison.OrdinalIgnoreCase) >= 0 &&
            Regex.Matches(
                source,
                @"\blerp\s*\(",
                RegexOptions.IgnoreCase).Count >= 2;
        bool clampsImpactCenter = Regex.IsMatch(
            source,
            @"\b(?:saturate|clamp)\s*\(\s*_ImpactCenter\b",
            RegexOptions.IgnoreCase);
        bool usesImpactCenterForUv =
            Regex.IsMatch(
                source,
                @"(?:input\s*\.\s*uv|screenUv)\s*-\s*" +
                @"_ImpactCenter(?:\s*\.\s*xy)?",
                RegexOptions.IgnoreCase) ||
            Regex.IsMatch(
                source,
                @"_ImpactCenter(?:\s*\.\s*xy)?\s*-\s*" +
                @"(?:input\s*\.\s*uv|screenUv)",
                RegexOptions.IgnoreCase);
        Match impactCenterAlias = Regex.Match(
            source,
            @"\b(?:half|float)2\s+(?<name>[A-Za-z_]\w*)\s*=" +
            @"\s*(?:saturate\s*\(\s*)?" +
            @"_ImpactCenter(?:\s*\.\s*xy)?",
            RegexOptions.IgnoreCase);
        if (!usesImpactCenterForUv && impactCenterAlias.Success)
        {
            string alias = Regex.Escape(
                impactCenterAlias.Groups["name"].Value);
            usesImpactCenterForUv =
                Regex.IsMatch(
                    source,
                    @"(?:input\s*\.\s*uv|screenUv)\s*-\s*" +
                    alias + @"\b",
                    RegexOptions.IgnoreCase) ||
                Regex.IsMatch(
                    source,
                    @"\b" + alias + @"\s*-\s*" +
                    @"(?:input\s*\.\s*uv|screenUv)",
                    RegexOptions.IgnoreCase);
        }
        bool usesFixedHalfUvCenter =
            Regex.IsMatch(
                source,
                @"\b(?:half|float)2\s+\w*center\w*\s*=\s*" +
                @"(?:\(\s*)?(?:input\s*\.\s*uv|screenUv)\s*-\s*" +
                @"(?:float[234]\s*\(\s*)?0?\.5",
                RegexOptions.IgnoreCase) ||
            Regex.IsMatch(
                source,
                @"\b(?:half|float)2\s+\w*center\w*\s*=\s*" +
                @"(?:\(\s*)?(?:input\s*\.\s*uv|screenUv)\s*\*\s*" +
                @"2(?:\.0+)?\s*-\s*1(?:\.0+)?",
                RegexOptions.IgnoreCase);
        Match impactAspectAlias = Regex.Match(
            source,
            @"\b(?:half|float)\s+(?<name>[A-Za-z_]\w*)\s*=" +
            @"\s*(?:max\s*\(\s*)?_ImpactAspect\b",
            RegexOptions.IgnoreCase);
        Match centeredCalculation = Regex.Match(
            source,
            @"\b(?:half|float)2\s+" +
            @"(?<name>[A-Za-z_]\w*)\s*=\s*" +
            @"(?<expression>[^;]*" +
            @"(?:input\s*\.\s*uv|screenUv)[^;]*);",
            RegexOptions.IgnoreCase);
        bool usesAspectForCenterDistance = false;
        if (centeredCalculation.Success)
        {
            string centerExpression =
                centeredCalculation.Groups["expression"].Value;
            bool expressionUsesAspect =
                centerExpression.IndexOf(
                    "_ImpactAspect",
                    StringComparison.OrdinalIgnoreCase) >= 0;
            if (!expressionUsesAspect &&
                impactAspectAlias.Success)
            {
                expressionUsesAspect = Regex.IsMatch(
                    centerExpression,
                    @"\b" +
                    Regex.Escape(
                        impactAspectAlias.Groups["name"].Value) +
                    @"\b",
                    RegexOptions.IgnoreCase);
            }

            usesAspectForCenterDistance =
                expressionUsesAspect &&
                Regex.IsMatch(
                    source,
                    @"\blength\s*\(\s*" +
                    Regex.Escape(
                        centeredCalculation.Groups["name"].Value) +
                    @"\s*\)",
                    RegexOptions.IgnoreCase);
        }
        if (!source.Contains("UniversalPipeline") ||
            !source.Contains("DeclareOpaqueTexture.hlsl") ||
            excludesGles3 ||
            onlyRenderersOmitsGles3 ||
            usesUnsupportedStage ||
            containsCompileError ||
            usesUnsupportedBuffer ||
            !declaresImpactCenter ||
            !declaresImpactAspect ||
            !declaresImpactFieldScale ||
            !usesSharedSilhouetteThresholdNoise ||
            sceneColorSampleCount != 1 ||
            !usesOriginalSingleSampleWarp ||
            gradientSampleCount < 3 ||
            !usesDoubleCoreBlend ||
            !usesImpactCenterForUv ||
            !usesAspectForCenterDistance ||
            clampsImpactCenter ||
            usesFixedHalfUvCenter)
        {
            throw new InvalidOperationException(
                "The impact-frame shader source is not within the " +
                "URP WebGL2/GLES3 contract, does not use the " +
                "single-sample polar warp/shared noisy mask/core blend, or " +
                "uses a fixed or clamped center.");
        }

        ShaderMessage[] messages =
            ShaderUtil.GetShaderMessages(shader);
        foreach (ShaderMessage message in messages)
        {
            if (string.Equals(
                    message.severity.ToString(),
                    "Error",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The impact-frame shader has a compiler error: " +
                    message.message);
            }
        }

        impactFrameShaderWebGlSafe = true;
        impactFrameShaderUsesDynamicCenter = true;
        impactFrameShaderUsesAspect = true;
    }

    static void ValidateSceneGlobalVolumeUnchanged()
    {
        if (sceneGlobalVolume == null ||
            sceneGlobalVolumeProfile == null ||
            sceneGlobalVolume.sharedProfile !=
                sceneGlobalVolumeProfile ||
            sceneGlobalVolume.enabled !=
                sceneGlobalVolumeEnabled ||
            sceneGlobalVolume.isGlobal !=
                sceneGlobalVolumeIsGlobal ||
            Mathf.Abs(
                sceneGlobalVolume.weight -
                sceneGlobalVolumeWeight) > 0.0001f ||
            Mathf.Abs(
                sceneGlobalVolume.priority -
                sceneGlobalVolumePriority) > 0.0001f ||
            !sceneGlobalVolumeProfile.TryGet(out Bloom bloom) ||
            Mathf.Abs(
                bloom.intensity.value -
                sceneGlobalBloomIntensity) > 0.0001f ||
            EditorJsonUtility.ToJson(sceneGlobalVolumeProfile) !=
                sceneGlobalVolumeProfileSnapshot ||
            EditorUtility.IsDirty(sceneGlobalVolumeProfile) !=
                sceneGlobalProfileWasDirty)
        {
            throw new InvalidOperationException(
                "The screen pulse modified the persistent scene " +
                "Global Volume or its shared profile.");
        }
    }

    static void ObserveEffect()
    {
        if (scorchVfx.SpawnCount != expectedSpawnCount ||
            scorchVfx.ShockwaveSpawnCount !=
                expectedShockwaveSpawnCount ||
            scorchVfx.ImpactScreenPulseCount !=
                expectedImpactScreenPulseCount ||
            scorchVfx.ImpactFramePulseCount !=
                expectedImpactFramePulseCount ||
            scorchVfx.ImpactDistortionPulseCount !=
                expectedImpactDistortionPulseCount)
        {
            throw new InvalidOperationException(
                "The E action spawned a duplicate ground impact.");
        }

        Transform effect = scorchVfx.LastSpawnTransform;
        if (effect == null ||
            Vector3.Distance(
                fixedEffectPosition,
                effect.position) > 0.001f ||
            Quaternion.Angle(
                fixedEffectRotation,
                effect.rotation) > 0.05f)
        {
            throw new InvalidOperationException(
                "The scorch moved after being placed in the world.");
        }
        if (shockwaveTransform == null ||
            shockwaveTransform !=
                scorchVfx.LastShockwaveTransform ||
            shockwaveMeshRenderer == null ||
            Vector3.ProjectOnPlane(
                shockwaveMeshRenderer.bounds.center -
                scorchVfx.LastImpactAnchorPosition,
                scorchVfx.LastImpactAnchorNormal).magnitude > 0.02f ||
            Quaternion.Angle(
                fixedShockwaveRotation,
                shockwaveTransform.rotation) > 0.05f)
        {
            throw new InvalidOperationException(
                "The radial lightning moved after being placed " +
                "in the world.");
        }

        float age = Time.time - spawnedAt;
        float unscaledAge =
            Time.unscaledTime - spawnedAtUnscaled;
        UpdateWorldFixedProbe();
        ObserveImpactScreenPulseLifecycle(unscaledAge);
        ObserveImpactFrameLifecycle(unscaledAge);
        ObserveImpactDistortionLifecycle(unscaledAge);
        ObserveShockwaveLifecycle(age);
        if (!screenshotCaptured && age >= 0.3f)
        {
            CaptureCamera();
            screenshotCaptured = true;
        }

        if (playerController.IsAttacking)
        {
            if (SecondsInStage > EndTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "The E attack did not finish.");
            }

            return;
        }

        if (!sawShockwaveReturnToPool)
            return;
        if (!sawImpactDistortionReturnToIdle)
            return;

        if (!sawPreImpactSilence ||
            !screenshotCaptured ||
            changedPixelCount < 50 ||
            !worldFixedProbePassed ||
            !sawShockwaveGrowth ||
            !sawShockwaveMaximumRadius ||
            !shockwavePeakCaptured ||
            !shockwaveFadeCaptured ||
            shockwavePeakChangedPixelCount < 50 ||
            shockwaveFadeChangedPixelCount <= 0 ||
            shockwaveFadeDifferenceEnergy <= 0 ||
            shockwaveFadeOpacity <= 0f ||
            shockwaveFadeOpacity >= 0.5f ||
            shockwaveFadeOpacity >= shockwaveInitialOpacity ||
            shockwavePeakOpacity < 0.9f ||
            shockwaveFadeDifferenceEnergy >=
                shockwavePeakDifferenceEnergy ||
            !sawImpactScreenPulseActive ||
            !sawBloomPulseFade ||
            !sawImpactScreenPulseReturnToIdle ||
            maximumScreenFlashOpacity > 0.001f ||
            maximumBloomPulseWeight < 0.9f ||
            !impactScreenPulseWebGlSafe ||
            !sawImpactFrameActive ||
            !sawImpactFrameProgress ||
            !sawImpactFrameFade ||
            !sawImpactFrameReturnToPool ||
            !impactFrameShaderWebGlSafe ||
            !impactFrameShaderUsesDynamicCenter ||
            !impactFrameShaderUsesAspect ||
            !impactFrameWorldPositionCenterValidated ||
            !impactFrameAspectValidated ||
            !impactFrameSwordContactValidated ||
            !impactFrameScreenshotCaptured ||
            !impactFramePhaseScreenshotsCaptured ||
            impactFrameChangedPixelCount < 1000 ||
            impactFrameChangedPixelRatio < 0.01f ||
            impactFrameDifferenceRange < 12f ||
            impactFrameDifferenceStandardDeviation < 2f ||
            impactFrameNeighbourDifference < 0.5f ||
            impactFrameSilhouetteJitterChangedPixelCount < 20 ||
            impactFrameSilhouetteJitterDifferenceEnergy <= 0 ||
            !sawImpactDistortionDelay ||
            !sawImpactDistortionActive ||
            !sawImpactDistortionProgress ||
            !sawImpactDistortionReturnToIdle ||
            !impactDistortionScreenshotCaptured ||
            impactDistortionChangedPixelCount < 50 ||
            impactDistortionDifferenceEnergy <= 0 ||
            maximumImpactDistortionCenterError >
                ImpactFrameCenterTolerance ||
            scorchVfx.ImpactDistortionRenderedFrameCount <=
                impactDistortionRenderedFrameCountAtSpawn)
        {
            throw new InvalidOperationException(
                "The timed scorch, radial lightning, screen " +
                "pulse, and patterned impact-frame lifecycle " +
                "was not visibly completed.");
        }

        SetStage(Stage.WaitLifetime);
    }

    static void ObserveImpactScreenPulseLifecycle(
        float unscaledAge)
    {
        ValidateSceneGlobalVolumeUnchanged();

        if (scorchVfx.ImpactFlashCanvas != impactFlashCanvas ||
            scorchVfx.ImpactFlashImage != impactFlashImage ||
            scorchVfx.ImpactBloomVolume != impactBloomVolume ||
            scorchVfx.ImpactVolumeProfile != impactVolumeProfile)
        {
            throw new InvalidOperationException(
                "The impact screen pulse replaced its runtime " +
                "objects during one cast.");
        }

        float flashOpacity =
            scorchVfx.CurrentScreenFlashOpacity;
        float bloomWeight =
            scorchVfx.CurrentBloomPulseWeight;
        if (float.IsNaN(flashOpacity) ||
            float.IsInfinity(flashOpacity) ||
            flashOpacity < -0.001f ||
            flashOpacity > 1.001f ||
            float.IsNaN(bloomWeight) ||
            float.IsInfinity(bloomWeight) ||
            bloomWeight < -0.001f ||
            bloomWeight > 1.001f)
        {
            throw new InvalidOperationException(
                "The impact screen pulse reported an invalid value.");
        }

        Color imageColor = impactFlashImage.color;
        if (Mathf.Abs(imageColor.a - flashOpacity) > 0.02f ||
            Mathf.Abs(impactBloomVolume.weight - bloomWeight) >
                0.02f)
        {
            throw new InvalidOperationException(
                "The impact screen pulse visuals do not match " +
                "their reported values.");
        }

        maximumScreenFlashOpacity = Mathf.Max(
            maximumScreenFlashOpacity,
            flashOpacity);
        maximumBloomPulseWeight = Mathf.Max(
            maximumBloomPulseWeight,
            bloomWeight);

        if (hasImpactScreenPulseSample)
        {
            if (previousScreenFlashOpacity >
                flashOpacity + 0.01f)
            {
                sawScreenFlashFade = true;
            }
            if (previousBloomPulseWeight >
                bloomWeight + 0.01f)
            {
                sawBloomPulseFade = true;
            }
        }

        if (scorchVfx.IsImpactScreenPulseActive)
        {
            sawImpactScreenPulseActive = true;
            float maximumLifetime = Mathf.Max(
                scorchVfx.ScreenFlashAttackDuration +
                scorchVfx.ScreenFlashHoldDuration +
                scorchVfx.ScreenFlashFadeDuration,
                scorchVfx.BloomPulseHoldDuration +
                scorchVfx.BloomPulseFadeDuration);
            if (unscaledAge > maximumLifetime + 0.2f)
            {
                throw new InvalidOperationException(
                    "The impact screen pulse exceeded its " +
                    "configured unscaled lifetime.");
            }
        }
        else if (sawImpactScreenPulseActive)
        {
            if (flashOpacity > 0.001f ||
                bloomWeight > 0.001f ||
                impactFlashImage.color.a > 0.001f ||
                impactBloomVolume.weight > 0.001f)
            {
                throw new InvalidOperationException(
                    "The impact screen pulse left a visible or " +
                    "global override after its fade.");
            }

            sawImpactScreenPulseReturnToIdle = true;
        }

        previousScreenFlashOpacity = flashOpacity;
        previousBloomPulseWeight = bloomWeight;
        hasImpactScreenPulseSample = true;
    }

    static void ObserveImpactFrameLifecycle(float unscaledAge)
    {
        if (scorchVfx.ImpactFrameRenderer !=
                impactFrameRenderer ||
            scorchVfx.ImpactFrameMaterial !=
                impactFrameMaterial ||
            scorchVfx.ImpactFrameNoiseTexture !=
                impactFrameNoiseTexture ||
            scorchVfx.ImpactFrameCoreTexture !=
                impactFrameCoreTexture ||
            impactFrameRenderer == null ||
            impactFrameMaterial == null ||
            impactFrameRenderer.GetInstanceID() !=
                impactFrameRendererInstanceId ||
            impactFrameMaterial.GetInstanceID() !=
                impactFrameMaterialInstanceId)
        {
            throw new InvalidOperationException(
                "The impact frame replaced a pooled runtime " +
                "object during one cast.");
        }

        ValidateImpactFrameViewportCenter(
            impactFrameCamera,
            scorchVfx.IsImpactFrameActive,
            scorchVfx.IsImpactFrameActive);

        float progress = scorchVfx.CurrentImpactFrameProgress;
        float opacity = scorchVfx.CurrentImpactFrameOpacity;
        if (float.IsNaN(progress) ||
            float.IsInfinity(progress) ||
            progress < -0.001f ||
            progress > 1.001f ||
            float.IsNaN(opacity) ||
            float.IsInfinity(opacity) ||
            opacity < -0.001f ||
            opacity > 1.001f ||
            Mathf.Abs(
                impactFrameMaterial.GetFloat("_Progress") -
                progress) > 0.02f ||
            Mathf.Abs(
                impactFrameMaterial.GetFloat("_Opacity") -
                opacity) > 0.02f)
        {
            throw new InvalidOperationException(
                "The impact-frame material does not match its " +
                "reported progress and opacity.");
        }

        if (hasImpactFrameSample)
        {
            if (progress >
                previousImpactFrameProgress + 0.01f)
            {
                sawImpactFrameProgress = true;
            }
            if (progress + 0.01f <
                previousImpactFrameProgress)
            {
                throw new InvalidOperationException(
                    "The impact-frame reveal progress moved backward.");
            }
            if (previousImpactFrameOpacity >
                opacity + 0.01f)
            {
                sawImpactFrameFade = true;
            }
        }

        maximumImpactFrameProgress = Mathf.Max(
            maximumImpactFrameProgress,
            progress);
        maximumImpactFrameOpacity = Mathf.Max(
            maximumImpactFrameOpacity,
            opacity);

        if (scorchVfx.IsImpactFrameActive)
        {
            sawImpactFrameActive = true;
            Camera camera = scorchVfx.LastImpactFrameCamera;
            if (!impactFrameRenderer.enabled ||
                !impactFrameRenderer.gameObject.activeInHierarchy ||
                camera == null ||
                camera != impactFrameCamera ||
                !impactFrameRenderer.transform.IsChildOf(
                    camera.transform))
            {
                throw new InvalidOperationException(
                    "The active impact frame left its camera-bound " +
                    "full-screen renderer.");
            }

            if (!impactFrameScreenshotCaptured &&
                progress >= 0.28f &&
                progress <= 0.58f &&
                opacity >= 0.5f)
            {
                CaptureImpactFrameCamera();
                impactFrameScreenshotCaptured = true;
            }

            if (unscaledAge >
                scorchVfx.ImpactFrameDuration + 0.2f)
            {
                throw new InvalidOperationException(
                    "The impact frame exceeded its configured " +
                    "unscaled lifetime.");
            }
        }
        else if (sawImpactFrameActive)
        {
            if (progress < 0.99f ||
                opacity > 0.001f ||
                impactFrameRenderer.enabled)
            {
                throw new InvalidOperationException(
                    "The impact frame did not finish its reveal, " +
                    "fade, and renderer return-to-pool.");
            }

            sawImpactFrameReturnToPool = true;
        }

        previousImpactFrameProgress = progress;
        previousImpactFrameOpacity = opacity;
        hasImpactFrameSample = true;
    }

    static void ObserveImpactDistortionLifecycle(
        float unscaledAge)
    {
        float delay = scorchVfx.ImpactDistortionDelay;
        float duration = scorchVfx.ImpactDistortionDuration;
        if (unscaledAge < delay - 0.02f)
        {
            if (!scorchVfx.IsImpactDistortionPending ||
                scorchVfx.IsImpactDistortionActive ||
                scorchVfx.CurrentImpactDistortionProgress > 0.001f ||
                scorchVfx.CurrentImpactDistortionOpacity > 0.001f ||
                DarkKnightImpactDistortionRuntime.HasActivePulse)
            {
                throw new InvalidOperationException(
                    "The third-stage distortion rendered during " +
                    "its original 0.2 second delay.");
            }

            sawImpactDistortionDelay = true;
            return;
        }

        if (scorchVfx.IsImpactDistortionActive)
        {
            sawImpactDistortionActive = true;
            float progress =
                scorchVfx.CurrentImpactDistortionProgress;
            float expectedProgress = Mathf.Clamp01(
                (unscaledAge - delay) /
                Mathf.Max(duration, 0.001f));
            if (float.IsNaN(progress) ||
                float.IsInfinity(progress) ||
                Mathf.Abs(progress - expectedProgress) > 0.05f ||
                Mathf.Abs(
                    scorchVfx.CurrentImpactDistortionOpacity -
                    (1f - progress)) > 0.03f ||
                scorchVfx.CurrentImpactDistortionMaximumScreenRadius <=
                    0f)
            {
                throw new InvalidOperationException(
                    "The third-stage distortion timing or projected " +
                    "radius does not match its runtime state.");
            }

            if (progress >
                maximumImpactDistortionProgress + 0.01f)
            {
                sawImpactDistortionProgress = true;
            }
            maximumImpactDistortionProgress = Mathf.Max(
                maximumImpactDistortionProgress,
                progress);

            Camera camera = scorchVfx.LastImpactFrameCamera;
            if (camera == null ||
                !DarkKnightImpactDistortionRuntime.TryGet(
                    camera,
                    out DarkKnightImpactDistortionData data))
            {
                throw new InvalidOperationException(
                    "The active third-stage distortion was not " +
                    "submitted to the game camera renderer feature.");
            }

            Vector3 expectedViewport =
                camera.WorldToViewportPoint(
                    scorchVfx.ImpactFrameWorldPosition);
            float centerError = Vector2.Distance(
                data.Center,
                new Vector2(
                    expectedViewport.x,
                    expectedViewport.y));
            maximumImpactDistortionCenterError = Mathf.Max(
                maximumImpactDistortionCenterError,
                centerError);
            if (centerError > ImpactFrameCenterTolerance ||
                Vector2.Distance(
                    data.Center,
                    scorchVfx.CurrentImpactFrameViewportCenter) >
                    ImpactFrameCenterTolerance ||
                Mathf.Abs(
                    data.Aspect -
                    scorchVfx.CurrentImpactFrameAspect) >
                    ImpactFrameAspectTolerance ||
                data.MaximumRadius <= 0f ||
                data.Strength <= 0f)
            {
                throw new InvalidOperationException(
                    "The third-stage distortion is not centered on " +
                    "the sword-ground contact.");
            }

            if (!impactDistortionScreenshotCaptured &&
                progress >= 0.25f &&
                progress <= 0.5f)
            {
                CaptureImpactDistortionCamera(camera, data);
                impactDistortionScreenshotCaptured = true;
            }

            if (unscaledAge > delay + duration + 0.2f)
            {
                throw new InvalidOperationException(
                    "The third-stage distortion exceeded its " +
                    "configured delayed lifetime.");
            }
            return;
        }

        if (!sawImpactDistortionActive)
        {
            // Allow one rendered frame around the delay boundary.
            if (unscaledAge <= delay + 0.05f)
                return;

            throw new InvalidOperationException(
                "The third-stage distortion never activated.");
        }

        if (unscaledAge < delay + duration - 0.05f)
        {
            throw new InvalidOperationException(
                "The third-stage distortion returned too early.");
        }
        if (scorchVfx.IsImpactDistortionPending ||
            DarkKnightImpactDistortionRuntime.HasActivePulse)
        {
            throw new InvalidOperationException(
                "The third-stage distortion left a pending renderer " +
                "state after its fade.");
        }

        sawImpactDistortionReturnToIdle = true;
    }

    static void ObserveShockwaveLifecycle(float age)
    {
        float lifetime =
            scorchVfx.ShockwaveGrowthDuration +
            scorchVfx.ShockwaveHoldDuration +
            scorchVfx.ShockwaveFadeDuration;
        bool active = scorchVfx.ActiveShockwaveCount == 1;
        if (scorchVfx.ActiveShockwaveCount > 1)
        {
            throw new InvalidOperationException(
                "More than one radial lightning shockwave is active.");
        }

        if (active)
        {
            if (age > lifetime + 0.5f)
            {
                throw new InvalidOperationException(
                    "The radial lightning exceeded its configured " +
                    "lifetime.");
            }

            float currentRadius =
                scorchVfx.CurrentShockwaveRadius;
            if (float.IsNaN(currentRadius) ||
                float.IsInfinity(currentRadius) ||
                currentRadius < 0f ||
                currentRadius >
                    scorchVfx.ShockwaveMaximumRadius + 0.05f)
            {
                throw new InvalidOperationException(
                    "The radial lightning reported an invalid radius.");
            }

            if (hasShockwaveRadiusSample &&
                age <=
                    scorchVfx.ShockwaveGrowthDuration + 0.03f &&
                currentRadius + 0.005f <
                    previousShockwaveRadius)
            {
                throw new InvalidOperationException(
                    "The radial lightning shrank during growth.");
            }
            if (hasShockwaveRadiusSample &&
                currentRadius >
                    previousShockwaveRadius +
                    Mathf.Max(
                        0.005f,
                        (scorchVfx.ShockwaveMaximumRadius -
                         scorchVfx.ShockwaveRadius) * 0.01f))
            {
                sawShockwaveGrowth = true;
            }

            previousShockwaveRadius = currentRadius;
            minimumShockwaveRadius = Mathf.Min(
                minimumShockwaveRadius,
                currentRadius);
            maximumShockwaveRadius = Mathf.Max(
                maximumShockwaveRadius,
                currentRadius);
            hasShockwaveRadiusSample = true;

            if (!sawShockwaveMaximumRadius &&
                age >= scorchVfx.ShockwaveGrowthDuration)
            {
                float radiusTolerance = Mathf.Max(
                    0.08f,
                    scorchVfx.ShockwaveMaximumRadius * 0.05f);
                if (Mathf.Abs(
                        currentRadius -
                        scorchVfx.ShockwaveMaximumRadius) >
                    radiusTolerance)
                {
                    throw new InvalidOperationException(
                        "The radial lightning did not reach its " +
                        "configured maximum radius.");
                }

                ValidateShockwaveMaximumGeometry();
                sawShockwaveMaximumRadius = true;
            }

            if (sawShockwaveMaximumRadius &&
                !shockwavePeakCaptured)
            {
                CaptureShockwaveCamera(
                    ShockwavePeakScreenshotPath,
                    NoShockwavePeakScreenshotPath,
                    out shockwavePeakChangedPixelCount,
                    out shockwavePeakDifferenceEnergy);
                shockwavePeakOpacity =
                    scorchVfx.CurrentShockwaveOpacity;
                shockwavePeakCaptured = true;
            }

            float fadeStart =
                scorchVfx.ShockwaveGrowthDuration +
                scorchVfx.ShockwaveHoldDuration;
            float fadeCaptureTime =
                fadeStart +
                scorchVfx.ShockwaveFadeDuration * 0.7f;
            if (!shockwaveFadeCaptured &&
                age >= fadeCaptureTime)
            {
                CaptureShockwaveCamera(
                    ShockwaveFadeScreenshotPath,
                    NoShockwaveFadeScreenshotPath,
                    out shockwaveFadeChangedPixelCount,
                    out shockwaveFadeDifferenceEnergy);
                shockwaveFadeOpacity =
                    scorchVfx.CurrentShockwaveOpacity;
                shockwaveFadeCaptured = true;
            }

            return;
        }

        if (age < 0.02f)
        {
            throw new InvalidOperationException(
                "The radial lightning returned to its pool " +
                "immediately after spawning.");
        }
        if (!shockwavePeakCaptured ||
            !shockwaveFadeCaptured)
        {
            throw new InvalidOperationException(
                "The radial lightning ended before its growth and " +
                "fade captures completed.");
        }
        if (shockwaveTransform == null ||
            shockwaveTransform.gameObject.activeSelf ||
            shockwavePoolRoot == null ||
            shockwavePoolRoot.childCount !=
                shockwavePoolChildCount)
        {
            throw new InvalidOperationException(
                "The radial lightning was not retained in its pool.");
        }
        foreach (Renderer renderer in shockwaveRenderers)
        {
            if (renderer != null &&
                (renderer.enabled ||
                 renderer.gameObject.activeSelf))
            {
                throw new InvalidOperationException(
                    "A radial-lightning renderer remained live " +
                    "after pool return.");
            }
        }

        sawShockwaveReturnToPool = true;
    }

    static void ValidateShockwaveMaximumGeometry()
    {
        MeasureShockwaveGeometry(
            out float radius,
            out float height,
            out float forwardSpan,
            out float rightSpan);
        measuredShockwaveMaximumRadius = radius;
        measuredShockwaveHeight = height;
        float targetRadius =
            scorchVfx.ShockwaveMaximumRadius;
        float radiusTolerance =
            Mathf.Max(0.08f, targetRadius * 0.05f);
        if (Mathf.Abs(radius - targetRadius) > radiusTolerance ||
            forwardSpan < targetRadius * 1.8f ||
            rightSpan < targetRadius * 1.8f ||
            height <= 0.02f)
        {
            throw new InvalidOperationException(
                "The procedural radial lightning mesh did not " +
                "form a full-height ring at its target radius.");
        }
    }

    static void MeasureShockwaveGeometry(
        out float radius,
        out float height,
        out float forwardSpan,
        out float rightSpan)
    {
        Vector3 normal =
            scorchVfx.LastImpactAnchorNormal.normalized;
        Vector3 forward =
            Vector3.ProjectOnPlane(castForward, normal);
        if (forward.sqrMagnitude < 0.001f)
            forward = Vector3.ProjectOnPlane(Vector3.forward, normal);
        forward.Normalize();
        Vector3 right =
            Vector3.Cross(normal, forward).normalized;
        Bounds bounds = shockwaveMesh.bounds;
        Vector3 xExtent = shockwaveTransform.TransformVector(
            Vector3.right * bounds.extents.x);
        Vector3 yExtent = shockwaveTransform.TransformVector(
            Vector3.up * bounds.extents.y);
        Vector3 zExtent = shockwaveTransform.TransformVector(
            Vector3.forward * bounds.extents.z);
        float forwardExtent =
            Mathf.Abs(Vector3.Dot(xExtent, forward)) +
            Mathf.Abs(Vector3.Dot(yExtent, forward)) +
            Mathf.Abs(Vector3.Dot(zExtent, forward));
        float rightExtent =
            Mathf.Abs(Vector3.Dot(xExtent, right)) +
            Mathf.Abs(Vector3.Dot(yExtent, right)) +
            Mathf.Abs(Vector3.Dot(zExtent, right));
        float heightExtent =
            Mathf.Abs(Vector3.Dot(xExtent, normal)) +
            Mathf.Abs(Vector3.Dot(yExtent, normal)) +
            Mathf.Abs(Vector3.Dot(zExtent, normal));

        forwardSpan = forwardExtent * 2f;
        rightSpan = rightExtent * 2f;
        radius = Mathf.Max(forwardExtent, rightExtent);
        height = heightExtent * 2f;
    }

    static void StartWorldFixedProbe()
    {
        playerPositionBeforeWorldFixedProbe =
            player.transform.position;
        Vector3 scorchPositionBefore =
            scorchVfx.LastSpawnTransform.position;
        Vector3 shockwavePositionBefore =
            shockwaveTransform.position;
        Vector3 probeDirection =
            Vector3.Cross(Vector3.up, castForward).normalized;
        player.transform.position += probeDirection * 0.75f;
        Physics.SyncTransforms();

        float playerMovement = Vector3.Distance(
            playerPositionBeforeWorldFixedProbe,
            player.transform.position);
        bool impactMoved =
            Vector3.Distance(
                scorchPositionBefore,
                scorchVfx.LastSpawnTransform.position) > 0.001f ||
            Vector3.Distance(
                shockwavePositionBefore,
                shockwaveTransform.position) > 0.001f;

        player.transform.position =
            playerPositionBeforeWorldFixedProbe;
        Physics.SyncTransforms();
        if (playerMovement < 0.5f || impactMoved)
        {
            throw new InvalidOperationException(
                "The world-space impact followed the moved player.");
        }

        worldFixedProbePending = false;
        worldFixedProbePassed = true;
    }

    static void UpdateWorldFixedProbe()
    {
        // The hierarchy probe is completed synchronously at spawn time.
    }

    static void WaitForLifetimeEnd()
    {
        if (scorchVfx.SpawnCount != expectedSpawnCount ||
            scorchVfx.ShockwaveSpawnCount !=
                expectedShockwaveSpawnCount ||
            scorchVfx.ImpactScreenPulseCount !=
                expectedImpactScreenPulseCount ||
            scorchVfx.ImpactFramePulseCount !=
                expectedImpactFramePulseCount ||
            scorchVfx.ImpactDistortionPulseCount !=
                expectedImpactDistortionPulseCount)
        {
            throw new InvalidOperationException(
                "The completed E action spawned a duplicate " +
                "ground impact.");
        }

        if (scorchVfx.ActiveScorchCount == 0 &&
            scorchVfx.ActiveShockwaveCount == 0 &&
            sawShockwaveReturnToPool &&
            sawImpactScreenPulseReturnToIdle &&
            sawImpactFrameReturnToPool &&
            sawImpactDistortionReturnToIdle &&
            !scorchVfx.IsImpactScreenPulseActive &&
            !scorchVfx.IsImpactFrameActive &&
            !scorchVfx.IsImpactDistortionPending &&
            !scorchVfx.IsImpactDistortionActive &&
            !DarkKnightImpactDistortionRuntime.HasActivePulse)
        {
            ValidateSceneGlobalVolumeUnchanged();
            WriteSuccessReport();
            Cleanup();
            FinishValidation(0);
            return;
        }

        if (SecondsInStage > LifetimeTimeoutSeconds)
        {
            throw new InvalidOperationException(
                "The cooled scorch or radial lightning did not " +
                "fade and return to its pool.");
        }
    }

    static void CaptureImpactFrameCamera()
    {
        Camera camera = impactFrameCamera;
        if (camera == null ||
            impactFrameRenderer == null ||
            !impactFrameRenderer.enabled)
        {
            throw new InvalidOperationException(
                "The active impact frame was unavailable for " +
                "the isolated render probe.");
        }
        if (!impactFrameMaterial.HasProperty(
                "_SilhouetteThresholdJitter"))
        {
            throw new InvalidOperationException(
                "The impact frame has no shared silhouette " +
                "threshold-jitter property.");
        }
        float previousSilhouetteThresholdJitter =
            impactFrameMaterial.GetFloat(
                "_SilhouetteThresholdJitter");
        if (previousSilhouetteThresholdJitter < 0.02f ||
            previousSilhouetteThresholdJitter > 0.03f)
        {
            throw new InvalidOperationException(
                "The impact-frame silhouette jitter is outside " +
                "the bounded WebGL-safe tuning range.");
        }

        const int width = 640;
        const int height = 360;
        RenderTexture renderTexture =
            RenderTexture.GetTemporary(
                width,
                height,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        bool previousRendererEnabled =
            impactFrameRenderer.enabled;
        float previousMaterialProgress =
            impactFrameMaterial.GetFloat("_Progress");
        float previousMaterialOpacity =
            impactFrameMaterial.GetFloat("_Opacity");
        Texture2D withImpactFrame =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D withoutSilhouetteJitter =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D earlyImpactFrame =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D lateImpactFrame =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D withoutImpactFrame =
            new(width, height, TextureFormat.RGBA32, false);

        try
        {
            camera.targetTexture = renderTexture;
            impactFrameMaterial.SetFloat("_Progress", 0.4f);
            impactFrameMaterial.SetFloat("_Opacity", 1f);
            impactFrameRenderer.enabled = true;
            camera.Render();
            RenderTexture.active = renderTexture;
            withImpactFrame.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withImpactFrame.Apply();

            impactFrameMaterial.SetFloat(
                "_SilhouetteThresholdJitter",
                0f);
            camera.Render();
            RenderTexture.active = renderTexture;
            withoutSilhouetteJitter.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withoutSilhouetteJitter.Apply();
            impactFrameMaterial.SetFloat(
                "_SilhouetteThresholdJitter",
                previousSilhouetteThresholdJitter);

            impactFrameRenderer.enabled = false;
            camera.Render();
            RenderTexture.active = renderTexture;
            withoutImpactFrame.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withoutImpactFrame.Apply();

            impactFrameRenderer.enabled = true;
            impactFrameMaterial.SetFloat("_Progress", 0.1f);
            impactFrameMaterial.SetFloat("_Opacity", 1f);
            camera.Render();
            RenderTexture.active = renderTexture;
            earlyImpactFrame.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            earlyImpactFrame.Apply();

            impactFrameMaterial.SetFloat("_Progress", 0.8f);
            impactFrameMaterial.SetFloat("_Opacity", 1f);
            camera.Render();
            RenderTexture.active = renderTexture;
            lateImpactFrame.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            lateImpactFrame.Apply();

            Directory.CreateDirectory("Logs");
            File.WriteAllBytes(
                ImpactFrameScreenshotPath,
                withImpactFrame.EncodeToPNG());
            File.WriteAllBytes(
                ImpactFrameNoSilhouetteJitterScreenshotPath,
                withoutSilhouetteJitter.EncodeToPNG());
            File.WriteAllBytes(
                ImpactFrameEarlyScreenshotPath,
                earlyImpactFrame.EncodeToPNG());
            File.WriteAllBytes(
                ImpactFrameLateScreenshotPath,
                lateImpactFrame.EncodeToPNG());
            File.WriteAllBytes(
                NoImpactFrameScreenshotPath,
                withoutImpactFrame.EncodeToPNG());
            impactFramePhaseScreenshotsCaptured = true;

            Color32[] visiblePixels =
                withImpactFrame.GetPixels32();
            Color32[] hiddenPixels =
                withoutImpactFrame.GetPixels32();
            float[] differences =
                new float[visiblePixels.Length];
            float minimumChangedDifference =
                float.PositiveInfinity;
            float maximumChangedDifference = 0f;
            double mean = 0d;
            double sumSquaredDelta = 0d;
            int changedCount = 0;

            for (int index = 0;
                 index < visiblePixels.Length;
                 index++)
            {
                Color32 visible = visiblePixels[index];
                Color32 hidden = hiddenPixels[index];
                float difference =
                    Mathf.Abs(visible.r - hidden.r) +
                    Mathf.Abs(visible.g - hidden.g) +
                    Mathf.Abs(visible.b - hidden.b);
                differences[index] = difference;
                if (difference < 8f)
                    continue;

                changedCount++;
                minimumChangedDifference = Mathf.Min(
                    minimumChangedDifference,
                    difference);
                maximumChangedDifference = Mathf.Max(
                    maximumChangedDifference,
                    difference);
                double delta = difference - mean;
                mean += delta / changedCount;
                sumSquaredDelta +=
                    delta * (difference - mean);
            }

            double neighbourDifferenceSum = 0d;
            int neighbourPairCount = 0;
            for (int y = 0; y < height; y++)
            {
                int rowStart = y * width;
                for (int x = 1; x < width; x++)
                {
                    float current =
                        differences[rowStart + x];
                    float left =
                        differences[rowStart + x - 1];
                    if (current < 8f || left < 8f)
                        continue;

                    neighbourDifferenceSum +=
                        Math.Abs(current - left);
                    neighbourPairCount++;
                }
            }

            impactFrameChangedPixelCount = changedCount;
            impactFrameChangedPixelRatio =
                changedCount / (float)visiblePixels.Length;
            impactFrameDifferenceRange =
                changedCount > 0
                    ? maximumChangedDifference -
                      minimumChangedDifference
                    : 0f;
            impactFrameDifferenceStandardDeviation =
                changedCount > 1
                    ? Mathf.Sqrt(
                        (float)(
                            sumSquaredDelta /
                            (changedCount - 1)))
                    : 0f;
            impactFrameNeighbourDifference =
                neighbourPairCount > 0
                    ? (float)(
                        neighbourDifferenceSum /
                        neighbourPairCount)
                    : 0f;

            Color32[] jitteredSilhouettePixels =
                withImpactFrame.GetPixels32();
            Color32[] cleanSilhouettePixels =
                withoutSilhouetteJitter.GetPixels32();
            for (int index = 0;
                 index < jitteredSilhouettePixels.Length;
                 index++)
            {
                Color32 jittered =
                    jitteredSilhouettePixels[index];
                Color32 clean =
                    cleanSilhouettePixels[index];
                int difference =
                    Mathf.Abs(jittered.r - clean.r) +
                    Mathf.Abs(jittered.g - clean.g) +
                    Mathf.Abs(jittered.b - clean.b);
                if (difference < 4)
                    continue;

                impactFrameSilhouetteJitterChangedPixelCount++;
                impactFrameSilhouetteJitterDifferenceEnergy +=
                    difference;
            }
        }
        finally
        {
            impactFrameMaterial.SetFloat(
                "_Progress",
                previousMaterialProgress);
            impactFrameMaterial.SetFloat(
                "_Opacity",
                previousMaterialOpacity);
            impactFrameMaterial.SetFloat(
                "_SilhouetteThresholdJitter",
                previousSilhouetteThresholdJitter);
            impactFrameRenderer.enabled =
                previousRendererEnabled;
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(renderTexture);
            UnityEngine.Object.DestroyImmediate(
                withImpactFrame);
            UnityEngine.Object.DestroyImmediate(
                withoutSilhouetteJitter);
            UnityEngine.Object.DestroyImmediate(
                earlyImpactFrame);
            UnityEngine.Object.DestroyImmediate(
                lateImpactFrame);
            UnityEngine.Object.DestroyImmediate(
                withoutImpactFrame);
        }
    }

    static void CaptureImpactDistortionCamera(
        Camera camera,
        in DarkKnightImpactDistortionData activeData)
    {
        const int width = 960;
        const int height = 540;
        RenderTexture renderTexture =
            RenderTexture.GetTemporary(
                width,
                height,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Texture2D withDistortion =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D withoutDistortion =
            new(width, height, TextureFormat.RGBA32, false);

        try
        {
            camera.targetTexture = renderTexture;
            camera.Render();
            RenderTexture.active = renderTexture;
            withDistortion.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withDistortion.Apply();

            DarkKnightImpactDistortionRuntime.Clear(scorchVfx);
            camera.Render();
            RenderTexture.active = renderTexture;
            withoutDistortion.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withoutDistortion.Apply();

            Color32[] visiblePixels =
                withDistortion.GetPixels32();
            Color32[] hiddenPixels =
                withoutDistortion.GetPixels32();
            impactDistortionChangedPixelCount = 0;
            impactDistortionDifferenceEnergy = 0;
            for (int index = 0;
                 index < visiblePixels.Length;
                 index++)
            {
                Color32 visible = visiblePixels[index];
                Color32 hidden = hiddenPixels[index];
                int difference =
                    Mathf.Abs(visible.r - hidden.r) +
                    Mathf.Abs(visible.g - hidden.g) +
                    Mathf.Abs(visible.b - hidden.b);
                impactDistortionDifferenceEnergy += difference;
                if (difference >= 8)
                    impactDistortionChangedPixelCount++;
            }

            Directory.CreateDirectory("Logs");
            File.WriteAllBytes(
                ImpactDistortionScreenshotPath,
                withDistortion.EncodeToPNG());
            File.WriteAllBytes(
                NoImpactDistortionScreenshotPath,
                withoutDistortion.EncodeToPNG());
        }
        finally
        {
            DarkKnightImpactDistortionRuntime.Set(activeData);
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(renderTexture);
            UnityEngine.Object.DestroyImmediate(withDistortion);
            UnityEngine.Object.DestroyImmediate(withoutDistortion);
        }
    }

    static void CaptureCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
            camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
        if (camera == null)
        {
            throw new InvalidOperationException(
                "No camera was available for scorch capture.");
        }

        MeshRenderer renderer =
            scorchVfx.LastSpawnTransform
                .GetComponent<MeshRenderer>();
        const int width = 1280;
        const int height = 720;
        RenderTexture renderTexture =
            RenderTexture.GetTemporary(
                width,
                height,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        float previousFieldOfView = camera.fieldOfView;
        bool previousRendererEnabled = renderer.enabled;
        bool previousImpactFrameRendererState =
            impactFrameRenderer != null &&
            impactFrameRenderer.enabled;
        Texture2D withEffect =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D withoutEffect =
            new(width, height, TextureFormat.RGBA32, false);

        try
        {
            Vector3 forward = scorchVfx.LastSpawnForward;
            Vector3 focus =
                scorchVfx.LastSpawnPosition +
                forward * 5f;
            camera.transform.position =
                focus -
                forward * 5.5f +
                Vector3.up * 10f +
                camera.transform.right * 1.5f;
            camera.transform.rotation = Quaternion.LookRotation(
                focus - camera.transform.position,
                Vector3.up);
            camera.fieldOfView = 42f;
            camera.targetTexture = renderTexture;
            if (impactFrameRenderer != null)
                impactFrameRenderer.enabled = false;

            renderer.enabled = true;
            camera.Render();
            RenderTexture.active = renderTexture;
            withEffect.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withEffect.Apply();

            renderer.enabled = false;
            camera.Render();
            RenderTexture.active = renderTexture;
            withoutEffect.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withoutEffect.Apply();

            Directory.CreateDirectory("Logs");
            File.WriteAllBytes(
                ScreenshotPath,
                withEffect.EncodeToPNG());
            File.WriteAllBytes(
                NoEffectScreenshotPath,
                withoutEffect.EncodeToPNG());

            Color32[] visiblePixels = withEffect.GetPixels32();
            Color32[] hiddenPixels = withoutEffect.GetPixels32();
            changedPixelCount = 0;
            for (int index = 0;
                 index < visiblePixels.Length;
                 index++)
            {
                Color32 visible = visiblePixels[index];
                Color32 hidden = hiddenPixels[index];
                int difference =
                    Mathf.Abs(visible.r - hidden.r) +
                    Mathf.Abs(visible.g - hidden.g) +
                    Mathf.Abs(visible.b - hidden.b);
                if (difference >= 8)
                    changedPixelCount++;
            }
        }
        finally
        {
            if (impactFrameRenderer != null)
            {
                impactFrameRenderer.enabled =
                    previousImpactFrameRendererState;
            }
            renderer.enabled = previousRendererEnabled;
            camera.targetTexture = previousTarget;
            camera.transform.SetPositionAndRotation(
                previousPosition,
                previousRotation);
            camera.fieldOfView = previousFieldOfView;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(renderTexture);
            UnityEngine.Object.DestroyImmediate(withEffect);
            UnityEngine.Object.DestroyImmediate(withoutEffect);
        }
    }

    static void CaptureShockwaveCamera(
        string visiblePath,
        string hiddenPath,
        out int pixelDifference,
        out long differenceEnergy)
    {
        Camera camera = Camera.main;
        if (camera == null)
            camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
        if (camera == null)
        {
            throw new InvalidOperationException(
                "No camera was available for radial-lightning capture.");
        }

        Renderer[] renderers = shockwaveRenderers;
        if (renderers == null || renderers.Length == 0)
        {
            throw new InvalidOperationException(
                "The radial lightning has no renderers to capture.");
        }

        const int width = 1280;
        const int height = 720;
        RenderTexture hdrTexture =
            RenderTexture.GetTemporary(
                width,
                height,
                24,
                RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear);
        RenderTexture readbackTexture =
            RenderTexture.GetTemporary(
                width,
                height,
                0,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        float previousFieldOfView = camera.fieldOfView;
        bool[] previousRendererStates =
            new bool[renderers.Length];
        bool previousImpactFrameRendererState =
            impactFrameRenderer != null &&
            impactFrameRenderer.enabled;
        Texture2D withShockwave =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D withoutShockwave =
            new(width, height, TextureFormat.RGBA32, false);
        pixelDifference = 0;
        differenceEnergy = 0;

        try
        {
            for (int index = 0;
                 index < renderers.Length;
                 index++)
            {
                previousRendererStates[index] =
                    renderers[index].enabled;
            }
            if (impactFrameRenderer != null)
                impactFrameRenderer.enabled = false;

            Vector3 normal =
                scorchVfx.LastImpactAnchorNormal.normalized;
            Vector3 right =
                Vector3.Cross(normal, castForward).normalized;
            float radius = Mathf.Max(
                1f,
                scorchVfx.ShockwaveMaximumRadius);
            Vector3 focus =
                scorchVfx.LastImpactAnchorPosition +
                normal * Mathf.Min(0.8f, radius * 0.1f);
            camera.transform.position =
                focus -
                castForward * (radius * 1.15f + 2f) +
                normal * (radius * 1.25f + 3f) +
                right * radius * 0.25f;
            camera.transform.rotation = Quaternion.LookRotation(
                focus - camera.transform.position,
                normal);
            camera.fieldOfView = 45f;
            camera.targetTexture = hdrTexture;

            camera.Render();
            Graphics.Blit(hdrTexture, readbackTexture);
            RenderTexture.active = readbackTexture;
            withShockwave.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withShockwave.Apply();

            foreach (Renderer renderer in renderers)
                renderer.enabled = false;
            camera.Render();
            Graphics.Blit(hdrTexture, readbackTexture);
            RenderTexture.active = readbackTexture;
            withoutShockwave.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            withoutShockwave.Apply();

            Directory.CreateDirectory("Logs");
            File.WriteAllBytes(
                visiblePath,
                withShockwave.EncodeToPNG());
            File.WriteAllBytes(
                hiddenPath,
                withoutShockwave.EncodeToPNG());

            Color32[] visiblePixels =
                withShockwave.GetPixels32();
            Color32[] hiddenPixels =
                withoutShockwave.GetPixels32();
            for (int index = 0;
                 index < visiblePixels.Length;
                 index++)
            {
                Color32 visible = visiblePixels[index];
                Color32 hidden = hiddenPixels[index];
                int difference =
                    Mathf.Abs(visible.r - hidden.r) +
                    Mathf.Abs(visible.g - hidden.g) +
                    Mathf.Abs(visible.b - hidden.b);
                differenceEnergy += difference;
                if (difference >= 8)
                    pixelDifference++;
            }
        }
        finally
        {
            if (impactFrameRenderer != null)
            {
                impactFrameRenderer.enabled =
                    previousImpactFrameRendererState;
            }
            for (int index = 0;
                 index < renderers.Length;
                 index++)
            {
                if (renderers[index] != null)
                {
                    renderers[index].enabled =
                        previousRendererStates[index];
                }
            }
            camera.targetTexture = previousTarget;
            camera.transform.SetPositionAndRotation(
                previousPosition,
                previousRotation);
            camera.fieldOfView = previousFieldOfView;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(readbackTexture);
            RenderTexture.ReleaseTemporary(hdrTexture);
            UnityEngine.Object.DestroyImmediate(withShockwave);
            UnityEngine.Object.DestroyImmediate(withoutShockwave);
        }
    }

    static void WriteSuccessReport()
    {
        Directory.CreateDirectory("Logs");
        string[] lines =
        {
            "Result=PASS",
            "ValidationMethod=JumpAttack2GroundScorchRadialImpactFrameV9",
            "Input=E",
            "AttackIndex=2",
            "ImpactFrame=" + scorchVfx.ImpactFrame,
            "ImpactTimeSeconds=" + Format(scorchVfx.ImpactTime),
            "ForwardLengthMeters=" +
            Format(scorchVfx.ForwardLength),
            "MeasuredMeshLengthMeters=" + Format(measuredLength),
            "MeasuredMeshWidthMeters=" + Format(measuredWidth),
            "MeasuredLateralOffsetMeters=" +
            Format(measuredLateralOffset),
            "MeasuredScorchAnchorOffsetMeters=" +
            Format(measuredAnchorOffset),
            "SpawnCount=1",
            "ShockwaveSpawnCount=1",
            "ShockwaveStartRadiusMeters=" +
            Format(scorchVfx.ShockwaveRadius),
            "ShockwaveMaximumRadiusMeters=" +
            Format(scorchVfx.ShockwaveMaximumRadius),
            "MinimumObservedShockwaveRadiusMeters=" +
            Format(minimumShockwaveRadius),
            "MaximumObservedShockwaveRadiusMeters=" +
            Format(maximumShockwaveRadius),
            "MeasuredShockwaveRadiusMeters=" +
            Format(measuredShockwaveMaximumRadius),
            "MeasuredShockwaveHeightMeters=" +
            Format(measuredShockwaveHeight),
            "MeasuredShockwaveAnchorOffsetMeters=" +
            Format(measuredShockwaveAnchorOffset),
            "ShockwaveGrowthSeconds=" +
            Format(scorchVfx.ShockwaveGrowthDuration),
            "ShockwaveHoldSeconds=" +
            Format(scorchVfx.ShockwaveHoldDuration),
            "ShockwaveFadeSeconds=" +
            Format(scorchVfx.ShockwaveFadeDuration),
            "ShockwaveVertices=" + shockwaveVertexCount,
            "ShockwaveTriangles=" + shockwaveTriangleCount,
            "ShockwavePeakChangedPixels=" +
            shockwavePeakChangedPixelCount,
            "ShockwaveFadeChangedPixels=" +
            shockwaveFadeChangedPixelCount,
            "ShockwavePeakDifferenceEnergy=" +
            shockwavePeakDifferenceEnergy,
            "ShockwaveFadeDifferenceEnergy=" +
            shockwaveFadeDifferenceEnergy,
            "ShockwaveInitialOpacity=" +
            Format(shockwaveInitialOpacity),
            "ShockwavePeakOpacity=" +
            Format(shockwavePeakOpacity),
            "ShockwaveFadeOpacity=" +
            Format(shockwaveFadeOpacity),
            "ShockwaveFadeEnergyRatio=" +
            Format(
                shockwavePeakDifferenceEnergy > 0
                    ? (float)shockwaveFadeDifferenceEnergy /
                      shockwavePeakDifferenceEnergy
                    : 0f),
            "ImpactScreenPulseCount=1",
            "SolidWhiteFallbackMaximumOpacity=" +
            Format(maximumScreenFlashOpacity),
            "ScreenFlashPeakOpacity=" +
            Format(scorchVfx.ScreenFlashPeakOpacity),
            "MaximumObservedScreenFlashOpacity=" +
            Format(maximumScreenFlashOpacity),
            "MaximumObservedBloomPulseWeight=" +
            Format(maximumBloomPulseWeight),
            "ScreenFlashAttackSeconds=" +
            Format(scorchVfx.ScreenFlashAttackDuration),
            "ScreenFlashHoldSeconds=" +
            Format(scorchVfx.ScreenFlashHoldDuration),
            "ScreenFlashFadeSeconds=" +
            Format(scorchVfx.ScreenFlashFadeDuration),
            "BloomPulseIntensity=" +
            Format(scorchVfx.BloomPulseIntensity),
            "BloomPulseHoldSeconds=" +
            Format(scorchVfx.BloomPulseHoldDuration),
            "BloomPulseFadeSeconds=" +
            Format(scorchVfx.BloomPulseFadeDuration),
            "SceneGlobalBloomBaseline=" +
            Format(sceneGlobalBloomIntensity),
            "SceneGlobalVolumeUnchanged=PASS",
            "ImpactScreenPulseReturnedToIdle=PASS",
            "ImpactScreenPulseWebGLSafe=PASS",
            "ImpactFramePulseCount=1",
            "ImpactFrameDurationSeconds=" +
            Format(scorchVfx.ImpactFrameDuration),
            "ImpactFrameBillboardWorldSize=" +
            Format(scorchVfx.ImpactFrameBillboardWorldSize),
            "ImpactFrameProjectedFieldScale=" +
            Format(scorchVfx.ImpactFrameFieldScale),
            "ImpactFrameMaximumProgress=" +
            Format(maximumImpactFrameProgress),
            "ImpactFrameMaximumOpacity=" +
            Format(maximumImpactFrameOpacity),
            "ImpactFrameChangedPixels=" +
            impactFrameChangedPixelCount,
            "ImpactFrameChangedPixelRatio=" +
            Format(impactFrameChangedPixelRatio),
            "ImpactFrameDifferenceRange=" +
            Format(impactFrameDifferenceRange),
            "ImpactFrameDifferenceStdDev=" +
            Format(impactFrameDifferenceStandardDeviation),
            "ImpactFrameNeighbourDifference=" +
            Format(impactFrameNeighbourDifference),
            "ImpactFrameSilhouetteJitterChangedPixels=" +
            impactFrameSilhouetteJitterChangedPixelCount,
            "ImpactFrameSilhouetteJitterDifferenceEnergy=" +
            impactFrameSilhouetteJitterDifferenceEnergy,
            "ImpactFrameViewportCenter=" +
            Format(impactFrameViewportCenter),
            "ExpectedImpactFrameViewportCenter=" +
            Format(expectedImpactFrameViewportCenter),
            "ImpactFrameViewportCenterError=" +
            Format(impactFrameViewportCenterError),
            "ImpactFrameMaterialCenterMaximumError=" +
            Format(maximumImpactFrameMaterialCenterError),
            "ImpactFrameAspect=" +
            Format(impactFrameAspect),
            "ExpectedImpactFrameAspect=" +
            Format(expectedImpactFrameAspect),
            "ImpactFrameAspectError=" +
            Format(impactFrameAspectError),
            "ImpactFrameMaterialAspectMaximumError=" +
            Format(maximumImpactFrameMaterialAspectError),
            "ImpactFrameWorldPosition=" +
            Format(scorchVfx.ImpactFrameWorldPosition),
            "ImpactFrameWorldPositionCenter=PASS",
            "ImpactFrameSwordContact=PASS",
            "ImpactFrameShaderDynamicCenter=PASS",
            "ImpactFrameShaderAspectCorrected=PASS",
            "ImpactFrameSharedSilhouetteNoise=PASS",
            "ImpactFrameShaderWebGLSafe=PASS",
            "ImpactFrameReturnedToPool=PASS",
            "ImpactDistortionPulseCount=1",
            "ImpactDistortionDelaySeconds=" +
            Format(scorchVfx.ImpactDistortionDelay),
            "ImpactDistortionDurationSeconds=" +
            Format(scorchVfx.ImpactDistortionDuration),
            "ImpactDistortionMaximumRadiusMeters=" +
            Format(scorchVfx.ImpactDistortionMaximumRadius),
            "ImpactDistortionMaximumProgress=" +
            Format(maximumImpactDistortionProgress),
            "ImpactDistortionMaximumCenterError=" +
            Format(maximumImpactDistortionCenterError),
            "ImpactDistortionChangedPixels=" +
            impactDistortionChangedPixelCount,
            "ImpactDistortionDifferenceEnergy=" +
            impactDistortionDifferenceEnergy,
            "ImpactDistortionRendererFeature=PASS",
            "ImpactDistortionRadialCenter=PASS",
            "ImpactDistortionReturnedToIdle=PASS",
            "WorldSpaceFixed=PASS",
            "ShockwaveReturnedToPool=PASS",
            "ChangedPixels=" + changedPixelCount,
            "Screenshot=" + ScreenshotPath,
            "ShockwavePeakScreenshot=" +
            ShockwavePeakScreenshotPath,
            "ShockwavePeakNoShockwaveScreenshot=" +
            NoShockwavePeakScreenshotPath,
            "ShockwaveFadeScreenshot=" +
            ShockwaveFadeScreenshotPath,
            "ShockwaveFadeNoShockwaveScreenshot=" +
            NoShockwaveFadeScreenshotPath,
            "ImpactFrameScreenshot=" +
            ImpactFrameScreenshotPath,
            "ImpactFrameNoSilhouetteJitterScreenshot=" +
            ImpactFrameNoSilhouetteJitterScreenshotPath,
            "ImpactFrameEarlyScreenshot=" +
            ImpactFrameEarlyScreenshotPath,
            "ImpactFrameLateScreenshot=" +
            ImpactFrameLateScreenshotPath,
            "ImpactFrameNoOverlayScreenshot=" +
            NoImpactFrameScreenshotPath,
            "ImpactDistortionScreenshot=" +
            ImpactDistortionScreenshotPath,
            "ImpactDistortionNoEffectScreenshot=" +
            NoImpactDistortionScreenshotPath
        };
        File.WriteAllLines(ReportPath, lines);
        Debug.Log(
            "NAN2026_GROUND_SCORCH_VALIDATION: PASS - " +
            string.Join(" | ", lines));
    }

    static void WriteFailureReport(Exception exception)
    {
        Directory.CreateDirectory("Logs");
        File.WriteAllLines(
            ReportPath,
            new[]
            {
                "Result=FAIL",
                "ValidationMethod=JumpAttack2GroundScorchRadialImpactFrameV9",
                "Exception=" +
                exception.GetType().Name +
                ": " +
                exception.Message,
                "SpawnCount=" +
                (scorchVfx != null ? scorchVfx.SpawnCount : -1),
                "ActiveScorches=" +
                (scorchVfx != null
                    ? scorchVfx.ActiveScorchCount
                    : -1),
                "ShockwaveSpawnCount=" +
                (scorchVfx != null
                    ? scorchVfx.ShockwaveSpawnCount
                    : -1),
                "ActiveShockwaves=" +
                (scorchVfx != null
                    ? scorchVfx.ActiveShockwaveCount
                    : -1),
                "MeasuredScorchLengthMeters=" +
                Format(measuredLength),
                "MeasuredScorchWidthMeters=" +
                Format(measuredWidth),
                "MeasuredScorchLateralOffsetMeters=" +
                Format(measuredLateralOffset),
                "SawPreImpactSilence=" + sawPreImpactSilence,
                "SawShockwaveGrowth=" + sawShockwaveGrowth,
                "SawShockwaveMaximumRadius=" +
                sawShockwaveMaximumRadius,
                "SawShockwaveReturnToPool=" +
                sawShockwaveReturnToPool,
                "WorldFixedProbePassed=" +
                worldFixedProbePassed,
                "ShockwavePeakCaptured=" +
                shockwavePeakCaptured,
                "ShockwaveFadeCaptured=" +
                shockwaveFadeCaptured,
                "ShockwavePeakChangedPixels=" +
                shockwavePeakChangedPixelCount,
                "ShockwaveFadeChangedPixels=" +
                shockwaveFadeChangedPixelCount,
                "ShockwavePeakDifferenceEnergy=" +
                shockwavePeakDifferenceEnergy,
                "ShockwaveFadeDifferenceEnergy=" +
                shockwaveFadeDifferenceEnergy,
                "ShockwaveInitialOpacity=" +
                Format(shockwaveInitialOpacity),
                "ShockwavePeakOpacity=" +
                Format(shockwavePeakOpacity),
                "ShockwaveFadeOpacity=" +
                Format(shockwaveFadeOpacity),
                "ImpactScreenPulseCount=" +
                (scorchVfx != null
                    ? scorchVfx.ImpactScreenPulseCount
                    : -1),
                "ImpactScreenPulseActive=" +
                (scorchVfx != null &&
                 scorchVfx.IsImpactScreenPulseActive),
                "MaximumScreenFlashOpacity=" +
                Format(maximumScreenFlashOpacity),
                "MaximumBloomPulseWeight=" +
                Format(maximumBloomPulseWeight),
                "SawImpactScreenPulseActive=" +
                sawImpactScreenPulseActive,
                "SawScreenFlashFade=" +
                sawScreenFlashFade,
                "SawBloomPulseFade=" +
                sawBloomPulseFade,
                "SawImpactScreenPulseReturnToIdle=" +
                sawImpactScreenPulseReturnToIdle,
                "ImpactScreenPulseWebGLSafe=" +
                impactScreenPulseWebGlSafe,
                "ImpactFramePulseCount=" +
                (scorchVfx != null
                    ? scorchVfx.ImpactFramePulseCount
                    : -1),
                "ImpactFrameActive=" +
                (scorchVfx != null &&
                 scorchVfx.IsImpactFrameActive),
                "ImpactFrameMaximumProgress=" +
                Format(maximumImpactFrameProgress),
                "ImpactFrameMaximumOpacity=" +
                Format(maximumImpactFrameOpacity),
                "SawImpactFrameProgress=" +
                sawImpactFrameProgress,
                "SawImpactFrameFade=" +
                sawImpactFrameFade,
                "SawImpactFrameReturnToPool=" +
                sawImpactFrameReturnToPool,
                "ImpactFrameShaderWebGLSafe=" +
                impactFrameShaderWebGlSafe,
                "ImpactFrameScreenshotCaptured=" +
                impactFrameScreenshotCaptured,
                "ImpactFramePhaseScreenshotsCaptured=" +
                impactFramePhaseScreenshotsCaptured,
                "ImpactFrameChangedPixels=" +
                impactFrameChangedPixelCount,
                "ImpactFrameChangedPixelRatio=" +
                Format(impactFrameChangedPixelRatio),
                "ImpactFrameDifferenceRange=" +
                Format(impactFrameDifferenceRange),
                "ImpactFrameDifferenceStdDev=" +
                Format(
                    impactFrameDifferenceStandardDeviation),
                "ImpactFrameNeighbourDifference=" +
                Format(impactFrameNeighbourDifference),
                "ImpactFrameSilhouetteJitterChangedPixels=" +
                impactFrameSilhouetteJitterChangedPixelCount,
                "ImpactFrameSilhouetteJitterDifferenceEnergy=" +
                impactFrameSilhouetteJitterDifferenceEnergy,
                "ImpactFrameViewportCenter=" +
                Format(impactFrameViewportCenter),
                "ExpectedImpactFrameViewportCenter=" +
                Format(expectedImpactFrameViewportCenter),
                "ImpactFrameViewportCenterError=" +
                Format(impactFrameViewportCenterError),
                "ImpactFrameMaterialCenterMaximumError=" +
                Format(maximumImpactFrameMaterialCenterError),
                "ImpactFrameAspect=" +
                Format(impactFrameAspect),
                "ExpectedImpactFrameAspect=" +
                Format(expectedImpactFrameAspect),
                "ImpactFrameAspectError=" +
                Format(impactFrameAspectError),
                "ImpactFrameMaterialAspectMaximumError=" +
                Format(maximumImpactFrameMaterialAspectError),
                "ImpactFrameWorldPosition=" +
                (scorchVfx != null
                    ? Format(scorchVfx.ImpactFrameWorldPosition)
                    : "unavailable"),
                "ImpactFrameWorldPositionCenterValidated=" +
                impactFrameWorldPositionCenterValidated,
                "ImpactFrameAspectValidated=" +
                impactFrameAspectValidated,
                "ImpactFrameSwordContactValidated=" +
                impactFrameSwordContactValidated,
                "ImpactFrameShaderUsesDynamicCenter=" +
                impactFrameShaderUsesDynamicCenter,
                "ImpactFrameShaderUsesAspect=" +
                impactFrameShaderUsesAspect,
                "ImpactDistortionPulseCount=" +
                (scorchVfx != null
                    ? scorchVfx.ImpactDistortionPulseCount
                    : -1),
                "ImpactDistortionPending=" +
                (scorchVfx != null &&
                 scorchVfx.IsImpactDistortionPending),
                "ImpactDistortionActive=" +
                (scorchVfx != null &&
                 scorchVfx.IsImpactDistortionActive),
                "SawImpactDistortionDelay=" +
                sawImpactDistortionDelay,
                "SawImpactDistortionActive=" +
                sawImpactDistortionActive,
                "SawImpactDistortionProgress=" +
                sawImpactDistortionProgress,
                "SawImpactDistortionReturnToIdle=" +
                sawImpactDistortionReturnToIdle,
                "ImpactDistortionScreenshotCaptured=" +
                impactDistortionScreenshotCaptured,
                "ImpactDistortionChangedPixels=" +
                impactDistortionChangedPixelCount,
                "ImpactDistortionDifferenceEnergy=" +
                impactDistortionDifferenceEnergy,
                "ImpactDistortionMaximumCenterError=" +
                Format(maximumImpactDistortionCenterError),
                "ScreenshotCaptured=" + screenshotCaptured,
                "ChangedPixels=" + changedPixelCount
            });
        Debug.LogException(exception);
    }

    static void Cleanup()
    {
        if (worldFixedProbePending && player != null)
        {
            player.transform.position =
                playerPositionBeforeWorldFixedProbe;
            Physics.SyncTransforms();
            worldFixedProbePending = false;
        }

        if (playerController != null)
        {
            playerController.SetEditorMovementOverride(null);
            playerController.SetEditorAimDirectionOverride(null);
            playerController.SetEditorRunningOverride(null);
        }
        if (captureDeltaTimeOverridden)
        {
            Time.captureDeltaTime = previousCaptureDeltaTime;
            captureDeltaTimeOverridden = false;
        }

        if (File.Exists(RequestPath))
            File.Delete(RequestPath);
        EditorApplication.update -= Tick;
    }

    static void FinishValidation(int exitCode)
    {
        EditorApplication.isPaused = false;
        if (Application.isBatchMode)
        {
            EditorApplication.Exit(exitCode);
            return;
        }

        EditorApplication.isPlaying = false;
    }

    static void SetStage(Stage nextStage)
    {
        stage = nextStage;
        stageStartedFrame = Time.frameCount;
        stageStartedRealtime = Time.realtimeSinceStartup;
    }

    static int FramesInStage =>
        Time.frameCount - stageStartedFrame;
    static float SecondsInStage =>
        Time.realtimeSinceStartup - stageStartedRealtime;

    static string Format(float value)
    {
        return value.ToString(
            "0.000",
            CultureInfo.InvariantCulture);
    }

    static string Format(Vector2 value)
    {
        return Format(value.x) + "," + Format(value.y);
    }

    static bool IsFinite(Vector2 value)
    {
        return
            !float.IsNaN(value.x) &&
            !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) &&
            !float.IsInfinity(value.y);
    }

    static bool IsFinite(Vector3 value)
    {
        return
            !float.IsNaN(value.x) &&
            !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) &&
            !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) &&
            !float.IsInfinity(value.z);
    }
}
