using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Import gate for humanoid character models.
///
/// Rule 9 makes the UE mannequin skeleton the project standard and keeps the
/// Unity rig type Generic. Generic clips bind to *transform paths*, not to bone
/// names, so a model whose hierarchy differs from the standard by a single path
/// cannot play the project's clips -- and nothing about that failure is loud:
/// the clip imports, the Animator runs, and the bones simply do not move.
/// This gate exists to make that failure loud at import time instead.
///
/// The checks are split deliberately.
///
///   HARD FAIL -- the model is broken. It cannot play existing clips, or it
///                renders wrong. There is no judgement call here.
///   WARNING   -- the model is heavy. Section 4-3 of ASSET_PIPELINE.md calls its
///                own polygon table "an anomaly line, not a performance gate
///                (estimate -- initial value before measurement)" and states
///                that triangles are not the bottleneck at this scale. So
///                weight is reported, never enforced.
///
/// The warning thresholds are relative to the warrior (Dark Knight), measured
/// rather than assumed -- see BaselineTris below. An absolute 10,000 limit would
/// force any new class to be 3.5x lower detail than the character it stands next
/// to, which is the opposite of what the anomaly line is for.
///
/// Not an AssetPostprocessor on purpose. ASSET_PIPELINE.md item 12 is an open
/// decision about generalising MannyAssetPostprocessor, and item 16 records that
/// the project deliberately runs Generic and Humanoid side by side, so a blanket
/// postprocessor would prejudge both. Validate is invoked, and the API below is
/// public so a postprocessor can call it once those decisions land.
/// </summary>
public static class StandardSkeletonGate
{
    /// <summary>
    /// The standard skeleton, per rule 9. This is the same file the retargeting
    /// pipeline imports as its retarget target (Tools/Retargeter), so the gate
    /// and the pipeline cannot drift apart.
    /// </summary>
    const string ReferenceModelPath =
        "Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx";

    /// <summary>Root bone of the standard skeleton. Clip paths start here.</summary>
    const string RootBoneName = "root";

    /// <summary>
    /// WebGL skins with at most four influences per vertex. Anything above is
    /// silently truncated at import, which shows up as a subtly wrong deform
    /// rather than an error.
    /// </summary>
    const int MaxBonesPerVertex = 4;

    // Measured 2026-07-31 on Assets/Characters/DarkKnight/Prefabs/Default/
    // DarkKnightMalePlayerVisual.prefab: 34,519 tris across 14 SkinnedMeshRenderers,
    // 6 distinct materials. Re-measure with the menu item below and update here.
    const int BaselineTris = 34519;
    const int BaselineMaterials = 6;

    /// <summary>How far past the warrior a new character may go before we say so.</summary>
    const float TrisWarnMultiplier = 2.0f;

    // A human-scaled character, in metres. Wide on purpose: the point is to catch
    // a unit or axis mistake, not to police proportions. The failure this guards
    // against is recorded in ASSET_PIPELINE.md section 3 -- a character imported
    // lying down, 1.6 m along Z with 0.17 m of height, which imports without any
    // error at all because UE is Z-up/cm and Unity is Y-up/m.
    const float MinHeightMetres = 1.2f;
    const float MaxHeightMetres = 2.5f;

    /// <summary>
    /// Clip the deform check poses the candidate with. Any clip on the standard
    /// skeleton will do; a walk moves every limb, which is what we want.
    /// </summary>
    const string DeformClipName = "Anim_DKM_Walk_Fwd";

    /// <summary>
    /// How far a triangle edge may stretch once the mesh is posed, at the 99th
    /// percentile. A correctly bound skin barely changes edge length: the warrior
    /// measures 1.14 and a healthy generated mesh 1.51, while a mesh whose vertices
    /// and bind poses disagree measures 10.8 and comes apart on screen. 2.0 sits in
    /// the empty space between those, so this catches the real failure without
    /// policing ordinary deformation.
    ///
    /// This exists because every other check here reads the *skeleton* -- bone
    /// paths, influence counts, landmark heights -- and a mesh can pass all of them
    /// while being unusable, since the damage is invisible until something poses it.
    /// </summary>
    const float MaxEdgeStretchP99 = 2.0f;

    public sealed class Result
    {
        public string Subject;
        public readonly List<string> Failures = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Facts = new List<string>();
        public bool Passed => Failures.Count == 0;
    }

    // ------------------------------------------------------------------ menu

    [MenuItem("NAN2026/Characters/Validate Standard Skeleton", true)]
    static bool ValidateSelectionEnabled() => Selection.gameObjects.Length > 0;

    [MenuItem("NAN2026/Characters/Validate Standard Skeleton")]
    static void ValidateSelection()
    {
        var targets = Selection.gameObjects;
        if (targets.Length == 0)
        {
            Debug.LogWarning("[SkeletonGate] Select a model or prefab in the Project window first.");
            return;
        }

        foreach (var go in targets)
            Report(Validate(go));
    }

    [MenuItem("NAN2026/Characters/Measure Warrior Baseline")]
    static void MeasureBaseline()
    {
        const string path =
            "Assets/Characters/DarkKnight/Prefabs/Default/DarkKnightMalePlayerVisual.prefab";
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            Debug.LogError("[SkeletonGate] Baseline prefab not found: " + path);
            return;
        }

        CollectGeometry(go, out int tris, out int materials, out int renderers, out _);
        Debug.Log(string.Format(
            "[SkeletonGate] Warrior baseline -- tris {0}, distinct materials {1}, renderers {2}.\n" +
            "If these differ from BaselineTris ({3}) / BaselineMaterials ({4}) in " +
            "StandardSkeletonGate.cs, update the constants and the ASSET_PIPELINE.md 15-1 row together.",
            tris, materials, renderers, BaselineTris, BaselineMaterials));
    }

    // -------------------------------------------------------------- hard: 4

    /// <summary>
    /// Pose the candidate with a real clip and measure how far triangle edges
    /// stretch. Bind pose proves nothing here -- a mesh whose vertices and bind
    /// poses disagree looks perfect until it moves, then tears apart.
    /// </summary>
    static void CheckDeformUnderPose(GameObject candidate, Result r)
    {
        var clip = FindClip(DeformClipName);
        if (clip == null)
        {
            r.Facts.Add("deform: skipped, no clip named " + DeformClipName + " in the project.");
            return;
        }

        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        try
        {
            var go = UnityEditor.PrefabUtility.InstantiatePrefab(candidate, scene) as GameObject;
            if (go == null)
            {
                r.Facts.Add("deform: skipped, could not instantiate the candidate.");
                return;
            }
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;

            var skins = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length == 0)
            {
                r.Facts.Add("deform: skipped, no SkinnedMeshRenderer.");
                return;
            }

            var bindVerts = new List<Vector3[]>();
            var indices = new List<int[]>();
            foreach (var s in skins)
            {
                var m = new Mesh();
                s.BakeMesh(m, true);
                bindVerts.Add(m.vertices);
                indices.Add(m.triangles);
                Object.DestroyImmediate(m);
            }

            var ratios = new List<float>();
            int over3 = 0;
            float[] fractions = { 0.2f, 0.45f, 0.7f, 0.95f };
            foreach (var f in fractions)
            {
                clip.SampleAnimation(go, clip.length * f);
                for (int k = 0; k < skins.Length; k++)
                {
                    var m = new Mesh();
                    skins[k].BakeMesh(m, true);
                    var posed = m.vertices;
                    Object.DestroyImmediate(m);

                    var bind = bindVerts[k];
                    var tris = indices[k];
                    if (posed.Length != bind.Length) continue;
                    // Stride over triangles: this runs on every import check and the
                    // defect is never a single edge, so a sample is enough.
                    for (int i = 0; i + 2 < tris.Length; i += 21)
                    {
                        int a = tris[i], b = tris[i + 1];
                        float rest = Vector3.Distance(bind[a], bind[b]);
                        if (rest < 1e-5f) continue;
                        float ratio = Vector3.Distance(posed[a], posed[b]) / rest;
                        ratios.Add(ratio);
                        if (ratio > 3f) over3++;
                    }
                }
            }
            Object.DestroyImmediate(go);

            if (ratios.Count == 0)
            {
                r.Facts.Add("deform: skipped, no edges sampled.");
                return;
            }
            ratios.Sort();
            float p99 = ratios[Mathf.Min(ratios.Count - 1, (int)(ratios.Count * 0.99f))];
            float max = ratios[ratios.Count - 1];

            r.Facts.Add(string.Format(
                "deform under {0}: edge stretch p99 {1:F2}, max {2:F2}, {3} edges over 3x (of {4} sampled)",
                clip.name, p99, max, over3, ratios.Count));

            if (p99 > MaxEdgeStretchP99)
                r.Failures.Add(string.Format(
                    "Comes apart when posed: edge stretch p99 {0:F2} exceeds {1:F2}. " +
                    "The bind pose looks correct and the bones animate correctly, so this is the " +
                    "skin binding, not the mesh or the clip. The usual cause is an axis conversion " +
                    "applied to the vertices but not the bind poses -- see ASSET_PIPELINE.md rule 17.",
                    p99, MaxEdgeStretchP99));
            else if (over3 > 0)
                r.Warnings.Add(string.Format(
                    "{0} edges stretch past 3x when posed (p99 is fine at {1:F2}). Localised, but " +
                    "worth a look: garment edges standing off the body cannot fold.", over3, p99));
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    static AnimationClip FindClip(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets(name + " t:AnimationClip"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var c = o as AnimationClip;
                if (c != null && c.name == name) return c;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------- api

    /// <summary>Validate a model root, prefab root, or scene object.</summary>
    public static Result Validate(GameObject candidate)
    {
        var r = new Result { Subject = candidate != null ? candidate.name : "<null>" };
        if (candidate == null)
        {
            r.Failures.Add("No object supplied.");
            return r;
        }

        var reference = AssetDatabase.LoadAssetAtPath<GameObject>(ReferenceModelPath);
        if (reference == null)
        {
            r.Failures.Add("Standard skeleton not found at " + ReferenceModelPath +
                           ". Rule 9 has no reference to compare against.");
            return r;
        }

        // The reference is the standard itself; comparing it to itself is a no-op
        // that would otherwise report zero bones and read as a pass.
        if (candidate == reference)
        {
            r.Facts.Add("This IS the standard skeleton reference.");
            return r;
        }

        CheckSkeleton(candidate, reference, r);
        CheckSkinWeights(candidate, r);
        CheckScaleAndAxis(candidate, r);
        CheckDeformUnderPose(candidate, r);
        CheckWeight(candidate, r);
        return r;
    }

    // -------------------------------------------------------------- hard: 1

    static void CheckSkeleton(GameObject candidate, GameObject reference, Result r)
    {
        var wanted = BonePaths(reference);
        var got = BonePaths(candidate);

        if (wanted.Count == 0)
        {
            r.Failures.Add("Could not read the standard skeleton's bone paths from " +
                           ReferenceModelPath + ".");
            return;
        }

        if (got.Count == 0)
        {
            r.Failures.Add(
                "No skinned bone hierarchy found. Expected a SkinnedMeshRenderer whose " +
                "bones sit under a '" + RootBoneName + "' bone.");
            return;
        }

        var missing = wanted.Where(p => !got.Contains(p)).OrderBy(p => p).ToList();
        var extra = got.Where(p => !wanted.Contains(p)).OrderBy(p => p).ToList();

        r.Facts.Add(string.Format("bones: {0} (standard has {1})", got.Count, wanted.Count));

        if (missing.Count > 0)
        {
            // Paths, not names: a bone with the right name at the wrong depth is
            // still a clip that will not play.
            r.Failures.Add(string.Format(
                "{0} of the standard skeleton's {1} bone paths are missing. Generic clips " +
                "bind to paths, so every existing clip will play as a static pose on this " +
                "model. First few:\n    {2}",
                missing.Count, wanted.Count, string.Join("\n    ", missing.Take(8))));
        }

        if (extra.Count > 0)
        {
            // A fact, not a warning. Attachments parented under a bone are normal
            // and deliberate -- the warrior carries RightHandSwordSocket under
            // hand_r -- and existing clips simply do not address them. Worth
            // listing so an accidental extra is visible, not worth crying about.
            r.Facts.Add(string.Format("{0} path(s) beyond the standard: {1}",
                                      extra.Count, string.Join(", ", extra.Take(6)
                                          .Select(p => p.Substring(p.LastIndexOf('/') + 1)))));
        }
    }

    /// <summary>
    /// Transform paths under the standard skeleton's root bone, which is where the
    /// project's clips bind from (measured: clip curves start at
    /// "root/pelvis/spine_01/...").
    ///
    /// Walks the transform hierarchy rather than SkinnedMeshRenderer.bones. Those
    /// two are not the same set, and using the wrong one produces a confident
    /// false failure: `bones` lists only the influences a given mesh actually
    /// skins to, so on the warrior -- a modular character whose 14 pieces each
    /// bind at most 50 bones -- the union came to 79 and the gate reported the
    /// remaining 10 as missing. Those 10 (`root`, `center_of_mass`,
    /// `ik_foot_root`, `ik_foot_l/r`, `ik_hand_root`, `ik_hand_gun`,
    /// `ik_hand_l/r`, `interaction`) are present in the hierarchy and animated by
    /// the clips; nothing skins to them. Clips address transforms, so transforms
    /// are what this compares.
    /// </summary>
    static HashSet<string> BonePaths(GameObject go)
    {
        var paths = new HashSet<string>();
        var root = FindRootBone(go);
        if (root != null) Walk(root, RootBoneName, paths);
        return paths;
    }

    static void Walk(Transform t, string path, HashSet<string> into)
    {
        into.Add(path);
        for (int i = 0; i < t.childCount; i++)
        {
            var child = t.GetChild(i);
            Walk(child, path + "/" + child.name, into);
        }
    }

    static Transform FindRootBone(GameObject go)
    {
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            if (t.name == RootBoneName) return t;
        return null;
    }

    static Transform FindBone(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    // -------------------------------------------------------------- hard: 2

    static void CheckSkinWeights(GameObject candidate, Result r)
    {
        int worst = 0;
        bool measured = false;

        foreach (var smr in candidate.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mesh = smr.sharedMesh;
            if (mesh == null) continue;
            try
            {
                NativeArray<byte> perVertex = mesh.GetBonesPerVertex();
                if (!perVertex.IsCreated || perVertex.Length == 0) continue;
                measured = true;
                for (int i = 0; i < perVertex.Length; i++)
                    if (perVertex[i] > worst) worst = perVertex[i];
            }
            catch (System.Exception e)
            {
                r.Warnings.Add("Could not read skin weights on '" + mesh.name + "': " + e.Message);
            }
        }

        if (!measured)
        {
            r.Warnings.Add("Skin weights could not be measured.");
            return;
        }

        r.Facts.Add("max influences/vertex: " + worst);
        if (worst > MaxBonesPerVertex)
        {
            r.Failures.Add(string.Format(
                "{0} influences on some vertices; WebGL skins with at most {1}. The extra " +
                "influences are dropped at import, which deforms the mesh subtly rather " +
                "than raising an error. Limit them at authoring time.",
                worst, MaxBonesPerVertex));
        }
    }

    // -------------------------------------------------------------- hard: 3

    /// <summary>
    /// Measured from bone landmarks in the validated object's own space -- the
    /// same head/pelvis/foot reading the retargeting pipeline takes on the UE
    /// side, so the two are directly comparable.
    ///
    /// Explicitly NOT from Mesh.bounds. A skinned mesh's bounds are in the mesh's
    /// local space, which for a UE-exported character is still the authoring
    /// space, so reading an axis off it says nothing about which way the
    /// character stands in Unity. Measured on the warrior, which is correct and
    /// upright in game: mesh bounds gave X 1.12 / Y 0.44 / Z 1.82 m, i.e. the
    /// check would have failed every correct asset in the project.
    /// </summary>
    static void CheckScaleAndAxis(GameObject candidate, Result r)
    {
        var root = FindRootBone(candidate);
        if (root == null)
        {
            r.Warnings.Add("No '" + RootBoneName + "' bone, so scale and axis were not measured.");
            return;
        }

        Transform head = FindBone(root, "head");
        Transform pelvis = FindBone(root, "pelvis");
        Transform footL = FindBone(root, "foot_l");
        Transform footR = FindBone(root, "foot_r");
        if (head == null || pelvis == null || footL == null || footR == null)
        {
            r.Warnings.Add("Landmark bones (head/pelvis/foot_l/foot_r) not all found, " +
                           "so scale and axis were not measured.");
            return;
        }

        // The object's own space is the one that matters: it is where the Animator
        // sits and where "up is +Y" has to hold for the character to stand.
        var toLocal = candidate.transform;
        Vector3 h = toLocal.InverseTransformPoint(head.position);
        Vector3 p = toLocal.InverseTransformPoint(pelvis.position);
        Vector3 fl = toLocal.InverseTransformPoint(footL.position);
        Vector3 fr = toLocal.InverseTransformPoint(footR.position);

        float height = h.y - fl.y;
        float horizontal = new Vector2(h.x - fl.x, h.z - fl.z).magnitude;
        r.Facts.Add(string.Format(
            "landmarks (m): head Y {0:0.00}, pelvis Y {1:0.00}, foot Y {2:0.00} -> height {3:0.00}",
            h.y, p.y, fl.y, height));

        if (!(h.y > p.y && p.y > fl.y))
        {
            r.Failures.Add(string.Format(
                "Not upright: head Y {0:0.00}, pelvis Y {1:0.00}, foot Y {2:0.00}. An export " +
                "that skipped the Z-up to Y-up conversion imports with no error at all and " +
                "the character lies down. Fix the axis conversion at export.",
                h.y, p.y, fl.y));
            return;
        }

        if (horizontal > Mathf.Abs(height))
        {
            r.Failures.Add(string.Format(
                "Head is further from the feet horizontally ({0:0.00} m) than vertically " +
                "({1:0.00} m). The skeleton is not standing along Y.", horizontal, height));
            return;
        }

        if (height < MinHeightMetres || height > MaxHeightMetres)
        {
            r.Failures.Add(string.Format(
                "Height {0:0.00} m is outside {1:0.0}-{2:0.0} m. Usually a unit mistake: UE " +
                "works in centimetres, Unity in metres, and a missed conversion imports cleanly.",
                height, MinHeightMetres, MaxHeightMetres));
        }

        float asymmetry = Mathf.Abs(fl.y - fr.y);
        if (asymmetry > 0.05f)
        {
            r.Warnings.Add(string.Format(
                "Feet differ by {0:0.000} m in height; the bind pose is not symmetric.",
                asymmetry));
        }
    }

    // ------------------------------------------------------------- warnings

    static void CheckWeight(GameObject candidate, Result r)
    {
        CollectGeometry(candidate, out int tris, out int materials, out int renderers, out _);
        r.Facts.Add(string.Format("tris {0}, distinct materials {1}, renderers {2}",
                                  tris, materials, renderers));

        int trisCeiling = Mathf.RoundToInt(BaselineTris * TrisWarnMultiplier);
        if (tris > trisCeiling)
        {
            r.Warnings.Add(string.Format(
                "{0} tris is over {1}x the warrior ({2}). Not a failure -- ASSET_PIPELINE.md " +
                "4-3 says triangles are not the bottleneck here and calls its table an anomaly " +
                "line. But generated meshes routinely arrive at hundreds of thousands of tris, " +
                "so decimate before skinning.",
                tris, TrisWarnMultiplier, BaselineTris));
        }

        if (materials > BaselineMaterials)
        {
            r.Warnings.Add(string.Format(
                "{0} distinct materials; the warrior uses {1}. Draw calls are the real budget " +
                "(4-3), and they matter for characters that appear many at once rather than " +
                "for a single player character.",
                materials, BaselineMaterials));
        }
    }

    static void CollectGeometry(GameObject go, out int tris, out int materials,
                                out int renderers, out int submeshes)
    {
        tris = 0; renderers = 0; submeshes = 0;
        var distinct = new HashSet<Material>();

        foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            renderers++;
            Accumulate(smr.sharedMesh, ref tris, ref submeshes);
            foreach (var m in smr.sharedMaterials) if (m != null) distinct.Add(m);
        }

        foreach (var mr in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            renderers++;
            var mf = mr.GetComponent<MeshFilter>();
            if (mf != null) Accumulate(mf.sharedMesh, ref tris, ref submeshes);
            foreach (var m in mr.sharedMaterials) if (m != null) distinct.Add(m);
        }

        materials = distinct.Count;
    }

    // GetIndexCount rather than Mesh.triangles: the latter allocates the whole
    // index buffer, which is slow enough on a 14-mesh character to look hung.
    static void Accumulate(Mesh mesh, ref int tris, ref int submeshes)
    {
        if (mesh == null) return;
        submeshes += mesh.subMeshCount;
        long indices = 0;
        for (int i = 0; i < mesh.subMeshCount; i++) indices += (long)mesh.GetIndexCount(i);
        tris += (int)(indices / 3);
    }

    // ---------------------------------------------------------------- report

    public static void Report(Result r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[SkeletonGate] " + r.Subject + " -- " + (r.Passed ? "PASS" : "FAIL"));
        foreach (var f in r.Facts) sb.AppendLine("  · " + f);
        foreach (var w in r.Warnings) sb.AppendLine("  WARN  " + w);
        foreach (var f in r.Failures) sb.AppendLine("  FAIL  " + f);

        if (!r.Passed) Debug.LogError(sb.ToString());
        else if (r.Warnings.Count > 0) Debug.LogWarning(sb.ToString());
        else Debug.Log(sb.ToString());
    }
}
