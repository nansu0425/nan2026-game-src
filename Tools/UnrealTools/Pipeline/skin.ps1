<#
.SYNOPSIS
    Skin an unrigged mesh onto the project's standard skeleton, headless.

.DESCRIPTION
    Runs skin_transfer.py (or skin_weight_compare.py with -Compare) as a UE
    python commandlet and prints the stage report. See Pipeline\SKINNING.md.

.PARAMETER Compare
    Run the ground-truth comparison instead of the transfer: sweeps the transfer
    settings against the Dark Knight's hand-authored weights and reports
    agreement, L1 distance and the substitutions behind them.

.PARAMETER Candidate
    FBX to skin. Defaults to the Dark Knight body, which is what -Compare needs
    (it is the only mesh in the repo carrying hand-authored weights to score
    against). Point this at a generated mesh to skin that instead.

.PARAMETER OutputName
    Asset name for the skinned result under /Game/Retarget/SkinTransfer. Defaults
    to SKM_Candidate_Skinned, which every candidate otherwise overwrites -- give
    each one its own name when they have to coexist.

.PARAMETER ExportFbx
    Write the skinned result to this FBX path in the same run, then read it back
    and check bones, root, vertex count and bounds. Unity cannot open a .uasset,
    so this is how the mesh leaves the tool. The file is converted to Y-up
    afterwards unless -SkipYup is given -- see ASSET_PIPELINE.md rule 17.

.PARAMETER SkipYup
    Leave the exported FBX Z-up, the way UE writes it. Only useful when the file
    is going back into a Z-up tool: Unity needs Y-up, and ticking
    bakeAxisConversion instead passes every skeleton check and then shreds the
    mesh as soon as a clip plays.

.PARAMETER BlenderExe
    Path to blender.exe for the Y-up conversion. Defaults to $env:NAN2026_BLENDER,
    then PATH, then the newest install under Program Files.

.PARAMETER NormalThreshold
    Degrees. Rejects a nearest point whose normal disagrees with the target's by
    more than this. Default 30. Use -1 to switch the test off.

.PARAMETER Radius
    Search radius as a fraction of the mesh bounds. Default 0.05. Use -1 for
    unlimited. Measured to matter far less than NormalThreshold.

.PARAMETER NoAutoRelax
    By default, if the requested settings leave any vertex unweighted the stage
    retries once with the normal test and radius limit off, because an unweighted
    vertex collapses to the origin when posed. Pass this to fail instead.

.EXAMPLE
    .\Pipeline\skin.ps1
.EXAMPLE
    .\Pipeline\skin.ps1 -Compare
.EXAMPLE
    .\Pipeline\skin.ps1 -Candidate ..\..\tmp\character\Monk\Monk_Body_v1_aligned.fbx
#>
[CmdletBinding()]
param(
    [switch]$Compare,
    [string]$Candidate,
    [string]$OutputName,
    [string]$ExportFbx,
    [switch]$SkipYup,
    [string]$BlenderExe,
    [double]$NormalThreshold = 30.0,
    [double]$Radius = 0.05,
    [int]$SmoothingIterations = 2,
    [double]$SmoothingStrength = 0.25,
    [switch]$NoAutoRelax
)

$ErrorActionPreference = "Stop"

$PipelineDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectDir = Split-Path -Parent $PipelineDir
$ScriptsDir = Join-Path $PipelineDir "Scripts"
$LogsDir = Join-Path $PipelineDir "Logs"

$UProject = Join-Path $ProjectDir "UnrealTools.uproject"
$EngineDir = "C:\Program Files\Epic Games\UE_5.8\Engine"
$EditorCmd = Join-Path $EngineDir "Binaries\Win64\UnrealEditor-Cmd.exe"

foreach ($p in @($UProject, $EditorCmd)) {
    if (-not (Test-Path $p)) { throw "not found: $p" }
}
New-Item -ItemType Directory -Force -Path $LogsDir | Out-Null

if ($Compare) { $stage = "skin_weight_compare" } else { $stage = "skin_transfer" }
$script = Join-Path $ScriptsDir "$stage.py"
if (-not (Test-Path $script)) { throw "not found: $script" }

# The stdout redirect must NOT collide with the stage's own log file. ue_report
# writes Logs\<stage>.log itself, and redirecting the editor into that same path
# holds the handle open -- the stage then dies with PermissionError on its very
# last line, after all the real work has already succeeded.
$stdout = Join-Path $LogsDir ("ue_" + $stage + "_stdout.log")
$report = Join-Path $LogsDir "$stage.json"
if (Test-Path $report) { Remove-Item $report }

# The candidate reaches the stage through the environment: -run=pythonscript owns
# the commandlet's argument list, so there is no free slot to pass a path in.
# Start-Process children inherit this process's environment, so setting it here is
# enough. Unset when not supplied so a stale value from an earlier call in the same
# shell cannot silently skin the wrong mesh.
if ($Candidate) {
    if (-not (Test-Path $Candidate)) { throw "candidate not found: $Candidate" }
    $env:NAN2026_SKIN_CANDIDATE = (Resolve-Path $Candidate).Path
    Write-Host "== candidate: $($env:NAN2026_SKIN_CANDIDATE)" -ForegroundColor Cyan
} else {
    Remove-Item Env:\NAN2026_SKIN_CANDIDATE -ErrorAction SilentlyContinue
}

if ($OutputName) { $env:NAN2026_SKIN_OUTPUT = $OutputName }
else { Remove-Item Env:\NAN2026_SKIN_OUTPUT -ErrorAction SilentlyContinue }

if ($ExportFbx) {
    # Resolve against the caller's location, but do not require the file to exist
    # yet -- this is an output path.
    $dir = Split-Path -Parent $ExportFbx
    if (-not $dir) { $dir = "." }
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $env:NAN2026_SKIN_EXPORT = Join-Path (Resolve-Path $dir).Path (Split-Path -Leaf $ExportFbx)
    Write-Host "== export: $($env:NAN2026_SKIN_EXPORT)" -ForegroundColor Cyan
} else {
    Remove-Item Env:\NAN2026_SKIN_EXPORT -ErrorAction SilentlyContinue
}

$env:NAN2026_SKIN_NORMAL = $NormalThreshold
$env:NAN2026_SKIN_RADIUS = $Radius
$env:NAN2026_SKIN_SMOOTH_ITERS = $SmoothingIterations
$env:NAN2026_SKIN_SMOOTH_STRENGTH = $SmoothingStrength
if ($NoAutoRelax) { $env:NAN2026_SKIN_NO_AUTORELAX = "1" }
else { Remove-Item Env:\NAN2026_SKIN_NO_AUTORELAX -ErrorAction SilentlyContinue }

Write-Host "== running $stage (this takes a few minutes)" -ForegroundColor Cyan

# -AllowCommandletRendering: skeletal mesh work asserts under the default Null
# RHI (SkinnedMeshComponent MeshObject), same as the retarget pipeline.
$ueArgs = @(
    "`"$UProject`"",
    "-run=pythonscript",
    "-script=`"$script`"",
    "-unattended", "-nosplash", "-AllowCommandletRendering", "-stdout"
)
$proc = Start-Process -FilePath $EditorCmd -ArgumentList $ueArgs -NoNewWindow -Wait -PassThru `
                      -RedirectStandardOutput $stdout -RedirectStandardError "$stdout.err"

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
# ue_report.log() goes to Logs\<stage>.log, not into the JSON. What the JSON
# carries besides the steps is whatever the stage recorded with rep.set(), so
# print the scalar ones as a summary and leave the structured ones to the file.
foreach ($p in $r.PSObject.Properties) {
    if ($p.Name -eq "stage" -or $p.Name -eq "ok" -or $p.Name -eq "steps") { continue }
    $v = $p.Value
    if ($null -eq $v) { continue }
    if ($v -is [string] -or $v -is [int] -or $v -is [long] -or $v -is [double] -or $v -is [bool]) {
        Write-Host ("  {0,-38} {1}" -f $p.Name, $v) -ForegroundColor Gray
    }
}

if (-not $r.ok) {
    Write-Host "FAILED -- see $report" -ForegroundColor Red
    exit 1
}

# UE writes Z-up; Unity wants Y-up. Doing this in the file rather than with the
# importer's bakeAxisConversion is not a preference -- that option rotates the
# vertices and the bind poses separately and the mesh comes apart under any clip,
# after passing every skeleton check. ASSET_PIPELINE.md rule 17.
if ($ExportFbx -and -not $SkipYup) {
    $blender = $BlenderExe
    if (-not $blender) { $blender = $env:NAN2026_BLENDER }
    if (-not $blender) {
        $onPath = Get-Command blender -ErrorAction SilentlyContinue
        if ($onPath) { $blender = $onPath.Source }
    }
    if (-not $blender) {
        $roots = @("$env:ProgramFiles\Blender Foundation", "${env:ProgramFiles(x86)}\Blender Foundation")
        foreach ($root in $roots) {
            if (-not (Test-Path $root)) { continue }
            $cand = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
                    Sort-Object Name -Descending |
                    ForEach-Object { Join-Path $_.FullName "blender.exe" } |
                    Where-Object { Test-Path $_ } |
                    Select-Object -First 1
            if ($cand) { $blender = $cand; break }
        }
    }
    if (-not $blender) {
        throw "Y-up conversion needs Blender and none was found. Pass -BlenderExe, set " +
              "NAN2026_BLENDER, or pass -SkipYup and convert the file yourself -- do NOT " +
              "reach for bakeAxisConversion (ASSET_PIPELINE.md rule 17)."
    }

    $zup = $env:NAN2026_SKIN_EXPORT
    $yup = [System.IO.Path]::ChangeExtension($zup, $null).TrimEnd('.') + "_yup.fbx"
    $yupScript = Join-Path $ScriptsDir "fbx_yup.py"
    Write-Host "== Y-up: $yup" -ForegroundColor Cyan

    $out = & $blender -b --factory-startup --python $yupScript -- $zup $yup 2>&1
    $drift = ($out | Select-String -Pattern "YUP_WORST_DRIFT_M" | Select-Object -First 1)
    $done  = ($out | Select-String -Pattern "YUP_OK" | Select-Object -First 1)
    if (-not $done -or -not (Test-Path $yup)) {
        $out | Select-Object -Last 20 | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
        throw "Y-up conversion did not produce $yup"
    }
    ($out | Select-String -Pattern "^\[(IN |OUT)\]") | ForEach-Object { Write-Host "   $_" -ForegroundColor Gray }
    if ($drift) { Write-Host "  $($drift.ToString().Trim())" -ForegroundColor Gray }
    Write-Host "  Y-up written. Import this one into Unity with DEFAULT settings." -ForegroundColor Green
}

Write-Host "OK -- report: $report" -ForegroundColor Green
