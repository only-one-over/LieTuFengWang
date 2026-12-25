<#
.SYNOPSIS
    RiverMarch Two-Process Cold-Boot Unity 6.7 Verification Script.
    Process 1: Compiles scripts and runs RiverMarchSetup.SetupAll, then exits cleanly.
    Process 2: Opens the project completely cold from disk, runs CaptureOnly, and prints diagnostics.
#>
$ErrorActionPreference = "Stop"
$project = $PSScriptRoot
$version = ((Get-Content "$project\ProjectSettings\ProjectVersion.txt" -First 1) -split ': ')[1]
$unity = @(
    $env:UNITY_EDITOR_PATH
    "$env:ProgramFiles\Unity\Hub\Editor\$version\Editor\Unity.exe"
    "F:\unity\unity\$version\Editor\Unity.exe"
) | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
if (!$unity) { throw "Unity $version not found. Set UNITY_EDITOR_PATH to Unity.exe." }
$archive = Join-Path $project 'Tools/Verification/Archive-Results.ps1'

$running = Get-Process -Name Unity -ErrorAction SilentlyContinue
if ($running) {
    Write-Error "Unity Editor is currently open (PID $($running.Id -join ', ')). Please close it before running batch verification."
    exit 2
}

& $archive -Scope Editor
Write-Host "[1/2] Running SetupAll in Unity 6.7..."
$p1 = Start-Process -FilePath $unity -WindowStyle Hidden -ArgumentList @("-batchmode","-projectPath",$project,"-executeMethod","RiverMarch.Editor.RiverMarchSetup.SetupAll","-logFile","$project\unity_setup.log","-quit") -Wait -PassThru
Write-Host "  SETUP_EXIT: $($p1.ExitCode)"
if ($p1.ExitCode -ne 0) {
    Select-String -Path "$project\unity_setup.log" -Pattern "error CS|Shader error|Exception" | Select-Object -Last 25
    exit $p1.ExitCode
}

Write-Host "[2/2] Running Cold-Boot CaptureOnly in fresh Unity 6.7 process..."
$p2 = Start-Process -FilePath $unity -WindowStyle Hidden -ArgumentList @("-batchmode","-projectPath",$project,"-executeMethod","RiverMarch.Editor.RiverMarchSetup.CaptureOnly","-logFile","$project\unity_coldboot.log","-quit") -Wait -PassThru
Write-Host "  COLDBOOT_EXIT: $($p2.ExitCode)"

Select-String -Path "$project\unity_setup.log","$project\unity_coldboot.log" -Pattern "ColdBootVerify|Shader error|error CS|warning CS|Exception|Setting the duration" | Select-Object -Last 30
if ($p2.ExitCode -eq 0) { & $archive -Scope Editor }
exit $p2.ExitCode
