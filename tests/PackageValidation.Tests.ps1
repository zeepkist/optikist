$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path $PSScriptRoot) 'build-common.ps1')
$directory = Join-Path ([IO.Path]::GetTempPath()) ('OptikistPackageTest-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory | Out-Null
try {
    $files = @('ZeepCentraal.Optikist.dll', 'ZeepCentraal.Optikist.loading', 'ZeepCentraal.Optikist.occlusion') |
        ForEach-Object { Join-Path $directory $_ }
    foreach ($file in $files) { [IO.File]::WriteAllText($file, 'fixture') }
    Assert-OptikistPackage $files
    foreach ($file in $files) {
        Move-Item -LiteralPath $file -Destination ($file + '.held')
        $rejected = $false
        try { Assert-OptikistPackage $files } catch { $rejected = $true }
        if (!$rejected) { throw "Accepted missing artifact: $file" }
        Move-Item -LiteralPath ($file + '.held') -Destination $file
    }
    Write-Host 'Package validation: complete package accepted; all three missing-artifact cases rejected.'
} finally {
    Remove-Item -LiteralPath $directory -Recurse -Force
}
