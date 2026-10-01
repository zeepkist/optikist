param(
    [string]$ZeepkistPath,
    [string]$LoadingSourceAssets,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
. (Join-Path $root 'build-common.ps1')
$solution = Join-Path $root 'Zeepkist.Performance.Mod.sln'
$plugin = Join-Path $root 'src\Zeepkist.Performance.Mod\Zeepkist.Performance.Mod.csproj'
$artifactOutput = Join-Path $root 'artifacts\performance-mod'
$dotnetCommand = Get-Command dotnet.exe -ErrorAction SilentlyContinue
$dotnet = if ($dotnetCommand) {
    $dotnetCommand.Source
} else {
    Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}
if (-not (Test-Path $dotnet)) {
    throw '.NET 8 SDK was not found.'
}

Invoke-ModDotNet $dotnet @('test', $solution, '--configuration', 'Release')
if ($LoadingSourceAssets) {
    & (Join-Path $root 'build-loading-ui.ps1') -SourceAssets $LoadingSourceAssets -UnityPath $UnityPath
}

Invoke-ModDotNet $dotnet @('build', $plugin, '--configuration', 'Release', '--no-restore')

$artifact = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.Optikist.dll'
New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
Copy-Item -Force $artifact $artifactOutput
$loadingBundle = Join-Path $root 'experiments\LoadingAssets\Build\ZeepCentraal.Optikist.loading'
$installFiles = @($artifact)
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
