using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;
using Object = UnityEngine.Object;
using Debug = UnityEngine.Debug;

// Batch Editor play mode. No Zeepkist process, installation, or game assets required.
public static class ReflectionRenderRegression
{
    private static IEnumerator _tests;
    private static AssetBundle _bundle;
    private static readonly List<Object> Owned = new List<Object>();
    private static int _checks, _exit;
    private static readonly Stopwatch Timeout = new Stopwatch();
    private static readonly BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    public static void Begin(string path)
    {
        _bundle = AssetBundle.LoadFromFile(path);
        if (_bundle == null) throw new InvalidOperationException("Fixture bundle missing.");
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        _tests = Run(); Timeout.Restart();
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += ModeChanged;
        EditorApplication.EnterPlaymode();
    }
    private static void ModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode)
        {
            EditorApplication.playModeStateChanged -= ModeChanged;
            EditorApplication.Exit(_exit);
        }
    }
    private static void Tick()
    {
        if (!EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode != EditorApplication.isPlaying) return;
        try
        {
            if (Timeout.Elapsed.TotalSeconds > 180) throw new TimeoutException("Reflection fixtures exceeded 180 seconds.");
            if (_tests.MoveNext()) return;
            Debug.Log("Reflection render regressions passed: " + _checks + " checks; Unity=" + Application.unityVersion + "; GPU=" + SystemInfo.graphicsDeviceName);
            Finish(0);
        }
        catch (Exception exception) { Debug.LogException(exception); Finish(1); }
    }
    private static void Finish(int code)
    {
        _exit = code; EditorApplication.update -= Tick;
        PerformanceRuntime.Options.EnablePlanarReflections = false;
        PlanarReflectionRuntime.Shutdown(); AutomaticPlanarDiscovery.Reset(); PlayerManager.Instance = null;
        foreach (var item in Owned) if (item != null) Object.Destroy(item);
        Owned.Clear(); _bundle.Unload(true);
        EditorApplication.ExitPlaymode();
    }
    private static T Own<T>(T item) where T : Object { Owned.Add(item); return item; }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException("Reflection fixture: " + message); _checks++; }
    private static void Set(string field, object value) => typeof(PlanarReflectionRuntime).GetField(field, PrivateStatic).SetValue(null, value);
    private static T Get<T>(string field) => (T)typeof(PlanarReflectionRuntime).GetField(field, PrivateStatic).GetValue(null);
    private static Material SupplyShaders()
    {
        var material = new Material(_bundle.LoadAsset<Shader>("Assets/PlanarComposite.shader"));
        Set("_material", material);
        Set("_hybridShader", _bundle.LoadAsset<Shader>("Assets/Vendor/ScreenSpaceReflections.shader"));
        return material;
    }
    private static RenderTexture Target(int depth = 0)
    {
        var target = Own(new RenderTexture(64, 64, depth, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear));
        Check(target.Create(), "HDR target creation"); return target;
    }
    private static Texture2D Constant(Color color, bool mips = false)
    {
        var texture = Own(new Texture2D(64, 64, TextureFormat.RGBAFloat, mips, true) { filterMode = FilterMode.Point });
        texture.SetPixels(Enumerable.Repeat(color, 4096).ToArray()); texture.Apply(mips, false); return texture;
    }
    private static Color Pixel(RenderTexture target)
    {
        var previous = RenderTexture.active; RenderTexture.active = target;
        var pixels = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
        pixels.ReadPixels(new Rect(32, 32, 1, 1), 0, 0); pixels.Apply(); Color color = pixels.GetPixel(0, 0);
        Object.Destroy(pixels); RenderTexture.active = previous; return color;
    }
    private static bool Near(Color first, Color second, float tolerance = 0.025f) =>
        Mathf.Abs(first.r - second.r) <= tolerance && Mathf.Abs(first.g - second.g) <= tolerance &&
        Mathf.Abs(first.b - second.b) <= tolerance && Mathf.Abs(first.a - second.a) <= tolerance;
    private static Mesh Triangle()
    {
        var mesh = Own(new Mesh()); mesh.vertices = new[] { new Vector3(-1,-1,0), new Vector3(-1,3,0), new Vector3(3,-1,0) };
        mesh.triangles = new[] { 0,1,2 }; return mesh;
    }
    private static Color Compose(Material material, Texture source, RenderTexture result, bool hybrid, Mesh triangle)
    {
        if (!hybrid) Graphics.Blit(source, result, material, 1);
        else
        {
            var commands = new CommandBuffer(); commands.SetRenderTarget(result); commands.ClearRenderTarget(false, true, Color.clear);
            commands.SetGlobalTexture("_MainTex", source); commands.DrawMesh(triangle, Matrix4x4.identity, material, 0, 3);
            Graphics.ExecuteCommandBuffer(commands); commands.Dispose();
        }
        return Pixel(result);
    }
    private static void ValidatePixels()
    {
        var planar = Own(new Material(_bundle.LoadAsset<Shader>("Assets/PlanarComposite.shader")));
        var hybrid = Own(new Material(_bundle.LoadAsset<Shader>("Assets/Vendor/ScreenSpaceReflections.shader")));
        var output = Target(); var triangle = Triangle();
        var source = Constant(new Color(0.6f,0.7f,0.8f,0.37f)); var probes = Constant(new Color(0.1f,0.1f,0.1f,1));
        Shader.SetGlobalTexture("_CameraDepthTexture", Constant(new Color(0.5f,0,0,0)));
        Shader.SetGlobalVector("_ZBufferParams", new Vector4(0,2,0,2));
        Shader.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
        Shader.SetGlobalTexture("_CameraReflectionsTexture", probes);
        Shader.SetGlobalTexture("_CameraGBufferTexture0", Constant(new Color(0.2f,0.3f,0.4f,1)));
        var smooth = Constant(Color.white);
        Shader.SetGlobalTexture("_CameraGBufferTexture1", smooth);
        Shader.SetGlobalTexture("_CameraGBufferTexture2", Constant(new Color(0.5f,0.5f,1,1)));
        Shader.SetGlobalTexture("_OptikistPlanarTexture", Constant(new Color(4,0,0,1)));
        Shader.SetGlobalTexture("_OptikistPlanarMask", Constant(Color.white));
        Shader.SetGlobalVector("_OptikistPlanarNormal", new Vector4(0,0,1,0));
        var fixedUv = Matrix4x4.zero; fixedUv.m33 = 1;
        Shader.SetGlobalMatrix("_OptikistPlanarViewProjection", fixedUv);
        Shader.SetGlobalFloat("_OptikistPlanarMaxMip", 0);
        var inverse = Matrix4x4.identity; inverse.m22 = -1;
        planar.SetMatrix("_OptikistInverseViewProjection", inverse);
        hybrid.SetMatrix("_InverseProjectionMatrix", inverse); hybrid.SetMatrix("_InverseViewMatrix", Matrix4x4.identity);
        hybrid.SetVector("_Params", new Vector4(0,0,80,1));
        hybrid.SetTexture("_Resolve", Constant(new Color(0,0,4,0)));
        Shader.SetGlobalFloat("_OptikistPlanarReady", 0);
        var original = Compose(planar, source, output, false, triangle);
        Check(Near(original, new Color(0.6f,0.7f,0.8f,0.37f)), "disabled compositor preserves color/alpha: " + original);
        Shader.SetGlobalFloat("_OptikistPlanarReady", 1);
        var reflected = Compose(planar, source, output, false, triangle);
        Check(reflected.r > 1 && reflected.g < 0.7f && reflected.b < 0.8f, "HDR planar radiance replaces probes");
        Check(Mathf.Abs(reflected.a - 0.37f) < 0.002f, "alpha preserved");
        var combined = Compose(hybrid, source, output, true, triangle);
        Check(Near(combined, reflected), "hybrid combines planar/SSR/probes once: " + combined + " / " + reflected);
        var emission = Compose(planar, Constant(new Color(0.6f,2.7f,0.8f,0.37f)), output, false, triangle);
        Check(Mathf.Abs(emission.g - reflected.g - 2) < 0.025f, "diffuse/emission preserved");
        Shader.SetGlobalTexture("_OptikistPlanarMask", Constant(Color.clear));
        Check(Near(Compose(planar, source, output, false, triangle), original), "outside mask preserves native output");
        var ssrOnly = Compose(hybrid, source, output, true, triangle);
        Check(ssrOnly.b > ssrOnly.r, "outside planar mask retains SSR");
        Shader.SetGlobalTexture("_OptikistPlanarMask", Constant(Color.white));
        Shader.SetGlobalTexture("_CameraGBufferTexture2", Constant(new Color(0.5f,0.5f,0,1)));
        Check(Near(Compose(planar, source, output, false, triangle), original), "opposite normals retain cubemaps");
        Shader.SetGlobalTexture("_CameraGBufferTexture2", Constant(new Color(0.5f,0.5f,1,1)));
        var filtered = Constant(new Color(4,0,0,1), true);
        for (int level = 1; level < filtered.mipmapCount; level++)
            filtered.SetPixels(Enumerable.Repeat(new Color(0,0,4,1), Math.Max(1,64 >> level) * Math.Max(1,64 >> level)).ToArray(), level);
        filtered.Apply(false, false); Shader.SetGlobalTexture("_OptikistPlanarTexture", filtered);
        Shader.SetGlobalFloat("_OptikistPlanarMaxMip", filtered.mipmapCount - 1);
        var sharp = Compose(planar, source, output, false, triangle);
        Shader.SetGlobalTexture("_CameraGBufferTexture1", Constant(new Color(1,1,1,0)));
        var rough = Compose(planar, source, output, false, triangle);
        Check(sharp.r > sharp.b && rough.b > rough.r, "roughness selects filtered radiance");
        Shader.SetGlobalTexture("_CameraGBufferTexture1", Constant(new Color(0.04f,0.04f,0.04f,1)));
        Shader.SetGlobalFloat("_OptikistPlanarMaxMip", 0);
        var dielectric = Compose(planar, source, output, false, triangle);
        Check(dielectric.r < sharp.r, "material specular color controls reflection");
        Shader.SetGlobalVector("_WorldSpaceCameraPos", new Vector4(100,0,-0.4f,0));
        var grazing = Compose(planar, source, output, false, triangle);
        Check(grazing.r > dielectric.r, "Fresnel increases grazing reflection");
        Shader.SetGlobalFloat("_OptikistPlanarReady", 0);
    }
    private static Mesh Cube(Vector3 offset)
    {
        var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var mesh = Own(Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh)); Object.Destroy(primitive);
        mesh.vertices = mesh.vertices.Select(vertex => vertex + offset).ToArray(); mesh.RecalculateBounds(); return mesh;
    }
    private static void ValidateGeometry()
    {
        var offset = new Vector3(3,1,-2); var cube = Cube(offset);
        // Tilt local faces before nonuniform object scaling. Rotation-only normal transforms now fail perpendicularity checks.
        var localRotation=Quaternion.Euler(11,17,23);
        cube.vertices=cube.vertices.Select(vertex=>localRotation*(vertex-offset)+offset).ToArray(); cube.RecalculateBounds();
        var values = cube.vertices.Select(v => new NumericVector(v.x,v.y,v.z)).ToArray();
        var faces = PlanarMeshGeometry.Build(values, new[] { cube.triangles });
        Check(faces.Length == 6, "cube discovers six independent planes");
        var selected = Own(new Mesh()); selected.vertices = cube.vertices; selected.subMeshCount = faces.Length;
        for (int i=0;i<faces.Length;i++) selected.SetTriangles(faces[i].Indices,i);
        var matrix = Matrix4x4.TRS(new Vector3(-3,2,1), Quaternion.Euler(17,31,12), new Vector3(2,0.7f,1.3f));
        var output = Target(24); var depth = Own(new Material(Shader.Find("Hidden/Optikist/FixtureDepth")));
        var mask = Own(new Material(_bundle.LoadAsset<Shader>("Assets/PlanarComposite.shader")));
        mask.SetFloat("_OptikistSurfaceStrength",1); mask.SetFloat("_OptikistMinimumSmoothness",0.9f);
        Shader.SetGlobalTexture("_CameraGBufferTexture1", Constant(Color.white));
        var camera = Own(new GameObject("Geometry Fixture Camera")).AddComponent<Camera>(); camera.enabled=false;
        camera.orthographic=true; camera.orthographicSize=2; camera.nearClipPlane=0.1f; camera.farClipPlane=20;
        foreach (var face in faces)
        {
            var point = new Vector3(face.Point.X,face.Point.Y,face.Point.Z); var normal = new Vector3(face.Normal.X,face.Normal.Y,face.Normal.Z);
            Check(PlanarReflectionMath.WorldPlane(matrix,point,normal,out var plane), "offset scaled plane valid");
            var worldNormal = new Vector3(plane.x,plane.y,plane.z);
            var tangent = Vector3.Cross(normal,Mathf.Abs(normal.y)<0.9f?Vector3.up:Vector3.right);
            Check(Mathf.Abs(Vector3.Dot(worldNormal,matrix.MultiplyVector(tangent))) < 0.00001f, "inverse transpose preserves perpendicularity");
            var vertices=cube.vertices; var localCenter=Vector3.zero;
            var faceVertices=face.Indices.Distinct().ToArray(); foreach(int index in faceVertices) localCenter+=vertices[index]; localCenter/=faceVertices.Length;
            var center=matrix.MultiplyPoint(localCenter); camera.transform.position=center+worldNormal*5;
            camera.transform.LookAt(center,Mathf.Abs(worldNormal.y)<0.9f?Vector3.up:Vector3.right);
            mask.SetVector("_OptikistSurfacePlane",plane);
            var commands=new CommandBuffer(); commands.SetRenderTarget(output); commands.ClearRenderTarget(true,true,Color.clear);
            commands.SetViewProjectionMatrices(camera.worldToCameraMatrix,camera.projectionMatrix);
            commands.DrawMesh(cube,matrix,depth); commands.DrawMesh(selected,matrix,mask,Array.IndexOf(faces,face),0);
            Graphics.ExecuteCommandBuffer(commands); commands.Dispose();
            Check(Pixel(output).r>0.9f,"selected cube face masks offset pivot under nonuniform scale: " + Pixel(output) + "; point=" + point + "; normal=" + normal);
        }
        Check(!PlanarReflectionMath.WorldPlane(Matrix4x4.zero,offset,Vector3.up,out _),"singular transform rejected");
        Check(!PlanarReflectionMath.WorldPlane(Matrix4x4.identity,new Vector3(float.NaN,0,0),Vector3.up,out _),"nonfinite plane rejected");
    }
    private static IEnumerator Run()
    {
        ValidatePixels(); ValidateGeometry();
        yield return null; // Let temporary primitives retire before native camera captures.
        var owner=Own(new GameObject("Runtime Fixture")); var master=owner.AddComponent<GameMaster>();
        var camera=Own(new GameObject("Runtime Fixture Camera")).AddComponent<Camera>();
        camera.enabled=false; camera.renderingPath=RenderingPath.DeferredShading; camera.allowHDR=true;
        camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(3,0,0,1);
        camera.transform.position=new Vector3(0,0,-4); camera.transform.LookAt(Vector3.zero); camera.targetTexture=Target(24);
        PlayerManager.Instance=new PlayerManager { cameraPlayer1=camera,currentMaster=master };
        var block=Own(new GameObject("Reflective Cube")); var properties=block.AddComponent<ReflectionFixtureBlock>();
        master.allBlockPropertiesInThisLevel.Add(properties);
        var renderer=block.AddComponent<MeshRenderer>(); var filter=block.AddComponent<MeshFilter>(); filter.sharedMesh=Cube(Vector3.zero);
        var material=Own(new Material(Shader.Find("Standard"))); material.SetFloat("_Glossiness",1); material.SetFloat("_Metallic",1);
        renderer.sharedMaterial=material; PlanarReflectionRuntime.Initialize(); PerformanceRuntime.Options.EnablePlanarReflections=true;
        // Bundle lookup next to fixture assembly intentionally fails. Explicit failure, no published capture.
        camera.Render();
        Check(PlanarReflectionRuntime.FallbackReason==ReflectionFallbackReason.MissingBundle,"absent bundle reports fallback");
        Check(Get<RenderTexture>("_texture")==null,"absent bundle allocates no capture");
        PlanarReflectionRuntime.Reset(); SupplyShaders(); camera.renderingPath=RenderingPath.Forward;
        camera.Render(); Check(PlanarReflectionRuntime.FallbackReason==ReflectionFallbackReason.UnsupportedCamera,"forward camera keeps cubemaps");
        camera.renderingPath=RenderingPath.DeferredShading; camera.Render();
        Check(PlanarReflectionRuntime.FallbackReason==ReflectionFallbackReason.NoSurfaces,"empty registry reports no eligible surfaces");
        var watch=Stopwatch.StartNew();
        while (AutomaticPlanarDiscovery.Count==0 && watch.Elapsed.TotalSeconds<10) { AutomaticPlanarDiscovery.Tick(); yield return null; }
        Check(AutomaticPlanarDiscovery.Count==6,"automatic discovery uses real readable cube");
        var planes=GeometryUtility.CalculateFrustumPlanes(camera); var candidates=new List<PlanarCandidate>();
        AutomaticPlanarDiscovery.Collect(camera,planes,candidates);
        Check(candidates.Count<=16 && candidates.Count>0,"automatic visible candidates capped at16");
        yield return null; camera.Render();
        Check(PlanarReflectionRuntime.Captures>0 && Get<RenderTexture>("_texture")!=null,"automatic surface produces native camera capture");
        Check(Pixel(Get<RenderTexture>("_texture")).r>1,"native planar capture retains HDR radiance");
        Check(PlanarReflectionRuntime.EligibleSurfaces>0 && PlanarReflectionRuntime.SelectedName!="none","selected surface reports actual eligibility");
        int captures=PlanarReflectionRuntime.Captures; camera.Render();
        Check(PlanarReflectionRuntime.Captures==captures,"duplicate render cannot bypass capture limit");
        ReflectionNativeSsrRegression.Run(camera,_bundle.LoadAsset<Shader>("Assets/Vendor/ScreenSpaceReflections.shader"));
        // Mutating source mesh requires explicit notification; ownership and automatic registry recover independently.
        var mesh=filter.sharedMesh; PlanarReflectionGeometryApi.Invalidate(mesh);
        Check(AutomaticPlanarDiscovery.Count==0,"geometry invalidation removes old groups");
        Check(Shader.GetGlobalFloat("_OptikistPlanarReady")==0 && PlanarReflectionRuntime.SelectedName=="none","geometry invalidation immediately clears queued capture");
        yield return null; camera.Render(); Check(PlanarReflectionRuntime.FallbackReason==ReflectionFallbackReason.NoSurfaces && PlanarReflectionRuntime.SelectedName=="none","invalidated groups never render stale mask or selection");
        material.SetFloat("_Glossiness",0.89f); AutomaticPlanarDiscovery.Tick();
        Check(AutomaticPlanarDiscovery.Count==0,"effective smoothness below0.9 stays on native reflections");
        material.SetFloat("_Glossiness",1); material.EnableKeyword("_ALPHABLEND_ON"); AutomaticPlanarDiscovery.Tick();
        Check(AutomaticPlanarDiscovery.Count==0,"transparent material stays on native reflections");
        material.DisableKeyword("_ALPHABLEND_ON"); var standard=material.shader; material.shader=Shader.Find("Unlit/Color"); AutomaticPlanarDiscovery.Tick();
        Check(AutomaticPlanarDiscovery.Count==0,"unsupported shader stays on native reflections");
        material.shader=standard; var unreadable=Cube(Vector3.zero); unreadable.UploadMeshData(true); filter.sharedMesh=unreadable;
        AutomaticPlanarDiscovery.Tick(); Check(AutomaticPlanarDiscovery.Count==0,"unreadable mesh stays on native reflections");
        filter.sharedMesh=mesh;
        for(int toggle=0;toggle<3;toggle++)
        {
            double lastCapture=Get<double>("_lastCapture");
            PerformanceRuntime.Options.EnablePlanarReflections=false; camera.Render(); PlanarReflectionRuntime.Reset(); AutomaticPlanarDiscovery.Reset();
            Check(Get<double>("_lastCapture")==lastCapture,"toggles preserve global capture budget");
            Check(camera.GetCommandBuffers(CameraEvent.BeforeForwardAlpha).Length==0 && camera.GetCommandBuffers(CameraEvent.AfterImageEffectsOpaque).Length==0,"disable detaches both command buffers");
            Check(Get<RenderTexture>("_texture")==null && Get<RenderTexture>("_mask")==null && Shader.GetGlobalFloat("_OptikistPlanarReady")==0,"disable clears owned targets and global readiness");
            yield return null; PerformanceRuntime.Options.EnablePlanarReflections=true; SupplyShaders();
        }
        // Scene unload follows same reset path; destroyed renderers never survive registry cleanup.
        Object.Destroy(block); yield return null; AutomaticPlanarDiscovery.Reset(); PlanarReflectionRuntime.Reset();
        Check(AutomaticPlanarDiscovery.Count==0 && PlanarReflectionRuntime.SelectedName=="none","scene cleanup clears geometry and selected capture");
        PlanarReflectionRuntime.Shutdown();
    }
}
