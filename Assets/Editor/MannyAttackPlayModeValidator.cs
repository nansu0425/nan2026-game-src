using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class MannyAttackPlayModeValidator
{
    const string RequestPath =
        "Library/MannyAttackValidation.request";
    const string ReportPath =
        "Logs/MannyAttackValidation.txt";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const int AttackCount = 3;
    const int InitializationFrames = 30;
    const float StartTimeoutSeconds = 2f;
    const float EndTimeoutSeconds = 6f;
    const int RecoveryFrames = 12;

    static readonly string[] AttackNames =
    {
        "Combo3",
        "Combo5",
        "JumpAttack2"
    };
    static readonly float[] ExpectedNetDistances =
    {
        1.99525f,
        2.25763f,
        2.74438f
    };
    static readonly float[] ExpectedPeakDistances =
    {
        1.99525f,
        2.25763f,
        2.88056f
    };
    static readonly float[] ExpectedDurations =
    {
        1.56f,
        1.3f,
        2.4f
    };

    enum ValidationStage
    {
        Initialize,
        Prepare,
        WaitStart,
        Observe,
        Recover,
        PrepareRollCancel,
        WaitRollCancelAttackStart,
        CheckEarlyRollRejected,
        WaitRollCancelWindow,
        WaitRollCancelStart,
        WaitRollCancelEnd
    }

    static readonly List<string> Results = new();

    static ValidationStage stage;
    static int stageStartedFrame;
    static float stageStartedRealtime;
    static int lastObservedFrame;
    static int attackIndex;
    static float maximumActionWeight;
    static float maximumPlanarDistance;
    static float maximumRootPositionError;
    static float maximumRootRotationError;
    static float observedAttackDuration;
    static float observedRollCancelNormalizedTime;
    static bool earlyRollRejected;
    static bool directAttackToRollObserved;
    static bool qCombatHitValidated;
    static bool rollCancelPositionReset;
    static GameObject player;
    static WebGLTestPlayerController playerController;
    static MannyMarkerSyncedLocomotion animationGraph;
    static DarkKnightPrimaryAttackCombat attackCombat;
    static Transform animationRoot;
    static Transform qSword;
    static GameObject qHitTarget;
    static EnemyHealth qHitTargetHealth;
    static Vector3 attackStartPosition;
    static Vector3 validationOrigin;
    static Quaternion validationRotation;
    static Vector3 rootStartLocalPosition;
    static Quaternion rootStartLocalRotation;

    static MannyAttackPlayModeValidator()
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

    [MenuItem("Tools/Nan2026/Validate Three Attack Actions")]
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

    static void OnPlayModeStateChanged(PlayModeStateChange stateChange)
    {
        if (!File.Exists(RequestPath))
            return;

        if (stateChange == PlayModeStateChange.EnteredPlayMode)
            TryStart();
    }

    static void ResetState()
    {
        stage = ValidationStage.Initialize;
        stageStartedFrame = Time.frameCount;
        lastObservedFrame = -1;
        attackIndex = 0;
        maximumActionWeight = 0f;
        maximumPlanarDistance = 0f;
        maximumRootPositionError = 0f;
        maximumRootRotationError = 0f;
        observedAttackDuration = 0f;
        observedRollCancelNormalizedTime = 0f;
        earlyRollRejected = false;
        directAttackToRollObserved = false;
        qCombatHitValidated = false;
        rollCancelPositionReset = false;
        Results.Clear();
        player = null;
        playerController = null;
        animationGraph = null;
        attackCombat = null;
        animationRoot = null;
        qSword = null;
        qHitTarget = null;
        qHitTargetHealth = null;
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
                case ValidationStage.Initialize:
                    Initialize();
                    break;
                case ValidationStage.Prepare:
                    PrepareAttack();
                    break;
                case ValidationStage.WaitStart:
                    WaitForAttackStart();
                    break;
                case ValidationStage.Observe:
                    ObserveAttack();
                    break;
                case ValidationStage.Recover:
                    Recover();
                    break;
                case ValidationStage.PrepareRollCancel:
                    PrepareRollCancel();
                    break;
                case ValidationStage.WaitRollCancelAttackStart:
                    WaitRollCancelAttackStart();
                    break;
                case ValidationStage.CheckEarlyRollRejected:
                    CheckEarlyRollRejected();
                    break;
                case ValidationStage.WaitRollCancelWindow:
                    WaitRollCancelWindow();
                    break;
                case ValidationStage.WaitRollCancelStart:
                    WaitRollCancelStart();
                    break;
                case ValidationStage.WaitRollCancelEnd:
                    WaitRollCancelEnd();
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
        Animator animator =
            animationGraph != null
                ? animationGraph.GetComponent<Animator>()
                : null;
        animationRoot =
            animator != null
                ? Array.Find(
                    animator.GetComponentsInChildren<Transform>(true),
                    transform => string.Equals(
                        transform.name,
                        "root",
                        StringComparison.OrdinalIgnoreCase))
                : null;
        attackCombat =
            animationGraph != null
                ? animationGraph.GetComponent<
                    DarkKnightPrimaryAttackCombat>()
                : null;
        DarkKnightDarkSlashVfx slashVfx =
            animationGraph != null
                ? animationGraph.GetComponent<
                    DarkKnightDarkSlashVfx>()
                : null;
        qSword = slashVfx != null
            ? slashVfx.SwordTransform
            : null;

        if (player == null ||
            playerController == null ||
            animationGraph == null ||
            animationRoot == null ||
            attackCombat == null ||
            qSword == null)
        {
            throw new InvalidOperationException(
                "The player attack animation graph was not found.");
        }

        if (!animationGraph.IsGraphReady ||
            !animationGraph.HasValidAttackClips ||
            !animationGraph.UsesInPlaceAttackRoot)
        {
            throw new InvalidOperationException(
                "The three attack clips or in-place root job are invalid.");
        }

        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorRunningOverride(false);
        playerController.SetEditorAimDirectionOverride(
            player.transform.forward);
        validationOrigin = player.transform.position;
        validationRotation = player.transform.rotation;
        SetStage(ValidationStage.Prepare);
    }

    static void PrepareAttack()
    {
        playerController.SetEditorMovementOverride(Vector2.up);
        attackStartPosition = player.transform.position;
        if (attackIndex == 1)
            CreateQHitTarget();
        playerController.RequestEditorAttack(attackIndex);
        SetStage(ValidationStage.WaitStart);
    }

    static void WaitForAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            if (SecondsInStage > StartTimeoutSeconds)
            {
                CharacterController characterController =
                    player != null
                        ? player.GetComponent<CharacterController>()
                        : null;
                throw new InvalidOperationException(
                    AttackNames[attackIndex] +
                    " did not start. " +
                    $"Grounded:{characterController != null && characterController.isGrounded}," +
                    $"ControllerRolling:{playerController.IsRolling}," +
                    $"ControllerAttacking:{playerController.IsAttacking}," +
                    $"GraphReady:{animationGraph.IsGraphReady}," +
                    $"GraphCanAttack:{animationGraph.CanPlayAttack}," +
                    $"GraphAction:{animationGraph.IsPlayingFullBodyAction}");
            }

            return;
        }

        if (!animationGraph.IsAttacking ||
            animationGraph.CurrentAttackIndex != attackIndex ||
            playerController.CurrentAttackIndex != attackIndex)
        {
            throw new InvalidOperationException(
                AttackNames[attackIndex] +
                " started with the wrong graph state.");
        }

        rootStartLocalPosition = animationRoot.localPosition;
        rootStartLocalRotation = animationRoot.localRotation;
        observedAttackDuration =
            animationGraph.CurrentAttackDuration;
        maximumActionWeight = 0f;
        maximumPlanarDistance = 0f;
        maximumRootPositionError = 0f;
        maximumRootRotationError = 0f;
        SetStage(ValidationStage.Observe);
    }

    static void ObserveAttack()
    {
        if (!playerController.IsAttacking)
        {
            if (attackIndex == 1)
            {
                qCombatHitValidated =
                    qHitTargetHealth != null &&
                    Mathf.Abs(
                        qHitTargetHealth.Current -
                        (100f - attackCombat.QHitDamage)) <= 0.001f;
                if (!qCombatHitValidated)
                {
                    throw new InvalidOperationException(
                        "Combo5 did not apply exactly one normalized " +
                        "sword-sweep hit.");
                }

                DestroyQHitTarget();
            }

            if (maximumActionWeight < 0.95f)
            {
                throw new InvalidOperationException(
                    AttackNames[attackIndex] +
                    " never reached full action weight.");
            }

            Vector2 capturedPlanarRootMotion =
                new(
                    animationGraph
                        .CapturedAttackRootMotionDelta.x,
                    animationGraph
                        .CapturedAttackRootMotionDelta.z);
            Vector2 requestedPlanarRootMotion =
                new(
                    playerController
                        .RequestedAttackRootMotionTotal.x,
                    playerController
                        .RequestedAttackRootMotionTotal.z);
            Vector2 appliedPlanarRootMotion =
                new(
                    playerController
                        .AppliedAttackRootMotionTotal.x,
                    playerController
                        .AppliedAttackRootMotionTotal.z);
            if (Mathf.Abs(
                    capturedPlanarRootMotion.magnitude -
                    ExpectedNetDistances[attackIndex]) > 0.02f ||
                Mathf.Abs(
                    maximumPlanarDistance -
                    ExpectedPeakDistances[attackIndex]) > 0.04f ||
                Vector2.Distance(
                    requestedPlanarRootMotion,
                    appliedPlanarRootMotion) > 0.01f ||
                playerController.AttackRootMotionHitSide)
            {
                throw new InvalidOperationException(
                    AttackNames[attackIndex] +
                    " did not follow its authored root trajectory.");
            }

            if (Mathf.Abs(
                    observedAttackDuration -
                    ExpectedDurations[attackIndex]) > 0.02f)
            {
                throw new InvalidOperationException(
                    AttackNames[attackIndex] +
                    " used the wrong playback duration.");
            }

            if (maximumRootPositionError > 0.001f ||
                maximumRootRotationError > 0.1f)
            {
                throw new InvalidOperationException(
                    AttackNames[attackIndex] +
                    " allowed the visual root bone to drift.");
            }

            Results.Add(
                $"{AttackNames[attackIndex]}=" +
                $"Duration:{Format(observedAttackDuration)}," +
                $"Weight:{Format(maximumActionWeight)}," +
                $"Planar:{Format(maximumPlanarDistance)}," +
                $"RootPosition:{Format(maximumRootPositionError)}," +
                $"RootRotation:{Format(maximumRootRotationError)}," +
                $"CapturedRootMotion:" +
                $"{Format(animationGraph.CapturedAttackRootMotionDelta.x)}/" +
                $"{Format(animationGraph.CapturedAttackRootMotionDelta.y)}/" +
                $"{Format(animationGraph.CapturedAttackRootMotionDelta.z)}," +
                $"Requested:" +
                $"{Format(playerController.RequestedAttackRootMotionTotal.x)}/" +
                $"{Format(playerController.RequestedAttackRootMotionTotal.z)}," +
                $"Applied:" +
                $"{Format(playerController.AppliedAttackRootMotionTotal.x)}/" +
                $"{Format(playerController.AppliedAttackRootMotionTotal.z)}," +
                $"HitSide:{playerController.AttackRootMotionHitSide}");
            playerController.SetEditorMovementOverride(Vector2.zero);
            SetStage(ValidationStage.Recover);
            return;
        }

        if (SecondsInStage > EndTimeoutSeconds)
        {
            throw new InvalidOperationException(
                AttackNames[attackIndex] +
                " did not finish.");
        }

        maximumActionWeight = Mathf.Max(
            maximumActionWeight,
            animationGraph.FullBodyActionWeight);
        Vector3 planarDelta =
            player.transform.position - attackStartPosition;
        planarDelta.y = 0f;
        maximumPlanarDistance = Mathf.Max(
            maximumPlanarDistance,
            planarDelta.magnitude);
        maximumRootPositionError = Mathf.Max(
            maximumRootPositionError,
            Vector3.Distance(
                animationRoot.localPosition,
                rootStartLocalPosition));
        maximumRootRotationError = Mathf.Max(
            maximumRootRotationError,
            Quaternion.Angle(
                animationRoot.localRotation,
                rootStartLocalRotation));

    }

    static void Recover()
    {
        if (FramesInStage < RecoveryFrames)
            return;

        attackIndex++;
        if (attackIndex < AttackCount)
        {
            SetStage(ValidationStage.Prepare);
            return;
        }

        SetStage(ValidationStage.PrepareRollCancel);
    }

    static void PrepareRollCancel()
    {
        CharacterController controller =
            player.GetComponent<CharacterController>();
        if (!rollCancelPositionReset)
        {
            playerController.SetEditorMovementOverride(Vector2.zero);
            controller.enabled = false;
            player.transform.SetPositionAndRotation(
                validationOrigin,
                validationRotation);
            controller.enabled = true;
            Physics.SyncTransforms();
            controller.Move(Vector3.down * 0.05f);
            rollCancelPositionReset = true;
            return;
        }

        if (FramesInStage < 4)
            return;

        if (!controller.isGrounded)
        {
            CollisionFlags groundingFlags =
                controller.Move(Vector3.down * 0.05f);
            if ((groundingFlags & CollisionFlags.Below) == 0 &&
                !controller.isGrounded)
            {
                if (FramesInStage > InitializationFrames)
                {
                    throw new InvalidOperationException(
                        "Player did not regain grounding before roll-cancel validation. " +
                        $"Origin:{validationOrigin}," +
                        $"Current:{player.transform.position}," +
                        $"Enabled:{controller.enabled}");
                }

                return;
            }
        }

        playerController.SetEditorMovementOverride(Vector2.up);
        playerController.RequestEditorAttack(0);
        SetStage(ValidationStage.WaitRollCancelAttackStart);
    }

    static void WaitRollCancelAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            if (SecondsInStage > StartTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "Combo3 did not start for roll-cancel validation.");
            }

            return;
        }

        if (playerController.IsBasicAttackRollCancelWindowOpen)
        {
            throw new InvalidOperationException(
                "Combo3 roll-cancel window opened at attack start.");
        }

        playerController.RequestEditorRoll();
        SetStage(ValidationStage.CheckEarlyRollRejected);
    }

    static void CheckEarlyRollRejected()
    {
        if (FramesInStage < 2)
            return;

        if (playerController.IsRolling ||
            !playerController.IsAttacking)
        {
            throw new InvalidOperationException(
                "Roll cancelled Combo3 before its final hit.");
        }

        earlyRollRejected = true;
        SetStage(ValidationStage.WaitRollCancelWindow);
    }

    static void WaitRollCancelWindow()
    {
        if (!playerController.IsAttacking ||
            playerController.IsRolling)
        {
            throw new InvalidOperationException(
                "Combo3 ended before its roll-cancel window opened.");
        }

        if (playerController.IsBasicAttackRollCancelWindowOpen)
        {
            observedRollCancelNormalizedTime =
                playerController.AttackNormalizedTime;
            playerController.RequestEditorRoll();
            SetStage(ValidationStage.WaitRollCancelStart);
            return;
        }

        if (SecondsInStage > EndTimeoutSeconds)
        {
            throw new InvalidOperationException(
                "Combo3 roll-cancel window never opened.");
        }
    }

    static void WaitRollCancelStart()
    {
        if (playerController.IsRolling)
        {
            if (playerController.IsAttacking ||
                !animationGraph.IsRolling ||
                !animationGraph.IsAttackToRollBlending)
            {
                throw new InvalidOperationException(
                    "Combo3 did not transition directly into the roll branch.");
            }

            directAttackToRollObserved = true;
            SetStage(ValidationStage.WaitRollCancelEnd);
            return;
        }

        if (!playerController.IsAttacking)
        {
            CharacterController controller =
                player.GetComponent<CharacterController>();
            throw new InvalidOperationException(
                "An idle gap appeared between Combo3 and roll. " +
                $"ControllerRoll:{playerController.IsRolling}," +
                $"GraphAttack:{animationGraph.IsAttacking}," +
                $"GraphRoll:{animationGraph.IsRolling}," +
                $"GraphCanTransition:" +
                $"{animationGraph.CanTransitionAttackToRoll}," +
                $"GraphBlending:" +
                $"{animationGraph.IsAttackToRollBlending}," +
                $"CancelTime:" +
                $"{Format(observedRollCancelNormalizedTime)}," +
                $"Cooldown:" +
                $"{Format(playerController.RollCooldownRemaining)}," +
                $"Grounded:{controller != null && controller.isGrounded}");
        }

        if (SecondsInStage > StartTimeoutSeconds)
        {
            throw new InvalidOperationException(
                "Roll did not start from the Combo3 cancel window.");
        }
    }

    static void WaitRollCancelEnd()
    {
        if (playerController.IsRolling)
        {
            if (SecondsInStage > EndTimeoutSeconds)
            {
                throw new InvalidOperationException(
                    "Roll did not finish after cancelling Combo3.");
            }

            return;
        }

        if (playerController.IsAttacking ||
            animationGraph.IsAttacking ||
            animationGraph.IsRolling ||
            animationGraph.IsAttackToRollBlending)
        {
            throw new InvalidOperationException(
                "Attack or transition state remained after the roll.");
        }

        WriteSuccessReport();
        Cleanup();
        FinishValidation(0);
    }

    static void CreateQHitTarget()
    {
        DestroyQHitTarget();
        qHitTarget = new GameObject(
            "Q Sword Sweep Validation Target");
        qHitTarget.layer = 8;
        qHitTarget.transform.SetParent(qSword, false);
        qHitTarget.transform.localPosition =
            new Vector3(0f, 0f, 0.7f);
        qHitTarget.transform.localRotation =
            Quaternion.identity;
        qHitTarget.transform.localScale =
            Vector3.one;

        SphereCollider collider =
            qHitTarget.AddComponent<SphereCollider>();
        collider.radius = 0.22f;
        CharacterController characterController =
            player.GetComponent<CharacterController>();
        if (characterController != null)
        {
            Physics.IgnoreCollision(
                characterController,
                collider,
                true);
        }

        qHitTargetHealth =
            qHitTarget.AddComponent<EnemyHealth>();
        qHitTargetHealth.ResetHealth(100f);
        Physics.SyncTransforms();
    }

    static void DestroyQHitTarget()
    {
        if (qHitTarget != null)
            UnityEngine.Object.DestroyImmediate(qHitTarget);
        qHitTarget = null;
        qHitTargetHealth = null;
    }

    static void WriteSuccessReport()
    {
        Directory.CreateDirectory("Logs");
        List<string> lines = new()
        {
            "Result=PASS",
            "ValidationMethod=ThreeAttackActionsNormalizedQAndRollCancelV3",
            "InputMap=LeftMouse:Combo3,RightMouse:Combo5,E:JumpAttack2",
            "RootMotionPolicy=RootTransformCurveToCharacterController",
            "MovementPolicy=AuthoredHorizontalRootMotion",
            $"EarlyRollRejected={earlyRollRejected}",
            $"RollCancelStartNormalized=" +
            Format(observedRollCancelNormalizedTime),
            $"DirectAttackToRollObserved=" +
            directAttackToRollObserved,
            $"QCombatHitValidated=" +
            qCombatHitValidated
        };
        lines.AddRange(Results);
        File.WriteAllLines(ReportPath, lines);
        Debug.Log(
            "NAN2026_ATTACK_VALIDATION: PASS - " +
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
                "ValidationMethod=ThreeAttackActionsNormalizedQAndRollCancelV3",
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

        DestroyQHitTarget();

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
