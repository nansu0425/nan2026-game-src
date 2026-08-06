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
/// <para><b>여기서 보는 것은 일곱이다.</b></para>
/// <list type="number">
/// <item><b>구역 전환</b> — 스테이지가 넘어갈 때만 플레이어가 다음 구역으로 옮겨진다.</item>
/// <item><b>전리품은 옮기지 않는다</b> — 전리품으로 증강을 먹어도 제자리다(§5-3의 두 경로
/// 중 <c>LootPickup</c>). 이게 이 씬에서 가장 틀리기 쉬운 지점이다.</item>
/// <item><b>루프 완주</b> — 타이틀에서 시작해 스테이지 3까지 클리어하면 엔딩에 닿는다.</item>
/// <item><b>지형이 실제로 통한다</b> — NavMesh 가 네 구역 전부에 이어지고(V5), 사람이
/// 엄폐물이 만든 <b>좁은 문</b>을 지나 포탈까지 걸어간다(V16). 지형이 평면이 된 뒤로
/// 동선을 강제하는 것은 높이가 아니라 폭이므로, 통하는지 여부도 거기서 갈린다.</item>
/// <item><b>플레이어가 지면 위에 서 있다</b>(V6-a-foot · V11-foot) — 배치 좌표가 캡슐
/// 절반만큼 어긋나면 <b>정지한 시작 순간에만</b> 바닥에 파묻히고, 한 걸음만 걸으면
/// <see cref="CharacterController"/> 가 밀어내 사라진다. 다른 검사가 전부 통과하는
/// 이유가 그것이라 <b>움직이기 전에</b> 재는 검사를 따로 둔다.</item>
/// <item><b>구역마다 적이 준비된다</b>(V7) — 세 구역 각각에서 배치된 적이 초기화까지
/// 끝나야 한다. <b>2·3 구역이 특히 위험하다</b> — 그 루트는 <c>StageStarted</c> 가
/// 발행되는 <b>도중</b>에 켜지므로, 매니저가 그때 건 구독으로는 그 호출을 받지 못한다.
/// 실제로 <c>PlacedEnemyManager.OnEnable</c> 의 자체 시작이 없으면 여기서 살아 있는 적이
/// 0 으로 나온다(2026-07-28 A/B 확인).</item>
/// <item><b>전멸이 출구를 연다</b>(V15) — §4-3 의 "배치된 적 전멸 = 클리어". 전멸 전에는
/// 잠겨 있고, 전부 잡으면 열리며, 전리품을 든 적이 죽은 자리에 전리품이 떨어진다(§5-2).</item>
/// </list>
///
/// <para><b>여기서 보지 <i>않는</i> 것: 공격이 발동하는가.</b> 그것은 씬이 아니라 캐릭터의
/// 문제이고 <c>MannyAttackPlayModeValidator</c> 가 <c>SampleSceneChanpago</c> 에서 공격
/// 인덱스 0·1·2 전부를 이미 본다 — 이 씬의 플레이어는 그 씬에서 받아온 같은 컨트롤러라
/// 여기 같은 검사를 두면 <b>씬만 다른 중복</b>이 된다. 그래서 E·기본 공격 단계는 남기되
/// PASS/FAIL 을 붙이지 않는다. 그 단계의 산출물은 <b>스크린샷</b>이고, 이펙트가 교전
/// 장면에서 어떻게 보이는지는 사람이 그림을 보고 판단할 몫이다. 다만 이 씬에서만 틀릴 수
/// 있는 것(V18-b 디버그 선 · V18-c 지면 레이어 마스크)은 그대로 검사한다.</para>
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

    /// <summary>목표까지 걸어가는 데 허용하는 프레임. 이동 속도 3m/s 기준 넉넉하게 잡는다.</summary>
    const int WalkFrameBudget = 900;

    /// <summary>
    /// 포탈로 걷기 시작하는 자리를 문턱에서 얼마나 남쪽에 잡을지. 문턱을 <b>지나서</b>
    /// 걸어야 이 검사가 좁은 문의 통과 가능성을 확인하는 것이 된다.
    /// </summary>
    const float ThresholdApproachDistance = 4f;

    /// <summary>스크린샷 해상도. 지형을 눈으로 확인하려는 것이라 크게 잡지 않는다.</summary>
    const int CaptureWidth = 1280;
    const int CaptureHeight = 720;

    /// <summary>카메라가 SmoothDamp 로 따라오므로 찍기 전에 자리를 잡을 시간을 준다.</summary>
    const int CaptureSettleFrames = 45;

    /// <summary>
    /// 구역 전환 직후 카메라가 제자리에 있다고 볼 허용 거리.
    ///
    /// <para><b>일부러 느슨하다.</b> 이 검사가 잡으려는 실패는 카메라가 구역 간격
    /// <b>510m 를 훑고 날아가는 것</b>이지 몇십 cm 의 어긋남이 아니다. 예전 값 1m 는 그
    /// 목적에 비해 지나치게 촘촘해서, 카메라 연출을 조금만 손봐도 <b>정상인 카메라가
    /// 실패</b>했다 — 실제로 <c>cameraFramingOffset</c>(플레이어를 화면 중앙 위로 올리는
    /// 값)이 들어오자 완벽히 스냅된 순간에도 1.072m 가 나와 계속 FAIL 이었다
    /// (2026-08-06). 여기서 카메라 식을 그대로 따라 적으면 그 식이 바뀔 때마다 또
    /// 어긋나므로, <b>식을 추적하는 대신 자를 연다.</b></para>
    /// </summary>
    const float CameraGapTolerance = 5f;

    enum Stage
    {
        Warmup,
        StaticChecks,
        StartShotSettle,
        SkillCast,
        PrimaryCast,
        GateChecks,
        GateFieldShotSettle,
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

    /// <summary>포탈로 걸어가는 동안 밟은 전리품 수. 리포트에만 남긴다.</summary>
    static int lootPickedUpWhileWalking;

    static float skillCastStartedAt;
    static bool skillImpactCaptured;

    /// <summary>E(도약 강타)의 공격 인덱스. <c>DarkKnightESkillCombat</c> 과 같아야 한다.</summary>
    const int SkillAttackIndex = 2;

    /// <summary>
    /// 임팩트 순간을 담는 시점. 임팩트가 <c>26 / 30 = 0.87초</c>이고 화면 섬광이
    /// 0.2초 남짓이라 그 안에 든다 — 섬광·왜곡이 절정인 그림이다.
    /// </summary>
    const float SkillImpactCaptureSeconds = 1f;

    /// <summary>
    /// 지면 그을림을 담는 시점.
    ///
    /// <para><b>왜 이렇게 늦는가</b> — 충격 왜곡이 <c>impactDistortionDuration = 1.5초</c>
    /// 동안 화면 전체를 일그러뜨려 그 사이에는 지면이 보이지 않는다(실측 — 1.05초에 찍은
    /// 첫 그림이 통째로 하얬다). 임팩트(0.87초)에 왜곡 1.5초를 더한 뒤가 2.4초이고,
    /// 그을림은 <c>0.4 + 0.2 + 2.4</c> 초까지 진하게 남으므로 여기서 찍으면 둘 다 만족한다.</para>
    /// </summary>
    const float SkillCaptureSeconds = 2.6f;

    /// <summary>기본 공격의 인덱스. <c>DarkKnightDarkSlashVfx.primaryAttackIndex</c> 와 같다.</summary>
    const int PrimaryAttackIndex = 0;

    /// <summary>
    /// 참격을 담는 시점. 리본 트레일 수명이 0.33초라 휘두르는 중에 들어가야 한다.
    /// </summary>
    const float PrimaryCaptureSeconds = 0.45f;

    /// <summary>휘두르기가 끝나기를 기다리는 상한. 넘으면 그냥 진행한다.</summary>
    const float PrimaryMaxWaitSeconds = 3f;

    static float primaryCastStartedAt;
    static bool primaryCaptured;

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
        lootPickedUpWhileWalking = 0;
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
                    // 적이 아직 살아 있는 동안 찍는다 — 이 그림의 용도가 "배치가
                    // 어떻게 보이는가"라서, 뒤이은 전멸 검사 다음에 찍으면 시체만 남는다.
                    CaptureView("Logs/BattleStage_Start.png");
                    BeginSkillCast();
                }

                break;

            case Stage.SkillCast:
                UpdateSkillCast();
                break;

            case Stage.PrimaryCast:
                UpdatePrimaryCast();
                break;

            case Stage.GateChecks:
                RunGateChecks();
                SetUpGateThresholdApproach();
                EnterStage(Stage.GateFieldShotSettle);
                break;

            case Stage.GateFieldShotSettle:
                if (Time.frameCount - stageStartedFrame >= CaptureSettleFrames)
                {
                    CaptureView("Logs/BattleStage_GateField.png");
                    BeginWalk(
                        FindInStage(1, "Interactions/StagePortal"),
                        Stage.WalkToPortal);
                }

                break;

            case Stage.WalkToPortal:
                UpdateWalk(
                    "V16 성문 문턱을 지나 포탈을 밟으면 스테이지가 넘어간다",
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

        SelectPlayerCharacter();

        Check(
            "V6-a 씬을 열면 1번 구역만 켜져 있다",
            areas.ActiveStage == 1,
            $"ActiveStage={areas.ActiveStage}");

        // 아직 아무것도 옮기지 않은 상태다 — 여기 서 있는 것은 BattleStageAreas.Awake 의
        // ActivateStage(1) 이 놓은 자리이므로, 이 검사가 곧 <b>게임을 켠 순간</b>의 발 높이다.
        CheckFootOnGround("V6-a-foot 게임을 켠 순간 플레이어가 지면 위에 서 있다");

        flow.StartGame();
        Check(
            "V6-b START → 전투 상태 · 스테이지 1",
            flow.State == GameState.Battle && flow.CurrentStage == 1,
            $"state={flow.State} stage={flow.CurrentStage}");

        CheckEnemiesReady(1, "V7-a");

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

        // 마커가 아니라 <b>마커가 뜻하는 루트 자리</b>와 비교한다 — 마커는 지면 좌표이고
        // 루트는 캡슐 한가운데라, 마커와의 거리를 재면 정상 배치도 캡슐 절반만큼 벌어진다.
        Transform stage2Start = FindPlayerStart(2);
        float startDistance =
            stage2Start != null
                ? Vector3.Distance(
                    playerTransform.position,
                    PlayerGroundPlacement.RootPositionFor(
                        playerBody, stage2Start.position))
                : float.MaxValue;
        Check(
            "V11 스테이지 클리어는 다음 구역으로 옮긴다",
            clearReason &&
            flow.CurrentStage == 2 &&
            areas.ActiveStage == 2 &&
            startDistance < 0.001f,
            $"stage={flow.CurrentStage} 구역={areas.ActiveStage} " +
            $"시작점거리={startDistance:0.0000}m");

        CheckFootOnGround("V11-foot 구역 전환 직후에도 지면 위에 서 있다");

        Check(
            "V11-b 넘어간 구역만 켜져 있다",
            IsOnlyStageActive(2),
            ActiveStageReport());

        CheckEnemiesReady(2, "V7-b");

        // --- V11-c: 구역이 바뀌어도 카메라가 따라 순간이동해야 한다 ---
        //
        // 구역 루트는 500m 씩 떨어져 있는데, 컨트롤러의 카메라는 SmoothDamp 로 따라온다.
        // 전환 때 카메라를 다시 잡아 주지 않으면 <b>그 500m 를 훑고 날아가</b> 플레이어에게는
        // "다음 방으로 갔다"가 아니라 "어딘가로 던져졌다"로 읽힌다. 여기서 그 거리를 잰다.
        float cameraGap = MeasureCameraGap();
        Check(
            "V11-c 구역 전환 직후 카메라가 플레이어를 잡고 있다",
            cameraGap < CameraGapTolerance,
            $"카메라가 있어야 할 곳에서 {cameraGap:0.0}m 떨어져 있음 " +
            $"(허용 {CameraGapTolerance:0}m — SmoothDamp 가 실패하면 510m 다) " +
            "(SmoothDamp 가 그 거리를 훑으면 전환이 순간이동으로 읽힌다)");

        // --- V12: 루프가 엔딩까지 닿는다 ---
        flow.ClearStage();
        flow.ConfirmAugment();
        bool reachedStage3 =
            flow.CurrentStage == 3 && areas.ActiveStage == 3;
        CheckEnemiesReady(3, "V7-c");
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

        // --- V7-d: 같은 구역이 다시 시작되는 경로 ---
        //
        // 여기서는 구역이 <b>이미 켜져 있어</b> SetActive 가 아무 일도 하지 않는다. 즉
        // 매니저의 OnEnable 이 오지 않고 StageStarted 만 온다. 이 경로가 재초기화를
        // 못 하면 적이 부활하지 않아 <b>더 잡을 적도 떨어질 전리품도 없어진다</b> —
        // 구역 전환이 없는 EnemyTestSceneTesh 에서는 스테이지가 넘어갈 때마다 이 경로다.
        KillAllEnemies(FindStageManager(1));
        flow.FailRun();
        flow.Restart();
        CheckEnemiesReady(1, "V7-d");

        // --- V5: NavMesh 가 시작점에서 네 구역의 배치 지점까지 이어지는가 ---
        RunNavMeshChecks();
        RunPlaceholderUiCheck();
    }

    /// <summary>
    /// 캐릭터를 고른다. <b>검사가 아니라 검증기가 게임을 시작하는 방법이다.</b>
    ///
    /// <para>사람의 경로는 타이틀의 "게임 시작" → <see cref="TitleScreen"/> 이
    /// <c>StartGame()</c> 과 <b>선택 화면 띄우기를 함께</b> 하고 → 카드를 누르는 것이다.
    /// 이 검증기는 <c>flow.StartGame()</c> 을 직접 부르므로 그 중간이 통째로 빠진다.
    /// 그러면 <see cref="PlayerCharacterHost"/> 가 <c>Awake</c> 에 걸어 둔 두 가지가 그대로
    /// 남는다 — <b>비주얼 전부 끄기</b>와 <b>입력 차단</b>(<c>SetExternalInputBlocked(true)</c>).
    /// 뒤엣것이 <c>IsGameplayInputAllowed()</c> 를 false 로 만들어 <b>이동도 공격도 통째로
    /// 무시</b>되므로, 이 한 줄이 없으면 이하의 런타임 검사가 전부 무의미하다
    /// (2026-08-06 — 그래서 포탈까지 걷기가 제자리에서 실패했다).</para>
    ///
    /// <para><b>기사(Warrior)를 고르는 이유</b>는 이 씬의 <c>initialCharacter</c> 가 그것이고
    /// 남은 씬 고유 검사(V18-c 그을림 VFX)가 다크나이트의 것이기 때문이다.</para>
    ///
    /// <para><see cref="CharacterSelectionScreen.Show"/> 를 거치지 않고 바로 고른다 —
    /// <c>Hide()</c> 의 <c>ReleasePause()</c> 는 <c>ownsPause</c> 가드가 있어 열지 않은 pause 를
    /// 풀지 않으므로 <c>timeScale</c> 이 흔들리지 않는다.</para>
    /// </summary>
    static void SelectPlayerCharacter()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();

        // 선택이 필요 없는 씬 구성(호스트가 없거나 이미 골라져 있음)이면 할 일이 없다.
        if (host == null || !host.IsSelectionPending)
            return;

        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        bool selected =
            screen != null &&
            screen.TrySelect(PlayerCharacterId.Warrior);

        Check(
            "V6-0 캐릭터를 고른다 (안 고르면 입력이 잠긴 채라 이하가 전부 무의미)",
            selected && !host.IsSelectionPending,
            screen != null
                ? $"선택={selected} 남은대기={host.IsSelectionPending} " +
                  $"입력차단={playerController.IsExternalInputBlocked}"
                : "CharacterSelectionScreen 을 찾지 못함");
    }

    /// <summary>
    /// 그 구역의 적이 <b>배치돼 있고 초기화까지 끝났는가.</b>
    ///
    /// <para><see cref="PlacedEnemyManager.AliveCount"/> 가 0 이면 초기화가 안 돈 것이다 —
    /// 스테이지 루트는 <see cref="GameFlowController.StageStarted"/> 가 <b>발행되는 도중</b>에
    /// 켜지므로, 매니저가 그때 건 구독으로는 그 호출을 받지 못한다(멀티캐스트 델리게이트는
    /// 호출 시작 시점의 목록을 순회한다). 매니저가 <c>OnEnable</c> 에서 스스로 시작하지
    /// 않으면 2·3 구역의 적은 대상을 모른 채 서 있고 클리어 판정도 돌지 않는다.</para>
    /// </summary>
    static void CheckEnemiesReady(int stage, string label)
    {
        PlacedEnemyManager manager = FindStageManager(stage);
        int expected = BattleStageLayouts.Get(stage).EnemyCount;

        Check(
            $"{label} 스테이지 {stage} 의 적이 배치·초기화돼 있다",
            manager != null &&
            manager.PlacedCount == expected &&
            manager.AliveCount == expected,
            manager != null
                ? $"살아 있는 적={manager.AliveCount}, 배치={manager.PlacedCount}, " +
                  $"기대={expected}"
                : $"Stage_{stage:00} 의 PlacedEnemies 를 찾지 못함");

        if (manager == null)
            return;

        // 초기화가 됐어도 <b>에이전트가 NavMesh 에 올라가지 못하면 적은 못 움직인다.</b>
        // V5 는 배치 지점 좌표만 봤을 뿐 실제 에이전트는 보지 않았다.
        int offMesh = 0;
        string firstOff = null;
        foreach (NavMeshAgent agent in
                 manager.GetComponentsInChildren<NavMeshAgent>(includeInactive: true))
        {
            if (agent.isOnNavMesh)
                continue;

            offMesh++;
            firstOff ??=
                $"{agent.transform.parent?.name}/{agent.name} @ " +
                $"{agent.transform.position} (활성={agent.gameObject.activeInHierarchy}, " +
                $"enabled={agent.enabled})";
        }

        Check(
            $"{label}-nav 스테이지 {stage} 의 적이 전부 NavMesh 위에 있다",
            offMesh == 0,
            $"벗어난 적 {offMesh}/{expected}" +
            (firstOff != null ? $" — 첫 실패: {firstOff}" : ""));

        // 배치 좌표(설계값)와 실제 NavMesh 면 사이의 거리. NavMeshAgent.Warp 는 이
        // 어긋남에 예민해서, 작아 보여도 실패하면 적이 그 자리에서 경고를 낸다.
        float worstGap = 0f;
        string worstAt = null;
        foreach (Transform enemy in
                 EnumerateEnemyTransforms(manager))
        {
            if (!NavMesh.SamplePosition(
                    enemy.position, out NavMeshHit hit, 2f, NavMesh.AllAreas))
            {
                continue;
            }

            float gap = Vector3.Distance(enemy.position, hit.position);
            if (gap <= worstGap)
                continue;

            worstGap = gap;
            worstAt =
                $"{enemy.parent?.name}/{enemy.name} 배치 y={enemy.position.y:0.000} " +
                $"→ NavMesh y={hit.position.y:0.000}";
        }

        // NavMesh 면은 걷는 표면보다 0.13~0.15m 위에 구워진다(voxel 해상도). 이 정도는
        // NavMeshEnemyMover.Warp 의 스냅이 흡수하므로 정상이다. 여기서 보는 것은 그
        // 스냅 반경(1m)을 넘어 <b>배치가 아예 엉뚱한 곳</b>에 있지는 않은가이다.
        Check(
            $"{label}-gap 배치 좌표가 NavMesh 면에서 스냅 가능한 거리에 있다",
            worstGap < 1f,
            $"최대 어긋남 {worstGap:0.000}m (스냅 반경 1.000m)" +
            (worstAt != null ? $" — {worstAt}" : ""));
    }

    static IEnumerable<Transform> EnumerateEnemyTransforms(
        PlacedEnemyManager manager)
    {
        foreach (EnemyController enemy in
                 manager.GetComponentsInChildren<EnemyController>(includeInactive: true))
        {
            yield return enemy.transform;
        }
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
    /// 그리고 이 검사가 <b>엄폐물이 만든 문이 실제로 뚫려 있는지를 자동으로 포함</b>한다 —
    /// 스테이지 2 의 초소 회랑과 3 의 서쪽 뜰은 문 하나로만 이어지므로, 담을 잘못 늘려
    /// 그 문이 막히면 여기서 바로 드러난다.</para>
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
                // 구역마다 쓰는 자리 수가 다르다(편성이 다르므로). 공유 패턴의 길이로
                // 돌면 아무도 서지 않는 자리를 "마커가 없다"로 세어 실패한다.
                int slots = layout.Zones[zone].Squad.Length;
                for (int slot = 0; slot < slots; slot++)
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
            "V5-b 시작점에서 모든 배치 지점까지 경로가 끊기지 않는다 (문턱 너머 포함)",
            unreachable == 0,
            $"닿지 않는 지점 {unreachable}/{total}개" +
            (firstFailure != null ? $" — 첫 실패: {firstFailure}" : ""));
    }

    /// <summary>
    /// 성문 문턱 <b>바로 남쪽</b>에 플레이어를 세운다. 뒤이은 포탈까지 걷기가 이 좁은 문을
    /// 지나게 만들려는 것이다.
    ///
    /// <para><b>옛 경사로 오르기(V4)를 대신한다.</b> 지형이 평면이 되면서 "걸어서 오를 수
    /// 있는가"라는 질문이 사라졌고, 그 자리에 남은 질문은 <b>"엄폐물이 만든 좁은 문을 걸어서
    /// 지날 수 있는가"</b> 다 — 문턱이 지금 이 맵에서 동선을 강제하는 유일한 구조물이고,
    /// 좌우 담의 폭을 잘못 잡으면 사람이 낀다. 따로 검사를 두지 않고 V16(포탈 밟기)이
    /// 그것을 겸하게 한 것은, 문을 못 지나면 포탈에 닿지 못해 <b>같은 실패로 나타나기</b>
    /// 때문이다.</para>
    ///
    /// <para>좌표는 <b>문턱 오브젝트에서 유도한다</b> — 레이아웃 숫자를 고쳐 다시 생성해도
    /// 이 검사가 따라오게 하려는 것이고, 옛 경사로 검사가 경사로 오브젝트에서 유도하던 것과
    /// 같은 이유다.</para>
    /// </summary>
    static void SetUpGateThresholdApproach()
    {
        if (playerController == null || playerBody == null)
            return;

        areas.ActivateStage(1);

        Transform west = FindInStage(1, "Covers/Cover_GateThresholdWest");
        Transform east = FindInStage(1, "Covers/Cover_GateThresholdEast");
        if (west == null || east == null)
        {
            // 문턱이 없으면 그냥 시작점에서 걷는다. 여기서 검사를 실패시키지 않는 이유는
            // 이 함수가 <b>자리를 잡아 주는 일</b>만 하기 때문이다 — 지형이 실제로 통하는지는
            // V16 이 판정한다.
            MovePlayerToStageOneStart();
            return;
        }

        // 두 담의 <b>마주 보는 안쪽 면</b> 사이가 열린 문이다.
        float westInner = west.position.x + west.localScale.x * 0.5f;
        float eastInner = east.position.x - east.localScale.x * 0.5f;
        float gateCenterX = (westInner + eastInner) * 0.5f;
        float thresholdZ = (west.position.z + east.position.z) * 0.5f;

        Vector3 groundPoint = new(
            gateCenterX, 0f, thresholdZ - ThresholdApproachDistance);

        playerBody.enabled = false;
        playerTransform.SetPositionAndRotation(
            PlayerGroundPlacement.RootPositionFor(playerBody, groundPoint),
            Quaternion.identity);
        playerBody.enabled = true;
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
            Check("V16 포탈 밟기", false, "목표 오브젝트를 찾지 못함");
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

        ResolveLootPickupIfOpen();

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

    // ---- E 스킬 이펙트 ------------------------------------------------------

    /// <summary>
    /// 가장 가까운 적을 향해 서서 E 스킬을 쓴다. <b>적을 화면에 넣는 이유</b>는 이 단계의
    /// 산출물이 스크린샷이기 때문이다 — 이펙트가 허공이 아니라 교전 장면 안에서 어떻게
    /// 보이는지가 확인할 대상이다.
    /// </summary>
    static void BeginSkillCast()
    {
        playerController.SetEditorMovementOverride(Vector2.zero);
        playerController.SetEditorRunningOverride(false);
        playerController.SetEditorAimDirectionOverride(FacingNearestEnemy());
        playerController.RequestEditorAttack(SkillAttackIndex);

        skillCastStartedAt = Time.unscaledTime;
        skillImpactCaptured = false;
        EnterStage(Stage.SkillCast);
    }

    /// <summary>
    /// 임팩트가 지난 뒤 한 장 찍는다. <b>프레임 수가 아니라 시간으로 재는 이유</b>는
    /// 임팩트 시점이 <c>impactFrame / skillFrameRate</c> 라는 <b>초 단위</b> 값이고,
    /// 에디터의 한 프레임 밟기가 실제 60fps 와 같은 간격이라는 보장이 없기 때문이다.
    /// </summary>
    static void UpdateSkillCast()
    {
        // E 스킬이 적을 잡으면 그 자리에 전리품이 떨어지고, 플레이어가 그 위에 서 있으면
        // 바로 밟힌다. 그대로 두면 timeScale 이 0 이 되어 아래 시간이 멈춘다.
        ResolveLootPickupIfOpen();

        float elapsed = Time.unscaledTime - skillCastStartedAt;

        if (!skillImpactCaptured && elapsed >= SkillImpactCaptureSeconds)
        {
            skillImpactCaptured = true;
            CaptureView("Logs/BattleStage_ESkill_Impact.png");
        }

        if (elapsed < SkillCaptureSeconds)
            return;

        CaptureView("Logs/BattleStage_ESkill.png");

        RunEffectChecks();
        BeginPrimaryCast();
    }

    /// <summary>
    /// 기본 공격(참격). <see cref="DarkKnightDarkSlashVfx"/> 는 지면 레이캐스트를 쓰지
    /// 않고 공격 인덱스만 보므로 <b>이 씬에서도 원래 나와야 한다</b> — 여기서는 그 사실을
    /// 그림으로 확인한다.
    /// </summary>
    static void BeginPrimaryCast()
    {
        playerController.SetEditorAimDirectionOverride(FacingNearestEnemy());
        playerController.RequestEditorAttack(PrimaryAttackIndex);

        primaryCastStartedAt = Time.unscaledTime;
        primaryCaptured = false;
        EnterStage(Stage.PrimaryCast);
    }

    static void UpdatePrimaryCast()
    {
        ResolveLootPickupIfOpen();

        float elapsed = Time.unscaledTime - primaryCastStartedAt;

        if (!primaryCaptured && elapsed >= PrimaryCaptureSeconds)
        {
            primaryCaptured = true;
            CaptureView("Logs/BattleStage_PrimaryAttack.png");
        }

        if (!primaryCaptured)
            return;

        // 휘두르기가 끝나야 이동 override 가 먹는다. 안 기다리면 다음 이동 단계가 공격
        // 모션에 묶여 제자리걸음으로 실패한다 — 옛 경사로 오르기 단계가 실제로 발 높이
        // 0.08m 로 FAIL 했었다.
        if (playerController.IsAttacking && elapsed < PrimaryMaxWaitSeconds)
            return;

        StopWalking();
        EnterStage(Stage.GateChecks);
    }

    /// <summary>
    /// 전리품을 밟아 증강 선택이 열렸으면 고르고 나온다.
    ///
    /// <para><b>안 하면 검사가 통째로 멈춘다.</b> 증강 선택 동안 <c>timeScale</c> 이
    /// 0 이라(§4-4) <c>Time.time</c> 도 <c>deltaTime</c> 도 흐르지 않아, 시간으로 재는
    /// 단계가 영영 끝나지 않는다. 실제로 E 스킬이 적을 잡고 그 자리에 떨어진 전리품을
    /// 플레이어가 밟아 이 상태에 빠졌다(2026-07-29 — 콘솔에 <c>Assertion failed: dt > 0</c>).</para>
    /// </summary>
    static void ResolveLootPickupIfOpen()
    {
        if (flow.State != GameState.AugmentPick ||
            flow.PendingAugmentReason !=
            GameFlowController.AugmentPickReason.LootPickup)
        {
            return;
        }

        lootPickedUpWhileWalking++;
        flow.ConfirmAugment();
    }

    /// <summary>
    /// 가장 가까운 적을 향하는 평면 방향. 없으면 지금 보는 쪽을 유지한다.
    /// </summary>
    static Vector3 FacingNearestEnemy()
    {
        Transform nearest = FindNearestEnemy(FindStageManager(1));
        if (nearest == null)
            return playerTransform.forward;

        Vector3 toEnemy = nearest.position - playerTransform.position;
        toEnemy.y = 0f;
        return toEnemy.sqrMagnitude > 0.0001f
            ? toEnemy.normalized
            : playerTransform.forward;
    }

    /// <summary>
    /// 이펙트가 <b>나올 수 있는 상태인가</b>를 본다. 그림 자체가 맞는지는 스크린샷으로
    /// 사람이 판단할 몫이고, 여기서는 <b>안 나오게 만드는 조건</b>이 없는지만 확인한다 —
    /// 실제로 이 둘이 각각 이펙트를 통째로 지웠던 원인이다(2026-07-28).
    /// </summary>
    static void RunEffectChecks()
    {
        Check(
            "V18-b 전투 판정 디버그 선이 꺼져 있다",
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes,
            $"ShowAllCombatHitboxes={CombatHitboxDebugSettings.ShowAllCombatHitboxes} " +
            "(켜져 있으면 빨간 판정선이 이펙트를 덮는다)");

        DarkKnightGroundScorchVfx scorch =
            playerController.GetComponentInChildren<DarkKnightGroundScorchVfx>(true);
        if (scorch == null)
        {
            Check("V18-c 그을림 VFX 가 붙어 있다", false, "컴포넌트를 찾지 못함");
            return;
        }

        // 지면은 Ground(6) 이지만 엄폐물·경계는 아직 Default(0) 다. 마스크에
        // Ground(6) 만 있으면 그 위에서 레이캐스트가 실패해 그을림이 안 나온다.
        int mask = scorch.GroundLayerMask;
        Check(
            "V18-c 그을림 VFX 가 이 씬의 지면 레이어를 본다",
            (mask & (1 << 0)) != 0,
            $"groundLayers={mask} — Default(0) 포함={(mask & 1) != 0}, " +
            $"Ground(6) 포함={(mask & (1 << 6)) != 0}");
    }

    static Transform FindNearestEnemy(PlacedEnemyManager manager)
    {
        if (manager == null)
            return null;

        Transform nearest = null;
        float bestDistance = float.MaxValue;
        foreach (EnemyController enemy in
                 manager.GetComponentsInChildren<EnemyController>())
        {
            float distance = Vector3.SqrMagnitude(
                enemy.transform.position - playerTransform.position);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            nearest = enemy.transform;
        }

        return nearest;
    }

    // ---- 전멸 → 출구 열림 ---------------------------------------------------

    /// <summary>
    /// <b>이 씬의 새 클리어 규칙을 확인한다</b>(§4-3 — "배치된 적 전멸 = 클리어").
    /// 전멸 전에는 출구가 잠겨 있어야 하고, 전부 잡으면 열려야 하며, 전리품을 든 적이
    /// 죽은 자리에는 전리품이 떨어져 있어야 한다(§5-2).
    ///
    /// <para>죽이는 것은 즉사 데미지로 대신한다 — 여기서 보려는 것은 전투 밸런스가 아니라
    /// <b>전멸 판정이 출구로 이어지는가</b>이기 때문이다.</para>
    ///
    /// <para><b>뒤이은 검사들을 위해서도 필요하다.</b> 이 단계가 적을 전부 치우므로
    /// 문턱을 지나 포탈까지 걷기가 전투에 방해받지 않는다 — 안 그러면 9마리에게
    /// 둘러싸여 걷지도 못하고, 맞아 죽으면 흐름이 GameOver 로 새어 검사 전체가
    /// 무의미해진다.</para>
    /// </summary>
    static void RunGateChecks()
    {
        PlacedEnemyManager manager = FindStageManager(1);
        TempStageTrigger gate = FindStageGate(1);

        if (manager == null || gate == null)
        {
            Check(
                "V15 전멸 → 출구 열림",
                false,
                $"manager={manager != null} gate={gate != null}");
            Finish();
            return;
        }

        Check(
            "V15-a 전멸 전에는 출구가 잠겨 있다",
            gate.Locked,
            $"잠김={gate.Locked} 남은 적={manager.AliveCount}/{manager.PlacedCount}");

        int killed = KillAllEnemies(manager);

        Check(
            "V15-b 적을 전부 잡으면 출구가 열린다",
            !gate.Locked && manager.AliveCount == 0,
            $"잡은 수={killed} 남은 적={manager.AliveCount} 잠김={gate.Locked}");

        // <b>이 검사 안에서 떨어진 수가 아니라 총합을 본다.</b> 앞 단계의 E 스킬이 이미
        // 적을 잡아 그 몫이 먼저 떨어져 있으므로, 차분을 재면 그만큼 모자라게 나온다.
        // §5-2 가 요구하는 것도 "한 판의 획득 수가 항상 같다"이지 "언제 떨어졌나"가 아니다.
        int dropped = CountFieldLoot();
        Check(
            "V15-c 배정한 수만큼 전리품이 떨어진다 (§5-2)",
            dropped == ExpectedLootDropCount(1),
            $"떨어진 수={dropped} / 기대={ExpectedLootDropCount(1)} " +
            $"(전멸로 잡은 수={killed})");
    }

    /// <summary>
    /// 배치된 적을 전부 즉사시킨다. 사망 <b>순간</b>에 전멸 판정과 전리품 드롭이 일어나므로
    /// (사망 연출이 끝나기를 기다리지 않는다) 같은 프레임에 결과를 볼 수 있다.
    /// </summary>
    static int KillAllEnemies(PlacedEnemyManager manager)
    {
        EnemyController[] enemies =
            manager.GetComponentsInChildren<EnemyController>(includeInactive: true);

        int killed = 0;
        foreach (EnemyController enemy in enemies)
        {
            if (enemy.Health == null || enemy.Health.IsDead)
                continue;

            enemy.Health.TakeDamage(
                float.MaxValue,
                new DamageInfo(enemy.gameObject, enemy.transform.position));
            killed++;
        }

        return killed;
    }

    /// <summary>
    /// 지금까지 필드에 떨어진 전리품 수. 적이 떨군 것은 씬 루트에 생기므로 씬 전체에서
    /// 센다.
    ///
    /// <para><b>이미 주운 것도 센다.</b> 밟아도 오브젝트는 남고 겉모습만 꺼지므로
    /// (<see cref="TempStageTrigger"/> 는 스테이지가 다시 시작될 때 정리된다) 여기서
    /// <c>Consumed</c> 를 빼면 "떨어졌는가"가 아니라 "아직 안 주웠는가"를 세게 된다.
    /// 실제로 E 스킬이 적 하나를 먼저 잡고 그 전리품을 플레이어가 밟는 바람에 드롭 수가
    /// 3 이 아니라 2 로 보였다(2026-07-29).</para>
    /// </summary>
    static int CountFieldLoot()
    {
        int count = 0;
        foreach (TempStageTrigger trigger in
                 Object.FindObjectsByType<TempStageTrigger>(
                     FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (trigger.Kind == TempStageTrigger.TriggerKind.Loot)
                count++;
        }

        return count;
    }

    static int ExpectedLootDropCount(int stage) =>
        BattleStageLayouts.Get(stage).LootDropCount;

    static void OnPortalReached()
    {
        flow.ConfirmAugment();
        Check(
            "V16-b 포탈을 밟으면 스테이지 2 구역으로 옮겨진다",
            flow.CurrentStage == 2 && areas.ActiveStage == 2,
            $"stage={flow.CurrentStage} 구역={areas.ActiveStage} " +
            $"(가는 길에 주운 전리품 {lootPickedUpWhileWalking}개)");

        // 흐름을 직접 호출한 V7-b 와 달리 <b>실제 트리거 경로</b>(포탈을 밟아 넘어간 것)
        // 로도 적이 준비되는지 본다. 초기화 누락 자체는 V7-b 가 더 예민하게 잡는다 —
        // 이 검사는 매니저의 OnEnable 초기화를 뺀 코드로도 통과했다(2026-07-28 A/B 확인).
        PlacedEnemyManager manager = FindStageManager(2);
        Check(
            "V17 실제로 걸어서 넘어간 구역의 적도 초기화된다",
            manager != null &&
            manager.PlacedCount > 0 &&
            manager.AliveCount == manager.PlacedCount,
            manager != null
                ? $"살아 있는 적={manager.AliveCount}/{manager.PlacedCount}"
                : "Stage_02 의 PlacedEnemies 를 찾지 못함");

        Finish();
    }

    static void MovePlayerToStageOneStart()
    {
        Transform start = FindPlayerStart(1);
        if (start == null || playerBody == null)
            return;

        playerBody.enabled = false;
        playerTransform.SetPositionAndRotation(
            PlayerGroundPlacement.RootPositionFor(playerBody, start.position),
            start.rotation);
        playerBody.enabled = true;
    }

    /// <summary>
    /// 캡슐 바닥이 지면 위에 있는가. <b>이 씬은 지면이 전부 y=0 인 평면</b>이므로 기준이
    /// 하나다.
    ///
    /// <para><b>왜 이 검사가 필요한가</b> — 배치 좌표가 캡슐 절반만큼 어긋나 있어도
    /// 기존 검사는 전부 통과했다. V11 은 "시작점과의 거리 0m"를 보는데 <b>어긋난 채로도
    /// 0m 이고</b>, 걷기 검사는 <see cref="CharacterController"/> 가 첫 <c>Move()</c> 에서
    /// 겹침을 밀어내 정상으로 되돌린 뒤에 재기 때문이다. 즉 <b>정지한 시작 순간만</b>
    /// 틀렸고, 그것을 보는 눈이 하나도 없었다.</para>
    /// </summary>
    static void CheckFootOnGround(string label)
    {
        if (playerBody == null)
        {
            Check(label, false, "CharacterController 를 찾지 못함");
            return;
        }

        float bottom = PlayerGroundPlacement.CapsuleBottomY(playerBody);

        // 아래로는 거의 허용하지 않고(파묻힘이 바로 이 검사의 대상이다) 위로는 한 뼘까지
        // 둔다 — 중력이 흡수하는 범위이고, 여기서 걸리면 그게 오히려 오탐이다.
        const float sink = -0.02f;
        const float float_ = 0.20f;

        Check(
            label,
            bottom >= sink && bottom <= float_,
            $"캡슐 바닥 y={bottom:0.000}m (허용 {sink:0.00} ~ {float_:0.00}m), " +
            $"루트 y={playerTransform.position.y:0.000}m");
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

    /// <summary>
    /// 그 구역의 적 매니저. 꺼져 있는 구역도 찾아야 하므로
    /// <see cref="FindStageRoot"/> 를 거친다.
    /// </summary>
    static PlacedEnemyManager FindStageManager(int stage)
    {
        Transform root = FindInStage(stage, "PlacedEnemies");
        return root != null ? root.GetComponent<PlacedEnemyManager>() : null;
    }

    static TempStageTrigger FindStageGate(int stage)
    {
        Transform portal = FindInStage(stage, "Interactions/StagePortal");
        return portal != null ? portal.GetComponent<TempStageTrigger>() : null;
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
