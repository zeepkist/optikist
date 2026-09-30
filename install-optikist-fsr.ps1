param(
    [Parameter(Mandatory)][string]$Package,
    [string]$GamePath = 'X:\Steam\steamapps\common\Zeepkist',
    [string]$BetaGameAssembliesPath = 'X:\Unity Asset Ripper\v18_1\Zeepkist\AuxiliaryFiles\GameAssemblies',
    [switch]$ValidateOnly
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'build-common.ps1')
if (!$ValidateOnly -and (Get-Process Zeepkist -ErrorAction SilentlyContinue)) { throw 'Close Zeepkist yourself before installation. This script never launches or closes the game.' }
$Package = (Resolve-Path -LiteralPath $Package).Path
$plugins = Join-Path $GamePath 'BepInEx\plugins'
if (!(Test-Path -LiteralPath (Join-Path $GamePath 'Zeepkist.exe')) -or !(Test-Path -LiteralPath $plugins)) { throw 'Game/BepInEx installation missing.' }
$manifestPath = Join-Path $Package 'upscaling-build-manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.betaCompatibilityCommit -ne '513fa42e13129d48c5b52a3ef0fb17ef8784bb18' -or $manifest.deploymentBlockedReason) { throw 'Package lacks required beta integration.' }
if ($manifest.files.Count -ne 9 -or $manifest.gpuValidationSources.Count -lt 60 -or $manifest.hostSources.Count -lt 6 -or $manifest.betaReferences.Count -ne 3) { throw 'Incomplete standalone validation manifest.' }
$files = @($manifest.files | ForEach-Object {
    if ([IO.Path]::GetFileName($_.path) -cne $_.path) { throw 'Payload path must be a file name.' }
    $path = Join-Path $Package $_.path
    if ((Get-FileHash -LiteralPath $path).Hash -ne $_.sha256) { throw "Payload hash mismatch: $($_.path)" }
    $path
})
Assert-OptikistPackage $files -IncludeUpscaling
foreach ($entry in @($manifest.gpuValidationSources) + @($manifest.hostSources)) {
    if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $entry.path)).Hash -ne $entry.sha256) { throw "Source changed since package validation: $($entry.path)" }
}
foreach ($entry in $manifest.betaReferences) {
    if ((Get-FileHash -LiteralPath (Join-Path $BetaGameAssembliesPath $entry.path)).Hash -ne $entry.sha256) { throw "Beta reference changed: $($entry.path)" }
}
& (Join-Path $PSScriptRoot 'test-beta-fsr-contract.ps1') -BetaGameAssembliesPath $BetaGameAssembliesPath -GamePath $GamePath
if ($ValidateOnly) { Write-Host 'Standalone package/source/beta preflight passed; no installation performed.'; return }
if (Get-Process Zeepkist -ErrorAction SilentlyContinue) { throw 'Zeepkist started during preflight; no installation performed.' }

$backup = Join-Path $PSScriptRoot ('artifacts\install-backups\standalone-fsr-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $backup | Out-Null
$configHashes = @{}
foreach ($name in @('zeepcentraal.optikist.cfg', 'zeepcentraal.gatea.fsrprobe.cfg', 'zeepcentraal.gatea.cameraprobe.cfg')) {
    $path = Join-Path $GamePath ('BepInEx\config\' + $name)
    if (Test-Path -LiteralPath $path) { $configHashes[$path] = (Get-FileHash -LiteralPath $path).Hash; Copy-Item -LiteralPath $path -Destination $backup }
}
$moved = @()
try {
    foreach ($name in @('GateA.FsrProbe', 'GateA.CameraProbe')) {
        $path = Join-Path $plugins $name
        if (Test-Path -LiteralPath $path) { Move-Item -LiteralPath $path -Destination $backup; $moved += $name }
    }
    Install-ModArtifacts -GamePath $GamePath -Files @($files + $manifestPath)
} catch {
    foreach ($name in $moved) { Move-Item -LiteralPath (Join-Path $backup $name) -Destination $plugins }
    throw
}
foreach ($path in $configHashes.Keys) { if ((Get-FileHash -LiteralPath $path).Hash -ne $configHashes[$path]) { throw "Config unexpectedly changed: $path. Backup: $backup" } }
Write-Host "Standalone experimental FSR installed. Configs preserved; diagnostic/config backup: $backup. Launch the game yourself. FSR defaults Off."
