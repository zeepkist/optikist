param(
    [Parameter(Mandatory = $true)][string]$Baseline,
    [Parameter(Mandatory = $true)][string]$Optikist,
    [double]$PositionToleranceMetres = 1,
    [double]$AngleToleranceDegrees = 2,
    [string]$CoreAssembly = (Join-Path $PSScriptRoot '..\src\Zeepkist.Performance.Core\bin\Release\netstandard2.0\Zeepkist.Performance.Core.dll'),
    [ValidateSet('vanilla','optikist')][string]$BaselineMode = 'vanilla',
    [switch]$IsolatedWorker
)
$ErrorActionPreference = 'Stop'
if (!$IsolatedWorker) {
    . (Join-Path $PSScriptRoot '..\build-common.ps1')
    Invoke-ModPowerShellWorker $PSCommandPath @{
        BaselineMode = $BaselineMode; Baseline = $Baseline; Optikist = $Optikist; CoreAssembly = $CoreAssembly;
        PositionToleranceMetres = $PositionToleranceMetres; AngleToleranceDegrees = $AngleToleranceDegrees;
        IsolatedWorker = $true
    }
    return
}
if ($PositionToleranceMetres -lt 0 -or $AngleToleranceDegrees -lt 0 -or
    [double]::IsNaN($PositionToleranceMetres) -or [double]::IsInfinity($PositionToleranceMetres) -or
    [double]::IsNaN($AngleToleranceDegrees) -or [double]::IsInfinity($AngleToleranceDegrees)) { throw 'Trajectory tolerances must be finite and non-negative.' }
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CoreAssembly))
$baselineMetadata = Get-Content -LiteralPath ([IO.Path]::ChangeExtension($Baseline, '.json')) -Raw | ConvertFrom-Json
$optikistMetadata = Get-Content -LiteralPath ([IO.Path]::ChangeExtension($Optikist, '.json')) -Raw | ConvertFrom-Json
if ($baselineMetadata.Mode -ne $BaselineMode -or $optikistMetadata.Mode -ne 'optikist') { throw "Expected $BaselineMode baseline and active Optikist capture." }
foreach ($session in @($baselineMetadata, $optikistMetadata)) {
    if ($session.SchemaVersion -notin @(1, 2, 3, 4) -or !$session.Completed -or !$session.StableConditions) { throw 'Session incomplete, unstable, or unsupported schema.' }
    if ($session.ReplaySha256.Length -ne 64 -or $session.LevelSha256.Length -ne 64) { throw 'Replay and level content fingerprints required.' }
}
foreach ($field in @('Scenario','Scene','LevelSha256','ReplaySha256','GameSettingsSha256','UnityVersion','GameVersion',
    'PluginVersion','GraphicsApi','Gpu','Cpu','OtherMods','Width','Height','RenderWidth','RenderHeight','RenderingPath','PhotoMode',
    'QualityLevel','VSync','TargetFps','GhostCount','FixedDeltaTime','CameraFov','WarmupSeconds','DurationSeconds')) {
    if ($field -eq 'PluginVersion' -and $BaselineMode -eq 'optikist') { continue }
    if ($baselineMetadata.$field -cne $optikistMetadata.$field) { throw "Session mismatch: $field" }
}
$baselineRows = @(Import-Csv -LiteralPath $Baseline)
$optikistRows = @(Import-Csv -LiteralPath $Optikist)
if ($baselineRows.Count -ne $baselineMetadata.Frames -or $optikistRows.Count -ne $optikistMetadata.Frames -or
    $baselineRows.Count -lt 100 -or $optikistRows.Count -lt 100) { throw 'Insufficient or truncated frame samples.' }
function Number([string]$text) { [double]::Parse($text, [Globalization.CultureInfo]::InvariantCulture) }
function Values($rows, [string]$field) {
    $result = [Collections.Generic.List[double]]::new()
    foreach ($row in $rows) {
        if (![string]::IsNullOrEmpty($row.$field)) { $result.Add((Number $row.$field)) }
    }
    return ,$result
}
function Statistics($rows, [string]$field, [bool]$allowZero = $false) {
    $values = Values $rows $field
    $statistics = [ZeepCentraal.Optikist.GameplayStatistics]::Analyze($values, $allowZero)
    if ($statistics.Samples -eq 0) { return $null }
    [pscustomobject]@{ Samples = $statistics.Samples; MeanMs = $statistics.MeanMs; P99Ms = $statistics.P99Ms }
}
function CameraAt($rows, [double]$time, [string]$clock) {
    $low = 0; $high = $rows.Count - 1
    while ($high - $low -gt 1) {
        $middle = [int][Math]::Floor(($low + $high) / 2)
        if ((Number $rows[$middle].$clock) -le $time) { $low = $middle } else { $high = $middle }
    }
    $start = Number $rows[$low].$clock; $end = Number $rows[$high].$clock
    $weight = if ($end -gt $start) { [Math]::Min(1, [Math]::Max(0, ($time - $start) / ($end - $start))) } else { 0 }
    $result = [double[]]::new(7)
    $fields = @('camera_x','camera_y','camera_z','camera_rotation_x','camera_rotation_y','camera_rotation_z','camera_rotation_w')
    $dot = 0
    for ($index = 3; $index -lt 7; $index++) { $dot += (Number $rows[$low].($fields[$index])) * (Number $rows[$high].($fields[$index])) }
    for ($index = 0; $index -lt 7; $index++) {
        $first = Number $rows[$low].($fields[$index]); $second = Number $rows[$high].($fields[$index])
        if ($index -ge 3 -and $dot -lt 0) { $second = -$second }
        $result[$index] = $first + ($second - $first) * $weight
    }
    return ,$result
}
$clock = 'gameplay_s'
foreach ($rows in @($baselineRows, $optikistRows)) {
    $previous = [double]::NegativeInfinity
    foreach ($row in $rows) {
        if ([string]::IsNullOrEmpty($row.$clock)) { throw 'Gameplay clock unavailable.' }
        $current = Number $row.$clock
        if (![ZeepCentraal.Optikist.GameplayStatistics]::Finite($current)) { throw 'Gameplay clock contains non-finite values.' }
        if ($current -lt $previous) { throw 'Gameplay clock reset during capture.' }
        $previous = $current
    }
}
# Paused interior captures use elapsed time, while replay captures align on gameplay clock.
if ((Number $baselineRows[-1].gameplay_s) - (Number $baselineRows[0].gameplay_s) -lt 0.01 -and
    (Number $optikistRows[-1].gameplay_s) - (Number $optikistRows[0].gameplay_s) -lt 0.01) { $clock = 'elapsed_s' }
$start = [Math]::Max((Number $baselineRows[0].$clock), (Number $optikistRows[0].$clock))
$end = [Math]::Min((Number $baselineRows[-1].$clock), (Number $optikistRows[-1].$clock))
if ($end - $start -lt $baselineMetadata.DurationSeconds * 0.95) { throw 'Replay segments overlap less than 95 percent.' }
$maxPosition = 0.0; $maxAngle = 0.0
for ($time = $start; $time -le $end; $time += 0.25) {
    $first = CameraAt $baselineRows $time $clock; $second = CameraAt $optikistRows $time $clock
    foreach ($value in @($first) + @($second)) {
        if (![ZeepCentraal.Optikist.GameplayStatistics]::Finite($value)) { throw 'Camera trajectory contains non-finite values.' }
    }
    $distance = 0; $dot = 0; $length1 = 0; $length2 = 0
    for ($index = 0; $index -lt 3; $index++) { $distance += [Math]::Pow($first[$index] - $second[$index], 2) }
    for ($index = 3; $index -lt 7; $index++) {
        $dot += $first[$index] * $second[$index]; $length1 += $first[$index] * $first[$index]; $length2 += $second[$index] * $second[$index]
    }
    if ($length1 -le 0 -or $length2 -le 0) { throw 'Camera rotation unavailable.' }
    $angle = 2 * [Math]::Acos([Math]::Min(1, [Math]::Abs($dot) / [Math]::Sqrt($length1 * $length2))) * 180 / [Math]::PI
    $maxPosition = [Math]::Max($maxPosition, [Math]::Sqrt($distance)); $maxAngle = [Math]::Max($maxAngle, $angle)
}
if ($maxPosition -gt $PositionToleranceMetres -or $maxAngle -gt $AngleToleranceDegrees) { throw "Camera trajectory mismatch: $maxPosition metres; $maxAngle degrees." }
$baselineFrame = [ZeepCentraal.Optikist.GameplayStatistics]::Analyze((Values $baselineRows 'frame_ms'))
$optikistFrame = [ZeepCentraal.Optikist.GameplayStatistics]::Analyze((Values $optikistRows 'frame_ms'))
if ($baselineFrame.Samples -ne $baselineRows.Count -or $optikistFrame.Samples -ne $optikistRows.Count) { throw 'Frame times must be finite and positive.' }
$baselineGc = Values $baselineRows 'gc_bytes'; $optikistGc = Values $optikistRows 'gc_bytes'
$baselineDraw = Values $baselineRows 'draw_calls'; $optikistDraw = Values $optikistRows 'draw_calls'
function ResourcesForRun($rows) {
    $ram = Values $rows 'working_set_bytes'
    $gfx = Values $rows 'gfx_used_bytes'
    $captures = Values $rows 'probe_requests'
    $pending = Values $rows 'probe_pending'
    $levels = Values $rows 'adaptive_level'
    return @{
        LastSampledWorkingSetBytes = if ($ram.Count) { $ram[-1] } else { $null }
        MaximumAdaptiveLevel = ($levels | Measure-Object -Maximum).Maximum
        SampledPeakWorkingSetBytes = ($ram | Measure-Object -Maximum).Maximum
        PeakUnityGraphicsBytes = ($gfx | Measure-Object -Maximum).Maximum
        ProbeRequests = if ($captures.Count) { ($captures | Measure-Object -Sum).Sum } else { $null }
        PeakPending = ($pending | Measure-Object -Maximum).Maximum
    }
}
$baselineLabel = if ($BaselineMode -eq 'optikist') { 'Baseline' } else { 'Vanilla' }
$options = $optikistMetadata.OptionsJson | ConvertFrom-Json
[pscustomobject]@{
    BaselineMode = $BaselineMode
    Scenario = $baselineMetadata.Scenario
    Resources = @{ $baselineLabel = ResourcesForRun $baselineRows; Optikist = ResourcesForRun $optikistRows }
    MeanFps = @{ $baselineLabel = $baselineFrame.MeanFps; Optikist = $optikistFrame.MeanFps; GainPercent = 100 * ($optikistFrame.MeanFps / $baselineFrame.MeanFps - 1) }
    OnePercentLowFps = @{ $baselineLabel = $baselineFrame.OnePercentLowFps; Optikist = $optikistFrame.OnePercentLowFps }
    FrameMs = @{ $baselineLabel = (Statistics $baselineRows 'frame_ms'); Optikist = (Statistics $optikistRows 'frame_ms') }
    CpuMs = @{ $baselineLabel = (Statistics $baselineRows 'cpu_ms'); Optikist = (Statistics $optikistRows 'cpu_ms') }
    GpuMs = @{ $baselineLabel = (Statistics $baselineRows 'gpu_ms'); Optikist = (Statistics $optikistRows 'gpu_ms') }
    MainThreadMs = @{ $baselineLabel = (Statistics $baselineRows 'main_thread_ms'); Optikist = (Statistics $optikistRows 'main_thread_ms') }
    MeanGcBytesPerFrame = @{ $baselineLabel = if ($baselineGc.Count) { ($baselineGc | Measure-Object -Average).Average } else { $null }; Optikist = if ($optikistGc.Count) { ($optikistGc | Measure-Object -Average).Average } else { $null } }
    MeanDrawCalls = @{ $baselineLabel = if ($baselineDraw.Count) { ($baselineDraw | Measure-Object -Average).Average } else { $null }; Optikist = if ($optikistDraw.Count) { ($optikistDraw | Measure-Object -Average).Average } else { $null } }
    ReflectionLatencyMs = @{ $baselineLabel = (Statistics $baselineRows 'reflection_latency_ms'); Optikist = (Statistics $optikistRows 'reflection_latency_ms') }
    LastJobBatchPreparationMs = (Statistics $optikistRows 'job_prepare_ms' $true)
    LastJobBatchWaitMs = (Statistics $optikistRows 'job_wait_ms' $true)
    CameraMaximumDifferenceMetres = $maxPosition; CameraMaximumDifferenceDegrees = $maxAngle
    VisualOptions = @{ CameraReflections = $options.EnableCameraOriginRacerReflections; LowLatency = $options.EnableLowLatencyReflections }
    Notes = '1% low = 1000 / mean slowest ceil(N*0.01) frame times. Missing metrics remain null. Supplied replay identity and sampled camera trajectory checked; playback and lighting are not independently verified.'
} | ConvertTo-Json -Depth 6
