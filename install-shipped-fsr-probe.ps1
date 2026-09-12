param(
    [Parameter(Mandatory)][string]$Package,
    [string]$GamePath = 'X:\Steam\steamapps\common\Zeepkist',
    [switch]$Enable
)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Use Windows PowerShell.' }
if (Get-Process Zeepkist -ErrorAction SilentlyContinue) { throw 'Close Zeepkist before installing.' }
$Package = (Resolve-Path -LiteralPath $Package).Path
$plugins = Join-Path $GamePath 'BepInEx\plugins'
if (-not (Test-Path -LiteralPath (Join-Path $GamePath 'Zeepkist.exe')) -or -not (Test-Path -LiteralPath $plugins)) { throw 'Zeepkist/BepInEx installation not found.' }
$target = Join-Path $plugins 'GateA.FsrProbe'
$manifest = Get-Content -LiteralPath (Join-Path $Package 'package-manifest.json') -Raw | ConvertFrom-Json
$required = @('ZeepCentraal.GateA.FsrProbe.dll', 'FidelityFX.FSR.dll', 'ZeepCentraal.Optikist.upscaling',
    'ZeepCentraal.Optikist.upscaling.sha256', 'FSR3Unity-LICENSE.md', 'FSR-THIRD-PARTY-NOTICES.md', 'fsr-dependency-manifest.json')
if ($manifest.files.Count -ne $required.Count) { throw 'Unexpected package payload count.' }
foreach ($name in $required) {
    $entry = @($manifest.files | Where-Object path -CEQ $name)
    if ($entry.Count -ne 1 -or (Get-FileHash -LiteralPath (Join-Path $Package $name)).Hash -ne $entry[0].sha256) { throw "Missing/changed payload: $name" }
}
foreach ($duplicate in Get-ChildItem -LiteralPath $plugins -Recurse -File -Filter FidelityFX.FSR.dll) {
    if ($duplicate.DirectoryName -ne $target) { throw "Another FSR managed assembly exists: $($duplicate.FullName). Resolve ownership before installing." }
}
$config = Join-Path $GamePath 'BepInEx\config\zeepcentraal.gatea.fsrprobe.cfg'
if ($Enable -and (Test-Path -LiteralPath $config)) { throw "Existing diagnostic config preserved. Set Enabled=true manually: $config; rerun installer without -Enable." }
$backup = Join-Path $PSScriptRoot ('artifacts\install-backups\fsr-' + [Guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $target) {
    New-Item -ItemType Directory -Path $backup | Out-Null
    Move-Item -LiteralPath $target -Destination (Join-Path $backup 'GateA.FsrProbe')
    Write-Host "Previous diagnostic recoverable at $backup"
}
New-Item -ItemType Directory -Path $target | Out-Null
foreach ($name in $required + @('package-manifest.json')) { Copy-Item -LiteralPath (Join-Path $Package $name) -Destination $target }
foreach ($entry in $manifest.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $target $entry.path)).Hash -ne $entry.sha256) { throw "Installed hash mismatch: $($entry.path). Backup: $backup" }
}
if ($Enable) { "[Diagnostic]`r`nEnabled = true`r`n" | Set-Content -LiteralPath $config -Encoding utf8 }
Write-Host "FSR diagnostic installed and payload hashes verified: $target"
