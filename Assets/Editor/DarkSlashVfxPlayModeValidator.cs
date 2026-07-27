using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class DarkSlashVfxPlayModeValidator
{
    const string RequestPath =
        "Library/DarkSlashVfxValidation.request";
    const string ReturnScenePath =
        "Library/DarkSlashVfxValidation.return-scene";
    const string ReportPath =
        "Logs/DarkSlashVfxValidation.txt";
    const string ScreenshotPath =
        "Logs/DarkSlashVfx.png";
    const string NoRibbonScreenshotPath =
        "Logs/DarkSlashVfxNoRibbon.png";
    const string GameplayScreenshotPath =
        "Logs/DarkSlashVfxGameplay.png";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const int InitializationFrames = 30;
    const int ExpectedRibbonTessellation = 16;
    const float RecoverySeconds = 1.35f;
    const float StartTimeoutSeconds = 2f;
    const float EndTimeoutSeconds = 7f;

    enum Stage
    {
        Initialize,
        WaitStart,
        Observe,
        WaitRepeatStart,
        ObserveRepeat,
        Recover,
        WaitUnsupportedStart,
        ObserveUnsupported
    }

    static Stage stage;
    static int stageStartedFrame;
    static float stageStartedRealtime;
    static int lastObservedFrame;
    static WebGLTestPlayerController playerController;
    static MannyMarkerSyncedLocomotion animationGraph;
    static DarkKnightDarkSlashVfx darkSlashVfx;
    static ParticleSystem[] particleSystems;
    static MeshFilter ribbonMeshFilter;
    static MeshRenderer ribbonMeshRenderer;
    static Mesh ribbonMesh;
    static bool sawSlashTrail;
    static bool sawFirstSlashWindow;
    static bool sawSecondSlashWindow;
    static bool sawSilentSlashGap;
    static bool sawIndependentRibbonSegments;
    static bool disabledParticlesStayedSilent;
    static bool screenshotCaptured;
    static bool secondaryAttacksStayedSilent;
    static bool repeatAttackQueued;
    static bool repeatAttackRestarted;
    static bool repeatVfxReset;
    static int unsupportedAttackIndex;
    static int maximumRibbonSamples;
    static int maximumRibbonSampleSerial;
    static int maximumRibbonVertices;
    static int maximumRibbonTriangles;
    static float maximumRibbonStep;
    static float maximumAcceptedRibbonSampleStep;
    static float maximumAcceptedRibbonAngularStep;
    static float maximumAdaptiveArcChordDeviation;
    static int maximumAdaptiveRibbonSubdivisions;
    static int maximumArcInterpolatedSubdivisions;
    static float minimumRibbonWidth;
    static float maximumRibbonWidth;
    static bool sawRibbonWidthTaper;
    static float minimumRibbonAgeU;
    static float maximumRibbonAgeU;
    static bool sawRibbonAgeGradient;
    static bool sawIndependentRibbonUvChannels;
    static bool hasRibbonAgeAnchor;
    static float ribbonAgeAnchorSpatialU;
    static float previousRibbonAgeAnchorU;
    static int ribbonAgeAdvanceMatches;
    static float latestSlashEmissionElapsed;
    static int ribbonPixelDifference;
    static int ribbonMeshInstanceId;
    static int ribbonMaterialInstanceId;
    static int ribbonSerialBeforeUnsupported;
    static float previousObservedAttackNormalized;
    static readonly List<Vector3> MeshVertices = new(256);
    static readonly List<Vector2> MeshUvs = new(256);
    static readonly List<Vector2> MeshAgeUvs = new(256);
    static readonly List<Color32> MeshColors = new(256);
    static readonly List<int> MeshIndices = new(512);

    static DarkSlashVfxPlayModeValidator()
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

    [MenuItem("Tools/NAN2026/Validate Dark Slash VFX")]
    public static void RequestValidation()
    {
        if (!Application.isBatchMode)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning(
                    "Exit Play Mode before starting Dark Slash VFX " +
                    "validation.");
                return;
            }

            if (!EditorSceneManager
                .SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            string currentScenePath =
                SceneManager.GetActiveScene().path;
            if (!string.IsNullOrEmpty(currentScenePath) &&
                currentScenePath != ScenePath)
            {
                Directory.CreateDirectory("Library");
                File.WriteAllText(
                    ReturnScenePath,
                    currentScenePath);
            }
            else if (File.Exists(ReturnScenePath))
            {
                File.Delete(ReturnScenePath);
            }
        }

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
        if (stateChange == PlayModeStateChange.EnteredEditMode)
            RestoreSceneAfterManualValidation();

        if (!File.Exists(RequestPath))
            return;

        if (stateChange == PlayModeStateChange.EnteredPlayMode)
            TryStart();
    }

    static void RestoreSceneAfterManualValidation()
    {
        if (Application.isBatchMode ||
            !File.Exists(ReturnScenePath))
        {
            return;
        }

        string returnScene =
            File.ReadAllText(ReturnScenePath).Trim();
        File.Delete(ReturnScenePath);
        if (string.IsNullOrEmpty(returnScene) ||
            !File.Exists(returnScene) ||
            SceneManager.GetActiveScene().path == returnScene)
        {
            return;
        }

        EditorSceneManager.OpenScene(
            returnScene,
            OpenSceneMode.Single);
    }

    static void ResetState()
    {
        stage = Stage.Initialize;
        stageStartedFrame = Time.frameCount;
        stageStartedRealtime = Time.realtimeSinceStartup;
        lastObservedFrame = -1;
        playerController = null;
        animationGraph = null;
        darkSlashVfx = null;
        particleSystems = Array.Empty<ParticleSystem>();
        ribbonMeshFilter = null;
        ribbonMeshRenderer = null;
        ribbonMesh = null;
        sawSlashTrail = false;
        sawFirstSlashWindow = false;
        sawSecondSlashWindow = false;
        sawSilentSlashGap = false;
        sawIndependentRibbonSegments = false;
        disabledParticlesStayedSilent = true;
        screenshotCaptured = false;
        secondaryAttacksStayedSilent = false;
        repeatAttackQueued = false;
        repeatAttackRestarted = false;
        repeatVfxReset = false;
        unsupportedAttackIndex = -1;
        maximumRibbonSamples = 0;
        maximumRibbonSampleSerial = 0;
        maximumRibbonVertices = 0;
        maximumRibbonTriangles = 0;
        maximumRibbonStep = 0f;
        maximumAcceptedRibbonSampleStep = 0f;
        maximumAcceptedRibbonAngularStep = 0f;
        maximumAdaptiveArcChordDeviation = 0f;
        maximumAdaptiveRibbonSubdivisions = 0;
        maximumArcInterpolatedSubdivisions = 0;
        minimumRibbonWidth = float.PositiveInfinity;
        maximumRibbonWidth = 0f;
        sawRibbonWidthTaper = false;
        minimumRibbonAgeU = float.PositiveInfinity;
        maximumRibbonAgeU = 0f;
        sawRibbonAgeGradient = false;
        sawIndependentRibbonUvChannels = false;
        hasRibbonAgeAnchor = false;
        ribbonAgeAnchorSpatialU = 0f;
        previousRibbonAgeAnchorU = 0f;
        ribbonAgeAdvanceMatches = 0;
        latestSlashEmissionElapsed = 0f;
        ribbonPixelDifference = 0;
        ribbonMeshInstanceId = 0;
        ribbonMaterialInstanceId = 0;
        ribbonSerialBeforeUnsupported = 0;
        previousObservedAttackNormalized = 0f;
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
                case Stage.Observe:
                    ObserveAttack();
                    break;
                case Stage.WaitRepeatStart:
                    WaitForRepeatAttackStart();
                    break;
                case Stage.ObserveRepeat:
                    ObserveRepeatAttack();
                    break;
                case Stage.Recover:
                    Recover();
                    break;
                case Stage.WaitUnsupportedStart:
                    WaitForUnsupportedAttackStart();
                    break;
                case Stage.ObserveUnsupported:
                    ObserveUnsupportedAttack();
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

        GameObject player = GameObject.Find("Basic Character");
        playerController =
            player != null
                ? player.GetComponent<WebGLTestPlayerController>()
                : null;
        animationGraph =
            playerController != null
                ? playerController.MarkerSyncedLocomotion
                : null;
        darkSlashVfx =
            animationGraph != null
                ? animationGraph
                    .GetComponent<DarkKnightDarkSlashVfx>()
                : null;
        Transform runtimeRoot =
            animationGraph != null
                ? animationGraph.transform.Find("DarkSwordVFX")
                : null;
        particleSystems =
            runtimeRoot != null
                ? runtimeRoot
                    .GetComponentsInChildren<ParticleSystem>(true)
                : Array.Empty<ParticleSystem>();
        MeshFilter[] meshFilters =
            runtimeRoot != null
                ? runtimeRoot
                    .GetComponentsInChildren<MeshFilter>(true)
                : Array.Empty<MeshFilter>();
        MeshRenderer[] meshRenderers =
            runtimeRoot != null
                ? runtimeRoot
                    .GetComponentsInChildren<MeshRenderer>(true)
                : Array.Empty<MeshRenderer>();
        ribbonMeshFilter =
            meshFilters.Length == 1
                ? meshFilters[0]
                : null;
        ribbonMeshRenderer =
            meshRenderers.Length == 1
                ? meshRenderers[0]
                : null;
        ribbonMesh =
            ribbonMeshFilter != null
                ? ribbonMeshFilter.sharedMesh
                : null;

        if (playerController == null ||
            animationGraph == null ||
            darkSlashVfx == null ||
            !darkSlashVfx.IsRuntimeReady ||
            darkSlashVfx.SwordTransform == null)
        {
            throw new InvalidOperationException(
                "The player Dark Slash VFX runtime was not initialized.");
        }

        if (runtimeRoot == null ||
            particleSystems.Length != 3 ||
            particleSystems.Any(system => system == null) ||
            particleSystems.Any(system => system.trails.enabled))
        {
            throw new InvalidOperationException(
                "DarkSwordVFX must contain exactly three non-ribbon " +
                "Shuriken systems.");
        }

        if (meshFilters.Length != 1 ||
            meshRenderers.Length != 1 ||
            ribbonMesh == null ||
            ribbonMesh != darkSlashVfx.RibbonMesh ||
            ribbonMeshRenderer !=
            darkSlashVfx.RibbonMeshRenderer ||
            runtimeRoot.GetComponentsInChildren<LineRenderer>(true)
                .Length != 0 ||
            runtimeRoot.GetComponentsInChildren<TrailRenderer>(true)
                .Length != 0)
        {
            throw new InvalidOperationException(
                "DarkSwordVFX must contain one custom sword-sweep mesh " +
                "and no LineRenderer or TrailRenderer.");
        }

        if (runtimeRoot
            .GetComponentsInChildren<AudioSource>(true)
            .Length != 0)
        {
            throw new InvalidOperationException(
                "DarkSwordVFX unexpectedly contains an AudioSource.");
        }

        ValidateSourceParticleConfiguration();

        if (darkSlashVfx.IsSwordDarkEnabled ||
            darkSlashVfx.IsSlashEmberEnabled)
        {
            throw new InvalidOperationException(
                "SwordDark and SlashEmber must remain disabled while " +
                "validating the ribbon-only effect.");
        }

        if (darkSlashVfx.IsEffectActive ||
            darkSlashVfx.IsSwordAuraEmitting ||
            darkSlashVfx.IsSlashTrailEmitting ||
            TotalParticleCount != 0 ||
            darkSlashVfx.ActiveRibbonSampleCount != 0 ||
            ribbonMesh.vertexCount != 0 ||
            ribbonMeshRenderer.enabled)
        {
            throw new InvalidOperationException(
                "Dark Slash VFX emitted while the player was idle.");
        }

        ribbonMeshInstanceId = ribbonMesh.GetInstanceID();
        Material ribbonMaterial =
            ribbonMeshRenderer.sharedMaterial;
        if (ribbonMaterial == null)
        {
            throw new InvalidOperationException(
                "The custom sword-sweep mesh has no material.");
        }
        Texture mainRibbonTexture =
            ribbonMaterial.GetTexture("_MainTex");
        Texture secondaryRibbonTexture =
            ribbonMaterial.GetTexture("_SecondaryTex");
        Texture colorCurveLut =
            ribbonMaterial.GetTexture("_ColorCurveLut");
        Texture2D colorCurveTexture =
            colorCurveLut as Texture2D;
        if (ribbonMaterial.shader == null ||
            ribbonMaterial.shader.name !=
                "NAN2026/VFX/Dark Slash Trail" ||
            !ribbonMaterial.HasProperty("_MeshRibbon") ||
            ribbonMaterial.GetFloat("_MeshRibbon") < 0.5f ||
            mainRibbonTexture == null ||
            secondaryRibbonTexture == null ||
            colorCurveTexture == null ||
            mainRibbonTexture.wrapModeU != TextureWrapMode.Clamp ||
            mainRibbonTexture.wrapModeV != TextureWrapMode.Clamp ||
            secondaryRibbonTexture.wrapModeU !=
                TextureWrapMode.Clamp ||
            secondaryRibbonTexture.wrapModeV !=
                TextureWrapMode.Clamp ||
            colorCurveLut.width != 256 ||
            colorCurveLut.height != 1 ||
            colorCurveLut.mipmapCount != 1 ||
            colorCurveTexture.format != TextureFormat.RGBAHalf ||
            colorCurveLut.wrapModeU != TextureWrapMode.Clamp ||
            colorCurveLut.wrapModeV != TextureWrapMode.Clamp ||
            colorCurveLut.filterMode != FilterMode.Bilinear ||
            (SystemInfo.SupportsTextureFormat(
                 TextureFormat.RGBAHalf) &&
             ribbonMaterial.GetFloat("_UseColorCurveLut") < 0.5f) ||
            Mathf.RoundToInt(
                ribbonMaterial.GetFloat("_SrcBlend")) !=
                (int)UnityEngine.Rendering.BlendMode.SrcAlpha ||
            Mathf.RoundToInt(
                ribbonMaterial.GetFloat("_DstBlend")) !=
                (int)UnityEngine.Rendering.BlendMode
                    .OneMinusSrcAlpha)
        {
            throw new InvalidOperationException(
                "The mesh ribbon material does not use the original " +
                "HDR color curve and translucent blend.");
        }
        ribbonMaterialInstanceId =
            ribbonMaterial.GetInstanceID();

        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorRunningOverride(false);
        playerController.SetEditorAimDirectionOverride(
            player.transform.forward);
        playerController.RequestEditorAttack(0);
        SetStage(Stage.WaitStart);
    }

    static void WaitForAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            if (SecondsInStage > StartTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "The left-click primary attack did not start.");
            }

            return;
        }

        if (!animationGraph.IsAttacking ||
            animationGraph.CurrentAttackIndex != 0 ||
            darkSlashVfx.CurrentAttackIndex != 0)
        {
            throw new InvalidOperationException(
                "The VFX attached to the wrong attack.");
        }

        SetStage(Stage.Observe);
        previousObservedAttackNormalized =
            darkSlashVfx.CurrentAttackNormalizedTime;
    }

    static void ObserveAttack()
    {
        if (!playerController.IsAttacking)
        {
            ValidateObservedAttack();
            SetStage(
                repeatAttackQueued
                    ? Stage.WaitRepeatStart
                    : Stage.Recover);
            return;
        }

        if (SecondsInStage > EndTimeoutSeconds)
        {
            throw new InvalidOperationException(
                "The primary attack did not finish.");
        }

        float elapsed =
            darkSlashVfx.CurrentAttackElapsedTime;
        float normalized =
            darkSlashVfx.CurrentAttackNormalizedTime;
        if (darkSlashVfx.IsSwordAuraEmitting ||
            TotalParticleCount != 0)
        {
            disabledParticlesStayedSilent = false;
            throw new InvalidOperationException(
                "A disabled SwordDark or SlashEmber particle system " +
                "emitted during the ribbon-only attack.");
        }

        if (darkSlashVfx.IsSlashTrailEmitting)
        {
            sawSlashTrail = true;
            if (elapsed >=
                    darkSlashVfx.FirstSlashStartTime - 0.02f &&
                elapsed <=
                    darkSlashVfx.FirstSlashEndTime + 0.02f)
            {
                sawFirstSlashWindow = true;
            }
            if (elapsed >=
                    darkSlashVfx.SecondSlashStartTime - 0.02f &&
                elapsed <=
                    darkSlashVfx.SecondSlashEndTime + 0.02f)
            {
                sawSecondSlashWindow = true;
            }
        }
        latestSlashEmissionElapsed =
            Mathf.Max(
                latestSlashEmissionElapsed,
                darkSlashVfx.LastSlashEmissionAttackTime);

        if (elapsed >
                darkSlashVfx.FirstSlashEndTime + 0.02f &&
            elapsed <
                darkSlashVfx.SecondSlashStartTime - 0.02f)
        {
            if (darkSlashVfx.IsSlashTrailEmitting)
            {
                throw new InvalidOperationException(
                    "SlashTrail emitted in the gap between the two " +
                    "attack swings.");
            }

            sawSilentSlashGap = true;
        }

        if (elapsed >
            darkSlashVfx.SlashTrailEndTime + 0.04f)
        {
            if (darkSlashVfx.IsSlashTrailEmitting)
            {
                throw new InvalidOperationException(
                    "SlashTrail kept emitting after its source window.");
            }
        }

        maximumRibbonSamples =
            Mathf.Max(
                maximumRibbonSamples,
                darkSlashVfx.ActiveRibbonSampleCount);
        maximumRibbonSampleSerial =
            Mathf.Max(
                maximumRibbonSampleSerial,
                darkSlashVfx.RibbonSampleSerial);
        maximumRibbonVertices =
            Mathf.Max(
                maximumRibbonVertices,
                darkSlashVfx.ActiveRibbonVertexCount);
        maximumRibbonTriangles =
            Mathf.Max(
                maximumRibbonTriangles,
                darkSlashVfx.ActiveRibbonTriangleCount);
        ObserveRibbonInterpolationDiagnostics();
        ValidateBladeAnchors();
        ValidateRibbonMesh();

        if (!screenshotCaptured &&
            elapsed >=
                (darkSlashVfx.SecondSlashStartTime +
                 darkSlashVfx.SecondSlashEndTime) * 0.5f &&
            elapsed <=
                darkSlashVfx.SecondSlashEndTime + 0.02f &&
            maximumRibbonSamples > 4 &&
            darkSlashVfx.ActiveRibbonVertexCount > 8)
        {
            CaptureCamera();
            screenshotCaptured = true;
        }

        if (!repeatAttackQueued &&
            normalized >= 0.92f)
        {
            repeatAttackQueued = true;
            playerController.RequestEditorAttack(0);
        }

        if (repeatAttackQueued &&
            animationGraph.IsAttacking &&
            animationGraph.CurrentAttackIndex == 0 &&
            normalized + 0.2f <
            previousObservedAttackNormalized)
        {
            ValidateObservedAttack();
            repeatAttackRestarted = true;
            ValidateRepeatedVfxReset();
            SetStage(Stage.ObserveRepeat);
            return;
        }

        previousObservedAttackNormalized = normalized;
    }

    static void ObserveRepeatAttack()
    {
        if (!playerController.IsAttacking)
        {
            if (!repeatVfxReset)
            {
                throw new InvalidOperationException(
                    "The buffered primary attack did not reset its VFX.");
            }

            SetStage(Stage.Recover);
            return;
        }

        if (!animationGraph.IsAttacking ||
            animationGraph.CurrentAttackIndex != 0 ||
            darkSlashVfx.CurrentAttackIndex != 0)
        {
            throw new InvalidOperationException(
                "The buffered primary attack restarted on the wrong " +
                "animation branch.");
        }

        ValidateBladeAnchors();
        ObserveRibbonInterpolationDiagnostics();
        ValidateRibbonMesh();
        if (darkSlashVfx.CurrentAttackElapsedTime >=
                darkSlashVfx.FirstSlashEndTime + 0.03f &&
            darkSlashVfx.RibbonSampleSerial < 5)
        {
            throw new InvalidOperationException(
                "The buffered primary attack did not restart its " +
                "custom ribbon.");
        }

        if (SecondsInStage > EndTimeoutSeconds)
        {
            throw new InvalidOperationException(
                "The buffered primary attack did not finish.");
        }
    }

    static void WaitForRepeatAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            if (SecondsInStage > 0.75f)
            {
                throw new InvalidOperationException(
                    "The buffered primary attack did not restart.");
            }

            return;
        }

        if (!animationGraph.IsAttacking ||
            animationGraph.CurrentAttackIndex != 0 ||
            darkSlashVfx.CurrentAttackIndex != 0)
        {
            throw new InvalidOperationException(
                "The buffered primary attack restarted on the wrong " +
                "animation branch.");
        }

        repeatAttackRestarted = true;
        ValidateRepeatedVfxReset();
        SetStage(Stage.ObserveRepeat);
    }

    static void ValidateRepeatedVfxReset()
    {
        ParticleSystem repeatedEmber =
            particleSystems.FirstOrDefault(
                system =>
                    system != null &&
                    system.name == "SwordEmber");
        ParticleSystem repeatedSpark =
            particleSystems.FirstOrDefault(
                system =>
                    system != null &&
                    system.name == "SwordSpark");
        if (darkSlashVfx.IsSwordAuraEmitting ||
            repeatedEmber == null ||
            repeatedSpark == null ||
            repeatedEmber.isPlaying ||
            repeatedSpark.isPlaying ||
            TotalParticleCount != 0)
        {
            throw new InvalidOperationException(
                "Disabled particle systems restarted for a buffered " +
                "primary attack.");
        }

        repeatVfxReset = true;
    }

    static void ObserveRibbonAgeAnchor(
        float spatialU,
        float ageU)
    {
        if (ribbonAgeAdvanceMatches >= 2)
            return;

        if (!hasRibbonAgeAnchor)
        {
            if (spatialU <= 0.05f &&
                ageU < 0.95f)
            {
                hasRibbonAgeAnchor = true;
                ribbonAgeAnchorSpatialU = spatialU;
                previousRibbonAgeAnchorU = ageU;
            }

            return;
        }

        if (Mathf.Abs(
                spatialU -
                ribbonAgeAnchorSpatialU) > 0.0001f)
        {
            return;
        }

        if (ageU + 0.0001f <
            previousRibbonAgeAnchorU)
        {
            throw new InvalidOperationException(
                "A persistent ribbon row moved backward in Age U.");
        }
        if (ageU >
            previousRibbonAgeAnchorU + 0.0001f)
        {
            ribbonAgeAdvanceMatches++;
        }

        previousRibbonAgeAnchorU = ageU;
    }

    static void ObserveRibbonInterpolationDiagnostics()
    {
        if (darkSlashVfx == null)
            return;

        maximumAcceptedRibbonSampleStep =
            Mathf.Max(
                maximumAcceptedRibbonSampleStep,
                darkSlashVfx.MaximumAcceptedRibbonSampleStep);
        maximumAcceptedRibbonAngularStep =
            Mathf.Max(
                maximumAcceptedRibbonAngularStep,
                darkSlashVfx.MaximumAcceptedRibbonAngularStep);
        maximumAdaptiveArcChordDeviation =
            Mathf.Max(
                maximumAdaptiveArcChordDeviation,
                darkSlashVfx.MaximumAdaptiveArcChordDeviation);
        maximumAdaptiveRibbonSubdivisions =
            Mathf.Max(
                maximumAdaptiveRibbonSubdivisions,
                darkSlashVfx.RibbonAdaptiveSubdivisionCount);
        maximumArcInterpolatedSubdivisions =
            Mathf.Max(
                maximumArcInterpolatedSubdivisions,
                darkSlashVfx
                    .RibbonArcInterpolatedSubdivisionCount);
    }

    static void ValidateObservedAttack()
    {
        if (!sawSlashTrail ||
            !sawFirstSlashWindow ||
            !sawSecondSlashWindow ||
            !sawSilentSlashGap ||
            !disabledParticlesStayedSilent)
        {
            throw new InvalidOperationException(
                "The ribbon did not follow both slash windows with a " +
                "silent gap and disabled particles.");
        }

        if (maximumRibbonSamples < 6 ||
            maximumRibbonSampleSerial < 12 ||
            maximumRibbonVertices < 18 ||
            maximumRibbonTriangles < 16)
        {
            throw new InvalidOperationException(
                "The custom sword-sweep mesh did not receive enough " +
                "continuous samples.");
        }

        if (latestSlashEmissionElapsed <
            darkSlashVfx.SlashTrailEndTime - 0.04f)
        {
            throw new InvalidOperationException(
                "SlashTrail stopped before the second slash window " +
                "finished.");
        }

        if (maximumAcceptedRibbonSampleStep > 1.5001f)
        {
            throw new InvalidOperationException(
                "The ribbon connected an oversized raw sample step.");
        }

        if (maximumAcceptedRibbonAngularStep > 7.51f)
        {
            throw new InvalidOperationException(
                "The ribbon connected an oversized angular sample " +
                "step.");
        }

        if (maximumAdaptiveRibbonSubdivisions <= 0 ||
            maximumArcInterpolatedSubdivisions <= 0 ||
            maximumAdaptiveArcChordDeviation <= 0.001f)
        {
            throw new InvalidOperationException(
                "The skipped sword poses were not reconstructed as a " +
                "curved rigid-pose arc.");
        }

        if (darkSlashVfx.RibbonContinuityBreakCount != 0)
        {
            throw new InvalidOperationException(
                "A normal slash was incorrectly split into an extra " +
                "ribbon segment.");
        }

        if (!sawRibbonWidthTaper ||
            minimumRibbonWidth > 0.8f ||
            maximumRibbonWidth < 0.9f)
        {
            throw new InvalidOperationException(
                "The ribbon did not narrow from near-full width as its " +
                "samples aged.");
        }

        if (!sawRibbonAgeGradient ||
            !sawIndependentRibbonUvChannels ||
            ribbonAgeAdvanceMatches < 2 ||
            minimumRibbonAgeU > 0.15f ||
            maximumRibbonAgeU < 0.75f)
        {
            throw new InvalidOperationException(
                "The ribbon did not maintain an independent Age U " +
                "stream that advances from birth to expiry.");
        }

        if (!screenshotCaptured ||
            !File.Exists(ScreenshotPath) ||
            !File.Exists(NoRibbonScreenshotPath) ||
            ribbonPixelDifference < 200)
        {
            throw new InvalidOperationException(
                "The custom sword-sweep mesh was not visibly captured.");
        }
    }

    static void Recover()
    {
        if (darkSlashVfx.IsSwordAuraEmitting ||
            darkSlashVfx.IsSlashTrailEmitting)
        {
            throw new InvalidOperationException(
                "Dark Slash emission remained enabled after the attack.");
        }

        if (SecondsInStage < RecoverySeconds)
            return;

        if (TotalParticleCount != 0 ||
            darkSlashVfx.ActiveRibbonSampleCount != 0 ||
            darkSlashVfx.ActiveRibbonVertexCount != 0 ||
            ribbonMesh.vertexCount != 0 ||
            ribbonMeshRenderer.enabled)
        {
            throw new InvalidOperationException(
                "Dark Slash particles or ribbon mesh did not expire " +
                "after recovery.");
        }

        unsupportedAttackIndex = 1;
        ribbonSerialBeforeUnsupported =
            darkSlashVfx.RibbonSampleSerial;
        playerController.RequestEditorAttack(
            unsupportedAttackIndex);
        SetStage(Stage.WaitUnsupportedStart);
    }

    static void WaitForUnsupportedAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            if (SecondsInStage > StartTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "Unsupported attack index " +
                    unsupportedAttackIndex +
                    " did not start.");
            }

            return;
        }

        if (!animationGraph.IsAttacking ||
            animationGraph.CurrentAttackIndex !=
            unsupportedAttackIndex)
        {
            throw new InvalidOperationException(
                "Unexpected attack started while checking Dark Slash " +
                "exclusion.");
        }

        ValidateUnsupportedAttackStayedSilent();
        SetStage(Stage.ObserveUnsupported);
    }

    static void ObserveUnsupportedAttack()
    {
        ValidateUnsupportedAttackStayedSilent();
        if (playerController.IsAttacking)
        {
            if (SecondsInStage > EndTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "Unsupported attack index " +
                    unsupportedAttackIndex +
                    " did not finish.");
            }

            return;
        }

        if (unsupportedAttackIndex == 1)
        {
            unsupportedAttackIndex = 2;
            playerController.RequestEditorAttack(
                unsupportedAttackIndex);
            SetStage(Stage.WaitUnsupportedStart);
            return;
        }

        secondaryAttacksStayedSilent = true;
        WriteSuccessReport();
        Cleanup();
        FinishValidation(0);
    }

    static void ValidateUnsupportedAttackStayedSilent()
    {
        if (darkSlashVfx.IsEffectActive ||
            darkSlashVfx.IsSwordAuraEmitting ||
            darkSlashVfx.IsSlashTrailEmitting ||
            TotalParticleCount != 0 ||
            darkSlashVfx.ActiveRibbonSampleCount != 0 ||
            darkSlashVfx.ActiveRibbonVertexCount != 0 ||
            ribbonMesh.vertexCount != 0 ||
            ribbonMeshRenderer.enabled ||
            darkSlashVfx.RibbonSampleSerial !=
            ribbonSerialBeforeUnsupported ||
            ribbonMesh.GetInstanceID() !=
            ribbonMeshInstanceId ||
            ribbonMeshRenderer.sharedMaterial == null ||
            ribbonMeshRenderer.sharedMaterial.GetInstanceID() !=
            ribbonMaterialInstanceId)
        {
            throw new InvalidOperationException(
                "Dark Slash emitted for unsupported attack index " +
                unsupportedAttackIndex +
                ".");
        }
    }

    static void ValidateBladeAnchors()
    {
        Vector3 bladeBase =
            darkSlashVfx.BladeBaseWorldPosition;
        Vector3 bladeTip =
            darkSlashVfx.BladeTipWorldPosition;
        if (!IsFinite(bladeBase) ||
            !IsFinite(bladeTip))
        {
            throw new InvalidOperationException(
                "Dark Slash blade anchors became non-finite.");
        }

        float bladeLength =
            Vector3.Distance(bladeBase, bladeTip);
        if (bladeLength < 0.65f ||
            bladeLength > 0.85f)
        {
            throw new InvalidOperationException(
                "Dark Slash blade length is outside the sword mesh: " +
                Format(bladeLength) + ".");
        }
    }

    static void ValidateSourceParticleConfiguration()
    {
        ParticleSystem swordEmber =
            particleSystems.FirstOrDefault(
                system =>
                    system != null &&
                    system.name == "SwordEmber");
        ParticleSystem swordSpark =
            particleSystems.FirstOrDefault(
                system =>
                    system != null &&
                    system.name == "SwordSpark");
        ParticleSystem slashEmber =
            particleSystems.FirstOrDefault(
                system =>
                    system != null &&
                    system.name == "SlashEmber");
        if (swordEmber == null ||
            swordSpark == null ||
            slashEmber == null)
        {
            throw new InvalidOperationException(
                "The three source Niagara particle emitters were not " +
                "recreated.");
        }

        ValidateParticleMain(
            swordEmber,
            0.6f,
            1f,
            4.615593f,
            9.035906f);
        ValidateParticleMain(
            swordSpark,
            0.242674f,
            0.485348f,
            4.615593f,
            6.923389f);
        ValidateParticleMain(
            slashEmber,
            1.2f,
            2f,
            4.615593f,
            9.035906f);
        ValidateConstant(
            swordEmber.emission.rateOverTime,
            208f,
            "Sword Ember spawn rate");
        ValidateConstant(
            swordSpark.emission.rateOverTime,
            87f,
            "Sword Spark spawn rate");
        ValidateConstant(
            slashEmber.emission.rateOverTime,
            217f,
            "Slash Ember spawn rate");
        ValidateConstant(
            slashEmber.emission.rateOverDistance,
            9.238888f,
            "Slash Ember distance rate");

        ParticleSystem.ShapeModule swordShape =
            swordEmber.shape;
        ParticleSystem.ShapeModule sparkShape =
            swordSpark.shape;
        ParticleSystem.ShapeModule slashShape =
            slashEmber.shape;
        if (swordShape.shapeType !=
                ParticleSystemShapeType.ConeVolume ||
            sparkShape.shapeType !=
                ParticleSystemShapeType.ConeVolume ||
            Mathf.Abs(swordShape.radius - 0.03f) > 0.001f ||
            Mathf.Abs(swordShape.length - 1.2f) > 0.001f ||
            slashShape.shapeType !=
                ParticleSystemShapeType.Sphere ||
            slashShape.radius > 0.002f)
        {
            throw new InvalidOperationException(
                "Dark Slash particle spawn geometry no longer matches " +
                "the source cylinder and point emitters.");
        }

        ParticleSystemRenderer emberRenderer =
            swordEmber.GetComponent<ParticleSystemRenderer>();
        ParticleSystemRenderer sparkRenderer =
            swordSpark.GetComponent<ParticleSystemRenderer>();
        ParticleSystemRenderer slashRenderer =
            slashEmber.GetComponent<ParticleSystemRenderer>();
        Material glowMaterial =
            emberRenderer != null
                ? emberRenderer.sharedMaterial
                : null;
        Material sparkMaterial =
            sparkRenderer != null
                ? sparkRenderer.sharedMaterial
                : null;
        if (glowMaterial == null ||
            slashRenderer == null ||
            slashRenderer.sharedMaterial != glowMaterial ||
            glowMaterial.shader == null ||
            glowMaterial.shader.name !=
                "NAN2026/VFX/Dark Glow Particle" ||
            glowMaterial.renderQueue != 2450 ||
            glowMaterial.GetTexture("_SmokeTex") == null ||
            sparkMaterial == null ||
            sparkMaterial.shader == null ||
            sparkMaterial.shader.name !=
                "NAN2026/VFX/Dark Spark Particle" ||
            sparkMaterial.renderQueue != 2450 ||
            sparkRenderer.renderMode !=
                ParticleSystemRenderMode.Billboard ||
            sparkRenderer.alignment !=
                ParticleSystemRenderSpace.Velocity)
        {
            throw new InvalidOperationException(
                "Dark Slash particle materials or renderers are not " +
                "the source-faithful masked versions.");
        }
    }

    static void ValidateParticleMain(
        ParticleSystem system,
        float lifetimeMinimum,
        float lifetimeMaximum,
        float speedMinimum,
        float speedMaximum)
    {
        ParticleSystem.MainModule main = system.main;
        if (main.simulationSpace !=
                ParticleSystemSimulationSpace.World ||
            Mathf.Abs(
                main.startLifetime.constantMin -
                lifetimeMinimum) > 0.001f ||
            Mathf.Abs(
                main.startLifetime.constantMax -
                lifetimeMaximum) > 0.001f ||
            Mathf.Abs(
                main.startSpeed.constantMin -
                speedMinimum) > 0.001f ||
            Mathf.Abs(
                main.startSpeed.constantMax -
                speedMaximum) > 0.001f)
        {
            throw new InvalidOperationException(
                system.name +
                " no longer matches its source lifetime, speed, or " +
                "world-space simulation.");
        }
    }

    static void ValidateConstant(
        ParticleSystem.MinMaxCurve curve,
        float expected,
        string label)
    {
        if (Mathf.Abs(curve.constant - expected) > 0.001f)
        {
            throw new InvalidOperationException(
                label +
                " no longer matches the source value.");
        }
    }

    static void ValidateRibbonMesh()
    {
        int sampleCount =
            darkSlashVfx.ActiveRibbonSampleCount;
        if (sampleCount > darkSlashVfx.MaximumRibbonSamples)
        {
            throw new InvalidOperationException(
                "The custom ribbon exceeded its WebGL sample budget.");
        }

        if (ribbonMesh == null ||
            ribbonMeshRenderer == null ||
            ribbonMesh.GetInstanceID() != ribbonMeshInstanceId ||
            ribbonMeshRenderer.sharedMaterial == null ||
            ribbonMeshRenderer.sharedMaterial.GetInstanceID() !=
            ribbonMaterialInstanceId)
        {
            throw new InvalidOperationException(
                "The custom ribbon mesh or material was recreated " +
                "during the attack.");
        }

        int vertexCount = ribbonMesh.vertexCount;
        int indexCount =
            ribbonMesh.subMeshCount == 1
                ? (int)ribbonMesh.GetIndexCount(0)
                : 0;
        if (vertexCount == 0 || indexCount == 0)
        {
            if (ribbonMeshRenderer.enabled ||
                darkSlashVfx.ActiveRibbonVertexCount != 0 ||
                darkSlashVfx.ActiveRibbonTriangleCount != 0)
            {
                throw new InvalidOperationException(
                    "The custom ribbon exposed incomplete empty " +
                    "geometry.");
            }

            return;
        }

        int rowCount = vertexCount / 2;
        int maximumRows =
            sampleCount >= 2
                ? (sampleCount - 1) *
                  ExpectedRibbonTessellation +
                  1
                : 0;
        if (!ribbonMeshRenderer.enabled ||
            vertexCount % 2 != 0 ||
            rowCount < ExpectedRibbonTessellation + 1 ||
            rowCount > maximumRows ||
            indexCount <= 0 ||
            indexCount % 6 != 0 ||
            darkSlashVfx.ActiveRibbonVertexCount !=
            vertexCount ||
            ribbonMesh.subMeshCount != 1 ||
            darkSlashVfx.ActiveRibbonTriangleCount !=
            indexCount / 3)
        {
            throw new InvalidOperationException(
                "The custom ribbon topology is outside the segmented " +
                "strip budget.");
        }

        MeshVertices.Clear();
        MeshUvs.Clear();
        MeshAgeUvs.Clear();
        MeshColors.Clear();
        MeshIndices.Clear();
        ribbonMesh.GetVertices(MeshVertices);
        ribbonMesh.GetUVs(0, MeshUvs);
        ribbonMesh.GetUVs(1, MeshAgeUvs);
        ribbonMesh.GetColors(MeshColors);
        ribbonMesh.GetIndices(MeshIndices, 0);
        if (MeshVertices.Count != vertexCount ||
            MeshUvs.Count != vertexCount ||
            MeshAgeUvs.Count != vertexCount ||
            MeshColors.Count != vertexCount ||
            MeshIndices.Count != indexCount)
        {
            throw new InvalidOperationException(
                "The custom ribbon vertex streams are incomplete.");
        }

        bool[] connectedRows =
            new bool[Mathf.Max(rowCount - 1, 0)];
        for (int indexOffset = 0;
             indexOffset < indexCount;
             indexOffset += 6)
        {
            int vertex = MeshIndices[indexOffset];
            if (vertex < 0 ||
                vertex % 2 != 0 ||
                vertex + 3 >= vertexCount ||
                MeshIndices[indexOffset + 1] != vertex + 2 ||
                MeshIndices[indexOffset + 2] != vertex + 1 ||
                MeshIndices[indexOffset + 3] != vertex + 1 ||
                MeshIndices[indexOffset + 4] != vertex + 2 ||
                MeshIndices[indexOffset + 5] != vertex + 3)
            {
                throw new InvalidOperationException(
                    "The segmented ribbon contains an invalid quad.");
            }

            int connectedRow = vertex / 2;
            if (connectedRow >= connectedRows.Length ||
                connectedRows[connectedRow])
            {
                throw new InvalidOperationException(
                    "The segmented ribbon contains duplicate or " +
                    "out-of-range row connectivity.");
            }

            connectedRows[connectedRow] = true;
        }

        Bounds meshBounds = ribbonMesh.bounds;
        if (!IsFinite(meshBounds.center) ||
            !IsFinite(meshBounds.size) ||
            meshBounds.size.sqrMagnitude > 25f)
        {
            throw new InvalidOperationException(
                "The custom ribbon generated invalid bounds.");
        }

        Bounds expandedBounds = meshBounds;
        expandedBounds.Expand(0.004f);
        float[] rowWidths = new float[rowCount];
        for (int row = 0;
             row < rowCount;
             row++)
        {
            int vertex = row * 2;
            Vector3 ribbonBase = MeshVertices[vertex];
            Vector3 ribbonTip = MeshVertices[vertex + 1];
            if (!IsFinite(ribbonBase) ||
                !IsFinite(ribbonTip) ||
                !expandedBounds.Contains(ribbonBase) ||
                 !expandedBounds.Contains(ribbonTip) ||
                 !IsFinite(MeshUvs[vertex]) ||
                 !IsFinite(MeshUvs[vertex + 1]) ||
                 !IsFinite(MeshAgeUvs[vertex]) ||
                 !IsFinite(MeshAgeUvs[vertex + 1]))
            {
                throw new InvalidOperationException(
                    "The custom ribbon contains a non-finite or " +
                    "out-of-bounds vertex.");
            }

            float ribbonU = MeshUvs[vertex].x;
            if (ribbonU < -0.0001f ||
                ribbonU > 1.0001f ||
                Mathf.Abs(
                    ribbonU - MeshUvs[vertex + 1].x) >
                0.0001f ||
                Mathf.Abs(MeshUvs[vertex].y) > 0.0001f ||
                Mathf.Abs(
                    MeshUvs[vertex + 1].y - 1f) >
                0.0001f)
            {
                throw new InvalidOperationException(
                    "The custom ribbon UVs left the fixed 0-to-1 " +
                    "segment range.");
            }

            float ribbonAgeU =
                MeshAgeUvs[vertex].x;
            if (ribbonAgeU < -0.0001f ||
                ribbonAgeU > 1.0001f ||
                Mathf.Abs(
                    ribbonAgeU -
                    MeshAgeUvs[vertex + 1].x) >
                    0.0001f ||
                Mathf.Abs(MeshAgeUvs[vertex].y) >
                    0.0001f ||
                Mathf.Abs(
                    MeshAgeUvs[vertex + 1].y - 1f) >
                    0.0001f)
            {
                throw new InvalidOperationException(
                    "The ribbon Age UV stream left its 0-to-1 " +
                    "lifetime range.");
            }
            minimumRibbonAgeU =
                Mathf.Min(
                    minimumRibbonAgeU,
                    ribbonAgeU);
            maximumRibbonAgeU =
                Mathf.Max(
                    maximumRibbonAgeU,
                    ribbonAgeU);
            if (Mathf.Abs(ribbonAgeU - ribbonU) > 0.02f)
            {
                sawIndependentRibbonUvChannels = true;
            }
            if (row == 0)
            {
                ObserveRibbonAgeAnchor(
                    ribbonU,
                    ribbonAgeU);
            }

            float ribbonWidth =
                Vector3.Distance(ribbonBase, ribbonTip);
            rowWidths[row] = ribbonWidth;
            minimumRibbonWidth =
                Mathf.Min(
                    minimumRibbonWidth,
                    ribbonWidth);
            maximumRibbonWidth =
                Mathf.Max(
                    maximumRibbonWidth,
                    ribbonWidth);
            if (!IsFinite(ribbonWidth) ||
                ribbonWidth < 0.005f ||
                ribbonWidth > 1.06f)
            {
                throw new InvalidOperationException(
                    "The age-shaped ribbon width is outside its " +
                    "0.01-to-1.00 m envelope: " +
                    Format(ribbonWidth) +
                    ".");
            }

            if (row == 0)
                continue;

            if (!connectedRows[row - 1])
            {
                float splitPreviousRibbonU =
                    MeshUvs[vertex - 2].x;
                if (splitPreviousRibbonU < 0.95f ||
                    ribbonU > 0.05f)
                {
                    throw new InvalidOperationException(
                        "The ribbon split inside one slash window.");
                }

                sawIndependentRibbonSegments = true;
                continue;
            }

            float previousRibbonU =
                MeshUvs[vertex - 2].x;
            if (ribbonU + 0.0001f < previousRibbonU)
            {
                throw new InvalidOperationException(
                    "A ribbon segment reversed or renormalized its " +
                    "time-based U coordinate.");
            }

            float previousRibbonAgeU =
                MeshAgeUvs[vertex - 2].x;
            if (ribbonAgeU >
                previousRibbonAgeU + 0.0001f)
            {
                throw new InvalidOperationException(
                    "The ribbon Age U became older toward the newly " +
                    "generated end of a segment.");
            }
            if (previousRibbonAgeU >
                ribbonAgeU + 0.0001f)
            {
                sawRibbonAgeGradient = true;
            }

            float previousRibbonWidth =
                rowWidths[row - 1];
            if (ribbonWidth + 0.002f <
                previousRibbonWidth)
            {
                throw new InvalidOperationException(
                    "The ribbon became wider toward its older tail.");
            }
            if (ribbonWidth >
                previousRibbonWidth + 0.002f)
            {
                sawRibbonWidthTaper = true;
            }

            Vector3 previousBase =
                MeshVertices[vertex - 2];
            Vector3 previousTip =
                MeshVertices[vertex - 1];
            Vector3 previousCenter =
                (previousBase + previousTip) * 0.5f;
            Vector3 ribbonCenter =
                (ribbonBase + ribbonTip) * 0.5f;
            float step =
                Vector3.Distance(
                    previousCenter,
                    ribbonCenter);
            maximumRibbonStep =
                Mathf.Max(maximumRibbonStep, step);
            if (step > 0.24f)
            {
                throw new InvalidOperationException(
                    "The custom ribbon contains a visible sampling " +
                    "step: " +
                    Format(step) +
                    " m.");
            }
        }

        int nonDegenerateTriangles = 0;
        int eligibleTriangles = 0;
        for (int triangle = 0;
             triangle < indexCount / 3;
             triangle++)
        {
            int indexOffset = triangle * 3;
            int a = MeshIndices[indexOffset];
            int b = MeshIndices[indexOffset + 1];
            int c = MeshIndices[indexOffset + 2];
            if (a < 0 ||
                b < 0 ||
                c < 0 ||
                a >= vertexCount ||
                b >= vertexCount ||
                c >= vertexCount)
            {
                throw new InvalidOperationException(
                    "The custom ribbon contains an invalid triangle " +
                    "index.");
            }

            float triangleWidth =
                Mathf.Max(
                    rowWidths[a / 2],
                    Mathf.Max(
                        rowWidths[b / 2],
                        rowWidths[c / 2]));
            if (triangleWidth < 0.02f)
                continue;

            eligibleTriangles++;
            Vector3 cross =
                Vector3.Cross(
                    MeshVertices[b] - MeshVertices[a],
                    MeshVertices[c] - MeshVertices[a]);
            // The lifetime-shaped tail intentionally produces very small,
            // thin triangles. Only count effectively zero-area triangles
            // here; continuity and sample spacing are validated separately.
            if (cross.sqrMagnitude > 0.000000000001f)
                nonDegenerateTriangles++;
        }

        float validTriangleRatio =
            eligibleTriangles > 0
                ? nonDegenerateTriangles /
                  (float)eligibleTriangles
                : 1f;
        if (validTriangleRatio < 0.65f)
        {
            throw new InvalidOperationException(
                "Too much of the custom ribbon collapsed into " +
                "degenerate fan geometry.");
        }

        Vector3 worldBoundsCenter =
            ribbonMeshFilter.transform.TransformPoint(
                meshBounds.center);
        if (Vector3.Distance(
                animationGraph.transform.position,
                worldBoundsCenter) > 6f)
        {
            throw new InvalidOperationException(
                "The custom ribbon bounds escaped the player.");
        }
    }

    static void CaptureCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
            camera = UnityEngine.Object.FindFirstObjectByType<Camera>();
        if (camera == null)
            throw new InvalidOperationException(
                "No camera was available for Dark Slash capture.");

        const int width = 1280;
        const int height = 720;
        // Preserve HDR emissive values until URP applies bloom and ACES.
        RenderTexture renderTexture =
            RenderTexture.GetTemporary(
                width,
                height,
                24,
                RenderTextureFormat.ARGBHalf,
                RenderTextureReadWrite.Linear);
        // Encode the display-referred linear result before writing a PNG.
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
        bool previousRibbonEnabled =
            ribbonMeshRenderer.enabled;
        Texture2D screenshot =
            new(width, height, TextureFormat.RGBA32, false);
        Texture2D noRibbonScreenshot =
            new(width, height, TextureFormat.RGBA32, false);

        try
        {
            camera.targetTexture = renderTexture;
            camera.Render();
            Graphics.Blit(renderTexture, readbackTexture);
            RenderTexture.active = readbackTexture;
            screenshot.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            screenshot.Apply();
            Directory.CreateDirectory("Logs");
            File.WriteAllBytes(
                GameplayScreenshotPath,
                screenshot.EncodeToPNG());

            Vector3 focusPoint =
                animationGraph.transform.position +
                Vector3.up * 1.05f;
            Vector3 viewDirection =
                camera.transform.forward.sqrMagnitude > 0.001f
                    ? camera.transform.forward.normalized
                    : new Vector3(-0.5f, -0.35f, 0.5f).normalized;
            viewDirection =
                GetRibbonFacingViewDirection(viewDirection);
            Vector3 candidatePosition =
                focusPoint - viewDirection * 3.8f;
            if (Physics.Linecast(
                    candidatePosition,
                    focusPoint,
                    out RaycastHit hit) &&
                hit.transform != null &&
                !hit.transform.IsChildOf(
                    animationGraph.transform) &&
                !animationGraph.transform.IsChildOf(
                    hit.transform))
            {
                viewDirection = -viewDirection;
            }
            camera.transform.position =
                focusPoint - viewDirection * 3.8f;
            camera.transform.rotation =
                Quaternion.LookRotation(
                    focusPoint - camera.transform.position,
                    Vector3.up);
            camera.fieldOfView = 35f;
            camera.Render();
            Graphics.Blit(renderTexture, readbackTexture);
            RenderTexture.active = readbackTexture;
            screenshot.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            screenshot.Apply();
            File.WriteAllBytes(
                ScreenshotPath,
                screenshot.EncodeToPNG());

            ribbonMeshRenderer.enabled = false;
            camera.Render();
            Graphics.Blit(renderTexture, readbackTexture);
            RenderTexture.active = readbackTexture;
            noRibbonScreenshot.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            noRibbonScreenshot.Apply();
            File.WriteAllBytes(
                NoRibbonScreenshotPath,
                noRibbonScreenshot.EncodeToPNG());

            Color32[] withRibbon =
                screenshot.GetPixels32();
            Color32[] withoutRibbon =
                noRibbonScreenshot.GetPixels32();
            ribbonPixelDifference = 0;
            for (int pixel = 0;
                 pixel < withRibbon.Length;
                 pixel++)
            {
                Color32 withColor = withRibbon[pixel];
                Color32 withoutColor = withoutRibbon[pixel];
                int difference =
                    Mathf.Abs(withColor.r - withoutColor.r) +
                    Mathf.Abs(withColor.g - withoutColor.g) +
                    Mathf.Abs(withColor.b - withoutColor.b);
                if (difference >= 18)
                    ribbonPixelDifference++;
            }
        }
        finally
        {
            if (ribbonMeshRenderer != null)
            {
                ribbonMeshRenderer.enabled =
                    previousRibbonEnabled;
            }
            camera.targetTexture = previousTarget;
            camera.transform.SetPositionAndRotation(
                previousPosition,
                previousRotation);
            camera.fieldOfView = previousFieldOfView;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(readbackTexture);
            RenderTexture.ReleaseTemporary(renderTexture);
            UnityEngine.Object.DestroyImmediate(screenshot);
            UnityEngine.Object.DestroyImmediate(
                noRibbonScreenshot);
        }
    }

    static Vector3 GetRibbonFacingViewDirection(
        Vector3 fallbackDirection)
    {
        if (ribbonMesh == null ||
            ribbonMeshFilter == null ||
            ribbonMesh.vertexCount < 4)
        {
            return fallbackDirection;
        }

        MeshVertices.Clear();
        ribbonMesh.GetVertices(MeshVertices);
        for (int row = 0;
             row < MeshVertices.Count / 2 - 1;
             row++)
        {
            int vertex = row * 2;
            Vector3 cross =
                Vector3.Cross(
                    MeshVertices[vertex + 1] -
                    MeshVertices[vertex],
                    MeshVertices[vertex + 2] -
                    MeshVertices[vertex]);
            if (cross.sqrMagnitude < 0.000001f)
                continue;

            Vector3 worldNormal =
                ribbonMeshFilter.transform
                    .TransformDirection(cross.normalized);
            if (Vector3.Dot(
                    worldNormal,
                    fallbackDirection) > 0f)
            {
                worldNormal = -worldNormal;
            }

            return worldNormal;
        }

        return fallbackDirection;
    }

    static void WriteSuccessReport()
    {
        Directory.CreateDirectory("Logs");
        string[] lines =
        {
            "Result=PASS",
            "ValidationMethod=PrimaryAttackDarkSlashV7",
            "EffectSystems=NS_SlashTrail_Dark",
            "DisabledSystems=NS_Sword_Dark+SlashEmber",
            "AudioCue=Excluded",
            "Runtime=RigidPoseArcMesh+SpatialUV0+AgeUV1",
            "AttackIndex=0",
            "ExcludedAttackIndices=1,2",
            "BufferedPrimaryRestart=PASS",
            "AttackFrameRate=" +
            Format(darkSlashVfx.PrimaryAttackFrameRate),
            "FirstSlashFrames=" +
            darkSlashVfx.FirstSlashStartFrame +
            "-" +
            darkSlashVfx.FirstSlashEndFrame,
            "SecondSlashFrames=" +
            darkSlashVfx.SecondSlashStartFrame +
            "-" +
            darkSlashVfx.SecondSlashEndFrame,
            "FirstSlashWindowSeconds=" +
            Format(darkSlashVfx.FirstSlashStartTime) +
            "-" +
            Format(darkSlashVfx.FirstSlashEndTime),
            "SecondSlashWindowSeconds=" +
            Format(darkSlashVfx.SecondSlashStartTime) +
            "-" +
            Format(darkSlashVfx.SecondSlashEndTime),
            "IndependentRibbonSegmentsObserved=" +
            sawIndependentRibbonSegments,
            "TotalRibbonSamples=" +
            maximumRibbonSampleSerial,
            "LatestSlashEmissionSeconds=" +
            Format(latestSlashEmissionElapsed),
            "MaximumRibbonSamples=" +
            maximumRibbonSamples,
            "MaximumRibbonVertices=" +
            maximumRibbonVertices,
            "MaximumRibbonTriangles=" +
            maximumRibbonTriangles,
            "MaximumRibbonStep=" +
            Format(maximumRibbonStep),
            "MaximumRawRibbonStep=" +
            Format(maximumAcceptedRibbonSampleStep),
            "MaximumRibbonAngularStep=" +
            Format(maximumAcceptedRibbonAngularStep),
            "RibbonContinuityBreaks=" +
            darkSlashVfx.RibbonContinuityBreakCount,
            "AdaptiveRibbonSubdivisions=" +
            maximumAdaptiveRibbonSubdivisions,
            "ArcInterpolatedSubdivisions=" +
            maximumArcInterpolatedSubdivisions,
            "MaximumArcChordDeviation=" +
            Format(maximumAdaptiveArcChordDeviation),
            "MinimumRibbonWidth=" +
            Format(minimumRibbonWidth),
            "MaximumRibbonWidth=" +
            Format(maximumRibbonWidth),
            "SawRibbonWidthTaper=" +
            sawRibbonWidthTaper,
            "MinimumRibbonAgeU=" +
            Format(minimumRibbonAgeU),
            "MaximumRibbonAgeU=" +
            Format(maximumRibbonAgeU),
            "SawRibbonAgeGradient=" +
            sawRibbonAgeGradient,
            "IndependentRibbonUvChannels=" +
            sawIndependentRibbonUvChannels,
            "RibbonAgeAdvanceMatches=" +
            ribbonAgeAdvanceMatches,
            "RibbonPixelDifference=" +
            ribbonPixelDifference,
            "ParticleSystems=" +
            particleSystems.Length,
            "RibbonMeshRenderers=1",
            "Screenshot=" + ScreenshotPath,
            "NoRibbonScreenshot=" +
            NoRibbonScreenshotPath,
            "GameplayScreenshot=" +
            GameplayScreenshotPath
        };
        File.WriteAllLines(ReportPath, lines);
        Debug.Log(
            "NAN2026_DARK_SLASH_VALIDATION: PASS - " +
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
                "ValidationMethod=PrimaryAttackDarkSlashV7",
                "Exception=" +
                exception.GetType().Name +
                ": " +
                exception.Message,
                "SawSlashTrail=" + sawSlashTrail,
                "SawFirstSlashWindow=" +
                sawFirstSlashWindow,
                "SawSecondSlashWindow=" +
                sawSecondSlashWindow,
                "SawSilentSlashGap=" +
                sawSilentSlashGap,
                "IndependentRibbonSegmentsObserved=" +
                sawIndependentRibbonSegments,
                "DisabledParticlesStayedSilent=" +
                disabledParticlesStayedSilent,
                "MaximumRibbonSamples=" +
                maximumRibbonSamples,
                "TotalRibbonSamples=" +
                maximumRibbonSampleSerial,
                "LatestSlashEmissionSeconds=" +
                Format(latestSlashEmissionElapsed),
                "MaximumRibbonVertices=" +
                maximumRibbonVertices,
                "MaximumRibbonTriangles=" +
                maximumRibbonTriangles,
                "MaximumRibbonStep=" +
                Format(maximumRibbonStep),
                "MaximumRawRibbonStep=" +
                Format(maximumAcceptedRibbonSampleStep),
                "MaximumRibbonAngularStep=" +
                Format(maximumAcceptedRibbonAngularStep),
                "RibbonContinuityBreaks=" +
                (darkSlashVfx != null
                    ? darkSlashVfx.RibbonContinuityBreakCount
                    : -1),
                "AdaptiveRibbonSubdivisions=" +
                maximumAdaptiveRibbonSubdivisions,
                "ArcInterpolatedSubdivisions=" +
                maximumArcInterpolatedSubdivisions,
                "MaximumArcChordDeviation=" +
                Format(maximumAdaptiveArcChordDeviation),
                "MinimumRibbonWidth=" +
                Format(minimumRibbonWidth),
                "MaximumRibbonWidth=" +
                Format(maximumRibbonWidth),
                "SawRibbonWidthTaper=" +
                sawRibbonWidthTaper,
                "MinimumRibbonAgeU=" +
                Format(minimumRibbonAgeU),
                "MaximumRibbonAgeU=" +
                Format(maximumRibbonAgeU),
                "SawRibbonAgeGradient=" +
                sawRibbonAgeGradient,
                "IndependentRibbonUvChannels=" +
                sawIndependentRibbonUvChannels,
                "RibbonAgeAdvanceMatches=" +
                ribbonAgeAdvanceMatches,
                "RibbonPixelDifference=" +
                ribbonPixelDifference,
                "RemainingParticles=" +
                TotalParticleCount,
                "RemainingRibbonSamples=" +
                (darkSlashVfx != null
                    ? darkSlashVfx.ActiveRibbonSampleCount
                    : -1),
                "SecondaryAttacksStayedSilent=" +
                secondaryAttacksStayedSilent,
                "RepeatAttackQueued=" +
                repeatAttackQueued,
                "RepeatAttackRestarted=" +
                repeatAttackRestarted,
                "RepeatVfxReset=" +
                repeatVfxReset,
                "ScreenshotCaptured=" +
                screenshotCaptured
            });
        Debug.LogException(exception);
    }

    static void Cleanup()
    {
        if (playerController != null)
        {
            playerController.SetEditorMovementOverride(null);
            playerController.SetEditorAimDirectionOverride(null);
            playerController.SetEditorRunningOverride(null);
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

    static int TotalParticleCount =>
        particleSystems != null
            ? particleSystems.Sum(
                system =>
                    system != null
                        ? system.particleCount
                        : 0)
            : 0;
    static int FramesInStage =>
        Time.frameCount - stageStartedFrame;
    static float SecondsInStage =>
        Time.realtimeSinceStartup - stageStartedRealtime;

    static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) &&
               IsFinite(value.y) &&
               IsFinite(value.z);
    }

    static bool IsFinite(Vector2 value)
    {
        return IsFinite(value.x) &&
               IsFinite(value.y);
    }

    static bool IsFinite(float value)
    {
        return !float.IsNaN(value) &&
               !float.IsInfinity(value);
    }

    static string Format(float value)
    {
        return value.ToString(
            "0.000",
            CultureInfo.InvariantCulture);
    }
}
