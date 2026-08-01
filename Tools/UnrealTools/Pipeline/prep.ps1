<#
.SYNOPSIS
    Generated mesh -> a candidate skin.ps1 can transfer onto, plus its texture.

.DESCRIPTION
    Steps 3 and 4 of CHARACTER_PIPELINE.md section 3. Decimates the generated mesh,
    scales it to the donor's mesh height, lines its torso up with the donor's, and
    writes an FBX. Also pulls the base colour out of the source, because the
    texture does not survive the UE round-trip and has to reach Unity separately.

    Feed the result to skin.ps1:

        .\Pipeline\prep.ps1 -Source Monk.glb -Out tmp\Monk_prep.fbx
        .\Pipeline\skin.ps1 -Candidate tmp\Monk_prep.fbx -ExportFbx tmp\Monk_skinned.fbx

.PARAMETER Source
    The generated mesh. .glb/.gltf straight from the generator, or .fbx.

.PARAMETER Out
    Where to write the prepared FBX.

.PARAMETER Tris
    Decimation target. Default 40000, which sits in the same band as the warrior
    (34,519). CHARACTER_PIPELINE.md section 6 warns against absolute caps -- the
    warrior is the reference, not a hard limit.

.PARAMETER Donor
    Mesh to align against. Defaults to the repository's standard skeleton, the same
    file skin.ps1 transfers from, so the two cannot drift apart.

.PARAMETER TextureDir
    Where to write the extracted base colour. Skipped when not given.

.PARAMETER SkipPoseGate
    Do not check the prepared mesh against the donor's A-pose. The check is the
    cheap way to catch a generated mesh whose arms are in the wrong place: weight
    transfer binds to the nearest donor surface, so an arm that is not where the
    donor's arm is takes its weights from whatever else is nearby, and none of that
    shows until a clip plays. Monk v1 got through without it and cost a full
    generate-skin-import-play round trip to diagnose. Skip only to inspect a mesh
    you already know is off.

.PARAMETER FitPose
    Move the arms onto the donor's A-pose before the gate looks at them, using the
    donor's own joints (pose_fit.py). Off by default so a run says plainly whether
    the mesh arrived in the right pose or was put there.

    Expect to need it. This step used to be refused on the grounds that "the mesh
    has no rig to rotate" and that the pose is fixed at the concept and generation
    steps -- and monk v2 tested that: the prompt was rewritten from the v1
    measurement and thirteen concepts were generated. Palm angle came down from
    83 to 30 degrees; hand depth, which is the one that comes from the UE A-pose
    bending the elbow 141 degrees, went 15.2 cm to 13.3 against a 6 cm limit. An
    image generator does not draw that elbow. The candidate has no rig but the
    donor does, so its arms can be moved there directly.

.EXAMPLE
    .\Pipeline\prep.ps1 -Source ..\..\tmp\Monk.glb -Out ..\..\tmp\Monk_prep.fbx -TextureDir ..\..\tmp
.EXAMPLE
    .\Pipeline\prep.ps1 -Source Monk_v2.glb -Out tmp\Monk_v3_prep.fbx -FitPose
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Out,
    [int]$Tris = 40000,
    [string]$Donor,
    [string]$TextureDir,
    [string]$TextureName = "BaseColor",
    [switch]$SkipPoseGate,
    [switch]$FitPose,
    [string]$BlenderExe
)

$ErrorActionPreference = "Stop"

$PipelineDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectDir = Split-Path -Parent $PipelineDir
$RepoRoot = Split-Path -Parent (Split-Path -Parent $ProjectDir)
$ScriptsDir = Join-Path $PipelineDir "Scripts"

. (Join-Path $PipelineDir "BlenderPath.ps1")

if (-not $Donor) {
    $Donor = Join-Path $RepoRoot "Assets\Characters\Manny\Models\Default\SKM_Manny_Simple.fbx"
}
foreach ($p in @($Source, $Donor)) {
    if (-not (Test-Path $p)) { throw "not found: $p" }
}
$Source = (Resolve-Path $Source).Path
$Donor = (Resolve-Path $Donor).Path

$outDir = Split-Path -Parent $Out
if (-not $outDir) { $outDir = "." }
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
$Out = Join-Path (Resolve-Path $outDir).Path (Split-Path -Leaf $Out)

$blender = Resolve-BlenderExe -Explicit $BlenderExe
Write-Host "== blender : $blender" -ForegroundColor Cyan
Write-Host "== donor   : $Donor" -ForegroundColor Cyan
Write-Host "== source  : $Source" -ForegroundColor Cyan
Write-Host "== target  : $Tris tris -> $Out" -ForegroundColor Cyan

$prep = & $blender -b --factory-startup --python (Join-Path $ScriptsDir "mesh_prep.py") `
                   -- $Donor $Source $Out $Tris 2>&1
$prep | Select-String -Pattern "^(donor |before |scale |torso |decimate |after )" |
        ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }
if (-not ($prep | Select-String -Pattern "^PREP_OK") -or -not (Test-Path $Out)) {
    $prep | Select-Object -Last 25 | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
    throw "mesh prep did not produce $Out"
}
Write-Host "OK -- prepared: $Out" -ForegroundColor Green

# --- Arms onto the donor's A-pose. Between alignment and the gate on purpose: the
#     fit needs the mesh already in the donor's frame, and the gate has to judge
#     what will actually be skinned.
if ($FitPose) {
    Write-Host "== fit arms to donor A-pose" -ForegroundColor Cyan
    $fitted = Join-Path (Split-Path -Parent $Out) ("_fit_" + (Split-Path -Leaf $Out))
    $fit = & $blender -b --factory-startup --python (Join-Path $ScriptsDir "pose_fit.py") `
                      -- $Donor $Out $fitted 2>&1
    $fit | Select-String -Pattern "^FIT " | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }
    if (-not ($fit | Select-String -Pattern "^FIT_OK") -or -not (Test-Path $fitted)) {
        $fit | Select-Object -Last 25 | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
        throw "pose fit did not produce $fitted"
    }
    $fitJson = Join-Path (Split-Path -Parent $Out) "pose_fit.json"
    ($fit | Select-String -Pattern "^FIT_JSON " | Select-Object -First 1) -replace "^FIT_JSON ", "" |
        Set-Content -Path $fitJson -Encoding utf8
    Move-Item -Path $fitted -Destination $Out -Force
    Write-Host "  report: $fitJson" -ForegroundColor Gray
    Write-Host "OK -- fitted: $Out" -ForegroundColor Green
}

# --- A-pose match. Runs on the prepared FBX, because the depth check only means
#     something once the mesh sits in the donor's frame.
$poseFailed = $false
if (-not $SkipPoseGate) {
    Write-Host "== A-pose vs donor" -ForegroundColor Cyan
    $pose = & $blender -b --factory-startup --python (Join-Path $ScriptsDir "pose_probe.py") `
                       -- $Donor $Out 2>&1
    $poseJson = Join-Path (Split-Path -Parent $Out) "pose_probe.json"
    ($pose | Select-String -Pattern "^POSE_JSON " | Select-Object -First 1) -replace "^POSE_JSON ", "" |
        Set-Content -Path $poseJson -Encoding utf8
    $pose | Select-String -Pattern "^POSE (ok|WARN|FAIL) " | ForEach-Object {
        $line = "$_"
        $colour = if ($line -match "^POSE FAIL") { "Red" }
                  elseif ($line -match "^POSE WARN") { "Yellow" }
                  else { "Gray" }
        Write-Host "  $($line -replace '^POSE ', '')" -ForegroundColor $colour
    }
    if (-not ($pose | Select-String -Pattern "^POSE_(OK|FAIL)")) {
        $pose | Select-Object -Last 25 | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
        throw "pose probe did not run"
    }
    $poseFailed = [bool]($pose | Select-String -Pattern "^POSE_FAIL")
    Write-Host "  report: $poseJson" -ForegroundColor Gray
}

if ($TextureDir) {
    if (-not (Test-Path $TextureDir)) { New-Item -ItemType Directory -Force -Path $TextureDir | Out-Null }
    $TextureDir = (Resolve-Path $TextureDir).Path
    $tex = & $blender -b --factory-startup --python (Join-Path $ScriptsDir "extract_texture.py") `
                      -- $Source $TextureDir $TextureName 2>&1
    $tex | Select-String -Pattern "^(TEX |TEX_COUNT|TEX_NONE)" |
           ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }
    Write-Host "  Import it with maxTextureSize set (rule 10) and pair it with the skinned mesh." -ForegroundColor Green
}

# Thrown last on purpose: the FBX and the texture are still written, so a rejected
# candidate can be looked at rather than only read about.
if ($poseFailed) {
    throw ("$Out is not in the donor's A-pose -- do not skin it. " +
           "This is fixed at the concept and generation steps, not here: the mesh " +
           "has no rig to rotate. See CHARACTER_PIPELINE.md section 4-3-3 for what " +
           "the prompt has to say, and pass -SkipPoseGate to override.")
}
