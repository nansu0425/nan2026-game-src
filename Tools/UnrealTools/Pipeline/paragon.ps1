<#
.SYNOPSIS
    Extract a Paragon character from UE into files Unity can import, headless.

.DESCRIPTION
    Runs one paragon_<stage>.py as a UE python commandlet and prints the stage
    report. The Paragon content is UE 4.19 and lives under
    Tools/UnrealTools/Content/ParagonSevarog/ -- gitignored, so 1.35 GB of
    .uasset never reaches the repository. Only the extracted FBX and baked
    textures do.

    Stages:
      probe   measure the mesh/skeleton/clips and report the bake + export API
              surface of this engine build. Modifies nothing.
      export  write the mesh, the boss clip set and (attempted) baked material
              textures to Pipeline/Output/Sevarog/, then convert the *mesh* FBX
              to Y-up for Unity (rule 17).
      lod     write LOD1/2/3 mesh variants only (no clips, no bake) and convert
              them to Y-up. For sizing the dress section against Unity's Cloth
              budget without paying for a full export.
      fxexport export the legacy Cascade FX source textures, static meshes and
               reference data. Unity applies bakeAxisConversion only to these
               unskinned FX meshes, so this stage does not require Blender.

.PARAMETER Stage
    Which paragon_<stage>.py to run. Default: probe.

.PARAMETER SkipYup
    Leave the exported mesh Z-up, the way UE writes it. Only for inspecting the
    raw export -- do NOT reach for the importer's bakeAxisConversion instead,
    which passes every skeleton check and then shreds the mesh once a clip plays
    (ASSET_PIPELINE.md rule 17).

.PARAMETER BlenderExe
    Path to blender.exe for the Y-up conversion. Defaults to $env:NAN2026_BLENDER,
    then PATH, then the newest install under Program Files.

.EXAMPLE
    .\Pipeline\paragon.ps1
.EXAMPLE
    .\Pipeline\paragon.ps1 -Stage export
#>
[CmdletBinding()]
param(
    [ValidateSet("probe", "export", "lod", "bakeprobe", "matprobe", "bake",
                 "prepbake", "collectbake", "fxexport")]
    [string]$Stage = "probe",

    [switch]$SkipYup,
    [string]$BlenderExe,

    # Unreal Engine install root. When omitted, prefer NAN2026_UE_ENGINE and
    # then select the newest installed UE_5.x editor found on this machine.
    [string]$EngineDir,

    # Run the stage in the FULL editor instead of the commandlet.
    #
    # Needed by -Stage bake and by nothing else. Render capture inside
    # UnrealEditor-Cmd projects onto the right UV islands and then samples garbage:
    # the baked normal map came out with a correct neutral-blue background and
    # scanline noise inside every island (verified by eye). -AllowCommandletRendering
    # is not enough -- the captures need a real renderer, so the editor has to come
    # up for real. This opens a window and closes it again when the script is done.
    [switch]$Gui,

    # Minutes to wait before giving up. A cold DDC over 1.35 GB of 4.19 content
    # can spend a long time compiling shaders for the layered materials on the
    # first launch; later runs reuse the cache.
    [int]$TimeoutMinutes = 45
)

$ErrorActionPreference = "Stop"

$PipelineDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectDir = Split-Path -Parent $PipelineDir
$ScriptsDir = Join-Path $PipelineDir "Scripts"
$LogsDir = Join-Path $PipelineDir "Logs"

$UProject = Join-Path $ProjectDir "UnrealTools.uproject"
if (-not $EngineDir) {
    if ($env:NAN2026_UE_ENGINE) {
        $EngineDir = $env:NAN2026_UE_ENGINE
    } else {
        $roots = @("C:\Program Files\Epic Games", "D:\Epic Games")
        $installs = foreach ($root in $roots) {
            Get-ChildItem -LiteralPath $root -Directory -Filter "UE_5.*" `
                -ErrorAction SilentlyContinue |
                Where-Object {
                    Test-Path (Join-Path $_.FullName `
                        "Engine\Binaries\Win64\UnrealEditor-Cmd.exe")
                }
        }
        $install = $installs |
            Sort-Object { [version]($_.Name -replace '^UE_', '') } -Descending |
            Select-Object -First 1
        if ($install) {
            $EngineDir = Join-Path $install.FullName "Engine"
        }
    }
}
$EditorCmd = Join-Path $EngineDir "Binaries\Win64\UnrealEditor-Cmd.exe"

foreach ($p in @($UProject, $EditorCmd)) {
    if (-not (Test-Path $p)) { throw "not found: $p" }
}

$content = Join-Path $ProjectDir "Content\ParagonSevarog"
if (-not (Test-Path $content)) {
    throw "Paragon content not found at $content -- copy the Fab vault cache there first."
}

New-Item -ItemType Directory -Force -Path $LogsDir | Out-Null

$stageName = "paragon_$Stage"
$script = Join-Path $ScriptsDir "$stageName.py"
if (-not (Test-Path $script)) { throw "not found: $script" }

# The stdout redirect must NOT collide with the stage's own log file -- ue_report
# writes Logs\<stage>.log itself and holding that handle open kills the stage on
# its last line, after the work has already succeeded (see skin.ps1).
$stdout = Join-Path $LogsDir ("ue_" + $stageName + "_stdout.log")
$report = Join-Path $LogsDir "$stageName.json"
if (Test-Path $report) { Remove-Item $report }

Write-Host "== $stageName (first run can take a while -- cold DDC)" -ForegroundColor Cyan

if ($Gui) {
    # QUIT_EDITOR is appended so the editor closes itself once the script returns;
    # without it the window stays open and this call never comes back.
    $EditorGui = Join-Path $EngineDir "Binaries\Win64\UnrealEditor.exe"
    if (-not (Test-Path $EditorGui)) { throw "not found: $EditorGui" }
    if ($script -match '\s') { throw "script path contains spaces, which -ExecCmds cannot quote here: $script" }

    Write-Host "   (GUI editor -- a window will open and close on its own)" -ForegroundColor DarkGray
    $ueArgs = @(
        "`"$UProject`"",
        "-ExecCmds=py $script, QUIT_EDITOR",
        "-nosplash", "-unattended", "-stdout", "-DDC-ForceMemoryCache"
    )
    $proc = Start-Process -FilePath $EditorGui -ArgumentList $ueArgs -PassThru `
                          -RedirectStandardOutput $stdout -RedirectStandardError "$stdout.err"
} else {
    # -AllowCommandletRendering: skeletal mesh work asserts under the default Null
    # RHI, same as the retarget and skinning pipelines.
    $ueArgs = @(
        "`"$UProject`"",
        "-run=pythonscript",
        "-script=`"$script`"",
        "-unattended", "-nosplash", "-stdout",
        "-DDC-ForceMemoryCache"
    )
    if ($Stage -eq "fxexport") {
        # Source texture/static-mesh/T3D export does not render. Avoid bringing
        # up D3D and compiling thousands of legacy Paragon material shaders.
        $ueArgs += "-NullRHI"
    } else {
        # Skeletal-mesh and material-bake stages require a real RHI.
        $ueArgs += "-AllowCommandletRendering"
    }
    $proc = Start-Process -FilePath $EditorCmd -ArgumentList $ueArgs -NoNewWindow -PassThru `
                          -RedirectStandardOutput $stdout -RedirectStandardError "$stdout.err"
}

if (-not $proc.WaitForExit($TimeoutMinutes * 60 * 1000)) {
    Write-Host "TIMEOUT after $TimeoutMinutes min -- killing the editor" -ForegroundColor Red
    try { $proc.Kill() } catch {}
    Write-Host "see $stdout" -ForegroundColor Red
    exit 1
}

if (-not (Test-Path $report)) {
    Write-Host "DID NOT COMPLETE -- no report at $report" -ForegroundColor Red
    Write-Host "editor exit code: $($proc.ExitCode); see $stdout" -ForegroundColor Red
    exit 1
}

$r = Get-Content $report -Raw | ConvertFrom-Json
foreach ($s in $r.steps) {
    if ($s.ok) { $mark = "OK  "; $color = "Green" } else { $mark = "FAIL"; $color = "Red" }
    Write-Host ("  {0}  {1}" -f $mark, $s.key) -ForegroundColor $color
}
foreach ($p in $r.PSObject.Properties) {
    if ($p.Name -in @("stage", "ok", "steps")) { continue }
    $v = $p.Value
    if ($null -eq $v) { continue }
    if ($v -is [string] -or $v -is [int] -or $v -is [long] -or $v -is [double] -or $v -is [bool]) {
        Write-Host ("  {0,-30} {1}" -f $p.Name, $v) -ForegroundColor Gray
    }
}

if (-not $r.ok) {
    Write-Host "FAILED -- see $report and $($LogsDir)\$stageName.log" -ForegroundColor Red
    exit 1
}

# ------------------------------------------------------------------- Y-up
# UE writes Z-up; Unity wants Y-up. This happens in the file, not in the import
# settings -- see fbx_yup.py and rule 17.
#
# Only the MESH goes through it. fbx_yup.py exports with bake_anim=False, so
# running an animation FBX through it would silently return a file with no
# animation in it. The clips therefore stay exactly as UE wrote them, and whether
# mesh and clips agree on bone rest orientation is settled by playing a clip in
# Unity, not by reasoning about axes here.
if ($Stage -in @("export", "lod") -and -not $SkipYup) {
    . (Join-Path $PipelineDir "BlenderPath.ps1")
    try {
        $blender = Resolve-BlenderExe -Explicit $BlenderExe
    } catch {
        throw "Y-up conversion needs Blender. $($_.Exception.Message) Or pass -SkipYup " +
              "and convert the file yourself -- do NOT reach for bakeAxisConversion " +
              "(ASSET_PIPELINE.md rule 17)."
    }

    $outDir = Join-Path $PipelineDir "Output\Sevarog"
    $yupScript = Join-Path $ScriptsDir "fbx_yup.py"
    $meshes = Get-ChildItem $outDir -Filter "SKM_*.fbx" -File |
              Where-Object { $_.Name -notlike "*_yup.fbx" }

    foreach ($m in $meshes) {
        $yup = Join-Path $outDir ($m.BaseName + "_yup.fbx")
        Write-Host "== Y-up: $($m.Name) -> $(Split-Path -Leaf $yup)" -ForegroundColor Cyan
        $out = & $blender -b --factory-startup --python $yupScript -- $m.FullName $yup 2>&1
        $done = ($out | Select-String -Pattern "YUP_OK" | Select-Object -First 1)
        if (-not $done -or -not (Test-Path $yup)) {
            $out | Select-Object -Last 20 | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
            throw "Y-up conversion did not produce $yup"
        }
        ($out | Select-String -Pattern "^\[(IN |OUT)\]") | ForEach-Object {
            Write-Host "   $_" -ForegroundColor Gray }
        ($out | Select-String -Pattern "YUP_WORST_DRIFT_M") | ForEach-Object {
            Write-Host "   $_" -ForegroundColor Gray }
    }
    Write-Host "  Import the *_yup.fbx meshes with DEFAULT settings." -ForegroundColor Green
}

Write-Host "OK -- report: $report" -ForegroundColor Green
