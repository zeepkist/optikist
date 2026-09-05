param(
    [string]$ZeepkistPath,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe'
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
$bundle = Join-Path $bundleOutput $bundleName
$requiredUnityVersion = '2021.3.10f1'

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
Remove-Item -Force -ErrorAction SilentlyContinue $bundle
Remove-Item -Force -ErrorAction SilentlyContinue $unityLog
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
if (Select-String -Path $unityLog -SimpleMatch 'Unity has not been activated with a valid License') {
    Get-Content $unityLog -Tail 200
    throw 'Unity batch build has no valid license.'
}
if (Select-String -Path $unityLog -SimpleMatch 'Shader error') {
    Get-Content $unityLog -Tail 200
    throw 'Unity reported a shader compile error.'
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

& $dotnet build $project --configuration Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
$plugin = Join-Path $root 'src\Zeepkist.Performance.DxrSpike.Mod\bin\Release\net472\ZeepCentraal.ZeepkistPerformance.DxrSpike.dll'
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
