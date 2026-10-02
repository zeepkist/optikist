function Invoke-ModDotNet {
    param([string]$Executable, [string[]]$Arguments)
    $quoted = $Arguments | ForEach-Object { '"' + $_ + '"' }
    $process = Start-Process -FilePath $Executable -ArgumentList $quoted -NoNewWindow -PassThru
    # Compiler servers can outlive the build; only wait for dotnet itself.
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "dotnet exited with code $($process.ExitCode)." }
}

function Invoke-ModPowerShellWorker {
    param([string]$ScriptPath, [hashtable]$Parameters)
    # Assembly.LoadFrom cannot unload from a caller's interactive PowerShell session.
    # Serialize parameters instead of embedding user paths or numbers in executable code.
    $invocationPath = Join-Path ([IO.Path]::GetTempPath()) ('optikist-worker-' + [Guid]::NewGuid().ToString('N') + '.clixml')
    $process = $null
    try {
        @{ ScriptPath = [IO.Path]::GetFullPath($ScriptPath); Parameters = $Parameters } |
            Export-Clixml -LiteralPath $invocationPath -Encoding UTF8
        $literalPath = $invocationPath.Replace("'", "''")
        $command = @"
`$ErrorActionPreference = 'Stop'
`$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new(`$false)
try {
    `$invocation = Import-Clixml -LiteralPath '$literalPath'
    `$parameters = `$invocation.Parameters
    & `$invocation.ScriptPath @parameters
} catch {
    [Console]::Error.WriteLine(`$_.Exception.Message)
    exit 1
}
"@
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
        $engineName = if ($PSVersionTable.PSEdition -eq 'Core') { 'pwsh.exe' } else { 'powershell.exe' }
        $start = New-Object Diagnostics.ProcessStartInfo
        $start.FileName = Join-Path $PSHOME $engineName
        $start.WorkingDirectory = $PWD.ProviderPath
        $start.Arguments = '-NoLogo -NoProfile -NonInteractive -InputFormat Text -OutputFormat Text -ExecutionPolicy Bypass -EncodedCommand ' + $encoded
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
        $start.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
        $process = [Diagnostics.Process]::Start($start)
        # Drain both pipes concurrently, including failed checks with large diagnostics.
        $output = $process.StandardOutput.ReadToEndAsync()
        $diagnostic = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stdout = $output.GetAwaiter().GetResult()
        $stderr = $diagnostic.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            if (![string]::IsNullOrWhiteSpace($stderr)) { throw $stderr.Trim() }
            throw "PowerShell worker exited with code $($process.ExitCode)."
        }
        if (![string]::IsNullOrWhiteSpace($stdout)) { $stdout.TrimEnd() }
    } finally {
        if ($null -ne $process) { $process.Dispose() }
        if (Test-Path -LiteralPath $invocationPath) { Remove-Item -LiteralPath $invocationPath -Force }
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
