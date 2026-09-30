function Wait-ModProcess {
    param($Process, [int]$TimeoutSeconds = 900)
    $null = $Process.Handle
    try {
        if (!$Process.WaitForExit($TimeoutSeconds * 1000)) { throw "Owned build/test process timed out after $TimeoutSeconds seconds (PID $($Process.Id))." }
    } finally {
        if (!$Process.HasExited) { $Process.Kill(); $null = $Process.WaitForExit(5000) }
    }
}

function Invoke-ModDotNet {
    param([string]$Executable, [string[]]$Arguments)
    $quoted = $Arguments | ForEach-Object { '"' + $_ + '"' }
    $process = Start-Process -FilePath $Executable -ArgumentList $quoted -NoNewWindow -PassThru
    # Compiler servers can outlive the build; only wait for dotnet itself.
    $null = $process.Handle
    Wait-ModProcess $process
    if ($process.ExitCode -ne 0) { throw "dotnet exited with code $($process.ExitCode)." }
}

function Assert-OptikistPackage {
    param([string[]]$Files, [switch]$IncludeUpscaling)
    $required = @('ZeepCentraal.Optikist.dll', 'ZeepCentraal.Optikist.loading', 'ZeepCentraal.Optikist.occlusion')
    if ($IncludeUpscaling) { $required += @('FidelityFX.FSR.dll', 'ZeepCentraal.Optikist.upscaling', 'ZeepCentraal.Optikist.upscaling.sha256', 'FSR3Unity-LICENSE.md', 'FSR-THIRD-PARTY-NOTICES.md', 'fsr-dependency-manifest.json') }
    foreach ($name in $required) {
        $matches = @($Files | Where-Object { (Split-Path $_ -Leaf) -ceq $name })
        if ($matches.Count -ne 1 -or !(Test-Path -LiteralPath $matches[0] -PathType Leaf)) {
            throw "Required package artifact missing or duplicated: $name"
        }
        if ((Get-Item -LiteralPath $matches[0]).Length -eq 0) { throw "Empty package artifact: $name" }
    }
}

function Install-ModArtifacts {
    param([string]$GamePath, [string[]]$Files)
    if (Get-Process Zeepkist -ErrorAction SilentlyContinue) {
        throw 'Close Zeepkist before installing DLL/AssetBundle pairs.'
    }
    $destination = Join-Path $GamePath 'BepInEx\plugins'
    if (-not (Test-Path -LiteralPath $destination -PathType Container)) {
        throw "BepInEx plugin directory does not exist: $destination"
    }
    foreach ($file in $Files) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Artifact missing: $file" }
        $name = Split-Path $file -Leaf
        $duplicates = Get-ChildItem -LiteralPath $destination -Recurse -File -Filter $name |
            Where-Object { $_.DirectoryName -ne $destination }
        if ($duplicates) { throw "Duplicate $name found: $($duplicates.FullName -join ', '). Move old copies out of plugins first." }
    }
    $backup = Join-Path $GamePath ("BepInEx\backups\performance-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $backup | Out-Null
    foreach ($file in $Files) {
        $target = Join-Path $destination (Split-Path $file -Leaf)
        if (Test-Path -LiteralPath $target) { Copy-Item -LiteralPath $target -Destination $backup }
    }
    try {
        foreach ($file in $Files) {
            $target = Join-Path $destination (Split-Path $file -Leaf)
            Copy-Item -LiteralPath $file -Destination $target -Force
            if ((Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
                throw "Installed file hash mismatch: $target"
            }
        }
    } catch {
        foreach ($file in $Files) {
            $name = Split-Path $file -Leaf
            $previous = Join-Path $backup $name
            $target = Join-Path $destination $name
            if (Test-Path -LiteralPath $previous) {
                Copy-Item -LiteralPath $previous -Destination $target -Force
            } elseif (Test-Path -LiteralPath $target) {
                Remove-Item -LiteralPath $target
            }
        }
        throw
    }
    Write-Host "Installed and hash-verified in $destination. Previous files: $backup"
}
