using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Retargets the project's UE5-mannequin locomotion clips (Idle / Roll / Run /
/// Walk) onto the Mixamo skeleton, so that Mixamo-rigged characters
/// (CHARACTER_PIPELINE.md 3-4) can share them. Attack clips are deliberately out
/// of scope -- those are per-class and are not shared.
///
/// WHY IN UNITY AND NOT THROUGH THE UE PIPELINE. Nine of the twenty source clips
/// (Roll x8, Idle) exist only as `.anim` assets; there is no FBX for them in the
/// repository and the project has no FBX exporter package, so `run.ps1` cannot
/// see them. Inside Unity every source is an AnimationClip regardless of its
/// container, which is the only way to treat all twenty uniformly. The quality
/// argument is separate and measured: `Tools/UnrealTools/Pipeline/Scripts/
/// stage4_batch.py` switches the UE retargeter's IK pass *off* ("auto-generated
/// IK is not reliable enough"), so that path also produces plain FK transfer --
/// the same class of result this file produces, plus an FBX round trip.
///
/// THE AXIS TRAP THIS GUARDS. The source clips do not agree about where the
/// Z-up-to-Y-up conversion lives. `Anim_DKM_Walk_*` and `Anim_DKM_Run_*` animate
/// the `root` bone to (270, 0, 0); `Manny_Idle_AxisSafe` and `Roll_Combat_*` do
/// not animate `root` at all. The in-game rig resolves this by carrying the
/// conversion on the `root` *bone* while the model root object stays at
/// identity (measured on DarkKnightMalePlayerVisual: all four clips stand
/// upright, head Y 1.52-1.60). `SKM_Manny_Simple.fbx` instead carries it on the
/// model root object, so sampling a Walk clip on it applies -90 twice and lays
/// the character on its back -- while still producing plausible-looking
/// per-bone curves. PoseFrame() below asserts that `root` carries a constant
/// rotation and no travel over the clip, then neutralises it to the rig's own
/// rest, which lands all twenty clips in one upright frame.
///
/// HOW THE TRANSFER WORKS. Joint orientation is carried in world space relative
/// to each rig's own rest pose:
///
///     R_target(t) = R_source(t) * inverse(R_source_rest) * R_target_rest
///
/// Only the *change* from rest crosses between the rigs, so the two skeletons
/// may disagree about bone axes, bone counts and root orientation and the result
/// is still exact. That is what lets 89 mannequin bones map onto 65 Mixamo ones:
/// UE's five spine joints collapse onto Mixamo's three, the metacarpals have no
/// counterpart, and the sixteen twist bones simply have nowhere to go -- yet the
/// chest, the hands and the fingertips all end up at the source's orientation,
/// because a target bone's world rotation is assigned directly and its local
/// rotation is solved against whatever its own parent chain happens to be.
///
/// WHAT FK TRANSFER CANNOT DO, AND WHAT IS DONE ABOUT IT. Orientations are
/// exact; end-effector *positions* are not, because the bodies differ. Measured
/// between these two rigs: the monk's leg is 12.9 % shorter (0.7432 m against
/// 0.8531) and its ankle sits 5.3 cm higher off the ground (0.1352 against
/// 0.0824). Pure FK therefore drives the planted foot up to 2.5 cm through the
/// floor in Walk and Run, and 5.9 cm in Roll. FixFoot() corrects that, and
/// nothing else: the toe is driven to the height the source's toe has, by a
/// two-bone IK solve on the leg, faded in by how close the source foot is to the
/// ground so an airborne foot keeps its FK arc. Horizontal foot placement is
/// left alone on purpose -- it differs by ~10 cm, but half of that is already
/// present in the rest pose (stance width 20.6 cm against 15.8) and the rest is
/// simply a differently proportioned body, not an error to correct.
/// </summary>
public static class MixamoClipRetarget
{
    const string SourceModel = "Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx";
    const string TargetModel = "Assets/Characters/Monk/Models/Default/SKM_Monk.fbx";
    const string SourceRoot = "Assets/Animations";
    const string OutputRoot = "Assets/Animations/Mixamo";
    const string ReportPath = "Temp/mixamo-retarget-report.txt";
    const string BuildLogPath = "Temp/mixamo-retarget-log.txt";
    const string LookDir = "Temp/mixamo-look";

    /// <summary>
    /// Clip categories to convert. `Attack` is absent by intent: attack clips are
    /// per-class and are not shared between characters.
    /// </summary>
    static readonly string[] Categories = { "Idle", "Roll", "Run", "Walk" };

    /// <summary>Fails the clip if its `root` bone moves at all over the clip -- see Rigs.PoseFrame.</summary>
    const float RootDeviationLimitDeg = 0.5f;
    const float RootDeviationLimitM = 0.001f;

    /// <summary>
    /// Keyframe reduction tolerance. Baking every source frame onto every curve
    /// produced 120 MB of YAML for these twenty clips, against 29 MB for every
    /// `.anim` already in the repository -- most of it spent on bones that do not
    /// move (a locomotion clip barely animates the fingers, and each one still
    /// cost 228 keys x 4 components).
    ///
    /// A key is dropped when the whole segment it sits in can be reproduced from
    /// its neighbours within this tolerance, tested the way Unity actually
    /// evaluates the curve -- component-wise lerp, then normalise -- and the
    /// emitted tangents are linear, so the curve that ships is exactly the curve
    /// that was tested. Verify() then measures the end-to-end result as a world
    /// position error and prints it.
    ///
    /// The tolerance is a *distance*, not an angle. A flat 0.25 deg per bone was
    /// tried first and measured 4.2 cm of round-trip error on a roll: an angular
    /// budget is spent at whatever radius the bone happens to have, and the eleven
    /// joints between the hips and a fingertip each spend theirs over the full
    /// 0.75 m. So each bone instead gets the angle that puts <see
    /// cref="ReachErrorBudgetM"/> at the far end of its own subtree -- 0.08 deg for
    /// the hips, several degrees for a finger joint. That both bounds the error
    /// where it is visible and spends keys where they matter, since thirty of the
    /// fifty-two bones are finger joints that barely move in a locomotion clip.
    /// </summary>
    const float ReachErrorBudgetM = 0.001f;
    const float MinToleranceDeg = 0.02f;
    const float MaxToleranceDeg = 5f;
    const float PositionToleranceM = 0.0005f;

    /// <summary>
    /// Source toe height at which the foot correction is at full strength, and
    /// the height at which it has faded out entirely. Below the first the foot is
    /// planted; above the second it is swinging and must keep its FK arc.
    /// </summary>
    const float ContactFullHeight = 0.01f;
    const float ContactFadeHeight = 0.08f;

    /// <summary>
    /// Mannequin bone -> Mixamo bone, in hierarchy order (a parent always
    /// precedes its children, which is what lets PoseFrame() solve local
    /// rotations in one pass). All 52 skinned Mixamo bones are covered; the 13
    /// that are absent are tip bones (`*4`, `*_End`) that carry no skin weight.
    ///
    /// Two mappings are choices rather than identities. UE's five spine joints
    /// go to Mixamo's three at 01/03/05 -- picking `spine_05` for `Spine2` is
    /// what matters, since that is the joint carrying the clavicles and the neck
    /// on both rigs, and the world-space transfer redistributes the intermediate
    /// bend over the three targets by itself. UE's metacarpals have no Mixamo
    /// counterpart, so `*_01_*` maps to `*1`; the metacarpal's contribution
    /// survives anyway because it is already accumulated into `*_01_*`'s world
    /// rotation. UE's sixteen twist bones map to nothing and are dropped -- a
    /// Mixamo rig has no twist joints, and neither do Mixamo's own clips.
    /// </summary>
    static readonly string[] BoneMap =
    {
        "pelvis|mixamorig:Hips",
        "spine_01|mixamorig:Spine",
        "spine_03|mixamorig:Spine1",
        "spine_05|mixamorig:Spine2",
        "neck_01|mixamorig:Neck",
        "head|mixamorig:Head",

        "clavicle_l|mixamorig:LeftShoulder",
        "upperarm_l|mixamorig:LeftArm",
        "lowerarm_l|mixamorig:LeftForeArm",
        "hand_l|mixamorig:LeftHand",
        "thumb_01_l|mixamorig:LeftHandThumb1",
        "thumb_02_l|mixamorig:LeftHandThumb2",
        "thumb_03_l|mixamorig:LeftHandThumb3",
        "index_01_l|mixamorig:LeftHandIndex1",
        "index_02_l|mixamorig:LeftHandIndex2",
        "index_03_l|mixamorig:LeftHandIndex3",
        "middle_01_l|mixamorig:LeftHandMiddle1",
        "middle_02_l|mixamorig:LeftHandMiddle2",
        "middle_03_l|mixamorig:LeftHandMiddle3",
        "ring_01_l|mixamorig:LeftHandRing1",
        "ring_02_l|mixamorig:LeftHandRing2",
        "ring_03_l|mixamorig:LeftHandRing3",
        "pinky_01_l|mixamorig:LeftHandPinky1",
        "pinky_02_l|mixamorig:LeftHandPinky2",
        "pinky_03_l|mixamorig:LeftHandPinky3",

        "clavicle_r|mixamorig:RightShoulder",
        "upperarm_r|mixamorig:RightArm",
        "lowerarm_r|mixamorig:RightForeArm",
        "hand_r|mixamorig:RightHand",
        "thumb_01_r|mixamorig:RightHandThumb1",
        "thumb_02_r|mixamorig:RightHandThumb2",
        "thumb_03_r|mixamorig:RightHandThumb3",
        "index_01_r|mixamorig:RightHandIndex1",
        "index_02_r|mixamorig:RightHandIndex2",
        "index_03_r|mixamorig:RightHandIndex3",
        "middle_01_r|mixamorig:RightHandMiddle1",
        "middle_02_r|mixamorig:RightHandMiddle2",
        "middle_03_r|mixamorig:RightHandMiddle3",
        "ring_01_r|mixamorig:RightHandRing1",
        "ring_02_r|mixamorig:RightHandRing2",
        "ring_03_r|mixamorig:RightHandRing3",
        "pinky_01_r|mixamorig:RightHandPinky1",
        "pinky_02_r|mixamorig:RightHandPinky2",
        "pinky_03_r|mixamorig:RightHandPinky3",

        "thigh_l|mixamorig:LeftUpLeg",
        "calf_l|mixamorig:LeftLeg",
        "foot_l|mixamorig:LeftFoot",
        "ball_l|mixamorig:LeftToeBase",
        "thigh_r|mixamorig:RightUpLeg",
        "calf_r|mixamorig:RightLeg",
        "foot_r|mixamorig:RightFoot",
        "ball_r|mixamorig:RightToeBase",
    };

    // ------------------------------------------------------------------ menus

    [MenuItem("NAN2026/Characters/Retarget Clips To Mixamo")]
    public static void RetargetAll()
    {
        var log = new StringBuilder();
        try
        {
            using (var rigs = Rigs.Create())
            {
                var sources = FindSources();
                if (sources.Count == 0) { EditorUtility.DisplayDialog("Mixamo retarget", "No source clips found under " + SourceRoot, "OK"); return; }

                log.AppendLine("=== retarget ===");
                log.AppendLine(rigs.Describe());
                EnsureFolders();

                for (int i = 0; i < sources.Count; i++)
                {
                    var s = sources[i];
                    EditorUtility.DisplayProgressBar("Retargeting to Mixamo", s.Category + "/" + s.OutputName, (float)i / sources.Count);
                    log.AppendLine(Convert(rigs, s));
                }
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Directory.CreateDirectory(Path.GetDirectoryName(BuildLogPath));
        File.WriteAllText(BuildLogPath, log.ToString());
        Debug.Log("Mixamo retarget -> " + BuildLogPath + "\n" + log);
    }

    [MenuItem("NAN2026/Characters/Verify Mixamo Retarget")]
    public static void VerifyAll()
    {
        var report = new StringBuilder();
        try
        {
            using (var rigs = Rigs.Create())
            {
                report.AppendLine("Mixamo retarget report");
                report.AppendLine(rigs.Describe());
                report.AppendLine();
                report.AppendLine("Everything judged here is measured on a monk driven by the clip that");
                report.AppendLine("ships, against the mannequin driven by the source clip at the same time.");
                report.AppendLine("Contact error is the largest gap between the two toes over the frames");
                report.AppendLine("where the mannequin's toe is planted (under 2 cm); 'FK' is the transfer");
                report.AppendLine("without the foot correction, 'shipped' is with it.");
                report.AppendLine();
                report.AppendLine("Drift is how far a bone's own subtree end lands from where the source's");
                report.AppendLine("orientation puts it. The transfer is exact, so this is the keyframe");
                report.AppendLine("reduction alone, accumulated down the chain: 1 mm budget per bone, and a");
                report.AppendLine("hand sits below five of them. For scale, the source clips were imported");
                report.AppendLine("with animationRotationError 0.5 deg, which is 6.5 mm at that same radius.");
                report.AppendLine();

                var sources = FindSources();
                for (int i = 0; i < sources.Count; i++)
                {
                    var s = sources[i];
                    EditorUtility.DisplayProgressBar("Verifying Mixamo retarget", s.OutputName, (float)i / sources.Count);
                    report.AppendLine(Verify(rigs, s));
                }
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report.ToString());
        Debug.Log("Mixamo retarget report -> " + ReportPath + "\n\n" + report);
    }

    [MenuItem("NAN2026/Characters/Look Mixamo Clips")]
    public static void LookAll()
    {
        int written = 0;
        var rigs = Rigs.Create();
        // One preview utility for the whole run. AddSingleGO *moves* the rigs into
        // the preview scene and Cleanup() closes that scene, taking them with it --
        // so a per-clip utility would destroy the rigs after the first sheet.
        PreviewRenderUtility pru = null;
        try
        {
            pru = MakePreview(rigs);
            Directory.CreateDirectory(LookDir);
            var sources = FindSources();
            for (int i = 0; i < sources.Count; i++)
            {
                var s = sources[i];
                EditorUtility.DisplayProgressBar("Rendering Mixamo clips", s.OutputName, (float)i / sources.Count);
                if (RenderSheet(pru, rigs, s)) written++;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            if (pru != null) pru.Cleanup();
            rigs.Dispose();
        }

        Debug.Log("Mixamo look sheets: " + written + " -> " + LookDir);
    }

    // ----------------------------------------------------------------- source

    class Source
    {
        public string Category;
        public string AssetPath;
        public string OutputName;
        public AnimationClip Clip;
        public string OutputPath { get { return OutputRoot + "/" + Category + "/" + OutputName + ".anim"; } }
    }

    static List<Source> FindSources()
    {
        var list = new List<Source>();
        foreach (var category in Categories)
        {
            string dir = SourceRoot + "/" + category;
            if (!Directory.Exists(dir)) continue;

            foreach (var file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".anim" && ext != ".fbx") continue;

                string assetPath = file.Replace('\\', '/');
                var clips = AssetDatabase.LoadAllAssetsAtPath(assetPath)
                    .OfType<AnimationClip>()
                    .Where(c => !c.name.StartsWith("__preview__"))
                    .ToList();
                if (clips.Count == 0) continue;

                string baseName = Path.GetFileNameWithoutExtension(file);
                foreach (var clip in clips)
                {
                    list.Add(new Source
                    {
                        Category = category,
                        AssetPath = assetPath,
                        // The file name, not the internal clip name: `Manny_Idle_AxisSafe.anim`
                        // holds a clip called "Manny Idle Axis Safe", and spaces in an asset
                        // name are worth avoiding. Names are otherwise kept identical to the
                        // source so the correspondence stays one to one.
                        OutputName = clips.Count == 1 ? baseName : clip.name,
                        Clip = clip,
                    });
                }
            }
        }
        return list;
    }

    static void EnsureFolders()
    {
        if (!AssetDatabase.IsValidFolder(OutputRoot)) AssetDatabase.CreateFolder(SourceRoot, "Mixamo");
        foreach (var category in Categories)
            if (!AssetDatabase.IsValidFolder(OutputRoot + "/" + category))
                AssetDatabase.CreateFolder(OutputRoot, category);
    }

    // ------------------------------------------------------------------- rigs

    /// <summary>
    /// Both skeletons instantiated and measured once, reused across every clip.
    /// The source is normalised to the in-game axis convention here; see the
    /// class comment for why that is not optional.
    /// </summary>
    sealed class Rigs : IDisposable
    {
        public GameObject SrcGo, TgtGo;
        public Transform[] Src, Tgt;
        public Quaternion[] SrcRest, TgtRest;
        public Transform SrcRootBone, SrcPelvis, TgtHips;
        public Vector3 SrcRestPelvis, TgtRestHips;
        public float HipScale;

        // [0] = left, [1] = right
        public Transform[] SrcBall = new Transform[2], SrcThigh = new Transform[2], SrcFoot = new Transform[2];
        public Transform[] TgtUpLeg = new Transform[2], TgtLeg = new Transform[2], TgtFoot = new Transform[2], TgtToe = new Transform[2];
        public bool[] IsLegBone;

        /// <summary>Distance from each mapped bone to the far end of its own subtree, and the keyframe-reduction tolerance that follows from it.</summary>
        public float[] Reach, TolDeg;

        public float LastRootDeviationDeg, LastRootDeviationM;

        /// <summary>The `root` bone's local rotation as imported; the frame everything is measured in.</summary>
        public Quaternion RootRest;

        Quaternion rootBaseline;
        bool haveRootBaseline;

        public static Rigs Create()
        {
            var srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(SourceModel);
            var tgtAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TargetModel);
            if (srcAsset == null) throw new InvalidOperationException("source model missing: " + SourceModel);
            if (tgtAsset == null) throw new InvalidOperationException("target model missing: " + TargetModel);

            var r = new Rigs();
            r.SrcGo = UnityEngine.Object.Instantiate(srcAsset);
            r.TgtGo = UnityEngine.Object.Instantiate(tgtAsset);
            r.SrcGo.hideFlags = HideFlags.HideAndDontSave;
            r.TgtGo.hideFlags = HideFlags.HideAndDontSave;

            // Skinning matrices are refreshed by the player loop, which does not run
            // for a PreviewRenderUtility scene. Without this the look sheets rendered
            // the source rig frozen -- measured: the head dropped from 1.5679 to 0.5063
            // between two sampled frames of a roll and the rendered image changed by
            // 0 pixels out of 21,600. That reads exactly like a retarget that did not
            // move anything, which is the one failure this whole tool exists to catch,
            // so it is worth the two lines even though only the picture needs them.
            foreach (var go in new[] { r.SrcGo, r.TgtGo })
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }

            var srcMap = Index(r.SrcGo);
            var tgtMap = Index(r.TgtGo);

            // Both models are left exactly as imported. An earlier version moved the
            // source's axis conversion from the model root onto the `root` bone to
            // match the in-game rig; the world frame that produced was identical, but
            // rotating the model root invalidates the skinned bounds baked against it
            // and the look sheets then rendered the source frozen while its bones were
            // in fact posed correctly -- an artefact that reads exactly like a broken
            // retarget. Neutralising the `root` bone per frame (below) reaches the same
            // frame without touching anything the renderer depends on.
            r.SrcGo.transform.localPosition = Vector3.zero;
            r.TgtGo.transform.localPosition = Vector3.zero;

            if (!srcMap.TryGetValue("root", out r.SrcRootBone))
                throw new InvalidOperationException("source rig has no `root` bone");
            r.RootRest = r.SrcRootBone.localRotation;

            int n = BoneMap.Length;
            r.Src = new Transform[n]; r.Tgt = new Transform[n];
            r.SrcRest = new Quaternion[n]; r.TgtRest = new Quaternion[n];
            r.IsLegBone = new bool[n];

            var seen = new HashSet<Transform>();
            for (int i = 0; i < n; i++)
            {
                var parts = BoneMap[i].Split('|');
                Transform a, b;
                if (!srcMap.TryGetValue(parts[0], out a)) throw new InvalidOperationException("source bone missing: " + parts[0]);
                if (!tgtMap.TryGetValue(parts[1], out b)) throw new InvalidOperationException("target bone missing: " + parts[1]);
                r.Src[i] = a; r.Tgt[i] = b;
                r.SrcRest[i] = a.rotation; r.TgtRest[i] = b.rotation;

                // A target bone whose parent is mapped must be solved after it, or its
                // local rotation is computed against a stale parent.
                if (b.parent != r.TgtGo.transform && !seen.Contains(b.parent) && IsMappedTarget(tgtMap, b.parent))
                    throw new InvalidOperationException("BoneMap out of hierarchy order at " + parts[1]);
                seen.Add(b);
            }

            r.SrcPelvis = srcMap["pelvis"];
            r.TgtHips = tgtMap["mixamorig:Hips"];
            r.SrcRestPelvis = r.SrcPelvis.position;
            r.TgtRestHips = r.TgtHips.position;
            r.HipScale = r.TgtRestHips.y / r.SrcRestPelvis.y;

            string[] srcBall = { "ball_l", "ball_r" };
            string[] srcThigh = { "thigh_l", "thigh_r" };
            string[] srcFoot = { "foot_l", "foot_r" };
            string[] tgtUp = { "mixamorig:LeftUpLeg", "mixamorig:RightUpLeg" };
            string[] tgtLo = { "mixamorig:LeftLeg", "mixamorig:RightLeg" };
            string[] tgtFt = { "mixamorig:LeftFoot", "mixamorig:RightFoot" };
            string[] tgtTo = { "mixamorig:LeftToeBase", "mixamorig:RightToeBase" };
            for (int s = 0; s < 2; s++)
            {
                r.SrcBall[s] = srcMap[srcBall[s]];
                r.SrcThigh[s] = srcMap[srcThigh[s]];
                r.SrcFoot[s] = srcMap[srcFoot[s]];
                r.TgtUpLeg[s] = tgtMap[tgtUp[s]];
                r.TgtLeg[s] = tgtMap[tgtLo[s]];
                r.TgtFoot[s] = tgtMap[tgtFt[s]];
                r.TgtToe[s] = tgtMap[tgtTo[s]];
            }
            for (int i = 0; i < n; i++)
                r.IsLegBone[i] = r.Tgt[i] == r.TgtUpLeg[0] || r.Tgt[i] == r.TgtLeg[0]
                              || r.Tgt[i] == r.TgtUpLeg[1] || r.Tgt[i] == r.TgtLeg[1];

            // Measured on the rest pose, before anything is posed.
            r.Reach = new float[n];
            r.TolDeg = new float[n];
            for (int i = 0; i < n; i++)
            {
                float reach = 0f;
                foreach (var d in r.Tgt[i].GetComponentsInChildren<Transform>(true))
                    reach = Mathf.Max(reach, Vector3.Distance(d.position, r.Tgt[i].position));
                r.Reach[i] = Mathf.Max(reach, 1e-3f);
                r.TolDeg[i] = Mathf.Clamp(Mathf.Rad2Deg * (ReachErrorBudgetM / r.Reach[i]), MinToleranceDeg, MaxToleranceDeg);
            }

            return r;
        }

        static bool IsMappedTarget(Dictionary<string, Transform> map, Transform t)
        {
            foreach (var entry in BoneMap)
            {
                Transform b;
                if (map.TryGetValue(entry.Split('|')[1], out b) && b == t) return true;
            }
            return false;
        }

        static Dictionary<string, Transform> Index(GameObject go)
        {
            var map = new Dictionary<string, Transform>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (!map.ContainsKey(t.name)) map[t.name] = t;
            return map;
        }

        public string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "source {0}\ntarget {1}\nbones mapped {2}   hip scale {3:F4}  (pelvis {4:F4} -> hips {5:F4})\n" +
                "leg length (thigh->ankle) source {6:F4} target {7:F4}   ankle height source {8:F4} target {9:F4}",
                SourceModel, TargetModel, BoneMap.Length, HipScale, SrcRestPelvis.y, TgtRestHips.y,
                SrcThigh[0].position.y - SrcFoot[0].position.y,
                TgtUpLeg[0].position.y - TgtFoot[0].position.y,
                SrcFoot[0].position.y, TgtFoot[0].position.y);
        }

        /// <summary>
        /// Poses the source from the clip, then drives the target from it.
        /// Returns false when the clip moves the `root` bone off the rest
        /// convention -- that would be real root motion silently discarded, and
        /// none of these twenty clips has any (5-3: movement is in place).
        /// </summary>
        public bool PoseFrame(AnimationClip clip, float time, bool footFix)
        {
            clip.SampleAnimation(SrcGo, time);

            // The `root` bone is where the clips disagree: the Walk and Run FBX drive
            // it to (270, 0, 0) and the Idle and Roll `.anim` never touch it, so it
            // carries an axis convention rather than motion. What must hold is that it
            // carries *only* that -- a constant rotation and no travel -- and then it
            // can be neutralised to the rig's own rest so all twenty clips land in one
            // frame. Anything else is real root motion about to be discarded silently,
            // which is what the deviation number reports.
            if (!haveRootBaseline) { rootBaseline = SrcRootBone.localRotation; haveRootBaseline = true; }
            LastRootDeviationDeg = Mathf.Max(LastRootDeviationDeg, Quaternion.Angle(SrcRootBone.localRotation, rootBaseline));
            LastRootDeviationM = Mathf.Max(LastRootDeviationM, SrcRootBone.localPosition.magnitude);
            SrcRootBone.localRotation = RootRest;
            SrcRootBone.localPosition = Vector3.zero;

            TgtHips.position = TgtRestHips + (SrcPelvis.position - SrcRestPelvis) * HipScale;
            for (int i = 0; i < Src.Length; i++)
                Tgt[i].rotation = Src[i].rotation * Quaternion.Inverse(SrcRest[i]) * TgtRest[i];

            if (footFix) { FixFoot(0); FixFoot(1); }

            return LastRootDeviationDeg <= RootDeviationLimitDeg && LastRootDeviationM <= RootDeviationLimitM;
        }

        public void ResetRootDeviation() { LastRootDeviationDeg = 0f; LastRootDeviationM = 0f; haveRootBaseline = false; }

        /// <summary>
        /// Drives the target's toe to the height the source's toe has, and does
        /// nothing else. The ankle is translated vertically and the foot's FK
        /// world rotation is restored afterwards, so the toe moves by exactly the
        /// same amount as the ankle -- the correction is closed form and the foot
        /// keeps the orientation the transfer gave it.
        /// </summary>
        void FixFoot(int side)
        {
            float srcToeY = SrcBall[side].position.y;
            float w = Mathf.InverseLerp(ContactFadeHeight, ContactFullHeight, srcToeY);
            if (w <= 0f) return;

            float delta = (srcToeY - TgtToe[side].position.y) * w;
            if (Mathf.Abs(delta) < 1e-5f) return;

            Vector3 target = TgtFoot[side].position + new Vector3(0f, delta, 0f);
            Quaternion footWorld = TgtFoot[side].rotation;
            TwoBoneIk(TgtUpLeg[side], TgtLeg[side], TgtFoot[side], target);
            TgtFoot[side].rotation = footWorld;
        }

        public void Dispose()
        {
            if (SrcGo != null) UnityEngine.Object.DestroyImmediate(SrcGo);
            if (TgtGo != null) UnityEngine.Object.DestroyImmediate(TgtGo);
        }
    }

    /// <summary>
    /// Analytic two-bone IK: bend the joint to the distance the target needs,
    /// then swing the whole limb so the end lands on it. Bone lengths are read
    /// from the current pose rather than assumed, and the reach is clamped, so an
    /// unreachable target straightens the limb instead of stretching it.
    /// </summary>
    static void TwoBoneIk(Transform a, Transform b, Transform c, Vector3 target)
    {
        Vector3 pa = a.position, pb = b.position, pc = c.position;
        float lab = Vector3.Distance(pa, pb), lcb = Vector3.Distance(pb, pc);
        if (lab < 1e-5f || lcb < 1e-5f) return;

        float lat = Mathf.Clamp(Vector3.Distance(pa, target), Mathf.Abs(lab - lcb) + 1e-4f, lab + lcb - 1e-4f);

        float ac0 = AngleRad(pc - pa, pb - pa);
        float ba0 = AngleRad(pa - pb, pc - pb);
        float ac1 = Mathf.Acos(Mathf.Clamp((lcb * lcb - lab * lab - lat * lat) / (-2f * lab * lat), -1f, 1f));
        float ba1 = Mathf.Acos(Mathf.Clamp((lat * lat - lab * lab - lcb * lcb) / (-2f * lab * lcb), -1f, 1f));

        Vector3 axis = Vector3.Cross(pc - pa, pb - pa);
        if (axis.sqrMagnitude < 1e-12f) axis = Vector3.Cross(pc - pa, Vector3.forward);
        if (axis.sqrMagnitude < 1e-12f) return;
        axis.Normalize();

        a.rotation = Quaternion.AngleAxis((ac1 - ac0) * Mathf.Rad2Deg, axis) * a.rotation;
        b.rotation = Quaternion.AngleAxis((ba1 - ba0) * Mathf.Rad2Deg, axis) * b.rotation;

        Vector3 reached = c.position;
        Vector3 from = reached - a.position, to = target - a.position;
        if (from.sqrMagnitude > 1e-12f && to.sqrMagnitude > 1e-12f)
            a.rotation = Quaternion.FromToRotation(from, to) * a.rotation;
    }

    static float AngleRad(Vector3 u, Vector3 v)
    {
        return Mathf.Acos(Mathf.Clamp(Vector3.Dot(u.normalized, v.normalized), -1f, 1f));
    }

    // -------------------------------------------------------------- conversion

    static string Convert(Rigs rigs, Source s)
    {
        var clip = s.Clip;
        int frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * clip.frameRate));
        int n = BoneMap.Length;

        var times = new float[frames + 1];
        var rot = new Quaternion[n][];
        for (int i = 0; i < n; i++) rot[i] = new Quaternion[frames + 1];
        var hipsPos = new Vector3[frames + 1];

        rigs.ResetRootDeviation();
        bool rootOk = true;
        for (int f = 0; f <= frames; f++)
        {
            float t = clip.length * f / frames;
            times[f] = t;
            rootOk &= rigs.PoseFrame(clip, t, true);

            hipsPos[f] = rigs.TgtHips.localPosition;

            for (int i = 0; i < n; i++)
            {
                Quaternion q = rigs.Tgt[i].localRotation;
                // Keep the sign continuous with the previous frame so the four component
                // curves interpolate along the short arc -- which is also what makes the
                // reduction below able to test with a plain component lerp.
                if (f > 0 && Quaternion.Dot(q, rot[i][f - 1]) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                rot[i][f] = q;
            }
        }

        var outClip = new AnimationClip { frameRate = clip.frameRate, name = s.OutputName };
        int keptKeys = 0, totalKeys = 0;
        for (int i = 0; i < n; i++)
        {
            string path = PathOf(rigs.TgtGo.transform, rigs.Tgt[i]);
            // One key set for all four components: Unity interpolates them
            // independently, so they must share their key times or the normalised
            // result between keys is not a rotation on the intended arc.
            var keep = ReduceRotation(times, rot[i], rigs.TolDeg[i]);
            keptKeys += keep.Count * 4; totalKeys += (frames + 1) * 4;
            SetCurve(outClip, path, "m_LocalRotation.x", times, Component(rot[i], 0), keep);
            SetCurve(outClip, path, "m_LocalRotation.y", times, Component(rot[i], 1), keep);
            SetCurve(outClip, path, "m_LocalRotation.z", times, Component(rot[i], 2), keep);
            SetCurve(outClip, path, "m_LocalRotation.w", times, Component(rot[i], 3), keep);
        }
        {
            string hipsPath = PathOf(rigs.TgtGo.transform, rigs.TgtHips);
            var keep = ReducePosition(times, hipsPos, PositionToleranceM);
            keptKeys += keep.Count * 3; totalKeys += (frames + 1) * 3;
            SetCurve(outClip, hipsPath, "m_LocalPosition.x", times, Component(hipsPos, 0), keep);
            SetCurve(outClip, hipsPath, "m_LocalPosition.y", times, Component(hipsPos, 1), keep);
            SetCurve(outClip, hipsPath, "m_LocalPosition.z", times, Component(hipsPos, 2), keep);
        }

        // EnsureQuaternionContinuity() is deliberately NOT called. It flips key values
        // to keep successive keys on the same hemisphere, but it does not revise the
        // tangents, and the tangents here are computed from the values it flips -- so
        // on the curves it touches, the segment either side of a flipped key stops
        // being the straight line the reduction verified. Measured: with the call in,
        // shoulder and forearm curves drifted 11-16 mm on the roll clips; without it,
        // the same clips drift 2.8-6.8 mm. It is unnecessary in the first place because
        // the samples are made sign-continuous frame by frame above, and the reduction
        // cannot join two keys across a flip without failing its own tolerance test.
        //
        // This cost an hour because the first check compared only each clip's *worst*
        // bone, and that was always a fingertip whose tolerance is clamped wide enough
        // to hide the difference. Per-bone comparison is what separated them.

        // Read the curves back and evaluate them at every source frame. This
        // separates "the reduction dropped too much" from "writing the curves did
        // not preserve what was reduced" -- the two were indistinguishable from the
        // round-trip number alone, and the second turned out to be the real one.
        float curveFit = 0f; string curveFitAt = "-";
        for (int i = 0; i < n; i++)
        {
            string path = PathOf(rigs.TgtGo.transform, rigs.Tgt[i]);
            var cx = AnimationUtility.GetEditorCurve(outClip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation.x"));
            var cy = AnimationUtility.GetEditorCurve(outClip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation.y"));
            var cz = AnimationUtility.GetEditorCurve(outClip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation.z"));
            var cw = AnimationUtility.GetEditorCurve(outClip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation.w"));
            if (cx == null) continue;
            for (int f = 0; f <= frames; f++)
            {
                var q = new Quaternion(cx.Evaluate(times[f]), cy.Evaluate(times[f]), cz.Evaluate(times[f]), cw.Evaluate(times[f]));
                float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                if (m < 1e-8f) continue;
                q = new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
                float d = Quaternion.Angle(q, rot[i][f]);
                if (d > curveFit) { curveFit = d; curveFitAt = rigs.Tgt[i].name.Replace("mixamorig:", "") + " f" + f + " keys " + cx.length; }
            }
        }

        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.startTime = 0f;
        settings.stopTime = outClip.length;
        AnimationUtility.SetAnimationClipSettings(outClip, settings);

        // Overwrite in place when the asset already exists, so re-running the tool
        // does not invalidate references held by controllers or prefabs.
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(s.OutputPath);
        if (existing != null)
        {
            EditorUtility.CopySerialized(outClip, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(outClip);
        }
        else
        {
            AssetDatabase.CreateAsset(outClip, s.OutputPath);
        }

        string status = rootOk ? "ok" : string.Format(CultureInfo.InvariantCulture,
            "ROOT MOTION DISCARDED ({0:F2} deg, {1:F4} m) -- clip is not in place", rigs.LastRootDeviationDeg, rigs.LastRootDeviationM);
        if (!rootOk) Debug.LogError("MixamoClipRetarget: " + s.OutputName + " " + status);

        return string.Format(CultureInfo.InvariantCulture, "{0,-34} {1,4} frames  keys {2,6}/{3,-6} ({4,4:P0})  curve fit {5:F3} deg at {6,-24} [{7}]",
            s.OutputName, frames, keptKeys, totalKeys, (float)keptKeys / totalKeys, curveFit, curveFitAt, status);
    }

    static float[] Component(Quaternion[] source, int c)
    {
        var v = new float[source.Length];
        for (int i = 0; i < source.Length; i++) v[i] = source[i][c];
        return v;
    }

    static float[] Component(Vector3[] source, int c)
    {
        var v = new float[source.Length];
        for (int i = 0; i < source.Length; i++) v[i] = source[i][c];
        return v;
    }

    static void SetCurve(AnimationClip clip, string path, string property, float[] times, float[] values, List<int> keep)
    {
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), property), MakeLinearCurve(times, values, keep));
    }

    /// <summary>
    /// Linear tangents over the kept keys. Hermite with both endpoint slopes set
    /// to the chord slope degenerates to the chord, so the emitted curve is the
    /// piecewise-linear one the reduction tested against -- no overshoot, and the
    /// tolerance is a real bound rather than an estimate.
    /// </summary>
    static AnimationCurve MakeLinearCurve(float[] times, float[] values, List<int> keep)
    {
        var keys = new Keyframe[keep.Count];
        for (int i = 0; i < keep.Count; i++)
        {
            int idx = keep[i];
            float inSlope = 0f, outSlope = 0f;
            if (i > 0) { int p = keep[i - 1]; inSlope = (values[idx] - values[p]) / Mathf.Max(1e-6f, times[idx] - times[p]); }
            if (i < keep.Count - 1) { int q = keep[i + 1]; outSlope = (values[q] - values[idx]) / Mathf.Max(1e-6f, times[q] - times[idx]); }
            if (i == 0) inSlope = outSlope;
            if (i == keep.Count - 1) outSlope = inSlope;
            keys[i] = new Keyframe(times[idx], values[idx], inSlope, outSlope);
        }
        return new AnimationCurve(keys);
    }

    /// <summary>
    /// Greedy segment fit: extend a segment while every frame inside it is
    /// reproduced, within tolerance, by the component lerp Unity will perform
    /// between the segment's two keys.
    /// </summary>
    static List<int> ReduceRotation(float[] times, Quaternion[] values, float toleranceDeg)
    {
        return Reduce(times, (a, b, k, u) => Quaternion.Angle(Nlerp(values[a], values[b], u), values[k]) <= toleranceDeg);
    }

    static List<int> ReducePosition(float[] times, Vector3[] values, float toleranceM)
    {
        return Reduce(times, (a, b, k, u) => Vector3.Distance(Vector3.Lerp(values[a], values[b], u), values[k]) <= toleranceM);
    }

    static List<int> Reduce(float[] times, Func<int, int, int, float, bool> within)
    {
        int count = times.Length;
        var keep = new List<int> { 0 };
        if (count <= 1) return keep;

        int last = 0;
        while (last < count - 1)
        {
            int best = last + 1;
            for (int j = last + 2; j < count; j++)
            {
                float span = times[j] - times[last];
                bool ok = span > 1e-6f;
                for (int k = last + 1; k < j && ok; k++)
                    ok = within(last, j, k, (times[k] - times[last]) / span);
                if (!ok) break;
                best = j;
            }
            keep.Add(best);
            last = best;
        }
        return keep;
    }

    static Quaternion Nlerp(Quaternion a, Quaternion b, float u)
    {
        float x = a.x + (b.x - a.x) * u, y = a.y + (b.y - a.y) * u, z = a.z + (b.z - a.z) * u, w = a.w + (b.w - a.w) * u;
        float m = Mathf.Sqrt(x * x + y * y + z * z + w * w);
        return m < 1e-8f ? a : new Quaternion(x / m, y / m, z / m, w / m);
    }

    static string PathOf(Transform root, Transform t)
    {
        var parts = new List<string>();
        while (t != null && t != root) { parts.Add(t.name); t = t.parent; }
        parts.Reverse();
        return string.Join("/", parts.ToArray());
    }

    // ---------------------------------------------------------------- verify

    static string Verify(Rigs rigs, Source s)
    {
        var written = AssetDatabase.LoadAssetAtPath<AnimationClip>(s.OutputPath);
        if (written == null) return s.OutputName + ": MISSING " + s.OutputPath;

        var clip = s.Clip;
        int frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * clip.frameRate));
        int n = BoneMap.Length;

        // Path binding. A Generic clip binds by transform path, so a clip that
        // resolves on the mannequin has not actually been retargeted (rule 9).
        var tgtAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TargetModel);
        var srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(SourceModel);
        var paths = AnimationUtility.GetCurveBindings(written).Select(b => b.path).Distinct().ToList();
        int onTarget = paths.Count(p => tgtAsset.transform.Find(p) != null);
        int onSource = paths.Count(p => srcAsset.transform.Find(p) != null);

        float fkContact = 0f, shippedContact = 0f, fkMinToe = 9f, shippedMinToe = 9f;
        float nonLegError = 0f, legError = 0f;
        string nonLegErrorAt = "-";
        var travel = new Dictionary<string, float>();
        var previous = new Dictionary<string, Vector3>();
        string[] watched = { "mixamorig:Hips", "mixamorig:Spine1", "mixamorig:LeftHand", "mixamorig:RightHand", "mixamorig:LeftFoot", "mixamorig:Head" };

        // Everything that judges the result is measured on this instance, driven by
        // the clip that ships. An earlier version compared the asset against a
        // freshly re-derived in-memory pose instead, which was a mistake: when the
        // two disagreed there was no way to tell which side was wrong, and chasing
        // one such disagreement ended with the asset proven correct and the metric
        // discarded. The source rig is the only reference here.
        var check = UnityEngine.Object.Instantiate(tgtAsset);
        check.hideFlags = HideFlags.HideAndDontSave;
        var checkMap = new Dictionary<string, Transform>();
        foreach (var t in check.GetComponentsInChildren<Transform>(true)) if (!checkMap.ContainsKey(t.name)) checkMap[t.name] = t;

        rigs.ResetRootDeviation();
        try
        {
            for (int f = 0; f <= frames; f++)
            {
                float t = clip.length * f / frames;

                // FK only.
                rigs.PoseFrame(clip, t, false);
                for (int side = 0; side < 2; side++)
                {
                    float a = rigs.SrcBall[side].position.y, b = rigs.TgtToe[side].position.y;
                    fkMinToe = Mathf.Min(fkMinToe, b);
                    if (a < 0.02f) fkContact = Mathf.Max(fkContact, Mathf.Abs(b - a));
                }

                // The shipped clip, measured against the same source pose. The source
                // rig is still standing in the frame the FK pass left it in, which is
                // the pose the clip was made from.
                written.SampleAnimation(check, t);

                for (int side = 0; side < 2; side++)
                {
                    float a = rigs.SrcBall[side].position.y;
                    float b = checkMap[side == 0 ? "mixamorig:LeftToeBase" : "mixamorig:RightToeBase"].position.y;
                    shippedMinToe = Mathf.Min(shippedMinToe, b);
                    if (a < 0.02f) shippedContact = Mathf.Max(shippedContact, Mathf.Abs(b - a));
                }

                // Did the source's world orientation actually reach the shipped clip?
                // The legs are excluded from the verdict because the foot correction
                // moves them on purpose; their number is reported so the size of that
                // deliberate deviation stays visible.
                for (int i = 0; i < n; i++)
                {
                    Transform other;
                    if (!checkMap.TryGetValue(rigs.Tgt[i].name, out other)) continue;
                    float d = Quaternion.Angle(other.rotation, rigs.Src[i].rotation * Quaternion.Inverse(rigs.SrcRest[i]) * rigs.TgtRest[i]);
                    if (rigs.IsLegBone[i]) { legError = Mathf.Max(legError, d); continue; }

                    // Judge the displacement, not the angle. A degree at the pinky's
                    // last joint and a degree at the hips are three orders of magnitude
                    // apart on screen, and the reduction budget is a distance for
                    // exactly that reason.
                    float mm = d * Mathf.Deg2Rad * rigs.Reach[i] * 1000f;
                    if (mm > nonLegError)
                    {
                        nonLegError = mm;
                        nonLegErrorAt = string.Format(CultureInfo.InvariantCulture, "{0} f{1} ({2:F2} deg)", rigs.Tgt[i].name.Replace("mixamorig:", ""), f, d);
                    }
                }

                foreach (var name in watched)
                {
                    Vector3 p = checkMap[name].position - checkMap["mixamorig:Hips"].position;
                    if (name == "mixamorig:Hips") p = checkMap[name].position;
                    Vector3 prev;
                    if (previous.TryGetValue(name, out prev))
                        travel[name] = (travel.ContainsKey(name) ? travel[name] : 0f) + Vector3.Distance(p, prev);
                    previous[name] = p;
                }
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(check); }

        var sb = new StringBuilder();
        sb.AppendFormat(CultureInfo.InvariantCulture, "{0}/{1}  {2} frames @ {3} fps\n", s.Category, s.OutputName, frames, clip.frameRate);
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  paths {0}  resolve on monk {1}  resolve on mannequin {2}   root deviation {3:F2} deg / {4:F4} m\n",
            paths.Count, onTarget, onSource, rigs.LastRootDeviationDeg, rigs.LastRootDeviationM);
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  contact error   FK {0,5:F2} cm -> shipped {1,5:F2} cm     min toe Y   FK {2,7:F4} -> shipped {3,7:F4}\n",
            fkContact * 100f, shippedContact * 100f, fkMinToe, shippedMinToe);
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  drift vs source   non-leg {0:F2} mm at {1}   leg turned by IK {2:F2} deg\n",
            nonLegError, nonLegErrorAt, legError);
        sb.Append("  travel");
        foreach (var name in watched)
            sb.AppendFormat(CultureInfo.InvariantCulture, "  {0} {1:F3}", name.Replace("mixamorig:", ""), travel.ContainsKey(name) ? travel[name] : 0f);
        sb.AppendLine();

        var problems = new List<string>();
        if (onTarget != paths.Count) problems.Add("paths do not resolve on the monk");
        if (onSource != 0) problems.Add("paths still resolve on the mannequin");
        if (rigs.LastRootDeviationDeg > RootDeviationLimitDeg || rigs.LastRootDeviationM > RootDeviationLimitM) problems.Add("root motion discarded");
        // The transfer itself is exact, so this number is the keyframe reduction and
        // nothing else. It is an accumulation: the budget is 1 mm at each bone's own
        // subtree end, and a hand sits below five of them, so ~5 mm at the hand is the
        // design and not a defect. The gate is set against what the source already
        // carries -- Unity imported these clips with `animationRotationError: 0.5`
        // (deg), which is 6.5 mm at the shoulder's radius, and every bone here stays
        // under 0.45 deg. Ten millimetres is therefore loose enough to be a
        // regression alarm rather than a running failure, and still tighter than the
        // input.
        if (nonLegError > 10f) problems.Add("drifted past the reduction budget");
        if (shippedContact > fkContact + 1e-4f) problems.Add("foot correction made contact worse");
        if (shippedContact > 0.015f) problems.Add("foot does not reach the floor");
        if (travel.Values.Any(v => v < 1e-4f)) problems.Add("a watched bone does not move");
        sb.AppendLine(problems.Count == 0 ? "  PASS" : "  FAIL: " + string.Join("; ", problems.ToArray()));

        return sb.ToString();
    }

    // ------------------------------------------------------------------ look

    const int CellWidth = 260, CellHeight = 420, SheetFrames = 6;

    static PreviewRenderUtility MakePreview(Rigs rigs)
    {
        var pru = new PreviewRenderUtility();
        pru.camera.clearFlags = CameraClearFlags.SolidColor;
        pru.camera.backgroundColor = new Color(0.13f, 0.14f, 0.16f, 1f);
        pru.camera.fieldOfView = 32f;
        pru.camera.nearClipPlane = 0.05f;
        pru.camera.farClipPlane = 60f;
        pru.lights[0].intensity = 1.5f;
        pru.lights[0].transform.rotation = Quaternion.Euler(35f, 200f, 0f);
        pru.lights[1].intensity = 0.8f;
        pru.lights[1].transform.rotation = Quaternion.Euler(-20f, 20f, 0f);
        pru.AddSingleGO(rigs.SrcGo);
        pru.AddSingleGO(rigs.TgtGo);
        return pru;
    }

    /// <summary>
    /// Renders the source on the mannequin (top row) and the output on the monk
    /// (bottom row) into one sheet. LOOK.md's rule: A and B side by side, and the
    /// numbers sit next to the picture rather than replacing it.
    ///
    /// The two rigs are parked far apart and framed one at a time, rather than
    /// posed apart: the transfer assigns the monk's hips a *world* position, so
    /// moving a rig before posing would fight that assignment. Moving the roots
    /// after the pose translates each rig rigidly and leaves the pose intact.
    /// </summary>
    static bool RenderSheet(PreviewRenderUtility pru, Rigs rigs, Source s)
    {
        var written = AssetDatabase.LoadAssetAtPath<AnimationClip>(s.OutputPath);
        if (written == null) return false;

        Texture2D sheet = null;
        try
        {
            sheet = new Texture2D(CellWidth * SheetFrames, CellHeight * 2, TextureFormat.RGBA32, false);
            var clip = s.Clip;
            rigs.ResetRootDeviation();

            for (int f = 0; f < SheetFrames; f++)
            {
                float t = clip.length * f / SheetFrames;
                // Top row is the source rig under the source clip; bottom row is the
                // monk under the clip that ships, not under a live transfer. A sheet
                // drawn from the in-memory transfer would look right even if writing
                // the asset had gone wrong.
                rigs.PoseFrame(clip, t, false);
                written.SampleAnimation(rigs.TgtGo, t);

                rigs.SrcGo.transform.position = new Vector3(-4f, 0f, 0f);
                rigs.TgtGo.transform.position = new Vector3(4f, 0f, 0f);

                Blit(sheet, RenderCell(pru, new Vector3(-4f, 0.95f, 0f)), f * CellWidth, CellHeight);
                Blit(sheet, RenderCell(pru, new Vector3(4f, 0.95f, 0f)), f * CellWidth, 0);

                rigs.SrcGo.transform.position = Vector3.zero;
                rigs.TgtGo.transform.position = Vector3.zero;
            }

            sheet.Apply();
            File.WriteAllBytes(Path.Combine(LookDir, s.Category + "_" + s.OutputName + ".png"), sheet.EncodeToPNG());
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("MixamoClipRetarget: look sheet failed for " + s.OutputName + ": " + e.Message);
            return false;
        }
        finally
        {
            if (sheet != null) UnityEngine.Object.DestroyImmediate(sheet);
        }
    }

    static Texture2D RenderCell(PreviewRenderUtility pru, Vector3 centre)
    {
        // Near profile, not front. Both characters face +Z, and a frontal view
        // foreshortens exactly the thing these clips are made of -- the first sheets
        // rendered at 202 deg made a walk cycle look like a stand.
        var rot = Quaternion.Euler(4f, 245f, 0f);
        pru.camera.transform.rotation = rot;
        pru.camera.transform.position = centre - rot * Vector3.forward * 2.9f;
        pru.BeginStaticPreview(new Rect(0f, 0f, CellWidth, CellHeight));
        pru.Render(true);
        return pru.EndStaticPreview();
    }

    static void Blit(Texture2D sheet, Texture2D cell, int x, int y)
    {
        if (cell == null) return;
        int w = Mathf.Min(cell.width, sheet.width - x);
        int h = Mathf.Min(cell.height, sheet.height - y);
        if (w > 0 && h > 0) sheet.SetPixels(x, y, w, h, cell.GetPixels(0, 0, w, h));
        UnityEngine.Object.DestroyImmediate(cell);
    }
}
