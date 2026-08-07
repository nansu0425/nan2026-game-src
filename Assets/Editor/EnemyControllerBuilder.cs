using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 적의 AnimatorController 를 만든다. 유형(근접·사격·돌진)이 다른 것은 <b>공격 클립
/// 하나</b>와 돌진 레이어의 유무뿐이고 로코모션·피격·사망 구조는 같으므로, 그 차이만
/// 필드로 받고 나머지는 여기서 한 번만 정의한다.
///
/// <para><b>스켈레톤 전용이 아니다</b> — 돌진형(BookHeadMonster)이 같은 구조를 쓰면서
/// 이름에서 <c>Skeleton</c> 을 뗐다(2026-07-29). 클립 검색 루트만 유형별로 다르다.</para>
///
/// <para><b>클립 이름을 런타임이 해석하지 않는다.</b> 여기서 넣은 목록을 그대로
/// <see cref="EnemyAnimationClipManifest"/> 에 적어 Visual 프리팹에 붙이므로
/// (<see cref="ConfigureVisual"/>), 전이 조건의 변형 인덱스와 런타임의 클립 길이
/// 캐시가 <b>같은 배열에서 나온다</b>. 예전에는 런타임이 클립 이름 끝글자로 인덱스를
/// 역산했고, 다른 팩 클립을 섞는 순간 조용히 어긋났다.</para>
///
/// <para>파라미터 계약은 <see cref="EnemyAnimator"/> 와 짝이다:
/// <c>Speed</c> · <c>AttackSpeed</c> · <c>Attack</c> · <c>Damage</c> ·
/// <c>DamageVariant</c> · <c>Dead</c> · <c>DeathVariant</c>.</para>
/// </summary>
public sealed class EnemyControllerBuilder
{
    const string DefaultSpawnSourcePath =
        "Assets/Characters/SkeletonKnight/Animations/Default/X Bot@Freehang Climb.fbx";
    const string DefaultSpawnClipPath =
        "Assets/Characters/SkeletonKnight/Animations/Default/Freehang Climb.anim";
    /// <summary>
    /// 클립을 찾는 폴더. <b>Human 팩이 반드시 들어간다</b> — 사격 클립뿐 아니라
    /// 피격·사망 변형도 그 팩에서 온다(2026-07-29). 기사 셋업은 이 루트가 빠져 있어
    /// Human 클립을 못 찾던 시절이 있었다.
    /// </summary>
    public static readonly string[] DefaultClipSearchRoots =
    {
        "Assets/Characters/SkeletonKnight",
        "Assets/Kevin Iglesias",
    };

    /// <summary>
    /// 피격 변형. 스켈레톤 팩의 한 종만으로는 같은 반응이 반복돼 금방 눈에 띄므로
    /// Human 팩을 섞는다 — 둘 다 Humanoid 라 리타게팅으로 그대로 얹힌다.
    /// </summary>
    public static readonly string[] DefaultDamageClipNames =
    {
        "Skeleton@Damage01",
        "HumanM@Damage02",
    };

    /// <summary>
    /// 사망 변형. 스켈레톤 팩 3종(FBX 하나에 든 서브클립)에 Human 팩 2종을 더한다.
    /// <b>이름 규칙이 없다</b> — 인덱스는 이 배열의 순서이지 클립 이름이 아니다.
    /// </summary>
    public static readonly string[] DefaultDeathClipNames =
    {
        "Skeleton@Death01_A",
        "Skeleton@Death01_B",
        "Skeleton@Death01_C",
        "HumanM@Death02",
        "HumanM@Death03",
    };

    /// <summary>
    /// 걷기 클립의 최대 재생 배율. <c>EnemyDefinition.moveSpeed</c> 3.5 를 유지하기로
    /// 했으므로(2026-07-27 팀 결정) 필요한 배율은 2.3~2.9 지만, 그대로 두면 만화처럼
    /// 종종거린다. 1.8 에서 자르고 <b>나머지 차이는 발 미끄럼으로 수용</b>한다 —
    /// 쿼터뷰 카메라 거리에서는 생각보다 덜 보인다.
    /// </summary>
    const float MaxWalkPlaybackRate = 1.8f;

    /// <summary>제자리걸음 클립이라 apparentSpeed 를 못 믿을 때 쓰는 사람 걷기 속도.</summary>
    const float FallbackWalkSpeed = 1.3f;

    public string ControllerPath;
    public string LogTag = "SkeletonEnemy";
    public string[] ClipSearchRoots = DefaultClipSearchRoots;

    public string IdleClipName = "Skeleton@Idle01";

    /// <summary>
    /// ⚠ 팩의 걷기 클립 이름에는 <b>공백과 하이픈</b>이 있다. "Skeleton@Walk01" 로
    /// 찾으면 조용히 null 이 되어 블렌드트리의 걷기 슬롯이 비고, 어느 속도에서도
    /// Idle 만 재생된다 — 실제로 그 증상으로 원인을 찾았다.
    /// </summary>
    public string WalkClipName = "Skeleton@Walk01 - Forward";

    /// <summary>
    /// 달리기 클립. <b>돌진형에만 필요하다</b> — 돌진 속도(12m/s)가 <c>Speed</c> 로
    /// 들어오는데 블렌드 트리의 마지막 임계값이 걷기×1.8(≈2.3m/s)이면, 초속 12m 로
    /// 날아가는 적이 <b>빠른 걸음</b>을 걷는다. 비우면 걷기까지만 만든다.
    /// </summary>
    public string RunClipName;

    /// <summary>달리기 클립의 재생 배율. 클립 원속도보다 빠르게 돌려 보폭을 맞춘다.</summary>
    public float RunPlaybackRate = 1.6f;

    /// <summary>
    /// 달리기가 <b>완전히</b> 나오는 속도(m/s). 돌진 속도를 그대로 넣는다 — 그래야
    /// 돌진 중에 정확히 달리기가 된다.
    /// </summary>
    public float RunThresholdSpeed = 12f;

    /// <summary>유형이 갈리는 유일한 클립.</summary>
    public string AttackClipName;

    public string SpawnClipPath = DefaultSpawnClipPath;

    public string[] DamageClipNames = DefaultDamageClipNames;
    public string[] DeathClipNames = DefaultDeathClipNames;

    /// <summary>
    /// 돌진 예비 동작 클립. <b>비우면 돌진 관련 파라미터·상태·레이어가 통째로
    /// 생기지 않는다</b> — 추격형·사격형 컨트롤러에 쓰지 않는 구조가 남지 않게.
    /// </summary>
    public string ChargeWindupClipName;

    /// <summary>
    /// 돌진 중 <b>상체에만</b> 얹는 레이어들. 하체(달리기)는 Base Layer 의 로코모션
    /// 블렌드가 그대로 그린다 — 돌진 속도가 <c>Speed</c> 로 들어오므로 별도 상태가
    /// 필요 없다.
    ///
    /// <para>양팔을 각각 다른 레이어로 두는 것은 <b>미러 클립</b>을 쓰기 위해서다.
    /// 한 팔짜리 클립 하나로 양팔을 만들면 신규 에셋이 0 이다.</para>
    /// </summary>
    public ChargeUpperLayerSetting[] ChargeUpperLayers =
        Array.Empty<ChargeUpperLayerSetting>();

    /// <summary>상체 레이어 하나의 설정.</summary>
    public struct ChargeUpperLayerSetting
    {
        public string Name;
        public string MaskPath;
        public string ClipName;

        /// <summary>
        /// 재생 시작 위상(0~1). 양팔이 정확히 같은 위상으로 움직이면 로봇처럼
        /// 보이므로 한쪽을 어긋나게 한다.
        /// </summary>
        public float CycleOffset;

        /// <summary>
        /// 재생 배율. <b>1 이면 한 번 휘젓다가 돌진이 끝난다</b> — 클립(1.33초)이
        /// 돌진(0.75초)보다 길기 때문이다. 배율을 올려야 짧은 돌진 동안 팔이 여러 번
        /// 오간다. 0 이하면 1 로 본다.
        /// </summary>
        public float PlaybackRate;
    }

    AnimatorController controller;

    bool HasCharge => !string.IsNullOrEmpty(ChargeWindupClipName);

    /// <summary>
    /// 컨트롤러의 <b>내용만 갈아끼운다 — 에셋 파일과 GUID 는 유지한다.</b>
    ///
    /// <para>처음에는 <c>DeleteAsset</c> 후 재생성했는데, 그러면 재실행마다 GUID 가
    /// 바뀐다. 디스크는 같은 실행에서 Visual 프리팹도 다시 저장하므로 일관되지만,
    /// <b>에디터 메모리에는 옛 GUID 를 문 참조가 남아</b> 실행 중인 인스턴스가
    /// 컨트롤러를 잃고 전원 T포즈가 된다(재시작 전까지). GUID 를 보존하면 이 문제
    /// 자체가 없다.</para>
    ///
    /// <para>고아 하위 에셋(옛 상태·블렌드트리)은 재구축 전에 직접 걷어낸다 —
    /// 안 걷어내면 재실행마다 파일 안에 쓰레기가 쌓인다.</para>
    /// </summary>
    public AnimatorController Build()
    {
        ValidateSettings();
        if (SpawnClipPath == DefaultSpawnClipPath)
            EnsureInPlaceSpawnClip();
        EnemySetupShared.EnsureParentFolder(ControllerPath);

        controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);

        if (controller == null)
        {
            controller =
                AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }
        else
        {
            // 하위 에셋(상태 머신·상태·전이·블렌드트리)을 전부 걷어내고 빈 껍데기로
            // 되돌린다. 컨트롤러 본체는 남으므로 GUID 가 유지된다.
            foreach (UnityEngine.Object sub in
                     AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
            {
                if (sub != controller && sub != null)
                {
                    UnityEngine.Object.DestroyImmediate(
                        sub, allowDestroyingAssets: true);
                }
            }

            controller.parameters = Array.Empty<AnimatorControllerParameter>();
            controller.layers = Array.Empty<AnimatorControllerLayer>();
            controller.AddLayer("Base Layer");
        }

        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter(
            "AttackSpeed", AnimatorControllerParameterType.Float);
        controller.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
        controller.AddParameter("Damage", AnimatorControllerParameterType.Trigger);
        controller.AddParameter(
            "DamageVariant", AnimatorControllerParameterType.Int);
        controller.AddParameter("Dead", AnimatorControllerParameterType.Bool);
        controller.AddParameter("SpawnSpeed", AnimatorControllerParameterType.Float);
        controller.AddParameter(
            "DeathVariant", AnimatorControllerParameterType.Int);

        if (HasCharge)
        {
            controller.AddParameter(
                "ChargeWindup", AnimatorControllerParameterType.Trigger);
            controller.AddParameter(
                "Charging", AnimatorControllerParameterType.Bool);
            controller.AddParameter(
                "ChargeWindupSpeed", AnimatorControllerParameterType.Float);
        }

        // 레이어 0 을 이름으로 잡지 않고 인덱스로 잡는다 — 새로 만든 컨트롤러의
        // 기본 레이어 이름은 Unity 가 정하고, 재빌드 경로에서만 우리가 붙인다.
        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState locomotion = CreateLocomotionState(machine);
        machine.defaultState = locomotion;

        AnimatorState attack = CreateAttackState(machine, locomotion);
        CreateSpawnState(machine);

        // ★ 사망을 피격보다 먼저 만든다. 둘 다 AnyState 전이라 등록 순서가 곧
        // 우선순위이고, 같은 프레임에 피격 트리거와 사망이 겹치면 <b>사망이 이겨야</b>
        // 한다. 전이 조건(Dead == false)만으로도 막히지만, 순서까지 맞춰 두면 조건
        // 하나를 실수로 지워도 시체가 피격 모션으로 일어서지 않는다.
        CreateDeathStates(machine);
        CreateDamageStates(machine, locomotion, attack);

        if (HasCharge)
        {
            CreateChargeWindupState(machine, locomotion);
            CreateChargeUpperLayers();
        }

        EditorUtility.SetDirty(controller);
        return controller;
    }

    void ValidateSettings()
    {
        if (string.IsNullOrEmpty(ControllerPath))
            throw new InvalidOperationException("ControllerPath 가 비었습니다.");
        if (string.IsNullOrEmpty(AttackClipName))
            throw new InvalidOperationException("AttackClipName 이 비었습니다.");
        if (DeathClipNames == null || DeathClipNames.Length == 0)
            throw new InvalidOperationException("DeathClipNames 가 비었습니다.");

        // 상체 레이어만 있고 예비 클립이 없으면 레이어가 통째로 생기지 않는다.
        // 조용히 빠지면 "돌진하는데 팔이 안 움직인다"로만 보인다.
        if (!HasCharge && ChargeUpperLayers.Length > 0)
        {
            throw new InvalidOperationException(
                "ChargeUpperLayers 를 지정했으나 ChargeWindupClipName 이 비었습니다.");
        }

        // 상태 이름을 클립 이름으로 쓰므로 중복은 상태 충돌이 된다. 돌진 예비도
        // Base Layer 의 상태이므로 함께 센다(상체 클립은 별도 레이어라 무관하다).
        string[] all = DeathClipNames
            .Concat(DamageClipNames ?? Array.Empty<string>())
            .Concat(HasCharge
                ? new[] { ChargeWindupClipName }
                : Array.Empty<string>())
            .ToArray();
        string duplicate = all
            .GroupBy(n => n, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicate != null)
        {
            throw new InvalidOperationException(
                $"클립 '{duplicate}' 이 변형 목록에 두 번 들어 있습니다.");
        }
    }

    AnimationClip Clip(string clipName) =>
        EnemySetupShared.FindRequiredClip(clipName, ClipSearchRoots);

    void CreateSpawnState(AnimatorStateMachine machine)
    {
        AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
            SpawnClipPath);
        if (clip == null)
            throw new InvalidOperationException($"Spawn clip not found: {SpawnClipPath}");
        AnimatorState state = machine.AddState("Summon");
        state.motion = clip;
        state.speedParameterActive = true;
        state.speedParameter = "SpawnSpeed";
    }

    static void EnsureInPlaceSpawnClip()
    {
        AnimationClip source = null;
        foreach (UnityEngine.Object asset in
                 AssetDatabase.LoadAllAssetsAtPath(DefaultSpawnSourcePath))
        {
            if (asset is AnimationClip clip &&
                !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            {
                source = clip;
                break;
            }
        }
        if (source == null)
        {
            throw new InvalidOperationException(
                $"Spawn source clip not found: {DefaultSpawnSourcePath}");
        }

        AnimationClip output =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(DefaultSpawnClipPath);
        if (output == null)
        {
            output = UnityEngine.Object.Instantiate(source);
            output.name = "Freehang Climb";
            AssetDatabase.CreateAsset(output, DefaultSpawnClipPath);
        }
        else
        {
            EditorUtility.CopySerialized(source, output);
            output.name = "Freehang Climb";
        }

        foreach (EditorCurveBinding binding in
                 AnimationUtility.GetCurveBindings(output))
        {
            if (binding.propertyName != "RootT.x" &&
                binding.propertyName != "RootT.y" &&
                binding.propertyName != "RootT.z")
            {
                continue;
            }

            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(output, binding);
            float value = sourceCurve != null
                ? sourceCurve.Evaluate(0f)
                : 0f;
            AnimationCurve inPlace = new(
                new Keyframe(0f, value),
                new Keyframe(output.length, value));
            AnimationUtility.SetEditorCurve(output, binding, inPlace);
        }
        EditorUtility.SetDirty(output);
    }

    /// <summary>
    /// Idle 과 Walk 를 <c>Speed</c>(m/s)로 섞는다. 같은 걷기 클립을 배율 1 과
    /// <see cref="MaxWalkPlaybackRate"/> 로 두 번 넣어 가감속이 부드럽게 이어지게
    /// 한다 — 한 클립을 통째로 빠르게 돌리는 것보다 낫다.
    /// </summary>
    AnimatorState CreateLocomotionState(AnimatorStateMachine machine)
    {
        AnimationClip idle = Clip(IdleClipName);
        AnimationClip walk = Clip(WalkClipName);

        float walkSpeed = Mathf.Abs(walk.apparentSpeed);
        if (walkSpeed < 0.05f)
        {
            walkSpeed = FallbackWalkSpeed;
            Debug.LogWarning(
                $"[{LogTag}] 걷기 클립의 apparentSpeed 를 읽지 못해 " +
                $"{walkSpeed} m/s 로 가정합니다. 블렌드 임계값을 확인하세요.");
        }

        AnimatorState state = machine.AddState("Locomotion");
        BlendTree tree = new()
        {
            name = "Locomotion",
            blendType = BlendTreeType.Simple1D,
            blendParameter = "Speed",
            useAutomaticThresholds = false,
        };
        AssetDatabase.AddObjectToAsset(tree, controller);

        List<ChildMotion> children = new()
        {
            new ChildMotion { motion = idle, threshold = 0f, timeScale = 1f },
            new ChildMotion
            {
                motion = walk, threshold = walkSpeed, timeScale = 1f,
            },
            new ChildMotion
            {
                motion = walk,
                threshold = walkSpeed * MaxWalkPlaybackRate,
                timeScale = MaxWalkPlaybackRate,
            },
        };

        if (!string.IsNullOrEmpty(RunClipName))
        {
            // 임계값이 오름차순이 아니면 블렌드 트리가 조용히 뒤엉킨다.
            float runThreshold = Mathf.Max(
                RunThresholdSpeed, walkSpeed * MaxWalkPlaybackRate + 0.01f);

            children.Add(new ChildMotion
            {
                motion = Clip(RunClipName),
                threshold = runThreshold,
                timeScale = RunPlaybackRate,
            });
        }

        tree.children = children.ToArray();

        state.motion = tree;

        Debug.Log(
            $"[{LogTag}] 걷기 원속도 {walkSpeed:0.000} m/s · " +
            $"블렌드 임계값 0 / {walkSpeed:0.00} / " +
            $"{walkSpeed * MaxWalkPlaybackRate:0.00} · " +
            $"moveSpeed 3.5 에서 미끄럼 " +
            $"{Mathf.Max(0f, 3.5f - walkSpeed * MaxWalkPlaybackRate):0.00} m/s");

        return state;
    }

    /// <summary>
    /// 공격 클립은 <c>attackInterval</c> 보다 길 수 있어 <c>AttackSpeed</c> 파라미터로
    /// 압축한다 — <b>데이터가 애니메이션을 지배</b>해야 밸런스를 고쳐도 따라온다.
    /// </summary>
    AnimatorState CreateAttackState(
        AnimatorStateMachine machine, AnimatorState locomotion)
    {
        AnimatorState attack = machine.AddState("Attack");
        attack.motion = Clip(AttackClipName);
        attack.speedParameterActive = true;
        attack.speedParameter = "AttackSpeed";

        AnimatorStateTransition enter = locomotion.AddTransition(attack);
        enter.hasExitTime = false;
        enter.duration = 0.08f;
        enter.AddCondition(AnimatorConditionMode.If, 0f, "Attack");

        AnimatorStateTransition exit = attack.AddTransition(locomotion);
        exit.hasExitTime = true;
        exit.exitTime = 0.85f;
        exit.duration = 0.12f;

        // "이동을 시작하면 공격 중단" 전이는 두지 않는다 — EnemyController 가 공격
        // 커밋(휘두르기가 끝날 때까지 이동 금지)을 보장하므로, 여기에 중단 전이가
        // 있으면 회피가 만든 미세한 속도에도 모션이 잘려 두 규칙이 어긋난다.
        return attack;
    }

    /// <summary>
    /// 죽음 변형. <c>Dead</c> 를 Trigger 가 아니라 <b>Bool</b> 로 둔 이유는 죽은 뒤
    /// 트리거가 다시 밟히지 않게 하기 위함이고, <c>DeathVariant</c> 는 <b>사망
    /// 순간</b>에 뽑는다 — 스폰 시에 뽑으면 풀에서 재사용되는 같은 인스턴스가 늘 같은
    /// 죽음을 보인다.
    /// </summary>
    void CreateDeathStates(AnimatorStateMachine machine)
    {
        for (int index = 0; index < DeathClipNames.Length; index++)
        {
            AnimationClip clip = Clip(DeathClipNames[index]);

            // 상태 이름을 클립 이름 그대로 둔다 — Animator 창에서 어느 변형이
            // 어느 클립인지 바로 보인다. 이름이 규칙을 짊어지지 않으므로(인덱스는
            // 배열 순서다) 자유롭게 붙여도 된다.
            AnimatorState state = machine.AddState(clip.name);
            state.motion = clip;

            AnimatorStateTransition transition =
                machine.AddAnyStateTransition(state);
            transition.hasExitTime = false;
            transition.duration = 0.05f;
            transition.canTransitionToSelf = false;
            transition.AddCondition(AnimatorConditionMode.If, 0f, "Dead");
            transition.AddCondition(
                AnimatorConditionMode.Equals, index, "DeathVariant");
        }
    }

    /// <summary>
    /// 피격 변형. 어느 상태에서든 들어갈 수 있어야 하므로 AnyState 로 받되
    /// <b><c>Dead</c> 가 아닐 때만</b> — 이 조건이 없으면 시체가 맞고 일어선다.
    ///
    /// <para><b>공격 모션을 끊는 판단은 여기서 하지 않는다.</b> 컨트롤러가
    /// 휘두르는 동안에는 트리거 자체를 밟지 않는다(<see cref="EnemyController"/>
    /// 의 <c>OnDamaged</c>) — 공격 커밋을 애니메이터가 아니라 컨트롤러가 소유한다는
    /// 기존 규칙 그대로다.</para>
    ///
    /// <para><c>canTransitionToSelf</c> 를 켠 이유 — 같은 변형이 연달아 뽑혔을 때
    /// 재생 중이면 무시돼 <b>맞아도 반응이 없는</b> 프레임이 생긴다. 연타로 클립이
    /// 덜덜 떠는 것은 컨트롤러의 재생 쿨다운이 막는다.</para>
    /// </summary>
    void CreateDamageStates(
        AnimatorStateMachine machine,
        AnimatorState locomotion,
        AnimatorState attack)
    {
        if (DamageClipNames == null)
            return;

        for (int index = 0; index < DamageClipNames.Length; index++)
        {
            AnimationClip clip = Clip(DamageClipNames[index]);

            AnimatorState state = machine.AddState(clip.name);
            state.motion = clip;

            AnimatorStateTransition enter = machine.AddAnyStateTransition(state);
            enter.hasExitTime = false;
            enter.duration = 0.06f;
            enter.canTransitionToSelf = true;
            enter.AddCondition(AnimatorConditionMode.If, 0f, "Damage");
            enter.AddCondition(
                AnimatorConditionMode.Equals, index, "DamageVariant");
            enter.AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");

            AnimatorStateTransition exit = state.AddTransition(locomotion);
            exit.hasExitTime = true;
            exit.exitTime = 0.85f;
            exit.duration = 0.12f;

            // 피격 중에도 Attack 트리거는 즉시 먹어야 한다. 이 전이가 없으면
            // 트리거가 피격 클립이 끝날 때까지 대기했다가 뒤늦게 재생되는데,
            // 컨트롤러는 이미 트리거 시점 기준으로 타격 시각(impactAt)과 공격
            // 커밋(attackRecoverAt)을 잡아 둔 뒤라 <b>모션보다 데미지가 먼저</b>
            // 들어간다.
            AnimatorStateTransition toAttack = state.AddTransition(attack);
            toAttack.hasExitTime = false;
            toAttack.duration = 0.08f;
            toAttack.AddCondition(AnimatorConditionMode.If, 0f, "Attack");
        }
    }

    // ---- 돌진 -------------------------------------------------------------

    /// <summary>
    /// 예비 동작 상태. 재생 배율을 상수로 박지 않고 <c>ChargeWindupSpeed</c>
    /// 파라미터로 받는 이유는 다른 곳과 같다 — <b>데이터가 애니메이션을 지배</b>한다.
    /// 런타임이 <c>클립 길이 / EnemyDefinition.chargeWindupSeconds</c> 를 넣으므로,
    /// 예비 시간을 밸런스로 조정해도 모션이 <b>정확히 그 길이에 맞춰</b> 따라온다
    /// (2.0배를 손으로 박아 두면 0.8초를 건드리는 순간 어긋난다).
    /// </summary>
    void CreateChargeWindupState(
        AnimatorStateMachine machine, AnimatorState locomotion)
    {
        AnimatorState windup = machine.AddState("ChargeWindup");
        windup.motion = Clip(ChargeWindupClipName);
        windup.speedParameterActive = true;
        windup.speedParameter = "ChargeWindupSpeed";

        AnimatorStateTransition enter = machine.AddAnyStateTransition(windup);
        enter.hasExitTime = false;
        enter.duration = 0.1f;
        enter.canTransitionToSelf = false;
        enter.AddCondition(AnimatorConditionMode.If, 0f, "ChargeWindup");
        enter.AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");

        // 돌진이 시작되면 하체는 로코모션으로 돌아간다 — 그때 Speed 에 돌진 속도가
        // 들어오므로 블렌드 트리가 알아서 달리기를 그린다. 상체는 별도 레이어가 덮는다.
        AnimatorStateTransition toLocomotion = windup.AddTransition(locomotion);
        toLocomotion.hasExitTime = false;
        toLocomotion.duration = 0.08f;
        toLocomotion.AddCondition(AnimatorConditionMode.If, 0f, "Charging");

        // 돌진이 취소되는 경로(방향을 못 잡아 후딜로 빠지는 경우)의 안전장치.
        // 이게 없으면 예비 자세로 굳는다.
        AnimatorStateTransition fallback = windup.AddTransition(locomotion);
        fallback.hasExitTime = true;
        fallback.exitTime = 0.98f;
        fallback.duration = 0.15f;
    }

    /// <summary>
    /// 상체 레이어. <b>기본 weight 는 0 이고 런타임이 올린다</b>
    /// (<see cref="EnemyAnimator"/>) — 마스크가 걸린 Override 레이어는 weight 가 1 인
    /// 동안 <c>Empty</c> 상태에서도 해당 본을 <b>bind pose 로 덮어쓴다</b>. 즉 weight 를
    /// 1 로 두면 평소 걸을 때 팔이 뻣뻣하게 굳는다.
    ///
    /// <para><c>AddLayer(string)</c> 오버로드와 달리 <see cref="AnimatorControllerLayer"/>
    /// 를 직접 만들 때는 <b>상태 머신을 손수 만들어 에셋에 붙여야 한다</b> — 안 하면
    /// 레이어의 상태 머신이 null 인 채로 저장돼 컨트롤러가 깨진다.</para>
    /// </summary>
    void CreateChargeUpperLayers()
    {
        foreach (ChargeUpperLayerSetting setting in ChargeUpperLayers)
        {
            AvatarMask mask =
                AssetDatabase.LoadAssetAtPath<AvatarMask>(setting.MaskPath);
            if (mask == null)
            {
                throw new InvalidOperationException(
                    $"아바타 마스크 '{setting.MaskPath}' 를 찾지 못했습니다.");
            }

            AnimatorStateMachine machine = new()
            {
                name = setting.Name,
                hideFlags = HideFlags.HideInHierarchy,
            };
            AssetDatabase.AddObjectToAsset(machine, controller);

            // 빈 상태를 기본으로 둔다. 상태를 하나만 두고 weight 로만 껐다 켜면
            // 다음 돌진이 클립 중간부터 시작한다.
            AnimatorState empty = machine.AddState("Empty");
            machine.defaultState = empty;

            AnimatorState swing = machine.AddState(setting.ClipName);
            swing.motion = Clip(setting.ClipName);
            swing.cycleOffset = setting.CycleOffset;
            swing.speed = setting.PlaybackRate > 0f ? setting.PlaybackRate : 1f;

            // 전이 시간은 0 이다. 팔이 켜지고 꺼지는 부드러움은 레이어 weight 를
            // 런타임에서 올리고 내리는 쪽이 맡는다 — 여기서 크로스페이드하면
            // bind pose(Empty)와 섞여 팔이 한 번 튄다.
            AnimatorStateTransition enter = empty.AddTransition(swing);
            enter.hasExitTime = false;
            enter.duration = 0f;
            enter.AddCondition(AnimatorConditionMode.If, 0f, "Charging");

            AnimatorStateTransition exit = swing.AddTransition(empty);
            exit.hasExitTime = false;
            exit.duration = 0f;
            exit.AddCondition(AnimatorConditionMode.IfNot, 0f, "Charging");

            controller.AddLayer(new AnimatorControllerLayer
            {
                name = setting.Name,
                stateMachine = machine,
                avatarMask = mask,
                blendingMode = AnimatorLayerBlendingMode.Override,
                defaultWeight = 0f,
            });
        }
    }

    /// <summary>
    /// Visual 프리팹에 Animator 설정과 클립 매니페스트를 함께 써넣는다.
    /// <b>컨트롤러를 만든 코드가 매니페스트도 쓴다</b> — 둘이 갈라지면 런타임의 클립
    /// 길이 캐시가 조용히 비고, 시체가 클립보다 먼저/늦게 사라진다.
    /// </summary>
    public void ConfigureVisual(GameObject instance)
    {
        if (controller == null)
        {
            throw new InvalidOperationException(
                "Build() 를 먼저 호출해야 합니다.");
        }

        Animator animator = instance.GetComponent<Animator>();
        if (animator == null)
            animator = instance.AddComponent<Animator>();

        animator.runtimeAnimatorController = controller;

        // NavMeshAgent 가 이동을 담당한다. 켜져 있으면 둘 다 transform 을 옮겨
        // 적이 목적지를 지나쳐 흘러가는데, 이 증상은 "AI 가 이상하다"로 오진하기 쉽다.
        animator.applyRootMotion = false;

        // 화면 밖 적은 본 트랜스폼을 갱신하지 않는다 — 동시 40마리(§6-5)에서 유효하다.
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        animator.updateMode = AnimatorUpdateMode.Normal;

        EnemyAnimationClipManifest manifest =
            instance.GetComponent<EnemyAnimationClipManifest>();
        if (manifest == null)
            manifest = instance.AddComponent<EnemyAnimationClipManifest>();

        manifest.EditorWrite(
            AttackClipName,
            (string[])(DamageClipNames ?? Array.Empty<string>()).Clone(),
            (string[])DeathClipNames.Clone(),
            HasCharge ? ChargeWindupClipName : null,
            ChargeUpperLayers.Select(layer => layer.Name).ToArray());
    }
}
