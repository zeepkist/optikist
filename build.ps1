param(
    [string]$ZeepkistPath,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.21f1\Editor\Unity.exe'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$solution = Join-Path $root 'Zeepkist.Performance.Mod.sln'
$plugin = Join-Path $root 'src\Zeepkist.Performance.Mod\Zeepkist.Performance.Mod.csproj'
$unityProject = Join-Path $root 'experiments\OcclusionAssets'
$bundleOutput = Join-Path $unityProject 'Build\Occlusion'
$unityLog = Join-Path $unityProject 'Build\unity-build.log'
$artifactOutput = Join-Path $root 'artifacts\performance-mod'
$bundleName = 'zeepkist.performance.occlusion'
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
    throw "Unity 2021.3 editor was not found: $UnityPath"
}

function Invoke-DotNet {
    param([string[]]$Arguments)

    $process = Start-Process `
        -FilePath $dotnet `
        -ArgumentList $Arguments `
        -NoNewWindow `
        -Wait `
        -PassThru
    if ($process.ExitCode -ne 0) { exit $process.ExitCode }
}

Invoke-DotNet @('test', $solution, '--configuration', 'Release')

New-Item -ItemType Directory -Force -Path $bundleOutput | Out-Null
$unityProcess = Start-Process `
    -FilePath $UnityPath `
    -ArgumentList @(
        '-batchmode',
        '-nographics',
        '-quit',
        '-projectPath', $unityProject,
        '-executeMethod', 'OcclusionAssetBundleBuilder.BuildFromCommandLine',
        '-occlusionOutput', $bundleOutput,
        '-logFile', $unityLog
    ) `
    -NoNewWindow `
    -PassThru
$unityProcess.WaitForExit()
if ($unityProcess.ExitCode -ne 0) {
    Get-Content $unityLog -Tail 200
    exit $unityProcess.ExitCode
}
if (Select-String -Path $unityLog -SimpleMatch 'Shader error') {
    Get-Content $unityLog -Tail 200
    throw 'Unity reported a shader compile error.'
}

Invoke-DotNet @('build', $plugin, '--configuration', 'Release', '--no-restore')

$artifact = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.ZeepkistPerformance.dll'
$bundle = Join-Path $bundleOutput $bundleName
if (-not (Test-Path $bundle)) {
    throw "Occlusion AssetBundle was not produced: $bundle"
}
New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
Copy-Item -Force $artifact $artifactOutput
Copy-Item -Force $bundle $artifactOutput
Write-Host "Built performance mod artifacts in $artifactOutput"

if ($ZeepkistPath) {
    $destination = Join-Path $ZeepkistPath 'BepInEx\plugins\ZeepCentraalPerformance'
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -Force $artifact $destination
    Copy-Item -Force $bundle $destination
    Write-Host "Installed to $destination"
}
