using System;
using System.Collections.Generic;
using UnityEngine;
using ZeepCentraal.Optikist;

public static class GameCameraSelectionHarness
{
    public static void Validate()
    {
        // Unity editor refuses additive scenes alongside an untitled scene.
        // Give only this generated fixture scene a unique temporary asset path.
        string fixtureScenePath = null;
        var fixtureScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(fixtureScene.path))
        {
            fixtureScenePath = "Assets/GateAIsolation-" + Guid.NewGuid().ToString("N") + ".unity";
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(fixtureScene, fixtureScenePath))
                throw new Exception("Cannot prepare additive isolation fixture scene.");
        }
        var firstObject = new GameObject("Selection gameplay");
        var secondObject = new GameObject("Selection photo");
        var first = firstObject.AddComponent<Camera>();
        var second = secondObject.AddComponent<Camera>();
        var target = new RenderTexture(64, 64, 24);
        try
        {
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Gameplay);
            Check(second, second, true, 1, true, false, UpscalingCameraRole.Photomode);
            Check(first, second, true, 1, true, false, UpscalingCameraRole.Unsupported);
            Check(first, first, true, 1, false, true, UpscalingCameraRole.EditorPlaytest);
            Check(first, first, true, 1, true, true, UpscalingCameraRole.Photomode);
            Check(first, first, false, 1, false, false, UpscalingCameraRole.Unsupported);
            foreach (int count in new[] { -1, 0, 2, 3, 4 })
                Check(first, first, true, count, false, false, UpscalingCameraRole.Unsupported);
            Check(null, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            Check(first, null, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.enabled = false;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.enabled = true;
            firstObject.SetActive(false);
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            firstObject.SetActive(true);
            first.targetTexture = target;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.targetTexture = null;
            first.rect = new Rect(0, 0, .5f, 1);
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.rect = new Rect(0, 0, 1, 1);
            first.cameraType = CameraType.Reflection;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Unsupported);
            first.cameraType = CameraType.Game;
            Check(first, first, true, 1, false, false, UpscalingCameraRole.Gameplay);
            ValidateEffectOrdering(first, second);
            ValidateUi(first, second);
            second.enabled = false;
            ValidateUiLease(first);
            ValidatePresentationDestination(first);
            Debug.Log($"Upscaling harness game-camera-selection gate PASSED: {SystemInfo.graphicsDeviceType}.");
        }
        finally
        {
            first.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(firstObject);
            UnityEngine.Object.DestroyImmediate(secondObject);
            if (fixtureScenePath != null) UnityEditor.AssetDatabase.DeleteAsset(fixtureScenePath);
        }
    }

    private static void ValidateUi(Camera scene, Camera ui)
    {
        var canvas = new GameObject("Screen UI routing", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
        try
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            RequireUi(scene, canvas, true);
            canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = scene;
            RequireUi(scene, canvas, true);
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            RequireUi(scene, canvas, false);
            canvas.worldCamera = ui; ui.depth = scene.depth + 1; ui.clearFlags = CameraClearFlags.Depth;
            RequireUi(scene, canvas, true);
            ui.clearFlags = CameraClearFlags.SolidColor;
            RequireUi(scene, canvas, false);
            ui.clearFlags = CameraClearFlags.Depth; ui.depth = scene.depth - 1;
            RequireUi(scene, canvas, false);
            canvas.enabled = false;
            RequireUi(scene, canvas, true);
            if (canvas.worldCamera != ui || canvas.renderMode != RenderMode.ScreenSpaceCamera || ui.depth != scene.depth - 1)
                throw new Exception("UI guard changed routing.");
            Debug.Log("UI routing guard PASSED: overlay, world-space scene text, same-camera rejection, full-resolution UI camera ordering, read-only fallback.");
        }
        finally { UnityEngine.Object.DestroyImmediate(canvas.gameObject); }
    }
    private static void ValidateUiLease(Camera scene)
    {
        var owned = new List<UnityEngine.Object>();
        CompositionUiFixture.CreateUi(scene, owned, out var expected);
        var canvas = ((GameObject)owned[0]).GetComponent<Canvas>();
        var child = canvas.GetComponentInChildren<UnityEngine.UI.RawImage>().gameObject;
        // Reproduce the game's mixed Default-layer canvas, not a pre-isolated UI layer.
        canvas.gameObject.layer = 0; child.layer = 0;
        // The shipped 3D Canvas contains dormant cosmetic preview models/physics.
        var preview = GameObject.CreatePrimitive(PrimitiveType.Cube);
        preview.name = "Mixed-hierarchy preview model";
        preview.transform.SetParent(canvas.transform, false);
        preview.transform.position = new Vector3(10000, 10000, 10000);
        preview.layer = 0;
        var previewCollider = preview.GetComponent<BoxCollider>();
        var dormant = new GameObject("Dormant preview collider", typeof(SphereCollider));
        dormant.transform.SetParent(canvas.transform, false); dormant.layer = 9; dormant.SetActive(false);
        int mask = scene.cullingMask;
        var oldTarget = scene.targetTexture;
        var oldClear = scene.clearFlags;
        var oldColour = scene.backgroundColor;
        var oldPath = scene.renderingPath;
        UpscalingUiCameraLease lease = null;
        GameObject added = null, conflict = null;
        try
        {
            scene.clearFlags = CameraClearFlags.SolidColor; scene.backgroundColor = Color.magenta;
            scene.renderingPath = RenderingPath.DeferredShading;
            lease = new UpscalingUiCameraLease(scene, new[] { canvas });
            if (lease.Camera.renderingPath != RenderingPath.Forward || scene.renderingPath != RenderingPath.DeferredShading)
                throw new Exception("UI inherited deferred rendering or changed the scene renderer.");
            if (preview.layer != 0 || dormant.layer != 9 || !previewCollider.enabled ||
                (scene.cullingMask & 1) == 0 || (lease.Camera.cullingMask & 1) != 0)
                throw new Exception("Mixed hierarchy changed model/physics rendering layers.");
            if (canvas.worldCamera != lease.Camera || canvas.renderMode != RenderMode.ScreenSpaceCamera || canvas.planeDistance != 1 ||
                canvas.gameObject.layer == 0 || child.layer != canvas.gameObject.layer || (scene.cullingMask & (1 << child.layer)) != 0)
                throw new Exception("UI lease failed ownership or changed canvas semantics.");
            foreach (int width in new[] { 128, 192, 96 })
            {
                var low = new RenderTexture(width / 2, 48, 24);
                var full = new RenderTexture(width, 96, 24);
                low.Create(); full.Create();
                try
                {
                    scene.targetTexture = low; scene.Render();
                    // UI is excluded from the low-resolution scene.
                    var lowPixels = ReadUi(low);
                    foreach (var pixel in lowPixels)
                        if (pixel.r < .95f || pixel.b < .95f || pixel.g > .05f) throw new Exception("UI leaked into low-resolution scene.");
                    scene.targetTexture = null;
                    lease.Refresh(); lease.Camera.targetTexture = full;
                    if (lease.Camera.renderingPath != RenderingPath.Forward || scene.renderingPath != RenderingPath.DeferredShading)
                        throw new Exception("UI refresh inherited the scene G-buffer path.");
                    Graphics.Blit(low, full);
                    var before = ReadUi(full);
                    Canvas.ForceUpdateCanvases(); lease.Camera.Render();
                    var after = ReadUi(full);
                    for (int y = 0; y < 96; y++) for (int x = 0; x < width; x++)
                    {
                        bool inside = x >= 8 && x < 24 && y >= 8 && y < 24;
                        var want = inside ? expected[(y - 8) * 16 + x - 8] : before[y * width + x];
                        var got = after[y * width + x];
                        for (int c = 0; c < 3; c++) if (Mathf.Abs(want[c] - got[c]) > .02f)
                            throw new Exception($"Leased UI pixel mismatch at {x},{y}, width={width}: {got} != {want}");
                    }
                }
                finally { scene.targetTexture = null; lease.Camera.targetTexture = null; low.Release(); full.Release(); UnityEngine.Object.DestroyImmediate(low); UnityEngine.Object.DestroyImmediate(full); }
            }
            added = new GameObject("Dynamic UI child", typeof(RectTransform), typeof(CanvasRenderer));
            for (int repeat = 0; repeat < 100; repeat++) lease.Refresh();
            if (lease.ConfigurationCopies != 1) throw new Exception("Stable UI refresh recopied scene render configuration.");
            float oldFov = scene.fieldOfView;
            scene.fieldOfView = oldFov + 7; lease.Refresh();
            if (lease.Camera.fieldOfView != scene.fieldOfView || lease.Camera.projectionMatrix != scene.projectionMatrix)
                throw new Exception("UI lens did not follow scene changes.");
            scene.fieldOfView = oldFov; lease.Refresh();
            lease.Camera.renderingPath = RenderingPath.DeferredShading;
            bool foreignConfigurationRejected = false;
            try { lease.Refresh(); } catch (NotSupportedException) { foreignConfigurationRejected = true; }
            lease.Camera.renderingPath = RenderingPath.Forward;
            if (!foreignConfigurationRejected) throw new Exception("Foreign UI rendering configuration accepted.");
            Debug.Log("UI steady configuration PASSED: 100 refreshes, one configuration copy, lens changes and foreign-path rejection.");
            ValidateSceneTraversal(lease, child.layer);
            added.layer = 2; added.transform.SetParent(canvas.transform, false); lease.Refresh();
            if (added.layer != child.layer) throw new Exception("Dynamic UI child was not routed.");
            added.transform.SetParent(null, true); lease.Refresh();
            if (added.layer != 2) throw new Exception("Reparented UI did not regain its original layer.");
            added.transform.SetParent(canvas.transform, false); lease.Refresh();
            dormant.SetActive(true); lease.Refresh();
            if (dormant.layer != 9 || preview.layer != 0 || !previewCollider.enabled)
                throw new Exception("Activating dormant physics changed routing.");
            conflict = new GameObject("Foreign UI layer claimant"); conflict.layer = child.layer;
            lease.Refresh(); // A transform with no renderer cannot enter UI output.
            conflict.AddComponent<MeshRenderer>(); conflict.SetActive(false);
            bool rejected = false;
            try { lease.Refresh(); } catch (NotSupportedException) { rejected = true; }
            if (!rejected) throw new Exception("UI layer conflict accepted.");
            lease.Dispose(); lease.Dispose(); lease = null;
            if (canvas.worldCamera != scene || canvas.gameObject.layer != 0 || child.layer != 0 || added.layer != 2 || scene.cullingMask != mask)
                throw new Exception("UI lease failed exact restoration.");
            UnityEngine.Object.DestroyImmediate(conflict); conflict = null;
            var collider = child.AddComponent<BoxCollider>();
            rejected = false;
            try { lease = new UpscalingUiCameraLease(scene, new[] { canvas }); } catch (NotSupportedException) { rejected = true; }
            UnityEngine.Object.DestroyImmediate(collider);
            if (!rejected || canvas.worldCamera != scene || child.layer != 0) throw new Exception("Physics subtree rejection mutated UI.");
            Debug.Log("UI camera lease PASSED: native checker pixels at three sizes, low-resolution exclusion, mixed model/physics preservation, dormant activation, dynamic reparenting, layer conflict, same-object physics rejection, exact restoration.");
        }
        finally
        {
            lease?.Dispose(); scene.targetTexture = oldTarget; scene.cullingMask = mask; scene.clearFlags = oldClear; scene.backgroundColor = oldColour;
            scene.renderingPath = oldPath;
            if (conflict != null) UnityEngine.Object.DestroyImmediate(conflict);
            foreach (var item in owned) UnityEngine.Object.DestroyImmediate(item);
        }
    }
    private static void ValidateSceneTraversal(UpscalingUiCameraLease lease, int leasedLayer)
    {
        var originalScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var additive = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
        UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene);
        var root = new GameObject("Dense inactive renderer hierarchy");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, additive);
        root.SetActive(false);
        try
        {
            for (int i = 0; i < 4096; i++)
            {
                var item = new GameObject("Renderer " + i, typeof(MeshRenderer));
                item.transform.SetParent(root.transform, false);
            }
            lease.Refresh();
            var validate = (Action)Delegate.CreateDelegate(typeof(Action), lease,
                typeof(UpscalingUiCameraLease).GetMethod("ValidateIsolation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic));
            validate();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) validate();
            double traversal = timer.Elapsed.TotalMilliseconds / 20;
            var components = new List<Component>();
            root.GetComponentsInChildren(true, components);
            timer.Restart();
            for (int i = 0; i < 20; i++)
            {
                root.GetComponentsInChildren(true, components);
                foreach (var component in components)
                    if ((component is Renderer || component is CanvasRenderer) && component.gameObject.layer == leasedLayer)
                        throw new Exception("Single traversal fixture layer conflict.");
            }
            double single = timer.Elapsed.TotalMilliseconds / 20;
            timer.Restart();
            for (int i = 0; i < 20; i++)
            {
                foreach (var item in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                    if (item.gameObject.layer == leasedLayer) throw new Exception("Fixture model acquired UI layer.");
                // Include native search cost of both component families. The
                // comparison is diagnostic, not a cross-hardware speed guarantee.
                UnityEngine.Object.FindObjectsOfType<CanvasRenderer>(true);
            }
            double sorted = timer.Elapsed.TotalMilliseconds / 20;
            var claimant = new GameObject("New inactive additive claimant", typeof(CanvasRenderer));
            claimant.transform.SetParent(root.transform, false); claimant.layer = leasedLayer;
            claimant.hideFlags = HideFlags.HideInHierarchy;
            bool rejected = false;
            try { lease.Refresh(); } catch (NotSupportedException) { rejected = true; }
            if (!rejected) throw new Exception("New inactive additive UI claimant escaped traversal.");
            UnityEngine.Object.DestroyImmediate(claimant);
            lease.Refresh();
            Debug.Log("UI scene traversal PASSED: 4096 inactive renderers, new additive scene, new hidden-in-hierarchy claimant, removal; traversal=" +
                traversal.ToString("F3") + "ms, single-root component prototype=" + single.ToString("F3") +
                "ms, sorted-query comparison=" + sorted.ToString("F3") + "ms (synthetic CPU only).");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEditor.SceneManagement.EditorSceneManager.CloseScene(additive, true);
        }
        lease.Refresh(); // Unloaded scenes must be dropped, not accessed again.
    }
    private static Color[] ReadUi(RenderTexture target)
    {
        var texture = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
        var previous = RenderTexture.active;
        try { RenderTexture.active = target; texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); texture.Apply(); return texture.GetPixels(); }
        finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(texture); }
    }
    private static void ValidatePresentationDestination(Camera camera)
    {
        var source = new RenderTexture(Screen.width, Screen.height, 0);
        var destination = new RenderTexture(Screen.width, Screen.height, 0);
        var wrong = new RenderTexture(16, 16, 0);
        source.Create(); destination.Create(); wrong.Create();
        var submission = new UpscalingBackbufferSubmission();
        try
        {
            Graphics.Blit(Texture2D.whiteTexture, source);
            submission.Arm(source, Time.frameCount, false);
            var redirectObject = new GameObject("Foreign main camera redirect", typeof(Camera));
            try
            {
                redirectObject.tag = "MainCamera";
                redirectObject.GetComponent<Camera>().targetTexture = wrong;
                bool redirectRejected = false;
                try { submission.Submit(camera, null, Time.frameCount); }
                catch (NotSupportedException) { redirectRejected = true; }
                if (!redirectRejected || !submission.Pending) throw new Exception("Main-camera output redirect was accepted or consumed pending output.");
            }
            finally { UnityEngine.Object.DestroyImmediate(redirectObject); }
            bool rejected = false;
            try { submission.Submit(camera, wrong, Time.frameCount); } catch (NotSupportedException) { rejected = true; }
            if (!rejected || !submission.Pending) throw new Exception("Invalid intermediate changed pending submission.");
            rejected = false;
            try { submission.Submit(camera, source, Time.frameCount); } catch (NotSupportedException) { rejected = true; }
            if (!rejected) throw new Exception("Aliased presentation target accepted.");
            submission.Submit(camera, destination, Time.frameCount);
            foreach (var pixel in ReadUi(destination))
                if (pixel.r < .99f || pixel.g < .99f || pixel.b < .99f) throw new Exception("Intermediate destination was not written.");
            rejected = false;
            try { submission.Submit(camera, destination, Time.frameCount); } catch (InvalidOperationException) { rejected = true; }
            if (!rejected || submission.Pending) throw new Exception("Duplicate presentation accepted.");
            Debug.Log("Presentation destination PASSED: actual intermediate pixels, wrong-size and alias rejection, pending-state preservation, duplicate rejection.");
        }
        finally
        {
            submission.DiscardPending();
            foreach (var target in new[] { source, destination, wrong }) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
        }
    }
    private static void RequireUi(Camera camera, Canvas canvas, bool allowed)
    {
        string reason = UpscalingUiCompatibility.UnsupportedReason(camera, new[] { canvas });
        if ((reason.Length == 0) != allowed) throw new Exception("Unexpected UI compatibility: " + reason);
    }

    private static void ValidateEffectOrdering(Camera camera, Camera other)
    {
        var projection = camera.projectionMatrix;
        var target = camera.targetTexture;
        var fixture = camera.gameObject.AddComponent<InheritedImageEffectOrderingFixture>();
        var foreign = other.gameObject.AddComponent<ImageEffectOrderingFixture>();
        try
        {
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, null).Length == 0)
                throw new InvalidOperationException("Inherited uncoordinated image effect was accepted.");
            fixture.enabled = false;
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, null).Length != 0)
                throw new InvalidOperationException("Disabled image effect blocked fallback.");
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, fixture).Length == 0)
                throw new InvalidOperationException("Disabled validated layer was accepted.");
            fixture.enabled = true;
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, fixture).Length != 0)
                throw new InvalidOperationException("Caller-validated sole image effect was rejected.");
            if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, foreign).Length == 0)
                throw new InvalidOperationException("Another camera's layer was accepted.");
            var second = camera.gameObject.AddComponent<ImageEffectOrderingFixture>();
            try
            {
                if (UpscalingImageEffectCompatibility.UnsupportedReason(camera, fixture).Length == 0)
                    throw new InvalidOperationException("Additional active image effect was accepted.");
            }
            finally { UnityEngine.Object.DestroyImmediate(second); }
            if (projection != camera.projectionMatrix || target != camera.targetTexture || !fixture.enabled)
                throw new InvalidOperationException("Compatibility guard mutated camera/effect state.");
            Debug.Log("Image-effect compatibility checks PASSED.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
            UnityEngine.Object.DestroyImmediate(foreign);
        }
    }

    private static void Check(Camera callback, Camera authority, bool master, int cars,
        bool photo, bool editor, UpscalingCameraRole expected)
    {
        var projection = callback == null ? Matrix4x4.identity : callback.projectionMatrix;
        var target = callback == null ? null : callback.targetTexture;
        var depth = callback == null ? DepthTextureMode.None : callback.depthTextureMode;
        string reason = UpscalingCameraSelection.UnsupportedReason(callback, authority, master, cars, photo, editor, out var role);
        if (role != expected || (reason.Length == 0) != (expected != UpscalingCameraRole.Unsupported))
            throw new InvalidOperationException($"Camera selection failed: expected={expected}, actual={role}, reason={reason}");
        if (callback != null && (callback.projectionMatrix != projection || callback.targetTexture != target || callback.depthTextureMode != depth))
            throw new InvalidOperationException("Camera selection mutated rendering state.");
    }
}
