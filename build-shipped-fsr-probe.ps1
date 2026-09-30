param()
# Runtime interface is shared by the diagnostic and normal Optikist host.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'build-common.ps1')
& (Join-Path $PSScriptRoot 'test-beta-fsr-contract.ps1')
if ($env:OS -ne 'Windows_NT') { throw 'Use Windows PowerShell and the Windows .NET SDK.' }
# Require a fresh GPU pass and matching shader build; never package stale shader output.
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate GameCameraSelection
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate Fsr
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate FsrScene
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate FsrPostProcessing
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate FsrPostProcessing -UseHxFixture
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate PostProcessingAutomatic -UseHxTrial
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize -ColourSpace Gamma -UseFsr
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize -ColourSpace Linear -UseFsr
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize -ColourSpace Gamma -UseFsr -UseHxFixture
& (Join-Path $PSScriptRoot 'test-upscaling-harness.ps1') -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize -ColourSpace Linear -UseFsr -UseHxFixture
$dependency = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fsr-dependency-manifest.json') -Raw | ConvertFrom-Json
foreach ($file in $dependency.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $file.path)).Hash -ne $file.sha256) { throw "Dependency changed: $($file.path)" }
}
$output = Join-Path $PSScriptRoot ('artifacts\shipped-fsr-probe\' + [Guid]::NewGuid().ToString('N'))
$compiled = Join-Path $output 'compiled'
$project = Join-Path $PSScriptRoot 'experiments\ShippedFsrProbe\ShippedFsrProbe.csproj'
$compiler = Start-Process -FilePath (Get-Command dotnet.exe).Source -ArgumentList @('build', "`"$project`"", '--configuration', 'Release', '--output', "`"$compiled`"") -NoNewWindow -PassThru
Wait-ModProcess $compiler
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
$sources = @('src/Zeepkist.Performance.Core/UpscalingBenchmarkSamples.cs', 'experiments/ShippedFsrProbe/FsrBenchmark.cs', 'src/Zeepkist.Performance.Mod/UpscalingSkyCameraLease.cs', 'src/Zeepkist.Performance.Mod/UpscalingOpaqueBaseline.cs', 'src/Zeepkist.Performance.Mod/Fsr31Backend.cs', 'src/Zeepkist.Performance.Mod/Fsr31ShaderBundle.cs',
    'src/Zeepkist.Performance.Mod/Fsr31InputPreparation.cs', 'src/Zeepkist.Performance.Mod/UpscalingHxOpaqueLease.cs',
    'src/Zeepkist.Performance.Mod/Fsr31RenderSession.cs', 'src/Zeepkist.Performance.Mod/Fsr31RetirementQueue.cs',
    'src/Zeepkist.Performance.Mod/Fsr31SessionOwner.cs',
    'src/Zeepkist.Performance.Mod/Fsr31CameraPipeline.cs',
    'src/Zeepkist.Performance.Mod/UpscalingPostProcessTransaction.cs',
    'src/Zeepkist.Performance.Mod/UpscalingPostProcessDriver.cs',
    'src/Zeepkist.Performance.Mod/UpscalingBackbufferSubmission.cs',
    'src/Zeepkist.Performance.Mod/UpscalingUiCompatibility.cs',
    'src/Zeepkist.Performance.Mod/UpscalingUiCameraLease.cs',
    'experiments/UpscalingHarness/Assets/Editor/GameCameraSelectionHarness.cs',
    'src/Zeepkist.Performance.Mod/UpscalingGameResetSignals.cs',
    'src/Zeepkist.Performance.Mod/Fsr31GameplayRuntime.cs',
    'src/Zeepkist.Performance.Mod/UpscalingOutlineLease.cs',
    'src/Zeepkist.Performance.Mod/Fsr31GameplayPresenter.cs',
    'src/Zeepkist.Performance.Mod/UpscalingImageEffectCompatibility.cs',
    'experiments/UpscalingHarness/Assets/FsrCameraPipelineChecks.cs',
    'experiments/PostProcessingHookHarness.csproj', 'experiments/PostProcessingRenderChecks.cs',
    'src/Zeepkist.Performance.Mod/UpscalingHxComposite.cs', 'src/Zeepkist.Performance.Mod/UpscalingHxFrameState.cs',
    'src/Zeepkist.Performance.Mod/UpscalingHxLateHook.cs', 'src/Zeepkist.Performance.Mod/UpscalingPostProcessContract.cs',
    'src/Zeepkist.Performance.Mod/UpscalingPostProcessHook.cs', 'experiments/ShippedFsrProbe/HxPostProcessingTrial.cs',
    'experiments/HxAwakeFixture.cs', 'experiments/UpscalingHarness/Assets/HxCompositeFixture.shader',
    'experiments/UpscalingHarness/Assets/Editor/HxCompositeChecks.cs',
    'experiments/UpscalingHarness/Assets/FsrRenderSessionChecks.cs', 'experiments/UpscalingHarness/Assets/FsrSessionOwnerChecks.cs',
    'experiments/UpscalingHarness/Assets/UpscalingRegistryChecks.cs', 'experiments/UpscalingHarness/Assets/PresentationPlayer.cs',
    'experiments/UpscalingHarness/Assets/Editor/PresentationPlayerBuilder.cs', 'experiments/UpscalingHarness/Assets/PresentationResizeRunner.cs',
    'experiments/UpscalingHarness/Assets/BackbufferPresentation.cs',
    'experiments/UpscalingHarness/Assets/LoopUiComposition.cs',
    'experiments/UpscalingHarness/Assets/OutlineAttachmentFixture.shader',
    'src/Zeepkist.Performance.Mod/UpscalingGameCameraSelection.cs', 'src/Zeepkist.Performance.Mod/UpscalingCameraSelection.cs',
    'src/Zeepkist.Performance.Mod/UpscalingCameraCoordinator.cs',
    'experiments/UpscalingHarness/Assets/FsrPreparationChecks.cs', 'experiments/UpscalingHarness/Assets/FsrPrepare.compute',
    'experiments/UpscalingHarness/Assets/FsrSceneSession.cs', 'experiments/UpscalingHarness/Assets/TemporalSequence.cs',
    'experiments/UpscalingHarness/Assets/TemporalProbe.cs', 'experiments/UpscalingHarness/Assets/TemporalProbe.shader',
    'experiments/UpscalingHarness/Assets/Editor/TemporalSequenceRunner.cs', 'experiments/PostProcessingLoopSession.cs',
    'experiments/UpscalingHarness/Assets/Editor/HxOpaqueLeaseChecks.cs', 'test-upscaling-harness.ps1',
    'src/Zeepkist.Performance.Mod/UpscalingApi.cs', 'src/Zeepkist.Performance.Core/UpscalingPolicy.cs',
    'src/Zeepkist.Performance.Fsr/Zeepkist.Performance.Fsr.csproj', 'experiments/ShippedFsrProbe/Plugin.cs',
    'experiments/ShippedFsrProbe/ShippedFsrProbe.csproj', 'experiments/ShippedFsrProbe/FrameEvidence.cs', 'experiments/UpscalingHarness/Assets/FsrReconstructionChecks.cs',
    'experiments/UpscalingHarness/Assets/Editor/FsrGpuHarness.cs', 'build-shipped-fsr-probe.ps1')
$sources += 'src/Zeepkist.Performance.Core/UpscalingRuntimeHost.cs'
$sources += @('BetaGameReferences.targets', 'test-beta-fsr-contract.ps1', 'build-common.ps1')
[pscustomobject]@{
    upstreamCommit = $dependency.commit
    files = @(Get-ChildItem -LiteralPath $package -File | ForEach-Object { [pscustomobject]@{ path = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash } })
    sources = @($sources | ForEach-Object { [pscustomobject]@{ path = $_; sha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $_)).Hash } })
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $package 'package-manifest.json') -Encoding utf8
Write-Host "FSR batch built, NOT installed: $package"
Write-Host 'Close Zeepkist before installing. Diagnostic.Enabled defaults false. Startup GPU checks gate F10 gameplay FSR; F11 cycles quality. Gameplay FSR defaults Off. F9 remains Hx-only.'
