using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 스켈레톤 계열 적의 AnimatorController 를 만든다. 유형(근접·사격)이 다른 것은
/// <b>공격 클립 하나</b>뿐이고 로코모션·피격·사망 구조는 같으므로, 그 차이만
/// 필드로 받고 나머지는 여기서 한 번만 정의한다.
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
public sealed class SkeletonEnemyControllerBuilder
{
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

    /// <summary>유형이 갈리는 유일한 클립.</summary>
    public string AttackClipName;

    public string[] DamageClipNames = DefaultDamageClipNames;
    public string[] DeathClipNames = DefaultDeathClipNames;

    AnimatorController controller;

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
        SkeletonEnemySetupShared.EnsureParentFolder(ControllerPath);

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
        controller.AddParameter(
            "DeathVariant", AnimatorControllerParameterType.Int);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState locomotion = CreateLocomotionState(machine);
        machine.defaultState = locomotion;

        AnimatorState attack = CreateAttackState(machine, locomotion);

        // ★ 사망을 피격보다 먼저 만든다. 둘 다 AnyState 전이라 등록 순서가 곧
        // 우선순위이고, 같은 프레임에 피격 트리거와 사망이 겹치면 <b>사망이 이겨야</b>
        // 한다. 전이 조건(Dead == false)만으로도 막히지만, 순서까지 맞춰 두면 조건
        // 하나를 실수로 지워도 시체가 피격 모션으로 일어서지 않는다.
        CreateDeathStates(machine);
        CreateDamageStates(machine, locomotion, attack);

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

        // 상태 이름을 클립 이름으로 쓰므로 중복은 상태 충돌이 된다.
        string[] all = DeathClipNames
            .Concat(DamageClipNames ?? Array.Empty<string>())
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
        SkeletonEnemySetupShared.FindRequiredClip(clipName, ClipSearchRoots);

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

        tree.children = new[]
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
            (string[])DeathClipNames.Clone());
    }
}
