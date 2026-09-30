param(
    [ValidateSet('Direct3D11', 'Direct3D12')][string]$GraphicsApi = 'Direct3D11',
    [ValidateSet('FsrPostProcessing', 'FsrScene', 'Fsr', 'Depth', 'Temporal', 'Composition', 'Native', 'CameraLifecycle', 'CoordinatorRender', 'GameCameraSelection', 'PostProcessingContract', 'PostProcessingHook', 'PostProcessingRender', 'PostProcessingAntialiasing', 'PostProcessingComposition', 'PostProcessingLoop', 'PostProcessingLoopUi', 'PostProcessingAutomatic', 'PostProcessingPresentation', 'PostProcessingPresentationResize')][string]$Gate = 'Depth',
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe',
    [string]$PostProcessingAssembly = 'X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\Unity.Postprocessing.Runtime.dll',
    [ValidateSet('Gamma', 'Linear')][string]$ColourSpace = 'Gamma',
    [switch]$UseFsr,
    [switch]$UseHxFixture,
    [switch]$UseHxTrial
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'build-common.ps1')
if ([IO.Path]::GetFileName($UnityPath) -ine 'Unity.exe') { throw 'Harness only accepts Unity editor, never the game executable.' }
$isPresentation = $Gate -in @('PostProcessingPresentation', 'PostProcessingPresentationResize')
if ($UseFsr -and (-not $isPresentation -or $GraphicsApi -ne 'Direct3D11')) {
    throw '-UseFsr requires a Direct3D11 standalone presentation gate.'
}
if ($UseHxFixture -and ($GraphicsApi -ne 'Direct3D11' -or (-not $UseFsr -and $Gate -ne 'FsrPostProcessing'))) {
    throw '-UseHxFixture requires FsrPostProcessing or a DX11 -UseFsr presentation gate.'
}
if ($UseHxTrial -and ($UseHxFixture -or $UseFsr -or $GraphicsApi -ne 'Direct3D11' -or (-not $isPresentation -and $Gate -ne 'PostProcessingAutomatic'))) {
    throw '-UseHxTrial requires a DX11 PostProcessingAutomatic or non-FSR presentation gate.'
}
if ($PSBoundParameters.ContainsKey('ColourSpace') -and -not $isPresentation) {
    throw '-ColourSpace applies only to standalone presentation gates.'
}
$isPostProcessing = $Gate.StartsWith('PostProcessing') -or $Gate -eq 'FsrPostProcessing'
$needsHookHarness = $isPostProcessing -and $Gate -ne 'PostProcessingContract'
$project = Join-Path $PSScriptRoot 'experiments\UpscalingHarness'
foreach ($name in @('UpscalingSkyCameraLease', 'UpscalingOpaqueBaseline', 'UpscalingOutlineLease', 'UpscalingHxComposite', 'UpscalingHxFrameState', 'Fsr31CameraPipeline', 'UpscalingBackbufferSubmission', 'UpscalingUiCompatibility', 'UpscalingUiCameraLease', 'Fsr31GameplayPresenter')) {
    $source = Join-Path $PSScriptRoot "src/Zeepkist.Performance.Mod/$name.cs"
    $copy = Join-Path $project "Assets/$name.cs"
    Copy-Item -LiteralPath $source -Destination $copy -Force
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) { throw "Hx source copy mismatch: $name" }
}
foreach ($sourcePath in @('src/Zeepkist.Performance.Core/UpscalingPolicy.cs', 'src/Zeepkist.Performance.Mod/UpscalingApi.cs', 'src/Zeepkist.Performance.Mod/Fsr31Backend.cs', 'src/Zeepkist.Performance.Mod/Fsr31ShaderBundle.cs', 'src/Zeepkist.Performance.Mod/Fsr31InputPreparation.cs', 'src/Zeepkist.Performance.Mod/UpscalingHxOpaqueLease.cs', 'src/Zeepkist.Performance.Mod/Fsr31RenderSession.cs', 'src/Zeepkist.Performance.Mod/Fsr31RetirementQueue.cs', 'src/Zeepkist.Performance.Mod/Fsr31SessionOwner.cs')) {
    $source = Join-Path $PSScriptRoot $sourcePath
    $copy = Join-Path $project ('Assets/' + [IO.Path]::GetFileName($source))
    Copy-Item -LiteralPath $source -Destination $copy -Force
    if ((Get-FileHash $source).Hash -ne (Get-FileHash $copy).Hash) { throw "FSR source copy mismatch: $sourcePath" }
}
if ($Gate.StartsWith('Fsr') -or $UseFsr) {
    $dependency = Get-Content (Join-Path $PSScriptRoot 'fsr-dependency-manifest.json') -Raw | ConvertFrom-Json
    foreach ($file in $dependency.files) {
        if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $file.path)).Hash -ne $file.sha256) { throw "Pinned FSR source hash mismatch: $($file.path)" }
    }
}
$compatibilitySource = Join-Path $PSScriptRoot 'src\Zeepkist.Performance.Mod\UpscalingImageEffectCompatibility.cs'
$compatibilityCopy = Join-Path $project 'Assets\UpscalingImageEffectCompatibility.cs'
Copy-Item -LiteralPath $compatibilitySource -Destination $compatibilityCopy -Force
if ((Get-FileHash -LiteralPath $compatibilitySource).Hash -ne (Get-FileHash -LiteralPath $compatibilityCopy).Hash) {
    throw 'Image-effect compatibility harness copy hash mismatch.'
}
$selectionSource = Join-Path $PSScriptRoot 'src\Zeepkist.Performance.Mod\UpscalingCameraSelection.cs'
$selectionCopy = Join-Path $project 'Assets\UpscalingCameraSelection.cs'
Copy-Item -LiteralPath $selectionSource -Destination $selectionCopy -Force
if ((Get-FileHash -LiteralPath $selectionSource).Hash -ne (Get-FileHash -LiteralPath $selectionCopy).Hash) {
    throw 'Camera selection harness copy hash mismatch.'
}
# Compile the same source as Optikist, not a separately maintained harness imitation.
# Synchronize for every gate because Unity compiles all Editor fixtures on import.
$coordinatorSource = Join-Path $PSScriptRoot 'src\Zeepkist.Performance.Mod\UpscalingCameraCoordinator.cs'
$coordinatorCopy = Join-Path $project 'Assets\UpscalingCameraCoordinator.cs'
Copy-Item -LiteralPath $coordinatorSource -Destination $coordinatorCopy -Force
if ((Get-FileHash -LiteralPath $coordinatorSource).Hash -ne (Get-FileHash -LiteralPath $coordinatorCopy).Hash) {
    throw 'Camera coordinator harness copy hash mismatch.'
}
$contractSource = Join-Path $PSScriptRoot 'src\Zeepkist.Performance.Mod\UpscalingPostProcessContract.cs'
$contractCopy = Join-Path $project 'Assets\UpscalingPostProcessContract.cs'
Copy-Item -LiteralPath $contractSource -Destination $contractCopy -Force
if ((Get-FileHash -LiteralPath $contractSource).Hash -ne (Get-FileHash -LiteralPath $contractCopy).Hash) {
    throw 'Post-processing contract harness copy hash mismatch.'
}
if ($isPostProcessing -and -not (Test-Path -LiteralPath $PostProcessingAssembly)) {
    throw "Shipped post-processing DLL not found: $PostProcessingAssembly"
}
$output = Join-Path $PSScriptRoot 'artifacts\upscaling-validation'
New-Item -ItemType Directory -Force $output | Out-Null
$log = Join-Path $output ("harness-" + $Gate + '-' + $GraphicsApi + '-' + [Guid]::NewGuid().ToString('N') + '.log')
if ($isPresentation) { $log = Join-Path $output ("harness-$Gate-$GraphicsApi-$ColourSpace-" + $(if ($UseFsr) { 'Fsr-' } else { '' }) + [Guid]::NewGuid().ToString('N') + '.log') }
if ($needsHookHarness) {
    # Separate .NET assembly carries pinned Harmony dependencies; no dependency DLLs
    # or replacement post-processing assembly are imported into Unity Assets or the game.
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
    $hookOutput = Join-Path $output ('hook-managed-' + [Guid]::NewGuid().ToString('N'))
    $hookProject = Join-Path $PSScriptRoot 'experiments\PostProcessingHookHarness.csproj'
    $compilerProcess = Start-Process -FilePath $dotnet -ArgumentList @('build', "`"$hookProject`"", '--configuration', 'Release', '--output', "`"$hookOutput`"") -NoNewWindow -PassThru
    Wait-ModProcess $compilerProcess
    if ($compilerProcess.ExitCode -ne 0) { throw "Windows .NET hook harness build failed (exit $($compilerProcess.ExitCode))." }
    $hookAssembly = Join-Path $hookOutput 'Optikist.GateA.PostProcessingHook.dll'
    if (-not (Test-Path -LiteralPath $hookAssembly)) { throw 'Hook harness assembly missing.' }
}
$graphics = if ($GraphicsApi -eq 'Direct3D11') { '-force-d3d11' } else { '-force-d3d12' }
if ($Gate -eq 'Native') {
    $library = if ($GraphicsApi -eq 'Direct3D11') { 'Optikist.GateA.D3D11.dll' } else { 'Raykist.GateA.D3D12.dll' }
    if (-not (Test-Path -LiteralPath (Join-Path $project "Assets\Plugins\x86_64\$library"))) {
        throw 'Native probe missing. Run ./build-native-access-probe.ps1 first with Unity closed.'
    }
    $manifestPath = Join-Path $PSScriptRoot 'artifacts\native-access-probe\build-manifest.json'
    if (-not (Test-Path -LiteralPath $manifestPath)) { throw 'Native build manifest missing; rebuild the probe.' }
    $nativeManifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $sourceHash = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'experiments\NativeAccessProbe\NativeAccessProbe.cpp')).Hash
    $binary = @($nativeManifest.binaries | Where-Object { ($_.backend + '.dll') -eq $library })
    $installedHash = (Get-FileHash -LiteralPath (Join-Path $project "Assets\Plugins\x86_64\$library")).Hash
    if ($sourceHash -ne $nativeManifest.sourceSha256 -or $binary.Count -ne 1 -or $installedHash -ne $binary[0].sha256) {
        throw 'Native diagnostic source or DLL differs from its manifest; rebuild the probe.'
    }
    Write-Host "Native diagnostic hash verified: $library SHA256=$installedHash"
}
$method = switch ($Gate) {
    'FsrPostProcessing' { 'TemporalSequenceRunner.ValidateFsrPostProcessing' }
    'FsrScene' { 'TemporalSequenceRunner.ValidateFsrScene' }
    'Fsr' { 'FsrGpuHarness.Validate' }
    'CameraLifecycle' { 'CameraLifecycleHarness.Validate' }
    'GameCameraSelection' { 'GameCameraSelectionHarness.Validate' }
    'CoordinatorRender' { 'TemporalSequenceRunner.ValidateCoordinator' }
    'PostProcessingContract' { 'PostProcessingContractHarness.Validate' }
    'PostProcessingHook' { 'PostProcessingHookHarness.Validate' }
    'PostProcessingRender' { 'PostProcessingHookHarness.ValidateRender' }
    'PostProcessingAntialiasing' { 'PostProcessingHookHarness.ValidateAntialiasing' }
    'PostProcessingComposition' { 'PostProcessingHookHarness.ValidateComposition' }
    'PostProcessingLoop' { 'TemporalSequenceRunner.ValidatePostProcessingLoop' }
    'PostProcessingLoopUi' { 'TemporalSequenceRunner.ValidatePostProcessingLoopUi' }
    'PostProcessingAutomatic' { 'TemporalSequenceRunner.ValidatePostProcessingAutomatic' }
    'PostProcessingPresentation' { 'TemporalSequenceRunner.ValidatePostProcessingPresentation' }
    'Temporal' { 'TemporalSequenceRunner.Validate' }
    'Composition' { 'CompositionHarness.Validate' }
    'Native' { 'TemporalSequenceRunner.ValidateNative' }
    default { 'UpscalingHarnessBuilder.Validate' }
}
$arguments = @('-batchmode', $graphics, '-projectPath', "`"$project`"",
    '-executeMethod', $method, '-logFile', "`"$log`"")
# Temporal mode exits itself after Play Mode frames; -quit would abort it early.
if ($isPostProcessing) { $arguments += @('-postProcessingAssembly', "`"$PostProcessingAssembly`"") }
if ($needsHookHarness) { $arguments += @('-hookHarnessAssembly', "`"$hookAssembly`"") }
if ($Gate -notin @('FsrPostProcessing', 'FsrScene', 'Temporal', 'Native', 'CoordinatorRender', 'PostProcessingLoop', 'PostProcessingLoopUi', 'PostProcessingAutomatic', 'PostProcessingPresentation')) { $arguments += '-quit' }
$executable = $UnityPath
if ($isPresentation) {
    # Batch Editor does not render the display camera. Build in batch, then run
    # a real windowed Mono player; never accept an offscreen target as backbuffer.
    $playerDirectory = Join-Path $output ('presentation-player-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $playerDirectory | Out-Null
    $executable = Join-Path $playerDirectory 'GateA.Presentation.exe'
    $buildLog = Join-Path $playerDirectory 'build.log'
    $buildArguments = @('-batchmode', '-quit', $graphics, '-projectPath', "`"$project`"",
        '-executeMethod', 'PresentationPlayerBuilder.Build', '-presentationPlayer', "`"$executable`"", '-presentationColourSpace', $ColourSpace, '-logFile', "`"$buildLog`"")
    $buildProcess = Start-Process -FilePath $UnityPath -ArgumentList $buildArguments -PassThru
    $buildDeadline = [DateTime]::UtcNow.AddMinutes(15)
    while (-not $buildProcess.WaitForExit(1000)) {
        if ([DateTime]::UtcNow -ge $buildDeadline) {
            $buildProcess.Kill()
            throw "Presentation player build timed out. Log: $buildLog"
        }
    }
    if ($buildProcess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $executable) -or
        -not (Test-Path -LiteralPath $buildLog) -or
        -not (Select-String -LiteralPath $buildLog -SimpleMatch 'Presentation player build PASSED.')) {
        if (Test-Path -LiteralPath $buildLog) {
            Select-String -LiteralPath $buildLog -Pattern 'Exception:|error CS|Shader error|Error building' -Context 2,6 |
                Select-Object -First 10 | ForEach-Object { $_.ToString() } | Write-Host
        }
        throw "Presentation player build failed. Log: $buildLog"
    }
    Write-Host "Presentation player built. Build log: $buildLog"
    $arguments = @($graphics, '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720',
        '-postProcessingAssembly', "`"$PostProcessingAssembly`"", '-hookHarnessAssembly', "`"$hookAssembly`"", '-presentationColourSpace', $ColourSpace, '-logFile', "`"$log`"")
    if ($Gate -eq 'PostProcessingPresentationResize') { $arguments += '-presentationResize' }
    if ($UseFsr) {
        $fsrBundle = Join-Path $PSScriptRoot 'artifacts\fsr-assets\ZeepCentraal.Optikist.upscaling'
        if (-not (Test-Path -LiteralPath $fsrBundle)) { throw 'Build FSR shaders with -Gate Fsr first.' }
        $arguments += @('-fsrBundle', "`"$fsrBundle`"", '-fsrBundleSha256', (Get-FileHash -LiteralPath $fsrBundle).Hash)
    }
}
if ($UseHxFixture) { $arguments += '-fsrHxFixture' }
if ($UseHxTrial) { $arguments += '-hxNativeTrial' }
$process = Start-Process -FilePath $executable -ArgumentList $arguments -PassThru
$deadline = [DateTime]::UtcNow.AddMinutes(5)
while (-not $process.WaitForExit(1000)) {
    if ([DateTime]::UtcNow -ge $deadline) {
        # Only terminate the editor process created by this invocation.
        $process.Kill()
        throw "Harness timed out after 5 minutes. Log: $log"
    }
}
if (-not (Test-Path -LiteralPath $log)) { throw "Unity produced no log: $log" }
$marker = switch ($Gate) {
    'FsrPostProcessing' { 'fsr-post-processing' }
    'FsrScene' { 'fsr-scene' }
    'Fsr' { 'fsr' }
    'CameraLifecycle' { 'camera-lifecycle' }
    'GameCameraSelection' { 'game-camera-selection' }
    'CoordinatorRender' { 'coordinator-render' }
    'PostProcessingContract' { 'post-processing-contract' }
    'PostProcessingHook' { 'post-processing-hook' }
    'PostProcessingRender' { 'post-processing-render' }
    'PostProcessingAntialiasing' { 'post-processing-antialiasing' }
    'PostProcessingComposition' { 'post-processing-composition' }
    'PostProcessingLoop' { 'post-processing-loop' }
    'PostProcessingLoopUi' { 'post-processing-loop-ui' }
    'PostProcessingAutomatic' { 'post-processing-automatic' }
    'PostProcessingPresentation' { 'post-processing-presentation' }
    'PostProcessingPresentationResize' { 'post-processing-presentation-resize' }
    'Temporal' { 'temporal-sequence' }
    'Composition' { 'composition' }
    'Native' { 'native-access' }
    default { 'depth-coordinate' }
}
if ($process.ExitCode -ne 0 -or -not (Select-String -LiteralPath $log -SimpleMatch "Upscaling harness $marker gate PASSED: $GraphicsApi.")) {
    Get-Content -LiteralPath $log -Tail 20
    # Unity's shutdown allocator report can bury the actual assertion hundreds of lines back.
    Select-String -LiteralPath $log -Pattern 'Exception:|FAILED:|error CS|Shader error' -Context 2,6 |
        Select-Object -First 10 | ForEach-Object { $_.ToString() } | Write-Host
    throw "Upscaling harness failed. Log: $log"
}
if (Select-String -LiteralPath $log -SimpleMatch 'Dimensions of color surface does not match dimensions of depth surface') {
    throw "Unity reported mismatched colour/depth attachments despite completion markers. Log: $log"
}
if (Select-String -LiteralPath $log -Pattern '^[A-Za-z0-9_.]*Exception:|^Shader error|error CS[0-9]+') {
    throw "Unity logged an exception or shader/compiler error despite completion markers. Log: $log"
}
if ($Gate -eq 'Fsr' -and -not (Select-String -LiteralPath $log -SimpleMatch 'Shipped outline attachment PASSED:')) {
    throw "Shipped outline attachment/cache regression did not complete. Log: $log"
}
if ($Gate -eq 'Fsr' -and -not (Select-String -LiteralPath $log -SimpleMatch 'Shipped Hx attachments PASSED: 24')) {
    throw "Shipped Hx allocation/MRT regression did not complete. Log: $log"
}
if ($isPresentation -and -not (Select-String -LiteralPath $log -SimpleMatch "Presentation colour-space contract PASSED: $ColourSpace.")) {
    throw "Presentation did not verify requested colour space $ColourSpace. Log: $log"
}
if ($isPresentation) {
    $orderRuns = if ($Gate -eq 'PostProcessingPresentationResize') { 3 } else { 1 }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'Gameplay presentation order PASSED:').Count -ne $orderRuns) {
        throw "Shipped camera-order regression did not verify all $orderRuns lifecycles. Log: $log"
    }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'Shipped outline camera PASSED:').Count -ne $orderRuns) {
        throw "Shipped outline automatic-camera regression did not verify all $orderRuns lifecycles. Log: $log"
    }
}
if ($UseFsr -or $Gate -eq 'FsrPostProcessing') {
    $pipelineFrames = if ($Gate -eq 'PostProcessingPresentationResize') { 135 } else { 45 }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'FSR automatic camera pipeline PASSED:').Count -ne $pipelineFrames) {
        throw "FSR shared camera pipeline did not verify all $pipelineFrames frames. Log: $log"
    }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'Automatic post-process driver PASSED:').Count -ne $pipelineFrames) {
        throw "Runtime callback driver did not verify all $pipelineFrames frames. Log: $log"
    }
}
if ($UseFsr) {
    $frames = if ($Gate -eq 'PostProcessingPresentationResize') { 135 } else { 45 }
    foreach ($evidence in @('FSR moving scene frame PASSED:', 'FSR post-processing insertion/restoration PASSED:', 'Backbuffer presentation PASSED:')) {
        if (@(Select-String -LiteralPath $log -SimpleMatch $evidence).Count -ne $frames) {
            throw "FSR presentation requires $frames verified frames for '$evidence'. Log: $log"
        }
    }
}
if ($UseHxFixture) {
    $frames = if ($Gate -eq 'PostProcessingPresentationResize') { 135 } else { 45 }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'Hx automatic handoff PASSED:').Count -ne $frames) {
        throw "Hx integration did not verify all $frames handoffs. Log: $log"
    }
}
if ($UseHxTrial) {
    $frames = if ($Gate -eq 'PostProcessingPresentationResize') { 135 } else { 45 }
    if (@(Select-String -LiteralPath $log -SimpleMatch 'Hx native-resolution trial PASSED:').Count -ne $frames) {
        throw "Hx trial did not verify all $frames handoffs. Log: $log"
    }
}
if (($UseHxFixture -or $UseHxTrial) -and (Select-String -LiteralPath $log -Pattern '^[A-Za-z_][A-Za-z0-9_.]*Exception:|^Shader error')) {
    throw "Hx harness logged an exception/shader error despite completion markers. Log: $log"
}
Write-Host "$Gate gate passed. Log: $log"
