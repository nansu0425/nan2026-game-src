using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class MannyRollPlayModeValidator
{
    // Validates the production full-body action graph in Play Mode.
    // Roll cooldown is intentionally disabled; chaining is covered by the
    // dedicated action-input-buffer validator.
    const string RequestPath =
        "Library/MannyRollValidation.request";
    const string ReportPath =
        "Logs/MannyRollValidationV5.txt";
    const string ScreenshotPath =
        "Logs/MannyRollForwardMidPose.png";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const int InitializationFrames = 36;
    const int PreparationFrames = 16;
    const int StartTimeoutFrames = 20;
    const int EndTimeoutFrames = 120;
    const int LocomotionRecoveryFrames = 30;
    const int ClothRecoveryTimeoutFrames = 30;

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

    static readonly string[] DirectionNames =
    {
        "F",
        "FL",
        "L",
        "BL",
        "B",
        "BR",
        "R",
        "FR"
    };

    static readonly float[] ExpectedRollDurations =
    {
        1.1f,
        0.9166667f,
        0.9166667f,
        1.1f,
        1.1f,
        1.1f,
        0.9166667f,
        0.9166667f
    };

    enum ValidationStage
    {
        Initialize,
        PrepareDirection,
        WaitDirectionStart,
        WaitDirectionEnd,
        WaitCooldown,
        PrepareMouseIndependent,
        WaitMouseIndependentStart,
        WaitMouseIndependentEnd,
        ValidateLocomotionRecovery,
        PrepareWall,
        WaitWallStart,
        WaitWallEnd,
        PrepareAirborne,
        CheckAirborne
    }

    static readonly List<string> DirectionResults = new();

    static ValidationStage stage;
    static int stageStartedFrame;
    static int lastObservedFrame;
    static int directionIndex;
    static int selectedDirectionIndex;
    static Vector3 validationOrigin;
    static Vector3 expectedDirection;
    static Vector3 rollStartPosition;
    static Quaternion rollStartRotation;
    static float maximumActionWeight;
    static float maximumLockedDirectionError;
    static float maximumFacingError;
    static float selectedRollDuration;
    static bool screenshotCaptured;
    static bool mouseIndependenceValidated;
    static bool locomotionRecoveryValidated;
    static bool wallValidated;
    static bool airborneRejected;
    static bool rollClothRestrictionValidated;
    static bool rollClothRecoveryValidated;
    static GameObject player;
    static GameObject wall;
    static BoxCollider wallCollider;
    static CharacterController characterController;
    static WebGLTestPlayerController playerController;
    static MannyMarkerSyncedLocomotion animationGraph;
    static DarkKnightRollClothController rollClothController;
    static Cloth rollCloth;
    static ClothSkinningCoefficient[] baselineRollClothCoefficients;
    static float baselineRollClothDamping;
    static float baselineRollClothWorldVelocityScale;
    static float baselineRollClothWorldAccelerationScale;

    static MannyRollPlayModeValidator()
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

        TryStart();
        EditorApplication.delayCall -= TryStart;
        EditorApplication.delayCall += TryStart;
    }

    [MenuItem("Tools/Nan2026/Validate WASD Full-Body Roll")]
    public static void RequestValidation()
    {
        if (SceneManager.GetActiveScene().path != ScenePath)
        {
            EditorSceneManager.OpenScene(
                ScenePath,
                OpenSceneMode.Single);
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

        stage = ValidationStage.Initialize;
        stageStartedFrame = Time.frameCount;
        lastObservedFrame = Time.frameCount - 1;
        EditorApplication.isPaused = true;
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

            if (Time.frameCount == lastObservedFrame)
            {
                EditorApplication.Step();
                return;
            }

            lastObservedFrame = Time.frameCount;
            switch (stage)
            {
                case ValidationStage.Initialize:
                    Initialize();
                    break;
                case ValidationStage.PrepareDirection:
                    PrepareDirection();
                    break;
                case ValidationStage.WaitDirectionStart:
                    WaitDirectionStart();
                    break;
                case ValidationStage.WaitDirectionEnd:
                    WaitDirectionEnd();
                    break;
                case ValidationStage.WaitCooldown:
                    WaitCooldown();
                    break;
                case ValidationStage.PrepareMouseIndependent:
                    PrepareMouseIndependent();
                    break;
                case ValidationStage.WaitMouseIndependentStart:
                    WaitMouseIndependentStart();
                    break;
                case ValidationStage.WaitMouseIndependentEnd:
                    WaitMouseIndependentEnd();
                    break;
                case ValidationStage.ValidateLocomotionRecovery:
                    ValidateLocomotionRecovery();
                    break;
                case ValidationStage.PrepareWall:
                    PrepareWall();
                    break;
                case ValidationStage.WaitWallStart:
                    WaitWallStart();
                    break;
                case ValidationStage.WaitWallEnd:
                    WaitWallEnd();
                    break;
                case ValidationStage.PrepareAirborne:
                    PrepareAirborne();
                    break;
                case ValidationStage.CheckAirborne:
                    CheckAirborne();
                    break;
            }

            if (EditorApplication.isPlaying)
                EditorApplication.Step();
        }
        catch (Exception exception)
        {
            WriteFailureReport(exception);
            Cleanup();
            FinishValidation(2);
        }
    }

    static void Initialize()
    {
        if (FramesInStage < InitializationFrames)
            return;

        player = GameObject.Find("Basic Character");
        if (player == null)
            throw new InvalidOperationException(
                "Basic Character was not found.");

        playerController =
            player.GetComponent<WebGLTestPlayerController>();
        characterController =
            player.GetComponent<CharacterController>();
        animationGraph =
            playerController?.MarkerSyncedLocomotion;
        rollClothController =
            player.GetComponentInChildren<DarkKnightRollClothController>(
                true);
        rollCloth = rollClothController?.TargetCloth;
        if (playerController == null ||
            characterController == null ||
            animationGraph == null ||
            rollClothController == null ||
            rollCloth == null)
        {
            throw new InvalidOperationException(
                "Roll or Dark Knight cloak validation components were not " +
                "found.");
        }

        if (!animationGraph.IsGraphReady ||
            !animationGraph.HasValidRollClips ||
            !animationGraph.UsesAnimationJobsForBodySeparation)
        {
            throw new InvalidOperationException(
                "The animation graph, body jobs, or its eight roll clips " +
                "are invalid.");
        }

        if (rollCloth.gameObject.name != "SKM_DKM_Cloak" ||
            rollClothController.IsRollConstraintActive ||
            !Mathf.Approximately(
                rollClothController.CurrentMaxDistanceScale,
                1f))
        {
            throw new InvalidOperationException(
                "The Dark Knight cloak did not start from its normal " +
                "constraint profile.");
        }

        baselineRollClothCoefficients =
            (ClothSkinningCoefficient[])rollCloth.coefficients.Clone();
        baselineRollClothDamping = rollCloth.damping;
        baselineRollClothWorldVelocityScale =
            rollCloth.worldVelocityScale;
        baselineRollClothWorldAccelerationScale =
            rollCloth.worldAccelerationScale;

        // Keep the eight unobstructed direction checks away from the four
        // permanent Test Box colliders around the scene origin.
        validationOrigin =
            new Vector3(
                8f,
                player.transform.position.y,
                8f);
        DirectionResults.Clear();
        directionIndex = 0;
        screenshotCaptured = false;
        mouseIndependenceValidated = false;
        locomotionRecoveryValidated = false;
        wallValidated = false;
        airborneRejected = false;
        rollClothRestrictionValidated = false;
        rollClothRecoveryValidated = false;
        playerController.SetEditorRunningOverride(false);
        BeginDirectionPreparation();
    }

    static void BeginDirectionPreparation()
    {
        ResetPlayer(validationOrigin, Quaternion.identity);
        playerController.SetEditorAimDirectionOverride(Vector3.forward);
        playerController.SetEditorMovementOverride(Vector2.zero);
        SetStage(ValidationStage.PrepareDirection);
    }

    static void PrepareDirection()
    {
        if (FramesInStage < PreparationFrames)
            return;

        expectedDirection =
            Quaternion.AngleAxis(
                DirectionAngles[directionIndex],
                Vector3.up) *
            Vector3.forward;
        ResetPlayer(validationOrigin, Quaternion.identity);
        playerController.SetEditorMovementOverride(
            WorldDirectionToCameraInput(expectedDirection));
        rollStartPosition = player.transform.position;
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitDirectionStart);
    }

    static void WaitDirectionStart()
    {
        if (!playerController.IsRolling)
        {
            if (FramesInStage > StartTimeoutFrames)
            {
                throw new InvalidOperationException(
                    $"Roll {DirectionNames[directionIndex]} did not start.");
            }

            return;
        }

        selectedDirectionIndex =
            animationGraph.CurrentRollDirectionIndex;
        selectedRollDuration =
            animationGraph.CurrentRollDuration;
        rollStartRotation = player.transform.rotation;
        maximumActionWeight = animationGraph.FullBodyActionWeight;
        maximumLockedDirectionError = Vector3.Angle(
            playerController.CurrentRollDirection,
            expectedDirection);
        maximumFacingError = 0f;

        // Deliberately change both inputs after the montage starts. The
        // physical roll direction and the character root must stay locked.
        playerController.SetEditorMovementOverride(
            WorldDirectionToCameraInput(-expectedDirection));
        playerController.SetEditorAimDirectionOverride(Vector3.right);
        if (directionIndex == 0)
            playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitDirectionEnd);
    }

    static void WaitDirectionEnd()
    {
        if (playerController.IsRolling)
        {
            if (!rollClothRestrictionValidated &&
                directionIndex == 0 &&
                playerController.RollNormalizedTime >= 0.1f)
            {
                ValidateRollClothRestriction();
                rollClothRestrictionValidated = true;
            }

            maximumActionWeight = Mathf.Max(
                maximumActionWeight,
                animationGraph.FullBodyActionWeight);
            maximumLockedDirectionError = Mathf.Max(
                maximumLockedDirectionError,
                Vector3.Angle(
                    playerController.CurrentRollDirection,
                    expectedDirection));
            maximumFacingError = Mathf.Max(
                maximumFacingError,
                Quaternion.Angle(
                    rollStartRotation,
                    player.transform.rotation));

            if (!screenshotCaptured &&
                directionIndex == 0 &&
                playerController.RollNormalizedTime >= 0.45f)
            {
                CaptureCamera();
                screenshotCaptured = true;
            }

            if (FramesInStage > EndTimeoutFrames)
            {
                throw new InvalidOperationException(
                    $"Roll {DirectionNames[directionIndex]} did not end.");
            }

            return;
        }

        Vector3 displacement =
            player.transform.position - rollStartPosition;
        displacement.y = 0f;
        float distance = displacement.magnitude;
        float directionError =
            displacement.sqrMagnitude > 0.0001f
                ? Vector3.Angle(displacement, expectedDirection)
                : 180f;
        float expectedDistance = playerController.RollDistance;

        bool valid =
            selectedDirectionIndex == directionIndex &&
            Mathf.Abs(distance - expectedDistance) <= 0.15f &&
            directionError <= 1f &&
            maximumLockedDirectionError <= 0.1f &&
            maximumFacingError <= 0.5f &&
            maximumActionWeight >= 0.95f &&
            Mathf.Abs(
                selectedRollDuration -
                ExpectedRollDurations[directionIndex]) <= 0.005f &&
            !animationGraph.IsPlayingFullBodyAction &&
            animationGraph.FullBodyActionWeight <= 0.001f;
        string directionResult =
            string.Join(
                ",",
                $"Direction={DirectionNames[directionIndex]}",
                $"Selected={selectedDirectionIndex}",
                $"Distance={Format(distance)}",
                $"DirectionError={Format(directionError)}",
                $"LockedDirectionError=" +
                $"{Format(maximumLockedDirectionError)}",
                $"FacingError={Format(maximumFacingError)}",
                $"Duration={Format(selectedRollDuration)}",
                $"ExpectedDuration=" +
                $"{Format(ExpectedRollDurations[directionIndex])}",
                $"MaxActionWeight={Format(maximumActionWeight)}",
                $"Valid={valid}");
        DirectionResults.Add(directionResult);
        if (!valid)
        {
            throw new InvalidOperationException(
                $"Roll {DirectionNames[directionIndex]} failed validation. " +
                directionResult);
        }
        if (directionIndex == 0 && !rollClothRestrictionValidated)
        {
            throw new InvalidOperationException(
                "The cloak roll constraint profile was never observed.");
        }

        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorAimDirectionOverride(Vector3.forward);
        directionIndex++;
        SetStage(ValidationStage.WaitCooldown);
    }

    static void WaitCooldown()
    {
        if (playerController.RollCooldownRemaining > 0f)
            return;

        if (directionIndex >= 1)
        {
            // With no gameplay cooldown, wait for the cloth controller's
            // authored 0.2-second recovery instead of using cooldown time as
            // an implicit delay.
            bool clothStillRecovering =
                rollClothController.IsRollConstraintActive ||
                !Mathf.Approximately(
                    rollClothController.CurrentMaxDistanceScale,
                    1f);
            if (clothStillRecovering &&
                FramesInStage <= ClothRecoveryTimeoutFrames)
            {
                return;
            }

            if (clothStillRecovering ||
                !rollClothRecoveryValidated)
            {
                ValidateRollClothRecovery();
                rollClothRecoveryValidated = true;
            }
        }

        if (directionIndex < DirectionAngles.Length)
        {
            BeginDirectionPreparation();
            return;
        }

        if (!mouseIndependenceValidated)
        {
            BeginMouseIndependentPreparation();
            return;
        }

        if (!wallValidated)
        {
            BeginWallPreparation();
            return;
        }

        BeginAirbornePreparation();
    }

    static void BeginMouseIndependentPreparation()
    {
        ResetPlayer(
            validationOrigin,
            Quaternion.LookRotation(Vector3.right, Vector3.up));
        playerController.SetEditorAimDirectionOverride(Vector3.right);
        playerController.SetEditorMovementOverride(Vector2.zero);
        SetStage(ValidationStage.PrepareMouseIndependent);
    }

    static void PrepareMouseIndependent()
    {
        if (FramesInStage < PreparationFrames)
            return;

        Vector3 cameraForward = Camera.main.transform.forward;
        cameraForward.y = 0f;
        expectedDirection = cameraForward.normalized;
        ResetPlayer(
            validationOrigin,
            Quaternion.LookRotation(Vector3.right, Vector3.up));
        playerController.SetEditorMovementOverride(Vector2.up);
        rollStartPosition = player.transform.position;
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitMouseIndependentStart);
    }

    static void WaitMouseIndependentStart()
    {
        if (!playerController.IsRolling)
        {
            if (FramesInStage > StartTimeoutFrames)
            {
                throw new InvalidOperationException(
                    "The mouse-independent W roll did not start.");
            }

            return;
        }

        selectedDirectionIndex =
            animationGraph.CurrentRollDirectionIndex;
        rollStartRotation = player.transform.rotation;
        maximumActionWeight = animationGraph.FullBodyActionWeight;
        maximumLockedDirectionError = 0f;
        maximumFacingError = 0f;
        playerController.SetEditorMovementOverride(Vector2.left);
        playerController.SetEditorAimDirectionOverride(Vector3.back);
        SetStage(ValidationStage.WaitMouseIndependentEnd);
    }

    static void WaitMouseIndependentEnd()
    {
        if (playerController.IsRolling)
        {
            maximumActionWeight = Mathf.Max(
                maximumActionWeight,
                animationGraph.FullBodyActionWeight);
            maximumLockedDirectionError = Mathf.Max(
                maximumLockedDirectionError,
                Vector3.Angle(
                    playerController.CurrentRollDirection,
                    expectedDirection));
            maximumFacingError = Mathf.Max(
                maximumFacingError,
                Quaternion.Angle(
                    rollStartRotation,
                    player.transform.rotation));

            if (FramesInStage > EndTimeoutFrames)
            {
                throw new InvalidOperationException(
                    "The mouse-independent W roll did not end.");
            }

            return;
        }

        Vector3 displacement =
            player.transform.position - rollStartPosition;
        displacement.y = 0f;
        float localAngle = Vector3.SignedAngle(
            Vector3.right,
            expectedDirection,
            Vector3.up);
        int expectedClipIndex =
            FindNearestDirectionIndex(localAngle);
        mouseIndependenceValidated =
            displacement.sqrMagnitude > 0.0001f &&
            Mathf.Abs(
                displacement.magnitude -
                playerController.RollDistance) <= 0.15f &&
            Vector3.Angle(displacement, expectedDirection) <= 1f &&
            selectedDirectionIndex == expectedClipIndex &&
            maximumLockedDirectionError <= 0.1f &&
            maximumFacingError <= 0.5f &&
            maximumActionWeight >= 0.95f;
        if (!mouseIndependenceValidated)
        {
            throw new InvalidOperationException(
                "W roll direction was affected by mouse aim.");
        }

        playerController.SetEditorMovementOverride(Vector2.up);
        playerController.SetEditorAimDirectionOverride(Vector3.forward);
        SetStage(ValidationStage.ValidateLocomotionRecovery);
    }

    static void ValidateLocomotionRecovery()
    {
        if (FramesInStage < LocomotionRecoveryFrames)
            return;

        locomotionRecoveryValidated =
            !playerController.IsRolling &&
            !animationGraph.IsPlayingFullBodyAction &&
            animationGraph.FullBodyActionWeight <= 0.001f &&
            playerController.IsLocomotionMoving &&
            playerController.CurrentPlanarSpeed >= 2.5f;
        if (!locomotionRecoveryValidated)
        {
            throw new InvalidOperationException(
                "Locomotion did not recover after the roll montage.");
        }

        playerController.SetEditorMovementOverride(Vector2.zero);
        SetStage(ValidationStage.WaitCooldown);
    }

    static void BeginWallPreparation()
    {
        ResetPlayer(validationOrigin, Quaternion.identity);
        playerController.SetEditorAimDirectionOverride(Vector3.forward);
        playerController.SetEditorMovementOverride(Vector2.zero);

        wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "Roll Validation Wall";
        wall.transform.position =
            validationOrigin + Vector3.forward * 3f;
        wall.transform.localScale = new Vector3(5f, 3f, 0.5f);
        wallCollider = wall.GetComponent<BoxCollider>();
        Physics.SyncTransforms();
        SetStage(ValidationStage.PrepareWall);
    }

    static void PrepareWall()
    {
        if (FramesInStage < PreparationFrames)
            return;

        ResetPlayer(validationOrigin, Quaternion.identity);
        expectedDirection = Vector3.forward;
        playerController.SetEditorMovementOverride(
            WorldDirectionToCameraInput(expectedDirection));
        rollStartPosition = player.transform.position;
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitWallStart);
    }

    static void WaitWallStart()
    {
        if (!playerController.IsRolling)
        {
            if (FramesInStage > StartTimeoutFrames)
            {
                throw new InvalidOperationException(
                    "The wall-collision roll did not start.");
            }

            return;
        }

        SetStage(ValidationStage.WaitWallEnd);
    }

    static void WaitWallEnd()
    {
        if (playerController.IsRolling)
        {
            if (FramesInStage > EndTimeoutFrames)
            {
                throw new InvalidOperationException(
                    "The wall-collision roll did not end.");
            }

            return;
        }

        Vector3 displacement =
            player.transform.position - rollStartPosition;
        displacement.y = 0f;
        bool overlaps = Physics.ComputePenetration(
            characterController,
            characterController.transform.position,
            characterController.transform.rotation,
            wallCollider,
            wallCollider.transform.position,
            wallCollider.transform.rotation,
            out _,
            out _);
        wallValidated =
            displacement.magnitude > 0.5f &&
            displacement.magnitude <
                playerController.RollDistance - 0.25f &&
            !overlaps;
        if (!wallValidated)
        {
            throw new InvalidOperationException(
                "CharacterController wall collision failed during roll.");
        }

        UnityEngine.Object.DestroyImmediate(wall);
        wall = null;
        wallCollider = null;
        playerController.SetEditorMovementOverride(Vector2.zero);
        SetStage(ValidationStage.WaitCooldown);
    }

    static void BeginAirbornePreparation()
    {
        ResetPlayer(
            validationOrigin + Vector3.up * 3f,
            Quaternion.identity);
        playerController.SetEditorAimDirectionOverride(Vector3.forward);
        playerController.SetEditorMovementOverride(Vector2.zero);
        SetStage(ValidationStage.PrepareAirborne);
    }

    static void PrepareAirborne()
    {
        if (FramesInStage < 3)
            return;

        playerController.SetEditorMovementOverride(Vector2.up);
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.CheckAirborne);
    }

    static void CheckAirborne()
    {
        if (FramesInStage < 2)
            return;

        airborneRejected = !playerController.IsRolling;
        if (!airborneRejected)
        {
            throw new InvalidOperationException(
                "An airborne roll was accepted.");
        }
        if (rollClothController.IsRollConstraintActive ||
            !Mathf.Approximately(
                rollClothController.CurrentMaxDistanceScale,
                1f))
        {
            throw new InvalidOperationException(
                "A rejected airborne roll activated the cloak profile.");
        }

        WritePassReport();
        Cleanup();
        FinishValidation(0);
    }

    static void ResetPlayer(
        Vector3 position,
        Quaternion rotation)
    {
        characterController.enabled = false;
        player.transform.SetPositionAndRotation(position, rotation);
        characterController.enabled = true;
        Physics.SyncTransforms();
    }

    static Vector2 WorldDirectionToCameraInput(
        Vector3 worldDirection)
    {
        if (Camera.main == null)
            throw new InvalidOperationException("Main Camera was not found.");

        Vector3 cameraForward = Camera.main.transform.forward;
        Vector3 cameraRight = Camera.main.transform.right;
        cameraForward.y = 0f;
        cameraRight.y = 0f;
        cameraForward.Normalize();
        cameraRight.Normalize();
        worldDirection.y = 0f;
        worldDirection.Normalize();
        return Vector2.ClampMagnitude(
            new Vector2(
                Vector3.Dot(worldDirection, cameraRight),
                Vector3.Dot(worldDirection, cameraForward)),
            1f);
    }

    static void CaptureCamera()
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;

        Directory.CreateDirectory("Logs");
        const int width = 1280;
        const int height = 720;
        RenderTexture renderTexture =
            RenderTexture.GetTemporary(width, height, 24);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        float previousFieldOfView = camera.fieldOfView;
        Texture2D screenshot =
            new(width, height, TextureFormat.RGB24, false);

        try
        {
            camera.fieldOfView = 12f;
            camera.targetTexture = renderTexture;
            camera.Render();
            RenderTexture.active = renderTexture;
            screenshot.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            screenshot.Apply();
            File.WriteAllBytes(
                ScreenshotPath,
                screenshot.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previousTarget;
            camera.fieldOfView = previousFieldOfView;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(renderTexture);
            UnityEngine.Object.DestroyImmediate(screenshot);
        }
    }

    static void WritePassReport()
    {
        Directory.CreateDirectory("Logs");
        List<string> reportLines = new()
        {
            "Result=PASS",
            "ValidationMethod=WASDFullBodyActionSlotAnimationJobsV5",
            $"DirectionCount={DirectionResults.Count}",
            "BodySeparationJobsActive=True",
            $"RollClothRestriction={rollClothRestrictionValidated}",
            $"RollClothRecovery={rollClothRecoveryValidated}",
            "RollCooldownDisabled=True",
            $"MouseIndependent={mouseIndependenceValidated}",
            $"LocomotionRecovery={locomotionRecoveryValidated}",
            $"WallCollisionValid={wallValidated}",
            $"AirborneRejected={airborneRejected}",
            $"Screenshot={Path.GetFullPath(ScreenshotPath)}"
        };
        reportLines.AddRange(DirectionResults);
        File.WriteAllLines(ReportPath, reportLines);
        Debug.Log(
            "NAN2026_ROLL_VALIDATION: " +
            string.Join(" | ", reportLines));
    }

    static void WriteFailureReport(Exception exception)
    {
        Directory.CreateDirectory("Logs");
        File.WriteAllLines(
            ReportPath,
            new[]
            {
                "Result=FAIL",
                "ValidationMethod=WASDFullBodyActionSlotAnimationJobsV5",
                $"Exception={exception.GetType().Name}: " +
                exception.Message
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

        if (wall != null)
            UnityEngine.Object.DestroyImmediate(wall);
        wall = null;
        wallCollider = null;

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

    static void SetStage(ValidationStage nextStage)
    {
        stage = nextStage;
        stageStartedFrame = Time.frameCount;
    }

    static int FramesInStage =>
        Time.frameCount - stageStartedFrame;

    static void ValidateRollClothRestriction()
    {
        if (!rollClothController.IsAtRollProfile ||
            !Mathf.Approximately(
                rollClothController.CurrentMaxDistanceScale,
                rollClothController.RollMaxDistanceScale) ||
            !Mathf.Approximately(rollCloth.damping, 0.9f) ||
            !Mathf.Approximately(
                rollCloth.worldVelocityScale,
                0.05f) ||
            !Mathf.Approximately(
                rollCloth.worldAccelerationScale,
                0.05f))
        {
            throw new InvalidOperationException(
                "The cloak did not enter the expected roll profile.");
        }

        ClothSkinningCoefficient[] current = rollCloth.coefficients;
        if (current.Length != baselineRollClothCoefficients.Length)
        {
            throw new InvalidOperationException(
                "The cloak coefficient count changed during roll.");
        }

        float expectedScale =
            rollClothController.RollMaxDistanceScale;
        for (int index = 0; index < current.Length; index++)
        {
            float baseline =
                baselineRollClothCoefficients[index].maxDistance;
            float expected =
                baseline > 0f &&
                baseline < float.MaxValue * 0.5f
                    ? baseline * expectedScale
                    : baseline;
            if (!ApproximatelyClothValue(
                    current[index].maxDistance,
                    expected) ||
                !ApproximatelyClothValue(
                    current[index].collisionSphereDistance,
                    baselineRollClothCoefficients[index]
                        .collisionSphereDistance))
            {
                throw new InvalidOperationException(
                    "The cloak roll coefficient map is invalid at vertex " +
                    index + ".");
            }
        }
    }

    static void ValidateRollClothRecovery()
    {
        if (rollClothController.IsRollConstraintActive ||
            !Mathf.Approximately(
                rollClothController.CurrentMaxDistanceScale,
                1f) ||
            !Mathf.Approximately(
                rollCloth.damping,
                baselineRollClothDamping) ||
            !Mathf.Approximately(
                rollCloth.worldVelocityScale,
                baselineRollClothWorldVelocityScale) ||
            !Mathf.Approximately(
                rollCloth.worldAccelerationScale,
                baselineRollClothWorldAccelerationScale))
        {
            throw new InvalidOperationException(
                "The cloak did not restore its normal profile after roll.");
        }

        ClothSkinningCoefficient[] current = rollCloth.coefficients;
        if (current.Length != baselineRollClothCoefficients.Length)
        {
            throw new InvalidOperationException(
                "The restored cloak coefficient count is invalid.");
        }

        for (int index = 0; index < current.Length; index++)
        {
            if (!ApproximatelyClothValue(
                    current[index].maxDistance,
                    baselineRollClothCoefficients[index].maxDistance) ||
                !ApproximatelyClothValue(
                    current[index].collisionSphereDistance,
                    baselineRollClothCoefficients[index]
                        .collisionSphereDistance))
            {
                throw new InvalidOperationException(
                    "The cloak profile did not restore vertex " + index + ".");
            }
        }
    }

    static bool ApproximatelyClothValue(float left, float right)
    {
        if (left >= float.MaxValue * 0.5f ||
            right >= float.MaxValue * 0.5f)
        {
            return left == right;
        }

        return Mathf.Abs(left - right) <= 0.0001f;
    }

    static string Format(float value)
    {
        return value.ToString(
            "0.000",
            CultureInfo.InvariantCulture);
    }

    static int FindNearestDirectionIndex(float angle)
    {
        int bestIndex = 0;
        float bestDifference = float.PositiveInfinity;
        for (int index = 0; index < DirectionAngles.Length; index++)
        {
            float difference = Mathf.Abs(
                Mathf.DeltaAngle(
                    DirectionAngles[index],
                    angle));
            if (difference < bestDifference)
            {
                bestDifference = difference;
                bestIndex = index;
            }
        }

        return bestIndex;
    }
}
