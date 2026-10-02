param([string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe')
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'experiments\ReflectionAssets'
$output = Join-Path $project 'Build'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$log = Join-Path $output 'unity-reflections-build.log'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src\Zeepkist.Performance.Mod\PlanarReflectionMath.cs') -Destination (Join-Path $project 'Assets\PlanarReflectionMath.cs') -Force
$process = Start-Process -FilePath $UnityPath -WindowStyle Hidden -ArgumentList @(
    '-batchmode', '-force-d3d11', '-quit', '-projectPath', "`"$project`"",
    '-executeMethod', 'ReflectionAssetBuilder.Build', '-logFile', "`"$log`""
) -PassThru
$process.WaitForExit()
$bundle = Join-Path $output 'ZeepCentraal.Optikist.reflections'
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $bundle) -or
    !(Select-String -LiteralPath $log -SimpleMatch 'Reflection AssetBundle validated:')) {
    throw "Reflection bundle validation failed. Inspect $log"
}
Write-Host "Validated reflection bundle: $bundle"
