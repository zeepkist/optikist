param(
    [string]$ZeepkistPath,
    [string]$UpscalingPackage,
    [string]$LoadingSourceAssets = 'X:\Unity Asset Ripper\v18_1\Zeepkist\ExportedProject\Assets',
    [string]$BetaGameAssembliesPath = 'X:\Unity Asset Ripper\v18_1\Zeepkist\AuxiliaryFiles\GameAssemblies',
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe',
    [switch]$ValidateGpu
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
. (Join-Path $root 'build-common.ps1')
$upscalingPayloads = @()
if ($UpscalingPackage) {
    $UpscalingPackage = (Resolve-Path -LiteralPath $UpscalingPackage).Path
    $fsrManifest = Get-Content -LiteralPath (Join-Path $UpscalingPackage 'package-manifest.json') -Raw | ConvertFrom-Json
    if ($fsrManifest.sources.Count -lt 60 -or $fsrManifest.files.Count -ne 7) { throw 'Incomplete FSR validation manifest.' }
    foreach ($entry in $fsrManifest.sources) {
        if ((Get-FileHash -LiteralPath (Join-Path $root $entry.path)).Hash -ne $entry.sha256) { throw "FSR source changed since GPU validation: $($entry.path)" }
    }
    foreach ($entry in $fsrManifest.files) {
        if ((Get-FileHash -LiteralPath (Join-Path $UpscalingPackage $entry.path)).Hash -ne $entry.sha256) { throw "FSR payload changed: $($entry.path)" }
    }
    $upscalingPayloads = @('ZeepCentraal.Optikist.upscaling', 'ZeepCentraal.Optikist.upscaling.sha256', 'fsr-dependency-manifest.json') |
        ForEach-Object { Join-Path $UpscalingPackage $_ }
    if ($ZeepkistPath -and (Get-ChildItem -LiteralPath (Join-Path $ZeepkistPath 'BepInEx\plugins') -Recurse -Filter 'ZeepCentraal.GateA.*Probe.dll')) {
        throw 'Remove diagnostic probe packages before installing standalone Optikist FSR. Keep a backup; never load two camera owners.'
    }
    $metadataGame = if ($ZeepkistPath) { $ZeepkistPath } else { 'X:\Steam\steamapps\common\Zeepkist' }
    & (Join-Path $root 'test-beta-fsr-contract.ps1') -BetaGameAssembliesPath $BetaGameAssembliesPath -GamePath $metadataGame
}
$solution = Join-Path $root 'Zeepkist.Performance.Mod.sln'
$plugin = Join-Path $root 'src\Zeepkist.Performance.Mod\Zeepkist.Performance.Mod.csproj'
$unityProject = Join-Path $root 'experiments\OcclusionAssets'
$bundleOutput = Join-Path $unityProject 'Build\Occlusion'
$unityLog = Join-Path $unityProject 'Build\unity-build.log'
$artifactOutput = Join-Path $root $(if ($UpscalingPackage) { 'artifacts\standalone-fsr-preview' } else { 'artifacts\performance-mod' })
$bundleName = 'ZeepCentraal.Optikist.occlusion'
$bundle = Join-Path $bundleOutput $bundleName
$requiredUnityVersion = '2021.3.10f1'
$graphicsArguments = if ($ValidateGpu) { '-force-d3d12' } else { '-nographics' }
$dotnetCommand = Get-Command dotnet.exe -ErrorAction SilentlyContinue
$dotnet = if ($dotnetCommand) {
    $dotnetCommand.Source
} else {
    Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}
if (-not (Test-Path $dotnet)) {
    throw '.NET 8 SDK was not found.'
}
if (-not (Test-Path $UnityPath)) {
    throw "Unity 2021.3.10f1 editor was not found: $UnityPath"
}

Invoke-ModDotNet $dotnet @('test', $solution, '--configuration', 'Release')
& (Join-Path $root 'tests\PackageValidation.Tests.ps1')
if ($UpscalingPackage) { & (Join-Path $root 'tests\BetaFsrIntegration.Tests.ps1') }
if ($LoadingSourceAssets) {
    & (Join-Path $root 'build-loading-ui.ps1') -SourceAssets $LoadingSourceAssets -UnityPath $UnityPath
}

New-Item -ItemType Directory -Force -Path $bundleOutput | Out-Null
Remove-Item -Force -ErrorAction SilentlyContinue $bundle
Remove-Item -Force -ErrorAction SilentlyContinue $unityLog
$unityProcess = Start-Process `
    -FilePath $UnityPath `
    -ArgumentList @(
        '-batchmode',
        $graphicsArguments,
        '-quit',
        '-projectPath', "`"$unityProject`"",
        '-executeMethod', 'OcclusionAssetBundleBuilder.BuildFromCommandLine',
        '-occlusionOutput', "`"$bundleOutput`"",
        '-logFile', "`"$unityLog`""
    ) `
    -NoNewWindow `
    -PassThru
# Wait for the editor, not its persistent compiler-server descendants.
$null = $unityProcess.Handle
Wait-ModProcess $unityProcess
if ($unityProcess.ExitCode -ne 0) {
    if (Test-Path -LiteralPath $unityLog) { Get-Content -LiteralPath $unityLog -Tail 200 }
    throw "Unity exited with code $($unityProcess.ExitCode). Expected build log: $unityLog"
}
if (-not (Test-Path -LiteralPath $unityLog -PathType Leaf)) {
    throw "Unity exited without creating build log: $unityLog"
}
if (Select-String -Path $unityLog -SimpleMatch 'Unity has not been activated with a valid License') {
    Get-Content $unityLog -Tail 200
    throw 'Unity batch build has no valid license.'
}
if (Select-String -Path $unityLog -SimpleMatch -Pattern 'Shader error', 'is disabled in the build') {
    Get-Content $unityLog -Tail 200
    throw 'Unity reported a shader compile error or disabled required module.'
}
if (-not (Select-String -Path $unityLog -SimpleMatch 'Occlusion AssetBundle built:')) {
    Get-Content $unityLog -Tail 200
    throw 'Unity exited without executing occlusion AssetBundle builder.'
}

if (-not (Select-String -Path $unityLog -SimpleMatch 'Occlusion AssetBundle validated:')) {
    throw 'Occlusion AssetBundle did not pass typed load validation.'
}
Invoke-ModDotNet $dotnet @('build', $plugin, '--configuration', 'Release', '--no-restore', "-p:BetaGameAssembliesPath=$BetaGameAssembliesPath")

$artifact = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.Optikist.dll'
if ($UpscalingPackage) { & (Join-Path $root 'tests\BetaFsrHostMetadata.Tests.ps1') -AssemblyPath $artifact }
if (-not (Test-Path $bundle)) {
    throw "Occlusion AssetBundle was not produced: $bundle"
}
$bundleHeaderLength = [Math]::Min(128, (Get-Item $bundle).Length)
$bundleHeader = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($bundle), 0, $bundleHeaderLength)
if (-not $bundleHeader.Contains($requiredUnityVersion)) {
    throw "Occlusion AssetBundle does not target required Unity $requiredUnityVersion."
}
$loadingBundle = Join-Path $root 'experiments\LoadingAssets\Build\ZeepCentraal.Optikist.loading'
$installFiles = @($artifact, $bundle)
# The managed Optikist assembly references the pinned FSR algorithm library even
# while gameplay registration remains gated off. Ship its dependency and notices.
$fsrLibrary = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\FidelityFX.FSR.dll'
if (-not (Test-Path -LiteralPath $fsrLibrary)) { throw 'Optikist FSR managed dependency missing.' }
if ($UpscalingPackage -and (Get-FileHash -LiteralPath $fsrLibrary).Hash -ne (Get-FileHash -LiteralPath (Join-Path $UpscalingPackage 'FidelityFX.FSR.dll')).Hash) {
    throw 'Compiled FSR algorithm differs from GPU-validated package.'
}
New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
Copy-Item -LiteralPath $fsrLibrary -Destination $artifactOutput -Force
$fsrLicense = Join-Path $artifactOutput 'FSR3Unity-LICENSE.md'
Copy-Item -LiteralPath (Join-Path $root 'experiments\UpscalingHarness\Packages\fidelityfx.fsr\LICENSE.md') -Destination $fsrLicense -Force
$fsrNotices = Join-Path $root 'FSR-THIRD-PARTY-NOTICES.md'
Copy-Item -LiteralPath $fsrNotices -Destination $artifactOutput -Force
$installFiles += @($fsrLibrary, $fsrLicense, $fsrNotices)
foreach ($payload in $upscalingPayloads) { Copy-Item -LiteralPath $payload -Destination $artifactOutput -Force }
$installFiles += $upscalingPayloads
if (!$UpscalingPackage) { Write-Warning 'No validated upscaling payload supplied. FSR requires -UpscalingPackage; Off remains usable without it.' }
if (Test-Path $loadingBundle) {
    $loadingLog = Join-Path $root 'experiments\LoadingAssets\Build\unity-loading-build.log'
    if (!(Select-String -Path $loadingLog -SimpleMatch 'Loading AssetBundle validated:')) {
        throw 'Loading UI bundle exists but has not passed validation.'
    }
    $installFiles += $loadingBundle
} else {
    throw 'Required Loading UI bundle absent. Build with -LoadingSourceAssets.'
}
if (!(Test-Path $artifact)) { throw 'Required Optikist DLL absent.' }
$loadingHeader = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($loadingBundle), 0, 80)
if (!$loadingHeader.Contains($requiredUnityVersion)) { throw 'Loading UI bundle Unity version mismatch.' }
Assert-OptikistPackage $installFiles -IncludeUpscaling:([bool]$UpscalingPackage)
foreach ($file in $installFiles) {
    $destination = Join-Path $artifactOutput (Split-Path $file -Leaf)
    if ([IO.Path]::GetFullPath($file) -ne [IO.Path]::GetFullPath($destination)) { Copy-Item -Force $file $destination }
}
if ($UpscalingPackage) {
    $payloadEntries = @($installFiles | ForEach-Object {
        $name = Split-Path $_ -Leaf
        $hash = (Get-FileHash -LiteralPath $_).Hash
        if ((Get-FileHash -LiteralPath (Join-Path $artifactOutput $name)).Hash -ne $hash) { throw "Packaged hash mismatch: $name" }
        [pscustomobject]@{ path = $name; sha256 = $hash }
    })
    $hostSources = @('src/Zeepkist.Performance.Core/UpscalingRuntimeHost.cs', 'src/Zeepkist.Performance.Mod/OptikistUpscaling.cs',
        'src/Zeepkist.Performance.Mod/Plugin.cs', 'src/Zeepkist.Performance.Mod/PerformanceConfigService.cs',
        'src/Zeepkist.Performance.Mod/UpscalingStatusDrawer.cs', 'build.ps1', 'build-common.ps1', 'BetaGameReferences.targets', 'test-beta-fsr-contract.ps1', 'install-optikist-fsr.ps1', 'tests/BetaFsrIntegration.Tests.ps1', 'tests/BetaFsrHostMetadata.Tests.ps1')
    $hostSources += @('Directory.Build.props', 'src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj')
    foreach ($sourceDirectory in @('src/Zeepkist.Performance.Mod', 'src/Zeepkist.Performance.Core')) {
        $hostSources += @(Get-ChildItem -LiteralPath (Join-Path $root $sourceDirectory) -Filter '*.cs' -File | ForEach-Object { $sourceDirectory + '/' + $_.Name })
    }
    $hostSources = @($hostSources | Sort-Object -Unique)
    $manifestPath = Join-Path $artifactOutput 'upscaling-build-manifest.json'
    [pscustomobject]@{
        experimental = $true
        upstreamCommit = $fsrManifest.upstreamCommit
        files = $payloadEntries
        gpuValidationSources = $fsrManifest.sources
        hostSources = @($hostSources | ForEach-Object { [pscustomobject]@{ path = $_; sha256 = (Get-FileHash -LiteralPath (Join-Path $root $_)).Hash } })
        liveHostValidated = $false
        betaCompatibilityCommit = '513fa42e13129d48c5b52a3ef0fb17ef8784bb18'
        betaReferences = @('Zeepkist.dll', 'HxVolumetricLighting.dll', 'Unity.Postprocessing.Runtime.dll' | ForEach-Object { [pscustomobject]@{ path = $_; sha256 = (Get-FileHash -LiteralPath (Join-Path $BetaGameAssembliesPath $_)).Hash } })
        validationStatus = 'Beta metadata and automated gates passed; user-run gameplay validation pending.'
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $manifestPath -Encoding utf8
    $installFiles += $manifestPath
}
Write-Host "Built performance mod artifacts in $artifactOutput"

if ($ZeepkistPath) {
    Install-ModArtifacts $ZeepkistPath $installFiles
}
