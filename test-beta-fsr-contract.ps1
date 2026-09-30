param(
    [string]$BetaGameAssembliesPath = 'X:\Unity Asset Ripper\v18_1\Zeepkist\AuxiliaryFiles\GameAssemblies',
    [string]$GamePath = 'X:\Steam\steamapps\common\Zeepkist'
)
$ErrorActionPreference = 'Stop'
# Metadata only: never load Unity game code or start a process.
Add-Type -Path (Join-Path $GamePath 'BepInEx\core\Mono.Cecil.dll')
function Get-Shape($type) {
    if (!$type) { throw 'Required game type missing.' }
    "type=$($type.FullName);value=$($type.IsValueType);base=$($type.BaseType.FullName)"
    $type.Fields | ForEach-Object { "field=$($_.FullName);static=$($_.IsStatic)" } | Sort-Object
    $type.Methods | Where-Object { !$_.Name.StartsWith('<') } | ForEach-Object { "method=$($_.FullName);static=$($_.IsStatic)" } | Sort-Object
    foreach ($nested in $type.NestedTypes) { Get-Shape $nested }
}
$contracts = @{
    'Zeepkist.dll' = @('PlayerManager', 'NetworkedZeepkistGhost', 'CopyRect')
    'HxVolumetricLighting.dll' = @('HxVolumetricCamera', 'HxVolumetricImageEffect', 'HxVolumetricImageEffectOpaque')
    'Unity.Postprocessing.Runtime.dll' = @('UnityEngine.Rendering.PostProcessing.PostProcessLayer', 'UnityEngine.Rendering.PostProcessing.PostProcessRenderContext', 'UnityEngine.Rendering.PostProcessing.TemporalAntialiasing')
}
foreach ($assemblyName in $contracts.Keys) {
    $referencePath = Join-Path $BetaGameAssembliesPath $assemblyName
    $installedPath = Join-Path $GamePath ("Zeepkist_Data\Managed\" + $assemblyName)
    $reference = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($referencePath)
    $installed = $null
    try {
    $installed = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($installedPath)
    foreach ($name in $contracts[$assemblyName]) {
        $expected = @(Get-Shape ($reference.MainModule.GetType($name)))
        $actual = @(Get-Shape ($installed.MainModule.GetType($name)))
        if (Compare-Object $expected $actual) { throw "Installed beta game contract differs: $name. Refresh matching references before building." }
    }
    Write-Host "Beta FSR metadata contract passed: $assemblyName. Reference SHA256=$((Get-FileHash $referencePath).Hash); installed SHA256=$((Get-FileHash $installedPath).Hash)"
    } finally { $reference.Dispose(); if ($installed) { $installed.Dispose() } }
}
