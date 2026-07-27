using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class GroundScorchVfxPlayModeValidator
{
    const string RequestPath =
        "Library/GroundScorchVfxValidation.request";
    const string ReportPath =
        "Logs/GroundScorchVfxValidation.txt";
    const string ScreenshotPath =
        "Logs/GroundScorchVfx.png";
    const string NoEffectScreenshotPath =
        "Logs/GroundScorchVfxNoEffect.png";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const int InitializationFrames = 30;
    const float StartTimeoutSeconds = 2f;
    const float ImpactTimeoutPadding = 0.25f;
    const float EndTimeoutSeconds = 6f;
    const float LifetimeTimeoutSeconds = 5f;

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
    static float spawnedAt;
    static Vector3 castForward;
    static Vector3 fixedEffectPosition;
    static Quaternion fixedEffectRotation;
    static float measuredLength;
    static float measuredWidth;
    static float measuredLateralOffset;
    static bool sawPreImpactSilence;
    static bool screenshotCaptured;
    static int changedPixelCount;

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
        spawnedAt = 0f;
        castForward = Vector3.zero;
        fixedEffectPosition = Vector3.zero;
        fixedEffectRotation = Quaternion.identity;
        measuredLength = 0f;
        measuredWidth = 0f;
        measuredLateralOffset = 0f;
        sawPreImpactSilence = false;
        screenshotCaptured = false;
        changedPixelCount = 0;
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
            scorchVfx.ActiveScorchCount != 0)
        {
            throw new InvalidOperationException(
                "The E-skill scorch configuration is invalid.");
        }

        Shader shader = Resources.Load<Shader>(
            "VFX/GroundImpact/Dark/DarkGroundScorch");
        Texture2D mask = Resources.Load<Texture2D>(
            "VFX/GroundImpact/Dark/Textures/T_GroundImpact_Mask");
        Texture2D noise = Resources.Load<Texture2D>(
            "VFX/GroundImpact/Dark/Textures/T_GroundImpact_Noise");
        if (shader == null ||
            mask == null ||
            noise == null ||
            shader.name != "NAN2026/VFX/Dark Ground Scorch")
        {
            throw new InvalidOperationException(
                "The packed scorch shader resources are unavailable.");
        }

        initialSpawnCount = scorchVfx.SpawnCount;
        expectedSpawnCount = initialSpawnCount + 1;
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
        if (elapsed + 0.03f < scorchVfx.ImpactTime)
        {
            sawPreImpactSilence = true;
            if (scorchVfx.SpawnCount != initialSpawnCount)
            {
                throw new InvalidOperationException(
                    "The ground scorch spawned before frame 26.");
            }
        }

        if (scorchVfx.SpawnCount == expectedSpawnCount)
        {
            ValidateSpawn();
            spawnedAt = Time.time;
            fixedEffectPosition =
                scorchVfx.LastSpawnTransform.position;
            fixedEffectRotation =
                scorchVfx.LastSpawnTransform.rotation;
            SetStage(Stage.Observe);
            return;
        }

        if (scorchVfx.SpawnCount != initialSpawnCount)
        {
            throw new InvalidOperationException(
                "The E action spawned more than one ground scorch.");
        }

        if (elapsed >
            scorchVfx.ImpactTime + ImpactTimeoutPadding)
        {
            throw new InvalidOperationException(
                "No ground scorch spawned at frame 26.");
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
        if (maximumForward < 14.85f ||
            maximumForward > 15.15f ||
            minimumForward < -0.05f ||
            measuredWidth < 7.5f ||
            measuredWidth > 8.5f)
        {
            throw new InvalidOperationException(
                "The scorch footprint is not the configured 15 m fan.");
        }
    }

    static void ObserveEffect()
    {
        if (scorchVfx.SpawnCount != expectedSpawnCount)
        {
            throw new InvalidOperationException(
                "The E action spawned a duplicate scorch.");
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

        float age = Time.time - spawnedAt;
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

        if (!sawPreImpactSilence ||
            !screenshotCaptured ||
            changedPixelCount < 50)
        {
            throw new InvalidOperationException(
                "The timed scorch was not visibly rendered.");
        }

        SetStage(Stage.WaitLifetime);
    }

    static void WaitForLifetimeEnd()
    {
        if (scorchVfx.SpawnCount != expectedSpawnCount)
        {
            throw new InvalidOperationException(
                "The completed E action spawned a duplicate scorch.");
        }

        if (scorchVfx.ActiveScorchCount == 0)
        {
            WriteSuccessReport();
            Cleanup();
            FinishValidation(0);
            return;
        }

        if (SecondsInStage > LifetimeTimeoutSeconds)
        {
            throw new InvalidOperationException(
                "The cooled scorch did not fade and return to its pool.");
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

    static void WriteSuccessReport()
    {
        Directory.CreateDirectory("Logs");
        string[] lines =
        {
            "Result=PASS",
            "ValidationMethod=JumpAttack2GroundScorchV1",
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
            "SpawnCount=1",
            "WorldSpaceFixed=PASS",
            "ChangedPixels=" + changedPixelCount,
            "Screenshot=" + ScreenshotPath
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
                "ValidationMethod=JumpAttack2GroundScorchV1",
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
                "SawPreImpactSilence=" + sawPreImpactSilence,
                "ScreenshotCaptured=" + screenshotCaptured,
                "ChangedPixels=" + changedPixelCount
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
}
