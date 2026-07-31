using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Initializes an enemy as a damageable target without ever assigning a
/// player target. The EnemyController stays enabled so hover highlighting,
/// soft lock, hit reactions, health bars, and damage still work.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(EnemyController), typeof(EnemyHealth))]
public sealed class StationaryEnemyDummy : MonoBehaviour
{
    [SerializeField, Min(1f)] float maximumHealth = 1000f;

    EnemyController controller;
    EnemyHealth health;
    NavMeshEnemyMover mover;
    NavMeshAgent agent;
    EnemySeparation separation;

    public EnemyController Controller => controller;
    public EnemyHealth Health => health;
    public float MaximumHealth => maximumHealth;
    public bool HasCombatDisabled =>
        controller != null && controller.Target == null;
    public bool HasMovementDisabled =>
        (mover == null || !mover.enabled) &&
        (agent == null || !agent.enabled) &&
        (separation == null || !separation.enabled);

    void Awake()
    {
        controller = GetComponent<EnemyController>();
        health = GetComponent<EnemyHealth>();
        mover = GetComponent<NavMeshEnemyMover>();
        agent = GetComponent<NavMeshAgent>();
        separation = GetComponent<EnemySeparation>();

        // Initialize with no chase target so the controller is alive/Idle and
        // can receive crowd control while remaining a stationary test target.
        // ResetHealth alone is not enough because EnemyController deliberately
        // starts in its internal Dead state until Initialize is called.
        controller.Initialize(null);
        health.ResetHealth(maximumHealth);

        if (mover != null)
            mover.enabled = false;
        if (separation != null)
            separation.enabled = false;
        if (agent != null)
            agent.enabled = false;
    }
}
