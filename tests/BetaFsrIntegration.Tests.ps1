$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. (Join-Path $root 'build-common.ps1')
$directory = Join-Path ([IO.Path]::GetTempPath()) ('OptikistBetaFsrTest-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory | Out-Null
try {
    $names = @('ZeepCentraal.Optikist.dll', 'ZeepCentraal.Optikist.loading', 'ZeepCentraal.Optikist.occlusion',
        'FidelityFX.FSR.dll', 'ZeepCentraal.Optikist.upscaling', 'ZeepCentraal.Optikist.upscaling.sha256',
        'FSR3Unity-LICENSE.md', 'FSR-THIRD-PARTY-NOTICES.md', 'fsr-dependency-manifest.json')
    $files = @($names | ForEach-Object { Join-Path $directory $_ })
    foreach ($file in $files) { [IO.File]::WriteAllText($file, 'fixture') }
    Assert-OptikistPackage $files -IncludeUpscaling
    foreach ($file in $files) {
        $rejected = $false
        try { Assert-OptikistPackage @($files | Where-Object { $_ -ne $file }) -IncludeUpscaling } catch { $rejected = $true }
        if (!$rejected) { throw "Accepted incomplete FSR package: $file" }
    }
    $rejected = $false
    try { Assert-OptikistPackage @($files + $files[0]) -IncludeUpscaling } catch { $rejected = $true }
    if (!$rejected) { throw 'Accepted duplicate main DLL' }

    & (Join-Path $root 'test-beta-fsr-contract.ps1')
    $references = 'X:\Unity Asset Ripper\v18_1\Zeepkist\AuxiliaryFiles\GameAssemblies'
    foreach ($name in @('Zeepkist.dll', 'HxVolumetricLighting.dll', 'Unity.Postprocessing.Runtime.dll')) {
        Copy-Item -LiteralPath (Join-Path $references $name) -Destination $directory
    }
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $references 'Zeepkist.dll'))
    try {
        $assembly.MainModule.GetType('PlayerManager').Fields[0].Name = 'deliberate_contract_mismatch'
        $assembly.Write((Join-Path $directory 'Zeepkist.dll'))
    } finally { $assembly.Dispose() }
    $rejected = $false
    try { & (Join-Path $root 'test-beta-fsr-contract.ps1') -BetaGameAssembliesPath $directory }
    catch { if ($_.Exception.Message -notlike 'Installed beta game contract differs:*') { throw }; $rejected = $true }
    if (!$rejected) { throw 'Accepted mismatched game metadata' }

    # Exercise timeout only on this fixture's own harmless PowerShell process.
    $child = Start-Process -FilePath (Get-Command pwsh.exe).Source -ArgumentList @('-NoProfile', '-Command', 'Start-Sleep -Seconds 30') -PassThru
    $timedOut = $false
    try { Wait-ModProcess $child 1 } catch { $timedOut = $true }
    if (!$timedOut -or !$child.HasExited) { throw 'Owned process timeout did not clean up' }
    Write-Host 'Beta FSR integration tests passed: metadata mismatch, complete/missing/duplicate payloads, owned-process timeout cleanup.'
} finally {
    Remove-Item -LiteralPath $directory -Recurse -Force
}
