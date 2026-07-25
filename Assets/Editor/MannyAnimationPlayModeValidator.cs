using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class MannyAnimationPlayModeValidator
{
    const string RequestPath = "Library/MannyAnimationValidation.request";
    const string ReportPath = "Logs/MannyAnimationValidation.txt";
    const string ScreenshotPath = "Logs/MannyAnimationValidation.png";
    const string ScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string ValidationMethod = "DeformedMeshBoundsAndFixedCameraV3";
    const float InputDuration = 0.9f;

    static int stage;
    static double stageStartedAt;
    static Vector3 startPosition;
    static Bounds idleBounds;
    static float idleSpeed;
    static Quaternion startCameraRotation;
    static Animator animator;
    static GameObject player;
    static WebGLTestPlayerController playerController;

    static MannyAnimationPlayModeValidator()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        EditorApplication.delayCall += TryStart;
    }

    [MenuItem("Tools/Nan2026/Validate Manny Animation Test")]
    public static void RequestValidation()
    {
        if (Application.isBatchMode &&
            SceneManager.GetActiveScene().path != ScenePath)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        Directory.CreateDirectory("Library");
        File.WriteAllText(RequestPath, "run");
        TryStart();
    }

    static void TryStart()
    {
        if (!File.Exists(RequestPath))
            return;

        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += TryStart;
            return;
        }

        if (!EditorApplication.isPlaying)
        {
            EditorApplication.isPlaying = true;
            return;
        }

        stage = 0;
        stageStartedAt = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode &&
            File.Exists(RequestPath))
        {
            EditorApplication.delayCall += TryStart;
        }

        if (state == PlayModeStateChange.EnteredEditMode)
            EditorApplication.update -= Tick;
    }

    static void Tick()
    {
        try
        {
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.update -= Tick;
                return;
            }

            if (stage == 0)
            {
                if (EditorApplication.timeSinceStartup - stageStartedAt < 0.8)
                    return;

                player = GameObject.Find("Basic Character");
                if (player == null)
                    throw new InvalidOperationException("Basic Character was not found.");

                animator = player.GetComponentInChildren<Animator>();
                if (animator == null)
                    throw new InvalidOperationException("Manny Animator was not found.");

                playerController =
                    player.GetComponent<WebGLTestPlayerController>();
                if (playerController == null)
                    throw new InvalidOperationException(
                        "WebGLTestPlayerController was not found.");

                startPosition = player.transform.position;
                idleSpeed = animator.GetFloat("Speed");
                idleBounds = GetDeformedRendererBounds(
                    player.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                if (Camera.main == null)
                    throw new InvalidOperationException("Main Camera was not found.");
                startCameraRotation = Camera.main.transform.rotation;
                playerController.SetEditorMovementOverride(Vector2.up);
                stage = 1;
                stageStartedAt = EditorApplication.timeSinceStartup;
                return;
            }

            if (stage == 1 &&
                EditorApplication.timeSinceStartup - stageStartedAt >= InputDuration)
            {
                bool passed = WriteReportAndScreenshot();
                playerController.SetEditorMovementOverride(null);
                File.Delete(RequestPath);
                EditorApplication.update -= Tick;
                FinishValidation(passed ? 0 : 2);
            }
        }
        catch (Exception exception)
        {
            if (playerController != null)
                playerController.SetEditorMovementOverride(null);
            WriteFailureReport(exception);
            if (File.Exists(RequestPath))
                File.Delete(RequestPath);
            EditorApplication.update -= Tick;
            FinishValidation(2);
        }
    }

    static void FinishValidation(int exitCode)
    {
        if (Application.isBatchMode)
        {
            EditorApplication.Exit(exitCode);
            return;
        }

        EditorApplication.isPlaying = false;
    }

    static bool WriteReportAndScreenshot()
    {
        Directory.CreateDirectory("Logs");
        float speed = animator.GetFloat("Speed");
        float movementDistance =
            Vector3.Distance(startPosition, player.transform.position);
        float cameraRotationDelta = Quaternion.Angle(
            startCameraRotation,
            Camera.main.transform.rotation);
        Bounds bounds = GetDeformedRendererBounds(
            player.GetComponentsInChildren<SkinnedMeshRenderer>(true));
        bool idleUpright =
            idleBounds.size.y > Mathf.Max(idleBounds.size.x, idleBounds.size.z);
        bool upright = bounds.size.y > Mathf.Max(bounds.size.x, bounds.size.z);
        bool passed =
            idleSpeed <= 0.1f &&
            idleUpright &&
            speed >= 0.8f &&
            movementDistance >= 0.5f &&
            cameraRotationDelta <= 0.01f &&
            upright &&
            !animator.applyRootMotion;

        CaptureCamera();

        string report = string.Join(
            Environment.NewLine,
            $"Result={(passed ? "PASS" : "FAIL")}",
            $"ValidationMethod={ValidationMethod}",
            $"IdleSpeed={idleSpeed.ToString("0.000", CultureInfo.InvariantCulture)}",
            $"IdleBoundsSize={FormatVector(idleBounds.size)}",
            $"IdleUpright={idleUpright}",
            $"AnimatorSpeed={speed.ToString("0.000", CultureInfo.InvariantCulture)}",
            $"MovementDistance={movementDistance.ToString("0.000", CultureInfo.InvariantCulture)}",
            $"CameraRotationDelta={cameraRotationDelta.ToString("0.000", CultureInfo.InvariantCulture)}",
            $"BoundsSize={FormatVector(bounds.size)}",
            $"Upright={upright}",
            $"ApplyRootMotion={animator.applyRootMotion}",
            $"Controller={animator.runtimeAnimatorController?.name ?? "None"}",
            $"Screenshot={Path.GetFullPath(ScreenshotPath)}");
        File.WriteAllText(ReportPath, report);
        Debug.Log($"NAN2026_MANNY_VALIDATION: {report.Replace(Environment.NewLine, " | ")}");
        return passed;
    }

    static Bounds GetDeformedRendererBounds(SkinnedMeshRenderer[] renderers)
    {
        if (renderers.Length == 0)
            throw new InvalidOperationException("Manny has no SkinnedMeshRenderer.");

        Bounds bounds = default;
        bool hasVertex = false;

        foreach (SkinnedMeshRenderer renderer in renderers)
        {
            Mesh bakedMesh = new()
            {
                name = "Manny Validation Baked Mesh"
            };

            try
            {
                renderer.BakeMesh(bakedMesh);
                foreach (Vector3 vertex in bakedMesh.vertices)
                {
                    Vector3 worldVertex =
                        renderer.transform.TransformPoint(vertex);
                    if (!hasVertex)
                    {
                        bounds = new Bounds(worldVertex, Vector3.zero);
                        hasVertex = true;
                    }
                    else
                    {
                        bounds.Encapsulate(worldVertex);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bakedMesh);
            }
        }

        if (!hasVertex)
            throw new InvalidOperationException("Manny mesh has no vertices.");

        return bounds;
    }

    static void CaptureCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
            throw new InvalidOperationException("Main Camera was not found.");

        const int width = 1280;
        const int height = 720;
        RenderTexture renderTexture =
            RenderTexture.GetTemporary(width, height, 24);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Texture2D screenshot = new(width, height, TextureFormat.RGB24, false);

        try
        {
            camera.targetTexture = renderTexture;
            camera.Render();
            RenderTexture.active = renderTexture;
            screenshot.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            screenshot.Apply();
            File.WriteAllBytes(ScreenshotPath, screenshot.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(renderTexture);
            UnityEngine.Object.DestroyImmediate(screenshot);
        }
    }

    static void WriteFailureReport(Exception exception)
    {
        Directory.CreateDirectory("Logs");
        string report =
            $"Result=FAIL{Environment.NewLine}" +
            $"Exception={exception.GetType().Name}: {exception.Message}";
        File.WriteAllText(ReportPath, report);
        Debug.LogException(exception);
    }

    static string FormatVector(Vector3 value)
    {
        return string.Join(
            ",",
            value.x.ToString("0.000", CultureInfo.InvariantCulture),
            value.y.ToString("0.000", CultureInfo.InvariantCulture),
            value.z.ToString("0.000", CultureInfo.InvariantCulture));
    }
}
