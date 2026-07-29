using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class ActionInputBufferPlayModeValidator
{
    // Covers direct action chaining and the normalized one-second Combo5 VFX.
    const string RequestPath =
        "Library/ActionInputBufferValidation.request";
    const string ReportPath =
        "Logs/ActionInputBufferValidation.txt";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const int InitializationFrames = 36;
    const int PreparationFrames = 8;
    const float ActionTimeoutSeconds = 6f;
    const float BufferLeadSeconds = 0.12f;

    enum ValidationStage
    {
        Initialize,
        PrepareRollChain,
        WaitFirstRollStart,
        WaitRollBufferPoint,
        WaitSecondRollStart,
        WaitSecondRollEnd,
        PrepareAttackEndRoll,
        WaitAttackStart,
        WaitAttackBufferPoint,
        WaitAttackEndRoll,
        WaitAttackRollEnd,
        PrepareBasicCancel,
        WaitBasicAttackStart,
        WaitBasicBufferPoint,
        WaitBasicCancelRoll,
        WaitBasicRollEnd,
    }

    static ValidationStage stage;
    static int stageStartedFrame;
    static int lastObservedFrame;
    static float stageStartedRealtime;
    static float actionDuration;
    static float previousRollNormalized;
    static float lastAttackNormalized;
    static bool rollChainObserved;
    static bool attackEndRollObserved;
    static bool bufferedBasicCancelObserved;
    static bool qChargeObserved;
    static bool qChargeStopObserved;
    static bool qSwordGlowObserved;
    static bool qSlashObserved;
    static GameObject player;
    static CharacterController characterController;
    static WebGLTestPlayerController playerController;
    static MannyMarkerSyncedLocomotion animationGraph;
    static DarkKnightQSkillGroundVfx qSkillVfx;
    static DarkKnightDarkSlashVfx darkSlashVfx;
    static Vector3 validationOrigin;
    static Quaternion validationRotation;

    static ActionInputBufferPlayModeValidator()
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

    [MenuItem("Tools/Nan2026/Validate Action Input Buffer")]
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

        stage = ValidationStage.Initialize;
        stageStartedFrame = Time.frameCount;
        stageStartedRealtime = Time.realtimeSinceStartup;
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
                case ValidationStage.PrepareRollChain:
                    PrepareRollChain();
                    break;
                case ValidationStage.WaitFirstRollStart:
                    WaitFirstRollStart();
                    break;
                case ValidationStage.WaitRollBufferPoint:
                    WaitRollBufferPoint();
                    break;
                case ValidationStage.WaitSecondRollStart:
                    WaitSecondRollStart();
                    break;
                case ValidationStage.WaitSecondRollEnd:
                    WaitSecondRollEnd();
                    break;
                case ValidationStage.PrepareAttackEndRoll:
                    PrepareAttackEndRoll();
                    break;
                case ValidationStage.WaitAttackStart:
                    WaitAttackStart();
                    break;
                case ValidationStage.WaitAttackBufferPoint:
                    WaitAttackBufferPoint();
                    break;
                case ValidationStage.WaitAttackEndRoll:
                    WaitAttackEndRoll();
                    break;
                case ValidationStage.WaitAttackRollEnd:
                    WaitAttackRollEnd();
                    break;
                case ValidationStage.PrepareBasicCancel:
                    PrepareBasicCancel();
                    break;
                case ValidationStage.WaitBasicAttackStart:
                    WaitBasicAttackStart();
                    break;
                case ValidationStage.WaitBasicBufferPoint:
                    WaitBasicBufferPoint();
                    break;
                case ValidationStage.WaitBasicCancelRoll:
                    WaitBasicCancelRoll();
                    break;
                case ValidationStage.WaitBasicRollEnd:
                    WaitBasicRollEnd();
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
        playerController =
            player?.GetComponent<WebGLTestPlayerController>();
        characterController =
            player?.GetComponent<CharacterController>();
        animationGraph =
            playerController?.MarkerSyncedLocomotion;
        qSkillVfx =
            animationGraph?.GetComponent<
                DarkKnightQSkillGroundVfx>();
        darkSlashVfx =
            animationGraph?.GetComponent<
                DarkKnightDarkSlashVfx>();
        if (player == null ||
            playerController == null ||
            characterController == null ||
            animationGraph == null ||
            qSkillVfx == null ||
            darkSlashVfx == null ||
            !animationGraph.IsGraphReady)
        {
            throw new InvalidOperationException(
                "Action-buffer validation components were not ready.");
        }

        validationOrigin = player.transform.position;
        validationRotation = player.transform.rotation;
        rollChainObserved = false;
        attackEndRollObserved = false;
        bufferedBasicCancelObserved = false;
        qChargeObserved = false;
        qChargeStopObserved = false;
        qSwordGlowObserved = false;
        qSlashObserved = false;
        playerController.SetEditorRunningOverride(false);
        ResetPlayer();
        SetStage(ValidationStage.PrepareRollChain);
    }

    static void PrepareRollChain()
    {
        if (FramesInStage < PreparationFrames)
            return;

        playerController.SetEditorMovementOverride(Vector2.left);
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitFirstRollStart);
    }

    static void WaitFirstRollStart()
    {
        if (!playerController.IsRolling)
        {
            ThrowIfTimedOut("The first buffered-chain roll did not start.");
            return;
        }

        actionDuration =
            Mathf.Max(0.01f, animationGraph.CurrentRollDuration);
        SetStage(ValidationStage.WaitRollBufferPoint);
    }

    static void WaitRollBufferPoint()
    {
        if (!playerController.IsRolling)
        {
            throw new InvalidOperationException(
                "The first roll ended before its buffer window.");
        }

        float remaining =
            (1f - playerController.RollNormalizedTime) *
            actionDuration;
        if (remaining > BufferLeadSeconds)
            return;

        previousRollNormalized =
            playerController.RollNormalizedTime;
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitSecondRollStart);
    }

    static void WaitSecondRollStart()
    {
        if (!playerController.IsRolling)
        {
            throw new InvalidOperationException(
                "An idle or locomotion frame appeared between chained rolls.");
        }

        float normalized = playerController.RollNormalizedTime;
        if (normalized + 0.25f < previousRollNormalized)
        {
            rollChainObserved = true;
            SetStage(ValidationStage.WaitSecondRollEnd);
            return;
        }

        previousRollNormalized = normalized;
        ThrowIfTimedOut("The buffered second roll did not start.");
    }

    static void WaitSecondRollEnd()
    {
        if (playerController.IsRolling)
        {
            ThrowIfTimedOut("The chained second roll did not end.");
            return;
        }

        ResetPlayer();
        SetStage(ValidationStage.PrepareAttackEndRoll);
    }

    static void PrepareAttackEndRoll()
    {
        if (FramesInStage < PreparationFrames)
            return;

        playerController.SetEditorMovementOverride(Vector2.up);
        playerController.RequestEditorAttack(1);
        SetStage(ValidationStage.WaitAttackStart);
    }

    static void WaitAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            ThrowIfTimedOut("Combo5 did not start for end-buffer validation.");
            return;
        }

        actionDuration =
            Mathf.Max(0.01f, animationGraph.CurrentAttackDuration);
        if (Mathf.Abs(actionDuration - 1.3f) > 0.02f)
        {
            throw new InvalidOperationException(
                "Combo5 did not use its 1.3-second playback duration.");
        }
        SetStage(ValidationStage.WaitAttackBufferPoint);
    }

    static void WaitAttackBufferPoint()
    {
        if (!playerController.IsAttacking)
        {
            throw new InvalidOperationException(
                "Combo5 ended before its input-buffer window.");
        }

        float normalized =
            playerController.AttackNormalizedTime;
        if (normalized <
                qSkillVfx.ChargeEndNormalized - 0.02f &&
            qSkillVfx.IsChargeEffectActive)
        {
            qChargeObserved = true;
        }
        if (normalized >
                qSkillVfx.ChargeEndNormalized + 0.03f &&
            !qSkillVfx.IsChargeEffectActive)
        {
            qChargeStopObserved = true;
        }
        if (normalized >=
                qSkillVfx.SwordGlowStartNormalized &&
            normalized <
                qSkillVfx.SwordGlowEndNormalized &&
            qSkillVfx.IsSwordGlowActive)
        {
            qSwordGlowObserved = true;
        }
        if (normalized >=
                darkSlashVfx.QSlashStartNormalized &&
            normalized <
                darkSlashVfx.QSlashEndNormalized &&
            darkSlashVfx.IsSlashTrailEmitting)
        {
            qSlashObserved = true;
        }

        float remaining =
            (1f - normalized) *
            actionDuration;
        if (remaining > BufferLeadSeconds)
            return;

        if (!qChargeObserved ||
            !qChargeStopObserved ||
            !qSwordGlowObserved ||
            !qSlashObserved)
        {
            throw new InvalidOperationException(
                "One or more normalized Combo5 VFX windows were not observed.");
        }

        // A skill and roll arriving together must leave the higher-priority
        // roll in the single action slot.
        playerController.RequestEditorAttack(2);
        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitAttackEndRoll);
    }

    static void WaitAttackEndRoll()
    {
        if (playerController.IsRolling)
        {
            if (playerController.IsAttacking)
            {
                throw new InvalidOperationException(
                    "Combo5 and its buffered roll overlapped.");
            }

            attackEndRollObserved = true;
            SetStage(ValidationStage.WaitAttackRollEnd);
            return;
        }

        if (!playerController.IsAttacking)
        {
            throw new InvalidOperationException(
                "An idle or locomotion frame appeared between Combo5 and roll.");
        }

        ThrowIfTimedOut("The roll buffered near Combo5's end did not start.");
    }

    static void WaitAttackRollEnd()
    {
        if (playerController.IsRolling)
        {
            ThrowIfTimedOut("The Combo5 end-buffer roll did not end.");
            return;
        }

        ResetPlayer();
        SetStage(ValidationStage.PrepareBasicCancel);
    }

    static void PrepareBasicCancel()
    {
        if (FramesInStage < PreparationFrames)
            return;

        playerController.SetEditorMovementOverride(Vector2.right);
        playerController.RequestEditorAttack(0);
        SetStage(ValidationStage.WaitBasicAttackStart);
    }

    static void WaitBasicAttackStart()
    {
        if (!playerController.IsAttacking)
        {
            ThrowIfTimedOut(
                "Combo3 did not start for buffered-cancel validation.");
            return;
        }

        actionDuration =
            Mathf.Max(0.01f, animationGraph.CurrentAttackDuration);
        SetStage(ValidationStage.WaitBasicBufferPoint);
    }

    static void WaitBasicBufferPoint()
    {
        if (!playerController.IsAttacking)
        {
            throw new InvalidOperationException(
                "Combo3 ended before the buffered-cancel test.");
        }

        float cancelStart =
            playerController.BasicAttackRollCancelStartNormalized;
        float leadNormalized =
            BufferLeadSeconds / actionDuration;
        float requestAt =
            Mathf.Max(0.05f, cancelStart - leadNormalized);
        lastAttackNormalized =
            playerController.AttackNormalizedTime;
        if (lastAttackNormalized < requestAt)
            return;
        if (playerController.IsBasicAttackRollCancelWindowOpen)
        {
            throw new InvalidOperationException(
                "The buffered roll was requested after the cancel window.");
        }

        playerController.RequestEditorRoll();
        SetStage(ValidationStage.WaitBasicCancelRoll);
    }

    static void WaitBasicCancelRoll()
    {
        if (playerController.IsRolling)
        {
            if (playerController.IsAttacking ||
                !animationGraph.IsAttackToRollBlending)
            {
                throw new InvalidOperationException(
                    "Buffered Combo3 cancel did not use the direct roll branch.");
            }

            bufferedBasicCancelObserved = true;
            SetStage(ValidationStage.WaitBasicRollEnd);
            return;
        }

        if (!playerController.IsAttacking)
        {
            throw new InvalidOperationException(
                "An idle or locomotion frame appeared during buffered cancel.");
        }

        lastAttackNormalized =
            playerController.AttackNormalizedTime;
        ThrowIfTimedOut(
            "The early buffered roll was not consumed at the cancel window.");
    }

    static void WaitBasicRollEnd()
    {
        if (playerController.IsRolling)
        {
            ThrowIfTimedOut("The buffered Combo3 cancel roll did not end.");
            return;
        }

        WriteSuccessReport();
        Cleanup();
        FinishValidation(0);
    }

    static void ResetPlayer()
    {
        playerController.ClearBufferedActionInput();
        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorAimDirectionOverride(Vector3.forward);
        characterController.enabled = false;
        player.transform.SetPositionAndRotation(
            validationOrigin,
            validationRotation);
        characterController.enabled = true;
        Physics.SyncTransforms();
        characterController.Move(Vector3.down * 0.05f);
    }

    static void ThrowIfTimedOut(string message)
    {
        if (SecondsInStage > ActionTimeoutSeconds)
            throw new TimeoutException(message);
    }

    static void WriteSuccessReport()
    {
        Directory.CreateDirectory("Logs");
        string[] lines =
        {
            "Result=PASS",
            "ValidationMethod=SingleSlotActionInputBufferAndNormalizedQV2",
            "BufferDurationSeconds=0.2",
            "Priority=Roll>Skill>BasicAttack",
            $"DirectRollChain={rollChainObserved}",
            $"DirectAttackEndToRoll={attackEndRollObserved}",
            $"BufferedBasicCancel={bufferedBasicCancelObserved}",
            $"QChargeNormalized={qChargeObserved && qChargeStopObserved}",
            $"QSwordGlowNormalized={qSwordGlowObserved}",
            $"QSlashNormalized={qSlashObserved}",
            $"ObservedBasicCancelNormalized={lastAttackNormalized:0.000}",
        };
        File.WriteAllLines(ReportPath, lines);
        Debug.Log(
            "NAN2026_ACTION_BUFFER_VALIDATION: PASS - " +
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
                "ValidationMethod=SingleSlotActionInputBufferAndNormalizedQV2",
                $"Exception={exception.GetType().Name}: {exception.Message}",
            });
        Debug.LogException(exception);
    }

    static void Cleanup()
    {
        if (playerController != null)
        {
            playerController.ClearBufferedActionInput();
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
}
