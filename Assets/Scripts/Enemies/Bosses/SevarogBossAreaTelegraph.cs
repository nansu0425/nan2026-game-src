using UnityEngine;

/// <summary>Runtime-safe circular boss attack warning used in WebGL builds.</summary>
[DisallowMultipleComponent]
public sealed class SevarogBossAreaTelegraph : MonoBehaviour
{
    const int Segments = 72;
    static Material sharedMaterial;
    LineRenderer outer;
    LineRenderer inner;
    Mesh sectorFillMesh;
    MeshRenderer sectorFillRenderer;


    public static SevarogBossAreaTelegraph Create(Transform parent)
    {
        GameObject host = new("Sevarog Area Telegraph")
        {
            hideFlags = HideFlags.DontSave,
        };
        host.transform.SetParent(parent, false);
        host.AddComponent<EnemyHoverOutlineExclude>();
        return host.AddComponent<SevarogBossAreaTelegraph>();
    }

    public void Show(Vector3 center, float innerRadius, float outerRadius,
        Color color, float progress)
    {
        EnsureRenderers();
        center.y += 0.045f;
        outer.widthMultiplier = 0.03f;
        inner.widthMultiplier = 0.03f;
        outer.loop = true;
        outer.positionCount = Segments;
        DrawRing(outer, center, Mathf.Max(0.05f, outerRadius));
        bool hasInner = innerRadius > 0.05f;
        inner.enabled = hasInner;
        if (hasInner)
            DrawRing(inner, center, innerRadius);

        Color ramped = color;
        ramped.a *= Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(progress));
        SetColor(outer, ramped);
        SetColor(inner, ramped);
        outer.enabled = true;

        Color fillColor = color;
        fillColor.a *= Mathf.Lerp(0.12f, 0.22f, Mathf.Clamp01(progress));
        BuildRingFill(center, innerRadius, outerRadius, fillColor);
        sectorFillRenderer.enabled = true;
    }

    public void ShowSector(Vector3 center, Vector3 forward, float radius,
        float angle, Color color, float progress)
    {
        EnsureRenderers();
        center.y += 0.045f;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        else
            forward.Normalize();

        radius = Mathf.Max(0.05f, radius);
        angle = Mathf.Clamp(angle, 1f, 360f);
        int arcSegments = Mathf.Max(4,
            Mathf.CeilToInt(Segments * angle / 360f));
        outer.widthMultiplier = 0.03f;
        outer.loop = false;
        outer.positionCount = arcSegments + 3;
        outer.SetPosition(0, center);
        for (int index = 0; index <= arcSegments; index++)
        {
            float currentAngle = Mathf.Lerp(-angle * 0.5f, angle * 0.5f,
                index / (float)arcSegments);
            Vector3 direction =
                Quaternion.AngleAxis(currentAngle, Vector3.up) * forward;
            outer.SetPosition(index + 1, center + direction * radius);
        }
        outer.SetPosition(arcSegments + 2, center);
        inner.enabled = false;

        Color ramped = color;
        ramped.a *= Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(progress));
        SetColor(outer, ramped);
        outer.enabled = true;

        Vector3[] vertices = new Vector3[arcSegments + 2];
        Color[] colors = new Color[vertices.Length];
        int[] triangles = new int[arcSegments * 3];
        vertices[0] = transform.InverseTransformPoint(center);
        Color fillColor = color;
        fillColor.a *= Mathf.Lerp(0.14f, 0.23f, Mathf.Clamp01(progress));
        colors[0] = fillColor;
        for (int index = 0; index <= arcSegments; index++)
        {
            float currentAngle = Mathf.Lerp(-angle * 0.5f, angle * 0.5f,
                index / (float)arcSegments);
            Vector3 direction =
                Quaternion.AngleAxis(currentAngle, Vector3.up) * forward;
            vertices[index + 1] = transform.InverseTransformPoint(
                center + direction * radius);
            colors[index + 1] = fillColor;
            if (index >= arcSegments)
                continue;
            int triangle = index * 3;
            triangles[triangle] = 0;
            triangles[triangle + 1] = index + 1;
            triangles[triangle + 2] = index + 2;
        }
        sectorFillMesh.Clear();
        sectorFillMesh.vertices = vertices;
        sectorFillMesh.colors = colors;
        sectorFillMesh.triangles = triangles;
        sectorFillMesh.RecalculateBounds();
        sectorFillRenderer.enabled = true;
    }

    public void Hide()
    {
        if (outer != null) outer.enabled = false;
        if (inner != null) inner.enabled = false;
        if (sectorFillRenderer != null) sectorFillRenderer.enabled = false;
    }

    void EnsureRenderers()
    {
        if (outer != null)
            return;
        outer = CreateRenderer(gameObject);
        GameObject child = new("Inner Ring") { hideFlags = HideFlags.DontSave };
        child.transform.SetParent(transform, false);
        inner = CreateRenderer(child);

        GameObject fill = new("Sector Fill") { hideFlags = HideFlags.DontSave };
        fill.transform.SetParent(transform, false);
        MeshFilter filter = fill.AddComponent<MeshFilter>();
        sectorFillMesh = new Mesh
        {
            name = "SevarogSectorTelegraph_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        filter.sharedMesh = sectorFillMesh;
        sectorFillRenderer = fill.AddComponent<MeshRenderer>();
        sectorFillRenderer.hideFlags = HideFlags.DontSave;
        sectorFillRenderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        sectorFillRenderer.receiveShadows = false;
        sectorFillRenderer.sortingOrder = short.MaxValue - 1;
        sectorFillRenderer.sharedMaterial = GetMaterial();
        sectorFillRenderer.enabled = false;
    }

    static LineRenderer CreateRenderer(GameObject host)
    {
        LineRenderer line = host.AddComponent<LineRenderer>();
        line.hideFlags = HideFlags.DontSave;
        line.useWorldSpace = true;
        line.loop = true;
        line.positionCount = Segments;
        line.widthMultiplier = 0.11f;
        line.numCornerVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sortingOrder = short.MaxValue;
        line.sharedMaterial = GetMaterial();
        return line;
    }

    static void DrawRing(LineRenderer line, Vector3 center, float radius)
    {
        for (int index = 0; index < Segments; index++)
        {
            float angle = index * Mathf.PI * 2f / Segments;
            line.SetPosition(index, center +
                new Vector3(Mathf.Cos(angle) * radius, 0f,
                    Mathf.Sin(angle) * radius));
        }
    }

    void BuildRingFill(Vector3 center, float innerRadius, float outerRadius,
        Color color)
    {
        float innerValue = Mathf.Max(0f, innerRadius);
        float outerValue = Mathf.Max(innerValue + 0.05f, outerRadius);
        Vector3[] vertices = new Vector3[(Segments + 1) * 2];
        Color[] colors = new Color[vertices.Length];
        int[] triangles = new int[Segments * 6];
        for (int index = 0; index <= Segments; index++)
        {
            float angle = index * Mathf.PI * 2f / Segments;
            Vector3 direction = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            int vertex = index * 2;
            vertices[vertex] = transform.InverseTransformPoint(
                center + direction * innerValue);
            vertices[vertex + 1] = transform.InverseTransformPoint(
                center + direction * outerValue);
            colors[vertex] = color;
            colors[vertex + 1] = color;
            if (index >= Segments)
                continue;
            int triangle = index * 6;
            triangles[triangle] = vertex;
            triangles[triangle + 1] = vertex + 1;
            triangles[triangle + 2] = vertex + 2;
            triangles[triangle + 3] = vertex + 1;
            triangles[triangle + 4] = vertex + 3;
            triangles[triangle + 5] = vertex + 2;
        }
        sectorFillMesh.Clear();
        sectorFillMesh.vertices = vertices;
        sectorFillMesh.colors = colors;
        sectorFillMesh.triangles = triangles;
        sectorFillMesh.RecalculateBounds();
    }

    static void SetColor(LineRenderer line, Color color)
    {
        line.startColor = color;
        line.endColor = color;
    }

    static Material GetMaterial()
    {
        if (sharedMaterial != null)
            return sharedMaterial;
        Shader shader = Shader.Find("Sprites/Default") ??
            Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            return null;
        sharedMaterial = new Material(shader)
        {
            name = "SevarogAreaTelegraph_Shared",
            hideFlags = HideFlags.DontSave,
        };
        return sharedMaterial;
    }
}
