using System;
using UnityEngine;

/// <summary>
/// Shares the enemy currently under the player's mouse with the URP outline
/// pass. The selected enemy owns the gameplay state; this class only caches
/// renderers for the visual highlight.
/// </summary>
public static class EnemyHoverTargetRuntime
{
    static readonly Renderer[] NoRenderers = Array.Empty<Renderer>();

    static EnemyHealth target;
    static Renderer[] targetRenderers = NoRenderers;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetRuntimeState()
    {
        target = null;
        targetRenderers = NoRenderers;
    }

    public static EnemyHealth Target =>
        IsTargetable(target) ? target : null;

    public static void SetTarget(EnemyHealth nextTarget)
    {
        if (!IsTargetable(nextTarget))
            nextTarget = null;

        if (target == nextTarget)
            return;

        target = nextTarget;
        targetRenderers =
            target != null
                ? CollectVisualRenderers(target)
                : NoRenderers;
    }

    public static void ClearTarget(EnemyHealth owner)
    {
        if (target != owner)
            return;

        target = null;
        targetRenderers = NoRenderers;
    }

    public static bool TryGetRenderers(out Renderer[] renderers)
    {
        if (!IsTargetable(target))
        {
            target = null;
            targetRenderers = NoRenderers;
            renderers = NoRenderers;
            return false;
        }

        renderers = targetRenderers;
        return renderers.Length > 0;
    }

    public static bool IsTargetable(EnemyHealth enemy)
    {
        return
            enemy != null &&
            enemy.isActiveAndEnabled &&
            enemy.gameObject.activeInHierarchy &&
            !enemy.IsDead;
    }

    static Renderer[] CollectVisualRenderers(EnemyHealth enemy)
    {
        Renderer[] candidates =
            enemy.GetComponentsInChildren<Renderer>(
                includeInactive: true);
        if (candidates.Length == 0)
            return NoRenderers;

        int visualCount = 0;
        for (int index = 0; index < candidates.Length; index++)
        {
            if (IsVisualMesh(candidates[index]))
                visualCount++;
        }

        if (visualCount == 0)
            return NoRenderers;

        Renderer[] visuals = new Renderer[visualCount];
        int destinationIndex = 0;
        for (int index = 0; index < candidates.Length; index++)
        {
            Renderer candidate = candidates[index];
            if (!IsVisualMesh(candidate))
                continue;

            visuals[destinationIndex++] = candidate;
        }
        return visuals;
    }

    static bool IsVisualMesh(Renderer renderer)
    {
        return
            (renderer is SkinnedMeshRenderer ||
             renderer is MeshRenderer) &&
            renderer.GetComponentInParent<EnemyHoverOutlineExclude>(
                includeInactive: true) == null;
    }
}
