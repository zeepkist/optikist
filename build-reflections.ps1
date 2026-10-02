param(
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe',
    [string]$GameDirectory
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'experiments\ReflectionAssets'
$output = Join-Path $project 'Build'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$log = Join-Path $output 'unity-reflections-build.log'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src\Zeepkist.Performance.Mod\PlanarReflectionMath.cs') -Destination (Join-Path $project 'Assets\PlanarReflectionMath.cs') -Force
$generated = Join-Path $project 'Assets\Generated'
New-Item -ItemType Directory -Force -Path $generated | Out-Null
foreach ($source in @('src/Zeepkist.Performance.Mod/PlanarReflectionRuntime.cs', 'src/Zeepkist.Performance.Mod/AutomaticPlanarDiscovery.cs',
    'src/Zeepkist.Performance.Mod/PlanarReflectionSurface.cs', 'src/Zeepkist.Performance.Core/PlanarMeshGeometry.cs',
    'src/Zeepkist.Performance.Core/ReflectionFallbackReason.cs', 'src/Zeepkist.Performance.Mod/HybridReflectionRuntime.cs',
    'src/Zeepkist.Performance.Mod/NativeSsrOverride.cs', 'src/Zeepkist.Performance.Core/HybridReflectionPolicy.cs',
    'src/Zeepkist.Performance.Core/PlanarReflectionPolicy.cs')) {
    # Unity 2021 supports C# 9. Only convert file-scoped namespace syntax; runtime logic stays identical.
    $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $source)).Replace('namespace ZeepCentraal.Optikist;', "namespace ZeepCentraal.Optikist {") + "`n}"
    [IO.File]::WriteAllText((Join-Path $generated ([IO.Path]::GetFileName($source))), "#nullable enable`n" + $text)
}
if (!$GameDirectory) { throw 'Supply -GameDirectory for reflection activation tests against real Unity.Postprocessing.Runtime.dll.' }
$plugins = Join-Path $generated 'Plugins'
New-Item -ItemType Directory -Force -Path $plugins | Out-Null
Copy-Item -LiteralPath (Join-Path $GameDirectory 'Zeepkist_Data\Managed\Unity.Postprocessing.Runtime.dll') -Destination $plugins -Force
foreach ($dependency in @('harmonyx/2.7.0/lib/net45/0Harmony.dll', 'monomod.utils/21.12.13.1/lib/net452/MonoMod.Utils.dll',
    'monomod.runtimedetour/21.12.13.1/lib/net452/MonoMod.RuntimeDetour.dll', 'mono.cecil/0.11.4/lib/net40/Mono.Cecil.dll')) {
    Copy-Item -LiteralPath (Join-Path $env:USERPROFILE ('.nuget/packages/' + $dependency)) -Destination $plugins -Force
}
$process = Start-Process -FilePath $UnityPath -WindowStyle Hidden -ArgumentList @(
    '-batchmode', '-force-d3d11', '-projectPath', "`"$project`"",
    '-executeMethod', 'ReflectionAssetBuilder.Build', '-logFile', "`"$log`""
) -PassThru
if (!$process.WaitForExit(600000)) { $process.Kill(); throw "Reflection validation timed out. Inspect $log" }
$bundle = Join-Path $output 'ZeepCentraal.Optikist.reflections'
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $bundle) -or
    !(Select-String -LiteralPath $log -SimpleMatch 'Reflection AssetBundle validated:') -or
    !(Select-String -LiteralPath $log -SimpleMatch 'Reflection render regressions passed:')) {
    throw "Reflection bundle validation failed. Inspect $log"
}
Write-Host "Validated reflection bundle: $bundle"
