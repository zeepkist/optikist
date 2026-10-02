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

# Older interactive shells can still lock default bin outputs. Build fresh outputs every run.
$buildRoot = [IO.Path]::GetFullPath((Join-Path $root ('artifacts\build-' + [Guid]::NewGuid().ToString('N'))))
$outputProperty = '-p:BaseOutputPath=' + $buildRoot + '/'
$modAssembly = Join-Path $buildRoot 'Release\net472\ZeepCentraal.Optikist.dll'
$coreAssembly = Join-Path $buildRoot 'Release\netstandard2.0\Zeepkist.Performance.Core.dll'
$previousModAssembly = [Environment]::GetEnvironmentVariable('OPTIKIST_ASSEMBLY', 'Process')
try {
    Invoke-ModDotNet $dotnet @('build', $solution, '--configuration', 'Release', $outputProperty)
    # Compatibility checks must inspect this build, never an older default DLL.
    $env:OPTIKIST_ASSEMBLY = $modAssembly
    Invoke-ModDotNet $dotnet @('test', $solution, '--configuration', 'Release', '--no-build', '--no-restore', $outputProperty)
    & (Join-Path $root 'tests\Test-GameplayMeasurements.ps1') -CoreAssembly $coreAssembly
    & (Join-Path $root 'tests\Test-GameplayAssemblyIsolation.ps1') -CoreAssembly $coreAssembly
    if ($LoadingSourceAssets) {
        & (Join-Path $root 'build-loading-ui.ps1') -SourceAssets $LoadingSourceAssets -UnityPath $UnityPath
    }
    if ($BuildReflectionAssets) {
        $reflectionGame = if ($ReflectionTestGameDirectory) { $ReflectionTestGameDirectory } else { $ZeepkistPath }
        & (Join-Path $root 'build-reflections.ps1') -UnityPath $UnityPath -GameDirectory $reflectionGame
    }

    New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
    Copy-Item -LiteralPath $modAssembly -Destination $artifactOutput -Force
    $artifact = Join-Path $artifactOutput 'ZeepCentraal.Optikist.dll'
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
} finally {
    [Environment]::SetEnvironmentVariable('OPTIKIST_ASSEMBLY', $previousModAssembly, 'Process')
    $expectedRoot = [IO.Path]::GetFullPath((Join-Path $root 'artifacts')) + [IO.Path]::DirectorySeparatorChar
    if (!$buildRoot.StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Build cleanup escaped workspace.'
    }
    if (Test-Path -LiteralPath $buildRoot) {
        Remove-Item -LiteralPath $buildRoot -Recurse -Force
    }
}
