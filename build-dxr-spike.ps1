param(
    [string]$ZeepkistPath,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.21f1\Editor\Unity.exe'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$solution = Join-Path $root 'Zeepkist.Performance.DxrSpike.sln'
$project = Join-Path $root 'src\Zeepkist.Performance.DxrSpike.Mod\Zeepkist.Performance.DxrSpike.Mod.csproj'
$unityProject = Join-Path $root 'experiments\DxrAssets'
$bundleOutput = Join-Path $unityProject 'Build\DxrSpike'
$unityLog = Join-Path $unityProject 'Build\unity-build.log'
$artifactOutput = Join-Path $root 'artifacts\dxr-spike'
$bundleName = 'zeepkist.performance.dxr'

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

& $dotnet test $solution --configuration Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force -Path $bundleOutput | Out-Null
& $UnityPath `
    -batchmode `
    -nographics `
    -quit `
    -projectPath $unityProject `
    -executeMethod DxrAssetBundleBuilder.BuildFromCommandLine `
    -dxrOutput $bundleOutput `
    -logFile $unityLog
if ($LASTEXITCODE -ne 0) {
    Get-Content $unityLog -Tail 200
    exit $LASTEXITCODE
}
if (Select-String -Path $unityLog -SimpleMatch 'Shader error') {
    Get-Content $unityLog -Tail 200
    throw 'Unity reported a shader compile error.'
}

& $dotnet build $project --configuration Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
$plugin = Join-Path $root 'src\Zeepkist.Performance.DxrSpike.Mod\bin\Release\net472\ZeepCentraal.ZeepkistPerformance.DxrSpike.dll'
$bundle = Join-Path $bundleOutput $bundleName
Copy-Item -Force $plugin $artifactOutput
Copy-Item -Force $bundle $artifactOutput
Write-Host "Built DXR spike artifacts in $artifactOutput"

if ($ZeepkistPath) {
    $destination = Join-Path $ZeepkistPath 'BepInEx\plugins\ZeepCentraalPerformanceDxrSpike'
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -Force $plugin $destination
    Copy-Item -Force $bundle $destination
    Write-Host "Installed DXR spike to $destination"
}
