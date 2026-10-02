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
    $contracts = $mod.GetType('ZeepCentraal.Optikist.PatchContractRuntime').GetMethod('Method')
    $processing = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'Unity.Postprocessing.Runtime.dll'))
    $hybrid = $mod.GetType('ZeepCentraal.Optikist.HybridReflectionRuntime')
    $lighting = $mod.GetType('ZeepCentraal.Optikist.LightingPatches')
    $camera = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'UnityEngine.CoreModule.dll')).GetType('UnityEngine.Camera')
    $command = $camera.Assembly.GetType('UnityEngine.Rendering.CommandBuffer')
    $targets = @(
        @{ Type = $processing.GetType('UnityEngine.Rendering.PostProcessing.PostProcessLayer'); Name = 'UpdateVolumeSystem'; Arguments = [Type[]]@($camera, $command);
            Prefix = $hybrid.GetMethod('VolumePrefix'); Postfix = $hybrid.GetMethod('VolumePostfix'); Finalizer = $null },
        @{ Type = $processing.GetType('UnityEngine.Rendering.PostProcessing.ScreenSpaceReflectionsRenderer'); Name = 'Render'; Arguments = [Type[]]@($processing.GetType('UnityEngine.Rendering.PostProcessing.PostProcessRenderContext'));
            Prefix = $hybrid.GetMethod('RenderPrefix'); Postfix = $hybrid.GetMethod('RenderPostfix'); Finalizer = $hybrid.GetMethod('RenderFinalizer') },
        @{ Type = $game.GetType('BlockEdit_CustomLight'); Name = 'UpdateLight'; Arguments = [Type[]]@([bool]);
            Prefix = $null; Postfix = $lighting.GetMethod('CustomLightChangedPostfix'); Finalizer = $null }
    )
    # Unity ECall bodies cannot compile in CLR. Validate injection here; install/uninstall SSR hooks in native Editor fixtures.
    $validate = $mod.GetType('ZeepCentraal.Optikist.PatchContractRuntime').GetMethod('ValidateInjection')
    foreach ($target in $targets) {
        $method = $contracts.Invoke($null, @($target.Type, $target.Name, $target.Arguments))
        if (!$method) { throw "Missing runtime contract: $($target.Type.FullName).$($target.Name)" }
        $patches = [Reflection.MethodInfo[]]@($target.Prefix, $target.Postfix, $target.Finalizer)
        [void]$validate.Invoke($null, @($method, $patches))
    }
    Write-Host "Harmony checks passed: six typed accessor initializers; V18 packet loop rewritten; SSR volume, SSR renderer and custom-light contracts/injections validated. No Unity methods executed. Native SSR installation/cleanup is tested in Unity fixtures."
}
finally { [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver) }
