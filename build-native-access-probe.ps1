param([string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2021.3.10f1\Editor\Unity.exe')
$ErrorActionPreference = 'Stop'
if (Get-Process Unity -ErrorAction SilentlyContinue) {
    throw 'Close Unity editors before rebuilding native probe DLLs; loaded native libraries cannot be safely replaced.'
}
$root = $PSScriptRoot
$headers = Join-Path (Split-Path $UnityPath) 'Data\PluginAPI'
if (-not (Test-Path -LiteralPath (Join-Path $headers 'IUnityGraphicsD3D12.h'))) { throw "Unity native headers missing: $headers" }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio C++ Build Tools and Windows SDK are required.' }
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $installation) { throw 'No Visual Studio installation with x64 C++ tools found.' }
$devShell = Join-Path $installation 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll'
Import-Module $devShell
Enter-VsDevShell -VsInstallPath $installation -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64'
$compiler = (Get-Command cl.exe -ErrorAction Stop).Source
$source = Join-Path $root 'experiments\NativeAccessProbe\NativeAccessProbe.cpp'
$output = Join-Path $root 'artifacts\native-access-probe'
$pluginOutput = Join-Path $root 'experiments\UpscalingHarness\Assets\Plugins\x86_64'
New-Item -ItemType Directory -Force $output, $pluginOutput | Out-Null
$manifest = @()
foreach ($backend in @('Optikist.GateA.D3D11', 'Raykist.GateA.D3D12')) {
    $dll = Join-Path $output ($backend + '.dll')
    $object = Join-Path $output ($backend + '.obj')
    $log = Join-Path $output ($backend + '-build-' + [Guid]::NewGuid().ToString('N') + '.log')
    $arguments = @('/nologo', '/LD', '/MT', '/EHsc', '/std:c++17', '/W4', '/O2',
        '/DWIN32_LEAN_AND_MEAN', '/DNOMINMAX', "/I`"$headers`"", "`"$source`"", "/Fo`"$object`"", "/Fe`"$dll`"")
    if ($backend -eq 'Raykist.GateA.D3D12') { $arguments += '/DGATE_D3D12' }
    $arguments += @('/link', '/MACHINE:X64', "/IMPLIB:`"$(Join-Path $output ($backend + '.lib'))`"")
    $process = Start-Process -FilePath $compiler -ArgumentList $arguments -PassThru -NoNewWindow -RedirectStandardOutput $log
    $process.WaitForExit()
    Get-Content -LiteralPath $log
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $dll)) { throw "Native probe build failed: $backend; log=$log" }
    Copy-Item -LiteralPath $dll -Destination $pluginOutput -Force
    $hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
    if ((Get-FileHash -LiteralPath (Join-Path $pluginOutput ($backend + '.dll'))).Hash -ne $hash) { throw 'Native probe copy hash mismatch.' }
    $manifest += [pscustomobject]@{ backend = $backend; sha256 = $hash; abi = 1 }
}
$record = [ordered]@{
    diagnosticOnly = $true
    compiler = $compiler
    sourceSha256 = (Get-FileHash -LiteralPath $source).Hash
    headers = @(Get-ChildItem -LiteralPath $headers -Filter '*.h' | Sort-Object Name | ForEach-Object {
        [pscustomobject]@{ name = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
    })
    binaries = $manifest
}
$record | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $output 'build-manifest.json') -Encoding utf8
Write-Host "Native diagnostic DLLs built and copied into harness only: $pluginOutput"
