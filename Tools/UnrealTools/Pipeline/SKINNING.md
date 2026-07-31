# Skinning — unrigged mesh → the project's standard skeleton

> **먼저 `prep.ps1` 로 메시를 준비하세요.** 생성기에서 갓 나온 메시는 폴리곤이
> 과하고 도너와 크기·위치가 다릅니다. 전이는 최근접 표면 기반이라 그 상태로
> 넣으면 품질 상한이 정해져 버립니다.
>
> ```powershell
> .\Pipeline\prep.ps1 -Source Monk.glb -Out tmp\Monk_prep.fbx -TextureDir tmp
> .\Pipeline\skin.ps1 -Candidate tmp\Monk_prep.fbx -ExportFbx tmp\Monk_skinned.fbx
> ```
>
> `prep.ps1` 이 감량 → 도너 높이로 스케일 → **몸통 기준 정렬**(bbox 로 하면 A-pose
> 손끝이 bbox 를 끌고 가 3.1 cm 밀립니다) → FBX 출력을 하고, 덤으로 **베이스 컬러를
> 뽑아 줍니다** — 텍스처는 UE 왕복에서 사라지므로 따로 Unity 로 가야 합니다.

Generative 3D tools produce geometry. The rig they optionally produce is **their
own**, and under rule 9 this project's clips are `Generic` and bind to *transform
paths*, so a mesh on a foreign skeleton cannot play any of them — and fails
silently while doing it. The mesh is the only part worth keeping, so the rigging
step has to be a deterministic transfer onto the standard skeleton.

UE 5.8 ships that transfer and exposes it to Python, so the whole thing runs
headless in the same project as the retargeting pipeline
([README](README.md) · [project README](../README.md)).

```powershell
.\Pipeline\skin.ps1            # transfer (candidate = Dark Knight body)
.\Pipeline\skin.ps1 -Compare   # measure the result against ground truth
.\Pipeline\skin.ps1 -Candidate <fbx>                 # skin some other unrigged mesh
.\Pipeline\skin.ps1 -Candidate <fbx> -ExportFbx <out># ...and take it out to Unity
```

`-ExportFbx` writes the skinned mesh, reads it back to check bones/root/triangles,
then converts it to **Y-up** via `Scripts/fbx_yup.py` and writes `<out>_yup.fbx`.
**That is the file Unity imports, with default import settings.** UE writes Z-up;
ticking Unity's `bakeAxisConversion` instead rotates the vertices and the bind
poses separately, which passes every skeleton check and then shreds the mesh the
moment a clip plays — measured edge stretch p99 11.04 against 1.62 for this path
(ASSET_PIPELINE.md rule 17). `-SkipYup` leaves the Z-up file alone; Blender is
found on PATH, under Program Files, or via `-BlenderExe` / `$env:NAN2026_BLENDER`.

`-Candidate` reaches the stage as `NAN2026_SKIN_CANDIDATE`, because
`-run=pythonscript` owns the commandlet's argument list. It must be **FBX** —
the stage imports it with `AssetTools.import_asset_tasks`. Leave it off for
`-Compare`: the Dark Knight is the only mesh in the repo with hand-authored
weights to score against, so the comparison is meaningless on anything else.

| Script | What it does |
|---|---|
| `Scripts/skin_transfer.py` | Donor mannequin + unrigged candidate → skinned SkeletalMesh |
| `Scripts/skin_weight_compare.py` | Sweeps the transfer settings against hand-authored weights and scores them |

Reports land in `Pipeline\Logs\<stage>.json`, with the human-readable trace in
`Pipeline\Logs\<stage>.log`.

---

## The chain

```
mannequin SkeletalMesh -> DynamicMesh   (donor: geometry + weights + bones)
candidate StaticMesh   -> DynamicMesh   (unrigged geometry)
transfer_bone_weights_from_mesh(donor -> candidate)
DynamicMesh -> new SkeletalMesh asset
```

The donor is the repository's own `Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx`
— the same file the retarget target comes from, so the two tools cannot drift
apart.

`OutputTargetMeshBones.SOURCE_BONES` copies the donor's bone attributes onto the
target as part of the transfer, so there is **no separate skeleton-copy step**.
That also means the result is indexed by the *donor's* bone order, which is why
`skin_weight_compare.py` compares by bone **name** and never by index.

`InpaintWeights` copies weights where the target surface is close enough to the
donor and *solves* smooth weights everywhere else, rather than leaving holes.
`LayeredMeshSupport` retries with a flipped normal when the closest point fails
the normal test — the garment-over-body case.

## What is measured

### The transfer is structurally sound (확인)

The Dark Knight body imported as a **StaticMesh** (i.e. unrigged, exactly as a
generated mesh arrives) and transferred from the mannequin:

| | |
|---|---|
| donor | 48,705 verts |
| candidate | 17,716 verts |
| geometry preserved | 17,716 → 17,716 |
| result | SkeletalMesh, 89 bones, rooted at `root` |
| vertices left unweighted | **0** — in all four swept settings |

A hole would collapse to the origin the moment the mesh is posed, so that last
row is the one hard pass/fail in the tool.

### Coverage is settled by the normal test, not the radius (확인)

The table above is the Dark Knight, which **shares the donor's body shape** — every
vertex finds a close enough neighbour, so the only open question there is *which*
bone it lands on. A generated mesh does not share that shape, and the prior
question bites first: does the vertex get any weight at all?

Swept on the monk body (25,656 verts):

| setting | unweighted | coverage | bones used |
|---|---|---|---|
| `radius 0.05 / normal 30°` (the old fixed default) | **16,015** | **37.58%** | 40 |
| `radius 0.25 / normal 30°` | 15,526 | 39.48% | 48 |
| `radius 0.50 / normal 30°` | 15,526 | 39.48% | 48 |
| `radius -1 / normal 30°` | 15,526 | 39.48% | 48 |
| **`radius -1 / normal -1`** | **0** | **100%** | 48 |

The radius saturates almost immediately; the normal threshold decides everything.
Running the same audit on the donor itself gives **0 unweighted of 48,705**, which is
what says the measurement is sound rather than the mesh being unusual.

So the stage now tries the requested settings, and if they leave holes it retries
once with both limits off, recording the attempts (`transfer_attempts`) and which
settings actually produced the asset (`transfer_options.auto_relaxed`). Coverage is
a hard step: a vertex with no weight collapses to the origin the moment it is posed.

`-NoAutoRelax` turns the retry off when you would rather see the failure.

> Even at 100% only **48 of 89** bones carry weight. 15 of the 41 idle ones are
> expected — `ik_*`, `center_of_mass`, `interaction` and `root` are never skinned,
> and `spine_05` / `thigh_*` / `upperarm_*` lose out to their twist children by the
> donor's own convention. The remaining 26 are finger bones, so fingers do not
> deform individually.

### Quality against ground truth (확인)

The Dark Knight already carries hand-authored weights on the same 89-bone
skeleton, so it can be both answer key and test subject. Copying the same asset
into two DynamicMeshes and transferring onto only one gives an exact per-vertex
correspondence (sample: 4,429 vertices).

| | raw | twist bones folded into their parent |
|---|---|---|
| dominant-bone agreement | 63.9 % | **82.3 %** |
| L1 mean (0 identical, 2 disjoint) | 0.665 | **0.361** |
| L1 median | 0.490 | **0.195** |

**808 of the 1,601 disagreements (50.5 %) are a bone against its own twist
child** — `upperarm_l → upperarm_twist_01_l` alone is 160. That is a rigging
*convention* difference, not an error: the Dark Knight's artist loaded the
parent, the mannequin loads the twist child, and the twist child follows its
parent so the deformation is nearly the same. Reproducing the donor's convention
is what the transfer is supposed to do.

### Tuning is not the lever (확인)

| setting | family agreement | family L1 | cross-family errors |
|---|---|---|---|
| `radius 0.05 / normal 30°` | 82.30 % | 0.3612 | **793** |
| `radius 0.25 / normal 30°` | 82.32 % | 0.3611 | **792** |
| `radius 0.25 / normal 60°` | 81.12 % | 0.3667 | 841 |
| `radius −1 / normal −1` | 80.90 % | 0.3739 | 850 |

Five times the search radius buys **one** fewer error, and loosening the normal
test makes it worse. The substitutions barely move either — `spine_03 → spine_02`
is 84 / 84 / 84 / 83 across the four.

> **So the errors are not "the search failed to find a point".** They are "the
> closest point genuinely belongs to a different bone". What remains sits at
> joint boundaries and on surfaces that stand off the body — `lowerarm →
> upperarm_twist_02` crossing the elbow (107), `spine_02 → pelvis` at the waist
> (49), `head → spine_04` (37, presumably the helmet), `pelvis → thigh_twist_01`
> at the hip (70). Armour thickness pushes the surface away from the donor's bare
> body and the nearest point lands at the wrong height along the limb.
>
> **Quality is bounded by how close the candidate's surface is to the donor's**,
> and no parameter changes that **(추론)**.

The Dark Knight is therefore close to a **worst case** for this method: the parts
that sit *on* the body disagreed 0 % (`foot_l/r`, `ball_l/r`, `calf_twist_02_l/r`,
`middle_03_l`, `thumb_03_l`). 82.3 % is a pessimistic floor, not a typical
figure **(추론)** — a mesh closer to a bare humanoid has not been measured yet.

### Follow-on: chain the transfer for armour (추론, 미검증)

```
mannequin  ->  body (close to the donor, high fidelity)  ->  armour (sits on the body)
```

Transferring armour **directly from the mannequin** turns its thickness into
error. Using the already-skinned body as the donor puts the nearest point back on
a surface that actually corresponds. This is the direction the sweep points; it
has not been tested.

## Gotchas

* **Do not redirect the editor's stdout into `Logs\<stage>.log`.** `ue_report`
  writes that file itself, and the redirect holds the handle: the stage then dies
  with `PermissionError` on its very last line, after every bit of real work has
  already succeeded. `skin.ps1` writes `ue_<stage>_stdout.log` instead.
* **`EditorAssetLibrary.duplicate_asset` returned `None`** when used to create an
  asset for `CopyMeshToSkeletalMesh` to write into, leaving nothing to write to.
  `GeometryScript_NewAssetUtils.create_new_skeletal_mesh_asset_from_mesh` takes
  the Skeleton directly and is the better call anyway — the output binds to the
  donor's Skeleton by construction.
* **Outcome pins are enums, not strings.** Compare against
  `unreal.GeometryScriptOutcomePins.SUCCESS`; `str(outcome)` is
  `"<GeometryScriptOutcomePins.SUCCESS: 1>"`, so a string comparison reports a
  false failure on a call that actually succeeded.
* **`CopyMeshFromSkeletalMesh` welds.** The Dark Knight is 22,422 vertices in
  Unity and 17,716 as a DynamicMesh (UV/normal seams are split in one and shared
  in the other). Fine on its own — but it is why `skin_weight_compare.py` copies
  the *same* asset twice rather than comparing a SkeletalMesh against a
  StaticMesh import, which welds differently and destroys the correspondence.
