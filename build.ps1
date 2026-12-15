param(
    [string]$ZeepkistPath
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
    New-Item -ItemType Directory -Force -Path $artifactOutput | Out-Null
    # Remove obsolete shader bundle and notices from packages built before feature removal.
    foreach ($obsolete in @('ZeepCentraal.Optikist.loading', 'ZeepCentraal.Optikist.reflections', 'ThirdParty\UnityPostProcessing\LICENSE.md', 'ThirdParty\UnityPostProcessing\SOURCE.md')) {
        $obsoletePath = Join-Path $artifactOutput $obsolete
        if (Test-Path -LiteralPath $obsoletePath -PathType Leaf) { Remove-Item -LiteralPath $obsoletePath -Force }
    }
    $obsoleteDirectory = Join-Path $artifactOutput 'ThirdParty\UnityPostProcessing'
    if ((Test-Path -LiteralPath $obsoleteDirectory -PathType Container) -and !(Get-ChildItem -LiteralPath $obsoleteDirectory -Force)) {
        Remove-Item -LiteralPath $obsoleteDirectory
    }
    Copy-Item -LiteralPath $modAssembly -Destination $artifactOutput -Force
    $artifact = Join-Path $artifactOutput 'ZeepCentraal.Optikist.dll'
    $installFiles = @($artifact)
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
