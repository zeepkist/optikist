using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class UpscalingHarnessBuilder
{
    public static void Validate()
    {
        if (Application.unityVersion != "2021.3.10f1") throw new InvalidOperationException("Use Unity 2021.3.10f1.");
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 &&
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            throw new InvalidOperationException("A real DX11/DX12 graphics device is required.");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("Temporal harness");
        var camera = root.AddComponent<Camera>();
        camera.enabled = false; // Only explicit Camera.Render calls may drive the probe.
        camera.renderingPath = RenderingPath.DeferredShading;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 100f;
        camera.fieldOfView = 60f;
        camera.aspect = 16f / 9f;
        var probe = root.AddComponent<TemporalProbe>();
        var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.transform.position = new Vector3(0, 0, 6);
        block.transform.localScale = new Vector3(6, 4, 1);
        var material = new Material(Shader.Find("Standard"));
        material.color = Color.red;
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", new Color(.5f, .02f, .01f));
        block.GetComponent<Renderer>().sharedMaterial = material;
        RenderTexture output = null, data = null;
        Texture2D readback = null;
        try
        {
            foreach (int width in new[] { 640, 960, 640 })
            {
                int height = width * 9 / 16;
                output = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf);
                data = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBFloat);
                if (!output.Create() || !data.Create())
                    throw new InvalidOperationException("Failed to create harness render targets.");
                probe.Data = data;
                camera.targetTexture = output;
                readback = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
                foreach (float pitch in new[] { 0f, 8f, -8f })
                {
                    camera.transform.rotation = Quaternion.Euler(pitch, 0, 0);
                    var clearPrevious = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = data;
                        GL.Clear(false, true, new Color(-1, -1, -1, -1));
                    }
                    finally { RenderTexture.active = clearPrevious; }
                    int captureCount = probe.CaptureCount;
                    camera.Render();
                    if (probe.CaptureCount != captureCount + 1)
                        throw new InvalidOperationException("Temporal probe OnRenderImage did not capture exactly once. Check Edit Mode execution.");
                    var previous = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = data;
                        readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        readback.Apply();
                    }
                    finally { RenderTexture.active = previous; }
                    // Off-centre samples expose a vertical flip which centre-only tests miss.
                    foreach (Vector3 point in new[] { new Vector3(-1, -.7f, 5.5f), new Vector3(.8f, .6f, 5.5f) })
                    {
                        Vector3 viewport = camera.WorldToViewportPoint(point);
                        int x = Mathf.Clamp((int)(viewport.x * width), 0, width - 1);
                        int y = Mathf.Clamp((int)(viewport.y * height), 0, height - 1);
                        Color sample = readback.GetPixel(x, y);
                        if (Mathf.Abs(sample.a - 1f) > .001f)
                            throw new InvalidOperationException($"Temporal probe output was not written: pixel=({x},{y}), sample={sample}");
                        if (float.IsNaN(sample.r) || float.IsInfinity(sample.r))
                            throw new InvalidOperationException("Non-finite depth.");
                        float farDepth = SystemInfo.usesReversedZBuffer ? 0f : 1f;
                        if (Mathf.Abs(sample.r - farDepth) < 1e-7f)
                            throw new InvalidOperationException($"Temporal probe sampled far-plane depth instead of geometry: pitch={pitch}, pixel=({x},{y}), rawDepth={sample.r:R}, path={camera.actualRenderingPath}");
                        Vector4 view = GL.GetGPUProjectionMatrix(camera.projectionMatrix, false).inverse *
                            new Vector4((x + .5f) / width * 2 - 1, (y + .5f) / height * 2 - 1, sample.r, 1);
                        Vector3 reconstructed = camera.cameraToWorldMatrix.MultiplyPoint((Vector3)view / view.w);
                        if (Vector3.Distance(reconstructed, point) > .05f)
                            throw new InvalidOperationException($"Depth reconstruction failed: pitch={pitch}, point={point}, actual={reconstructed}");
                    }
                }
                camera.targetTexture = null; probe.Data = null;
                output.Release(); data.Release();
                UnityEngine.Object.DestroyImmediate(output); output = null;
                UnityEngine.Object.DestroyImmediate(data); data = null;
                UnityEngine.Object.DestroyImmediate(readback); readback = null;
            }
            Debug.Log($"Upscaling harness depth-coordinate gate PASSED: {SystemInfo.graphicsDeviceType}. Motion, jitter, UI and live-game gates remain pending.");
        }
        finally
        {
            camera.targetTexture = null; probe.Data = null;
            if (output != null) { output.Release(); UnityEngine.Object.DestroyImmediate(output); }
            if (data != null) { data.Release(); UnityEngine.Object.DestroyImmediate(data); }
            if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(block);
            UnityEngine.Object.DestroyImmediate(material);
        }
    }
}
