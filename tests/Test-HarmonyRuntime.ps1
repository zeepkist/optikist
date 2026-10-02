param(
    [Parameter(Mandatory = $true)][string]$GameDirectory,
    [string]$ModPath = (Join-Path $PSScriptRoot '..\src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.Optikist.dll')
)
$ErrorActionPreference = 'Stop'
# HarmonyX 2.7 targets Unity Mono/.NET Framework, not the .NET 8 test host.
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File $PSCommandPath -GameDirectory $GameDirectory -ModPath $ModPath
    if ($LASTEXITCODE -ne 0) { throw 'Harmony runtime checks failed.' }
    exit
}
$ProgressPreference = 'SilentlyContinue'
$managed = Join-Path $GameDirectory 'Zeepkist_Data\Managed'
$core = Join-Path $GameDirectory 'BepInEx\core'
$plugins = Join-Path $GameDirectory 'BepInEx\plugins'
$searchPaths = @($managed, $core, (Split-Path $ModPath -Parent))
$resolver = [ResolveEventHandler]{
    param($sender, $eventArgs)
    $name = (New-Object Reflection.AssemblyName($eventArgs.Name)).Name + '.dll'
    foreach ($directory in $searchPaths) {
        $path = Join-Path $directory $name
        if (Test-Path -LiteralPath $path) { return [Reflection.Assembly]::LoadFrom($path) }
    }
    $dependency = Get-ChildItem -LiteralPath $plugins -Filter $name -Recurse -File | Select-Object -First 1
    if ($dependency) { return [Reflection.Assembly]::LoadFrom($dependency.FullName) }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try {
    foreach ($name in @('Mono.Cecil.dll', 'MonoMod.Utils.dll', 'MonoMod.RuntimeDetour.dll', '0Harmony.dll')) {
        [void][Reflection.Assembly]::LoadFrom((Join-Path $core $name))
    }
    $game = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'Zeepkist.dll'))
    $mod = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ModPath))
    # Generate typed accessors against real private fields. No Unity methods or game session execute.
    foreach ($name in @('GhostRuntime', 'LightingRuntime', 'ParticlePoolRuntime', 'ReflectionRuntime', 'HybridReflectionRuntime', 'GameplayMeasurementRuntime')) {
        $type = $mod.GetType('ZeepCentraal.Optikist.' + $name, $true)
        [Runtime.CompilerServices.RuntimeHelpers]::RunClassConstructor($type.TypeHandle)
    }
    $original = $game.GetType('SetupGame').GetMethod('OnLevelDataReceived', [Reflection.BindingFlags]'Instance,Public,NonPublic')
    $reader = [HarmonyLib.PatchProcessor].GetMethods() | Where-Object {
        $_.Name -eq 'GetOriginalInstructions' -and $_.GetParameters().Count -eq 2 -and
        $_.GetParameters()[1].ParameterType -eq [Reflection.Emit.ILGenerator]
    } | Select-Object -First 1
    $code = $reader.Invoke($null, @($original, $null))
    if ($code[4].opcode -ne [Reflection.Emit.OpCodes]::Br -or $code[20].opcode -ne [Reflection.Emit.OpCodes]::Blt) {
        throw 'Harmony normalized branch anchors changed.'
    }
    $transpiler = $mod.GetType('ZeepCentraal.Optikist.ReceivedLevelPatches').GetMethod('Transpiler')
    $rewritten = @($transpiler.Invoke($null, (, $code)))
    if ($rewritten.Count -ne $code.Count - 18 -or $rewritten[0].opcode -ne [Reflection.Emit.OpCodes]::Ldarg_2 -or
        $rewritten[1].operand.Name -ne 'Assemble') { throw 'Packet transpiler replacement failed.' }
    Write-Host "Harmony checks passed: six typed accessor initializers; actual V18 packet loop rewritten ($($code.Count) to $($rewritten.Count) instructions)."
}
finally { [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver) }
