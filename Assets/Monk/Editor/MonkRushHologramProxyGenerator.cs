using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Generates skinned, vertex-clustered Monk meshes used only by the RMB
/// hologram. The gameplay model remains untouched and non-readable at runtime.
/// </summary>
public static class MonkRushHologramProxyGenerator
{
    public const string SourceModelPath =
        "Assets/Monk/Models/Default/SKM_Monk.fbx";
    public const string OutputAssetPath =
        "Assets/Resources/VFX/MonkRushLowPolyMeshes.asset";
    public const string ResourcePath = "VFX/MonkRushLowPolyMeshes";
    public const float TargetTriangleRatio = 0.25f;
    public const string ProxySuffix = "_MonkRushLowPoly";

    static readonly int[] CandidateGridResolutions =
    {
        8, 10, 12, 14, 16, 20, 24, 28, 32, 40, 48, 64
    };

    [MenuItem("NAN2026/Monk/Generate Rush Hologram Low-Poly Meshes")]
    public static void Generate()
    {
        ModelImporter importer =
            AssetImporter.GetAtPath(SourceModelPath) as ModelImporter;
        if (importer == null)
        {
            throw new InvalidOperationException(
                $"Monk model importer was not found at {SourceModelPath}.");
        }

        bool restoreReadability = !importer.isReadable;
        try
        {
            if (restoreReadability)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }

            Mesh[] sourceMeshes = AssetDatabase
                .LoadAllAssetsAtPath(SourceModelPath)
                .OfType<Mesh>()
                .Where(mesh =>
                    mesh != null &&
                    mesh.vertexCount > 0 &&
                    mesh.bindposes.Length > 0)
                .ToArray();
            if (sourceMeshes.Length == 0)
            {
                throw new InvalidOperationException(
                    "No skinned mesh was found in the Monk model.");
            }

            List<Mesh> proxies = new(sourceMeshes.Length);
            foreach (Mesh source in sourceMeshes)
                proxies.Add(CreateBestProxy(source));
            string[] proxyNames = proxies.Select(mesh => mesh.name).ToArray();

            string outputFolder = Path.GetDirectoryName(OutputAssetPath);
            if (!AssetDatabase.IsValidFolder(outputFolder))
                CreateFolders(outputFolder);
            if (AssetDatabase.LoadMainAssetAtPath(OutputAssetPath) != null)
                AssetDatabase.DeleteAsset(OutputAssetPath);

            AssetDatabase.CreateAsset(proxies[0], OutputAssetPath);
            for (int index = 1; index < proxies.Count; index++)
                AssetDatabase.AddObjectToAsset(proxies[index], OutputAssetPath);
            for (int index = 0; index < proxies.Count; index++)
            {
                proxies[index].name = proxyNames[index];
                EditorUtility.SetDirty(proxies[index]);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(
                OutputAssetPath,
                ImportAssetOptions.ForceSynchronousImport);

            int sourceVertices = sourceMeshes.Sum(mesh => mesh.vertexCount);
            int proxyVertices = proxies.Sum(mesh => mesh.vertexCount);
            long sourceTriangles = sourceMeshes.Sum(CountTriangles);
            long proxyTriangles = proxies.Sum(CountTriangles);
            Debug.Log(
                "[MonkRushHologramProxyGenerator] Generated " +
                $"{proxies.Count} proxy mesh(es): vertices " +
                $"{sourceVertices:N0} -> {proxyVertices:N0} " +
                $"({Ratio(proxyVertices, sourceVertices):P1}), triangles " +
                $"{sourceTriangles:N0} -> {proxyTriangles:N0} " +
                $"({Ratio(proxyTriangles, sourceTriangles):P1}).");
        }
        finally
        {
            if (restoreReadability)
            {
                importer = AssetImporter.GetAtPath(SourceModelPath)
                    as ModelImporter;
                if (importer != null && importer.isReadable)
                {
                    importer.isReadable = false;
                    importer.SaveAndReimport();
                }
            }
        }
    }

    // Entry point used by a clean batch-mode Unity process.
    public static void GenerateForBatch() => Generate();

    static Mesh CreateBestProxy(Mesh source)
    {
        long sourceTriangleCount = CountTriangles(source);
        long targetTriangleCount = Math.Max(
            1,
            (long)Math.Round(sourceTriangleCount * TargetTriangleRatio));
        Mesh best = null;
        long bestError = long.MaxValue;

        foreach (int resolution in CandidateGridResolutions)
        {
            Mesh candidate = CreateClusteredProxy(source, resolution);
            long candidateTriangles = CountTriangles(candidate);
            long error = Math.Abs(candidateTriangles - targetTriangleCount);
            if (best == null || error < bestError)
            {
                if (best != null)
                    UnityEngine.Object.DestroyImmediate(best);
                best = candidate;
                bestError = error;
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(candidate);
            }
        }

        best.name = source.name + ProxySuffix;
        MeshUtility.Optimize(best);
        return best;
    }

    static Mesh CreateClusteredProxy(Mesh source, int gridResolution)
    {
        Vector3[] sourceVertices = source.vertices;
        Vector3[] sourceNormals = source.normals;
        BoneWeight[] sourceWeights = source.boneWeights;
        Bounds bounds = source.bounds;
        Vector3 minimum = bounds.min;
        Vector3 size = bounds.size;
        size.x = Mathf.Max(size.x, 0.0001f);
        size.y = Mathf.Max(size.y, 0.0001f);
        size.z = Mathf.Max(size.z, 0.0001f);

        Dictionary<ClusterKey, int> clusterIndices = new();
        List<ClusterAccumulator> clusters = new();
        int[] remap = new int[sourceVertices.Length];
        for (int index = 0; index < sourceVertices.Length; index++)
        {
            Vector3 normalized = sourceVertices[index] - minimum;
            int x = Mathf.Clamp(
                Mathf.FloorToInt(normalized.x / size.x * gridResolution),
                0,
                gridResolution - 1);
            int y = Mathf.Clamp(
                Mathf.FloorToInt(normalized.y / size.y * gridResolution),
                0,
                gridResolution - 1);
            int z = Mathf.Clamp(
                Mathf.FloorToInt(normalized.z / size.z * gridResolution),
                0,
                gridResolution - 1);
            BoneWeight weight = sourceWeights.Length == sourceVertices.Length
                ? sourceWeights[index]
                : default;
            ClusterKey key = new(x, y, z, DominantBone(weight));
            if (!clusterIndices.TryGetValue(key, out int clusterIndex))
            {
                clusterIndex = clusters.Count;
                clusterIndices.Add(key, clusterIndex);
                clusters.Add(new ClusterAccumulator(weight));
            }

            Vector3 normal = sourceNormals.Length == sourceVertices.Length
                ? sourceNormals[index]
                : Vector3.up;
            clusters[clusterIndex].Add(sourceVertices[index], normal);
            remap[index] = clusterIndex;
        }

        List<Vector3> vertices = new(clusters.Count);
        List<Vector3> normals = new(clusters.Count);
        BoneWeight[] weights = new BoneWeight[clusters.Count];
        for (int index = 0; index < clusters.Count; index++)
        {
            ClusterAccumulator cluster = clusters[index];
            vertices.Add(cluster.Position / cluster.Count);
            Vector3 normal = cluster.Normal.normalized;
            normals.Add(normal.sqrMagnitude > 0.0001f ? normal : Vector3.up);
            weights[index] = cluster.Weight;
        }

        List<int>[] submeshTriangles = new List<int>[source.subMeshCount];
        for (int submesh = 0; submesh < source.subMeshCount; submesh++)
        {
            int[] sourceTriangles = source.GetTriangles(submesh);
            List<int> triangles = new(sourceTriangles.Length);
            for (int index = 0; index + 2 < sourceTriangles.Length; index += 3)
            {
                int a = remap[sourceTriangles[index]];
                int b = remap[sourceTriangles[index + 1]];
                int c = remap[sourceTriangles[index + 2]];
                if (a == b || b == c || c == a)
                    continue;
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }
            submeshTriangles[submesh] = triangles;
        }

        Mesh result = new()
        {
            name = source.name + ProxySuffix,
            indexFormat = clusters.Count > ushort.MaxValue
                ? IndexFormat.UInt32
                : IndexFormat.UInt16
        };
        result.SetVertices(vertices);
        result.SetNormals(normals);
        result.boneWeights = weights;
        result.bindposes = source.bindposes;
        result.subMeshCount = source.subMeshCount;
        for (int submesh = 0; submesh < submeshTriangles.Length; submesh++)
            result.SetTriangles(submeshTriangles[submesh], submesh, false);
        result.RecalculateBounds();
        return result;
    }

    static int DominantBone(BoneWeight weight)
    {
        int bone = weight.boneIndex0;
        float maximum = weight.weight0;
        if (weight.weight1 > maximum)
        {
            bone = weight.boneIndex1;
            maximum = weight.weight1;
        }
        if (weight.weight2 > maximum)
        {
            bone = weight.boneIndex2;
            maximum = weight.weight2;
        }
        if (weight.weight3 > maximum)
            bone = weight.boneIndex3;
        return bone;
    }

    static long CountTriangles(Mesh mesh)
    {
        long indexCount = 0;
        for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            indexCount += (long)mesh.GetIndexCount(submesh);
        return indexCount / 3;
    }

    static float Ratio(long value, long original) =>
        original > 0 ? (float)value / original : 0f;

    static void CreateFolders(string folderPath)
    {
        string[] segments = folderPath.Replace('\\', '/').Split('/');
        string current = segments[0];
        for (int index = 1; index < segments.Length; index++)
        {
            string next = current + "/" + segments[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, segments[index]);
            current = next;
        }
    }

    readonly struct ClusterKey : IEquatable<ClusterKey>
    {
        readonly int x;
        readonly int y;
        readonly int z;
        readonly int bone;

        public ClusterKey(int x, int y, int z, int bone)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.bone = bone;
        }

        public bool Equals(ClusterKey other) =>
            x == other.x && y == other.y && z == other.z && bone == other.bone;

        public override bool Equals(object value) =>
            value is ClusterKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = x;
                hash = hash * 397 ^ y;
                hash = hash * 397 ^ z;
                hash = hash * 397 ^ bone;
                return hash;
            }
        }
    }

    sealed class ClusterAccumulator
    {
        public ClusterAccumulator(BoneWeight weight)
        {
            Weight = weight;
        }

        public Vector3 Position { get; private set; }
        public Vector3 Normal { get; private set; }
        public int Count { get; private set; }
        public BoneWeight Weight { get; }

        public void Add(Vector3 position, Vector3 normal)
        {
            Position += position;
            Normal += normal;
            Count++;
        }
    }
}
