using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 애니메이션이 거의 건드리지 않는 <b>말단 본 체인</b>에 스프링 지연을 얹는다.
/// Paragon Sevarog 처럼 천이 물리 시뮬레이션이 아니라 본으로만 되어 있고, 그 본에
/// 키프레임이 거의 없는 캐릭터를 위한 것이다.
///
/// <para><b>rest 는 bind pose 가 아니라 "그 프레임의 애니메이션 포즈"다.</b> 그래서
/// 클립이 그 본을 실제로 흔드는 구간(Sevarog 의 <c>LevelStart</c>·<c>Swing1/2</c>)에서도
/// 싸우지 않고 지연만 얹는다. 애니메이션을 덮어쓰는 게 아니라 뒤따르게 만드는 것이다.</para>
///
/// <para><b>어느 본에 붙일 수 있는가</b> — 세 조건을 모두 만족해야 한다.
/// ① 아래에 다른 신체 본이 없는 말단 체인일 것(몸통 본에 걸면 그 아래 팔·다리가 통째로
/// 흔들린다), ② 클립이 거의 쓰지 않을 것, ③ 흔들려야 할 지오메트리를 스킨 웨이트로
/// 지배할 것. Sevarog 의 후보 선정은
/// <see cref="SevarogClothSpringSetup"/> 가 이 기준으로 자동 판정한다.</para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(1000)]
public sealed class SpringBoneCloth : MonoBehaviour
{
    /// <summary>
    /// 고정 시뮬레이션 주파수. WebGL 은 프레임레이트가 크게 출렁여서
    /// <see cref="Time.deltaTime"/> 을 그대로 Verlet 에 넣으면 같은 장면이 기기마다
    /// 다르게 흔들린다. 프레임과 무관하게 이 주기로 나눠 밟는다.
    /// </summary>
    const float SimulationHz = 60f;

    /// <summary>
    /// 한 프레임에 밟을 수 있는 최대 스텝 수. 로딩 직후처럼 프레임이 길게 튀었을 때
    /// 밀린 시간을 다 갚으려다 프레임을 더 잡아먹는 것(death spiral)을 막는다.
    /// </summary>
    const int MaxStepsPerFrame = 3;

    /// <summary>
    /// 두 회전이 "같다"고 볼 임계값. Animator 가 이 본을 안 쓴 프레임을 알아내는 데
    /// 쓴다 — <see cref="Node.animLocalRotation"/> 주석 참조.
    /// </summary>
    const float RotationEqualityEpsilon = 1e-4f;

    /// <summary>같은 파라미터를 공유하는 체인 묶음. 천 조각마다 무게가 다르다.</summary>
    [Serializable]
    public sealed class ChainGroup
    {
        public string name = "Group";

        /// <summary>체인의 시작 본. 이 아래 자손 전부가 함께 시뮬레이션된다.</summary>
        public Transform[] roots = Array.Empty<Transform>();

        /// <summary>애니메이션 포즈로 돌아가려는 힘. 클수록 뻣뻣하다.</summary>
        [Range(0.001f, 1f)]
        public float stiffness = 0.35f;

        /// <summary>
        /// 매 스텝 <b>잃는</b> 속도의 비율. 천은 거의 진동하지 않고 한 번에 멎으므로
        /// 크게 잡는다 — 0.16 으로 두었더니 스텝마다 속도의 84% 가 남아 여러 번
        /// 튕겼고, 천이 아니라 고무처럼 보였다.
        /// </summary>
        [Range(0f, 1f)]
        public float drag = 0.45f;

        /// <summary>
        /// 아래로 끌어내리는 가속(m/s²). 실제 값(9.81)을 쓴다.
        ///
        /// <para><b>정지했을 때 원작 자세보다 더 처지지는 않는다.</b> 순진하게 더하면
        /// <c>gravity·dt² / stiffness</c> 만큼 영구히 더 내려앉는데,
        /// <see cref="Simulate"/> 가 목표점에서 그 평형 처짐을 미리 빼기 때문이다.
        /// 그래서 중력은 <b>움직일 때의 거동에만</b> 나타난다 — 들린 천이 아래로
        /// 떨어지고, 위로 튈 때는 느리게, 내려올 때는 빠르게 움직인다.</para>
        /// </summary>
        [Min(0f)]
        public float gravity = 9.81f;

        /// <summary>
        /// <see cref="bodySpheres"/> 와 충돌시킬지. <b>다리 옆 판(hip flap)에만 켠다.</b>
        ///
        /// <para>tabard 처럼 원래부터 다리에 거의 붙어 늘어진 천에 켜면, 제자리 Idle 의
        /// 미세한 흔들림마다 구가 밀어내 제한각에 붙박인다 — 실측으로 62본 중 58본이
        /// 벌어지고 평균 편차가 2.5° 에서 7.7° 로 뛰었다. 관통을 막으려다 상시로
        /// 흔들어 대는 셈이라 득보다 실이 크다.</para>
        /// </summary>
        public bool collideWithBody;

        /// <summary>애니메이션 포즈에서 벗어날 수 있는 최대 각도. 몸을 뚫고 들어가는 것을 막는다.</summary>
        [Range(1f, 90f)]
        public float maxAngle = 30f;

        /// <summary>충돌 판정에 쓰는 본 끝의 반지름.</summary>
        [Min(0f)]
        public float radius = 0.04f;
    }

    /// <summary>
    /// 천이 파고들면 안 되는 몸의 구. <see cref="UnityEngine.Collider"/> 를 쓰지 않는 이유는
    /// 이 판정이 물리 엔진과 무관하게 <see cref="LateUpdate"/> 안에서 끝나야 하기 때문이다.
    /// </summary>
    [Serializable]
    public struct BodySphere
    {
        public Transform bone;
        public Vector3 localOffset;
        [Min(0f)]
        public float radius;
    }

    sealed class Node
    {
        public Transform transform;
        public int groupIndex;

        /// <summary>
        /// 이번 프레임의 rest. 원칙은 "Animator 가 방금 써 준 값"이지만, 클립에 이 본의
        /// 커브가 없으면 Animator 는 아무것도 쓰지 않아 <b>지난 프레임에 우리가 써 넣은
        /// 값이 그대로 남는다.</b> 그걸 rest 로 삼으면 자기 출력을 자기 목표로 삼는 꼴이라
        /// 천이 끝없이 흘러내린다. 그래서
        /// <see cref="lastWrittenLocalRotation"/> 과 같으면 Animator 가 건드리지 않은
        /// 것으로 보고 <b>직전 rest 를 그대로 유지한다</b>(초기값은 bind pose).
        /// </summary>
        public Quaternion animLocalRotation;

        public Quaternion lastWrittenLocalRotation;
        public bool hasWritten;

        /// <summary>본 로컬 공간에서 끝점 방향. 자식이 여럿이면 그 무게중심을 향한다.</summary>
        public Vector3 tipAxisLocal;
        public float length;

        public Vector3 currentTip;
        public Vector3 previousTip;
    }

    [Header("Chains")]
    [SerializeField]
    ChainGroup[] groups = Array.Empty<ChainGroup>();

    [Header("Collision")]
    [SerializeField]
    BodySphere[] bodySpheres = Array.Empty<BodySphere>();

    [Header("Blend")]
    [SerializeField, Range(0f, 1f)]
    [Tooltip("0 이면 애니메이션 포즈 그대로. 컷신처럼 흔들리면 안 되는 구간에서 낮춘다.")]
    float weight = 1f;

    [Header("Teleport guard")]
    [SerializeField, Min(0f)]
    [Tooltip("루트가 한 스텝에 이 거리 이상 움직이면 시뮬레이션을 그 자리로 스냅한다. " +
             "스테이지 이동·리스폰에서 천이 길게 끌려가는 것을 막는다.")]
    float teleportDistance = 1.5f;

    readonly List<Node> nodes = new();
    Vector3 previousRootPosition;
    float accumulatedTime;
    bool built;

    /// <summary>0 이면 애니메이션 포즈 그대로. 런타임에 낮춰 스프링을 끌 수 있다.</summary>
    public float Weight
    {
        get => weight;
        set => weight = Mathf.Clamp01(value);
    }

    /// <summary>시뮬레이션 중인 본 수. 셋업이 먹었는지 확인하는 용도.</summary>
    public int NodeCount => nodes.Count;

    void OnEnable()
    {
        Build();
        ResetToRest();
    }

    void OnDisable()
    {
        // 켜고 끄기를 반복해도 이어붙지 않도록 상태를 버린다. 본 자체는 다음 프레임에
        // Animator 가 덮어쓰므로 여기서 되돌릴 필요가 없다.
        built = false;
        nodes.Clear();
    }

    void LateUpdate()
    {
        if (!built || nodes.Count == 0)
            return;

        CaptureAnimationPose();

        if (weight <= 0f)
            return;

        Vector3 rootPosition = transform.position;
        if ((rootPosition - previousRootPosition).sqrMagnitude >
            teleportDistance * teleportDistance)
        {
            ResetToRest();
            return;
        }

        previousRootPosition = rootPosition;

        float stepTime = 1f / SimulationHz;
        accumulatedTime += Time.deltaTime;

        int steps = Mathf.FloorToInt(accumulatedTime / stepTime);
        if (steps <= 0)
        {
            // 스텝을 밟지 않은 프레임에도 화면은 갱신돼야 한다 — 안 그러면 Animator 가
            // 방금 써 넣은 rest 가 그대로 보여 천이 한 프레임 튄다.
            ApplyLastResult();
            return;
        }

        if (steps > MaxStepsPerFrame)
            steps = MaxStepsPerFrame;
        accumulatedTime -= steps * stepTime;
        if (accumulatedTime > stepTime)
            accumulatedTime = stepTime;

        for (int step = 0; step < steps; step++)
            Simulate(stepTime);
    }

    /// <summary>
    /// Animator 가 방금 써 준 local rotation 을 이번 프레임의 rest 로 확정한다.
    /// 시뮬레이션이 시작되면 본을 직접 돌리므로, 그 전에 한 번에 걷어 놔야 한다.
    /// </summary>
    void CaptureAnimationPose()
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            Node node = nodes[i];
            if (node.transform == null)
                continue;

            Quaternion current = node.transform.localRotation;
            bool untouchedByAnimator =
                node.hasWritten &&
                Quaternion.Angle(current, node.lastWrittenLocalRotation) <
                    RotationEqualityEpsilon;

            // Animator 가 이 프레임에 안 썼으면 rest 를 <b>바꾸지 않는다</b>.
            // 예전엔 여기서 restLocalRotation(bind) 으로 되돌렸는데, Animator 가
            // 프레임마다 쓰다 말다 하면 목표가 "애니메이션 포즈 <-> bind" 를 오가며
            // 입력이 없는데도 천이 계속 떨었다(실측: 완전 정지 상태에서 최대 18도가
            // 가라앉지 않음). 직전 rest 를 유지하면 그 진동이 사라지고, Animator 가
            // 아예 없는 경우에도 초기값이 bind 라 결과는 같다.
            if (!untouchedByAnimator)
                node.animLocalRotation = current;

            // 시뮬레이션은 rest 위에서 굴러야 한다. 지난 프레임 결과가 남아 있으면
            // 부모의 월드 회전이 오염된 채로 자식의 목표가 계산된다.
            node.transform.localRotation = node.animLocalRotation;
        }
    }

    void Simulate(float deltaTime)
    {
        float squaredTime = deltaTime * deltaTime;

        for (int i = 0; i < nodes.Count; i++)
        {
            Node node = nodes[i];
            if (node.transform == null)
                continue;

            ChainGroup group = groups[node.groupIndex];
            Transform bone = node.transform;

            // 부모가 이미 갱신됐으므로 이 시점의 위치·회전이 곧 "부모까지 반영된
            // 애니메이션 포즈"다.
            bone.localRotation = node.animLocalRotation;
            Vector3 origin = bone.position;
            Quaternion animWorldRotation = bone.rotation;
            Vector3 targetDirection = animWorldRotation * node.tipAxisLocal;
            Vector3 targetTip = origin + targetDirection * node.length;

            Vector3 gravity = Vector3.down * (group.gravity * squaredTime);

            // 중력의 평형 처짐을 목표점에서 미리 뺀다. 그러면 정지했을 때
            // restoring + gravity = 0 이 되는 지점이 정확히 targetTip 이라,
            // 원작 자세 그대로 멎으면서도 거동에는 중력이 남는다.
            Vector3 compensatedTarget = targetTip - gravity / group.stiffness;

            Vector3 inertia =
                (node.currentTip - node.previousTip) * (1f - group.drag);
            Vector3 restoring =
                (compensatedTarget - node.currentTip) * group.stiffness;

            Vector3 nextTip = node.currentTip + inertia + restoring + gravity;

            nextTip = ConstrainLength(origin, nextTip, node.length);
            if (group.collideWithBody)
            {
                nextTip = PushOutOfBody(origin, targetTip, nextTip, group.radius);
                nextTip = ConstrainLength(origin, nextTip, node.length);
            }

            // 각도 제한을 마지막에 건다. 충돌이 밀어낸 결과가 제한을 넘길 수 있는데,
            // 그때는 제한을 지키는 쪽을 택한다 — 살짝 파고드는 것보다 천이 몸을 등지고
            // 접히는 쪽이 훨씬 눈에 띈다.
            nextTip = ConstrainAngle(
                origin, nextTip, targetDirection, node.length, group.maxAngle);

            node.previousTip = node.currentTip;
            node.currentTip = nextTip;

            ApplyRotation(node, origin, targetDirection, animWorldRotation);
        }
    }

    static Vector3 ConstrainLength(Vector3 origin, Vector3 tip, float length)
    {
        Vector3 direction = tip - origin;
        float magnitude = direction.magnitude;
        if (magnitude < 1e-6f)
            return origin;

        return origin + direction * (length / magnitude);
    }

    static Vector3 ConstrainAngle(
        Vector3 origin,
        Vector3 tip,
        Vector3 targetDirection,
        float length,
        float maxAngle)
    {
        Vector3 direction = (tip - origin).normalized;
        float angle = Vector3.Angle(targetDirection, direction);
        if (angle <= maxAngle)
            return tip;

        Vector3 clamped = Vector3.RotateTowards(
            targetDirection,
            direction,
            maxAngle * Mathf.Deg2Rad,
            0f);

        return origin + clamped * length;
    }

    /// <summary>
    /// 구를 파고들지 않게 밀어내되, <b>애니메이션 포즈(rest)가 이미 있던 거리보다 더
    /// 밀어내지는 않는다.</b>
    ///
    /// <para>충돌은 흔들림이 몸을 파고드는 것을 막는 장치이지 원작자가 만든 실루엣을
    /// 교정하는 장치가 아니다. 순수하게 <c>구 반지름 + 본 반지름</c> 으로 밀어내면,
    /// <b>원래부터 다리에 붙어 늘어져 있던 천이 가만히 서 있기만 해도 계속 밀려</b>
    /// 제한각에 붙박인다 — Idle 재생만으로 62본 중 58본이 벌어지고 평균 8° 가 남았던
    /// 것이 이 경우다. 그래서 이 본의 하한을 <c>min(구 반지름 + 본 반지름,
    /// rest 에서의 거리)</c> 로 둔다. "지금 자세보다 더 깊이 들어가지 마라"가 되어,
    /// 붙어 있던 천은 그대로 두고 파고드는 것만 막는다.</para>
    /// </summary>
    Vector3 PushOutOfBody(Vector3 origin, Vector3 restTip, Vector3 tip, float radius)
    {
        for (int i = 0; i < bodySpheres.Length; i++)
        {
            BodySphere sphere = bodySpheres[i];
            if (sphere.bone == null || sphere.radius <= 0f)
                continue;

            Vector3 center = sphere.bone.TransformPoint(sphere.localOffset);

            // 뿌리가 구 안에서 시작하는 본은 어느 쪽으로 밀어도 말이 되지 않는다.
            if ((origin - center).sqrMagnitude < sphere.radius * sphere.radius)
                continue;

            float minimumDistance = Mathf.Min(
                sphere.radius + radius, (restTip - center).magnitude);
            if (minimumDistance <= 1e-4f)
                continue;

            Vector3 offset = tip - center;
            float squaredDistance = offset.sqrMagnitude;
            if (squaredDistance >= minimumDistance * minimumDistance ||
                squaredDistance < 1e-8f)
            {
                continue;
            }

            tip = center + offset * (minimumDistance / Mathf.Sqrt(squaredDistance));
        }

        return tip;
    }

    void ApplyRotation(
        Node node,
        Vector3 origin,
        Vector3 targetDirection,
        Quaternion animWorldRotation)
    {
        Vector3 simulated = (node.currentTip - origin).normalized;
        if (simulated.sqrMagnitude < 1e-8f)
            return;

        Quaternion swing = Quaternion.FromToRotation(targetDirection, simulated);
        if (weight < 1f)
            swing = Quaternion.Slerp(Quaternion.identity, swing, weight);

        node.transform.rotation = swing * animWorldRotation;
        node.lastWrittenLocalRotation = node.transform.localRotation;
        node.hasWritten = true;
    }

    /// <summary>
    /// 스텝을 밟지 않은 프레임용. <see cref="CaptureAnimationPose"/> 가 본을 rest 로
    /// 되돌려 놨으므로, 지난 스텝의 결과를 다시 씌워 준다.
    ///
    /// <para><b>여기서 끝점으로 회전을 다시 구하면 안 된다.</b>
    /// <see cref="Node.currentTip"/> 은 월드 좌표라 스텝을 안 밟은 프레임에는 캐릭터가
    /// 움직인 만큼 낡아 있다. 짧은 본일수록 그 어긋남이 큰 각도로 증폭되고,
    /// 이 경로에는 <see cref="ConstrainAngle"/> 도 걸리지 않아 제한각을 넘겨 튄다
    /// (실측: hood 체인이 제한 10° 인데 145° 까지 벌어졌다). 지난 스텝의 local
    /// rotation 을 그대로 다시 쓰면 그 프레임은 부모 기준으로 같은 자세가 되어 안전하다.</para>
    /// </summary>
    void ApplyLastResult()
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            Node node = nodes[i];
            if (node.transform == null || !node.hasWritten)
                continue;

            node.transform.localRotation = node.lastWrittenLocalRotation;
        }
    }

    void ResetToRest()
    {
        accumulatedTime = 0f;
        previousRootPosition = transform.position;

        for (int i = 0; i < nodes.Count; i++)
        {
            Node node = nodes[i];
            if (node.transform == null)
                continue;

            node.transform.localRotation = node.animLocalRotation;
            node.hasWritten = false;
        }

        // 부모가 제자리로 돌아간 뒤에 끝점을 다시 잡아야 자식이 어긋나지 않는다.
        for (int i = 0; i < nodes.Count; i++)
        {
            Node node = nodes[i];
            if (node.transform == null)
                continue;

            Vector3 tip = node.transform.position +
                          node.transform.rotation * node.tipAxisLocal * node.length;
            node.currentTip = tip;
            node.previousTip = tip;
        }
    }

    void Build()
    {
        nodes.Clear();
        built = false;

        if (groups == null || groups.Length == 0)
            return;

        for (int g = 0; g < groups.Length; g++)
        {
            ChainGroup group = groups[g];
            if (group == null || group.roots == null)
                continue;

            for (int r = 0; r < group.roots.Length; r++)
            {
                Transform root = group.roots[r];
                if (root == null)
                    continue;

                AddRecursive(root, g);
            }
        }

        built = nodes.Count > 0;
    }

    /// <summary>
    /// 부모가 반드시 자식보다 먼저 오도록 계층 순서로 넣는다.
    /// <see cref="Simulate"/> 가 이 순서를 전제로 부모의 결과를 자식의 입력으로 쓴다.
    /// </summary>
    void AddRecursive(Transform bone, int groupIndex)
    {
        Node node = new()
        {
            transform = bone,
            groupIndex = groupIndex,
            animLocalRotation = bone.localRotation,
        };

        // 끝점은 자식들의 무게중심이다. hood_cloth_l 처럼 자식이 둘로 갈라지는 체인이
        // 있어서 "첫 자식"으로 잡으면 한쪽만 따라간다.
        Vector3 tipLocal = Vector3.zero;
        int childCount = bone.childCount;
        if (childCount > 0)
        {
            for (int i = 0; i < childCount; i++)
                tipLocal += bone.GetChild(i).localPosition;

            tipLocal /= childCount;
        }

        if (tipLocal.sqrMagnitude < 1e-8f)
        {
            // 말단 본. 부모에서 자신으로 오던 방향으로 그만큼 더 뻗은 가상의 끝점을 준다.
            Vector3 inbound = bone.parent != null
                ? bone.InverseTransformDirection(bone.position - bone.parent.position)
                : Vector3.up;

            float inboundLength = bone.localPosition.magnitude;
            if (inboundLength < 1e-5f)
                inboundLength = 0.05f;

            tipLocal = inbound.normalized * inboundLength;
        }

        node.length = tipLocal.magnitude;
        node.tipAxisLocal = tipLocal / node.length;
        nodes.Add(node);

        for (int i = 0; i < childCount; i++)
            AddRecursive(bone.GetChild(i), groupIndex);
    }

    void OnDrawGizmosSelected()
    {
        if (groups == null)
            return;

        Gizmos.color = new Color(1f, 0.15f, 0.65f);
        for (int g = 0; g < groups.Length; g++)
        {
            ChainGroup group = groups[g];
            if (group?.roots == null)
                continue;

            for (int r = 0; r < group.roots.Length; r++)
                DrawChainGizmo(group.roots[r], group.radius);
        }

        Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.35f);
        for (int i = 0; i < bodySpheres.Length; i++)
        {
            BodySphere sphere = bodySpheres[i];
            if (sphere.bone == null)
                continue;

            Gizmos.DrawWireSphere(
                sphere.bone.TransformPoint(sphere.localOffset), sphere.radius);
        }
    }

    static void DrawChainGizmo(Transform bone, float radius)
    {
        if (bone == null)
            return;

        Gizmos.DrawWireSphere(bone.position, radius);
        for (int i = 0; i < bone.childCount; i++)
        {
            Transform child = bone.GetChild(i);
            Gizmos.DrawLine(bone.position, child.position);
            DrawChainGizmo(child, radius);
        }
    }
}
