param([string]$Artifact)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\build-common.ps1')
# All filesystem targets are disposable; do not couple tests to a real game session.
function Get-Process { param([string]$Name, $ErrorAction) }
$trial = Join-Path ([IO.Path]::GetTempPath()) ('zeepkist-deploy-test-' + [Guid]::NewGuid().ToString('N'))
$plugins = Join-Path $trial 'BepInEx\plugins'
$source = Join-Path $trial 'source'
New-Item -ItemType Directory -Path $plugins, $source | Out-Null
if ($Artifact) {
    Install-ModArtifacts $trial @($Artifact)
    $installed = Join-Path $plugins (Split-Path $Artifact -Leaf)
    if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $Artifact).Hash) {
        throw 'The test installation differs from the release DLL.'
    }
}
$dll = Join-Path $source 'test.dll'
$bundle = Join-Path $source 'test.bundle'
[IO.File]::WriteAllText($dll, 'new-dll')
[IO.File]::WriteAllText($bundle, 'new-bundle')
[IO.File]::WriteAllText((Join-Path $plugins 'test.dll'), 'old-dll')
[IO.File]::WriteAllText((Join-Path $plugins 'test.bundle'), 'old-bundle')
Install-ModArtifacts $trial @($dll, $bundle)
if ([IO.File]::ReadAllText((Join-Path $plugins 'test.dll')) -ne 'new-dll') { throw 'DLL install failed.' }
if ([IO.File]::ReadAllText((Join-Path $plugins 'test.bundle')) -ne 'new-bundle') { throw 'Bundle install failed.' }
$backup = Get-ChildItem (Join-Path $trial 'BepInEx\backups') -Directory |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'test.dll') -PathType Leaf }
if (@($backup).Count -ne 1) { throw 'Expected exactly one backup of test.dll.' }
if ([IO.File]::ReadAllText((Join-Path $backup.FullName 'test.dll')) -ne 'old-dll') { throw 'DLL backup failed.' }
if ([IO.File]::ReadAllText((Join-Path $backup.FullName 'test.bundle')) -ne 'old-bundle') { throw 'Bundle backup failed.' }
$blocked = $false
try { Install-ModArtifacts $trial @($dll, (Join-Path $source 'missing.bundle')) } catch { $blocked = $_ -like '*Artifact missing*' }
if (-not $blocked) { throw 'Missing input was not rejected.' }
[IO.File]::WriteAllText($dll, 'next-dll')
[IO.File]::WriteAllText($bundle, 'next-bundle')
$script:injectedFailure = $false
function Copy-Item {
    param([string]$LiteralPath, [string]$Destination, [switch]$Force)
    if (-not $script:injectedFailure -and $LiteralPath -eq $bundle -and $Destination -eq (Join-Path $plugins 'test.bundle')) {
        $script:injectedFailure = $true
        throw 'Injected bundle copy failure.'
    }
    Microsoft.PowerShell.Management\Copy-Item -LiteralPath $LiteralPath -Destination $Destination -Force:$Force
}
$blocked = $false
try { Install-ModArtifacts $trial @($dll, $bundle) } catch { $blocked = $_ -like '*Injected bundle copy failure*' }
finally { Remove-Item Function:\Copy-Item }
if (-not $blocked) { throw 'Copy failure was not propagated.' }
if ([IO.File]::ReadAllText((Join-Path $plugins 'test.dll')) -ne 'new-dll') { throw 'DLL rollback failed.' }
if ([IO.File]::ReadAllText((Join-Path $plugins 'test.bundle')) -ne 'new-bundle') { throw 'Bundle rollback failed.' }
$duplicate = Join-Path $plugins 'legacy'
New-Item -ItemType Directory -Path $duplicate | Out-Null
Copy-Item $dll $duplicate
$blocked = $false
try { Install-ModArtifacts $trial @($dll, $bundle) } catch { $blocked = $_ -like '*Duplicate*' }
if (-not $blocked) { throw 'Duplicate deployment was not rejected.' }
function Get-Process { param([string]$Name, $ErrorAction) [pscustomobject]@{ ProcessName = 'Zeepkist' } }
$blocked = $false
try { Install-ModArtifacts $trial @($dll, $bundle) } catch { $blocked = $_ -like '*Close Zeepkist*' }
if (-not $blocked) { throw 'Running-game guard failed.' }
Write-Host "Deployment tests passed. Disposable test evidence: $trial"
