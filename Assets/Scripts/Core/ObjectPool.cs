using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 풀에서 나가고 돌아올 때 알림을 받고 싶은 컴포넌트가 구현한다. 적이라면 나갈 때
/// 체력·상태 리셋, 돌아올 때 이벤트 구독 해제 같은 정리를 여기서 한다.
/// </summary>
public interface IPoolable
{
    void OnTakenFromPool();
    void OnReturnedToPool();
}

/// <summary>
/// 프리팹 인스턴스 풀. <b>GAME_DESIGN.md §12-2 가 D1 에 확정한 <c>ObjectPool&lt;T&gt;</c></b> —
/// B(적)가 만들고 A(투사체)도 쓴다. 적·투사체·이펙트를 매번 <c>Instantiate</c> 하면
/// WebGL 에서 GC 스파이크가 프레임 드랍으로 직결되므로 풀링이 필수다(§6-6).
///
/// <para><b>위치를 정한 뒤 활성화한다.</b> <see cref="Get"/> 은 비활성 상태에서
/// 위치·회전을 놓고 나서 <c>SetActive(true)</c> 를 부른다 — <c>NavMeshAgent</c> 같은
/// 컴포넌트가 활성화 시점의 위치로 등록되기 때문에, 활성화 후 transform 을 옮기면
/// 에이전트와 어긋난다(§6-5 의 <c>Warp()</c> 규칙과 같은 문제의식).</para>
/// </summary>
public sealed class ObjectPool<T> where T : Component
{
    readonly T prefab;
    readonly Transform parent;
    readonly Stack<T> inactive = new();

    public ObjectPool(T prefab, Transform parent = null, int prewarm = 0)
    {
        this.prefab = prefab;
        this.parent = parent;

        for (int i = 0; i < prewarm; i++)
        {
            T instance = CreateInstance();
            instance.gameObject.SetActive(false);
            inactive.Push(instance);
        }
    }

    public T Get(Vector3 position, Quaternion rotation)
    {
        T instance = inactive.Count > 0 ? inactive.Pop() : CreateInstance();
        instance.transform.SetPositionAndRotation(position, rotation);
        instance.gameObject.SetActive(true);

        if (instance is IPoolable poolable)
            poolable.OnTakenFromPool();

        return instance;
    }

    public void Release(T instance)
    {
        if (instance == null)
            return;

        if (instance is IPoolable poolable)
            poolable.OnReturnedToPool();

        instance.gameObject.SetActive(false);
        inactive.Push(instance);
    }

    T CreateInstance()
    {
        T instance = Object.Instantiate(prefab, parent);
        instance.gameObject.SetActive(false);
        return instance;
    }
}
