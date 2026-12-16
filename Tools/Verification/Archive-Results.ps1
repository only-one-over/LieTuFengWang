[CmdletBinding(SupportsShouldProcess)]
param([ValidateSet('All','Editor','PlayMode')] [string]$Scope = 'All')

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$batch = Join-Path $root ("Artifacts/Verification/{0}-{1}" -f (Get-Date -Format yyyyMMdd-HHmmss-fff), $Scope)
$files = Get-ChildItem -LiteralPath $root -File | Where-Object {
    $play = $_.Name -like 'verify_playmode_*.png' -or $_.Name -in 'unity_playmode.log','playmode_results.xml'
    $editor = !$play -and ($_.Name -like 'verify_*.png' -or $_.Name -in 'unity_setup.log','unity_coldboot.log')
    ($play -and $Scope -ne 'Editor') -or ($editor -and $Scope -ne 'PlayMode')
}
if (!$files) { return }
if (Get-Process -Name Unity -ErrorAction SilentlyContinue) {
    throw 'Finish Unity captures before archiving results.'
}
if (!$PSCmdlet.ShouldProcess($batch, "Archive $(@($files).Count) files")) { return }
New-Item -ItemType Directory -Path $batch | Out-Null
foreach ($file in $files) {
    $folder = switch ($file.Extension) {
        '.png' { 'Screenshots' }
        '.log' { 'Logs' }
        '.xml' { 'Tests' }
    }
    $target = Join-Path $batch $folder
    if (!(Test-Path -LiteralPath $target)) {
        New-Item -ItemType Directory -Path $target | Out-Null
    }
    Move-Item -LiteralPath $file.FullName -Destination $target
}
Write-Host "Archived results in $batch"
