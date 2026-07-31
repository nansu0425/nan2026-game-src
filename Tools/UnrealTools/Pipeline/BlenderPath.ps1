<#
.SYNOPSIS
    Locate blender.exe for the headless mesh steps.

.DESCRIPTION
    Dot-source this and call Resolve-BlenderExe. Kept in one place so skin.ps1 and
    prep.ps1 cannot disagree about where Blender is.

    Order: explicit path -> $env:NAN2026_BLENDER -> PATH -> newest install under
    Program Files. Blender installs into a versioned subfolder, so the Program
    Files scan sorts descending and takes the first hit.
#>

function Resolve-BlenderExe {
    param([string]$Explicit)

    if ($Explicit) {
        if (-not (Test-Path $Explicit)) { throw "blender not found at: $Explicit" }
        return (Resolve-Path $Explicit).Path
    }
    if ($env:NAN2026_BLENDER -and (Test-Path $env:NAN2026_BLENDER)) {
        return (Resolve-Path $env:NAN2026_BLENDER).Path
    }
    $onPath = Get-Command blender -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }

    foreach ($root in @("$env:ProgramFiles\Blender Foundation", "${env:ProgramFiles(x86)}\Blender Foundation")) {
        if (-not (Test-Path $root)) { continue }
        $cand = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
                Sort-Object Name -Descending |
                ForEach-Object { Join-Path $_.FullName "blender.exe" } |
                Where-Object { Test-Path $_ } |
                Select-Object -First 1
        if ($cand) { return $cand }
    }

    throw "Blender not found. Pass -BlenderExe or set NAN2026_BLENDER."
}
