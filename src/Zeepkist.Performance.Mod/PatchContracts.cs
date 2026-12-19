namespace ZeepCentraal.Optikist;

// V18 contract shared by runtime registration and metadata-only compatibility tests.
internal static class PatchContracts
{
    public const int LightEnabledWrites = 3;
    public const int LightShadowWrites = 1;
    public const int LightRandomReads = 1;
    public const int SkyCubemaps = 2;
    public const int SkyProbeRenders = 1;

    public static readonly PatchMethodContract[] WheelEngineMethods =
    {
        new PatchMethodContract("UnityEngine.RaycastCommand", ".ctor", "System.Void", false,
            "UnityEngine.PhysicsScene", "UnityEngine.Vector3", "UnityEngine.Vector3", "System.Single", "System.Int32", "System.Int32"),
        new PatchMethodContract("UnityEngine.RaycastCommand", "ScheduleBatch", "Unity.Jobs.JobHandle", true,
            "Unity.Collections.NativeArray`1<UnityEngine.RaycastCommand>", "Unity.Collections.NativeArray`1<UnityEngine.RaycastHit>", "System.Int32", "Unity.Jobs.JobHandle"),
    };
    public static readonly PatchMethodContract[] Methods =
    {
        new PatchMethodContract("BlockEdit_CustomLight", "UpdateLight", "System.Void", false, "System.Boolean"),
        new PatchMethodContract("CustomLOD", "CalculateBoundingBox", "System.Void", false),
        new PatchMethodContract("LODManager", "GetLodSize", "System.Single", false, "UnityEngine.Transform"),
        new PatchMethodContract("CustomLOD", "GetLODDistance", "System.Single", false, "System.Collections.Generic.List`1<UnityEngine.Vector3>"),
        new PatchMethodContract("CustomLOD", "GetTransform", "UnityEngine.Transform", false),
        new PatchMethodContract("Ghost_AnimateWheel_v16", "Start", "System.Void", false),
        new PatchMethodContract("SetupGame", "OnLevelDataReceived", "System.Void", false, "System.String", "System.String[]", "System.String"),
        new PatchMethodContract("SetupGame", "OnDisable", "System.Void", false),
        new PatchMethodContract("SetupGame", "OnDestroy", "System.Void", false),
        new PatchMethodContract("ThumbnailManager", "TryGetLevelThumbnail", "System.Boolean", false, "System.String", "UnityEngine.Texture2D&"),
        new PatchMethodContract("ThumbnailManager", "GetLevelThumbnailAsync", "System.Threading.Tasks.Task`1<UnityEngine.Texture2D>", false, "System.String"),
        new PatchMethodContract("ThumbnailManager", "GetWorkshopTextureAsync", "System.Threading.Tasks.Task`1<UnityEngine.Texture2D>", false, "System.UInt64"),
        new PatchMethodContract("ThumbnailManager", "EvictLeastRecentlyUsedThumbnail", "System.Boolean", false) { RuntimeOnly = true },
        new PatchMethodContract("SelectNextLevelMenu", "RedrawLevelSelectMenu", "System.Void", false),
        new PatchMethodContract("SelectNextLevelMenu", "Begin", "System.Void", false),
        new PatchMethodContract("SelectNextLevelMenu", "ReloadImages", "System.Void", false),
        new PatchMethodContract("SelectNextLevelMenu", "LoadImageAsync", "System.Collections.IEnumerator", false, "System.Int32"),
        new PatchMethodContract("GeneralParticles", "DoAwake", "System.Void", false),
        new PatchMethodContract("GeneralParticles", "DoReset", "System.Void", false),
        new PatchMethodContract("GeneralParticles", "FreeParticle", "System.Void", false, "System.Int32"),
        new PatchMethodContract("GeneralParticles", "SpawnParticle", "System.Void", false, "System.Int32"),
        new PatchMethodContract("GeneralParticles", "OnDestroy", "System.Void", false),
        new PatchMethodContract("LODManager", "GetTriangleIndexCount", "System.Int32", false, "UnityEngine.Mesh"),
        new PatchMethodContract("LODManager", "Update", "System.Void", false),
        new PatchMethodContract("LODManager", "CollectViewerPositions", "System.Void", false),
        new PatchMethodContract("LODManager", "Register", "System.Void", false, "CustomLOD"),
        new PatchMethodContract("LODManager", "Deregister", "System.Void", false, "CustomLOD"),
        new PatchMethodContract("LODManager", "Clear", "System.Void", false),
        new PatchMethodContract("CustomLOD", "DoLODShadows", "System.Void", false, "System.Single"),
        new PatchMethodContract("ParticleBase", "OnDestroy", "System.Void", false),
        new PatchMethodContract("ParticleBase", "DoTrail", "System.Void", false),
        new PatchMethodContract("CheckpointGlowController", "Start", "System.Void", false),
        new PatchMethodContract("CheckpointGlowController", "GiveNewMaterial", "System.Void", false, "UnityEngine.Material", "UnityEngine.Material"),
        new PatchMethodContract("CheckpointGlowController", "Update", "System.Void", false),
        new PatchMethodContract("LoadIntroScene2", "StartAsyncLoad", "System.Void", false),
        new PatchMethodContract("GameLoader", "AnimateTheWhite", "System.Void", false, "System.Boolean", "System.Single", "System.Single"),
        new PatchMethodContract("Fan", "FixedUpdate", "System.Void", false),
        new PatchMethodContract("BlockEdit_CustomLight", "Awake", "System.Void", false),
        new PatchMethodContract("BlockProperties", "RegisterYannicBatching", "System.Void", false),
        new PatchMethodContract("FadeGhostModel", "DoSetup", "System.Void", false),
        new PatchMethodContract("FadeGhostModel", "Update", "System.Void", false),
        new PatchMethodContract("FakeRagdollManagerOnline", "DoSetup", "System.Void", false),
        new PatchMethodContract("FakeRagdollManagerOnline", "Update", "System.Void", false),
        new PatchMethodContract("GeneralParticles", "Awake", "System.Void", false),
        new PatchMethodContract("GeneralParticles", "Update", "System.Void", false),
        new PatchMethodContract("Ghost_AnimateWheel_v16", "Update", "System.Void", false),
        new PatchMethodContract("HXVolumetricListenToSettings", "Start", "System.Void", false),
        new PatchMethodContract("HXVolumetricListenToSettings", "Update", "System.Void", false),
        new PatchMethodContract("LampBrightness", "Awake", "System.Void", false),
        new PatchMethodContract("LampBrightness", "SkyboxChanged", "System.Void", false),
        new PatchMethodContract("LightLOD", "SetVolumetricsEnabledDisabled", "System.Void", false),
        new PatchMethodContract("LightLOD", "Update", "System.Void", false),
        new PatchMethodContract("LogicScript_DynamicLight", "DrawBlock", "System.Void", false),
        new PatchMethodContract("LogicScript_DynamicLight", "EarlyResolveInputs_ActiveAndGameplay", "System.Void", false, "System.Int32"),
        new PatchMethodContract("LogicScript_DynamicLight", "Restart", "System.Void", false),
        new PatchMethodContract("NetworkedZeepkistGhost", "UpdateGhostModel", "System.Void", false),
        new PatchMethodContract("SetupCar", "DoCarSetup", "System.Void", false, "System.Int32", "UnityEngine.Rect"),
        new PatchMethodContract("SetupCar", "DoCarSetupSingleplayer", "System.Void", false),
        new PatchMethodContract("SetupGame", "EndStart", "System.Void", false),
        new PatchMethodContract("SetupModelCar", "DoCarSetup", "System.Void", false, "CosmeticsV16", "System.Boolean", "System.Boolean", "System.Boolean"),
        new PatchMethodContract("SkyboxManager", "SetRealtimeReflectionProbePosition", "System.Void", false, "UnityEngine.Vector3"),
        new PatchMethodContract("SkyboxManager", "SetToSkybox", "System.Void", false, "System.Int32", "System.Boolean", "SkyboxCreator_DataObject", "System.Boolean", "System.Boolean"),
        new PatchMethodContract("StaticMeshCombiner", "CombineBlockMeshes", "System.Void", true, "System.Collections.Generic.List`1<UnityEngine.MeshFilter>", "UnityEngine.Vector3"),
        new PatchMethodContract("UnityParticleCustomEmitter", "SetEmitting", "System.Void", false, "System.Boolean"),
        new PatchMethodContract("UnityParticleCustomEmitter", "Start", "System.Void", false),
        new PatchMethodContract("UnityParticlesBridge", "Start", "System.Void", false),
    };

    public static readonly PatchFieldContract[] Fields =
    {
        new PatchFieldContract("LoadIntroScene2", "asyncLoad", "UnityEngine.AsyncOperation"),
        new PatchFieldContract("GameLoader", "StartGame", "PressAnyKeyToStartGame"),
        new PatchFieldContract("StaticMeshCombiner", "forbiddenMaterials", "System.Collections.Generic.HashSet`1<UnityEngine.Material>"),
        new PatchFieldContract("BlockProperties", "optionalCustomLOD", "CustomLOD"),
        new PatchFieldContract("GameMaster", "allBlockPropertiesInThisLevel", "System.Collections.Generic.List`1<BlockProperties>"),
        new PatchFieldContract("CustomLOD", "boundingbox", "UnityEngine.Bounds"),
        new PatchFieldContract("CustomLOD", "dynamic", "System.Boolean"),
        new PatchFieldContract("CustomLOD", "onlyDoShadows", "System.Boolean"),
        new PatchFieldContract("ThumbnailManager", "LevelThumbnailCache", "System.Collections.Generic.Dictionary`2<System.String,ThumbnailManager+CachedThumbnail>") { RuntimeOnly = true },
        new PatchFieldContract("ThumbnailManager", "WorkshopThumbnailCache", "System.Collections.Generic.Dictionary`2<System.UInt64,ThumbnailManager+CachedThumbnail>") { RuntimeOnly = true },
        new PatchFieldContract("ThumbnailManager", "thumbnailBytesInUse", "System.Int64") { RuntimeOnly = true },
        new PatchFieldContract("ThumbnailManager+CachedThumbnail", "texture", "UnityEngine.Texture2D") { RuntimeOnly = true },
        new PatchFieldContract("ThumbnailManager+CachedThumbnail", "bytes", "System.Int32") { RuntimeOnly = true },
        new PatchFieldContract("ThumbnailManager+CachedThumbnail", "lastUsedTick", "System.Int64") { RuntimeOnly = true },
        new PatchFieldContract("GeneralParticles", "particlesPool", "System.Collections.Generic.List`1<ParticleBase>"),
        new PatchFieldContract("GeneralParticles", "particlePrefabs", "System.Collections.Generic.List`1<ParticleBase>"),
        new PatchFieldContract("LODManager", "CurrentLOD", "System.Int32"),
        new PatchFieldContract("LODManager", "iterations", "System.Int32"),
        new PatchFieldContract("LODManager", "firstTime", "System.Boolean"),
        new PatchFieldContract("LODManager", "triangleIndexCounts", "System.Collections.Generic.Dictionary`2<UnityEngine.Mesh,System.Int32>"),
        new PatchFieldContract("LODManager", "viewerPositions", "System.Collections.Generic.List`1<UnityEngine.Vector3>"),
        new PatchFieldContract("CheckpointGlowController", "baseMaterial", "UnityEngine.Material"),
        new PatchFieldContract("CheckpointGlowController", "alteredMaterial", "UnityEngine.Material"),
        new PatchFieldContract("ParticleBase", "rend", "UnityEngine.MeshRenderer"),
        new PatchFieldContract("ParticleBase", "trail", "UnityEngine.TrailRenderer"),
        new PatchFieldContract("FadeGhostModel", "localMaterial", "UnityEngine.Material"),
        new PatchFieldContract("GeneralParticles", "freeParticles", "System.Collections.Generic.List`1<System.Int32>"),
        new PatchFieldContract("GeneralParticles", "isPopulatingPool", "System.Boolean"),
        new PatchFieldContract("GeneralParticles", "particleGameObject", "UnityEngine.GameObject"),
        new PatchFieldContract("GeneralParticles", "populatingPoolCurrentI", "System.Int32"),
        new PatchFieldContract("GeneralParticles", "previousPosition", "UnityEngine.Vector3"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "hit", "UnityEngine.RaycastHit"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "isGrounded", "System.Boolean"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "originalPositionDistance", "System.Single"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "physicsScene", "UnityEngine.PhysicsScene"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "posX", "System.Single"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "posZ", "System.Single"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "previousPowerup", "System.Byte"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "rotation", "UnityEngine.Vector3"),
        new PatchFieldContract("Ghost_AnimateWheel_v16", "rps", "System.Single"),
        new PatchFieldContract("LightLOD", "checkForDistance", "System.Boolean"),
        new PatchFieldContract("LightLOD", "doThisLight", "System.Boolean"),
        new PatchFieldContract("LightLOD", "overrideUpdateThisRound", "System.Boolean"),
        new PatchFieldContract("LightLOD", "previousDistance", "System.Single"),
        new PatchFieldContract("LightLOD", "turnOffDistance", "System.Single"),
        new PatchFieldContract("LODManager", "SceneLODs", "System.Collections.Generic.List`1<CustomLOD>"),
        new PatchFieldContract("LogicScript_Base", "newInputState", "System.Collections.Generic.List`1<System.Int64>"),
        new PatchFieldContract("NetworkedZeepkistGhost", "ghostFader", "FadeGhostModel"),
        new PatchFieldContract("SkyboxManager", "isSplitscreen", "System.Boolean"),
        new PatchFieldContract("SkyboxManager", "needNewCubemap", "System.Boolean"),
        new PatchFieldContract("SkyboxManager", "reflectionProbe_realTime", "UnityEngine.ReflectionProbe"),
        new PatchFieldContract("WorkshopManager", "WorkshopInfoDictionary", "System.Collections.Generic.Dictionary`2<System.UInt64,WorkshopManager+WorkshopItemInfo>"),
    };
}

internal sealed class PatchMethodContract
{
    public PatchMethodContract(string typeName, string name, string returnType, bool isStatic, params string[] arguments)
    { TypeName = typeName; Name = name; ReturnType = returnType; IsStatic = isStatic; Arguments = arguments; }
    public string TypeName { get; }
    public string Name { get; }
    public string ReturnType { get; }
    public bool IsStatic { get; }
    public string[] Arguments { get; }
    public bool RuntimeOnly { get; set; }
    public string AssemblyName { get; set; } = "Zeepkist";
}

internal sealed class PatchFieldContract
{
    public PatchFieldContract(string typeName, string name, string fieldType)
    { TypeName = typeName; Name = name; FieldType = fieldType; }
    public string TypeName { get; }
    public string Name { get; }
    public string FieldType { get; }
    public string AssemblyName { get; set; } = "Zeepkist";
    public bool RuntimeOnly { get; set; }
}
