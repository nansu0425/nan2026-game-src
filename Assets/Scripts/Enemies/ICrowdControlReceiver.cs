using UnityEngine;

/// <summary>
/// Shared entry point for normal enemies and bosses. Implementations decide whether
/// a stun is accepted; Sevarog only accepts it while a counter window is open.
/// </summary>
public interface ICrowdControlReceiver
{
    Transform CrowdControlTransform { get; }
    float CrowdControlStunRemaining { get; }

    bool ApplyCrowdControlStun(
        float duration,
        EnemyCrowdControlMode mode = EnemyCrowdControlMode.Interrupt);
}
