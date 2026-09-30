param([Parameter(Mandatory)][string]$AssemblyPath)
$ErrorActionPreference = 'Stop'
Add-Type -Path 'X:\Steam\steamapps\common\Zeepkist\BepInEx\core\Mono.Cecil.dll'
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($AssemblyPath)
try {
    $plugin = $assembly.MainModule.GetType('ZeepCentraal.Optikist.Plugin')
    if (($plugin.Fields | Where-Object Name -EQ 'PluginVersion').Constant -ne '1.6.0') { throw 'Merged plugin version changed unexpectedly.' }
    function Assert-Calls($method, [string[]]$names) {
        $calls = @($method.Body.Instructions | Where-Object { $_.OpCode.Code -in @('Call', 'Callvirt', 'Newobj') } | ForEach-Object { $_.Operand.DeclaringType.FullName + '::' + $_.Operand.Name })
        foreach ($name in $names) { if ($calls -notcontains $name) { throw "Missing merged lifecycle call $name in $($method.Name)" } }
    }
    Assert-Calls ($plugin.Methods | Where-Object Name -EQ 'Awake') @('ZeepCentraal.Optikist.LaunchDiagnostics::Begin', 'ZeepCentraal.Optikist.OptikistUpscaling::Initialize')
    Assert-Calls ($plugin.Methods | Where-Object Name -EQ 'OnDestroy') @('ZeepCentraal.Optikist.OptikistUpscaling::Stop', 'ZeepCentraal.Optikist.LaunchDiagnostics::Shutdown')
    $fsrHostType = $assembly.MainModule.GetType('ZeepCentraal.Optikist.OptikistUpscaling')
    Assert-Calls ($fsrHostType.Methods | Where-Object Name -EQ 'OnDisable') @('ZeepCentraal.Optikist.OptikistUpscaling::Stop')
    if (@($assembly.MainModule.AssemblyReferences | Where-Object Name -Match 'Raykist|DxrSpike').Count) { throw 'Optikist acquired Raykist assembly dependency.' }
    foreach ($type in @($fsrHostType) + @($fsrHostType.NestedTypes)) {
        foreach ($method in $type.Methods) {
            if ($method.IsPInvokeImpl) { throw 'Native import in Optikist FSR host.' }
            if (!$method.HasBody) { continue }
            foreach ($instruction in $method.Body.Instructions) {
                if ($instruction.Operand -is [Mono.Cecil.MethodReference] -and $instruction.Operand.DeclaringType.FullName -eq 'System.Diagnostics.Process') { throw 'Process control in FSR runtime host.' }
            }
        }
    }
    Write-Host 'Combined beta/FSR host metadata tests passed: startup, shutdown, disable, version, dependency isolation, no process control.'
} finally { $assembly.Dispose() }
