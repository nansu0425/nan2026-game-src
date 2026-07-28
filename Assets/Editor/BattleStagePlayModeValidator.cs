using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// <c>BattleSceneNanSu.unity</c> 가 실제로 굴러가는지 Play Mode 에서 확인한다.
/// ASSET_PIPELINE.md 규칙 14("QA 는 로컬 Editor 스크립트로 구현한다")를 따르며,
/// 같은 저장소의 <c>MannyRollPlayModeValidator</c> 와 같은 방식으로 동작한다 —
/// 요청 파일이 있을 때만 Play Mode 로 들어가고, 프레임을 하나씩 밟으며 검사한다.
///
/// <para><b>여기서 보는 것은 넷이다.</b></para>
/// <list type="number">
/// <item><b>구역 전환</b> — 스테이지가 넘어갈 때만 플레이어가 다음 구역으로 옮겨진다.</item>
/// <item><b>전리품은 옮기지 않는다</b> — 전리품으로 증강을 먹어도 제자리다(§5-3의 두 경로
/// 중 <c>LootPickup</c>). 이게 이 씬에서 가장 틀리기 쉬운 지점이다.</item>
/// <item><b>루프 완주</b> — 타이틀에서 시작해 스테이지 3까지 클리어하면 엔딩에 닿는다.</item>
/// <item><b>지형이 실제로 통한다</b> — NavMesh 가 고지대까지 이어지고, 사람이 경사로를
/// 걸어 올라간다. 둘 다 통해야 "높이차 있는 아레나"가 성립한다(GAME_DESIGN.md §6-5).</item>
/// </list>
///
/// <para><b>자동 실행되지 않는다.</b> <c>Library/</c> 의 요청 파일이 있을 때만 살아나며
/// 그 폴더는 gitignore 대상이라 다른 사람이 프로젝트를 열어도 돌지 않는다(규칙 18 ②).</para>
/// </summary>
[InitializeOnLoad]
public static class BattleStagePlayModeValidator
{
    const string RequestPath = "Library/BattleStageValidation.request";
    const string ReportPath = "Logs/BattleStageValidation.txt";
    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";

    const int WarmupFrames = 10;
    const int RampClimbFrameBudget = 600;

    /// <summary>목표까지 걸어가는 데 허용하는 프레임. 이동 속도 3m/s 기준 넉넉하게 잡는다.</summary>
    const int WalkFrameBudget = 900;

    /// <summary>
    /// 스테이지 1 성문 앞 단의 윗면은 2.5m 다. 여기까지 올라와야 "경사로로 고지대에
    /// 도달했다"가 되며, 중간에 걸려 멈추는 것과 구분된다.
    /// </summary>
    const float RampSuccessFootHeight = 2.45f;

    /// <summary>스크린샷 해상도. 지형을 눈으로 확인하려는 것이라 크게 잡지 않는다.</summary>
    const int CaptureWidth = 1280;
    const int CaptureHeight = 720;

    /// <summary>카메라가 SmoothDamp 로 따라오므로 찍기 전에 자리를 잡을 시간을 준다.</summary>
    const int CaptureSettleFrames = 45;

    enum Stage
    {
        Warmup,
        StaticChecks,
        StartShotSettle,
        RampSetup,
        RampClimb,
        HighgroundShotSettle,
        WalkToLoot,
        WalkToPortal,
        Report,
    }

    static readonly List<string> Results = new();

    static Stage stage;
    static int stageStartedFrame;
    static int lastObservedFrame;
    static bool failed;

    static BattleStageAreas areas;
    static GameFlowController flow;
    static WebGLTestPlayerController playerController;
    static CharacterController playerBody;
    static Transform playerTransform;
    static Transform walkTarget;
    static float rampBestFootHeight;

    static BattleStagePlayModeValidator()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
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

    [MenuItem("Tools/NAN2026/Battle Stage/Validate In Play Mode")]
    public static void RequestValidation()
    {
        Directory.CreateDirectory("Library");
        File.WriteAllText(RequestPath, "run");
        TryStart();
    }

    public static void ValidateFromBatchMode() => RequestValidation();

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
            if (SceneManager.GetActiveScene().path != ScenePath)
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            EditorApplication.isPlaying = true;
            return;
        }

        Results.Clear();
        failed = false;
        rampBestFootHeight = float.MinValue;
        stage = Stage.Warmup;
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
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.update -= Tick;
            return;
        }

        // 일시정지 상태에서 한 프레임씩 밟는다. 프레임이 안 넘어갔으면 다시 밟는다.
        if (Time.frameCount == lastObservedFrame)
        {
            EditorApplication.Step();
            return;
        }

        lastObservedFrame = Time.frameCount;

        switch (stage)
        {
            case Stage.Warmup:
                if (Time.frameCount - stageStartedFrame >= WarmupFrames)
                    EnterStage(Stage.StaticChecks);
                break;

            case Stage.StaticChecks:
                RunStaticChecks();
                MovePlayerToStageOneStart();
                EnterStage(Stage.StartShotSettle);
                break;

            case Stage.StartShotSettle:
                if (Time.frameCount - stageStartedFrame >= CaptureSettleFrames)
                {
                    CaptureView("Logs/BattleStage_Start.png");
                    EnterStage(Stage.RampSetup);
                }

                break;

            case Stage.RampSetup:
                SetUpRampClimb();
                EnterStage(Stage.RampClimb);
                break;

            case Stage.RampClimb:
                UpdateRampClimb();
                break;

            case Stage.HighgroundShotSettle:
                if (Time.frameCount - stageStartedFrame >= CaptureSettleFrames)
                {
                    CaptureView("Logs/BattleStage_Highground.png");
                    BeginWalk(
                        FindInStage(1, "Interactions/Loot_03"),
                        Stage.WalkToLoot);
                }

                break;

            case Stage.WalkToLoot:
                UpdateWalk(
                    "V15 걸어가서 전리품을 밟으면 증강 선택이 열린다",
                    () => flow.State == GameState.AugmentPick,
                    OnLootReached);
                break;

            case Stage.WalkToPortal:
                UpdateWalk(
                    "V16 걸어가서 포탈을 밟으면 스테이지가 넘어간다",
                    () => flow.State == GameState.AugmentPick &&
                          flow.PendingAugmentReason ==
                          GameFlowController.AugmentPickReason
                              .StageClearReward,
                    OnPortalReached);
                break;

            case Stage.Report:
                break;
        }
    }

    static void EnterStage(Stage next)
    {
        stage = next;
        stageStartedFrame = Time.frameCount;
    }

    // ---- 검사 --------------------------------------------------------------

    /// <summary>
    /// 프레임을 넘기지 않고 한 번에 끝나는 검사들. 흐름 전이는 전부 메서드 호출이라
    /// 물리 갱신을 기다릴 필요가 없고, 오히려 <b>같은 프레임 안에서 비교해야</b>
    /// 중력·이동이 섞이지 않아 "전리품은 안 옮긴다"를 깨끗하게 볼 수 있다.
    /// </summary>
    static void RunStaticChecks()
    {
        if (!ResolveSceneObjects())
            return;

        Check(
            "V6-a 씬을 열면 1번 구역만 켜져 있다",
            areas.ActiveStage == 1,
            $"ActiveStage={areas.ActiveStage}");

        flow.StartGame();
        Check(
            "V6-b START → 전투 상태 · 스테이지 1",
            flow.State == GameState.Battle && flow.CurrentStage == 1,
            $"state={flow.State} stage={flow.CurrentStage}");

        // --- V10: 전리품으로 증강을 먹어도 제자리여야 한다 ---
        // 시작점에서 일부러 멀리 떨어뜨려 두고, 돌아온 뒤 그 자리에 그대로 있는지 본다.
        playerBody.enabled = false;
        Vector3 displaced = new(6f, 1.1f, -6f);
        playerTransform.position = displaced;
        playerBody.enabled = true;

        int stageBeforeLoot = areas.ActiveStage;
        flow.PickUpLoot();
        bool enteredPick = flow.State == GameState.AugmentPick;
        bool lootReason =
            flow.PendingAugmentReason ==
            GameFlowController.AugmentPickReason.LootPickup;
        flow.ConfirmAugment();

        float movedDistance =
            Vector3.Distance(playerTransform.position, displaced);
        Check(
            "V10 전리품 증강은 플레이어를 옮기지 않는다",
            enteredPick &&
            lootReason &&
            flow.State == GameState.Battle &&
            areas.ActiveStage == stageBeforeLoot &&
            movedDistance < 0.001f,
            $"이동거리={movedDistance:0.0000}m " +
            $"구역={stageBeforeLoot}→{areas.ActiveStage} 이유={lootReason}");

        // --- V11: 클리어 보상 경로에서는 다음 구역으로 옮겨져야 한다 ---
        flow.ClearStage();
        bool clearReason =
            flow.PendingAugmentReason ==
            GameFlowController.AugmentPickReason.StageClearReward;
        flow.ConfirmAugment();

        Transform stage2Start = FindPlayerStart(2);
        float startDistance =
            stage2Start != null
                ? Vector3.Distance(playerTransform.position, stage2Start.position)
                : float.MaxValue;
        Check(
            "V11 스테이지 클리어는 다음 구역으로 옮긴다",
            clearReason &&
            flow.CurrentStage == 2 &&
            areas.ActiveStage == 2 &&
            startDistance < 0.001f,
            $"stage={flow.CurrentStage} 구역={areas.ActiveStage} " +
            $"시작점거리={startDistance:0.0000}m");

        Check(
            "V11-b 넘어간 구역만 켜져 있다",
            IsOnlyStageActive(2),
            ActiveStageReport());

        // --- V11-c: 구역이 바뀌어도 카메라가 따라 순간이동해야 한다 ---
        //
        // 구역 루트는 500m 씩 떨어져 있는데, 컨트롤러의 카메라는 SmoothDamp 로 따라온다.
        // 전환 때 카메라를 다시 잡아 주지 않으면 <b>그 500m 를 훑고 날아가</b> 플레이어에게는
        // "다음 방으로 갔다"가 아니라 "어딘가로 던져졌다"로 읽힌다. 여기서 그 거리를 잰다.
        float cameraGap = MeasureCameraGap();
        Check(
            "V11-c 구역 전환 직후 카메라가 플레이어를 잡고 있다",
            cameraGap < 1f,
            $"카메라가 있어야 할 곳에서 {cameraGap:0.0}m 떨어져 있음 " +
            "(SmoothDamp 가 그 거리를 훑으면 전환이 순간이동으로 읽힌다)");

        // --- V12: 루프가 엔딩까지 닿는다 ---
        flow.ClearStage();
        flow.ConfirmAugment();
        bool reachedStage3 =
            flow.CurrentStage == 3 && areas.ActiveStage == 3;
        flow.ClearStage();
        Check(
            "V12 스테이지 3 클리어 → 엔딩 (증강 없이 바로)",
            reachedStage3 && flow.State == GameState.Ending,
            $"stage3도달={reachedStage3} state={flow.State}");

        // 결과 화면에서 새 판으로 되돌린다. 이후 검사는 전투 중을 전제로 하며,
        // 이 호출로 전리품 오브젝트도 함께 되살아난다.
        flow.Restart();
        Check(
            "V12-b 결과 화면에서 재시작하면 스테이지 1 전투로 돌아온다",
            flow.State == GameState.Battle &&
            flow.CurrentStage == 1 &&
            areas.ActiveStage == 1,
            $"state={flow.State} stage={flow.CurrentStage} 구역={areas.ActiveStage}");

        // --- V5: NavMesh 가 시작점에서 고지대까지 이어지는가 ---
        RunNavMeshChecks();
        RunPlaceholderUiCheck();
    }

    /// <summary>
    /// 전투 중에는 버튼 패널이 화면을 가리지 않고, 선택이 필요한 순간에는 뜨는지 본다.
    /// 이 씬에서 흐름을 움직이는 것은 필드의 전리품과 포탈이므로 전투 중 패널은 없어야
    /// 하고, 증강 3택은 §4-4 대로 화면 모달이어야 한다.
    /// </summary>
    static void RunPlaceholderUiCheck()
    {
        FlowPlaceholderUI placeholder =
            Object.FindFirstObjectByType<FlowPlaceholderUI>();
        if (placeholder == null)
        {
            Check("V13 흐름 패널 표시", false, "FlowPlaceholderUI 를 찾지 못함");
            return;
        }

        // 현재 상태는 Battle 이어야 한다(직전 검사에서 스테이지 1로 되돌려 놓았다).
        bool hiddenInBattle =
            flow.State == GameState.Battle && !placeholder.ShowsPanel;

        flow.PickUpLoot();
        bool shownInAugmentPick = placeholder.ShowsPanel;
        bool timeStopped = Mathf.Approximately(Time.timeScale, 0f);
        flow.ConfirmAugment();
        bool timeResumed = Mathf.Approximately(Time.timeScale, 1f);

        Check(
            "V13 전투 중에는 버튼 패널이 화면을 가리지 않는다",
            hiddenInBattle,
            $"state={flow.State} 패널표시={placeholder.ShowsPanel}");
        Check(
            "V13-b 증강 선택에서는 패널이 뜬다",
            shownInAugmentPick,
            $"패널표시={shownInAugmentPick}");
        Check(
            "V14 증강 선택 동안 게임 시간이 멈춘다 (§4-4)",
            timeStopped && timeResumed,
            $"선택중 timeScale=0 → {timeStopped}, 복귀 후 timeScale=1 → {timeResumed}");
    }

    /// <summary>
    /// <b>세 구역 전부</b>에 대해 "시작점에서 모든 배치 지점까지 걸어서 닿는가"를 본다.
    ///
    /// <para>구역 하나만 보던 옛 검사를 넓힌 이유는 지형이 셋으로 갈라졌기 때문이다.
    /// 그리고 이 검사가 <b>고지대 연결을 자동으로 포함</b>한다 — 스테이지 2 의 성벽 순찰로와
    /// 3 의 상단 뜰이 배치 지점을 갖고 있으므로, 경사로가 끊기면 여기서 바로 드러난다.</para>
    /// </summary>
    static void RunNavMeshChecks()
    {
        int offNavMesh = 0;
        int unreachable = 0;
        int total = 0;
        string firstFailure = null;

        for (int stage = 1; stage <= BattleStageLayouts.StageCount; stage++)
        {
            areas.ActivateStage(stage);

            Transform start = FindPlayerStart(stage);
            if (start == null ||
                !NavMesh.SamplePosition(
                    start.position, out NavMeshHit startHit, 2f, NavMesh.AllAreas))
            {
                Check($"V5 Stage {stage} 시작점이 NavMesh 위에 있다", false, "시작점을 찾지 못함");
                continue;
            }

            BattleStageLayouts.Layout layout = BattleStageLayouts.Get(stage);
            for (int zone = 0; zone < layout.Zones.Length; zone++)
            {
                for (int slot = 0; slot < BattleStageLayouts.SpawnPattern.Length; slot++)
                {
                    Transform spawn = FindZoneSpawn(stage, zone, slot);
                    total++;

                    string label =
                        $"Stage {stage} / {layout.Zones[zone].Name} / Spawn_{slot + 1:00}";

                    if (spawn == null ||
                        !NavMesh.SamplePosition(
                            spawn.position, out NavMeshHit goalHit, 2f, NavMesh.AllAreas))
                    {
                        offNavMesh++;
                        firstFailure ??= label + " (NavMesh 밖)";
                        continue;
                    }

                    NavMeshPath path = new();
                    NavMesh.CalculatePath(
                        startHit.position, goalHit.position, NavMesh.AllAreas, path);
                    if (path.status != NavMeshPathStatus.PathComplete)
                    {
                        unreachable++;
                        firstFailure ??= label + $" ({path.status})";
                    }
                }
            }
        }

        areas.ActivateStage(1);

        Check(
            "V5-a 세 구역의 모든 배치 지점이 NavMesh 위에 있다",
            offNavMesh == 0,
            $"벗어난 지점 {offNavMesh}/{total}개" +
            (firstFailure != null ? $" — 첫 실패: {firstFailure}" : ""));

        Check(
            "V5-b 시작점에서 모든 배치 지점까지 경로가 끊기지 않는다 (고지대 포함)",
            unreachable == 0,
            $"닿지 않는 지점 {unreachable}/{total}개" +
            (firstFailure != null ? $" — 첫 실패: {firstFailure}" : ""));
    }

    /// <summary>
    /// 경사로 아래에 플레이어를 세우고 위쪽으로 걷게 한다. 컨트롤러가 이미 갖고 있는
    /// 에디터 입력 override 를 쓰므로 가짜 입력 장치를 만들 필요가 없다.
    /// </summary>
    static void SetUpRampClimb()
    {
        if (playerController == null || playerBody == null)
            return;

        areas.ActivateStage(1);

        // 경사로 오브젝트에서 시작 위치와 방향을 유도한다. 아레나 상수를 바꿔 다시
        // 생성해도 이 검사가 따라오게 하려는 것이다.
        // 스테이지 1 의 유일한 경사로 — 성문 앞 단(2.5m)으로 오르는 길이다.
        Transform ramp = FindInStage(1, "Ramps/Ramp_GateField");
        if (ramp == null)
        {
            Check("V4 경사로 걸어 오르기", false, "Ramps/Ramp_GateField 를 찾지 못함");
            Finish();
            return;
        }

        Vector3 climbDirection = ramp.forward;
        climbDirection.y = 0f;
        climbDirection.Normalize();

        Vector3 rampLowEnd =
            ramp.position - ramp.forward * (ramp.localScale.z * 0.5f);
        Vector3 standPoint =
            rampLowEnd - climbDirection * 2f +
            Vector3.up * (playerBody.height * 0.5f + 0.05f);
        standPoint.y = playerBody.height * 0.5f + 0.05f;

        playerBody.enabled = false;
        playerTransform.position = standPoint;
        playerBody.enabled = true;

        playerController.SetEditorAimDirectionOverride(climbDirection);
        playerController.SetEditorRunningOverride(false);
        playerController.SetEditorMovementOverride(
            ToLocalInput(climbDirection));
    }

    static void UpdateRampClimb()
    {
        float footHeight = playerTransform.position.y - playerBody.height * 0.5f;
        rampBestFootHeight = Mathf.Max(rampBestFootHeight, footHeight);

        bool climbed = footHeight >= RampSuccessFootHeight;
        bool budgetSpent =
            Time.frameCount - stageStartedFrame >= RampClimbFrameBudget;
        if (!climbed && !budgetSpent)
            return;

        playerController.SetEditorMovementOverride(null);
        playerController.SetEditorAimDirectionOverride(null);
        playerController.SetEditorRunningOverride(null);

        Check(
            "V4 경사로를 걸어서 고지대까지 올라간다",
            climbed,
            $"도달한 발 높이 {rampBestFootHeight:0.00}m / 목표 " +
            $"{RampSuccessFootHeight:0.00}m (고지대 2.50m)");

        EnterStage(Stage.HighgroundShotSettle);
    }

    // ---- 걸어가서 밟기 -----------------------------------------------------

    /// <summary>
    /// 목표 오브젝트를 향해 걷기 시작한다. 이 검사들이 이 씬에서 가장 중요한 것들이다 —
    /// 상시 버튼이 아니라 <b>필드의 오브젝트를 밟아서</b> 흐름이 움직여야 하고, 그러려면
    /// 지형이 실제로 걸어서 닿을 수 있어야 한다.
    /// </summary>
    static void BeginWalk(Transform target, Stage walkStage)
    {
        walkTarget = target;
        if (walkTarget == null)
        {
            Check(
                walkStage == Stage.WalkToLoot ? "V15 전리품 밟기" : "V16 포탈 밟기",
                false,
                "목표 오브젝트를 찾지 못함");
            Finish();
            return;
        }

        playerController.SetEditorRunningOverride(false);
        EnterStage(walkStage);
    }

    static void UpdateWalk(
        string label,
        System.Func<bool> succeeded,
        System.Action onSucceeded)
    {
        Vector3 toTarget = walkTarget.position - playerTransform.position;
        toTarget.y = 0f;

        if (succeeded())
        {
            StopWalking();
            Check(label, true, $"남은 거리 {toTarget.magnitude:0.00}m");
            onSucceeded();
            return;
        }

        if (Time.frameCount - stageStartedFrame >= WalkFrameBudget)
        {
            StopWalking();
            Check(
                label,
                false,
                $"{WalkFrameBudget}프레임 안에 닿지 못함 — 남은 거리 " +
                $"{toTarget.magnitude:0.00}m, state={flow.State}");
            Finish();
            return;
        }

        if (toTarget.sqrMagnitude > 0.0001f)
        {
            Vector3 direction = toTarget.normalized;
            playerController.SetEditorAimDirectionOverride(direction);
            playerController.SetEditorMovementOverride(ToLocalInput(direction));
        }
    }

    static void StopWalking()
    {
        playerController.SetEditorMovementOverride(null);
        playerController.SetEditorAimDirectionOverride(null);
        playerController.SetEditorRunningOverride(null);
    }

    static void OnLootReached()
    {
        Check(
            "V15-b 전리품 경로라 같은 스테이지로 돌아온다",
            flow.PendingAugmentReason ==
            GameFlowController.AugmentPickReason.LootPickup,
            $"이유={flow.PendingAugmentReason}");

        Vector3 positionBefore = playerTransform.position;
        flow.ConfirmAugment();
        Check(
            "V15-c 증강을 고른 뒤에도 제자리에서 이어서 한다",
            flow.State == GameState.Battle &&
            areas.ActiveStage == 1 &&
            Vector3.Distance(playerTransform.position, positionBefore) < 0.001f,
            $"state={flow.State} 구역={areas.ActiveStage}");

        BeginWalk(FindInStage(1, "Interactions/StagePortal"), Stage.WalkToPortal);
    }

    static void OnPortalReached()
    {
        flow.ConfirmAugment();
        Check(
            "V16-b 포탈을 밟으면 스테이지 2 구역으로 옮겨진다",
            flow.CurrentStage == 2 && areas.ActiveStage == 2,
            $"stage={flow.CurrentStage} 구역={areas.ActiveStage}");

        Finish();
    }

    static void MovePlayerToStageOneStart()
    {
        Transform start = FindPlayerStart(1);
        if (start == null || playerBody == null)
            return;

        playerBody.enabled = false;
        playerTransform.SetPositionAndRotation(start.position, start.rotation);
        playerBody.enabled = true;
    }

    /// <summary>
    /// 플레이 화면을 PNG 로 남긴다. batchmode 에는 Game View 가 없으므로
    /// <c>ScreenCapture</c> 대신 카메라를 RenderTexture 로 직접 그린다.
    /// 결과는 <c>Logs/</c> 에 두어 저장소에 들어가지 않게 한다.
    /// </summary>
    static void CaptureView(string path)
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;

        RenderTexture target = new(CaptureWidth, CaptureHeight, 24);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;

        camera.targetTexture = target;
        camera.Render();

        RenderTexture.active = target;
        Texture2D image = new(CaptureWidth, CaptureHeight, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0f, 0f, CaptureWidth, CaptureHeight), 0, 0);
        image.Apply();

        camera.targetTexture = previousTarget;
        RenderTexture.active = previousActive;

        Directory.CreateDirectory("Logs");
        File.WriteAllBytes(path, image.EncodeToPNG());

        Object.DestroyImmediate(image);
        target.Release();
        Object.DestroyImmediate(target);
    }

    // ---- 씬 조회 -----------------------------------------------------------

    static bool ResolveSceneObjects()
    {
        areas = Object.FindFirstObjectByType<BattleStageAreas>();
        flow = Object.FindFirstObjectByType<GameFlowController>();
        playerController =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();

        if (areas == null || flow == null || playerController == null)
        {
            Check(
                "씬 구성",
                false,
                $"areas={areas != null} flow={flow != null} " +
                $"player={playerController != null}");
            Finish();
            return false;
        }

        playerTransform = playerController.transform;
        playerBody = playerController.GetComponent<CharacterController>();
        return playerBody != null;
    }

    /// <summary>
    /// 카메라가 "있어야 할 자리"(플레이어 + 고정 offset)에서 얼마나 떨어져 있는지.
    /// 전환 직후에 재면 카메라가 따라왔는지 아니면 아직 옛 구역에 남아 있는지가 그대로 나온다.
    /// </summary>
    static float MeasureCameraGap()
    {
        if (playerController == null)
            return float.MaxValue;

        Transform camera = playerController.FollowCamera;
        if (camera == null)
            return float.MaxValue;

        Vector3 expected =
            playerTransform.position + Vector3.up * 0.8f + playerController.CameraOffset;
        return Vector3.Distance(camera.position, expected);
    }

    static Transform FindPlayerStart(int stage) =>
        FindInStage(stage, "PlayerStart");

    /// <summary>
    /// 구역 안 <paramref name="spawnIndex"/> 번째 배치 지점. 옛 평면 목록
    /// (<c>SpawnPoints/SpawnPoint_NN</c>) 대신 <b>구역별로 묶인 계층</b>을 찾는다 —
    /// 개정 3 의 사전 배치가 무리 단위이므로 지점도 무리로 묶여 있다.
    /// </summary>
    static Transform FindZoneSpawn(int stage, int zoneIndex, int spawnIndex)
    {
        BattleStageLayouts.Layout layout = BattleStageLayouts.Get(stage);
        if (zoneIndex < 0 || zoneIndex >= layout.Zones.Length)
            return null;

        return FindInStage(
            stage,
            $"ZoneSpawns/{layout.Zones[zoneIndex].Name}/Spawn_{spawnIndex + 1:00}");
    }

    static Transform FindInStage(int stage, string path)
    {
        Transform root = FindStageRoot(stage);
        return root != null ? root.Find(path) : null;
    }

    static Transform FindStageRoot(int stage)
    {
        GameObject stageAreas = GameObject.Find("Stage Areas");
        if (stageAreas != null)
        {
            Transform direct = stageAreas.transform.Find($"Stage_{stage:00}");
            if (direct != null)
                return direct;
        }

        // 구역이 꺼져 있으면 GameObject.Find 로는 안 잡힌다. 컴포넌트가 들고 있는
        // 참조를 통해 비활성 구역까지 찾는다.
        if (areas == null)
            return null;

        Transform areasTransform = areas.transform;
        return areasTransform.Find($"Stage_{stage:00}");
    }

    static bool IsOnlyStageActive(int stage)
    {
        for (int index = 1; index <= 3; index++)
        {
            Transform root = FindStageRoot(index);
            if (root == null)
                return false;
            if (root.gameObject.activeSelf != (index == stage))
                return false;
        }

        return true;
    }

    static string ActiveStageReport()
    {
        List<string> parts = new();
        for (int index = 1; index <= 3; index++)
        {
            Transform root = FindStageRoot(index);
            parts.Add(
                $"Stage_{index:00}=" +
                (root != null ? root.gameObject.activeSelf.ToString() : "없음"));
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// 월드 방향을 컨트롤러가 받는 카메라 상대 입력으로 바꾼다. 컨트롤러가 입력을
    /// <c>카메라 forward × y + 카메라 right × x</c> 로 푸므로 그 역변환이다.
    /// </summary>
    static Vector2 ToLocalInput(Vector3 worldDirection)
    {
        Camera camera = Camera.main;
        if (camera == null)
            return new Vector2(worldDirection.x, worldDirection.z);

        Vector3 forward = camera.transform.forward;
        Vector3 right = camera.transform.right;
        forward.y = 0f;
        right.y = 0f;
        forward.Normalize();
        right.Normalize();

        worldDirection.y = 0f;
        worldDirection.Normalize();
        return new Vector2(
            Vector3.Dot(worldDirection, right),
            Vector3.Dot(worldDirection, forward));
    }

    // ---- 보고 --------------------------------------------------------------

    static void Check(string label, bool passed, string detail)
    {
        failed |= !passed;
        Results.Add($"[{(passed ? "PASS" : "FAIL")}] {label} — {detail}");
    }

    static void Finish()
    {
        EnterStage(Stage.Report);

        string report =
            "NAN2026_BATTLE_STAGE_VALIDATION: " +
            (failed ? "FAIL" : "PASS") + "\n" +
            string.Join("\n", Results);

        Directory.CreateDirectory("Logs");
        File.WriteAllText(ReportPath, report);
        if (failed)
            Debug.LogError(report);
        else
            Debug.Log(report);

        if (File.Exists(RequestPath))
            File.Delete(RequestPath);

        EditorApplication.update -= Tick;
        EditorApplication.isPaused = false;

        if (Application.isBatchMode)
        {
            EditorApplication.Exit(failed ? 1 : 0);
            return;
        }

        EditorApplication.isPlaying = false;
    }
}
