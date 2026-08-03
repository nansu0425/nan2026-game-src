using UnityEngine;

/// <summary>
/// Visual 자식의 공격 Animation Event 를 적 루트의 행동 컨트롤러로 전달한다.
/// 이벤트 함수는 Animator 와 같은 GameObject 에 있어야 하므로 런타임에 붙는다.
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyAttackAnimationEventRelay : MonoBehaviour
{
    EnemyController controller;

    public void Initialize(EnemyController owner)
    {
        controller = owner;
    }

    // FBX 공격 클립의 Animation Event 함수명. 에디터에서 이벤트 위치를 옮겨
    // 실제 타격 프레임을 직접 조정할 수 있다.
    public void OnEnemyAttackImpact()
    {
        if (controller == null)
            controller = GetComponentInParent<EnemyController>();

        controller?.NotifyAttackImpactAnimationEvent();
    }
}
