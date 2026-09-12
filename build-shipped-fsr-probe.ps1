param()
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Use Windows PowerShell and the Windows .NET SDK.' }
# Require a fresh GPU pass and matching shader build; never package stale shader output.
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate Fsr
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate FsrScene
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate FsrPostProcessing
$dependency = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fsr-dependency-manifest.json') -Raw | ConvertFrom-Json
foreach ($file in $dependency.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $file.path)).Hash -ne $file.sha256) { throw "Dependency changed: $($file.path)" }
}
$output = Join-Path $PSScriptRoot ('artifacts\shipped-fsr-probe\' + [Guid]::NewGuid().ToString('N'))
$compiled = Join-Path $output 'compiled'
$project = Join-Path $PSScriptRoot 'experiments\ShippedFsrProbe\ShippedFsrProbe.csproj'
$compiler = Start-Process -FilePath (Get-Command dotnet.exe).Source -ArgumentList @('build', "`"$project`"", '--configuration', 'Release', '--output', "`"$compiled`"") -NoNewWindow -PassThru
$compiler.WaitForExit()
if ($compiler.ExitCode -ne 0) { throw "FSR diagnostic build failed ($($compiler.ExitCode))." }
$package = Join-Path $output 'GateA.FsrProbe'
New-Item -ItemType Directory -Path $package | Out-Null
foreach ($name in @('ZeepCentraal.GateA.FsrProbe.dll', 'FidelityFX.FSR.dll')) {
    Copy-Item -LiteralPath (Join-Path $compiled $name) -Destination $package
}
$bundleName = 'ZeepCentraal.Optikist.upscaling'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "artifacts\fsr-assets\$bundleName") -Destination $package
(Get-FileHash -LiteralPath (Join-Path $package $bundleName)).Hash | Set-Content -LiteralPath (Join-Path $package "$bundleName.sha256") -Encoding ascii
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'experiments\UpscalingHarness\Packages\fidelityfx.fsr\LICENSE.md') -Destination (Join-Path $package 'FSR3Unity-LICENSE.md')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fsr-dependency-manifest.json') -Destination $package
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FSR-THIRD-PARTY-NOTICES.md') -Destination $package
$sources = @('src/Zeepkist.Performance.Mod/Fsr31Backend.cs', 'src/Zeepkist.Performance.Mod/Fsr31ShaderBundle.cs',
    'src/Zeepkist.Performance.Mod/Fsr31InputPreparation.cs', 'src/Zeepkist.Performance.Mod/UpscalingHxOpaqueLease.cs',
    'src/Zeepkist.Performance.Mod/UpscalingGameCameraSelection.cs', 'src/Zeepkist.Performance.Mod/UpscalingCameraSelection.cs',
    'src/Zeepkist.Performance.Mod/UpscalingCameraCoordinator.cs',
    'experiments/UpscalingHarness/Assets/FsrPreparationChecks.cs', 'experiments/UpscalingHarness/Assets/FsrPrepare.compute',
    'experiments/UpscalingHarness/Assets/FsrSceneSession.cs', 'experiments/UpscalingHarness/Assets/TemporalSequence.cs',
    'experiments/UpscalingHarness/Assets/TemporalProbe.cs', 'experiments/UpscalingHarness/Assets/TemporalProbe.shader',
    'experiments/UpscalingHarness/Assets/Editor/TemporalSequenceRunner.cs', 'experiments/PostProcessingLoopSession.cs',
    'experiments/UpscalingHarness/Assets/Editor/HxOpaqueLeaseChecks.cs', 'test-upscaling-harness.ps1',
    'src/Zeepkist.Performance.Mod/UpscalingApi.cs', 'src/Zeepkist.Performance.Core/UpscalingPolicy.cs',
    'src/Zeepkist.Performance.Fsr/Zeepkist.Performance.Fsr.csproj', 'experiments/ShippedFsrProbe/Plugin.cs',
    'experiments/ShippedFsrProbe/ShippedFsrProbe.csproj', 'experiments/UpscalingHarness/Assets/FsrReconstructionChecks.cs',
    'experiments/UpscalingHarness/Assets/Editor/FsrGpuHarness.cs', 'build-shipped-fsr-probe.ps1')
[pscustomobject]@{
    upstreamCommit = $dependency.commit
    files = @(Get-ChildItem -LiteralPath $package -File | ForEach-Object { [pscustomobject]@{ path = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash } })
    sources = @($sources | ForEach-Object { [pscustomobject]@{ path = $_; sha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $_)).Hash } })
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $package 'package-manifest.json') -Encoding utf8
Write-Host "FSR batch built, NOT installed: $package"
Write-Host 'Close Zeepkist before installing. Diagnostic.Enabled defaults false. F9 explicitly opts into Hx opaque ordering; no resolution changes.'
