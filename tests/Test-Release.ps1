param([Parameter(Mandatory = $true)][string]$GameDirectory)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$previous = $env:ZEEPKIST_V18_ASSEMBLIES
try {
    $env:ZEEPKIST_V18_ASSEMBLIES = Join-Path $GameDirectory 'Zeepkist_Data\Managed'
    $game = Join-Path $env:ZEEPKIST_V18_ASSEMBLIES 'Zeepkist.dll'
    if (!(Test-Path -LiteralPath $game -PathType Leaf)) { throw "Missing game assembly at $game" }
    & (Join-Path $root 'build.ps1') -RequireGameTests
    $artifact = Join-Path $root 'artifacts\performance-mod\ZeepCentraal.Optikist.dll'
    & (Join-Path $PSScriptRoot 'Test-BuildDeployment.ps1') -Artifact $artifact
    & (Join-Path $PSScriptRoot 'Test-HarmonyRuntime.ps1') -GameDirectory $GameDirectory -ModPath $artifact
    $files = @(Get-ChildItem -Force -LiteralPath (Split-Path $artifact -Parent))
    if ($files.Count -ne 1 -or $files[0].FullName -ne $artifact) {
        throw 'Expected only ZeepCentraal.Optikist.dll in the release directory. Inspect extra files before packaging.'
    }
    Get-FileHash -Algorithm SHA256 -LiteralPath $game, $artifact | Format-List Path, Hash
    Write-Host 'Automated checks passed. Live gameplay and performance still require separate verification.'
} finally {
    $env:ZEEPKIST_V18_ASSEMBLIES = $previous
}
