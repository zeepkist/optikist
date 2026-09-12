param(
    [string]$ZeepkistPath,
    [string]$LoadingSourceAssets,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe',
    [switch]$ValidateGpu
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
. (Join-Path $root 'build-common.ps1')
$solution = Join-Path $root 'Zeepkist.Performance.Mod.sln'
$plugin = Join-Path $root 'src\Zeepkist.Performance.Mod\Zeepkist.Performance.Mod.csproj'
$unityProject = Join-Path $root 'experiments\OcclusionAssets'
$bundleOutput = Join-Path $unityProject 'Build\Occlusion'
$unityLog = Join-Path $unityProject 'Build\unity-build.log'
$artifactOutput = Join-Path $root 'artifacts\performance-mod'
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
$unityProcess.WaitForExit()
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
Invoke-ModDotNet $dotnet @('build', $plugin, '--configuration', 'Release', '--no-restore')

$artifact = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.Optikist.dll'
if (-not (Test-Path $bundle)) {
    throw "Occlusion AssetBundle was not produced: $bundle"
}
$bundleHeaderLength = [Math]::Min(128, (Get-Item $bundle).Length)
$bundleHeader = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($bundle), 0, $bundleHeaderLength)
if (-not $bundleHeader.Contains($requiredUnityVersion)) {
    throw "Occlusion AssetBundle does not target required Unity $requiredUnityVersion."
}
New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
Copy-Item -Force $artifact $artifactOutput
Copy-Item -Force $bundle $artifactOutput
$loadingBundle = Join-Path $root 'experiments\LoadingAssets\Build\ZeepCentraal.Optikist.loading'
$installFiles = @($artifact, $bundle)
# The managed Optikist assembly references the pinned FSR algorithm library even
# while gameplay registration remains gated off. Ship its dependency and notices.
$fsrLibrary = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\FidelityFX.FSR.dll'
if (-not (Test-Path -LiteralPath $fsrLibrary)) { throw 'Optikist FSR managed dependency missing.' }
Copy-Item -LiteralPath $fsrLibrary -Destination $artifactOutput -Force
$fsrLicense = Join-Path $artifactOutput 'FSR3Unity-LICENSE.md'
Copy-Item -LiteralPath (Join-Path $root 'experiments\UpscalingHarness\Packages\fidelityfx.fsr\LICENSE.md') -Destination $fsrLicense -Force
$fsrNotices = Join-Path $root 'FSR-THIRD-PARTY-NOTICES.md'
Copy-Item -LiteralPath $fsrNotices -Destination $artifactOutput -Force
$installFiles += @($fsrLibrary, $fsrLicense, $fsrNotices)
if (Test-Path $loadingBundle) {
    $loadingLog = Join-Path $root 'experiments\LoadingAssets\Build\unity-loading-build.log'
    if (!(Select-String -Path $loadingLog -SimpleMatch 'Loading AssetBundle validated:')) {
        throw 'Loading UI bundle exists but has not passed validation.'
    }
    Copy-Item -Force $loadingBundle $artifactOutput
    $installFiles += $loadingBundle
} else {
    Write-Warning 'Loading UI bundle absent. Consolidated loading will use vanilla fallback. Build with -LoadingSourceAssets to enable it.'
}
Write-Host "Built performance mod artifacts in $artifactOutput"

if ($ZeepkistPath) {
    Install-ModArtifacts $ZeepkistPath $installFiles
}
