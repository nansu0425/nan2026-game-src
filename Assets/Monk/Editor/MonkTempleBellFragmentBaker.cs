using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Bakes the authored Temple Bell FBX into spatially grouped fragment meshes.
/// The generated prefab lives under Resources and is consumed by
/// MonkTempleBellShatterVfx at runtime.
/// </summary>
[InitializeOnLoad]
public static class MonkTempleBellFragmentBaker
{
    const string ModelPath =
        "Assets/Monk/Models/Default/SM_TempleBell.fbx";
    const string OutputFolder =
        "Assets/Monk/Resources/VFX/TempleBell/Generated";
    const string PrefabPath =
        OutputFolder + "/MonkTempleBellFragments.prefab";
    const string BakeRequestPath =
        "Library/MonkTempleBellFragmentBake.request";
    const int AngularSectorCount = 4;
    const int VerticalBandCount = 3;

    readonly struct VertexSample
    {
        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly Vector4 Tangent;
        public readonly Vector2 Uv;
        public readonly Color Color;

        public VertexSample(
            Vector3 position,
            Vector3 normal,
            Vector4 tangent,
            Vector2 uv,
            Color color)
        {
            Position = position;
            Normal = normal;
            Tangent = tangent;
            Uv = uv;
            Color = color;
        }
    }

    readonly struct TriangleSample
    {
        public readonly VertexSample A;
        public readonly VertexSample B;
        public readonly VertexSample C;
        public readonly int MaterialIndex;
        public Vector3 Center =>
            (A.Position + B.Position + C.Position) / 3f;

        public TriangleSample(
            VertexSample a,
            VertexSample b,
            VertexSample c,
            int materialIndex)
        {
            A = a;
            B = b;
            C = c;
            MaterialIndex = materialIndex;
        }
    }

    readonly struct PositionKey : IEquatable<PositionKey>,
        IComparable<PositionKey>
    {
        const float Precision = 10000f;
        readonly int x;
        readonly int y;
        readonly int z;

        public PositionKey(Vector3 position)
        {
            x = Mathf.RoundToInt(position.x * Precision);
            y = Mathf.RoundToInt(position.y * Precision);
            z = Mathf.RoundToInt(position.z * Precision);
        }

        public int CompareTo(PositionKey other)
        {
            int xComparison = x.CompareTo(other.x);
            if (xComparison != 0)
                return xComparison;
            int yComparison = y.CompareTo(other.y);
            return yComparison != 0 ? yComparison : z.CompareTo(other.z);
        }

        public bool Equals(PositionKey other) =>
            x == other.x && y == other.y && z == other.z;

        public override bool Equals(object obj) =>
            obj is PositionKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(x, y, z);
    }

    readonly struct EdgeKey : IEquatable<EdgeKey>
    {
        readonly PositionKey first;
        readonly PositionKey second;

        public EdgeKey(Vector3 a, Vector3 b)
        {
            PositionKey aKey = new(a);
            PositionKey bKey = new(b);
            if (aKey.CompareTo(bKey) <= 0)
            {
                first = aKey;
                second = bKey;
            }
            else
            {
                first = bKey;
                second = aKey;
            }
        }

        public bool Equals(EdgeKey other) =>
            first.Equals(other.first) && second.Equals(other.second);

        public override bool Equals(object obj) =>
            obj is EdgeKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(first, second);
    }

    readonly struct BoundaryEdge
    {
        public readonly VertexSample A;
        public readonly VertexSample B;

        public BoundaryEdge(VertexSample a, VertexSample b)
        {
            A = a;
            B = b;
        }
    }

    sealed class MeshBuildData
    {
        public readonly List<Vector3> Positions = new();
        public readonly List<Vector3> Normals = new();
        public readonly List<Vector4> Tangents = new();
        public readonly List<Vector2> Uvs = new();
        public readonly List<Color> Colors = new();
        public readonly List<int>[] SubmeshTriangles;

        public MeshBuildData(int materialCount)
        {
            SubmeshTriangles = new List<int>[Mathf.Max(1, materialCount)];
            for (int index = 0; index < SubmeshTriangles.Length; index++)
                SubmeshTriangles[index] = new List<int>();
        }

        public void AddTriangle(
            VertexSample a,
            VertexSample b,
            VertexSample c,
            int materialIndex,
            Vector3 fragmentCenter)
        {
            int safeMaterialIndex = Mathf.Clamp(
                materialIndex,
                0,
                SubmeshTriangles.Length - 1);
            int start = Positions.Count;
            AddVertex(a, fragmentCenter);
            AddVertex(b, fragmentCenter);
            AddVertex(c, fragmentCenter);
            SubmeshTriangles[safeMaterialIndex].Add(start);
            SubmeshTriangles[safeMaterialIndex].Add(start + 1);
            SubmeshTriangles[safeMaterialIndex].Add(start + 2);
        }

        void AddVertex(VertexSample sample, Vector3 fragmentCenter)
        {
            Positions.Add(sample.Position - fragmentCenter);
            Normals.Add(sample.Normal);
            Tangents.Add(sample.Tangent);
            Uvs.Add(sample.Uv);
            Colors.Add(sample.Color);
        }
    }

    static MonkTempleBellFragmentBaker()
    {
        EditorApplication.delayCall += ProcessBakeRequest;
    }

    [MenuItem("NAN2026/VFX/Bake Monk Temple Bell Fragments")]
    public static void Bake()
    {
        ModelImporter importer =
            AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException(
                "Temple Bell ModelImporter was not found at " + ModelPath);

        bool wasReadable = importer.isReadable;
        try
        {
            if (!wasReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }

            BakeReadableModel();
        }
        finally
        {
            importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            if (importer != null && importer.isReadable != wasReadable)
            {
                importer.isReadable = wasReadable;
                importer.SaveAndReimport();
            }
        }
    }

    static void ProcessBakeRequest()
    {
        if (!File.Exists(BakeRequestPath) || EditorApplication.isPlaying)
            return;

        File.Delete(BakeRequestPath);
        try
        {
            Bake();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    static void BakeReadableModel()
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(
            ModelPath);
        if (model == null)
            throw new InvalidOperationException(
                "Temple Bell model asset could not be loaded.");

        GameObject sourceInstance = null;
        GameObject fragmentRoot = null;
        try
        {
            sourceInstance = PrefabUtility.InstantiatePrefab(model) as GameObject;
            if (sourceInstance == null)
                throw new InvalidOperationException(
                    "Temple Bell model could not be instantiated for baking.");
            sourceInstance.hideFlags = HideFlags.HideAndDontSave;
            sourceInstance.transform.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.identity);

            List<Material> materials = new();
            List<TriangleSample> triangles = GatherTriangles(
                sourceInstance,
                materials,
                out Bounds modelBounds);
            if (triangles.Count == 0)
                throw new InvalidOperationException(
                    "Temple Bell model did not contain any mesh triangles.");
            if (materials.Count == 0)
                materials.Add(null);

            List<TriangleSample>[] clusters = PartitionTriangles(
                triangles,
                modelBounds);

            if (AssetDatabase.IsValidFolder(OutputFolder))
                AssetDatabase.DeleteAsset(OutputFolder);
            EnsureAssetFolder(OutputFolder);

            fragmentRoot = new GameObject("MonkTempleBellFragments")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };

            int createdCount = 0;
            for (int clusterIndex = 0;
                clusterIndex < clusters.Length;
                clusterIndex++)
            {
                if (clusters[clusterIndex].Count == 0)
                    continue;

                CreateFragment(
                    fragmentRoot.transform,
                    clusters[clusterIndex],
                    materials,
                    createdCount);
                createdCount++;
            }

            if (createdCount < 6)
                throw new InvalidOperationException(
                    "Temple Bell fracture produced too few mesh pieces.");

            fragmentRoot.hideFlags = HideFlags.None;
            PrefabUtility.SaveAsPrefabAsset(fragmentRoot, PrefabPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                $"[MonkTempleBellFragmentBaker] Baked {createdCount} " +
                $"Temple Bell fragments to {PrefabPath}.");
        }
        finally
        {
            if (sourceInstance != null)
                UnityEngine.Object.DestroyImmediate(sourceInstance);
            if (fragmentRoot != null)
                UnityEngine.Object.DestroyImmediate(fragmentRoot);
        }
    }

    static List<TriangleSample> GatherTriangles(
        GameObject sourceRoot,
        List<Material> materials,
        out Bounds modelBounds)
    {
        List<TriangleSample> triangles = new();
        modelBounds = default;
        bool hasBounds = false;
        MeshFilter[] filters =
            sourceRoot.GetComponentsInChildren<MeshFilter>(true);
        Matrix4x4 rootWorldToLocal =
            sourceRoot.transform.worldToLocalMatrix;

        for (int filterIndex = 0;
            filterIndex < filters.Length;
            filterIndex++)
        {
            MeshFilter filter = filters[filterIndex];
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            MeshRenderer renderer = filter != null
                ? filter.GetComponent<MeshRenderer>()
                : null;
            if (mesh == null || renderer == null)
                continue;

            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            Vector2[] uvs = mesh.uv;
            Color[] colors = mesh.colors;
            Matrix4x4 toRoot =
                rootWorldToLocal * filter.transform.localToWorldMatrix;
            Material[] rendererMaterials = renderer.sharedMaterials;

            for (int submeshIndex = 0;
                submeshIndex < mesh.subMeshCount;
                submeshIndex++)
            {
                Material material = rendererMaterials.Length > 0
                    ? rendererMaterials[
                        Mathf.Min(submeshIndex, rendererMaterials.Length - 1)]
                    : null;
                int materialIndex = FindOrAddMaterial(materials, material);
                int[] sourceIndices = mesh.GetTriangles(submeshIndex);
                for (int triangleIndex = 0;
                    triangleIndex + 2 < sourceIndices.Length;
                    triangleIndex += 3)
                {
                    int aIndex = sourceIndices[triangleIndex];
                    int bIndex = sourceIndices[triangleIndex + 1];
                    int cIndex = sourceIndices[triangleIndex + 2];
                    Vector3 faceNormal = Vector3.Cross(
                        vertices[bIndex] - vertices[aIndex],
                        vertices[cIndex] - vertices[aIndex]).normalized;
                    VertexSample a = TransformVertex(
                        aIndex,
                        vertices,
                        normals,
                        tangents,
                        uvs,
                        colors,
                        faceNormal,
                        toRoot);
                    VertexSample b = TransformVertex(
                        bIndex,
                        vertices,
                        normals,
                        tangents,
                        uvs,
                        colors,
                        faceNormal,
                        toRoot);
                    VertexSample c = TransformVertex(
                        cIndex,
                        vertices,
                        normals,
                        tangents,
                        uvs,
                        colors,
                        faceNormal,
                        toRoot);
                    TriangleSample triangle = new(
                        a,
                        b,
                        c,
                        materialIndex);
                    triangles.Add(triangle);

                    if (!hasBounds)
                    {
                        modelBounds = new Bounds(a.Position, Vector3.zero);
                        hasBounds = true;
                    }
                    modelBounds.Encapsulate(a.Position);
                    modelBounds.Encapsulate(b.Position);
                    modelBounds.Encapsulate(c.Position);
                }
            }
        }

        return triangles;
    }

    static VertexSample TransformVertex(
        int index,
        Vector3[] vertices,
        Vector3[] normals,
        Vector4[] tangents,
        Vector2[] uvs,
        Color[] colors,
        Vector3 fallbackNormal,
        Matrix4x4 toRoot)
    {
        Vector3 normal = normals.Length == vertices.Length
            ? normals[index]
            : fallbackNormal;
        Vector4 tangent = tangents.Length == vertices.Length
            ? tangents[index]
            : new Vector4(1f, 0f, 0f, 1f);
        Vector3 transformedTangent = toRoot.MultiplyVector(
            new Vector3(tangent.x, tangent.y, tangent.z)).normalized;
        return new VertexSample(
            toRoot.MultiplyPoint3x4(vertices[index]),
            toRoot.MultiplyVector(normal).normalized,
            new Vector4(
                transformedTangent.x,
                transformedTangent.y,
                transformedTangent.z,
                tangent.w),
            uvs.Length == vertices.Length ? uvs[index] : Vector2.zero,
            colors.Length == vertices.Length ? colors[index] : Color.white);
    }

    static List<TriangleSample>[] PartitionTriangles(
        List<TriangleSample> triangles,
        Bounds bounds)
    {
        int clusterCount = AngularSectorCount * VerticalBandCount;
        List<TriangleSample>[] clusters =
            new List<TriangleSample>[clusterCount];
        for (int index = 0; index < clusters.Length; index++)
            clusters[index] = new List<TriangleSample>();

        float minimumY = bounds.min.y;
        float maximumY = bounds.max.y;
        for (int index = 0; index < triangles.Count; index++)
        {
            TriangleSample triangle = triangles[index];
            Vector3 offset = triangle.Center - bounds.center;
            float normalizedHeight = Mathf.InverseLerp(
                minimumY,
                maximumY,
                triangle.Center.y);
            float angle = Mathf.Atan2(offset.z, offset.x);
            angle += Mathf.Sin(normalizedHeight * 9.7f + angle * 2.1f) *
                0.13f;
            float sectorPosition = Mathf.Repeat(
                angle / (Mathf.PI * 2f),
                1f) * AngularSectorCount;
            int sector = Mathf.Clamp(
                Mathf.FloorToInt(sectorPosition),
                0,
                AngularSectorCount - 1);

            float lowerCut = 0.34f + Mathf.Sin(angle * 3f) * 0.045f;
            float upperCut = 0.69f + Mathf.Cos(angle * 2.5f) * 0.04f;
            int band = normalizedHeight < lowerCut
                ? 0
                : normalizedHeight < upperCut
                    ? 1
                    : 2;
            clusters[band * AngularSectorCount + sector].Add(triangle);
        }
        return clusters;
    }

    static void CreateFragment(
        Transform parent,
        List<TriangleSample> triangles,
        List<Material> materials,
        int fragmentIndex)
    {
        Vector3 center = Vector3.zero;
        for (int index = 0; index < triangles.Count; index++)
            center += triangles[index].Center;
        center /= Mathf.Max(1, triangles.Count);

        MeshBuildData meshData = new(materials.Count);
        Dictionary<EdgeKey, BoundaryEdge> boundaryEdges = new();
        for (int index = 0; index < triangles.Count; index++)
        {
            TriangleSample triangle = triangles[index];
            meshData.AddTriangle(
                triangle.A,
                triangle.B,
                triangle.C,
                triangle.MaterialIndex,
                center);
            ToggleBoundaryEdge(boundaryEdges, triangle.A, triangle.B);
            ToggleBoundaryEdge(boundaryEdges, triangle.B, triangle.C);
            ToggleBoundaryEdge(boundaryEdges, triangle.C, triangle.A);
        }

        foreach (BoundaryEdge edge in boundaryEdges.Values)
            AddDoubleSidedCap(meshData, edge, center);

        Mesh mesh = new()
        {
            name = $"SM_TempleBell_Fragment_{fragmentIndex:00}",
            indexFormat = meshData.Positions.Count > 65535
                ? IndexFormat.UInt32
                : IndexFormat.UInt16,
        };
        mesh.SetVertices(meshData.Positions);
        mesh.SetNormals(meshData.Normals);
        mesh.SetTangents(meshData.Tangents);
        mesh.SetUVs(0, meshData.Uvs);
        mesh.SetColors(meshData.Colors);
        mesh.subMeshCount = meshData.SubmeshTriangles.Length;
        for (int submeshIndex = 0;
            submeshIndex < meshData.SubmeshTriangles.Length;
            submeshIndex++)
        {
            mesh.SetTriangles(
                meshData.SubmeshTriangles[submeshIndex],
                submeshIndex,
                false);
        }
        mesh.RecalculateBounds();

        string meshPath =
            $"{OutputFolder}/{mesh.name}.asset";
        AssetDatabase.CreateAsset(mesh, meshPath);

        GameObject fragmentObject = new(
            $"BellFragment_{fragmentIndex:00}");
        fragmentObject.transform.SetParent(parent, false);
        fragmentObject.transform.localPosition = center;
        MeshFilter filter = fragmentObject.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        MeshRenderer renderer = fragmentObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials.ToArray();
        renderer.shadowCastingMode = ShadowCastingMode.On;
        renderer.receiveShadows = true;
        renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
    }

    static void ToggleBoundaryEdge(
        Dictionary<EdgeKey, BoundaryEdge> boundaryEdges,
        VertexSample a,
        VertexSample b)
    {
        EdgeKey key = new(a.Position, b.Position);
        if (!boundaryEdges.Remove(key))
            boundaryEdges.Add(key, new BoundaryEdge(a, b));
    }

    static void AddDoubleSidedCap(
        MeshBuildData meshData,
        BoundaryEdge edge,
        Vector3 center)
    {
        Vector3 edgeDirection = edge.B.Position - edge.A.Position;
        Vector3 toCenter = center - edge.A.Position;
        Vector3 normal = Vector3.Cross(edgeDirection, toCenter).normalized;
        if (normal.sqrMagnitude <= 0.0001f)
            return;

        Vector3 tangentDirection = edgeDirection.normalized;
        VertexSample aFront = CreateCapVertex(edge.A.Position, normal, tangentDirection);
        VertexSample bFront = CreateCapVertex(edge.B.Position, normal, tangentDirection);
        VertexSample centerFront = CreateCapVertex(center, normal, tangentDirection);
        meshData.AddTriangle(aFront, bFront, centerFront, 0, center);

        VertexSample aBack = CreateCapVertex(edge.A.Position, -normal, tangentDirection);
        VertexSample bBack = CreateCapVertex(edge.B.Position, -normal, tangentDirection);
        VertexSample centerBack = CreateCapVertex(center, -normal, tangentDirection);
        meshData.AddTriangle(bBack, aBack, centerBack, 0, center);
    }

    static VertexSample CreateCapVertex(
        Vector3 position,
        Vector3 normal,
        Vector3 tangent)
    {
        return new VertexSample(
            position,
            normal,
            new Vector4(tangent.x, tangent.y, tangent.z, 1f),
            new Vector2(position.x, position.y) * 0.35f,
            new Color(0.62f, 0.47f, 0.2f, 1f));
    }

    static int FindOrAddMaterial(
        List<Material> materials,
        Material material)
    {
        int index = materials.IndexOf(material);
        if (index >= 0)
            return index;
        materials.Add(material);
        return materials.Count - 1;
    }

    static void EnsureAssetFolder(string folderPath)
    {
        string normalized = folderPath.Replace('\\', '/');
        string[] parts = normalized.Split('/');
        string current = parts[0];
        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }
}
