using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Uses the normal Play Mode camera loop so Unity maintains motion history.
public sealed class TemporalSequence : MonoBehaviour
{
    public Action<bool> Completed;
    public bool UseCoordinator;
    public bool CameraRotationChecks;
    public bool AutomaticPostProcessing;
    public bool PresentBackbuffer;
    public bool FsrScene;
    public bool FsrPostProcessing;
    public Action<Camera> InitializePostProcessing;
    public Action<int, int, int> PreparePostProcessing;
    public Action<RenderTexture> RenderPostProcessing;
    public Action ValidatePostProcessing, DisposePostProcessing;
    public Action<RenderTexture> ValidatePreparedInputs;
    public Action<bool> PrepareReconstructionHistory;
    public Action<Vector2> PrepareSkyJitter;
    public Func<Vector2, int, UpscalingCameraFrame> AcquireReconstructionCamera;
    public Action<Action> ScheduleCameraAcquisition;
    public Action BeforeBackbufferPresentation;
    public Action<bool> CompleteReconstructionCamera;
    public Action InvalidateReconstructionCamera;
    public Func<Camera, LoopUiComposition> CreateLoopUi;
    public Func<RenderTexture> GetPostProcessedOutput;
    public Func<RenderTexture> GetRasterSource;
    private LoopUiComposition _loopUi;
    private UpscalingCameraCoordinator _coordinator;
    private DepthTextureMode _originalDepth;
    private bool _originalMsaa, _originalDynamicResolution, _originalTransparentJitter;
    private Matrix4x4 _originalNonJittered;
    private Camera _camera;
    private TemporalProbe _probe;
    private Transform _rigid, _bone, _skin;
    private RenderTexture _colour, _data;
    private Texture2D _readback;
    private Matrix4x4 _projection, _previousView;
    private Matrix4x4 _renderProjection, _renderView;
    private Vector3 _previousRigidPoint, _previousSkinPoint;
    private Vector2 _previousRedCentroid, _previousJitteredRigidUv;
    private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
    private int _step, _widthIndex, _lastFrame = -1;
    private int _captureCountBeforeRender;
    private bool _framePrepared;
    private bool _finished;
    private readonly int[] _widths = { 640, 960, 640 };

    private void Start()
    {
        try
        {
            // Presentation must not silently scale an oversized UI target into a
            // smaller window. Outer resize runner exercises real window changes.
            if (PresentBackbuffer) for (int i = 0; i < _widths.Length; i++) _widths[i] = Screen.width / 2;
            var cameraObject = Own(new GameObject("Temporal sequence camera"));
            if (InitializePostProcessing != null) cameraObject.SetActive(false);
            _camera = cameraObject.AddComponent<Camera>();
            _camera.enabled = true;
            _camera.renderingPath = RenderingPath.DeferredShading;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.nearClipPlane = .1f;
            _camera.farClipPlane = 100f;
            _camera.fieldOfView = 60;
            _camera.aspect = 16f / 9f;
            _camera.allowMSAA = false;
            _camera.useJitteredProjectionMatrixForTransparentRendering = false;
            _projection = _camera.projectionMatrix;
            _probe = cameraObject.AddComponent<TemporalProbe>();
            _probe.UseAttachmentDepth = FsrScene || FsrPostProcessing;
            InitializePostProcessing?.Invoke(_camera);
            if (CreateLoopUi != null)
            {
                // Only this owned fixture camera excludes UI; production cameras stay untouched.
                _camera.cullingMask &= ~(1 << 5);
                _loopUi = CreateLoopUi(_camera);
                _loopUi.ExplicitSubmission = ScheduleCameraAcquisition != null;
                if (PresentBackbuffer) _loopUi.EnablePresentation(BeforeBackbufferPresentation);
            }
            _probe.ProcessImage = source =>
            {
                // Presentation restores the live camera before next Update.
                // Validate rendered pixels against the matrices used for this image.
                _renderProjection = _camera.projectionMatrix;
                _renderView = _camera.worldToCameraMatrix;
                RenderPostProcessing?.Invoke(source);
                if (_loopUi != null) _loopUi.CopyScene(GetPostProcessedOutput());
            };
            cameraObject.SetActive(true);
            if (UseCoordinator)
            {
                _coordinator = new UpscalingCameraCoordinator();
                _originalDepth = _camera.depthTextureMode;
                _originalMsaa = _camera.allowMSAA;
                _originalDynamicResolution = _camera.allowDynamicResolution;
                _originalTransparentJitter = _camera.useJitteredProjectionMatrixForTransparentRendering;
                _originalNonJittered = _camera.nonJitteredProjectionMatrix;
            }

            CreateBlock("Background", new Vector3(0, 0, 8), new Vector3(12, 8, 1), Color.gray);
            _rigid = CreateBlock("Rigid motion", new Vector3(-1.3f, 0, 5), Vector3.one, Color.red);
            CreateSkin();
            if (FsrScene || FsrPostProcessing)
            {
                CreateFsrColourFixture("Transparent green", new Vector3(1.8f, -1, 4), new Color(0, 1, 0, .5f), true);
                CreateFsrColourFixture("HDR emissive blue", new Vector3(2.4f, 1.4f, 5), new Color(0, 0, 4, 1), false);
            }
            RecreateTargets();
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void LateUpdate()
    {
        if (_finished || _camera == null) return;
        try
        {
            if (_lastFrame == Time.frameCount) throw new InvalidOperationException("Temporal test requires distinct engine frames.");
            _lastFrame = Time.frameCount;
            PreparePostProcessing?.Invoke(_colour.width, _colour.height, Time.frameCount);
            if (_loopUi != null) _loopUi.Prepare(_colour.width * 2, _colour.height * 2, Time.frameCount);
            // Three warm-up frames establish both camera and renderer history.
            if (_step == 4) _camera.transform.position += new Vector3(.2f, .1f, 0);
            if (CameraRotationChecks && _step == 5) _camera.transform.rotation = Quaternion.Euler(0, .5f, 0);
            if (CameraRotationChecks && _step == 7) _camera.transform.rotation = Quaternion.Euler(.5f, .5f, 0);
            if (_step == 6) _rigid.position += new Vector3(.22f, .12f, 0);
            if (_step == 8) _bone.localPosition += new Vector3(-.2f, .15f, 0);
            Matrix4x4 jittered = _projection;
            Vector2 jitterPixels = Vector2.zero;
            if (_step >= 10 && _step <= 13)
            {
                // Deliberate half-pixel alternation exceeds the zero-motion tolerance.
                float x = (_step % 2 == 0 ? .5f : -.5f);
                float y = (_step % 2 == 0 ? -.5f : .5f);
                jitterPixels = new Vector2(x, y);
                jittered.m02 += 2 * x / _colour.width;
                jittered.m12 += 2 * y / _colour.height;
            }
            if (UseCoordinator)
            {
                PrepareSkyJitter?.Invoke(jitterPixels);
                // Inputs are final before culling; no manual Camera.Render or second jitter writer.
                Action acquire = () => {
                var frame = AcquireReconstructionCamera != null ? AcquireReconstructionCamera(jitterPixels, Time.frameCount) :
                    _coordinator.BeginFrame(_camera, UpscalingCameraRole.Gameplay, _colour, jitterPixels, false, Time.frameCount);
                bool expectedReset = _step == 0 || _step == 10; // recreated targets / aborted frame 9
                if (frame.ResetHistory != expectedReset)
                    throw new InvalidOperationException($"Coordinator history reset FAILED: step={_step}, expected={expectedReset}, actual={frame.ResetHistory}");
                PrepareReconstructionHistory?.Invoke(frame.ResetHistory);
                if (_step > 0 && !expectedReset && frame.PreviousView != _previousView)
                    throw new InvalidOperationException("Coordinator previous view differs from the last rendered frame.");
                };
                if (ScheduleCameraAcquisition != null) ScheduleCameraAcquisition(acquire);
                else acquire();
            }
            else
            {
                _camera.nonJitteredProjectionMatrix = _projection;
                _camera.projectionMatrix = jittered;
            }
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = _data;
                GL.Clear(false, true, new Color(-1, -1, -1, -1));
            }
            finally { RenderTexture.active = previous; }
            _captureCountBeforeRender = _probe.CaptureCount;
            _framePrepared = true;
            // Unity renders the enabled camera after LateUpdate. Validate next Update,
            // before changing transforms or re-creating any render targets.
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void Update()
    {
        if (_finished || !_framePrepared) return;
        try
        {
            _framePrepared = false;
            Capture();
            ValidatePreparedInputs?.Invoke(_data);
            ValidatePostProcessing?.Invoke();
            if (_loopUi != null) _loopUi.Validate();
            Vector3 rigidPoint = _rigid.position + new Vector3(0, 0, -.5f);
            Vector3 skinPoint = _bone.TransformPoint(Vector3.zero);
            switch (_step)
            {
                case 3:
                    CheckMotion("static", new Vector3(0, 1.5f, 7.5f), new Vector3(0, 1.5f, 7.5f));
                    break;
                case 4:
                    CheckMotion("camera-translation", new Vector3(0, 1.5f, 7.5f), new Vector3(0, 1.5f, 7.5f));
                    CheckMotion("camera-on-rigid", rigidPoint, _previousRigidPoint);
                    break;
                case 6:
                    CheckMotion("rigid-translation", rigidPoint, _previousRigidPoint);
                    break;
                case 5:
                case 7:
                    if (CameraRotationChecks)
                    {
                        CheckMotion(_step == 5 ? "camera-yaw" : "camera-pitch", new Vector3(0, 1.5f, 7.5f), new Vector3(0, 1.5f, 7.5f));
                        CheckMotion("camera-rotation-on-rigid", rigidPoint, _previousRigidPoint);
                    }
                    break;
                case 8:
                    CheckMotion("skinned-bone-translation", skinPoint, _previousSkinPoint);
                    break;
                case 10: case 11: case 12: case 13:
                    CheckMotion("jitter-excluded-static", new Vector3(0, 1.5f, 7.5f), new Vector3(0, 1.5f, 7.5f));
                    CheckMotion("jitter-excluded-rigid", rigidPoint, _previousRigidPoint);
                    CheckDepth("jittered-depth", new Vector3(0, 1.5f, 7.5f));
                    CheckRasterJitter(rigidPoint);
                    break;
            }
            _previousView = _camera.worldToCameraMatrix;
            _previousRigidPoint = rigidPoint;
            _previousSkinPoint = skinPoint;
            if (UseCoordinator)
            {
                // Read back while the frame's matrices still apply, then restore before any
                // next-frame transform changes or resource release. Abort exercises failure cleanup.
                if (CompleteReconstructionCamera != null) CompleteReconstructionCamera(_step == 9);
                else if (_step == 9) _coordinator.AbortFrame();
                else _coordinator.CompleteFrame();
                CheckCoordinatorRestored();
            }
            _step++;
            if (_step == 15)
            {
                if (++_widthIndex < _widths.Length) { RecreateTargets(); _step = 0; }
                else
                {
                    string gate = FsrPostProcessing ? "fsr-post-processing" : FsrScene ? "fsr-scene" : PresentBackbuffer ? "post-processing-presentation" : AutomaticPostProcessing ? "post-processing-automatic" : CreateLoopUi != null ? "post-processing-loop-ui" : InitializePostProcessing != null ? "post-processing-loop" : UseCoordinator ? "coordinator-render" : "temporal-sequence";
                    Debug.Log($"Upscaling harness {gate} gate PASSED: {SystemInfo.graphicsDeviceType}.");
                    Finish(true);
                }
            }
        }
        catch (Exception exception) { Fail(exception); }
    }

    private void Capture()
    {
        RenderTexture previous = RenderTexture.active;
        try
        {
            if (_probe.CaptureCount != _captureCountBeforeRender + 1)
                throw new InvalidOperationException($"Temporal capture callback count mismatch: preparedFrame={_lastFrame}, before={_captureCountBeforeRender}, after={_probe.CaptureCount}");
            if (_camera.actualRenderingPath != RenderingPath.DeferredShading)
                throw new InvalidOperationException("Temporal test requires actual deferred rendering.");
            RenderTexture.active = _data;
            _readback.ReadPixels(new Rect(0, 0, _data.width, _data.height), 0, 0);
            _readback.Apply();
        }
        finally { RenderTexture.active = previous; }
    }

    private void CheckCoordinatorRestored()
    {
        if (_coordinator.IsFrameActive || _camera.targetTexture != null ||
            _camera.allowMSAA != _originalMsaa || _camera.allowDynamicResolution != _originalDynamicResolution ||
            _camera.depthTextureMode != _originalDepth ||
            _camera.useJitteredProjectionMatrixForTransparentRendering != _originalTransparentJitter ||
            _camera.projectionMatrix != _projection || _camera.nonJitteredProjectionMatrix != _originalNonJittered)
            throw new InvalidOperationException("Coordinator rendered-frame restoration FAILED.");
        Debug.Log($"Coordinator restoration PASSED: size={_colour.width}, step={_step}, aborted={_step == 9}");
    }

    private Color Sample(Vector3 world, out Vector2 pixelUv)
    {
        Vector3 viewport = RenderedViewport(world);
        if (viewport.z <= 0 || viewport.x < .02f || viewport.x > .98f || viewport.y < .02f || viewport.y > .98f)
            throw new InvalidOperationException("Test point is outside the camera viewport.");
        int x = (int)(viewport.x * _data.width), y = (int)(viewport.y * _data.height);
        pixelUv = new Vector2((x + .5f) / _data.width, (y + .5f) / _data.height);
        Color value = _readback.GetPixel(x, y);
        if (!Finite(value.r) || !Finite(value.g) || !Finite(value.b) || Mathf.Abs(value.a - 1) > .001f)
            throw new InvalidOperationException($"Invalid temporal sample at ({x},{y}): {value}");
        return value;
    }

    private void CheckMotion(string name, Vector3 currentPoint, Vector3 previousPoint)
    {
        CheckDepth(name, currentPoint); // Do not accidentally validate the background behind an absent mesh.
        Color value = Sample(currentPoint, out _);
        Vector2 expected = Project(_camera.worldToCameraMatrix, currentPoint) - Project(_previousView, previousPoint);
        Vector2 actual = new Vector2(value.g, value.b);
        Vector2 errorPixels = Vector2.Scale(actual - expected, new Vector2(_data.width, _data.height));
        // Unity's raw motion is previous-to-current UV. Public backend contract uses the opposite sign.
        if (Mathf.Abs(errorPixels.x) > .2f || Mathf.Abs(errorPixels.y) > .2f)
            throw new InvalidOperationException($"Motion check {name} FAILED: size={_data.width}x{_data.height}, frame={Time.frameCount}, expectedUV={expected.ToString("F6")}, actualUV={actual.ToString("F6")}, errorPixels={errorPixels.ToString("F3")}");
        Debug.Log($"Temporal check {name} PASSED: size={_data.width}, frame={Time.frameCount}, rawUV={actual.ToString("F6")}");
    }

    private Vector2 Project(Matrix4x4 view, Vector3 world)
    {
        Vector4 clip = _projection * view * new Vector4(world.x, world.y, world.z, 1);
        return new Vector2(clip.x / clip.w, clip.y / clip.w) * .5f + Vector2.one * .5f;
    }

    private void CheckRasterJitter(Vector3 rigidPoint)
    {
        // Motion=0 alone would also pass if jitter were never applied. Verify that
        // the red silhouette moves by the known jitter delta in the colour image.
        RenderTexture previous = RenderTexture.active;
        try
        {
            RenderTexture.active = GetRasterSource != null ? GetRasterSource() : _colour;
            _readback.ReadPixels(new Rect(0, 0, _colour.width, _colour.height), 0, 0);
            _readback.Apply();
        }
        finally { RenderTexture.active = previous; }
        Color[] pixels = _readback.GetPixels();
        Vector2 sum = Vector2.zero;
        int count = 0;
        for (int y = 0; y < _colour.height; y++)
            for (int x = 0; x < _colour.width; x++)
            {
                Color c = pixels[y * _colour.width + x];
                if (!Finite(c.r) || !Finite(c.g) || !Finite(c.b))
                    throw new InvalidOperationException("Non-finite colour output.");
                if (c.r > .1f && c.r > 3 * c.g && c.r > 3 * c.b)
                {
                    sum += new Vector2(x + .5f, y + .5f);
                    count++;
                }
            }
        if (count < 100) throw new InvalidOperationException("Red silhouette missing from colour output.");
        Vector2 centroid = sum / count;
        Vector2 projected = RenderedViewport(rigidPoint);
        if (_step > 10)
        {
            Vector2 expected = Vector2.Scale(projected - _previousJitteredRigidUv, new Vector2(_colour.width, _colour.height));
            Vector2 actual = centroid - _previousRedCentroid;
            if (expected.sqrMagnitude < .5f)
                throw new InvalidOperationException("Jitter did not change the camera projection.");
            if (Mathf.Abs(actual.x - expected.x) > .6f || Mathf.Abs(actual.y - expected.y) > .6f)
                throw new InvalidOperationException($"Raster jitter FAILED: expectedPixels={expected}, actualPixels={actual}");
            Debug.Log($"Temporal check raster-jitter PASSED: size={_colour.width}, deltaPixels={actual}");
        }
        _previousRedCentroid = centroid;
        _previousJitteredRigidUv = projected;
    }

    private void CheckDepth(string name, Vector3 point)
    {
        Color value = Sample(point, out Vector2 uv);
        Vector4 view = GL.GetGPUProjectionMatrix(_renderProjection, false).inverse *
            new Vector4(uv.x * 2 - 1, uv.y * 2 - 1, value.r, 1);
        Vector3 reconstructed = _renderView.inverse.MultiplyPoint((Vector3)view / view.w);
        if (!Finite(reconstructed.x) || !Finite(reconstructed.y) || !Finite(reconstructed.z) ||
            Vector3.Distance(reconstructed, point) > .05f)
            throw new InvalidOperationException($"Depth check {name} FAILED: expected={point}, actual={reconstructed}, raw={value.r:R}");
    }

    private Vector3 RenderedViewport(Vector3 world)
    {
        Vector4 view = _renderView * new Vector4(world.x, world.y, world.z, 1);
        Vector4 clip = _renderProjection * view;
        return new Vector3(clip.x / clip.w * .5f + .5f, clip.y / clip.w * .5f + .5f, -view.z);
    }

    private Transform CreateBlock(string name, Vector3 position, Vector3 scale, Color colour)
    {
        GameObject item = Own(GameObject.CreatePrimitive(PrimitiveType.Cube));
        item.name = name; item.transform.position = position; item.transform.localScale = scale;
        var renderer = item.GetComponent<Renderer>();
        renderer.sharedMaterial = CreateMaterial(colour);
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
        return item.transform;
    }
    private void CreateFsrColourFixture(string name, Vector3 position, Color colour, bool transparent)
    {
        var item = Own(GameObject.CreatePrimitive(PrimitiveType.Quad));
        item.name = name; item.transform.position = position; item.transform.localScale = Vector3.one * .6f;
        var material = Own(new Material(Shader.Find("Hidden/Optikist/CompositionFixture")));
        material.SetColor("_Color", colour);
        if (transparent)
        {
            material.renderQueue = 3000; material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); material.SetFloat("_ZWrite", 0);
        }
        item.GetComponent<Renderer>().sharedMaterial = material;
    }

    private Material CreateMaterial(Color colour)
    {
        Shader shader = Shader.Find("Standard");
        if (shader == null || !shader.isSupported) throw new InvalidOperationException("Standard shader unavailable.");
        Material material = Own(new Material(shader));
        material.color = colour;
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", colour * .25f);
        return material;
    }

    private void CreateSkin()
    {
        _skin = Own(new GameObject("Skinned motion")).transform;
        _skin.position = new Vector3(1.3f, 0, 5);
        _bone = new GameObject("Motion bone").transform;
        _bone.SetParent(_skin, false);
        Mesh mesh = Own(new Mesh());
        mesh.vertices = new[] { new Vector3(-.6f, -.6f, 0), new Vector3(-.6f, .6f, 0),
            new Vector3(.6f, .6f, 0), new Vector3(.6f, -.6f, 0) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
        mesh.boneWeights = new[] { weight, weight, weight, weight };
        mesh.bindposes = new[] { _bone.worldToLocalMatrix * _skin.localToWorldMatrix };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        var renderer = _skin.gameObject.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = mesh; renderer.bones = new[] { _bone }; renderer.rootBone = _bone;
        renderer.sharedMaterial = CreateMaterial(Color.green);
        renderer.updateWhenOffscreen = true;
        renderer.skinnedMotionVectors = true;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
    }

    private void RecreateTargets()
    {
        ReleaseTargets();
        int width = _widths[_widthIndex], height = width * 9 / 16;
        _colour = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        _data = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBFloat);
        if (!_colour.Create() || !_data.Create()) throw new InvalidOperationException("Target creation failed.");
        _readback = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        _camera.targetTexture = UseCoordinator ? null : _colour; _probe.Data = _data;
        if (UseCoordinator) _coordinator.InvalidateHistory();
        InvalidateReconstructionCamera?.Invoke();
        _camera.transform.position = Vector3.zero;
        if (CameraRotationChecks) _camera.transform.rotation = Quaternion.identity;
        _camera.projectionMatrix = _projection;
        _rigid.position = new Vector3(-1.3f, 0, 5);
        _bone.localPosition = Vector3.zero;
    }

    private T Own<T>(T item) where T : UnityEngine.Object { _owned.Add(item); return item; }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private void Fail(Exception exception) { Debug.LogException(exception); Finish(false); }
    private void Finish(bool success)
    {
        _finished = true;
        _coordinator?.Dispose();
        if (_camera != null) _camera.enabled = false;
        if (_loopUi != null) { _loopUi.Dispose(); _loopUi = null; }
        try { DisposePostProcessing?.Invoke(); }
        catch (Exception exception) { Debug.LogException(exception); success = false; }
        DisposePostProcessing = null;
        ReleaseTargets();
        foreach (var item in _owned) if (item != null) Destroy(item);
        _owned.Clear();
        Completed?.Invoke(success);
    }
    private void ReleaseTargets()
    {
        if (_camera != null) _camera.targetTexture = null;
        if (_probe != null) _probe.Data = null;
        if (_colour != null) { _colour.Release(); Destroy(_colour); _colour = null; }
        if (_data != null) { _data.Release(); Destroy(_data); _data = null; }
        if (_readback != null) { Destroy(_readback); _readback = null; }
    }
    private void OnDestroy() { if (!_finished) Finish(false); }
}
