using UnityEngine;

/// <summary>
/// Reserves an open boss counter window when a delayed Q skill starts.
/// The skill's authored hit still resolves the counter through
/// <see cref="ICrowdControlReceiver"/>.
/// </summary>
public static class BossCounterUtility
{
    public static int ReserveOpenCounters(Vector3 origin, float radius)
    {
        int reservedCount = 0;
        SevarogBossController[] bosses =
            Object.FindObjectsByType<SevarogBossController>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

        foreach (SevarogBossController boss in bosses)
        {
            if (boss == null ||
                !boss.gameObject.activeInHierarchy ||
                boss.Health == null ||
                boss.Health.IsDead ||
                !IsWithinRadius(boss, origin, radius))
            {
                continue;
            }

            if (boss.TryReserveCounter())
                reservedCount++;
        }

        return reservedCount;
    }

    static bool IsWithinRadius(
        SevarogBossController boss,
        Vector3 origin,
        float radius)
    {
        float safeRadius = Mathf.Max(0f, radius);
        Collider[] colliders =
            boss.GetComponentsInChildren<Collider>(false);
        foreach (Collider candidate in colliders)
        {
            if (candidate == null ||
                !candidate.enabled ||
                candidate.isTrigger)
            {
                continue;
            }

            Vector3 sampleOrigin = origin;
            sampleOrigin.y = candidate.bounds.center.y;
            Vector3 offset =
                candidate.ClosestPoint(sampleOrigin) - sampleOrigin;
            offset.y = 0f;
            return offset.sqrMagnitude <= safeRadius * safeRadius;
        }

        Vector3 fallbackOffset = boss.transform.position - origin;
        fallbackOffset.y = 0f;
        return fallbackOffset.sqrMagnitude <= safeRadius * safeRadius;
    }
}
