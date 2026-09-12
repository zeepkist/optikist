param()
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Use Windows PowerShell and the Windows .NET SDK.' }
$dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
$output = Join-Path $PSScriptRoot ('artifacts\shipped-camera-probe\' + [Guid]::NewGuid().ToString('N'))
$compiled = Join-Path $output 'compiled'
$project = Join-Path $PSScriptRoot 'experiments\ShippedCameraProbe\ShippedCameraProbe.csproj'
$compiler = Start-Process -FilePath $dotnet -ArgumentList @('build', "`"$project`"", '--configuration', 'Release', '--output', "`"$compiled`"") -NoNewWindow -PassThru
# Wait for the compiler, not persistent MSBuild/compiler-server descendants.
$compiler.WaitForExit()
if ($compiler.ExitCode -ne 0) { throw "Camera diagnostic build failed (exit $($compiler.ExitCode))." }
$binary = Join-Path $compiled 'ZeepCentraal.GateA.CameraProbe.dll'
if (-not (Test-Path -LiteralPath $binary)) { throw 'Camera diagnostic DLL missing.' }
$package = Join-Path $output 'GateA.CameraProbe'
New-Item -ItemType Directory -Path $package | Out-Null
$destination = Join-Path $package 'ZeepCentraal.GateA.CameraProbe.dll'
Copy-Item -LiteralPath $binary -Destination $destination
if ((Get-FileHash -LiteralPath $binary).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
    throw 'Camera diagnostic copy hash mismatch.'
}
$sources = @('experiments/ShippedCameraProbe/Plugin.cs', 'experiments/ShippedCameraProbe/PipelineObservation.cs', 'experiments/ShippedCameraProbe/MotionInventory.cs', 'experiments/ShippedCameraProbe/RenderOrderTrace.cs', 'experiments/ShippedCameraProbe/RenderOrderObservation.cs', 'experiments/ShippedCameraProbe/ShippedCameraProbe.csproj',
    'src/Zeepkist.Performance.Mod/UpscalingCameraSelection.cs', 'src/Zeepkist.Performance.Mod/UpscalingGameCameraSelection.cs',
    'experiments/ShippedCameraProbe/MotionTextureProbe.cs', 'experiments/ShippedCameraProbe/MotionCameraObservation.cs',
    'experiments/ShippedCameraProbe/CameraMotionCopy.cs',
    'experiments/ShippedCameraProbe/RotationMotionReference.cs',
    'src/Zeepkist.Performance.Mod/UpscalingCameraCoordinator.cs', 'src/Zeepkist.Performance.Mod/UpscalingPostProcessContract.cs')
[pscustomobject]@{
    binary = 'ZeepCentraal.GateA.CameraProbe.dll'
    sha256 = (Get-FileHash -LiteralPath $destination).Hash
    sources = @($sources | ForEach-Object { [pscustomobject]@{ path = $_; sha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $_)).Hash } })
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $package 'package-manifest.json') -Encoding utf8
Write-Host "Camera diagnostic built, NOT installed: $package"
Write-Host 'Close Zeepkist before installing this folder. Diagnostic.Enabled defaults false; see UPSCALING-STATUS.md.'
