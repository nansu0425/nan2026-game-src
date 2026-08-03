using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// PIE에서 실제 부채꼴 공격 판정과 같은 범위를 그리는 에디터 전용 디버그 렌더러다.
/// </summary>
[DisallowMultipleComponent]
public sealed class CombatArcDebugRenderer : MonoBehaviour
{
    const int SegmentCount = 24;

    LineRenderer lineRenderer;
    Material runtimeMaterial;

    public static CombatArcDebugRenderer Create(
        Transform parent,
        string objectName)
    {
        GameObject debugObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave
        };
        debugObject.transform.SetParent(parent, false);
        return debugObject.AddComponent<CombatArcDebugRenderer>();
    }

    public void Show(
        Vector3 origin,
        Vector3 forward,
        float radius,
        float angleDegrees,
        Color color)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null)
            return;

        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        radius = Mathf.Max(0.01f, radius);
        float halfAngle = Mathf.Clamp(angleDegrees, 1f, 360f) * 0.5f;
        int pointCount = SegmentCount + 3;
        lineRenderer.positionCount = pointCount;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        lineRenderer.SetPosition(0, origin);
        for (int index = 0; index <= SegmentCount; index++)
        {
            float t = index / (float)SegmentCount;
            float angle = Mathf.Lerp(-halfAngle, halfAngle, t);
            Vector3 direction = Quaternion.AngleAxis(
                angle,
                Vector3.up) * forward;
            lineRenderer.SetPosition(index + 1, origin + direction * radius);
        }

        lineRenderer.SetPosition(pointCount - 1, origin);
        lineRenderer.enabled = true;
#endif
    }

    public void Hide()
    {
        if (lineRenderer != null)
            lineRenderer.enabled = false;
    }

    /// <summary>
    /// Draws the quadrilateral physically swept by a blade between two
    /// animation samples. This is intentionally world-space, so the PIE
    /// overlay is the same shape used by the attack query.
    /// </summary>
    public void ShowSweep(
        Vector3 previousBase,
        Vector3 previousTip,
        Vector3 currentTip,
        Vector3 currentBase,
        Color color)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null)
            return;

        lineRenderer.positionCount = 5;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        lineRenderer.SetPosition(0, previousBase);
        lineRenderer.SetPosition(1, previousTip);
        lineRenderer.SetPosition(2, currentTip);
        lineRenderer.SetPosition(3, currentBase);
        lineRenderer.SetPosition(4, previousBase);
        lineRenderer.enabled = true;
#endif
    }

    /// <summary>
    /// Renders the accumulated outline of a blade sweep. Keeping the samples
    /// for the active hit window makes a fast, per-frame sweep readable in
    /// the PIE game view instead of flashing for only one frame.
    /// </summary>
    public void ShowSweepTrail(
        IReadOnlyList<Vector3> baseSamples,
        IReadOnlyList<Vector3> tipSamples,
        Color color,
        float lineWidth = 0.045f)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null ||
            baseSamples == null ||
            tipSamples == null ||
            baseSamples.Count == 0 ||
            baseSamples.Count != tipSamples.Count)
        {
            return;
        }

        int sampleCount = baseSamples.Count;
        lineRenderer.widthMultiplier = Mathf.Max(0.005f, lineWidth);
        lineRenderer.positionCount = sampleCount * 2 + 1;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        for (int index = 0; index < sampleCount; index++)
            lineRenderer.SetPosition(index, baseSamples[index]);
        for (int index = 0; index < sampleCount; index++)
        {
            lineRenderer.SetPosition(
                sampleCount + index,
                tipSamples[sampleCount - 1 - index]);
        }

        lineRenderer.SetPosition(sampleCount * 2, baseSamples[0]);
        lineRenderer.enabled = true;
#endif
    }

    public void ShowWedge(
        Vector3 origin,
        Vector3 forward,
        float length,
        float nearWidth,
        float farWidth,
        Color color)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null)
            return;

        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float safeLength = Mathf.Max(0.01f, length);
        Vector3 nearCenter = origin;
        Vector3 farCenter = origin + forward * safeLength;
        lineRenderer.positionCount = 5;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        lineRenderer.SetPosition(0, nearCenter - right * nearWidth * 0.5f);
        lineRenderer.SetPosition(1, farCenter - right * farWidth * 0.5f);
        lineRenderer.SetPosition(2, farCenter + right * farWidth * 0.5f);
        lineRenderer.SetPosition(3, nearCenter + right * nearWidth * 0.5f);
        lineRenderer.SetPosition(4, nearCenter - right * nearWidth * 0.5f);
        lineRenderer.enabled = true;
#endif
    }

    public void ShowBox(
        Vector3 center,
        Quaternion rotation,
        Vector3 halfExtents,
        Color color,
        float lineWidth = 0.045f)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null)
            return;

        lineRenderer.widthMultiplier = Mathf.Max(0.005f, lineWidth);
        halfExtents.x = Mathf.Max(0.01f, halfExtents.x);
        halfExtents.y = Mathf.Max(0.01f, halfExtents.y);
        halfExtents.z = Mathf.Max(0.01f, halfExtents.z);
        Vector3[] corners =
        {
            center + rotation * new Vector3(
                -halfExtents.x, -halfExtents.y, -halfExtents.z),
            center + rotation * new Vector3(
                halfExtents.x, -halfExtents.y, -halfExtents.z),
            center + rotation * new Vector3(
                halfExtents.x, -halfExtents.y, halfExtents.z),
            center + rotation * new Vector3(
                -halfExtents.x, -halfExtents.y, halfExtents.z),
            center + rotation * new Vector3(
                -halfExtents.x, halfExtents.y, -halfExtents.z),
            center + rotation * new Vector3(
                halfExtents.x, halfExtents.y, -halfExtents.z),
            center + rotation * new Vector3(
                halfExtents.x, halfExtents.y, halfExtents.z),
            center + rotation * new Vector3(
                -halfExtents.x, halfExtents.y, halfExtents.z)
        };
        int[] path =
        {
            0, 1, 2, 3, 0,
            4, 5, 6, 7, 4,
            5, 1, 2, 6, 7, 3
        };

        lineRenderer.positionCount = path.Length;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        for (int index = 0; index < path.Length; index++)
            lineRenderer.SetPosition(index, corners[path[index]]);
        lineRenderer.enabled = true;
#endif
    }

    public void ShowCapsule(
        Vector3 center,
        Quaternion rotation,
        float radius,
        float height,
        Color color,
        float lineWidth = 0.045f)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null)
            return;

        radius = Mathf.Max(0.01f, radius);
        height = Mathf.Max(radius * 2f, height);
        float cylinderHalfHeight = height * 0.5f - radius;
        List<Vector3> points = new();

        void AddLocalPoint(Vector3 localPoint) =>
            points.Add(center + rotation * localPoint);

        // Upper and lower equator rings, joined by one valid side edge.
        for (int index = 0; index <= SegmentCount; index++)
        {
            float angle = Mathf.PI * 2f * index / SegmentCount;
            AddLocalPoint(new Vector3(
                Mathf.Cos(angle) * radius,
                cylinderHalfHeight,
                Mathf.Sin(angle) * radius));
        }
        AddLocalPoint(new Vector3(radius, -cylinderHalfHeight, 0f));
        for (int index = 0; index <= SegmentCount; index++)
        {
            float angle = Mathf.PI * 2f * index / SegmentCount;
            AddLocalPoint(new Vector3(
                Mathf.Cos(angle) * radius,
                -cylinderHalfHeight,
                Mathf.Sin(angle) * radius));
        }
        AddLocalPoint(new Vector3(radius, cylinderHalfHeight, 0f));

        // X/Y outline, including both rounded caps.
        for (int index = 0; index <= SegmentCount / 2; index++)
        {
            float angle = Mathf.PI * index / (SegmentCount / 2f);
            AddLocalPoint(new Vector3(
                Mathf.Cos(angle) * radius,
                cylinderHalfHeight + Mathf.Sin(angle) * radius,
                0f));
        }
        AddLocalPoint(new Vector3(-radius, -cylinderHalfHeight, 0f));
        for (int index = 0; index <= SegmentCount / 2; index++)
        {
            float angle = Mathf.PI +
                Mathf.PI * index / (SegmentCount / 2f);
            AddLocalPoint(new Vector3(
                Mathf.Cos(angle) * radius,
                -cylinderHalfHeight + Mathf.Sin(angle) * radius,
                0f));
        }
        AddLocalPoint(new Vector3(radius, cylinderHalfHeight, 0f));

        // Move along the upper ring and draw the perpendicular Z/Y outline.
        for (int index = 1; index <= SegmentCount / 4; index++)
        {
            float angle = Mathf.PI * 0.5f * index /
                (SegmentCount / 4f);
            AddLocalPoint(new Vector3(
                Mathf.Cos(angle) * radius,
                cylinderHalfHeight,
                Mathf.Sin(angle) * radius));
        }
        for (int index = 0; index <= SegmentCount / 2; index++)
        {
            float angle = Mathf.PI * index / (SegmentCount / 2f);
            AddLocalPoint(new Vector3(
                0f,
                cylinderHalfHeight + Mathf.Sin(angle) * radius,
                Mathf.Cos(angle) * radius));
        }
        AddLocalPoint(new Vector3(0f, -cylinderHalfHeight, -radius));
        for (int index = 0; index <= SegmentCount / 2; index++)
        {
            float angle = Mathf.PI +
                Mathf.PI * index / (SegmentCount / 2f);
            AddLocalPoint(new Vector3(
                0f,
                -cylinderHalfHeight + Mathf.Sin(angle) * radius,
                Mathf.Cos(angle) * radius));
        }
        AddLocalPoint(new Vector3(0f, cylinderHalfHeight, radius));

        lineRenderer.widthMultiplier = Mathf.Max(0.005f, lineWidth);
        lineRenderer.positionCount = points.Count;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        for (int index = 0; index < points.Count; index++)
            lineRenderer.SetPosition(index, points[index]);
        lineRenderer.enabled = true;
#endif
    }

    public void ShowCircle(
        Vector3 center,
        float radius,
        Color color)
    {
#if UNITY_EDITOR
        EnsureRenderer();
        if (lineRenderer == null)
            return;

        int pointCount = SegmentCount + 1;
        lineRenderer.positionCount = pointCount;
        lineRenderer.startColor = color;
        lineRenderer.endColor = color;
        float safeRadius = Mathf.Max(0.01f, radius);
        for (int index = 0; index < pointCount; index++)
        {
            float angle = 360f * index / SegmentCount;
            Vector3 offset = Quaternion.AngleAxis(angle, Vector3.up) *
                Vector3.forward * safeRadius;
            lineRenderer.SetPosition(index, center + offset);
        }

        lineRenderer.enabled = true;
#endif
    }

#if UNITY_EDITOR
    void EnsureRenderer()
    {
        if (lineRenderer != null)
            return;

        lineRenderer = gameObject.AddComponent<LineRenderer>();
        lineRenderer.hideFlags = HideFlags.DontSave;
        lineRenderer.useWorldSpace = true;
        lineRenderer.loop = false;
        lineRenderer.widthMultiplier = 0.045f;
        lineRenderer.numCapVertices = 2;
        lineRenderer.numCornerVertices = 2;
        lineRenderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        lineRenderer.receiveShadows = false;
        lineRenderer.sortingOrder = short.MaxValue;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            return;

        runtimeMaterial = new Material(shader)
        {
            name = "CombatArcDebug_Runtime",
            hideFlags = HideFlags.DontSave
        };
        lineRenderer.sharedMaterial = runtimeMaterial;
    }

    void OnDestroy()
    {
        if (runtimeMaterial != null)
            DestroyImmediate(runtimeMaterial);
    }
#endif
}
