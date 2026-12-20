param(
    [string]$CoreAssembly = (Join-Path $PSScriptRoot '..\src\Zeepkist.Performance.Core\bin\Release\netstandard2.0\Zeepkist.Performance.Core.dll'),
    [switch]$IsolatedWorker
)
$ErrorActionPreference = 'Stop'
if (!$IsolatedWorker) {
    . (Join-Path $PSScriptRoot '..\build-common.ps1')
    Invoke-ModPowerShellWorker $PSCommandPath @{ CoreAssembly = $CoreAssembly; IsolatedWorker = $true }
    return
}
$core = $CoreAssembly
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $core))
$testRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('Zeepkist.Performance.Core.Tests\obj\measurement-check-' + [Guid]::NewGuid().ToString('N'))))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
function WriteCapture([string]$mode, [double]$frameMs, [double]$cameraOffset = 0) {
    $path = Join-Path $testRoot ($mode + '.csv')
    $count = [int](10000 / $frameMs)
    $writer = [IO.StreamWriter]::new($path)
    try {
        $writer.WriteLine([ZeepCentraal.Optikist.GameplayFrameSample]::CsvHeader)
        for ($index = 1; $index -le $count; $index++) {
            $sample = [ZeepCentraal.Optikist.GameplayFrameSample]::new()
            $sample.Frame = $index; $sample.FrameMs = $frameMs
            $sample.Elapsed = $index * $frameMs / 1000; $sample.GameplayTime = $sample.Elapsed
            $sample.CameraX = $sample.Elapsed * 2 + $cameraOffset; $sample.RotationW = 1
            $sample.CpuMs = [double]::NaN; $sample.GpuMs = [double]::NaN
            $sample.MainThreadMs = [double]::NaN; $sample.GcBytes = [double]::NaN; $sample.DrawCalls = [double]::NaN
            $sample.ReflectionLatencyMs = [double]::NaN; $sample.JobPreparationMs = [double]::NaN; $sample.JobWaitMs = [double]::NaN
            if ($index -eq 1) { $sample.WorkingSetBytes = 12345678 }
            if ($mode -eq 'optikist') { $sample.ProbeRequests = 1; $sample.AdaptiveLevel = 2 }
            $sample.WriteCsv($writer)
        }
    } finally { $writer.Dispose() }
    $metadata = @{ SchemaVersion = 4; Mode = $mode; Completed = $true; StableConditions = $true; Frames = $count;
        Scenario = 'LargeTrack'; Scene = 'GameScene'; LevelSha256 = 'a' * 64; ReplaySha256 = 'b' * 64;
        GameSettingsSha256 = 'c' * 64; UnityVersion = 'test'; GameVersion = 'test'; PluginVersion = 'test';
        GraphicsApi = 'test'; Gpu = 'test'; Cpu = 'test'; OtherMods = ''; Width = 1920; Height = 1080;
        RenderWidth = 1920; RenderHeight = 1080; RenderingPath = 'DeferredShading'; PhotoMode = $false;
        QualityLevel = 1; VSync = 0; TargetFps = -1; GhostCount = 4; FixedDeltaTime = 0.02; CameraFov = 70;
        WarmupSeconds = 1; DurationSeconds = 10; OptionsJson = '{}' }
    $metadata | ConvertTo-Json | Set-Content -LiteralPath ([IO.Path]::ChangeExtension($path, '.json')) -Encoding UTF8
    return $path
}
function ExpectFailure([string]$pattern, [scriptblock]$action) {
    $failed = $false
    try { & $action | Out-Null } catch { if ($_.Exception.Message -notlike $pattern) { throw }; $failed = $true }
    if (!$failed) { throw "Expected validation failure: $pattern" }
}
try {
    $baseline = WriteCapture 'vanilla' 20
    $optikist = WriteCapture 'optikist' 10
    $result = & (Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1') -Baseline $baseline -Optikist $optikist -CoreAssembly $core | ConvertFrom-Json
    if ([Math]::Abs($result.MeanFps.GainPercent - 100) -gt 0.00001 -or $null -ne $result.GpuMs.Vanilla -or $null -ne $result.GpuMs.Optikist) {
        throw 'Known FPS ratio or unavailable GPU metric validation failed.'
    }
    if ($result.Resources.Optikist.MaximumAdaptiveLevel -ne 2 -or $result.Resources.Optikist.LastSampledWorkingSetBytes -ne 12345678 -or
        $result.Resources.Optikist.SampledPeakWorkingSetBytes -ne 12345678 -or
        $result.Resources.Optikist.ProbeRequests -ne 1000 -or $null -ne $result.Resources.Vanilla.ProbeRequests) {
        throw 'Unexpected resource metrics.'
    }
    $paired = & (Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1') -BaselineMode optikist -Baseline $optikist -Optikist $optikist -CoreAssembly $core | ConvertFrom-Json
    if ($paired.MeanFps.Baseline -ne 100 -or $paired.MeanFps.GainPercent -ne 0) { throw 'Optikist baseline comparison failed.' }
    $metadataPath = [IO.Path]::ChangeExtension($optikist, '.json')
    $metadata = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json
    foreach ($schemaVersion in @(1, 2, 3)) {
        $metadata.SchemaVersion = $schemaVersion
        $metadata | ConvertTo-Json | Set-Content -LiteralPath $metadataPath -Encoding UTF8
        $legacy = & (Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1') -Baseline $baseline -Optikist $optikist -CoreAssembly $core | ConvertFrom-Json
        if ([Math]::Abs($legacy.MeanFps.GainPercent - 100) -gt 0.00001) { throw 'Legacy capture schema compatibility failed.' }
    }
    $metadata.SchemaVersion = 4
    $metadata.ReplaySha256 = 'd' * 64
    $metadata | ConvertTo-Json | Set-Content -LiteralPath $metadataPath -Encoding UTF8
    ExpectFailure 'Session mismatch: ReplaySha256' { & (Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1') -Baseline $baseline -Optikist $optikist -CoreAssembly $core }
    $optikist = WriteCapture 'optikist' 10 5
    ExpectFailure 'Camera trajectory mismatch:*' { & (Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1') -Baseline $baseline -Optikist $optikist -CoreAssembly $core }
    $metadata = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json; $metadata.Completed = $false
    $metadata | ConvertTo-Json | Set-Content -LiteralPath $metadataPath -Encoding UTF8
    ExpectFailure 'Session incomplete*' { & (Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1') -Baseline $baseline -Optikist $optikist -CoreAssembly $core }
    Write-Host 'Gameplay comparison checks passed: FPS ratio, schemas 1/2/3/4, missing GPU timing, replay mismatch, camera mismatch, incomplete session.'
} finally {
    $resolved = [IO.Path]::GetFullPath($testRoot)
    $expectedRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Zeepkist.Performance.Core.Tests\obj')) + [IO.Path]::DirectorySeparatorChar
    if (!$resolved.StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Measurement test cleanup escaped workspace.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
