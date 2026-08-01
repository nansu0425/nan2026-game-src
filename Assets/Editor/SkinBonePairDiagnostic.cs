using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Diagnoses *which bones* a broken skin binding is tearing between, and how much
/// of the rig's fingers carry weight at all.
///
/// StandardSkeletonGate already poses a candidate and reports edge stretch as
/// p99 / max / "edges over 3x". Those three numbers proved insufficient twice:
///
///   * CHARACTER_PIPELINE.md 4-3-5 -- the monk pilot measured p99 1.46 against a
///     2.0 limit and passed the gate while body cloth was bound to `thumb_02_r`
///     and flew sideways on every clip. p99 reads the whole distribution; that
///     damage is a few hundred edges in one place.
///   * CHARACTER_PIPELINE.md 4-3-2 -- the bone-pair table that finally identified
///     the cause was measured once, by hand, and left no tool behind. There is no
///     way to hold a new skinning method to the same standard.
///
/// So this reports the pairs, not a scalar. Two properties matter for that to be
/// worth anything.
///
/// SKELETON-AGNOSTIC. The point of the measurement is to compare skinning methods
/// *across* skeletons -- UE mannequin weight transfer against a generation tool's
/// auto-rig -- so nothing here may assume the standard 89 bones. Bone roles are
/// read from the hierarchy the candidate actually carries: fingers by name
/// pattern, "far apart" by hops through the bone tree. The one number that cannot
/// survive the move is "N of 38 finger bones" (4-3-4), because the denominator is
/// a property of the mannequin; it is reported as a ratio instead.
///
/// FAILS LOUD WHEN THE CLIP DOES NOT BIND. Generic clips bind to transform paths,
/// so feeding a mannequin clip to a differently-rigged mesh moves nothing at all
/// and every edge measures exactly 1.0 -- which reads as a flawless result. That
/// is the same silent failure rule 9 exists to prevent, and it would make this
/// tool report a broken auto-rig as perfect. The bind check below runs first and
/// aborts.
///
/// Reading the report: an over-stretched edge whose two ends share a bone is a
/// *shape* problem (a sleeve cuff or hem standing off the body cannot fold, 3-2).
/// An edge whose ends sit on bones far apart in the hierarchy is a *weight*
/// problem. Keeping them in separate columns is what 4-3-2 needed and did not have.
/// </summary>
public static class SkinBonePairDiagnostic
{
    /// <summary>
    /// Edge stretch past which an edge is recorded. Matches the "over 3x" count
    /// StandardSkeletonGate already warns on and the threshold 4-3-2 measured at,
    /// so numbers from the two tools line up.
    /// </summary>
    const float StretchThreshold = 3.0f;

    /// <summary>
    /// Poses sampled across the clip, evenly, endpoints included. 21 matches the
    /// sampling 4-3-2 used, so its table is reproducible here.
    /// </summary>
    const int SampleCount = 21;

    /// <summary>
    /// Hops through the bone tree past which a pair of bones sharing a triangle is
    /// called suspicious. A chain neighbour is 1 and two children of one joint are
    /// 2, so ordinary deformation stays well under this; `spine_04` to
    /// `upperarm_twist_01_r` is 4 and `pelvis` to `thumb_02_r` is 8.
    ///
    /// Hops alone cannot be the whole verdict: two fingers on one hand are also 4
    /// apart and webbing between them is legitimate. The report prints the lowest
    /// common ancestor next to the hop count for exactly that -- a pair meeting at
    /// `hand_r` is local, a pair meeting at `root` crosses the body.
    /// </summary>
    const int SuspiciousHops = 4;

    /// <summary>
    /// Weight below which a bone is treated as not driving a vertex. Import
    /// normalisation leaves dust well under this.
    /// </summary>
    const float WeightEpsilon = 1e-4f;

    /// <summary>
    /// If the largest edge stretch anywhere is below this, nothing moved. A real
    /// pose clears it by a wide margin -- the warrior, the least deformed asset in
    /// the project, measures 1.15 at p99.
    ///
    /// This is the weaker of the two bind checks and it is not sufficient on its
    /// own. Measured on the skeleton knight (Auto-Rig Pro rig, ASSET_PIPELINE item
    /// 16) posed with a mannequin clip: exactly 1 of the clip's 89 paths matched --
    /// `root` -- which dragged 52 descendants a metre sideways as a block and put
    /// max stretch at 3.6. Motion alone therefore reads as "bound" on a mesh the
    /// clip cannot drive. See <see cref="MinAnimatedWeightedBones"/>.
    /// </summary>
    const float BoundIfMaxStretchAbove = 1.02f;

    /// <summary>
    /// Share of the bones actually carrying weight that the clip must address
    /// before the measurement means anything. This is the question the motion
    /// check only approximates: not "did anything move" but "do the bones this
    /// skin hangs off move". Below this the run is aborted rather than reported.
    /// </summary>
    const float MinAnimatedWeightedBones = 0.5f;

    /// <summary>
    /// Fallback clip, used when the selection does not include one. Any clip that
    /// moves every limb will do; this is the one StandardSkeletonGate poses with,
    /// which keeps the two tools comparable by default.
    /// </summary>
    const string DefaultClipName = "Anim_DKM_Walk_Fwd";

    /// <summary>
    /// Bind-pose triangle edge length, in metres, past which the mesh is called
    /// torn before anything poses it.
    ///
    /// This check exists because everything else here -- and StandardSkeletonGate's
    /// hard failure 4 -- measures stretch *relative to bind*, which makes damage
    /// baked into the bind pose invisible by construction: a 40 cm edge that stays
    /// 40 cm scores a ratio of 1.0, the same as a healthy one. Measured on the monk
    /// pilot, where `pose_fit` dragged waist cloth out to the hand: the donor's
    /// longest edge is 3.0 cm, monk v2 (never pose-fitted) has one edge over 15 cm,
    /// and monk v3 has 301 -- spanning `pelvis`|`thumb_02_r` and
    /// `lowerarm_twist_01_r`|`thigh_twist_01_r`, the exact pairs CHARACTER_PIPELINE
    /// 4-3-2 attributed to the weight transfer. They were in the mesh already.
    ///
    /// 15 cm is chosen to sit well clear of both healthy meshes and well under the
    /// defect; no triangle on a 1.8 m character has an honest reason to be this long.
    /// </summary>
    const float BindEdgeLimitMetres = 0.15f;

    /// <summary>Name fragments that identify a finger bone, lower-cased.</summary>
    static readonly string[] FingerTokens =
        { "thumb", "index", "middle", "ring", "pinky", "little", "finger" };

    // ---------------------------------------------------------------- results

    public sealed class BonePair
    {
        public string A;
        public string B;

        /// <summary>Distinct edges that exceed the threshold at any sampled pose.</summary>
        public int Edges;

        /// <summary>
        /// Sum over poses of the edges exceeding the threshold at that pose. Scales
        /// with SampleCount, so <see cref="Edges"/> is the stabler figure -- this
        /// exists because the CHARACTER_PIPELINE 4-3-2 table is in these units and
        /// would otherwise look like a different measurement. (Confirmed against
        /// that table: `spine_04|upperarm_twist_01_r` reads 1,130 there and 1,130
        /// here, against 83 distinct edges.)
        /// </summary>
        public int FrameHits;

        public float WorstStretch;
        public int Hops;
        public string CommonAncestor;
        public bool SameBone => A == B;
        public bool Suspicious => !SameBone && Hops >= SuspiciousHops;
    }

    public sealed class Result
    {
        public string Subject;
        public string ClipName;
        public bool ClipBound;
        public int Vertices;
        public int Edges;
        public float MaxStretch;
        public float P99Stretch;
        public int EdgesOverThreshold;
        public int BonesInRig;
        public int BonesWithWeight;
        public int WeightedBonesAnimated;
        public int ClipPaths;
        public int ClipPathsPresent;
        public int FingerBonesInRig;
        public int FingerBonesWithWeight;
        public readonly List<string> FingerBonesWithoutWeight = new List<string>();
        public readonly List<BonePair> Pairs = new List<BonePair>();

        /// <summary>Edges already longer than the limit before anything poses the mesh.</summary>
        public int BindLongEdges;
        public float BindMaxEdge;
        public readonly List<BonePair> BindPairs = new List<BonePair>();

        public IEnumerable<BonePair> Suspicious => Pairs.Where(p => p.Suspicious);
        public IEnumerable<BonePair> SameBone => Pairs.Where(p => p.SameBone);

        public float FingerCoverage =>
            FingerBonesInRig == 0 ? 0f : (float)FingerBonesWithWeight / FingerBonesInRig;

        /// <summary>Share of weight-carrying bones the clip actually drives.</summary>
        public float DrivenCoverage =>
            BonesWithWeight == 0 ? 0f : (float)WeightedBonesAnimated / BonesWithWeight;
    }

    // ------------------------------------------------------------------- menu

    [MenuItem("NAN2026/Characters/Diagnose Skin Weights", true)]
    static bool DiagnoseEnabled() => Selection.gameObjects.Length > 0;

    [MenuItem("NAN2026/Characters/Diagnose Skin Weights")]
    static void DiagnoseSelection()
    {
        var clip = Selection.objects.OfType<AnimationClip>().FirstOrDefault() ?? FindClip(DefaultClipName);
        if (clip == null)
        {
            Debug.LogError("[SkinDiag] No clip. Select one alongside the model, or keep a clip " +
                           "named '" + DefaultClipName + "' in the project.");
            return;
        }

        var targets = Selection.gameObjects;
        if (targets.Length == 0)
        {
            Debug.LogWarning("[SkinDiag] Select a model or prefab in the Project window first.");
            return;
        }

        foreach (var go in targets)
        {
            var r = Run(go, clip);
            if (r != null) Report(r);
        }
    }

    // -------------------------------------------------------------- measuring

    /// <summary>
    /// Pose <paramref name="candidate"/> with <paramref name="clip"/> and report
    /// which bone pairs its over-stretched edges span. Null if it could not be
    /// posed at all.
    /// </summary>
    public static Result Run(GameObject candidate, AnimationClip clip)
    {
        var r = new Result
        {
            Subject = candidate != null ? candidate.name : "<null>",
            ClipName = clip != null ? clip.name : "<null>",
        };
        if (candidate == null || clip == null) return null;

        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        try
        {
            var go = PrefabUtility.InstantiatePrefab(candidate, scene) as GameObject
                     ?? Object.Instantiate(candidate);
            if (go == null)
            {
                Debug.LogError("[SkinDiag] Could not instantiate " + r.Subject + ".");
                return null;
            }
            if (go.scene != scene)
                UnityEditor.SceneManagement.EditorSceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;

            var skins = go.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                          .Where(s => s.sharedMesh != null)
                          .ToArray();
            if (skins.Length == 0)
            {
                Debug.LogError("[SkinDiag] " + r.Subject + " has no SkinnedMeshRenderer.");
                return null;
            }

            var parts = skins.Select(Part.From).Where(p => p != null).ToArray();
            if (parts.Length == 0)
            {
                Debug.LogError("[SkinDiag] " + r.Subject + " carries no readable skin weights.");
                return null;
            }

            CollectRigFacts(go, clip, parts, r);

            // Bake bind first and judge the mesh on its own before involving a
            // clip. Skinning cannot be blamed for geometry that is already torn.
            foreach (var p in parts)
                p.BindVerts = Bake(p.Renderer);
            MeasureBindPose(parts, r);

            // Stop before measuring rather than after. Numbers taken from a mesh
            // the clip cannot drive are not weak evidence, they are evidence of
            // the wrong thing -- an unbound skin reports a flawless one.
            if (r.DrivenCoverage >= MinAnimatedWeightedBones)
                MeasureStretch(go, clip, parts, r);

            Object.DestroyImmediate(go);
            return r;
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    /// <summary>One SkinnedMeshRenderer, reduced to what the measurement needs.</summary>
    sealed class Part
    {
        public SkinnedMeshRenderer Renderer;
        public Transform[] Bones;
        public int[] DominantBone;      // per vertex, -1 when unweighted
        public float[] BoneMaxWeight;   // per bone, largest weight it holds anywhere
        public int[] EdgeA;
        public int[] EdgeB;
        public Vector3[] BindVerts;

        public static Part From(SkinnedMeshRenderer smr)
        {
            var mesh = smr.sharedMesh;
            var bones = smr.bones;
            if (bones == null || bones.Length == 0) return null;

            var p = new Part { Renderer = smr, Bones = bones };
            p.BoneMaxWeight = new float[bones.Length];

            // GetAllBoneWeights, not the four-influence BoneWeight[] view: the
            // latter silently drops influences past four, and whether a finger
            // bone holds *any* weight is exactly what is being counted.
            NativeArray<byte> perVertex;
            NativeArray<BoneWeight1> weights;
            try
            {
                perVertex = mesh.GetBonesPerVertex();
                weights = mesh.GetAllBoneWeights();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[SkinDiag] Skin weights unreadable on '" + mesh.name + "': " + e.Message);
                return null;
            }
            if (!perVertex.IsCreated || perVertex.Length == 0) return null;

            p.DominantBone = new int[perVertex.Length];
            int cursor = 0;
            for (int v = 0; v < perVertex.Length; v++)
            {
                int count = perVertex[v];
                int best = -1;
                float bestW = WeightEpsilon;
                for (int k = 0; k < count; k++)
                {
                    var w = weights[cursor + k];
                    if (w.boneIndex >= 0 && w.boneIndex < p.BoneMaxWeight.Length &&
                        w.weight > p.BoneMaxWeight[w.boneIndex])
                        p.BoneMaxWeight[w.boneIndex] = w.weight;
                    if (w.weight > bestW) { bestW = w.weight; best = w.boneIndex; }
                }
                p.DominantBone[v] = best;
                cursor += count;
            }

            var tris = mesh.triangles;
            var seen = new HashSet<long>();
            var a = new List<int>(tris.Length);
            var b = new List<int>(tris.Length);
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                AddEdge(seen, a, b, tris[i], tris[i + 1]);
                AddEdge(seen, a, b, tris[i + 1], tris[i + 2]);
                AddEdge(seen, a, b, tris[i + 2], tris[i]);
            }
            p.EdgeA = a.ToArray();
            p.EdgeB = b.ToArray();
            return p;
        }

        static void AddEdge(HashSet<long> seen, List<int> a, List<int> b, int i, int j)
        {
            if (i == j) return;
            int lo = i < j ? i : j, hi = i < j ? j : i;
            if (!seen.Add(((long)lo << 32) | (uint)hi)) return;
            a.Add(lo);
            b.Add(hi);
        }

        public string BoneName(int index) =>
            index >= 0 && index < Bones.Length && Bones[index] != null
                ? Bones[index].name
                : "<none>";
    }

    static void CollectRigFacts(GameObject root, AnimationClip clip, Part[] parts, Result r)
    {
        // Paths, not names: Generic clips address transform paths, so a bone with
        // the right name at the wrong depth is not driven either.
        var animated = new HashSet<string>();
        foreach (var b in AnimationUtility.GetCurveBindings(clip)) animated.Add(b.path);
        r.ClipPaths = animated.Count;

        // Union across renderers: the warrior is 14 pieces and each binds only the
        // bones it needs, so per-renderer counts would understate the rig.
        var withWeight = new HashSet<string>();
        var inRig = new HashSet<string>();
        var driven = new HashSet<string>();

        foreach (var p in parts)
        {
            for (int i = 0; i < p.Bones.Length; i++)
            {
                if (p.Bones[i] == null) continue;
                string name = p.Bones[i].name;
                inRig.Add(name);
                if (p.BoneMaxWeight[i] <= WeightEpsilon) continue;
                withWeight.Add(name);
                if (animated.Contains(PathUnder(root.transform, p.Bones[i]))) driven.Add(name);
            }
            r.Vertices += p.DominantBone.Length;
            r.Edges += p.EdgeA.Length;
        }

        var present = new HashSet<string>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            string path = PathUnder(root.transform, t);
            if (path.Length > 0 && animated.Contains(path)) present.Add(path);
        }
        r.ClipPathsPresent = present.Count;

        r.BonesInRig = inRig.Count;
        r.BonesWithWeight = withWeight.Count;
        r.WeightedBonesAnimated = driven.Count;

        var fingers = inRig.Where(IsFingerBone).ToList();
        r.FingerBonesInRig = fingers.Count;
        r.FingerBonesWithWeight = fingers.Count(withWeight.Contains);
        r.FingerBonesWithoutWeight.AddRange(fingers.Where(n => !withWeight.Contains(n)).OrderBy(n => n));
    }

    /// <summary>Transform path relative to <paramref name="root"/>, as clips address it.</summary>
    static string PathUnder(Transform root, Transform t)
    {
        if (t == root) return string.Empty;
        var parts = new List<string>();
        for (var cur = t; cur != null && cur != root; cur = cur.parent) parts.Add(cur.name);
        parts.Reverse();
        return string.Join("/", parts.ToArray());
    }

    static bool IsFingerBone(string name)
    {
        string lower = name.ToLowerInvariant();
        return FingerTokens.Any(lower.Contains);
    }

    /// <summary>
    /// Judge the bind pose on its own. Everything else in this file divides by
    /// bind length, so a mesh torn before it is posed measures as untouched.
    /// </summary>
    static void MeasureBindPose(Part[] parts, Result r)
    {
        var pairs = new Dictionary<string, BonePair>();
        var hops = new HopCache();

        foreach (var p in parts)
        {
            for (int e = 0; e < p.EdgeA.Length; e++)
            {
                int i = p.EdgeA[e], j = p.EdgeB[e];
                float len = Vector3.Distance(p.BindVerts[i], p.BindVerts[j]);
                if (len > r.BindMaxEdge) r.BindMaxEdge = len;
                if (len <= BindEdgeLimitMetres) continue;
                r.BindLongEdges++;

                int bi = p.DominantBone[i], bj = p.DominantBone[j];
                string na = p.BoneName(bi), nb = p.BoneName(bj);
                if (string.CompareOrdinal(na, nb) > 0) { var tmp = na; na = nb; nb = tmp; }

                string key = na + "|" + nb;
                BonePair pair;
                if (!pairs.TryGetValue(key, out pair))
                {
                    var ta = bi >= 0 && bi < p.Bones.Length ? p.Bones[bi] : null;
                    var tb = bj >= 0 && bj < p.Bones.Length ? p.Bones[bj] : null;
                    int distance; string ancestor;
                    hops.Measure(ta, tb, out distance, out ancestor);
                    pair = new BonePair { A = na, B = nb, Hops = distance, CommonAncestor = ancestor };
                    pairs[key] = pair;
                }
                pair.Edges++;
                if (len > pair.WorstStretch) pair.WorstStretch = len;   // metres here, not a ratio
            }
        }

        r.BindPairs.AddRange(pairs.Values.OrderByDescending(p => p.Edges));
    }

    static void MeasureStretch(GameObject go, AnimationClip clip, Part[] parts, Result r)
    {
        var worstPerEdge = new float[parts.Length][];
        var hitsPerEdge = new int[parts.Length][];
        for (int k = 0; k < parts.Length; k++)
        {
            worstPerEdge[k] = new float[parts[k].EdgeA.Length];
            hitsPerEdge[k] = new int[parts[k].EdgeA.Length];
        }

        var ratios = new List<float>();
        for (int s = 0; s < SampleCount; s++)
        {
            float t = SampleCount == 1 ? 0f : clip.length * s / (SampleCount - 1);
            clip.SampleAnimation(go, t);

            for (int k = 0; k < parts.Length; k++)
            {
                var p = parts[k];
                var posed = Bake(p.Renderer);
                if (posed.Length != p.BindVerts.Length) continue;

                for (int e = 0; e < p.EdgeA.Length; e++)
                {
                    int i = p.EdgeA[e], j = p.EdgeB[e];
                    float rest = Vector3.Distance(p.BindVerts[i], p.BindVerts[j]);
                    if (rest < 1e-5f) continue;
                    float ratio = Vector3.Distance(posed[i], posed[j]) / rest;
                    ratios.Add(ratio);
                    if (ratio > worstPerEdge[k][e]) worstPerEdge[k][e] = ratio;
                    if (ratio > StretchThreshold) hitsPerEdge[k][e]++;
                }
            }
        }

        if (ratios.Count == 0) return;
        ratios.Sort();
        r.MaxStretch = ratios[ratios.Count - 1];
        r.P99Stretch = ratios[Mathf.Min(ratios.Count - 1, (int)(ratios.Count * 0.99f))];

        // Nothing moved. Say so and stop -- every pair count below would be zero,
        // which is indistinguishable from a perfect skin.
        r.ClipBound = r.MaxStretch > BoundIfMaxStretchAbove;
        if (!r.ClipBound) return;

        var pairs = new Dictionary<string, BonePair>();
        var hops = new HopCache();

        for (int k = 0; k < parts.Length; k++)
        {
            var p = parts[k];
            for (int e = 0; e < p.EdgeA.Length; e++)
            {
                float worst = worstPerEdge[k][e];
                if (worst <= StretchThreshold) continue;
                r.EdgesOverThreshold++;

                int bi = p.DominantBone[p.EdgeA[e]];
                int bj = p.DominantBone[p.EdgeB[e]];
                string na = p.BoneName(bi), nb = p.BoneName(bj);
                if (string.CompareOrdinal(na, nb) > 0) { var tmp = na; na = nb; nb = tmp; }

                string key = na + "|" + nb;
                if (!pairs.TryGetValue(key, out var pair))
                {
                    var ta = bi >= 0 && bi < p.Bones.Length ? p.Bones[bi] : null;
                    var tb = bj >= 0 && bj < p.Bones.Length ? p.Bones[bj] : null;
                    hops.Measure(ta, tb, out int distance, out string ancestor);
                    pair = new BonePair
                    {
                        A = na, B = nb, Hops = distance, CommonAncestor = ancestor,
                    };
                    pairs[key] = pair;
                }
                pair.Edges++;
                pair.FrameHits += hitsPerEdge[k][e];
                if (worst > pair.WorstStretch) pair.WorstStretch = worst;
            }
        }

        r.Pairs.AddRange(pairs.Values.OrderByDescending(p => p.Edges));
    }

    /// <summary>
    /// Baked vertices scaled to metres.
    ///
    /// BakeMesh returns the renderer's local space and its useScale flag does not
    /// account for scale inherited from above, so a file whose unit scale Unity
    /// compensates for on the transform bakes at the wrong size. Measured: the
    /// bone-heat monk imports with lossyScale 100 and bakes a 1.8 m character into
    /// a 0.018 m box, while the UE-exported one bakes at 1.806 m -- both stand
    /// 1.5434 m in world space, so nothing looks wrong until you compare lengths.
    /// Ratios are scale-invariant and were never affected; BindEdgeLimitMetres is
    /// an absolute threshold and would have been off by 100x.
    /// </summary>
    static Vector3[] Bake(SkinnedMeshRenderer smr)
    {
        var m = new Mesh();
        smr.BakeMesh(m, true);
        var v = m.vertices;
        Object.DestroyImmediate(m);

        Vector3 s = smr.transform.lossyScale;
        if (Mathf.Abs(s.x - 1f) > 1e-4f || Mathf.Abs(s.y - 1f) > 1e-4f || Mathf.Abs(s.z - 1f) > 1e-4f)
            for (int i = 0; i < v.Length; i++)
                v[i] = new Vector3(v[i].x * s.x, v[i].y * s.y, v[i].z * s.z);
        return v;
    }

    /// <summary>
    /// Distance between two bones through the transform hierarchy, plus the bone
    /// they meet at. Walks parents rather than assuming a named skeleton, so it
    /// answers the same question on a mannequin, a Mixamo rig or an auto-rig.
    /// </summary>
    sealed class HopCache
    {
        readonly Dictionary<Transform, List<Transform>> chains =
            new Dictionary<Transform, List<Transform>>();

        List<Transform> Chain(Transform t)
        {
            if (chains.TryGetValue(t, out var c)) return c;
            c = new List<Transform>();
            for (var cur = t; cur != null; cur = cur.parent) c.Add(cur);
            chains[t] = c;
            return c;
        }

        public void Measure(Transform a, Transform b, out int hops, out string ancestor)
        {
            hops = -1;
            ancestor = "<unknown>";
            if (a == null || b == null) return;
            if (a == b) { hops = 0; ancestor = a.name; return; }

            var ca = Chain(a);
            var cb = Chain(b);
            var indexB = new Dictionary<Transform, int>();
            for (int i = 0; i < cb.Count; i++) indexB[cb[i]] = i;

            for (int i = 0; i < ca.Count; i++)
            {
                if (!indexB.TryGetValue(ca[i], out int j)) continue;
                hops = i + j;
                ancestor = ca[i].name;
                return;
            }
        }
    }

    // ---------------------------------------------------------------- output

    /// <summary>Log the result and drop the full table in Temp/ for diffing.</summary>
    public static void Report(Result r)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;

        sb.AppendLine("subject : " + r.Subject);
        sb.AppendLine("clip    : " + r.ClipName + "  (" + SampleCount + " poses)");
        sb.AppendLine("mesh    : " + r.Vertices.ToString("N0", ci) + " verts, " +
                      r.Edges.ToString("N0", ci) + " unique edges, " +
                      "longest bind edge " + (r.BindMaxEdge * 100f).ToString("F1", ci) + " cm");
        sb.AppendLine();

        if (r.BindLongEdges > 0)
        {
            sb.AppendLine("== MESH IS TORN IN BIND POSE -- " + r.BindLongEdges + " edge(s) over " +
                          (BindEdgeLimitMetres * 100f).ToString("F0", ci) + " cm before anything poses it ==");
            sb.AppendLine();
            sb.AppendLine("Read this before the stretch numbers below. Stretch is measured against bind");
            sb.AppendLine("length, so an edge that is already 40 cm and stays 40 cm scores 1.0 -- the same");
            sb.AppendLine("as a healthy one. A skinning method cannot be blamed for geometry that arrived");
            sb.AppendLine("torn, and it cannot fix it either: a vertex sitting at the hand is correctly");
            sb.AppendLine("bound to a hand bone no matter which method assigns the weight. Fix the mesh");
            sb.AppendLine("first, then re-measure.");
            sb.AppendLine();
            sb.AppendLine("   edges   longest(cm)  hops  meet at              pair");
            foreach (var p in r.BindPairs.Take(12))
                sb.AppendLine(string.Format(ci, "  {0,6}  {1,10:F1}  {2,5}  {3,-20} {4} | {5}",
                                            p.Edges, p.WorstStretch * 100f, p.Hops,
                                            p.CommonAncestor, p.A, p.B));
            sb.AppendLine();
        }

        if (!r.ClipBound)
        {
            sb.AppendLine("CLIP DOES NOT DRIVE THIS SKIN -- nothing measured.");
            sb.AppendLine();
            sb.AppendLine("  weighted bones the clip drives : " + r.WeightedBonesAnimated + " of " +
                          r.BonesWithWeight + "  (" + (r.DrivenCoverage * 100f).ToString("F1", ci) +
                          "%, need " + (MinAnimatedWeightedBones * 100f).ToString("F0", ci) + "%)");
            sb.AppendLine("  clip paths present in hierarchy: " + r.ClipPathsPresent + " of " + r.ClipPaths);
            if (r.MaxStretch > 0f)
                sb.AppendLine("  largest edge stretch seen      : " + r.MaxStretch.ToString("F2", ci));
            sb.AppendLine();
            sb.AppendLine("Generic clips address transform paths. This hierarchy does not carry the paths");
            sb.AppendLine("this clip drives, so the bones the skin hangs off never move and every number");
            sb.AppendLine("below would read as a flawless skin -- the silent failure rule 9 exists to stop.");
            sb.AppendLine("Note that partial binding is not safer: a clip matching only `root` translates");
            sb.AppendLine("the whole body as a block, which looks like motion and measures like nothing.");
            sb.AppendLine("Use a clip authored for this skeleton, or retarget one onto it first.");
            Debug.LogError("[SkinDiag] " + r.Subject + ": clip '" + r.ClipName + "' drives " +
                           r.WeightedBonesAnimated + "/" + r.BonesWithWeight +
                           " weighted bones -- nothing measured. See " + Write(r, sb));
            return;
        }

        sb.AppendLine("stretch : p99 " + r.P99Stretch.ToString("F2", ci) +
                      "  max " + r.MaxStretch.ToString("F2", ci) +
                      "  edges over " + StretchThreshold.ToString("F0", ci) + "x: " + r.EdgesOverThreshold);
        sb.AppendLine("bones   : " + r.BonesWithWeight + " of " + r.BonesInRig + " carry weight; " +
                      "the clip drives " + r.WeightedBonesAnimated + " of those " +
                      "(clip paths present " + r.ClipPathsPresent + "/" + r.ClipPaths + ")");
        sb.AppendLine("fingers : " + r.FingerBonesWithWeight + " of " + r.FingerBonesInRig +
                      " carry weight (" + (r.FingerCoverage * 100f).ToString("F1", ci) + "%)");
        if (r.FingerBonesWithoutWeight.Count > 0)
            sb.AppendLine("          without weight: " + string.Join(", ", r.FingerBonesWithoutWeight));
        sb.AppendLine();

        var suspicious = r.Suspicious.ToList();
        var sameBone = r.SameBone.ToList();
        var near = r.Pairs.Where(p => !p.SameBone && !p.Suspicious).ToList();

        sb.AppendLine("-- bone pairs spanning an over-stretched edge ------------------------");
        sb.AppendLine("   edges   hits  worst  hops  meet at              pair");
        sb.AppendLine("   ('hits' sums over the " + SampleCount + " poses -- the units the " +
                      "CHARACTER_PIPELINE 4-3-2 table is in)");
        AppendSection(sb, ci, "SUSPICIOUS -- ends sit " + SuspiciousHops + "+ hops apart. " +
                              "Check 'meet at': a pair meeting at a hand is webbing between fingers, " +
                              "a pair meeting at the root crosses the body and the weights are wrong.",
                      suspicious);
        AppendSection(sb, ci, "NEARBY -- ends are chain neighbours. Ordinary joint deformation.", near);
        AppendSection(sb, ci, "SAME BONE -- both ends on one bone, so weights are not the cause. " +
                              "This is geometry: a cuff, hem or loop standing off the body cannot fold " +
                              "under a rigid skin (CHARACTER_PIPELINE 3-2).", sameBone);

        string path = Write(r, sb);

        string headline = string.Format(
            "[SkinDiag] {0} / {1}: {2} edges over {3:F0}x -- {4} suspicious pair(s), " +
            "{5} nearby, {6} same-bone. Fingers {7}/{8}. Full table: {9}",
            r.Subject, r.ClipName, r.EdgesOverThreshold, StretchThreshold,
            suspicious.Count, near.Count, sameBone.Count,
            r.FingerBonesWithWeight, r.FingerBonesInRig, path);

        if (r.BindLongEdges > 0)
            Debug.LogError(string.Format(
                "[SkinDiag] {0} is TORN IN BIND POSE: {1} edge(s) over {2:F0} cm, longest {3:F1} cm. " +
                "Fix the mesh before reading anything into the skinning numbers. {4}",
                r.Subject, r.BindLongEdges, BindEdgeLimitMetres * 100f, r.BindMaxEdge * 100f, headline));
        else if (suspicious.Count > 0) Debug.LogWarning(headline);
        else Debug.Log(headline);
    }

    static void AppendSection(StringBuilder sb, CultureInfo ci, string heading, List<BonePair> pairs)
    {
        sb.AppendLine();
        sb.AppendLine("[" + pairs.Count + "] " + heading);
        if (pairs.Count == 0)
        {
            sb.AppendLine("       none");
            return;
        }
        foreach (var p in pairs)
            sb.AppendLine(string.Format(ci, "  {0,6} {1,6}  {2,5:F1}  {3,4}  {4,-20} {5} | {6}",
                                        p.Edges, p.FrameHits, p.WorstStretch, p.Hops,
                                        p.CommonAncestor, p.A, p.B));
    }

    static string Write(Result r, StringBuilder sb)
    {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "Temp");
        Directory.CreateDirectory(dir);
        string safe = string.Concat(r.Subject.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '-'));
        string path = Path.Combine(dir, "skin-diagnostic-" + safe + ".txt");
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    static AnimationClip FindClip(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets(name + " t:AnimationClip"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is AnimationClip c && c.name == name) return c;
        }
        return null;
    }
}
