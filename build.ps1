param(
    [string]$ZeepkistPath
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$solution = Join-Path $root 'Zeepkist.Performance.Mod.sln'
$plugin = Join-Path $root 'src\Zeepkist.Performance.Mod\Zeepkist.Performance.Mod.csproj'
$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnet = if ($dotnetCommand) {
    $dotnetCommand.Source
} else {
    Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}
if (-not (Test-Path $dotnet)) {
    throw '.NET 8 SDK was not found.'
}

& $dotnet test $solution --configuration Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet build $plugin --configuration Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$artifact = Join-Path $root 'src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.ZeepkistPerformance.dll'
Write-Host "Built $artifact"

if ($ZeepkistPath) {
    $destination = Join-Path $ZeepkistPath 'BepInEx\plugins\ZeepCentraalPerformance'
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -Force $artifact $destination
    Write-Host "Installed to $destination"
}
