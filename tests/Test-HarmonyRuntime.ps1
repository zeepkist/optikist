param(
    [Parameter(Mandatory = $true)][string]$GameDirectory,
    [string]$ModPath = (Join-Path $PSScriptRoot '..\src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.Optikist.dll'),
    [switch]$IsolatedWorker
)
$ErrorActionPreference = 'Stop'
# HarmonyX 2.7 targets Unity Mono/.NET Framework, not the .NET 8 test host.
if (!$IsolatedWorker) {
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -GameDirectory $GameDirectory -ModPath $ModPath -IsolatedWorker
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
    $checks = @{
        GhostRuntime = @('PrepareParticles', 'PrepareWheels')
        LightingRuntime = @('PrepareLights')
        ParticlePoolRuntime = @('Prepare')
        ReflectionRuntime = @('Prepare')
        GameplayMeasurementRuntime = @('Prepare')
        MeshLodPatches = @('Prepare')
        ThumbnailRuntime = @('Prepare')
        RemoteWheelJobs = @('ValidateEngine')
    }
    foreach ($name in $checks.Keys) {
        $type = $mod.GetType('ZeepCentraal.Optikist.' + $name, $true)
        foreach ($check in $checks[$name]) {
            $type.GetMethod($check, [Reflection.BindingFlags]'Public,NonPublic,Static').Invoke($null, $null)
        }
    }
    $contracts = $mod.GetType('ZeepCentraal.Optikist.PatchContractRuntime').GetMethod('Method')
    $lighting = $mod.GetType('ZeepCentraal.Optikist.LightingPatches')
    $lightType = $game.GetType('BlockEdit_CustomLight')
    $method = $contracts.Invoke($null, @($lightType, 'UpdateLight', [Type[]]@([bool])))
    if (!$method) { throw 'Missing runtime contract: BlockEdit_CustomLight.UpdateLight' }
    $validate = $mod.GetType('ZeepCentraal.Optikist.PatchContractRuntime').GetMethod('ValidateInjection')
    $patches = [Reflection.MethodInfo[]]@($lighting.GetMethod('CustomLightChangedPostfix'))
    [void]$validate.Invoke($null, @($method, $patches))
    $interface = $mod.GetType('ZeepCentraal.Optikist.InterfacePatches', $true)
    $hierarchy = $mod.GetType('ZeepCentraal.Optikist.HierarchyPatches', $true)
    $fields = $mod.GetType('ZeepCentraal.Optikist.PatchContractRuntime').GetMethod('ValidateFields')
    foreach ($check in @(
        @{ Type = 'DrawPlayersIndicator'; Name = 'Update'; Hooks = @($interface.GetMethod('IndicatorPrefix'), $interface.GetMethod('IndicatorPostfix')) },
        @{ Type = 'LEV_SliderHandleSize'; Name = 'Update'; Hooks = @($interface.GetMethod('SliderPrefix')) },
        @{ Type = 'CustomLOD'; Name = 'GetKidsRecursive'; Hooks = @($hierarchy.GetMethod('Prefix')) }
    )) {
        $owner = $game.GetType($check.Type, $true)
        $target = $contracts.Invoke($null, @($owner, $check.Name, $null))
        if (!$target -or !$fields.Invoke($null, (,[Type[]]@($owner)))) { throw "Missing runtime contract for $($check.Type)" }
        if ($null -in $check.Hooks) { throw "Missing hook for $($check.Type)" }
        [void]$validate.Invoke($null, @($target, [Reflection.MethodInfo[]]$check.Hooks))
    }
    Write-Host 'Harmony checks passed for feature preflights, lights, interface and mesh traversal. No Unity methods executed.'
}
finally { [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver) }
