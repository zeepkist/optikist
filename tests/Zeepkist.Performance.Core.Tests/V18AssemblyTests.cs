using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class V18FactAttribute : FactAttribute
{
    public V18FactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ZEEPKIST_V18_ASSEMBLIES")))
            Skip = "Set ZEEPKIST_V18_ASSEMBLIES to the V18 GameAssemblies directory.";
    }
}

// Read metadata and IL only: never load or execute the Unity/game assemblies.
public sealed class V18AssemblyTests
{
    [V18Fact]
    public void NumericalSchedulingDoesNotCompleteNewHandleUntilConsumerRequestsResults()
    {
        using var mod = Mod();
        var jobs = Type(mod, "ZeepCentraal.Optikist.NumericalJobs");
        var schedule = Assert.Single(jobs.Methods, method => method.Name == "Schedule");
        Assert.DoesNotContain(schedule.Body.Instructions, instruction => instruction.Operand is MethodReference target &&
            target.DeclaringType.FullName == "Unity.Jobs.JobHandle" && target.Name == "Complete");
        Assert.Equal(1, Calls(schedule, "Unity.Jobs.JobHandle", "ScheduleBatchedJobs"));
        var complete = Assert.Single(jobs.Methods, method => method.Name == "CompleteResults");
        Assert.True(Calls(complete, "ZeepCentraal.Optikist.NumericalJobs", "get_IsCurrent") > 0);
    }
    private static ModuleDefinition Game() => ModuleDefinition.ReadModule(Path.Combine(
        Environment.GetEnvironmentVariable("ZEEPKIST_V18_ASSEMBLIES")!, "Zeepkist.dll"));

    private static ModuleDefinition Mod()
    {
        string? explicitPath = Environment.GetEnvironmentVariable("OPTIKIST_ASSEMBLY");
        if (explicitPath != null) return ModuleDefinition.ReadModule(explicitPath);
        DirectoryInfo root = Root();
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        return ModuleDefinition.ReadModule(Path.Combine(root!.FullName, "src", "Zeepkist.Performance.Mod", "bin",
            configuration, "net472", "ZeepCentraal.Optikist.dll"));
    }

    private static DirectoryInfo Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Zeepkist.Performance.Mod.sln"))) root = root.Parent;
        Assert.NotNull(root);
        return root!;
    }

    private static string Name(TypeReference type) => type.FullName.Replace('/', '+');
    private static TypeDefinition Type(ModuleDefinition module, string name)
        => Assert.Single(AllTypes(module.Types), type => Name(type) == name);
    private static System.Collections.Generic.IEnumerable<TypeDefinition> AllTypes(System.Collections.Generic.IEnumerable<TypeDefinition> types)
    {
        foreach (TypeDefinition type in types)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes)) yield return nested;
        }
    }
    private static MethodDefinition Method(ModuleDefinition module, string type, string name)
        => Assert.Single(Type(module, type).Methods, method => method.Name == name);
    private static MethodDefinition StateMachine(ModuleDefinition module, string type, string name)
        => Assert.Single(Type(module, type).NestedTypes, nested => nested.Name.StartsWith("<" + name + ">", StringComparison.Ordinal))
            .Methods.Single(method => method.Name == "MoveNext");

    private static void AssertContracts(ModuleDefinition module, bool referenceAssembly = false)
    {
        foreach (PatchMethodContract contract in PatchContracts.Methods.Where(contract =>
                     contract.AssemblyName == module.Assembly.Name.Name && (!referenceAssembly || !contract.RuntimeOnly)))
        {
            MethodDefinition method = Assert.Single(Type(module, contract.TypeName).Methods, method =>
                method.Name == contract.Name && method.Parameters.Select(parameter => Name(parameter.ParameterType)).SequenceEqual(contract.Arguments));
            Assert.Equal(contract.ReturnType, Name(method.ReturnType));
            Assert.Equal(contract.IsStatic, method.IsStatic);
        }
        foreach (PatchFieldContract contract in PatchContracts.Fields.Where(contract =>
                     contract.AssemblyName == module.Assembly.Name.Name && (!referenceAssembly || !contract.RuntimeOnly)))
        {
            FieldDefinition field = Assert.Single(Type(module, contract.TypeName).Fields, field => field.Name == contract.Name);
            Assert.Equal(contract.FieldType, Name(field.FieldType));
        }
    }

    [V18Fact]
    public void RemovedReflectionFeaturesHaveNoOptionsRuntimeHooksOrShaderLoader()
    {
        using ModuleDefinition mod = Mod();
        Assert.DoesNotContain(AllTypes(mod.Types), type =>
            type.Name.Contains("Planar", StringComparison.Ordinal) || type.Name.Contains("Ssr", StringComparison.Ordinal) ||
            type.Name == "HybridReflectionRuntime" || type.Name == "ReflectionStatusDrawer");
        Assert.DoesNotContain(Type(mod, "ZeepCentraal.Optikist.PerformanceOptions").Fields, field =>
            field.Name == "EnableScreenSpaceReflections" || field.Name == "EnablePlanarReflections");
        Assert.DoesNotContain(PatchContracts.Methods, contract => contract.AssemblyName == "Unity.Postprocessing.Runtime");
        Assert.DoesNotContain(PatchContracts.Fields, contract => contract.AssemblyName == "Unity.Postprocessing.Runtime");
        foreach (MethodDefinition method in AllTypes(mod.Types).SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            Assert.DoesNotContain(method.Body.Instructions, instruction => instruction.Operand is MethodReference target &&
                target.DeclaringType.FullName.StartsWith("UnityEngine.Rendering.PostProcessing.", StringComparison.Ordinal));
            Assert.DoesNotContain(method.Body.Instructions, instruction => instruction.OpCode.Code == Code.Ldstr &&
                (Equals(instruction.Operand, "Screen Space Reflections") || Equals(instruction.Operand, "Planar Mirrors") ||
                 Equals(instruction.Operand, "ZeepCentraal.Optikist.reflections")));
        }
        // Cubemap captures and registered room box projection remain available.
        Assert.NotNull(Type(mod, "ZeepCentraal.Optikist.ReflectionCapturePipeline"));
        Assert.NotNull(Type(mod, "ZeepCentraal.Optikist.ReflectionVolumeApi"));
    }

    [V18Fact]
    public void DynamicOcclusionHasNoRuntimeOptionsHooksOrShaderLoader()
    {
        using ModuleDefinition mod = Mod();
        Assert.DoesNotContain(AllTypes(mod.Types), type =>
            type.Name.StartsWith("DynamicOcclusion", StringComparison.Ordinal) || type.Name == "UnityAssetBundleHeader");
        TypeDefinition options = Type(mod, "ZeepCentraal.Optikist.PerformanceOptions");
        Assert.DoesNotContain(options.Fields, field => field.Name.Contains("DynamicOcclusion", StringComparison.Ordinal));
        Assert.DoesNotContain(Type(mod, "ZeepCentraal.Optikist.NumericWork").Fields, field => field.Name == "Occlusion");
        foreach (MethodDefinition method in AllTypes(mod.Types).SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            Assert.DoesNotContain(method.Body.Instructions, instruction =>
                instruction.Operand is MethodReference target && target.DeclaringType.Name.StartsWith("DynamicOcclusion", StringComparison.Ordinal));
            Assert.DoesNotContain(method.Body.Instructions, instruction => instruction.OpCode.Code == Code.Ldstr &&
                (Equals(instruction.Operand, "Dynamic Occlusion") || Equals(instruction.Operand, "ZeepCentraal.Optikist.occlusion")));
        }
        // The remaining numerical jobs still support LOD and light evaluation.
        Assert.Contains(Type(mod, "ZeepCentraal.Optikist.NumericWork").Fields, field => field.Name == "Lod");
        Assert.Contains(Type(mod, "ZeepCentraal.Optikist.NumericWork").Fields, field => field.Name == "Light");
    }

    [V18Fact]
    public void SettingsLayoutShowsEveryOptionOnceWithShortTitlesAndCategories()
    {
        using ModuleDefinition mod = Mod();
        TypeDefinition service = Type(mod, "ZeepCentraal.Optikist.PerformanceConfigService");
        MethodDefinition layout = Assert.Single(service.Methods, method => method.HasBody &&
            method.Body.Instructions.Any(instruction => instruction.Operand is MethodReference target &&
                target.DeclaringType.FullName == "ZeepSDK.Settings.ModSettingsTabsBuilder" && target.Name == "Tab"));
        var tabs = new System.Collections.Generic.List<string>();
        var entries = new System.Collections.Generic.Dictionary<string, string>();
        string? tab = null;
        string? category = null;
        foreach (Instruction instruction in layout.Body.Instructions)
        {
            if (!(instruction.Operand is MethodReference target)) continue;
            if (target.Name == "Tab")
            {
                // Tab passes an empty params array after its label.
                tab = Assert.IsType<string>(instruction.Previous.Previous.Operand);
                tabs.Add(tab);
                category = null;
            }
            else if (target.DeclaringType.Name == "ZeepSettingsHeaderDrawer" && target.Name == ".ctor")
            {
                category = Assert.IsType<string>(instruction.Previous.Operand);
                Assert.InRange(category.Length, 1, PerformanceSettingsText.MaximumTitleLength);
            }
            else if (target.Name == "Entry" || (target.Name == ".ctor" &&
                target.DeclaringType.Name.StartsWith("PerformancePresetDrawer`", StringComparison.Ordinal)))
            {
                Instruction fieldLoad = instruction.Previous;
                while (fieldLoad.OpCode.Code != Code.Ldfld) fieldLoad = fieldLoad.Previous;
                FieldReference field = Assert.IsAssignableFrom<FieldReference>(fieldLoad.Operand);
                string title = Assert.IsType<string>(fieldLoad.Next.Operand);
                Assert.InRange(title.Length, 1, PerformanceSettingsText.MaximumTitleLength);
                Assert.False(string.IsNullOrEmpty(tab));
                Assert.False(string.IsNullOrEmpty(category));
                Assert.True(entries.TryAdd(field.Name, tab + "/" + category), "Duplicate option: " + field.Name);
            }
        }
        Assert.Equal(new[] { "General", "Levels", "Online", "Lights", "Reflections" }, tabs);
        Assert.Equal(service.Fields.Where(field => field.FieldType.Name == "ConfigEntry`1")
            .Select(field => field.Name).OrderBy(name => name), entries.Keys.OrderBy(name => name));
        Assert.Equal("General/Game Launch", entries["_skipIntro"]);
        Assert.Equal("Levels/Loading", entries["_enableSelectedLevelPreparation"]);
        Assert.Equal("Levels/Mesh Combining", entries["_threadedMeshPreparation"]);
        Assert.Equal("Online/Level Transfer", entries["_enableReceivedLevelBuilder"]);
        Assert.Equal("Online/Wheel Suspension", entries["_remoteWheelJobs"]);
        Assert.Equal("Lights/Custom Light Limits", entries["_enableLightSelectionOptimization"]);
        Assert.Equal("Reflections/Reflection Updates", entries["_enableRealtimeProbeThrottling"]);
        MethodDefinition bind = Assert.Single(service.Methods, method => method.Name == "Bind" &&
            method.Parameters.Last().ParameterType.Name == "ConfigDescription");
        Assert.Equal(1, Calls(bind, "ZeepCentraal.Optikist.PerformanceSettingsText", "WrapTooltip"));
    }

    [V18Fact]
    public void FanScratchAnchorIsUniqueAndTheModClearsScratchInItsFinalizer()
    {
        using ModuleDefinition game = Game();
        MethodDefinition update = Method(game, "Fan", "FixedUpdate");
        Assert.Single(update.Body.Instructions, instruction => instruction.OpCode.Code == Code.Newobj &&
            instruction.Operand is MethodReference method && method.DeclaringType.FullName ==
                "System.Collections.Generic.List`1<UnityEngine.Collider>" && method.Parameters.Count == 0);
        using ModuleDefinition mod = Mod();
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.FanPatches", "Finalizer"),
            "ZeepCentraal.Optikist.ReusableScratch`1<UnityEngine.Collider>", "Return"));
    }

    [V18Fact]
    public void ReceivedLevelAssemblyHasTheVerifiedV18Preamble()
    {
        using ModuleDefinition game = Game();
        MethodDefinition method = Method(game, "SetupGame", "OnLevelDataReceived");
        Assert.Equal(Code.Ldstr, method.Body.Instructions[0].OpCode.Code);
        Assert.Equal(string.Empty, method.Body.Instructions[0].Operand);
        Assert.Equal("System.Environment", ((MethodReference)method.Body.Instructions[9].Operand).DeclaringType.FullName);
        Assert.Equal("Concat", ((MethodReference)method.Body.Instructions[10].Operand).Name);
        Assert.Equal("IsThisLevelDataStringV15", ((MethodReference)method.Body.Instructions[22].Operand).Name);
    }

    [V18Fact]
    public void ParticleAndCheckpointMaterialAnchorsMatchV18()
    {
        using ModuleDefinition game = Game();
        Assert.Equal(3, Calls(Method(game, "ParticleBase", "DoTrail"), "UnityEngine.Renderer", "get_material"));
        foreach (var expected in new[] { ("Start", 2), ("GiveNewMaterial", 1), ("Update", 1) })
            Assert.Equal(expected.Item2, Method(game, "CheckpointGlowController", expected.Item1).Body.Instructions.Count(
                instruction => instruction.OpCode.Code == Code.Newobj && instruction.Operand is MethodReference target &&
                    target.DeclaringType.FullName == "UnityEngine.Material" && target.Parameters.Count == 1 &&
                    target.Parameters[0].ParameterType.FullName == "UnityEngine.Material"));
    }

    [V18Fact]
    public void MeshLodContractsRetainVanillaDistanceAndTopologyFallback()
    {
        using ModuleDefinition game = Game();
        Assert.Equal(1, Calls(Method(game, "LODManager", "GetTriangleIndexCount"), "UnityEngine.Mesh", "get_triangles"));
        using ModuleDefinition mod = Mod();
        MethodDefinition counts = Method(mod, "ZeepCentraal.Optikist.MeshLodPatches", "IndexCountPrefix");
        Assert.Equal(1, Calls(counts, "UnityEngine.Mesh", "GetIndexCount"));
        Assert.Equal(1, Calls(counts, "UnityEngine.Mesh", "GetTopology"));
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.MeshLodPatches", "UpdatePrefix"), "CustomLOD", "GetLODDistance"));
    }

    [V18Fact]
    public void RuntimeLightSelectionUsesReusableWorkspaceAndIndependentSwitch()
    {
        using ModuleDefinition mod = Mod();
        MethodDefinition method = Method(mod, "ZeepCentraal.Optikist.CustomLightBudgetRuntime", "RebuildSelection");
        Assert.Contains(method.Body.Instructions, instruction => instruction.Operand is FieldReference field &&
            field.Name == "EnableLightSelectionOptimization");
        Assert.Contains(method.Body.Instructions, instruction => instruction.Operand is MethodReference target &&
            target.DeclaringType.FullName == "ZeepCentraal.Optikist.CustomLightBudgetSelector" &&
            target.Name == "SelectUnique" && target.Parameters.Count == 9);
    }

    [V18Fact]
    public void WheelAndLightHotPathsAvoidBoxingAndReflectionValueAccess()
    {
        using ModuleDefinition mod = Mod();
        foreach (var target in new[] {
            ("GhostRuntime", "UpdateWheel"), ("GhostRuntime", "CommitWheelHit"), ("GhostRuntime", "ApplyWheelVisuals"),
            ("LightingRuntime", "BeforeLightLodUpdate"), ("LightingRuntime", "AfterLightLodUpdate"),
            ("LightingRuntime", "SetLightLodState"), ("ParticlePoolRuntime", "BeforeUpdate"), ("ParticlePoolRuntime", "Tick") })
        {
            MethodDefinition method = Method(mod, "ZeepCentraal.Optikist." + target.Item1, target.Item2);
            Assert.DoesNotContain(method.Body.Instructions, instruction => instruction.OpCode.Code == Code.Box);
            Assert.DoesNotContain(method.Body.Instructions, instruction => instruction.Operand is MethodReference call &&
                call.DeclaringType.FullName == "System.Reflection.FieldInfo" && (call.Name == "GetValue" || call.Name == "SetValue"));
        }
    }

    [V18Fact]
    public void ParticleQueueAnchorsAndRemoteSuspensionHandshakeMatchV18()
    {
        using ModuleDefinition game = Game();
        foreach (var expected in new[] { ("SpawnParticle", 4), ("FreeParticle", 1), ("DoReset", 1) })
            Assert.Equal(expected.Item2, Method(game, "GeneralParticles", expected.Item1).Body.Instructions.Count(
                instruction => instruction.OpCode.Code == Code.Ldfld && instruction.Operand is FieldReference field &&
                    field.Name == "freeParticles"));
        using ModuleDefinition mod = Mod();
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.GhostRuntime", "SuspendParticles"),
            "ZeepCentraal.Optikist.ParticlePoolRuntime", "RestoreQueue"));
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.GhostPatches", "ParticleUpdatePrefix"),
            "ZeepCentraal.Optikist.ParticlePoolRuntime", "BeforeUpdate"));
    }

    [V18Fact]
    public void ThumbnailBrowsingUsesNativeCacheAndNoMainThreadImageReads()
    {
        using ModuleDefinition game = Game();
        Assert.Equal(1, Calls(Method(game, "SelectNextLevelMenu", "Begin"), "UnityEngine.Resources", "UnloadUnusedAssets"));
        using ModuleDefinition mod = Mod();
        MethodDefinition page = StateMachine(mod, "ZeepCentraal.Optikist.ThumbnailRuntime", "LoadPage");
        Assert.Equal(1, Calls(page, "ThumbnailManager", "GetLevelThumbnailAsync"));
        Assert.DoesNotContain(page.Body.Instructions, instruction => instruction.Operand is MethodReference target &&
            (target.Name == "ReadAllBytes" || target.Name == "Compress" || target.Name == "UnloadUnusedAssets"));
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.ThumbnailRuntime", "LevelPrefix"),
            "ZeepCentraal.Optikist.InFlightRequests`2<System.String,UnityEngine.Texture2D>", "GetOrStart"));
    }

    [V18Fact]
    public void SelectedLevelHandoffInjectsBothV15PrimeCallsIncludingTestLevels()
    {
        using ModuleDefinition game = Game();
        Assert.Equal(2, Calls(Method(game, "SetupGame", "FinishLoading"), "GeneralLevelLoader", "PrimeForGameplay_v15"));
        using ModuleDefinition mod = Mod();
        MethodDefinition worker = Method(mod, "ZeepCentraal.Optikist.SelectedLevelRuntime", "Prepare");
        Assert.DoesNotContain(worker.Body.Instructions, instruction => instruction.Operand is MethodReference target &&
            target.DeclaringType.FullName.StartsWith("UnityEngine.", StringComparison.Ordinal));
        MethodDefinition snapshot = Method(mod, "ZeepCentraal.Optikist.SelectedLevelRuntime", "Capture");
        Assert.Equal(1, Calls(snapshot, "UnityEngine.Resources", "Load"));
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.SelectedLevelRuntime", "PrimePrepared"),
            "GeneralLevelLoader", "PrimeForGameplay_v15"));
    }

    [V18Fact]
    public void JsonDtoConstructorGraphContainsNoUnityCallsOrCustomConverters()
    {
        using ModuleDefinition game = Game();
        var visited = new System.Collections.Generic.HashSet<string>();
        void Visit(TypeReference reference)
        {
            if (reference is GenericInstanceType generic)
                foreach (TypeReference argument in generic.GenericArguments) Visit(argument);
            TypeDefinition? type = AllTypes(game.Types).FirstOrDefault(type => type.FullName == reference.FullName);
            if (type == null || !visited.Add(type.FullName)) return;
            Assert.DoesNotContain(type.CustomAttributes, attribute => attribute.AttributeType.Name == "JsonConverterAttribute");
            foreach (FieldDefinition field in type.Fields.Where(field => !field.IsStatic)) Visit(field.FieldType);
            foreach (MethodDefinition constructor in type.Methods.Where(method => method.Name == ".ctor" && method.HasBody))
                Assert.DoesNotContain(constructor.Body.Instructions, instruction => instruction.Operand is MethodReference target &&
                    target.DeclaringType.FullName.StartsWith("UnityEngine.", StringComparison.Ordinal));
        }
        Visit(Type(game, "v15LevelJSON"));
        Assert.Contains("CV3", visited);
        Assert.Contains("BlockPropertyJSON", visited);
        Assert.Contains("SkyboxCreator_DataObject", visited);
        Assert.Contains("PropertyDictionariesJSON", visited);
    }

    [V18Fact]
    public void WheelJobsUseThePhysicsSceneConstructorAndCompleteBeforeVisualApplication()
    {
        using ModuleDefinition game = Game();
        Assert.Equal(1, Calls(Method(game, "Ghost_AnimateWheel_v16", "Start"), "UnityEngine.PhysicsSceneExtensions", "GetPhysicsScene"));
        Assert.Equal(1, Calls(Method(game, "Ghost_AnimateWheel_v16", "Update"), "UnityEngine.PhysicsScene", "Raycast"));
        using ModuleDefinition engine = ModuleDefinition.ReadModule(Path.Combine(Environment.GetEnvironmentVariable("ZEEPKIST_V18_ASSEMBLIES")!, "UnityEngine.PhysicsModule.dll"));
        foreach (PatchMethodContract contract in PatchContracts.WheelEngineMethods)
        {
            MethodDefinition engineMethod = Assert.Single(Type(engine, contract.TypeName).Methods, method => method.Name == contract.Name &&
                method.Parameters.Select(parameter => Name(parameter.ParameterType)).SequenceEqual(contract.Arguments));
            Assert.Equal(contract.ReturnType, Name(engineMethod.ReturnType));
            Assert.Equal(contract.IsStatic, engineMethod.IsStatic);
        }
        using ModuleDefinition mod = Mod();
        MethodDefinition flush = Method(mod, "ZeepCentraal.Optikist.RemoteWheelJobs", "Flush");
        int complete = flush.Body.Instructions.ToList().FindIndex(instruction => instruction.Operand is MethodReference call && call.Name == "Complete");
        int visual = flush.Body.Instructions.ToList().FindIndex(instruction => instruction.Operand is MethodReference call && call.Name == "ApplyWheelVisuals");
        Assert.True(complete >= 0 && visual > complete);
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.RemoteWheelJobs", "Enqueue"), "UnityEngine.RaycastCommand", "ScheduleBatch"));
    }

    [V18Fact]
    public void NumericalJobKernelContainsOnlyValueDataAndPureCalls()
    {
        using ModuleDefinition mod = Mod();
        TypeDefinition job = Type(mod, "ZeepCentraal.Optikist.NumericalJobs+Calculate");
        Assert.All(job.Fields, field => Assert.DoesNotContain("UnityEngine", Name(field.FieldType)));
        MethodDefinition execute = Method(mod, Name(job), "Execute");
        Assert.All(execute.Body.Instructions.Where(instruction => instruction.Operand is MethodReference), instruction =>
            Assert.DoesNotContain("UnityEngine", Name(((MethodReference)instruction.Operand).DeclaringType)));
        Assert.Equal(1, Calls(execute, "ZeepCentraal.Optikist.NumericalPolicy", "Accumulate"));
        using ModuleDefinition game = Game();
        Assert.Equal(1, Calls(Method(game, "CustomLOD", "GetLODDistance"), "UnityEngine.Bounds", "ClosestPoint"));
        Assert.Equal(1, Calls(Method(game, "CustomLOD", "GetLODDistance"), "LODManager", "GetLodSize"));
        Assert.Equal(1, Calls(Method(mod, "ZeepCentraal.Optikist.NumericalJobs", "ReleaseAll"), "ZeepCentraal.Optikist.NumericalJobs", "Dispose"));
    }

    [V18Fact]
    public void MeshPreparationWorkersContainNoEngineObjectAccessAndNativeCombineStaysOnMainThread()
    {
        using ModuleDefinition game = Game();
        Assert.Equal(1, Calls(Method(game, "StaticMeshCombiner", "CombineBlockMeshes"), "UnityEngine.Mesh", "CombineMeshes"));
        using ModuleDefinition mod = Mod();
        TypeDefinition pure = Type(mod, "ZeepCentraal.Optikist.StaticMeshPreparation");
        foreach (MethodDefinition method in AllTypes(new[] { pure }).SelectMany(type => type.Methods).Where(method => method.HasBody))
            Assert.All(method.Body.Instructions.Where(instruction => instruction.Operand is MethodReference), instruction =>
                Assert.DoesNotContain("UnityEngine", Name(((MethodReference)instruction.Operand).DeclaringType)));
        TypeDefinition session = Type(mod, "ZeepCentraal.Optikist.StaticMeshCombineRuntime+BuildSession");
        Assert.Equal(1, Calls(Method(mod, Name(session), "CreateOutput"), "UnityEngine.Mesh", "CombineMeshes"));
        Assert.Equal(1, Calls(Method(mod, Name(session), "CreateOutput"), "UnityEngine.Mesh", "UploadMeshData"));
        Assert.Equal(1, Calls(Method(mod, Name(session), "Restore"), session.FullName, "DrainPreparation"));
        Assert.Equal(1, Calls(Method(mod, Name(session), "TryAcceptPreparation"), "ZeepCentraal.Optikist.StaticMeshCombineRuntime/SourceEntry", "MatchesCurrent"));
    }

    [V18Fact]
    public void ModDoesNotDirectlyAccessNonPublicGameMembersExposedByReferencePackages()
    {
        using ModuleDefinition game = Game();
        using ModuleDefinition mod = Mod();
        var gameTypes = AllTypes(game.Types).ToDictionary(type => type.FullName);
        var inaccessible = new System.Collections.Generic.List<string>();
        foreach (MethodDefinition caller in AllTypes(mod.Types).SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            foreach (Instruction instruction in caller.Body.Instructions)
            {
                if (instruction.Operand is not MemberReference member || member.DeclaringType == null ||
                    !gameTypes.TryGetValue(member.DeclaringType.GetElementType().FullName, out TypeDefinition? owner)) continue;
                if (member is FieldReference field)
                {
                    FieldDefinition? target = owner.Fields.SingleOrDefault(value => value.Name == field.Name);
                    if (target != null && !target.IsPublic) inaccessible.Add(caller.FullName + " accesses " + target.FullName);
                }
                else if (member is MethodReference call)
                {
                    MethodDefinition? target = owner.Methods.SingleOrDefault(value => value.Name == call.Name &&
                        value.GenericParameters.Count == call.GetElementMethod().GenericParameters.Count &&
                        value.Parameters.Select(parameter => Name(parameter.ParameterType)).SequenceEqual(
                            call.Parameters.Select(parameter => Name(parameter.ParameterType))));
                    if (target != null && !target.IsPublic) inaccessible.Add(caller.FullName + " calls " + target.FullName);
                }
            }
        }
        Assert.True(inaccessible.Count == 0, string.Join(Environment.NewLine, inaccessible.Distinct()));
    }

    [V18Fact]
    public void AllRuntimeMethodAndFieldContractsMatchTheRealV18Assembly()
    {
        using ModuleDefinition game = Game();
        AssertContracts(game);
        foreach (string assembly in PatchContracts.Methods.Select(value => value.AssemblyName).Distinct().Where(value => value != "Zeepkist"))
        {
            using ModuleDefinition owner = ModuleDefinition.ReadModule(Path.Combine(
                Environment.GetEnvironmentVariable("ZEEPKIST_V18_ASSEMBLIES")!, assembly + ".dll"));
            AssertContracts(owner);
        }
    }

    [V18Fact]
    public void LatestGameLibsReferenceContractsMatchTheRealGame()
    {
        using JsonDocument assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root().FullName,
            "src", "Zeepkist.Performance.Mod", "obj", "project.assets.json")));
        string packageRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            assets.RootElement.GetProperty("packageFolders").EnumerateObject().First().Name;
        string package = Path.Combine(packageRoot, "zeepkist.gamelibs", "18.10.2087");
        string assembly = Assert.Single(Directory.GetFiles(package, "Zeepkist.dll", SearchOption.AllDirectories));
        using ModuleDefinition reference = ModuleDefinition.ReadModule(assembly);
        AssertContracts(reference, true);
    }

    private static int Calls(MethodDefinition method, string owner, string name)
        => method.Body.Instructions.Count(instruction => instruction.Operand is MethodReference target &&
            target.DeclaringType.FullName == owner && target.Name == name);

    [V18Fact]
    public void ActualTranspilerAnchorsMatchSharedStrictCounts()
    {
        using ModuleDefinition game = Game();
        MethodDefinition light = Method(game, "LightLOD", "Update");
        Assert.Equal(PatchContracts.LightEnabledWrites, Calls(light, "UnityEngine.Behaviour", "set_enabled"));
        Assert.Equal(PatchContracts.LightShadowWrites, Calls(light, "UnityEngine.Light", "set_shadows"));
        Assert.Equal(PatchContracts.LightRandomReads, Calls(light, "UnityEngine.Random", "get_value"));
        foreach (string name in new[] { "DoLoad_v14", "DoLoad_v15" })
            Assert.Equal(PatchContracts.LevelBudgetReads, Calls(Method(game, "GeneralLevelLoader", name), "UnityEngine.Time", "get_smoothDeltaTime"));
        MethodDefinition sky = Method(game, "SkyboxManager", "SetToSkybox");
        Assert.Equal(PatchContracts.SkyProbeRenders, Calls(sky, "UnityEngine.ReflectionProbe", "RenderProbe"));
        int cubemaps = sky.Body.Instructions.Count(instruction => instruction.OpCode.Code == Code.Newobj &&
            instruction.Operand is MethodReference target && target.DeclaringType.FullName == "UnityEngine.Cubemap" &&
            target.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(
                new[] { "System.Int32", "UnityEngine.TextureFormat", "System.Int32" }) &&
            instruction.Previous?.Previous?.Previous is Instruction size && size.OpCode.Code == Code.Ldc_I4 && (int)size.Operand == 2048);
        Assert.Equal(PatchContracts.SkyCubemaps, cubemaps);
    }

    [V18Fact]
    public void RemainingHarmonyFieldInjectionsMatchV18IncludingInheritedFields()
    {
        using ModuleDefinition game = Game();
        using ModuleDefinition mod = Mod();
        foreach (MethodDefinition patch in mod.Types.Where(type => type.Name.EndsWith("Patches", StringComparison.Ordinal)).SelectMany(type => type.Methods))
        {
            ParameterDefinition? instance = patch.Parameters.FirstOrDefault(parameter => parameter.Name == "__instance");
            if (instance == null) continue;
            foreach (ParameterDefinition parameter in patch.Parameters.Where(parameter => parameter.Name.StartsWith("___", StringComparison.Ordinal)))
            {
                TypeDefinition? owner = Type(game, Name(instance.ParameterType));
                FieldDefinition? field = null;
                while (owner != null && field == null)
                {
                    field = owner.Fields.FirstOrDefault(value => value.Name == parameter.Name.Substring(3));
                    owner = game.Types.FirstOrDefault(value => value.FullName == owner.BaseType?.FullName);
                }
                Assert.NotNull(field);
                TypeReference injected = parameter.ParameterType is ByReferenceType reference ? reference.ElementType : parameter.ParameterType;
                Assert.Equal(Name(field!.FieldType), Name(injected));
            }
        }
    }

    [V18Fact]
    public void V18InterpolationRemainsNativeAndTheObsoleteToggleIsAbsent()
    {
        using ModuleDefinition game = Game();
        using ModuleDefinition mod = Mod();
        Assert.True(Type(game, "NetworkedZeepkistGhost").NestedTypes.Single(type => type.Name == "TrackedPosition").IsValueType);
        Assert.DoesNotContain(Type(mod, "ZeepCentraal.Optikist.GhostPatches").Methods,
            method => method.Name.Contains("InterpolatedState") || method.Name.StartsWith("GhostUpdate", StringComparison.Ordinal) || method.Name == "GhostResetPrefix");
        Assert.DoesNotContain(Type(mod, "ZeepCentraal.Optikist.PerformanceConfigService").Fields, field => field.Name == "_enableInterpolationPooling");
    }

    [V18Fact]
    public void AdventureStartupRegistersMetadataWithoutReadingOrParsingLevelJson()
    {
        using ModuleDefinition mod = Mod();
        MethodDefinition adventure = StateMachine(mod, "ZeepCentraal.Optikist.FastCatalogLoader", "BuildAdventureCatalogAsync");
        Assert.DoesNotContain(adventure.Body.Instructions, instruction => instruction.Operand is MethodReference method &&
            (method.DeclaringType.FullName == "UnityEngine.Resources" || method.Name == "GetV15LevelData" || method.Name == "RunAsync"));
        Assert.DoesNotContain(adventure.Body.Instructions, instruction => instruction.Operand is FieldReference field && field.Name == "LevelDataV15");
        TypeDefinition snapshot = Type(mod, "ZeepCentraal.Optikist.FastCatalogLoader").NestedTypes.Single(type => type.Name == "CatalogSnapshot");
        MethodDefinition restore = snapshot.Methods.Single(method => method.Name == "Restore");
        Assert.Contains(restore.Body.Instructions, instruction => instruction.Operand is FieldReference field && field.Name == "AdventureUidsField");
        Assert.Contains(restore.Body.Instructions, instruction => instruction.Operand is FieldReference field && field.Name == "dictionaryOfAdventureJSONS");
        MethodDefinition commit = StateMachine(mod, "ZeepCentraal.Optikist.FastCatalogLoader", "RegisterCatalogAsync");
        Assert.Contains(commit.Body.Instructions, instruction => instruction.Operand is MethodReference method && method.DeclaringType.Name == "CatalogSnapshot" && method.Name == "Restore");
    }

    [V18Fact]
    public void BootWaitsForPreloadsAndLeavesHeldSceneActivationToVanillaOnUnload()
    {
        using ModuleDefinition mod = Mod();
        MethodDefinition update = Method(mod, "ZeepCentraal.Optikist.BootSceneLoadRuntime", "Update");
        var calls = update.Body.Instructions.Where(instruction => instruction.Operand is MethodReference)
            .Select(instruction => (MethodReference)instruction.Operand).ToList();
        int ready = calls.FindIndex(method => method.DeclaringType.Name == "BootPreloadSequence" && method.Name == "get_Ready");
        int bootstrap = calls.FindIndex(method => method.Name == "BeginInBootstrap");
        int activation = calls.FindLastIndex(method => method.Name == "set_allowSceneActivation");
        Assert.True(ready >= 0 && bootstrap > ready && activation > ready);
        Assert.Contains(calls, method => method.Name == "get_IsEnabledForLaunch");
        MethodDefinition shutdown = Method(mod, "ZeepCentraal.Optikist.BootSceneLoadRuntime", "Shutdown");
        Assert.Equal(0, Calls(shutdown, "UnityEngine.AsyncOperation", "set_allowSceneActivation"));
    }

    [V18Fact]
    public void StartupOwnsBothEntrypointsAndAwaitsVanillaMaintenanceBeforeCatalogScanning()
    {
        using ModuleDefinition mod = Mod();
        MethodDefinition registration = Method(mod, "ZeepCentraal.Optikist.PatchCoordinator", "PatchFastGameLoadModule");
        foreach (string entry in new[] { "BeginLoading", "BeginParallelLoading" })
            Assert.Contains(registration.Body.Instructions, instruction => instruction.OpCode.Code == Code.Ldstr && (string)instruction.Operand == entry);
        MethodDefinition startup = StateMachine(mod, "ZeepCentraal.Optikist.FastGameLoadRuntime", "RunGameLoaderAsync");
        var calls = startup.Body.Instructions.Where(instruction => instruction.Operand is MethodReference).Select(instruction => (MethodReference)instruction.Operand).ToList();
        int migration = calls.FindIndex(method => method.Name == "MigrateLooseFilesAsync");
        int maintenance = calls.FindIndex(method => method.DeclaringType.FullName == "BackupPruner" && method.Name == "RunBackupPrune");
        int catalog = calls.FindIndex(method => method.DeclaringType.FullName == "LevelManager" && method.Name == "LoadAllLevels");
        Assert.True(migration >= 0 && maintenance > migration && catalog > maintenance);
        Assert.Contains(calls.Skip(maintenance + 1).Take(catalog - maintenance - 1), method => method.Name == "GetResult");
    }
}
