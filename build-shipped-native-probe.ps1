param()
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Use Windows PowerShell and the Windows .NET SDK.' }
$root = $PSScriptRoot
$native = Join-Path $root 'artifacts\native-access-probe'
$manifest = Get-Content -LiteralPath (Join-Path $native 'build-manifest.json') -Raw | ConvertFrom-Json
$source = Join-Path $root 'experiments\NativeAccessProbe\NativeAccessProbe.cpp'
if ($manifest.sourceSha256 -ne (Get-FileHash -LiteralPath $source).Hash) {
    throw 'Native probe source changed. Rebuild and rerun both native harness gates first.'
}
$names = @('Optikist.GateA.D3D11', 'Raykist.GateA.D3D12')
foreach ($name in $names) {
    $entry = @($manifest.binaries | Where-Object backend -eq $name)
    if ($entry.Count -ne 1 -or $entry[0].abi -ne 1 -or
        $entry[0].sha256 -ne (Get-FileHash -LiteralPath (Join-Path $native ($name + '.dll'))).Hash) {
        throw "Native artifact missing, stale or incompatible: $name"
    }
}
$dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
$project = Join-Path $root 'experiments\ShippedNativeProbe\ShippedNativeProbe.csproj'
# Unique output prevents stale managed builds from being packaged after a failure.
$output = Join-Path $root ('artifacts\shipped-native-probe\' + [Guid]::NewGuid().ToString('N'))
$compiled = Join-Path $output 'compiled'
& $dotnet build $project --configuration Release --output $compiled
if ($LASTEXITCODE -ne 0) { throw 'Windows .NET diagnostic build failed.' }
$package = Join-Path $output 'GateA.NativeProbe'
New-Item -ItemType Directory -Path $package | Out-Null
Copy-Item -LiteralPath (Join-Path $compiled 'ZeepCentraal.GateA.NativeProbe.dll') -Destination $package
foreach ($name in $names) {
    $dll = Join-Path $native ($name + '.dll')
    $destination = Join-Path $package ($name + '.dll')
    Copy-Item -LiteralPath $dll -Destination $destination
    $hash = (Get-FileHash -LiteralPath $destination).Hash
    $entry = @($manifest.binaries | Where-Object backend -eq $name)
    if ($hash -ne $entry[0].sha256) { throw "Copied native diagnostic hash mismatch: $name" }
    Set-Content -LiteralPath ($destination + '.sha256') -Value $hash -Encoding ascii
}
Copy-Item -LiteralPath (Join-Path $native 'build-manifest.json') -Destination $package
Get-ChildItem -LiteralPath $package -File | ForEach-Object {
    [pscustomobject]@{ name = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'package-manifest.json') -Encoding utf8
Write-Host "Diagnostic package built, NOT installed: $package"
Write-Host 'Close Zeepkist before copying this folder into BepInEx\plugins. Enable the diagnostic config explicitly; see UPSCALING-STATUS.md.'
