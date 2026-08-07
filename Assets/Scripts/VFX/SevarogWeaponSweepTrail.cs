using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Reconstructs Cascade's AnimTrail as a ribbon swept between Weapon_01 and
/// Weapon_02. Each row is sampled from the animated sockets, so the surface
/// follows the hammer's actual path instead of drawing a camera-facing arc.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
[DefaultExecutionOrder(50)]
public sealed class SevarogWeaponSweepTrail : MonoBehaviour
{
    struct Sample
    {
        public Vector3 first;
        public Vector3 second;
        public float time;
    }

    [SerializeField, Min(0.05f)] float lifetime = 0.22f;
    [SerializeField, Min(0.01f)] float tessellationDistance = 0.06f;
    [SerializeField] Material trailMaterial;

    readonly List<Sample> samples = new();
    readonly List<Vector3> vertices = new();
    readonly List<Vector2> uv0 = new();
    readonly List<Vector4> uv1 = new();
    readonly List<Color> colors = new();
    readonly List<int> triangles = new();

    Transform visualRoot;
    Mesh mesh;
    MeshRenderer meshRenderer;
    bool emitting;

    public void Configure(Material material, float sourceLifetime,
        float sourceTessellationDistance)
    {
        trailMaterial = material;
        lifetime = Mathf.Max(0.05f, sourceLifetime);
        tessellationDistance = Mathf.Max(0.01f,
            sourceTessellationDistance);
        meshRenderer = GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = trailMaterial;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.enabled = false;
    }

    public void Bind(Transform ownerVisualRoot)
    {
        visualRoot = ownerVisualRoot;
        Clear();
    }

    public void SetLifetime(float seconds)
    {
        lifetime = Mathf.Max(0.05f, seconds);
    }

    public void SetEmitting(bool active)
    {
        EnsureResources();
        emitting = active;
        if (active)
            Clear();
    }

    void OnDisable()
    {
        emitting = false;
        Clear();
    }

    void LateUpdate()
    {
        EnsureResources();
        float now = Time.time;
        if (emitting && TryReadSockets(out Vector3 first,
                out Vector3 second))
        {
            bool add = samples.Count == 0;
            if (!add)
            {
                Sample previous = samples[samples.Count - 1];
                float distance = Mathf.Max(
                    Vector3.Distance(previous.first, first),
                    Vector3.Distance(previous.second, second));
                add = distance >= tessellationDistance;
            }
            if (add)
            {
                if (samples.Count == 0)
                {
                    samples.Add(new Sample
                    {
                        first = first,
                        second = second,
                        time = now,
                    });
                }
                else
                {
                    Sample previous = samples[samples.Count - 1];
                    float distance = Mathf.Max(
                        Vector3.Distance(previous.first, first),
                        Vector3.Distance(previous.second, second));
                    int subdivisions = Mathf.Clamp(
                        Mathf.CeilToInt(distance / tessellationDistance),
                        1,
                        12);
                    for (int step = 1; step <= subdivisions; step++)
                    {
                        float t = step / (float)subdivisions;
                        samples.Add(new Sample
                        {
                            first = Vector3.Lerp(previous.first, first, t),
                            second = Vector3.Lerp(previous.second, second, t),
                            time = Mathf.Lerp(previous.time, now, t),
                        });
                    }
                }
            }
        }

        float oldest = now - lifetime;
        while (samples.Count > 0 && samples[0].time < oldest)
            samples.RemoveAt(0);
        Rebuild(now);
    }

    bool TryReadSockets(out Vector3 first, out Vector3 second)
    {
        first = second = Vector3.zero;
        return visualRoot != null &&
            SevarogParticleSocketBinding.TryGetWorldSocketPose(
                visualRoot, "Weapon_01", out first, out _) &&
            SevarogParticleSocketBinding.TryGetWorldSocketPose(
                visualRoot, "Weapon_02", out second, out _);
    }

    void Rebuild(float now)
    {
        vertices.Clear();
        uv0.Clear();
        uv1.Clear();
        colors.Clear();
        triangles.Clear();

        int count = samples.Count;
        for (int i = 0; i < count; i++)
        {
            Sample sample = samples[i];
            float age = Mathf.Clamp01((now - sample.time) / lifetime);
            // Cascade's trail material expects U=0 at the live weapon edge
            // and U=1 at the oldest tail. Keep the bright end attached to the
            // hammer and fade only the history behind it.
            float along = count > 1
                ? 1f - i / (float)(count - 1)
                : 0f;
            float alpha = 1f - age;
            Color color = new(0.42f, 1f, 0f, alpha);
            Vector4 dynamic = new(
                Mathf.Lerp(0.5f, 1.5f, age),
                alpha,
                0.1f * age,
                0f);

            vertices.Add(transform.InverseTransformPoint(sample.first));
            vertices.Add(transform.InverseTransformPoint(sample.second));
            uv0.Add(new Vector2(along, 0f));
            uv0.Add(new Vector2(along, 1f));
            uv1.Add(dynamic);
            uv1.Add(dynamic);
            colors.Add(color);
            colors.Add(color);

            if (i == 0)
                continue;
            int row = i * 2;
            triangles.Add(row - 2);
            triangles.Add(row);
            triangles.Add(row - 1);
            triangles.Add(row);
            triangles.Add(row + 1);
            triangles.Add(row - 1);
        }

        mesh.Clear(false);
        if (count >= 2)
        {
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0, true);
            mesh.RecalculateBounds();
        }
        meshRenderer.enabled = count >= 2;
    }

    void Clear()
    {
        samples.Clear();
        if (mesh != null)
            mesh.Clear(false);
        if (meshRenderer != null)
            meshRenderer.enabled = false;
    }

    void EnsureResources()
    {
        meshRenderer ??= GetComponent<MeshRenderer>();
        if (meshRenderer.sharedMaterial == null)
            meshRenderer.sharedMaterial = trailMaterial;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        if (mesh != null)
            return;
        mesh = new Mesh { name = "Sevarog Weapon Sweep Trail" };
        mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    void OnDestroy()
    {
        if (mesh == null)
            return;
        if (Application.isPlaying)
            Destroy(mesh);
        else
            DestroyImmediate(mesh);
    }
}
