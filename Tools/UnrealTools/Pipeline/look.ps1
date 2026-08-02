<#
.SYNOPSIS
    Render rigged FBX to pictures, so the result gets looked at instead of scored.

.DESCRIPTION
    Every other gate here turns a mesh into numbers, and the numbers have a known
    blind spot: the import gate measures edge stretch as a ratio to bind length
    (CHARACTER_PIPELINE.md section 6), so damage baked into the bind pose scores
    1.0 -- the same as a healthy edge. Monk v3 carried 299 edges over 15 cm
    straight through it. A person rendered the mesh, said the arms and waist looked
    wrong, and only then was it measured (section 4-3-6).

    This is that render step, made repeatable. Point it at one FBX to look at it,
    or at several to get a single A/B sheet under one camera framing -- same clip,
    same angle, side by side, which is the only comparison worth trusting when two
    rigs are in the running.

    Writes every frame as its own PNG plus SHEET.png, and prints the numbers that
    belong beside the picture: hand triangle density, absolute bind-pose edge
    length, unweighted vertices, max influences per vertex.

.PARAMETER Fbx
    One or more rigged FBX. Order matches -Tag and -Texture, and sets the sheet
    row order (top to bottom).

.PARAMETER Tag
    Short name per file, used in filenames. Defaults to each file's stem.

.PARAMETER Texture
    Base colour PNG per file. Pass '-' to leave one flat grey. Grey is the default
    on purpose: an albedo map hides creases and pinching under its own contrast.

.PARAMETER Out
    Output folder. Default: Pipeline\Output\Look.

.PARAMETER Frames
    Frames sampled across the clip. 1 renders the bind pose. Default 5.

.PARAMETER Views
    Comma-separated from front, side, back. Default 'front,side'.

.PARAMETER Closeups
    Comma-separated from hands, waist, elbows. Hands and waist are where this
    project's meshes keep breaking, so both are on by default; elbows is there for
    the sleeve-and-armband tearing of section 4-3-2. Left and right are framed
    separately -- one shot of both hands is a shot of the torso.

.EXAMPLE
    .\Pipeline\look.ps1 -Fbx C:\Assets\Monk_rigged.fbx

.EXAMPLE
    .\Pipeline\look.ps1 -Fbx meshy.fbx,mixamo.fbx -Tag meshy,mixamo
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string[]] $Fbx,
    [string[]] $Tag,
    [string[]] $Texture,
    [string]   $Out,
    [int]      $Frames = 5,
    # string[] not string: PowerShell splits an unquoted `front,side` into an array
    # before binding, so a plain [string] parameter fails on the natural spelling.
    [string[]] $Views = @("front", "side"),
    [string[]] $Closeups = @("hands", "waist"),
    [string]   $BlenderExe
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "BlenderPath.ps1")

$blender = Resolve-BlenderExe -Explicit $BlenderExe
$script = Join-Path $here "Scripts\render_look.py"
if (-not (Test-Path $script)) { throw "missing $script" }

if (-not $Out) { $Out = Join-Path $here "Output\Look" }
New-Item -ItemType Directory -Force -Path $Out | Out-Null

if ($Tag -and $Tag.Count -ne 1 -and $Tag.Count -ne $Fbx.Count) {
    throw "-Tag given $($Tag.Count) times for $($Fbx.Count) -Fbx"
}
if ($Texture -and $Texture.Count -ne 1 -and $Texture.Count -ne $Fbx.Count) {
    throw "-Texture given $($Texture.Count) times for $($Fbx.Count) -Fbx"
}

$argsList = @()
foreach ($f in $Fbx) {
    if (-not (Test-Path $f)) { throw "no such FBX: $f" }
    $argsList += @("--fbx", (Resolve-Path $f).Path)
}
foreach ($t in $Tag) { $argsList += @("--tag", $t) }
foreach ($t in $Texture) {
    if ($t -eq '-') { $argsList += @("--texture", "-") }
    else {
        if (-not (Test-Path $t)) { throw "no such texture: $t" }
        $argsList += @("--texture", (Resolve-Path $t).Path)
    }
}
$argsList += @("--out", (Resolve-Path $Out).Path, "--frames", "$Frames",
               "--views", ($Views -join ","), "--closeups", ($Closeups -join ","))

Write-Host "blender: $blender"
Write-Host "render_look.py $($argsList -join ' ')"

& $blender -b --factory-startup --python $script -- @argsList |
    Where-Object { $_ -match '^(NUMBERS|FINGERS|ACTIONS|NOTE|SHEET|DONE|===)' -or $_ -match 'Error|Traceback' }

if ($LASTEXITCODE -ne 0) { throw "blender exited $LASTEXITCODE" }

Write-Host ""
Write-Host "Look at: $(Join-Path $Out 'SHEET.png')"
