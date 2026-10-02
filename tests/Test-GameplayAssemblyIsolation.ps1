param([string]$CoreAssembly = (Join-Path $PSScriptRoot '..\src\Zeepkist.Performance.Core\bin\Release\netstandard2.0\Zeepkist.Performance.Core.dll'))
$ErrorActionPreference = 'Stop'
$trial = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ("Zeepkist.Performance.Core.Tests\obj\assembly isolation-'" + [Guid]::NewGuid().ToString('N'))))
$coreCopy = Join-Path $trial "Core ' copy.dll"
$scenario = 'Caf' + [char]0x00e9
$callerAssemblies = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq 'Zeepkist.Performance.Core' }).Count
New-Item -ItemType Directory -Path $trial -Force | Out-Null
function AssertUnlocked {
    $handle = [IO.File]::Open($coreCopy, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    $handle.Dispose()
}
function WriteCapture([string]$mode, [int]$frameMs, [string]$cameraX) {
    $path = Join-Path $trial ($mode + " capture '.csv")
    $rows = @('gameplay_s,elapsed_s,frame_ms,camera_x,camera_y,camera_z,camera_rotation_x,camera_rotation_y,camera_rotation_z,camera_rotation_w')
    for ($index = 0; $index -le 100; $index++) {
        $time = ($index / 100.0).ToString([Globalization.CultureInfo]::InvariantCulture)
        $rows += "$time,$time,$frameMs,$cameraX,0,0,0,0,0,1"
    }
    $rows | Set-Content -LiteralPath $path -Encoding UTF8
    @{ Mode = $mode; SchemaVersion = 2; Completed = $true; StableConditions = $true; Frames = 101;
        ReplaySha256 = 'a' * 64; LevelSha256 = 'b' * 64; DurationSeconds = 1; OptionsJson = '{}'; Scenario = $scenario } |
        ConvertTo-Json | Set-Content -LiteralPath ([IO.Path]::ChangeExtension($path, '.json')) -Encoding UTF8
    return $path
}
try {
    Copy-Item -LiteralPath $CoreAssembly -Destination $coreCopy
    $baseline = WriteCapture 'vanilla' 20 '0'
    $optikist = WriteCapture 'optikist' 10 '0.25'
    $comparison = Join-Path $PSScriptRoot 'Compare-GameplayMeasurements.ps1'
    $parameters = @{ Baseline = $baseline; Optikist = $optikist; CoreAssembly = $coreCopy;
        PositionToleranceMetres = 0.5; AngleToleranceDegrees = 0.5 }
    for ($iteration = 0; $iteration -lt 2; $iteration++) {
        $result = & $comparison @parameters | ConvertFrom-Json
        if ($result.MeanFps.GainPercent -ne 100 -or $result.CameraMaximumDifferenceMetres -ne 0.25 -or $result.Scenario -cne $scenario) {
            throw 'Worker did not preserve JSON output, paths or numeric parameters.'
        }
        AssertUnlocked
        & (Join-Path $PSScriptRoot 'Test-GameplayMeasurements.ps1') -CoreAssembly $coreCopy | Out-Null
        AssertUnlocked
    }
    Push-Location -LiteralPath $trial
    try {
        $result = & $comparison -Baseline (Split-Path $baseline -Leaf) -Optikist (Split-Path $optikist -Leaf) `
            -CoreAssembly (Split-Path $coreCopy -Leaf) -PositionToleranceMetres 0.5 | ConvertFrom-Json
        if ($result.MeanFps.GainPercent -ne 100) { throw 'Worker did not preserve caller working directory.' }
    } finally { Pop-Location }
    AssertUnlocked
    $parameters.PositionToleranceMetres = 0.125
    $rejected = $false
    try { & $comparison @parameters | Out-Null } catch {
        if ($_.Exception.Message -notlike 'Camera trajectory mismatch:*') { throw }
        $rejected = $true
    }
    if (!$rejected) { throw 'Worker did not preserve failure or non-default trajectory tolerance.' }
    AssertUnlocked
    $parameters.PositionToleranceMetres = 0.5
    # Reusing one DLL path must load its new contents, rather than a cached old assembly.
    [IO.File]::WriteAllText($coreCopy, 'invalid assembly')
    $rejected = $false
    try { & $comparison @parameters | Out-Null } catch { $rejected = $true }
    if (!$rejected) { throw 'Worker reused a stale assembly after DLL replacement.' }
    AssertUnlocked
    $afterAssemblies = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq 'Zeepkist.Performance.Core' }).Count
    if ($afterAssemblies -ne $callerAssemblies) { throw 'Gameplay checks loaded Core into caller PowerShell.' }
    Write-Host 'Assembly isolation checks passed: repeated checks, unlocked DLLs, fresh DLL contents, JSON, quoted paths, numeric parameters and failure propagation.'
} finally {
    $expectedRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Zeepkist.Performance.Core.Tests\obj')) + [IO.Path]::DirectorySeparatorChar
    if (!$trial.StartsWith($expectedRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Assembly isolation cleanup escaped workspace.' }
    if (Test-Path -LiteralPath $trial) { Remove-Item -LiteralPath $trial -Recurse -Force }
}
