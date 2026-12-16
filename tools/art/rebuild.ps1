param(
    [string]$UnityProject = "",
    [string]$Motions = "",
    [double]$Build = 1.0,
    [double]$HorseLength = 1.0,
    [double]$Crest = 1.0
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Push-Location -LiteralPath $root
try {
    $python = Join-Path $root '.asset-env/Scripts/python.exe'
    if (!(Test-Path -LiteralPath $python)) {
        uv venv --python 3.11 .asset-env
        if ($LASTEXITCODE) { throw 'Python 3.11 setup failed' }
    }
    uv pip install --python $python -r tools/art/requirements.txt
    if ($LASTEXITCODE) { throw 'Blender Python setup failed' }
    $opts = @('--build', $Build, '--horse-length', $HorseLength, '--crest', $Crest)
    if ($Motions) { $opts += @('--motions', (Resolve-Path -LiteralPath $Motions).Path) }
    if ($UnityProject) {
        $unity = (Resolve-Path -LiteralPath $UnityProject).Path
        if (!(Test-Path -LiteralPath "$unity/ProjectSettings/ProjectVersion.txt")) { throw 'Select a Unity project root' }
        New-Item -ItemType Directory -Force -Path "$unity/Assets/Editor" | Out-Null
        Copy-Item -LiteralPath 'UnityBridge/Assets/Editor/RiverMarchImport.cs' -Destination "$unity/Assets/Editor/RiverMarchImport.cs"
        $opts += @('--unity', $unity)
    }
    & $python tools/art/bake.py @opts
    if ($LASTEXITCODE) { throw 'Asset bake failed' }
    & $python tools/art/signals.py
    if ($LASTEXITCODE) { throw 'Signal synthesis failed' }
    npm.cmd run offline
    if ($LASTEXITCODE) { throw 'Offline bundle failed' }
} finally {
    Pop-Location
}
