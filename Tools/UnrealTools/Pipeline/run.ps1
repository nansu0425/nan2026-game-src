<#
.SYNOPSIS
    Retarget FBX animations onto the UE5 mannequin and export them for Unity.

.DESCRIPTION
    Runs the whole pipeline headless: builds a proxy skeletal mesh from the
    source skeleton, imports the animations, auto-generates both IK Rigs,
    configures the IK Retargeter, batch-retargets every clip onto SK_Mannequin,
    exports the results to FBX, then verifies the output by re-parsing it.

.PARAMETER Source
    Folder (or single .fbx) holding the source animations.
    Defaults to Pipeline/Input if it contains any FBX, otherwise C:\Assets.

.PARAMETER Name
    Logical name for this batch. Drives asset and output folder names so a
    second character can be run through without clashing. Default: RollCombat.

.PARAMETER StripPrefix
    Drop the A_Manny_ prefix from exported file names.

.PARAMETER WithMesh
    No-op, kept so existing invocations do not fail. The target mesh now comes
    FROM the repository (Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx)
    and is imported as the retarget target, so exporting it back out would only
    round-trip a file Unity already owns.

.PARAMETER SkipVerify
    Skip the post-export verification pass.

.EXAMPLE
    .\Pipeline\run.ps1
.EXAMPLE
    .\Pipeline\run.ps1 -Source "C:\Assets" -WithMesh
#>
[CmdletBinding()]
param(
    [string]$Source,
    [string]$Name,
    [string]$ExportPrefix,
    [switch]$StripPrefix,
    [switch]$WithMesh,
    [switch]$SkipVerify
)

$ErrorActionPreference = "Stop"

$PipelineDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectDir = Split-Path -Parent $PipelineDir
$ScriptsDir = Join-Path $PipelineDir "Scripts"
$LogsDir = Join-Path $PipelineDir "Logs"

$UProject = Join-Path $ProjectDir "UnrealTools.uproject"
$EngineDir = "C:\Program Files\Epic Games\UE_5.8\Engine"
$EditorCmd = Join-Path $EngineDir "Binaries\Win64\UnrealEditor-Cmd.exe"
$UePython = Join-Path $EngineDir "Binaries\ThirdParty\Python3\Win64\python.exe"

foreach ($p in @($UProject, $EditorCmd, $UePython)) {
    if (-not (Test-Path $p)) { throw "not found: $p" }
}
New-Item -ItemType Directory -Force -Path $LogsDir | Out-Null

# ---------------------------------------------------------------- options
# UE's embedded Python does not reliably see environment variables, so run
# options are handed over through Pipeline/Work/run_options.json.
$optArgs = @("import sys; sys.path.insert(0, r'$ScriptsDir'); import pipeline_config as c; print(c.save_options(")
$parts = @()
if ($Source) { $parts += "source_dir=r'$Source'" }
if ($Name) { $parts += "source_name='$Name'" }
if ($PSBoundParameters.ContainsKey('ExportPrefix')) { $parts += "export_prefix='$ExportPrefix'" }
elseif ($StripPrefix) { $parts += "export_prefix=''" }
$parts += "with_mesh=" + $(if ($WithMesh) { "True" } else { "False" })
$py = ($optArgs + ($parts -join ", ") + "))") -join ""

Write-Host "== writing run options" -ForegroundColor Cyan
& $UePython -c $py
if ($LASTEXITCODE -ne 0) { throw "failed to write run options" }

# ------------------------------------------------------------ UE stages
# -AllowCommandletRendering is required: skeletal *mesh* FBX export asserts
# (SkinnedMeshComponent MeshObject) under the default Null RHI.
$runLog = Join-Path $LogsDir "pipeline_run.log"
Write-Host "== running UE pipeline (this takes a few minutes)" -ForegroundColor Cyan

$ueArgs = @(
    "`"$UProject`"",
    "-run=pythonscript",
    "-script=`"$(Join-Path $ScriptsDir 'run_pipeline.py')`"",
    "-unattended", "-nosplash", "-AllowCommandletRendering", "-stdout"
)
$proc = Start-Process -FilePath $EditorCmd -ArgumentList $ueArgs -NoNewWindow -Wait -PassThru `
                      -RedirectStandardOutput $runLog -RedirectStandardError "$runLog.err"

$rollup = Join-Path $LogsDir "pipeline_run.json"
if (-not (Test-Path $rollup)) {
    Write-Host "PIPELINE DID NOT COMPLETE -- no roll-up report at $rollup" -ForegroundColor Red
    Write-Host "editor exit code: $($proc.ExitCode); see $runLog" -ForegroundColor Red
    exit 1
}

$summary = Get-Content $rollup -Raw | ConvertFrom-Json
foreach ($s in $summary.stages) {
    $mark = if ($s.ok) { "OK  " } else { "FAIL" }
    $color = if ($s.ok) { "Green" } else { "Red" }
    Write-Host ("  {0}  {1,-18} {2}" -f $mark, $s.stage, $s.description) -ForegroundColor $color
    if (-not $s.ok) {
        if ($s.raised) { Write-Host "        raised: $($s.raised)" -ForegroundColor Red }
        if ($s.failed_steps) { Write-Host "        failed: $($s.failed_steps -join ', ')" -ForegroundColor Red }
    }
}

if (-not $summary.ok) {
    Write-Host "PIPELINE FAILED -- see $LogsDir" -ForegroundColor Red
    exit 1
}

# -------------------------------------------------------------- verify
if (-not $SkipVerify) {
    Write-Host "== verifying exported FBX" -ForegroundColor Cyan
    $opts = Get-Content (Join-Path $PipelineDir "Work\run_options.json") -Raw | ConvertFrom-Json
    $outDir = Join-Path $PipelineDir "Output\$($opts.source_name)"
    & $UePython (Join-Path $ScriptsDir "verify_output.py") $outDir $opts.source_dir
    if ($LASTEXITCODE -ne 0) {
        Write-Host "VERIFICATION FAILED" -ForegroundColor Red
        exit 1
    }
    Write-Host "output: $outDir" -ForegroundColor Green
}

Write-Host "PIPELINE OK" -ForegroundColor Green
