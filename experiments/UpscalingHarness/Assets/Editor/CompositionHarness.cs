using System;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Synchronous spatial-composition test only. Motion history is tested separately in Play Mode.
public static class CompositionHarness
{
    public static void Validate()
    {
        UpscalingHarnessBuilder.Validate();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var owned = new List<UnityEngine.Object>();
        Camera scene = null, ui = null;
        try
        {
            Shader shader = Shader.Find("Hidden/Optikist/CompositionFixture");
            if (shader == null || !shader.isSupported) throw new InvalidOperationException("Composition fixture shader unavailable.");
            scene = CameraFor("Low resolution scene", 1, owned);
            scene.clearFlags = CameraClearFlags.SolidColor;
            scene.backgroundColor = Color.black;
            ui = CameraFor("Output resolution UI", 1 << 5, owned);
            ui.clearFlags = CameraClearFlags.Depth;
            Vector3 hdrPoint = new Vector3(-1, .4f, 5);
            Vector3 blendPoint = new Vector3(1, -.5f, 5);
            Quad(hdrPoint, new Color(4, 0, 0, 1), false, shader, owned);
            Quad(blendPoint, Color.blue, false, shader, owned);
            GameObject transparent = Quad(blendPoint - Vector3.forward, new Color(0, 1, 0, .5f), true, shader, owned);
            CreateUi(ui, owned, out Color[] expectedUi);

            foreach (int inputWidth in new[] { 640, 960, 640 })
            {
                int inputHeight = inputWidth * 9 / 16;
                RenderTexture low = null, output = null;
                Texture2D lowRead = null, outputRead = null;
                try
                {
                    low = Target(inputWidth, inputHeight);
                    output = Target(inputWidth * 2, inputHeight * 2);
                    lowRead = new Texture2D(low.width, low.height, TextureFormat.RGBAFloat, false, true);
                    outputRead = new Texture2D(output.width, output.height, TextureFormat.RGBAFloat, false, true);
                    scene.targetTexture = low;
                    ui.targetTexture = output;
                    transparent.SetActive(false);
                    scene.Render(); Read(low, lowRead);
                    CheckAt(lowRead, scene.WorldToViewportPoint(blendPoint), Color.blue, "opaque input");
                    transparent.SetActive(true);
                    scene.Render(); Read(low, lowRead);
                    Color blend = new Color(0, .5f, .5f, 1);
                    CheckAt(lowRead, scene.WorldToViewportPoint(blendPoint), blend, "transparent input");
                    CheckAt(lowRead, scene.WorldToViewportPoint(hdrPoint), new Color(4, 0, 0, 1), "HDR input");
                    Graphics.Blit(low, output);
                    Read(output, outputRead);
                    Check(outputRead.GetPixel(8, 8), Color.black, "UI absent before composition");
                    CheckAt(outputRead, scene.WorldToViewportPoint(blendPoint), blend, "upscaled transparency");
                    CheckAt(outputRead, scene.WorldToViewportPoint(hdrPoint), new Color(4, 0, 0, 1), "upscaled HDR");
                    Canvas.ForceUpdateCanvases();
                    ui.Render(); Read(output, outputRead);
                    for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                        Check(outputRead.GetPixel(8 + x, 8 + y), expectedUi[y * 16 + x], $"UI texel ({x},{y})");
                    Check(outputRead.GetPixel(7, 8), Color.black, "UI left boundary");
                    Check(outputRead.GetPixel(24, 8), Color.black, "UI right boundary");
                    Check(outputRead.GetPixel(8, 7), Color.black, "UI bottom boundary");
                    Check(outputRead.GetPixel(8, 24), Color.black, "UI top boundary");
                    CheckAt(outputRead, scene.WorldToViewportPoint(blendPoint), blend, "scene preserved behind UI");
                    CheckAt(outputRead, scene.WorldToViewportPoint(hdrPoint), new Color(4, 0, 0, 1), "HDR preserved behind UI");
                    foreach (Color c in outputRead.GetPixels())
                        if (!Finite(c.r) || !Finite(c.g) || !Finite(c.b)) throw new InvalidOperationException("Non-finite composed output.");
                    Debug.Log($"Composition checks PASSED: input={low.width}x{low.height}, output={output.width}x{output.height}; HDR, transparency, asymmetric 1px UI, boundaries.");
                }
                finally
                {
                    scene.targetTexture = null; ui.targetTexture = null;
                    if (low != null) { low.Release(); UnityEngine.Object.DestroyImmediate(low); }
                    if (output != null) { output.Release(); UnityEngine.Object.DestroyImmediate(output); }
                    if (lowRead != null) UnityEngine.Object.DestroyImmediate(lowRead);
                    if (outputRead != null) UnityEngine.Object.DestroyImmediate(outputRead);
                }
            }
            Debug.Log($"Upscaling harness composition gate PASSED: {SystemInfo.graphicsDeviceType}.");
        }
        finally
        {
            if (scene != null) scene.targetTexture = null;
            if (ui != null) ui.targetTexture = null;
            for (int i = owned.Count - 1; i >= 0; i--)
                if (owned[i] != null) UnityEngine.Object.DestroyImmediate(owned[i]);
        }
    }

    public static void CreateUi(Camera ui, List<UnityEngine.Object> owned, out Color[] expectedUi)
        => CompositionUiFixture.CreateUi(ui, owned, out expectedUi);

    // Called on the caller-owned output after shipped Render and GPU execution.
    public static void ValidatePostProcessedOutput(RenderTexture output)
    {
        if (output == null || !output.IsCreated() || output.width < 32 || output.height < 32)
            throw new ArgumentException("A created full-resolution output is required.");
        var owned = new List<UnityEngine.Object>();
        Camera ui = null;
        try
        {
            var read = new Texture2D(output.width, output.height, TextureFormat.RGBAFloat, false, true);
            owned.Add(read);
            Read(output, read);
            Color[] before = read.GetPixels();
            ui = CameraFor("UI after shipped post-processing", 1 << 5, owned);
            ui.clearFlags = CameraClearFlags.Depth;
            ui.targetTexture = output;
            CreateUi(ui, owned, out Color[] expected);
            Canvas.ForceUpdateCanvases();
            ui.Render(); Read(output, read);
            Color[] after = read.GetPixels();
            int changedUiPixels = 0;
            for (int y = 0; y < output.height; y++) for (int x = 0; x < output.width; x++)
            {
                int index = y * output.width + x;
                Color actual = after[index];
                bool inside = x >= 8 && x < 24 && y >= 8 && y < 24;
                bool changed = false;
                for (int channel = 0; channel < 4; channel++)
                {
                    if (!Finite(actual[channel]))
                        throw new InvalidOperationException($"Non-finite UI composition at ({x},{y}), channel={channel}.");
                    if (Mathf.Abs(actual[channel] - before[index][channel]) > .015f)
                    {
                        changed = true;
                        if (!inside) throw new InvalidOperationException($"UI altered scene outside its rectangle at ({x},{y}), channel={channel}.");
                    }
                }
                if (inside)
                {
                    Check(actual, expected[(y - 8) * 16 + x - 8], $"post-processing UI texel ({x - 8},{y - 8})");
                    if (changed) changedUiPixels++;
                }
            }
            if (changedUiPixels == 0) throw new InvalidOperationException("UI composition produced no changed pixels.");
            Debug.Log($"Post-processing UI composition PASSED: output={output.width}x{output.height}, all 256 UI texels and all outside RGBA pixels checked.");
        }
        finally
        {
            if (ui != null) ui.targetTexture = null;
            for (int i = owned.Count - 1; i >= 0; i--)
                if (owned[i] != null) UnityEngine.Object.DestroyImmediate(owned[i]);
        }
    }

    private static Camera CameraFor(string name, int mask, List<UnityEngine.Object> owned)
    {
        var item = new GameObject(name); owned.Add(item);
        Camera camera = item.AddComponent<Camera>();
        camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 2;
        camera.aspect = 16f / 9f; camera.nearClipPlane = .1f; camera.farClipPlane = 20;
        camera.cullingMask = mask; camera.allowHDR = true; camera.allowMSAA = false;
        camera.renderingPath = RenderingPath.Forward;
        return camera;
    }

    private static GameObject Quad(Vector3 position, Color colour, bool transparent, Shader shader, List<UnityEngine.Object> owned)
    {
        GameObject item = GameObject.CreatePrimitive(PrimitiveType.Quad); owned.Add(item);
        item.transform.position = position;
        var material = new Material(shader); owned.Add(material);
        material.SetColor("_Color", colour);
        if (transparent)
        {
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.renderQueue = 3000;
        }
        item.GetComponent<Renderer>().sharedMaterial = material;
        return item;
    }

    private static RenderTexture Target(int width, int height)
    {
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        target.filterMode = FilterMode.Bilinear;
        if (!target.Create()) { UnityEngine.Object.DestroyImmediate(target); throw new InvalidOperationException("Composition target creation failed."); }
        return target;
    }

    private static void Read(RenderTexture source, Texture2D destination)
    {
        RenderTexture previous = RenderTexture.active;
        try
        {
            RenderTexture.active = source;
            destination.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            destination.Apply();
        }
        finally { RenderTexture.active = previous; }
    }

    private static void CheckAt(Texture2D image, Vector3 uv, Color expected, string label)
    {
        if (uv.x <= 0 || uv.x >= 1 || uv.y <= 0 || uv.y >= 1) throw new InvalidOperationException("Fixture point outside viewport.");
        Check(image.GetPixel((int)(uv.x * image.width), (int)(uv.y * image.height)), expected, label);
    }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static void Check(Color actual, Color expected, string label)
    {
        if (!Finite(actual.r) || !Finite(actual.g) || !Finite(actual.b) ||
            Mathf.Abs(actual.r - expected.r) > .015f || Mathf.Abs(actual.g - expected.g) > .015f || Mathf.Abs(actual.b - expected.b) > .015f)
            throw new InvalidOperationException($"Composition check {label} FAILED: expected={expected}, actual={actual}");
    }
}
