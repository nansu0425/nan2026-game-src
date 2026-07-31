# Retargeting pipeline — FBX → UE5 mannequin → Unity

Takes FBX animation clips, retargets them onto the **UE5 mannequin skeleton the
Unity project already uses**, and exports FBX that Unity imports as a **Generic**
rig. Source skeletons are recognised at run time (`source_profile.py`); both a
**UE4-style skeleton** with a ground `root` bone and a **Mixamo** rig
(`mixamorig:*`, rooted at the hips) have been run through end to end.

This tool lives at `<repo>/Tools/UnrealTools/` — see that folder's
[README](../README.md), which it shares with the skinning tool — and **commits no `.uasset` at
all** — see "Where the target comes from" below. Unity only imports `Assets/`,
so nothing here reaches the game build.

**One batch is one source skeleton.** Mixing them is refused up front, because
it fails quietly otherwise: UE imports each clip against the batch's skeleton and
drops the tracks whose bone names it does not know, so the odd clips out come
through the retarget as a static pose and pass every check but the travel one.
Note that `C:\Assets` itself now holds two skeletons, so a bare
`.\Pipeline\run.ps1` stops at that check — point `-Source` at one set.

Everything runs headless. The only manual step is starting it.

```powershell
.\Pipeline\run.ps1
```

| Flag | Meaning |
|---|---|
| `-Source <path>` | Folder **or single `.fbx`** with the source clips. Defaults to `Pipeline\Input` if it holds any FBX, otherwise `C:\Assets`. Sub-folders of `Pipeline\Input` are not searched, so they work as per-batch staging areas. |
| `-Name <name>` | Logical batch name; drives asset + output folder names. Default `RollCombat`. |
| `-StripPrefix` | Drop the `A_Manny_` prefix from exported file names (`A_Manny_Roar` → `Roar.fbx`). Asset names in UE keep it. `-ExportPrefix <s>` swaps it for something else. |
| `-WithMesh` | **No-op**, kept so existing invocations do not fail. The target mesh is now the repository's own `SKM_Manny_Simple.fbx` and is the pipeline's *input*; re-exporting it would round-trip a file Unity already owns. |
| `-SkipVerify` | Skip the post-export verification pass. |

Results land in `Pipeline\Output\<Name>\`, alongside a generated `UNITY_IMPORT.md`
with the exact Unity import settings.

---

## Why there is a proxy mesh

Two independent reasons, both measured.

**No skinned mesh.** The UE4-style clips carry a full bone hierarchy but no
geometry. An IK Rig requires a `USkeletalMesh`, and both UE import paths refuse
to make one from a geometry-less FBX (`Pipeline\Logs\stage2_probe.json`; re-run
`stage2_probe_import.py` to reproduce). Interchange rejects it outright:
*"When importing only animations, a valid skeleton must be set."*

**Reference pose.** A source that *does* ship a mesh does not help, because UE
takes the imported reference pose from the node transforms **evaluated at t=0**,
not from the file's `BindPose`. Importing `Mutant Roaring.fbx` directly produced
a reference pose of pelvis 80.5 / head 130.0 cm — frame 0 of the roar, a crouch —
while the file's own `BindPose` states 92.6 / 162.9 (its T-pose). The proxy
carries no animation at all, so its reference pose can only be the bind pose.

So `fbx_proxy_builder.py` writes a minimal **ASCII FBX** carrying the source
skeleton verbatim — same hierarchy, same local transforms, including
`PreRotation` — plus a single triangle rigid-bound to the pelvis and an explicit
`BindPose`. UE imports that as a SkeletalMesh, which yields the Skeleton the
animations bind to. The proxy exists only to host the skeleton; it is never
rendered or exported.

`PreRotation` is not optional for a Mixamo rig: 26 of its 37 bones carry one and
only 7 carry a `Lcl Rotation`, so dropping it hands UE a scrambled skeleton.
(No bone has both, so the FBX SDK's `T·Rpre·R` and this pipeline's `T·R·Rpre`
composition agree here — both reproduce the file's `BindPose` to 1.5e-5 cm.)

The imported reference pose reproduces the source's own bind pose to within
rounding — UE4 source: head 160.4 / pelvis 103.5 / foot 8.5 cm; Mixamo: head
162.9 / pelvis 92.6 / foot 15.2 cm, left/right symmetric — which is what makes
the retargeter's automatic pose alignment behave.

## Where the target comes from

The retarget target is **not** a committed `.uasset`. Stage 2 imports it from the
Unity project's own file:

```
<repo>/Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx
        -> /Game/Retarget/Target/<batch>/SKM_Manny_Target
```

Two reasons, both measured.

**It is what Unity actually binds.** UE's exporter writes only the bones the
SkeletalMesh references — 89 of `SK_Mannequin`'s 161. The 72 it drops are Control
Rig correctives (`*_correctiveRoot_*`, `*_twistCor_*`, `bicep`, `knee`,
`weapon_*`) that are never animated, never exported and never bound by Unity.
Targeting the `.uasset` leaves an unstated assumption that the export is lossless
over the 89 that matter; targeting the FBX removes the assumption instead of
trusting it.

**It needs no proxy and hits no reference-pose trap.** `fbx_probe` on the repo
file reports 90 nodes (89 bones + the mesh node), `MESH=YES`, a single
**zero-length** animation stack whose t=0 *is* the bind pose, and UE4/UE5
template match 100 %.

Note that `SourceProfile.needs_proxy` still returns **True** for this file, and
that is not a bug on either side. It is blunt by design — *any* AnimStack forces
a proxy, because on the source side frame 0 is mid-motion. The mannequin trips
that rule on a technicality: its one stack is zero seconds long, so t=0 and the
bind pose are the same thing and there is nothing to read wrongly. Stage 2 wants
that narrow fact, so it asserts the narrow fact instead — skinned mesh present,
longest stack `0.0000s`, `is_standing_bind_pose` true — and leaves `needs_proxy`
alone to keep guarding the source side, where a zero-length stack would mean
there was no animation to retarget in the first place.

Stage 2 asserts all of this rather than assuming it — that the file profiles as
skinned and proxy-free, that the imported bone count matches the FBX, that the
skeleton roots at `root` (root motion depends on it), that the UE5 marker bones
`verify_output.py` keys on are present, and that the reference pose is upright,
symmetric and human-scaled.

The target package is **scoped by batch name** for the same reason
`IK_TARGET_ASSET` is: an unscoped asset survives the first batch, gets held by
that batch's retargeter, and makes the next batch's delete-then-create fail. One
import per batch costs seconds, and it also means the stale-Skeleton hazard
documented below cannot recur on the target side.

> **Trade-off worth knowing.** Because no `.uasset` is committed, the full
> 161-bone `SK_Mannequin` is not reproducible from this repository. If UE-side
> work ever needs it (Control Rig, for instance), take it from a fresh UE 5.8
> Third Person template project — it is free and takes minutes.

## Stages

| Stage | Script | What it does |
|---|---|---|
| 2 | `stage2_acquire.py` | Profile the source, build the proxy FBX, import it, assert bone count / root / bind pose |
| 3–5 | `stage3_retarget.py` | Import the clips, auto-characterize both IK Rigs, build the IK Retargeter |
| 5b–6 | `stage4_batch.py` | Disable the IK pass, configure root motion, batch-retarget |
| 7 | `stage5_export.py` | Export to FBX and write `UNITY_IMPORT.md` |
| 8 | `verify_output.py` | Re-parse the exported FBX and check it |

`run_pipeline.py` chains 2→7 inside one editor session; `run.ps1` drives that and
then runs the verifier. Each stage writes `Pipeline\Logs\<stage>.json`, and
`pipeline_run.json` is the roll-up.

The retargeter setup mirrors what the editor does in
`Engine/Plugins/Animation/IKRig/.../SRetargetAnimAssetsWindow.cpp`:
`set_ik_rig` ×2 → `remove_all_ops` → `add_default_ops` → `auto_map_chains(Exact)`
→ reset target pose → `auto_align_all_bones` → disable "Run IK Rig" → configure
"Root Motion". `add_default_ops` is not optional: in 5.8 a freshly created
retargeter has an **empty op stack** and would do nothing.

## Root motion, two ways

The travel has to end up on the mannequin's `root` bone. How it gets there
depends on whether the source has a ground root of its own, which
`source_profile.has_ground_root` decides (a root bone that is not itself the
pelvis).

| Source | Setting |
|---|---|
| ground `root` (UE4-style) | `CopyFromSourceRoot` + `CopyHeightFromSource` — copies the source root curve, rescaled for the height difference |
| root **is** the pelvis (Mixamo) | `GenerateFromTargetPelvis` + `SnapToGround`, `bMaintainOffsetFromPelvis = false`, `bRotateWithPelvis = false` |

`SourceRoot` must still name a bone that exists even in the second case:
`FIKRetargetRootMotionOp::Initialize` fails the whole op if it cannot resolve it,
and the value is simply unused from then on.

`bMaintainOffsetFromPelvis` defaults to **true** and is wrong here. It keeps the
root at its ref-pose offset from the pelvis *rotated by the pelvis*, so the
~97 cm root→pelvis vector swings the root around whenever the pelvis pitches.
Measured on these roars: root travelled 63–71 cm against 33 cm in the source, and
the remainder landed as 72–75 cm of travel on `pelvis` in the exported FBX. With
it off the root snaps straight under the pelvis: root 34.3–34.6 cm (the 1.04
height ratio), pelvis 0.0 cm.

## How the verification discriminates

Source and target skeletons disagree in two mutually exclusive ways, so a file
cannot pass both directions:

| | not retargeted | retargeted |
|---|---|---|
| `spine_04`, `spine_05`, `neck_02`, `*_twist_02_*` | absent | **present** |
| `hair_*`, `scarf*`, `tail_*`, `belt_acs*` … | present | **gone** |

Feeding the untouched source files to `verify_output.py` fails exactly those
checks, which is what shows the pass on the real output means something:

```bash
python verify_output.py "C:\Assets" "C:\Assets"    # expected: FAIL
```

The source side of the travel comparison is read from the file rather than
assumed: the bone is whatever the source's own root is (`root`, or
`mixamorig:Hips`) and the horizontal plane comes from the file's `UpAxis`, so a
Y-up Mixamo clip is measured across X/Z. UE's exports are Z-up either way.

## Notes and gotchas

* **`-AllowCommandletRendering` is required.** Skeletal *mesh* FBX export asserts
  (`SkinnedMeshComponent.cpp: MeshObject`) under the default Null RHI. Animation
  export is fine without it; the mesh export is not.
* **Do not `raise SystemExit` in a UE python commandlet** — it surfaces as a crash
  callstack. Stages signal failure through their JSON report instead, and each
  report is deleted at stage start so a stale file can never be read as a result.
* **Environment variables do not reach UE's embedded Python.** Run options go
  through `Pipeline\Work\run_options.json` (written by `run.ps1`).
* **Exported FBX carry 89 bones, not `SK_Mannequin`'s 161.** UE's exporter writes
  only the bones `SKM_Manny_Simple` references; the 72 omitted ones are Control
  Rig corrective helpers (`*_correctiveRoot_*`, `*_twistCor_*`, `bicep`, `knee`,
  `weapon_*` …). The mesh and animation exports agree exactly, and every animated
  bone sits at an identical path in both — which is what Unity binds on. This is
  also *why* the target is imported from the repo FBX rather than a `.uasset`
  (see "Where the target comes from").
* **Deleting the source package is not enough to get a fresh Skeleton.**
  `EAL.delete_directory` logs *"Could not remove the directory but its contained
  assets have been removed"* and leaves the `*_Skeleton` package on disk; the
  next import silently **reuses** it and keeps its old reference pose. That hid a
  fixed proxy through two full runs. Stage 2 now deletes asset by asset, retries
  (the Skeleton's `PreviewSkeletalMesh` pointer keeps the mesh alive on the first
  pass), drops this batch's rigs and retargeter first, and asserts the package is
  empty before importing.
* **UE drops the FBX namespace on import**: `mixamorig:Hips` becomes `Hips`, so
  every FBX-name-vs-skeleton-name comparison goes through `strip_namespace`. The
  bone count is unaffected (37 in, 37 out). This is also why UE's
  auto-characterizer matches the Mixamo template — it strips the largest common
  prefix itself (`IKRigAutoCharacterizer.cpp`, `GenerateCleanBoneNames`).
* **Mixamo chain coverage is partial by design.** The auto-characterizer maps
  14 of the mannequin's 29 chains for these clips; the 15 left over are the
  finger chains the source has no bones for (this rig has no left-hand fingers at
  all, and no middle/ring on the right) plus the metacarpals. Those target bones
  keep the retarget pose.
* **Every source clip is internally named `"Unreal Take"`** (Mixamo's are all
  `"mixamo.com"`), so asset names are derived from file names. Without that, every
  clip in a batch would collide.
* `C:\Assets` is only ever read. Nothing outside `Pipeline\`, `Content\Retarget\`
  and two plugin lines in `UnrealTools.uproject` is modified. Clips whose file
  names would make awkward asset names (`Mutant Roaring.fbx`) are copied into
  `Pipeline\Input\<batch>\` under a clean name rather than renamed in place.

## Undo

Delete `Pipeline\Output`, `Pipeline\Work`, `Pipeline\Logs` and `Content\` — all
of it is generated and all of it is gitignored. Nothing outside
`Tools\UnrealTools\` is written to; the repository's `Assets\` tree is only ever
read (the target FBX), exactly as `C:\Assets` is on the source side.
