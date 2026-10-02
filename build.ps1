param(
    [string]$ZeepkistPath,
    [string]$LoadingSourceAssets,
    [string]$ReflectionTestGameDirectory,
    [switch]$BuildReflectionAssets,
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
& (Join-Path $root 'tests\Test-GameplayMeasurements.ps1')
if ($LoadingSourceAssets) {
    & (Join-Path $root 'build-loading-ui.ps1') -SourceAssets $LoadingSourceAssets -UnityPath $UnityPath
}
if ($BuildReflectionAssets) {
    $reflectionGame = if ($ReflectionTestGameDirectory) { $ReflectionTestGameDirectory } else { $ZeepkistPath }
    & (Join-Path $root 'build-reflections.ps1') -UnityPath $UnityPath -GameDirectory $reflectionGame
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
$reflectionBundle = Join-Path $root 'experiments\ReflectionAssets\Build\ZeepCentraal.Optikist.reflections'
if (Test-Path -LiteralPath $reflectionBundle) {
    $reflectionLog = Join-Path $root 'experiments\ReflectionAssets\Build\unity-reflections-build.log'
    if (!(Select-String -LiteralPath $reflectionLog -SimpleMatch 'Reflection AssetBundle validated:') -or
        !(Select-String -LiteralPath $reflectionLog -SimpleMatch 'Reflection render regressions passed:')) {
        throw 'Reflection bundle exists but has not passed validation.'
    }
    Copy-Item -LiteralPath $reflectionBundle -Destination $artifactOutput -Force
    $installFiles += $reflectionBundle
    $noticeDirectory = Join-Path $artifactOutput 'ThirdParty\UnityPostProcessing'
    New-Item -ItemType Directory -Force -Path $noticeDirectory | Out-Null
    foreach ($notice in @('LICENSE.md', 'SOURCE.md')) {
        Copy-Item -LiteralPath (Join-Path $root ('experiments\ReflectionAssets\Assets\Vendor\' + $notice)) -Destination $noticeDirectory -Force
    }
}
Write-Host "Built performance mod artifacts in $artifactOutput"

if ($ZeepkistPath) {
    Install-ModArtifacts $ZeepkistPath $installFiles
}
