param(
    [Parameter(Mandatory = $true)][string]$SourceAssets,
    [switch]$Preview,
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'build-common.ps1')
$project = Join-Path $PSScriptRoot 'experiments\LoadingAssets'
$output = Join-Path $project 'Build'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$log = Join-Path $output 'unity-loading-build.log'
$graphics = if ($Preview) { '-force-d3d11' } else { '-nographics' }
# Resolve TMP first on a fresh project, then import its essential resources before executeMethod.
# AssetDatabase.ImportPackage queues import work which -quit can otherwise discard.
$essential = Join-Path $project 'Library\PackageCache\com.unity.textmeshpro@3.0.6\Package Resources\TMP Essential Resources.unitypackage'
if (!(Test-Path -LiteralPath $essential)) {
    $resolve = Start-Process -FilePath $UnityPath -ArgumentList @('-batchmode', '-nographics', '-quit',
        '-projectPath', "`"$project`"", '-logFile', "`"$(Join-Path $output 'unity-resolve.log')`"") -PassThru
    $null = $resolve.Handle
    Wait-ModProcess $resolve
    if ($resolve.ExitCode -ne 0 -or !(Test-Path -LiteralPath $essential)) { throw 'TMP package resolution failed.' }
}
if (!(Test-Path (Join-Path $project 'Assets\TextMesh Pro\Resources\TMP Settings.asset'))) {
$extracted = Join-Path $output ('tmp-essentials-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $extracted | Out-Null
$extractProcess = Start-Process -FilePath "$env:SystemRoot\System32\tar.exe" -ArgumentList @(
    '-xf', "`"$essential`"", '-C', "`"$extracted`"") -NoNewWindow -PassThru
$null = $extractProcess.Handle
Wait-ModProcess $extractProcess 120
if ($extractProcess.ExitCode -ne 0) { throw "TMP essential resources extraction failed: $($extractProcess.ExitCode)." }
foreach ($entry in Get-ChildItem -LiteralPath $extracted -Directory) {
    $pathname = Join-Path $entry.FullName 'pathname'
    $asset = Join-Path $entry.FullName 'asset'
    if (!(Test-Path $pathname) -or !(Test-Path $asset)) { continue }
    $relative = [IO.File]::ReadAllText($pathname).Trim()
    if (!$relative.StartsWith('Assets/TextMesh Pro/') -or $relative.Contains('..')) { continue }
    $destination = Join-Path $project $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item -LiteralPath $asset -Destination $destination -Force
    $meta = Join-Path $entry.FullName 'asset.meta'
    if (Test-Path $meta) { Copy-Item -LiteralPath $meta -Destination ($destination + '.meta') -Force }
}
# Only this invocation's generated extraction directory is removed; imported resources remain.
Remove-Item -LiteralPath $extracted -Recurse -Force
}
$process = Start-Process -FilePath $UnityPath -ArgumentList @(
    '-batchmode', $graphics, '-quit', '-projectPath', "`"$project`"",
    '-executeMethod', 'LoadingAssetBuilder.Build', '-loadingSource', "`"$SourceAssets`"",
    '-loadingOutput', "`"$output`"", '-logFile', "`"$log`""
) -PassThru
$null = $process.Handle
Wait-ModProcess $process
if ($process.ExitCode -ne 0 -or !(Select-String -Path $log -SimpleMatch 'Loading AssetBundle validated:')) {
    Get-Content $log -Tail 100
    throw 'Loading UI bundle validation failed.'
}
Write-Host "Local UI bundle built in $output. Verify asset redistribution permission before publishing."
