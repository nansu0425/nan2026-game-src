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

.EXAMPLE
    .\Pipeline\skin.ps1
.EXAMPLE
    .\Pipeline\skin.ps1 -Compare
#>
[CmdletBinding()]
param(
    [switch]$Compare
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
Write-Host "OK -- report: $report" -ForegroundColor Green
