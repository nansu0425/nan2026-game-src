using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 로코모션의 <b>자동 인수 테스트</b>. Play Mode 에 들어가 가짜 입력을 주입하고,
/// 캐릭터가 실제로 의도대로 서고·걷고·바라보는지를 수십 개 조건으로 측정한다.
///
/// <para><b>왜 Play Mode 가 필요한가</b> — 검사 대상이 런타임에만 관측되기 때문이다.
/// 애니메이터 블렌드 가중치, 실제 이동 거리, 마커 위상, 발 궤적의 주축(샘플을 모아
/// PCA 로 계산) 같은 값은 에디터 정지 상태에서 읽을 수 없다.</para>
///
/// <para><b>언제 도는가</b> — <c>Tools/Nan2026/Validate Manny Animation Test</c> 메뉴가
/// <see cref="RequestPath"/> 에 요청 파일을 만들 때만 돈다. 요청 파일이 없으면
/// <see cref="TryStart"/> 가 즉시 빠져나가므로, 그냥 프로젝트를 여는 것만으로는
/// 아무 일도 일어나지 않는다. 검증이 끝나면 요청 파일을 지운다.</para>
///
/// <para><b>주의</b> — 검증 도중 Unity 가 비정상 종료되면 요청 파일이 <c>Library/</c> 에
/// 남는다. 그러면 다음부터 프로젝트를 열 때마다 Play Mode 가 자동 진입한다. 검증이
/// 한 번 완주하면 스스로 풀리지만, 급하면 그 파일을 직접 지우면 된다.</para>
///
/// <para><b>왜 만들었나</b> — UE 마네킹을 Unity 로 가져올 때 축 차이로 <b>캐릭터가
/// 눕는</b> 문제가 있었다(Documentation/ASSET_PIPELINE.md §3-3 에 실측 기록). 그 회귀를
/// 사람 눈에 의존하지 않고 잡으려는 것이 출발점이며, <see cref="IsUpright"/> 검사가
/// 그 흔적이다. 이후 마커 동기화·조준 분리까지 검사 범위가 넓어졌다.</para>
///
/// <para><b>batchmode</b> — <see cref="Application.isBatchMode"/> 이면 종료 코드로
/// 결과를 낸다(0 = PASS, 2 = FAIL). CLI 헤드리스 실행을 전제로 한 설계다.
/// <code>
/// Unity.exe -batchmode -projectPath . \
///   -executeMethod MannyAnimationPlayModeValidator.RequestValidation -logFile -
/// </code>
/// 결과는 <see cref="ReportPath"/> 와 스크린샷 4장으로도 남는다.</para>
///
/// <para><b>유지보수 주의</b> — <c>ValidateControllerStructure</c> 가 Manny 의 컨트롤러
/// 구조(상태 이름 <c>FMC Base Locomotion</c>, 블렌드 트리 자식 27개, 파라미터 이름 등)를
/// 하드코딩한다. 캐릭터나 컨트롤러 구성이 바뀌면 이 검증도 함께 갱신해야 하며,
/// 그러지 않으면 실제 문제가 없어도 FAIL 이 난다.</para>
/// </summary>
[InitializeOnLoad]
public static class MannyAnimationPlayModeValidator
{
    const string RequestPath =
        "Library/MannyAnimationValidation.request";
    const string ReportPath =
        "Logs/MannyAnimationValidation.txt";
    const string ScreenshotPath =
        "Logs/MannyAnimationValidation.png";
    const string FirstAimScreenshotPath =
        "Logs/MannyFMCBaseAimRight.png";
    const string SecondAimScreenshotPath =
        "Logs/MannyFMCBaseAimLeft.png";
    const string MarkerRegressionScreenshotPath =
        "Logs/MannyMarkerSyncedDirection112_5.png";
    const string BodyJobAimScreenshotPath =
        "Logs/MannyUpperBodyAimJob.png";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const string ValidationMethod =
        "DarkKnightDirectionalLocomotionAnimationJobsV8";
    const int InitializationFrames = 48;
    const int IdleAimSettleFrames = 50;
    const int MovingSettleFrames = 75;
    const int AimSwapSettleFrames = 60;
    const int StopSettleFrames = 60;
    const int StableIdleFrames = 24;
    const int MarkerPreseedFrames = 60;
    const int MarkerExactSettleFrames = 150;
    const int MarkerFootSampleStartFrame = 30;
    const int BoundaryJitterFramesPerOffset = 6;
    const int MarkerFinalStopFrames = 45;
    const float MarkerPreseedDirection = 90f;
    const float MarkerExactAimOffset = -22.5f;
    const float MarkerExactDirection = 112.5f;
    const float MarkerExpectedWarp = 22.5f;

    static readonly Vector3 MovementDirection = Vector3.forward;
    static readonly Vector3 FirstAimDirection = Vector3.right;
    static readonly Vector3 SecondAimDirection = Vector3.left;
    static readonly float[] BoundaryJitterAimOffsets =
    {
        -20f,
        -25f,
        -20f,
        -25f,
        -20f,
        -25f
    };

    static int stage;
    static int stageStartedFrame;
    static int lastObservedFrame;
    static Vector3 stageStartPosition;
    static Quaternion headingBeforeAimSwap;
    static Quaternion startCameraRotation;
    static Animator animator;
    static GameObject player;
    static WebGLTestPlayerController playerController;
    static MannyMarkerSyncedLocomotion markerSyncedLocomotion;
    static Vector3 markerCameraForward;
    static Vector3 markerCameraRight;
    static Vector3 markerExactAimDirection;
    static int boundaryJitterIndex;
    static Transform markerPelvis;
    static Transform markerLeftFoot;
    static Transform markerRightFoot;
    static readonly List<Vector2> MarkerLeftFootSamples = new();
    static readonly List<Vector2> MarkerRightFootSamples = new();

    static float idleDrift;
    static float idleFacingError;
    static float idleGroundSpeed;
    static float firstMoveDistance;
    static float firstMoveDirectionError;
    static float firstFacingError;
    static float firstDirectionParameterError;
    static float firstGroundSpeedParameterError;
    static float firstSpeedError;
    static float firstAimYaw;
    static float firstAimWeight;
    static bool firstSideRunBlocked;
    static float secondMoveDistance;
    static float secondMoveDirectionError;
    static float secondFacingError;
    static float facingRotationFromAimSwap;
    static float secondDirectionParameterError;
    static float secondGroundSpeedParameterError;
    static float secondSpeedError;
    static float secondAimYaw;
    static float secondAimWeight;
    static bool secondSideRunBlocked;
    static float forwardRunSpeedError;
    static float forwardRunGroundSpeedError;
    static float forwardRunDirectionError;
    static bool forwardRunDirectionAllowed;
    static bool forwardRunActive;
    static float stoppedFacingError;
    static float stoppedAimYaw;
    static float stoppedAimWeight;
    static float stoppedSpeed;
    static float stoppedGroundSpeed;
    static float stableIdleDrift;
    static bool markerComponentExists;
    static bool markerProfileValid;
    static bool markerGraphReady;
    static bool bodySeparationJobsActive;
    static bool bodySeparationJobsStayedActive;
    static bool bodyJobAimScreenshotCaptured;
    static int bodySeparationJobSampleCount;
    static float peakAppliedUpperBodyAimYaw;
    static float maximumUpperBodyAimJobDataError;
    static float markerPreseedMoveDistance;
    static float markerPreseedMoveDirectionError;
    static float markerPreseedFacingError;
    static float markerPreseedRawDirection;
    static float markerPreseedDirectionError;
    static float markerPreseedAnchorAngle;
    static float markerPreseedAnchorError;
    static float markerExactAimOffsetError;
    static float markerExactScenarioDirectionError;
    static float markerExactMoveDistance;
    static float markerExactMoveDirectionError;
    static float markerExactFacingError;
    static float markerExactRawDirection;
    static float markerExactDirectionError;
    static float markerExactAnimatorDirectionError;
    static float markerExactAnchorAngle;
    static float markerExactAnchorError;
    static float markerExactOrientationWarpAngle;
    static float markerExactOrientationWarpError;
    static float markerExactLowerBodyDirectionAngle;
    static float markerExactLowerBodyDirectionError;
    static int markerExactActiveDirectionalClipCount;
    static float markerExactPhase;
    static bool markerExactPhaseValid;
    static bool markerFootTrajectoryValid;
    static float markerLeftFootSwingAxisError;
    static float markerRightFootSwingAxisError;
    static float markerLeftFootSwingSpan;
    static float markerRightFootSwingSpan;
    static int boundarySectorSwitchCountBefore;
    static int boundarySectorSwitchCountAfter;
    static float boundaryFinalAnchorAngle;
    static float boundaryFinalAnchorError;
    static float boundaryFinalPhase;
    static bool boundaryFinalPhaseValid;

    static MannyAnimationPlayModeValidator()
    {
        EditorApplication.playModeStateChanged -=
            OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged +=
            OnPlayModeStateChanged;
        EditorApplication.delayCall += TryStart;
    }

    [MenuItem("Tools/Nan2026/Validate Manny Animation Test")]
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

        stage = 0;
        stageStartedFrame = Time.frameCount;
        lastObservedFrame = Time.frameCount - 1;
        EditorApplication.isPaused = true;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void OnPlayModeStateChanged(
        PlayModeStateChange state)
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
            CaptureProceduralBodyJobSample();
            switch (stage)
            {
                case 0:
                    InitializeValidation();
                    break;
                case 1:
                    CaptureIdleAndBeginMoving();
                    break;
                case 2:
                    CaptureFirstAimAndSwap();
                    break;
                case 3:
                    CaptureSecondAimAndBeginForwardRun();
                    break;
                case 4:
                    CaptureForwardRunAndStop();
                    break;
                case 5:
                    CaptureStoppedState();
                    break;
                case 6:
                    CaptureStableIdleAndBeginMarkerPreseed();
                    break;
                case 7:
                    CaptureMarkerPreseedAndApplyExactAim();
                    break;
                case 8:
                    CaptureExactMarkerRegressionAndBeginJitter();
                    break;
                case 9:
                    AdvanceBoundaryJitter();
                    break;
                case 10:
                    FinishAfterMarkerRegressionStop();
                    break;
            }

            if (EditorApplication.isPlaying)
                EditorApplication.Step();
        }
        catch (Exception exception)
        {
            ClearOverrides();
            WriteFailureReport(exception);
            if (File.Exists(RequestPath))
                File.Delete(RequestPath);
            EditorApplication.update -= Tick;
            FinishValidation(2);
        }
    }

    static void CaptureProceduralBodyJobSample()
    {
        if (markerSyncedLocomotion == null ||
            playerController == null)
        {
            return;
        }

        bool jobsActive =
            markerSyncedLocomotion
                .UsesAnimationJobsForBodySeparation;
        bodySeparationJobsActive |= jobsActive;
        bodySeparationJobsStayedActive &= jobsActive;
        bodySeparationJobSampleCount++;
        float expectedAppliedAim =
            playerController.CurrentUpperBodyAimYaw *
            playerController.CurrentUpperBodyAimWeight;
        float actualAppliedAim =
            markerSyncedLocomotion
                .CurrentLocomotionBranchUpperBodyAimYaw;
        peakAppliedUpperBodyAimYaw = Mathf.Max(
            peakAppliedUpperBodyAimYaw,
            Mathf.Abs(actualAppliedAim));
        if (!bodyJobAimScreenshotCaptured &&
            Mathf.Abs(actualAppliedAim) >= 50f)
        {
            CaptureCamera(
                BodyJobAimScreenshotPath,
                fieldOfView: 18f);
            bodyJobAimScreenshotCaptured = true;
        }
        maximumUpperBodyAimJobDataError = Mathf.Max(
            maximumUpperBodyAimJobDataError,
            Mathf.Abs(
                Mathf.DeltaAngle(
                    expectedAppliedAim,
                    actualAppliedAim)));
    }

    static void InitializeValidation()
    {
        if (GetStageElapsedFrames() < InitializationFrames)
            return;

        player = GameObject.Find("Basic Character");
        if (player == null)
        {
            throw new InvalidOperationException(
                "Basic Character was not found.");
        }

        animator = player.GetComponentInChildren<Animator>();
        if (animator == null)
        {
            throw new InvalidOperationException(
                "Manny Animator was not found.");
        }

        playerController =
            player.GetComponent<WebGLTestPlayerController>();
        if (playerController == null)
        {
            throw new InvalidOperationException(
                "WebGLTestPlayerController was not found.");
        }

        if (Camera.main == null)
        {
            throw new InvalidOperationException(
                "Main Camera was not found.");
        }

        markerSyncedLocomotion =
            playerController.MarkerSyncedLocomotion ??
            animator.GetComponent<MannyMarkerSyncedLocomotion>();
        markerComponentExists = markerSyncedLocomotion != null;
        if (!markerComponentExists)
        {
            throw new InvalidOperationException(
                "MannyMarkerSyncedLocomotion was not found.");
        }

        Transform[] markerBones =
            animator.GetComponentsInChildren<Transform>(true);
        markerPelvis = markerBones.FirstOrDefault(
            candidate => candidate.name == "pelvis");
        markerLeftFoot = markerBones.FirstOrDefault(
            candidate => candidate.name == "foot_l");
        markerRightFoot = markerBones.FirstOrDefault(
            candidate => candidate.name == "foot_r");
        if (markerPelvis == null ||
            markerLeftFoot == null ||
            markerRightFoot == null)
        {
            throw new InvalidOperationException(
                "Manny pelvis/foot bones were not found.");
        }
        MarkerLeftFootSamples.Clear();
        MarkerRightFootSamples.Clear();
        bodySeparationJobsActive = false;
        bodySeparationJobsStayedActive = true;
        bodyJobAimScreenshotCaptured = false;
        bodySeparationJobSampleCount = 0;
        peakAppliedUpperBodyAimYaw = 0f;
        maximumUpperBodyAimJobDataError = 0f;

        startCameraRotation = Camera.main.transform.rotation;
        markerCameraForward = HorizontalDirection(
            Camera.main.transform.forward);
        markerCameraRight = HorizontalDirection(
            Camera.main.transform.right);
        markerExactAimDirection =
            RotateHorizontalDirection(
                markerCameraForward,
                MarkerExactAimOffset);
        playerController.SetEditorMovementOverride(Vector2.zero);
        // Shift stays held through both side-movement stages. Those stages
        // must remain at walk speed before the forward-run stage begins.
        playerController.SetEditorRunningOverride(true);
        playerController.SetEditorAimDirectionOverride(
            FirstAimDirection);
        stageStartPosition = player.transform.position;
        SetStage(1);
    }

    static void CaptureIdleAndBeginMoving()
    {
        if (GetStageElapsedFrames() < IdleAimSettleFrames)
            return;

        idleDrift = HorizontalDistance(
            stageStartPosition,
            player.transform.position);
        idleFacingError = HorizontalAngle(
            player.transform.forward,
            FirstAimDirection);
        idleGroundSpeed =
            animator.GetFloat("GroundSpeed");

        playerController.SetEditorMovementOverride(
            WorldDirectionToCameraInput(MovementDirection));
        stageStartPosition = player.transform.position;
        SetStage(2);
    }

    static void CaptureFirstAimAndSwap()
    {
        if (GetStageElapsedFrames() < MovingSettleFrames)
            return;

        Vector3 displacement =
            player.transform.position - stageStartPosition;
        firstMoveDistance = HorizontalMagnitude(displacement);
        firstMoveDirectionError =
            HorizontalAngle(displacement, MovementDirection);
        firstFacingError = HorizontalAngle(
            player.transform.forward,
            FirstAimDirection);
        firstDirectionParameterError = Mathf.Abs(
            Mathf.DeltaAngle(
                animator.GetFloat("Direction"),
                -90f));
        firstGroundSpeedParameterError = Mathf.Abs(
            animator.GetFloat("GroundSpeed") - 300f);
        firstSpeedError = Mathf.Abs(
            playerController.CurrentPlanarSpeed - 3f);
        firstAimYaw =
            playerController.CurrentUpperBodyAimYaw;
        firstAimWeight =
            playerController.CurrentUpperBodyAimWeight;
        firstSideRunBlocked =
            !playerController.CanRunInCurrentDirection &&
            !playerController.IsRunning;
        CaptureCamera(
            FirstAimScreenshotPath,
            fieldOfView: 18f);

        headingBeforeAimSwap = player.transform.rotation;
        playerController.SetEditorAimDirectionOverride(
            SecondAimDirection);
        stageStartPosition = player.transform.position;
        SetStage(3);
    }

    static void CaptureSecondAimAndBeginForwardRun()
    {
        if (GetStageElapsedFrames() < AimSwapSettleFrames)
            return;

        Vector3 displacement =
            player.transform.position - stageStartPosition;
        secondMoveDistance = HorizontalMagnitude(displacement);
        secondMoveDirectionError =
            HorizontalAngle(displacement, MovementDirection);
        secondFacingError = HorizontalAngle(
            player.transform.forward,
            SecondAimDirection);
        facingRotationFromAimSwap = Quaternion.Angle(
            headingBeforeAimSwap,
            player.transform.rotation);
        secondDirectionParameterError = Mathf.Abs(
            Mathf.DeltaAngle(
                animator.GetFloat("Direction"),
                90f));
        secondGroundSpeedParameterError = Mathf.Abs(
            animator.GetFloat("GroundSpeed") - 300f);
        secondSpeedError = Mathf.Abs(
            playerController.CurrentPlanarSpeed - 3f);
        secondAimYaw =
            playerController.CurrentUpperBodyAimYaw;
        secondAimWeight =
            playerController.CurrentUpperBodyAimWeight;
        secondSideRunBlocked =
            !playerController.CanRunInCurrentDirection &&
            !playerController.IsRunning;
        CaptureCamera(
            SecondAimScreenshotPath,
            fieldOfView: 18f);

        playerController.SetEditorAimDirectionOverride(
            MovementDirection);
        stageStartPosition = player.transform.position;
        SetStage(4);
    }

    static void CaptureForwardRunAndStop()
    {
        if (GetStageElapsedFrames() < MovingSettleFrames)
            return;

        forwardRunSpeedError = Mathf.Abs(
            playerController.CurrentPlanarSpeed - 6f);
        forwardRunGroundSpeedError = Mathf.Abs(
            animator.GetFloat("GroundSpeed") - 600f);
        forwardRunDirectionError = Mathf.Abs(
            Mathf.DeltaAngle(
                animator.GetFloat("Direction"),
                0f));
        forwardRunDirectionAllowed =
            playerController.CanRunInCurrentDirection;
        forwardRunActive =
            playerController.IsRunning;
        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorRunningOverride(false);
        stageStartPosition = player.transform.position;
        SetStage(5);
    }

    static void CaptureStoppedState()
    {
        if (GetStageElapsedFrames() < StopSettleFrames)
            return;

        stoppedFacingError = HorizontalAngle(
            player.transform.forward,
            MovementDirection);
        stoppedAimYaw =
            playerController.CurrentUpperBodyAimYaw;
        stoppedAimWeight =
            playerController.CurrentUpperBodyAimWeight;
        stoppedSpeed = playerController.CurrentPlanarSpeed;
        stoppedGroundSpeed =
            animator.GetFloat("GroundSpeed");
        stageStartPosition = player.transform.position;
        SetStage(6);
    }

    static void CaptureStableIdleAndBeginMarkerPreseed()
    {
        if (GetStageElapsedFrames() < StableIdleFrames)
            return;

        stableIdleDrift = HorizontalDistance(
            stageStartPosition,
            player.transform.position);

        playerController.SetEditorAimDirectionOverride(
            markerCameraForward);
        playerController.SetEditorMovementOverride(Vector2.right);
        stageStartPosition = player.transform.position;
        SetStage(7);
    }

    static void CaptureMarkerPreseedAndApplyExactAim()
    {
        if (GetStageElapsedFrames() < MarkerPreseedFrames)
            return;

        Vector3 displacement =
            player.transform.position - stageStartPosition;
        markerPreseedMoveDistance =
            HorizontalMagnitude(displacement);
        markerPreseedMoveDirectionError =
            HorizontalAngle(displacement, markerCameraRight);
        markerPreseedFacingError = HorizontalAngle(
            player.transform.forward,
            markerCameraForward);
        markerPreseedRawDirection =
            playerController.CurrentLocomotionDirectionAngle;
        markerPreseedDirectionError = Mathf.Abs(
            Mathf.DeltaAngle(
                markerPreseedRawDirection,
                MarkerPreseedDirection));
        markerPreseedAnchorAngle =
            markerSyncedLocomotion.CurrentAnchorAngle;
        markerPreseedAnchorError = Mathf.Abs(
            Mathf.DeltaAngle(
                markerPreseedAnchorAngle,
                MarkerPreseedDirection));

        playerController.SetEditorAimDirectionOverride(
            markerExactAimDirection);
        stageStartPosition = player.transform.position;
        SetStage(8);
    }

    static void CaptureExactMarkerRegressionAndBeginJitter()
    {
        int elapsedFrames = GetStageElapsedFrames();
        if (elapsedFrames >= MarkerFootSampleStartFrame)
            CaptureMarkerFootSample();
        if (elapsedFrames < MarkerExactSettleFrames)
            return;

        Vector3 displacement =
            player.transform.position - stageStartPosition;
        markerProfileValid =
            markerSyncedLocomotion.HasValidSyncProfile;
        markerGraphReady =
            markerSyncedLocomotion.IsGraphReady;
        markerExactAimOffsetError = Mathf.Abs(
            Mathf.DeltaAngle(
                Vector3.SignedAngle(
                    markerCameraForward,
                    markerExactAimDirection,
                    Vector3.up),
                MarkerExactAimOffset));
        markerExactScenarioDirectionError = Mathf.Abs(
            Mathf.DeltaAngle(
                Vector3.SignedAngle(
                    markerExactAimDirection,
                    markerCameraRight,
                    Vector3.up),
                MarkerExactDirection));
        markerExactMoveDistance =
            HorizontalMagnitude(displacement);
        markerExactMoveDirectionError =
            HorizontalAngle(displacement, markerCameraRight);
        markerExactFacingError = HorizontalAngle(
            player.transform.forward,
            markerExactAimDirection);
        markerExactRawDirection =
            playerController.CurrentLocomotionDirectionAngle;
        markerExactDirectionError = Mathf.Abs(
            Mathf.DeltaAngle(
                markerExactRawDirection,
                MarkerExactDirection));
        markerExactAnimatorDirectionError = Mathf.Abs(
            Mathf.DeltaAngle(
                animator.GetFloat("Direction"),
                markerExactRawDirection));
        markerExactAnchorAngle =
            markerSyncedLocomotion.CurrentAnchorAngle;
        markerExactAnchorError = Mathf.Abs(
            Mathf.DeltaAngle(
                markerExactAnchorAngle,
                MarkerPreseedDirection));
        markerExactOrientationWarpAngle =
            markerSyncedLocomotion.CurrentOrientationWarpAngle;
        markerExactOrientationWarpError = Mathf.Abs(
            Mathf.DeltaAngle(
                markerExactOrientationWarpAngle,
                MarkerExpectedWarp));
        markerExactLowerBodyDirectionAngle =
            markerSyncedLocomotion.CurrentLowerBodyDirectionAngle;
        markerExactLowerBodyDirectionError = Mathf.Abs(
            Mathf.DeltaAngle(
                markerExactLowerBodyDirectionAngle,
                markerExactRawDirection));
        markerExactActiveDirectionalClipCount =
            markerSyncedLocomotion
                .CurrentActiveDirectionalClipCount;
        markerExactPhase =
            markerSyncedLocomotion.CurrentMarkerPhase;
        markerExactPhaseValid =
            IsValidMarkerPhase(markerExactPhase);
        bool leftTrajectoryValid = TryMeasureFootSwing(
            MarkerLeftFootSamples,
            markerCameraRight,
            out markerLeftFootSwingAxisError,
            out markerLeftFootSwingSpan);
        bool rightTrajectoryValid = TryMeasureFootSwing(
            MarkerRightFootSamples,
            markerCameraRight,
            out markerRightFootSwingAxisError,
            out markerRightFootSwingSpan);
        markerFootTrajectoryValid =
            leftTrajectoryValid &&
            rightTrajectoryValid;
        CaptureCamera(
            MarkerRegressionScreenshotPath,
            fieldOfView: 18f);

        boundarySectorSwitchCountBefore =
            markerSyncedLocomotion.DirectionSectorSwitchCount;
        boundaryJitterIndex = 0;
        ApplyBoundaryJitterAim(boundaryJitterIndex);
        SetStage(9);
    }

    static void AdvanceBoundaryJitter()
    {
        int elapsedFrames = GetStageElapsedFrames();
        int requestedIndex = Mathf.Min(
            elapsedFrames / BoundaryJitterFramesPerOffset,
            BoundaryJitterAimOffsets.Length - 1);
        if (requestedIndex != boundaryJitterIndex)
        {
            boundaryJitterIndex = requestedIndex;
            ApplyBoundaryJitterAim(boundaryJitterIndex);
        }

        int totalFrames =
            BoundaryJitterFramesPerOffset *
            BoundaryJitterAimOffsets.Length;
        if (elapsedFrames < totalFrames)
            return;

        boundarySectorSwitchCountAfter =
            markerSyncedLocomotion.DirectionSectorSwitchCount;
        boundaryFinalAnchorAngle =
            markerSyncedLocomotion.CurrentAnchorAngle;
        boundaryFinalAnchorError = Mathf.Abs(
            Mathf.DeltaAngle(
                boundaryFinalAnchorAngle,
                MarkerPreseedDirection));
        boundaryFinalPhase =
            markerSyncedLocomotion.CurrentMarkerPhase;
        boundaryFinalPhaseValid =
            IsValidMarkerPhase(boundaryFinalPhase);

        playerController.SetEditorMovementOverride(Vector2.zero);
        SetStage(10);
    }

    static void FinishAfterMarkerRegressionStop()
    {
        if (GetStageElapsedFrames() < MarkerFinalStopFrames)
            return;

        bool passed = WriteReportAndScreenshot();
        ClearOverrides();
        if (File.Exists(RequestPath))
            File.Delete(RequestPath);
        EditorApplication.update -= Tick;
        FinishValidation(passed ? 0 : 2);
    }

    static void ApplyBoundaryJitterAim(int index)
    {
        float offset = BoundaryJitterAimOffsets[index];
        playerController.SetEditorAimDirectionOverride(
            RotateHorizontalDirection(
                markerCameraForward,
                offset));
    }

    static void SetStage(int nextStage)
    {
        stage = nextStage;
        stageStartedFrame = Time.frameCount;
    }

    static int GetStageElapsedFrames()
    {
        return Time.frameCount - stageStartedFrame;
    }

    static bool WriteReportAndScreenshot()
    {
        Directory.CreateDirectory("Logs");
        float cameraRotationDelta = Quaternion.Angle(
            startCameraRotation,
            Camera.main.transform.rotation);
        Bounds finalBounds = GetDeformedRendererBounds(
            player.GetComponentsInChildren<SkinnedMeshRenderer>(
                true));
        bool finalUpright = IsUpright(finalBounds);
        bool controllerStructureValid =
            ValidateControllerStructure(out string structureSummary);

        bool passed =
            idleDrift <= 0.02f &&
            idleFacingError <= 2f &&
            idleGroundSpeed <= 1f &&
            firstMoveDistance >= 1f &&
            firstMoveDirectionError <= 2f &&
            firstFacingError <= 2f &&
            firstDirectionParameterError <= 2f &&
            firstGroundSpeedParameterError <= 5f &&
            firstSpeedError <= 0.2f &&
            Mathf.Abs(firstAimYaw) <= 2f &&
            firstAimWeight >= 0.95f &&
            firstSideRunBlocked &&
            secondMoveDistance >= 1f &&
            secondMoveDirectionError <= 2f &&
            secondFacingError <= 2f &&
            Mathf.Abs(facingRotationFromAimSwap - 180f) <= 2f &&
            secondDirectionParameterError <= 2f &&
            secondGroundSpeedParameterError <= 5f &&
            secondSpeedError <= 0.2f &&
            Mathf.Abs(secondAimYaw) <= 2f &&
            secondAimWeight >= 0.95f &&
            secondSideRunBlocked &&
            forwardRunSpeedError <= 0.2f &&
            forwardRunGroundSpeedError <= 5f &&
            forwardRunDirectionError <= 2f &&
            forwardRunDirectionAllowed &&
            forwardRunActive &&
            stoppedFacingError <= 2f &&
            Mathf.Abs(stoppedAimYaw) <= 2f &&
            stoppedAimWeight <= 0.05f &&
            stoppedSpeed <= 0.05f &&
            stoppedGroundSpeed <= 1f &&
            stableIdleDrift <= 0.01f &&
            markerComponentExists &&
            markerProfileValid &&
            markerGraphReady &&
            bodySeparationJobsActive &&
            bodySeparationJobsStayedActive &&
            bodySeparationJobSampleCount > 0 &&
            bodyJobAimScreenshotCaptured &&
            peakAppliedUpperBodyAimYaw >= 5f &&
            maximumUpperBodyAimJobDataError <= 0.01f &&
            markerPreseedMoveDistance >= 1f &&
            markerPreseedMoveDirectionError <= 2f &&
            markerPreseedFacingError <= 2f &&
            markerPreseedDirectionError <= 2f &&
            markerPreseedAnchorError <= 1f &&
            markerExactAimOffsetError <= 0.01f &&
            markerExactScenarioDirectionError <= 0.01f &&
            markerExactMoveDistance >= 1f &&
            markerExactMoveDirectionError <= 2f &&
            markerExactFacingError <= 2f &&
            markerExactDirectionError <= 2f &&
            markerExactAnimatorDirectionError <= 0.1f &&
            markerExactAnchorError <= 1f &&
            markerExactOrientationWarpError <= 2f &&
            markerExactLowerBodyDirectionError <= 2f &&
            markerExactActiveDirectionalClipCount == 1 &&
            markerExactPhaseValid &&
            markerFootTrajectoryValid &&
            markerLeftFootSwingAxisError <= 35f &&
            markerRightFootSwingAxisError <= 35f &&
            markerLeftFootSwingSpan >= 0.2f &&
            markerRightFootSwingSpan >= 0.2f &&
            boundarySectorSwitchCountAfter ==
                boundarySectorSwitchCountBefore &&
            boundaryFinalAnchorError <= 1f &&
            boundaryFinalPhaseValid &&
            cameraRotationDelta <= 0.01f &&
            finalUpright &&
            !animator.applyRootMotion &&
            controllerStructureValid;

        CaptureCamera();

        string report = string.Join(
            Environment.NewLine,
            $"Result={(passed ? "PASS" : "FAIL")}",
            $"ValidationMethod={ValidationMethod}",
            $"IdleDrift={FormatFloat(idleDrift)}",
            $"IdleFacingError={FormatFloat(idleFacingError)}",
            $"IdleGroundSpeed={FormatFloat(idleGroundSpeed)}",
            $"FirstMoveDistance={FormatFloat(firstMoveDistance)}",
            $"FirstMoveDirectionError=" +
            $"{FormatFloat(firstMoveDirectionError)}",
            $"FirstFacingError=" +
            $"{FormatFloat(firstFacingError)}",
            $"FirstDirectionParameterError=" +
            $"{FormatFloat(firstDirectionParameterError)}",
            $"FirstGroundSpeedParameterError=" +
            $"{FormatFloat(firstGroundSpeedParameterError)}",
            $"FirstSpeedError={FormatFloat(firstSpeedError)}",
            $"FirstAimYaw={FormatFloat(firstAimYaw)}",
            $"FirstAimWeight={FormatFloat(firstAimWeight)}",
            $"FirstSideRunBlocked={firstSideRunBlocked}",
            $"SecondMoveDistance={FormatFloat(secondMoveDistance)}",
            $"SecondMoveDirectionError=" +
            $"{FormatFloat(secondMoveDirectionError)}",
            $"SecondFacingError=" +
            $"{FormatFloat(secondFacingError)}",
            $"FacingRotationFromAimSwap=" +
            $"{FormatFloat(facingRotationFromAimSwap)}",
            $"SecondDirectionParameterError=" +
            $"{FormatFloat(secondDirectionParameterError)}",
            $"SecondGroundSpeedParameterError=" +
            $"{FormatFloat(secondGroundSpeedParameterError)}",
            $"SecondSpeedError={FormatFloat(secondSpeedError)}",
            $"SecondAimYaw={FormatFloat(secondAimYaw)}",
            $"SecondAimWeight={FormatFloat(secondAimWeight)}",
            $"SecondSideRunBlocked={secondSideRunBlocked}",
            $"ForwardRunSpeedError=" +
            $"{FormatFloat(forwardRunSpeedError)}",
            $"ForwardRunGroundSpeedError=" +
            $"{FormatFloat(forwardRunGroundSpeedError)}",
            $"ForwardRunDirectionError=" +
            $"{FormatFloat(forwardRunDirectionError)}",
            $"ForwardRunDirectionAllowed=" +
            $"{forwardRunDirectionAllowed}",
            $"ForwardRunActive={forwardRunActive}",
            $"StoppedFacingError=" +
            $"{FormatFloat(stoppedFacingError)}",
            $"StoppedAimYaw={FormatFloat(stoppedAimYaw)}",
            $"StoppedAimWeight={FormatFloat(stoppedAimWeight)}",
            $"StoppedSpeed={FormatFloat(stoppedSpeed)}",
            $"StoppedGroundSpeed=" +
            $"{FormatFloat(stoppedGroundSpeed)}",
            $"StableIdleDrift={FormatFloat(stableIdleDrift)}",
            $"MarkerComponentExists={markerComponentExists}",
            $"MarkerProfileValid={markerProfileValid}",
            $"MarkerGraphReady={markerGraphReady}",
            $"BodySeparationJobsActive={bodySeparationJobsActive}",
            $"BodySeparationJobsStayedActive=" +
            $"{bodySeparationJobsStayedActive}",
            $"BodySeparationJobSampleCount=" +
            $"{bodySeparationJobSampleCount}",
            $"BodyJobAimScreenshotCaptured=" +
            $"{bodyJobAimScreenshotCaptured}",
            $"PeakAppliedUpperBodyAimYaw=" +
            $"{FormatFloat(peakAppliedUpperBodyAimYaw)}",
            $"MaximumUpperBodyAimJobDataError=" +
            $"{FormatFloat(maximumUpperBodyAimJobDataError)}",
            $"MarkerCameraForward=" +
            $"{FormatVector(markerCameraForward)}",
            $"MarkerCameraRight=" +
            $"{FormatVector(markerCameraRight)}",
            $"MarkerPreseedMoveDistance=" +
            $"{FormatFloat(markerPreseedMoveDistance)}",
            $"MarkerPreseedMoveDirectionError=" +
            $"{FormatFloat(markerPreseedMoveDirectionError)}",
            $"MarkerPreseedFacingError=" +
            $"{FormatFloat(markerPreseedFacingError)}",
            $"MarkerPreseedRawDirection=" +
            $"{FormatFloat(markerPreseedRawDirection)}",
            $"MarkerPreseedDirectionError=" +
            $"{FormatFloat(markerPreseedDirectionError)}",
            $"MarkerPreseedAnchorAngle=" +
            $"{FormatFloat(markerPreseedAnchorAngle)}",
            $"MarkerPreseedAnchorError=" +
            $"{FormatFloat(markerPreseedAnchorError)}",
            $"MarkerExactAimDirection=" +
            $"{FormatVector(markerExactAimDirection)}",
            $"MarkerExactAimOffsetError=" +
            $"{FormatFloat(markerExactAimOffsetError)}",
            $"MarkerExactScenarioDirectionError=" +
            $"{FormatFloat(markerExactScenarioDirectionError)}",
            $"MarkerExactMoveDistance=" +
            $"{FormatFloat(markerExactMoveDistance)}",
            $"MarkerExactMoveDirectionError=" +
            $"{FormatFloat(markerExactMoveDirectionError)}",
            $"MarkerExactFacingError=" +
            $"{FormatFloat(markerExactFacingError)}",
            $"MarkerExactRawDirection=" +
            $"{FormatFloat(markerExactRawDirection)}",
            $"MarkerExactDirectionError=" +
            $"{FormatFloat(markerExactDirectionError)}",
            $"MarkerExactAnimatorDirectionError=" +
            $"{FormatFloat(markerExactAnimatorDirectionError)}",
            $"MarkerExactAnchorAngle=" +
            $"{FormatFloat(markerExactAnchorAngle)}",
            $"MarkerExactAnchorError=" +
            $"{FormatFloat(markerExactAnchorError)}",
            $"MarkerExactOrientationWarpAngle=" +
            $"{FormatFloat(markerExactOrientationWarpAngle)}",
            $"MarkerExactOrientationWarpError=" +
            $"{FormatFloat(markerExactOrientationWarpError)}",
            $"MarkerExactLowerBodyDirectionAngle=" +
            $"{FormatFloat(markerExactLowerBodyDirectionAngle)}",
            $"MarkerExactLowerBodyDirectionError=" +
            $"{FormatFloat(markerExactLowerBodyDirectionError)}",
            $"MarkerExactActiveDirectionalClipCount=" +
            $"{markerExactActiveDirectionalClipCount}",
            $"MarkerExactPhase={FormatFloat(markerExactPhase)}",
            $"MarkerExactPhaseValid={markerExactPhaseValid}",
            $"MarkerFootSampleCount={MarkerLeftFootSamples.Count}",
            $"MarkerFootTrajectoryValid={markerFootTrajectoryValid}",
            $"MarkerLeftFootSwingAxisError=" +
            $"{FormatFloat(markerLeftFootSwingAxisError)}",
            $"MarkerRightFootSwingAxisError=" +
            $"{FormatFloat(markerRightFootSwingAxisError)}",
            $"MarkerLeftFootSwingSpan=" +
            $"{FormatFloat(markerLeftFootSwingSpan)}",
            $"MarkerRightFootSwingSpan=" +
            $"{FormatFloat(markerRightFootSwingSpan)}",
            $"BoundaryJitterOffsets=" +
            $"{string.Join(",", BoundaryJitterAimOffsets.Select(FormatFloat))}",
            $"BoundarySectorSwitchCountBefore=" +
            $"{boundarySectorSwitchCountBefore}",
            $"BoundarySectorSwitchCountAfter=" +
            $"{boundarySectorSwitchCountAfter}",
            $"BoundaryFinalAnchorAngle=" +
            $"{FormatFloat(boundaryFinalAnchorAngle)}",
            $"BoundaryFinalAnchorError=" +
            $"{FormatFloat(boundaryFinalAnchorError)}",
            $"BoundaryFinalPhase=" +
            $"{FormatFloat(boundaryFinalPhase)}",
            $"BoundaryFinalPhaseValid={boundaryFinalPhaseValid}",
            $"CameraRotationDelta=" +
            $"{FormatFloat(cameraRotationDelta)}",
            $"FinalBoundsSize={FormatVector(finalBounds.size)}",
            $"FinalUpright={finalUpright}",
            $"ApplyRootMotion={animator.applyRootMotion}",
            $"ControllerStructure={structureSummary}",
            $"Controller=" +
            $"{animator.runtimeAnimatorController?.name ?? "None"}",
            $"Screenshot={Path.GetFullPath(ScreenshotPath)}",
            $"FirstAimScreenshot=" +
            $"{Path.GetFullPath(FirstAimScreenshotPath)}",
            $"SecondAimScreenshot=" +
            $"{Path.GetFullPath(SecondAimScreenshotPath)}",
            $"BodyJobAimScreenshot=" +
            $"{Path.GetFullPath(BodyJobAimScreenshotPath)}",
            $"MarkerRegressionScreenshot=" +
            $"{Path.GetFullPath(MarkerRegressionScreenshotPath)}");
        File.WriteAllText(ReportPath, report);
        Debug.Log(
            "NAN2026_MANNY_VALIDATION: " +
            report.Replace(Environment.NewLine, " | "));
        return passed;
    }

    static bool ValidateControllerStructure(out string summary)
    {
        AnimatorController controller =
            animator.runtimeAnimatorController as AnimatorController;
        if (controller == null ||
            controller.layers.Length == 0 ||
            controller.layers[0].stateMachine.defaultState == null)
        {
            summary = "InvalidRuntimeController";
            return false;
        }

        AnimatorStateMachine stateMachine =
            controller.layers[0].stateMachine;
        AnimatorState idleState = stateMachine.defaultState;
        AnimatorState locomotionState = stateMachine.states
            .Select(child => child.state)
            .FirstOrDefault(state =>
                state.name == "FMC Base Locomotion");
        BlendTree locomotion =
            locomotionState?.motion as BlendTree;
        bool fullLengthClipsValid =
            locomotion != null &&
            locomotion.children.All(child =>
                child.motion is AnimationClip clip &&
                clip.length > 0.01f &&
                Mathf.Abs(child.cycleOffset) <= 0.0001f &&
                Mathf.Abs(child.timeScale - 1f) <= 0.0001f);
        float[] fullDirectionAngles =
        {
            -180f,
            -135f,
            -90f,
            -45f,
            0f,
            45f,
            90f,
            135f,
            180f
        };
        float[] runDirectionAngles = { -45f, 0f, 45f };
        bool sampleGridValid =
            locomotion != null &&
            ValidateBlendTreeRow(
                locomotion,
                0f,
                fullDirectionAngles,
                clip => clip.name.Contains("Idle")) &&
            ValidateBlendTreeRow(
                locomotion,
                300f,
                fullDirectionAngles,
                clip =>
                    clip.name.StartsWith(
                        "Anim_DKM_Walk_",
                        StringComparison.Ordinal) &&
                    !clip.name.Contains("_Alert_")) &&
            ValidateBlendTreeRow(
                locomotion,
                600f,
                runDirectionAngles,
                clip => clip.name.StartsWith(
                    "Anim_DKM_Run_Alert_",
                    StringComparison.Ordinal));
        MannyLocomotionSyncProfile profile =
            markerSyncedLocomotion?.SyncProfile;
        bool profileShapeValid =
            profile != null &&
            profile.IsValid &&
            profile.WalkClips.Length == 8 &&
            profile.JogClips.Length == 3;
        bool uncompressedLocomotionValid =
            profileShapeValid &&
            profile.WalkClips
                .Concat(profile.JogClips)
                .All(entry =>
                {
                    string path =
                        AssetDatabase.GetAssetPath(entry.Clip);
                    ModelImporter importer =
                        AssetImporter.GetAtPath(path) as ModelImporter;
                    return importer != null &&
                           importer.animationType ==
                               ModelImporterAnimationType.Generic &&
                           importer.animationCompression ==
                               ModelImporterAnimationCompression.Off;
                });
        bool directionalRunPolicyValid =
            WebGLTestPlayerController.IsRunDirectionAllowed(0f) &&
            WebGLTestPlayerController.IsRunDirectionAllowed(-45f) &&
            WebGLTestPlayerController.IsRunDirectionAllowed(45f) &&
            WebGLTestPlayerController.IsRunDirectionAllowed(-67.5f) &&
            WebGLTestPlayerController.IsRunDirectionAllowed(67.5f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(-67.6f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(67.6f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(-90f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(90f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(-135f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(135f) &&
            !WebGLTestPlayerController.IsRunDirectionAllowed(180f);
        string[] parameterNames =
            controller.parameters
                .Select(parameter => parameter.name)
                .ToArray();
        bool parametersValid =
            parameterNames.Contains("Direction") &&
            parameterNames.Contains("GroundSpeed") &&
            parameterNames.Contains("ShouldMove") &&
            parameterNames.Contains("AimYaw") &&
            !parameterNames.Contains("MoveX") &&
            !parameterNames.Contains("MoveY") &&
            !parameterNames.Contains("UpperBodyMove");
        bool stateMachineValid =
            idleState != null &&
            idleState.name == "Idle" &&
            idleState.motion is AnimationClip &&
            locomotionState != null &&
            idleState.transitions.Any(transition =>
                transition.destinationState == locomotionState &&
                transition.conditions.Any(condition =>
                    condition.parameter == "ShouldMove" &&
                    condition.mode == AnimatorConditionMode.If)) &&
            locomotionState.transitions.Any(transition =>
                transition.destinationState == idleState &&
                transition.conditions.Any(condition =>
                    condition.parameter == "ShouldMove" &&
                    condition.mode == AnimatorConditionMode.IfNot));
        bool noLegacyUpperLayer =
            controller.layers.All(layer =>
                layer.name != "Upper Body Aim");
        Component[] components =
            animator.GetComponentsInChildren<Component>(true);
        bool noFootRigComponents = components
            .Where(component => component != null)
            .All(component =>
                component.GetType().Name != "MannyFootPlanting" &&
                component.GetType().Name != "RigBuilder" &&
                component.GetType().Name != "TwoBoneIKConstraint");
        bool noFootRigHierarchy = animator
            .GetComponentsInChildren<Transform>(true)
            .All(transform =>
                transform.name != "Manny Foot Rig");

        bool valid =
            locomotion != null &&
            locomotion.blendType ==
                BlendTreeType.FreeformCartesian2D &&
            locomotion.blendParameter == "Direction" &&
            locomotion.blendParameterY == "GroundSpeed" &&
            locomotion.children.Length == 21 &&
            controller.layers.Length == 1 &&
            parametersValid &&
            stateMachineValid &&
            sampleGridValid &&
            profileShapeValid &&
            uncompressedLocomotionValid &&
            directionalRunPolicyValid &&
            noLegacyUpperLayer &&
            fullLengthClipsValid &&
            noFootRigComponents &&
            noFootRigHierarchy;

        summary =
            $"Valid={valid}," +
            $"Layers={controller.layers.Length}," +
            $"BaseChildren={locomotion?.children.Length ?? 0}," +
            $"ParametersValid={parametersValid}," +
            $"StateMachineValid={stateMachineValid}," +
            $"SampleGridValid={sampleGridValid}," +
            $"ProfileShapeValid={profileShapeValid}," +
            $"UncompressedLocomotion={uncompressedLocomotionValid}," +
            $"DirectionalRunPolicy={directionalRunPolicyValid}," +
            $"NoLegacyUpperLayer={noLegacyUpperLayer}," +
            $"FullLengthClips={fullLengthClipsValid}," +
            $"NoFootRigComponents={noFootRigComponents}," +
            $"NoFootRigHierarchy={noFootRigHierarchy}";
        return valid;
    }

    static bool ValidateBlendTreeRow(
        BlendTree locomotion,
        float speed,
        float[] expectedAngles,
        Func<AnimationClip, bool> clipPredicate)
    {
        ChildMotion[] row = locomotion.children
            .Where(child =>
                Mathf.Abs(child.position.y - speed) <= 0.01f)
            .OrderBy(child => child.position.x)
            .ToArray();
        return row.Length == expectedAngles.Length &&
               row.Select(child => child.position.x)
                   .Zip(
                       expectedAngles,
                       (actual, expected) =>
                           Mathf.Abs(actual - expected) <= 0.01f)
                   .All(matches => matches) &&
               row.All(child =>
                   child.motion is AnimationClip clip &&
                   clipPredicate(clip));
    }

    static Vector3 HorizontalDirection(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.000001f)
        {
            throw new InvalidOperationException(
                "A horizontal validation direction was degenerate.");
        }

        return direction.normalized;
    }

    static Vector3 RotateHorizontalDirection(
        Vector3 direction,
        float angle)
    {
        return HorizontalDirection(
            Quaternion.AngleAxis(angle, Vector3.up) *
            HorizontalDirection(direction));
    }

    static void CaptureMarkerFootSample()
    {
        Vector3 pelvisPosition = markerPelvis.position;
        Vector3 leftOffset =
            markerLeftFoot.position - pelvisPosition;
        Vector3 rightOffset =
            markerRightFoot.position - pelvisPosition;
        MarkerLeftFootSamples.Add(
            new Vector2(leftOffset.x, leftOffset.z));
        MarkerRightFootSamples.Add(
            new Vector2(rightOffset.x, rightOffset.z));
    }

    static bool TryMeasureFootSwing(
        IReadOnlyList<Vector2> samples,
        Vector3 expectedWorldDirection,
        out float axisError,
        out float swingSpan)
    {
        axisError = 180f;
        swingSpan = 0f;
        if (samples == null || samples.Count < 32)
            return false;

        Vector2 mean = Vector2.zero;
        for (int index = 0; index < samples.Count; index++)
            mean += samples[index];
        mean /= samples.Count;

        float covarianceXX = 0f;
        float covarianceXZ = 0f;
        float covarianceZZ = 0f;
        for (int index = 0; index < samples.Count; index++)
        {
            Vector2 centered = samples[index] - mean;
            covarianceXX += centered.x * centered.x;
            covarianceXZ += centered.x * centered.y;
            covarianceZZ += centered.y * centered.y;
        }

        float inverseCount = 1f / samples.Count;
        covarianceXX *= inverseCount;
        covarianceXZ *= inverseCount;
        covarianceZZ *= inverseCount;
        float halfDifference =
            (covarianceXX - covarianceZZ) * 0.5f;
        float largestEigenvalue =
            (covarianceXX + covarianceZZ) * 0.5f +
            Mathf.Sqrt(
                halfDifference * halfDifference +
                covarianceXZ * covarianceXZ);
        Vector2 principalAxis;
        if (Mathf.Abs(covarianceXZ) > 0.000001f)
        {
            principalAxis = new Vector2(
                covarianceXZ,
                largestEigenvalue - covarianceXX).normalized;
        }
        else
        {
            principalAxis =
                covarianceXX >= covarianceZZ
                    ? Vector2.right
                    : Vector2.up;
        }

        Vector2 expectedAxis = new(
            expectedWorldDirection.x,
            expectedWorldDirection.z);
        if (principalAxis.sqrMagnitude <= 0.000001f ||
            expectedAxis.sqrMagnitude <= 0.000001f)
        {
            return false;
        }

        expectedAxis.Normalize();
        float unsignedAngle =
            Vector2.Angle(principalAxis, expectedAxis);
        axisError = Mathf.Min(
            unsignedAngle,
            180f - unsignedAngle);

        float minimumProjection = float.PositiveInfinity;
        float maximumProjection = float.NegativeInfinity;
        for (int index = 0; index < samples.Count; index++)
        {
            float projection = Vector2.Dot(
                samples[index] - mean,
                principalAxis);
            minimumProjection =
                Mathf.Min(minimumProjection, projection);
            maximumProjection =
                Mathf.Max(maximumProjection, projection);
        }

        swingSpan = maximumProjection - minimumProjection;
        return
            !float.IsNaN(axisError) &&
            !float.IsNaN(swingSpan) &&
            swingSpan > 0.01f;
    }

    static bool IsValidMarkerPhase(float phase)
    {
        return
            !float.IsNaN(phase) &&
            !float.IsInfinity(phase) &&
            phase >= 0f &&
            phase < 1f;
    }

    static Vector2 WorldDirectionToCameraInput(
        Vector3 worldDirection)
    {
        Transform cameraTransform = Camera.main.transform;
        Vector3 forward = cameraTransform.forward;
        Vector3 right = cameraTransform.right;
        forward.y = 0f;
        right.y = 0f;
        forward.Normalize();
        right.Normalize();
        worldDirection.y = 0f;
        worldDirection.Normalize();
        return Vector2.ClampMagnitude(
            new Vector2(
                Vector3.Dot(worldDirection, right),
                Vector3.Dot(worldDirection, forward)),
            1f);
    }

    static float HorizontalDistance(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        delta.y = 0f;
        return delta.magnitude;
    }

    static float HorizontalMagnitude(Vector3 value)
    {
        value.y = 0f;
        return value.magnitude;
    }

    static float HorizontalAngle(Vector3 from, Vector3 to)
    {
        from.y = 0f;
        to.y = 0f;
        if (from.sqrMagnitude <= 0.000001f ||
            to.sqrMagnitude <= 0.000001f)
        {
            return 180f;
        }

        return Vector3.Angle(from, to);
    }

    static bool IsUpright(Bounds bounds)
    {
        return bounds.size.y >
               Mathf.Max(bounds.size.x, bounds.size.z);
    }

    static Bounds GetDeformedRendererBounds(
        SkinnedMeshRenderer[] renderers)
    {
        if (renderers.Length == 0)
        {
            throw new InvalidOperationException(
                "Manny has no SkinnedMeshRenderer.");
        }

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
                        bounds = new Bounds(
                            worldVertex,
                            Vector3.zero);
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
        {
            throw new InvalidOperationException(
                "Manny mesh has no vertices.");
        }

        return bounds;
    }

    static void CaptureCamera()
    {
        CaptureCamera(
            ScreenshotPath,
            fieldOfView: null);
    }

    static void CaptureCamera(
        string screenshotPath,
        float? fieldOfView)
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            throw new InvalidOperationException(
                "Main Camera was not found.");
        }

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
            if (fieldOfView.HasValue)
                camera.fieldOfView = fieldOfView.Value;
            camera.targetTexture = renderTexture;
            camera.Render();
            RenderTexture.active = renderTexture;
            screenshot.ReadPixels(
                new Rect(0f, 0f, width, height),
                0,
                0);
            screenshot.Apply();
            File.WriteAllBytes(
                screenshotPath,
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

    static void ClearOverrides()
    {
        if (playerController == null)
            return;

        playerController.SetEditorMovementOverride(null);
        playerController.SetEditorRunningOverride(null);
        playerController.SetEditorAimDirectionOverride(null);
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

    static void WriteFailureReport(Exception exception)
    {
        Directory.CreateDirectory("Logs");
        string report =
            $"Result=FAIL{Environment.NewLine}" +
            $"Exception={exception.GetType().Name}: " +
            $"{exception.Message}";
        File.WriteAllText(ReportPath, report);
        Debug.LogException(exception);
    }

    static string FormatFloat(float value)
    {
        return value.ToString(
            "0.000",
            CultureInfo.InvariantCulture);
    }

    static string FormatVector(Vector3 value)
    {
        return string.Join(
            ",",
            FormatFloat(value.x),
            FormatFloat(value.y),
            FormatFloat(value.z));
    }
}
