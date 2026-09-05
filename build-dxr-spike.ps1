param(
    [string]$ZeepkistPath,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe',
    [switch]$ValidateGpu
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
. (Join-Path $root 'build-common.ps1')
$solution = Join-Path $root 'Zeepkist.Performance.DxrSpike.sln'
$project = Join-Path $root 'src\Zeepkist.Performance.DxrSpike.Mod\Zeepkist.Performance.DxrSpike.Mod.csproj'
$unityProject = Join-Path $root 'experiments\DxrAssets'
$bundleOutput = Join-Path $unityProject 'Build\DxrSpike'
$unityLog = Join-Path $unityProject 'Build\unity-build.log'
$artifactOutput = Join-Path $root 'artifacts\dxr-spike'
$bundleName = 'zeepkist.performance.dxr'
$bundle = Join-Path $bundleOutput $bundleName
$requiredUnityVersion = '2021.3.10f1'
$graphicsArguments = if ($ValidateGpu) { '-force-d3d12' } else { '-nographics' }

$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnet = if ($dotnetCommand) {
    $dotnetCommand.Source
} else {
    Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}
if (-not (Test-Path $dotnet)) {
    throw '.NET 8 SDK was not found.'
}
if (-not (Test-Path $UnityPath)) {
    throw "Unity 2021.3 editor was not found: $UnityPath"
}

Invoke-ModDotNet $dotnet @('test', $solution, '--configuration', 'Release')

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
        '-executeMethod', 'DxrAssetBundleBuilder.BuildFromCommandLine',
        '-dxrOutput', "`"$bundleOutput`"",
        '-logFile', "`"$unityLog`""
    ) `
    -PassThru
# Wait for the editor, not its persistent compiler-server descendants.
$unityProcess.WaitForExit()
if ($unityProcess.ExitCode -ne 0) {
    if (Test-Path -LiteralPath $unityLog) {
        Get-Content -LiteralPath $unityLog -Tail 200
    }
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
if (-not (Select-String -Path $unityLog -SimpleMatch 'DXR AssetBundle built:')) {
    Get-Content $unityLog -Tail 200
    throw 'Unity exited without executing DXR AssetBundle builder.'
}
if (-not (Test-Path $bundle)) {
    throw "DXR AssetBundle was not produced: $bundle"
}
$bundleHeaderLength = [Math]::Min(128, (Get-Item $bundle).Length)
$bundleHeader = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($bundle), 0, $bundleHeaderLength)
if (-not $bundleHeader.Contains($requiredUnityVersion)) {
    throw "DXR AssetBundle does not target required Unity $requiredUnityVersion."
}

if (-not (Select-String -Path $unityLog -SimpleMatch 'DXR AssetBundle validated:')) {
    throw 'DXR AssetBundle did not pass typed load validation.'
}
Invoke-ModDotNet $dotnet @('build', $project, '--configuration', 'Release', '--no-restore')

New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
$plugin = Join-Path $root 'src\Zeepkist.Performance.DxrSpike.Mod\bin\Release\net472\ZeepCentraal.ZeepkistPerformance.DxrSpike.dll'
Copy-Item -Force $plugin $artifactOutput
Copy-Item -Force $bundle $artifactOutput
Write-Host "Built DXR spike artifacts in $artifactOutput"

if ($ZeepkistPath) {
    Install-ModArtifacts $ZeepkistPath @($plugin, $bundle)
}
