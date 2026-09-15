using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Build only from the developer's local game export. Extracted assets stay Git-ignored.
public static class LoadingAssetBuilder
{
    const string Output = "Assets/Generated";
    static readonly Dictionary<string, string> Sources = new Dictionary<string, string>();
    static readonly HashSet<string> Copied = new HashSet<string>();
    static string FontScript;
    static Dictionary<int, string> Blocks;

    public static void Build()
    {
        if (Application.unityVersion != "2021.3.10f1") throw new Exception("Requires Unity 2021.3.10f1.");
        string source = Argument("-loadingSource");
        string target = Argument("-loadingOutput");
        if (!Directory.Exists(source)) throw new Exception("Local AssetRipper Assets directory required.");
        Directory.CreateDirectory(Output);
        Shader fontShader = Shader.Find("TextMeshPro/Distance Field");
        if (fontShader == null) throw new Exception("TMP shader absent; run build-loading-ui.ps1 to prepare essential resources.");
        var temporary = ScriptableObject.CreateInstance<TMP_FontAsset>();
        FontScript = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(temporary)));
        UnityEngine.Object.DestroyImmediate(temporary);
        foreach (string directory in new[] { "MonoBehaviour", "Material", "Texture2D", "Sprite" })
            foreach (string meta in Directory.EnumerateFiles(Path.Combine(source, directory), "*.meta"))
            {
                Match guid = Regex.Match(File.ReadAllText(meta), @"(?m)^guid: ([a-f0-9]{32})");
                if (guid.Success) Sources[guid.Groups[1].Value] = meta.Substring(0, meta.Length - 5);
            }
        string scene = File.ReadAllText(Path.Combine(source, "Scenes", "_Production Scenes", "IntroScene3.unity"));
        Blocks = Regex.Matches(scene, @"(?ms)^--- !u!\d+ &(\d+)\r?\n(.*?)(?=^--- !u!|\z)")
            .Cast<Match>().ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        // Require the inspected loading contracts before generating anything usable.
        if (!Blocks[1375].Contains("ProgressSlider: {fileID: 1351}")) throw new Exception("Loading scene contract changed.");
        Match fontReference = Regex.Match(Blocks[1330], @"m_fontAsset: \{fileID: \d+, guid: ([a-f0-9]{32})");
        if (!fontReference.Success) throw new Exception("Loading status font reference missing.");
        string fontGuid = fontReference.Groups[1].Value;
        Copy(fontGuid);
        // Full slider hierarchy: preserve source anchors, shadows, image colours and sprites.
        var rectIds = new HashSet<int> { 1306 };
        bool changed;
        do {
            changed = false;
            foreach (var pair in Blocks)
                if (pair.Value.StartsWith("RectTransform:") && rectIds.Contains(Reference(pair.Value, "m_Father")))
                    changed |= rectIds.Add(pair.Key);
        } while (changed);
        var imageBlocks = Blocks.Where(p => p.Value.Contains("m_Sprite:") && rectIds.Any(id =>
            Reference(Blocks[id], "m_GameObject") == Reference(p.Value, "m_GameObject"))).ToArray();
        foreach (var pair in imageBlocks)
            foreach (Match guid in Regex.Matches(pair.Value, @"m_Sprite: \{fileID: \d+, guid: ([a-f0-9]{32})")) Copy(guid.Groups[1].Value);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (string path in Copied.Select(g => Output + "/" + Path.GetFileName(Sources[g])).Where(p => p.EndsWith(".mat")))
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            material.shader = fontShader;
            EditorUtility.SetDirty(material);
        }
        var root = new GameObject("Zeepkist Loading", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        root.GetComponent<Canvas>().sortingOrder = 32000;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(root.transform, false);
        var bg = (RectTransform)background.transform;
        bg.anchorMin = Vector2.zero; bg.anchorMax = Vector2.one; bg.offsetMin = bg.offsetMax = Vector2.zero;
        background.GetComponent<Image>().color = new Color(0.050980393f, 0.0627451f, 0.09803922f, 1);
        var rects = new Dictionary<int, RectTransform>();
        foreach (int id in rectIds) rects[id] = CreateRect(id, root.transform);
        foreach (int id in rectIds)
        {
            int parent = Reference(Blocks[id], "m_Father");
            if (rects.ContainsKey(parent)) rects[id].SetParent(rects[parent], false);
            ApplyRect(rects[id], Blocks[id]);
        }
        foreach (int id in rectIds.OrderBy(id => int.Parse(Regex.Match(Blocks[id], @"m_RootOrder: (\d+)").Groups[1].Value)))
            rects[id].SetAsLastSibling();
        foreach (var pair in imageBlocks)
        {
            var rect = rects.First(p => Reference(Blocks[p.Key], "m_GameObject") == Reference(pair.Value, "m_GameObject")).Value;
            var image = rect.gameObject.AddComponent<Image>();
            image.color = JsonUtility.FromJson<Color>(VectorJson(pair.Value, "m_Color"));
            Match sprite = Regex.Match(pair.Value, @"m_Sprite: \{fileID: \d+, guid: ([a-f0-9]{32})");
            if (sprite.Success) image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Output + "/" + Path.GetFileName(Sources[sprite.Groups[1].Value]));
            image.preserveAspect = pair.Value.Contains("m_PreserveAspect: 1");
            image.enabled = !pair.Value.Contains("m_Enabled: 0");
            image.type = (Image.Type)int.Parse(Regex.Match(pair.Value, @"m_Type: (\d+)").Groups[1].Value);
            image.fillMethod = (Image.FillMethod)int.Parse(Regex.Match(pair.Value, @"m_FillMethod: (\d+)").Groups[1].Value);
            image.fillAmount = float.Parse(Regex.Match(pair.Value, @"m_FillAmount: ([\d.]+)").Groups[1].Value, CultureInfo.InvariantCulture);
            image.raycastTarget = false;
        }
        rects[1306].name = "Progress";
        rects[1309].name = "SecondaryFill";
        var slider = rects[1306].gameObject.AddComponent<Slider>();
        slider.interactable = false; slider.transition = Selectable.Transition.None;
        slider.fillRect = rects[1314]; slider.handleRect = rects[1308]; slider.value = 0;
        // Vanilla ScaleSliderHandleWidth uses eight percent of screen width.
        rects[1308].sizeDelta = new Vector2(1920 * .08f, rects[1308].sizeDelta.y);
        var status = CreateRect(1304, root.transform);
        status.name = "Status";
        var text = status.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Output + "/" + Path.GetFileName(Sources[fontGuid]));
        text.fontSharedMaterial = text.font.material;
        text.fontSize = 1920 * .033f; text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(1, .6604271f, 0, 1); text.enableWordWrapping = false;
        text.text = "Preparing game load"; text.raycastTarget = false;
        AssetDatabase.SaveAssets();
        const string prefabPath = Output + "/Loading.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        Directory.CreateDirectory(target);
        var manifest = BuildPipeline.BuildAssetBundles(target, new[] { new AssetBundleBuild {
            assetBundleName = "ZeepCentraal.Optikist.loading", assetNames = new[] { prefabPath }
        } }, BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null) throw new Exception("Loading bundle build failed.");
        var bundle = AssetBundle.LoadFromFile(Path.Combine(target, "ZeepCentraal.Optikist.loading"));
        var prefab = bundle.LoadAsset<GameObject>(prefabPath);
        if (prefab == null) throw new Exception("Loading prefab missing from bundle: " + string.Join(",", bundle.GetAllAssetNames()));
        if (!prefab.GetComponentInChildren<Slider>().handleRect.GetComponentsInChildren<Image>().Any(i => i.sprite != null && i.sprite.name == "GameIcon"))
            throw new Exception("Loading logo sprite missing after bundle load.");
        if (prefab.GetComponentInChildren<TMP_Text>().font == null)
            throw new Exception("Loading font missing after bundle load.");
        if (prefab.GetComponentInChildren<TMP_Text>().fontSharedMaterial.shader.name != "TextMeshPro/Distance Field")
            throw new Exception("Loading font shader missing after bundle load.");
        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            Preview(prefab, target);
        bundle.Unload(true);
        Debug.Log("Loading AssetBundle validated: UI only; vanilla font, sprites and slider references.");
    }

    static void Preview(GameObject prefab, string target)
    {
        var instance = UnityEngine.Object.Instantiate(prefab);
        var cameraObject = new GameObject("Preview Camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
        var render = new RenderTexture(1920, 1080, 24);
        camera.targetTexture = render;
        var canvas = instance.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1;
        instance.GetComponentInChildren<Slider>().value = .65f;
        instance.GetComponentsInChildren<Image>().First(i => i.name == "SecondaryFill").fillAmount = .65f;
        instance.GetComponentInChildren<TMP_Text>().text = "Adventure 24/120\nWorkshop 480/706";
        instance.GetComponentInChildren<TMP_Text>().ForceMeshUpdate();
        Canvas.ForceUpdateCanvases(); camera.Render();
        var previous = RenderTexture.active; RenderTexture.active = render;
        var texture = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
        texture.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); texture.Apply();
        File.WriteAllBytes(Path.Combine(target, "loading-preview.png"), texture.EncodeToPNG());
        RenderTexture.active = previous;
        UnityEngine.Object.DestroyImmediate(instance); UnityEngine.Object.DestroyImmediate(cameraObject);
        render.Release(); UnityEngine.Object.DestroyImmediate(render); UnityEngine.Object.DestroyImmediate(texture);
    }

    static void Copy(string guid)
    {
        if (!Copied.Add(guid)) return;
        if (!Sources.TryGetValue(guid, out string path)) throw new Exception("Missing UI dependency " + guid);
        string dest = Output + "/" + Path.GetFileName(path);
        File.Copy(path + ".meta", dest + ".meta", true);
        if (path.EndsWith(".png")) { File.Copy(path, dest, true); return; }
        string content = File.ReadAllText(path);
        if (content.Contains("m_GlyphTable:"))
        {
            content = Regex.Replace(content, @"m_Script: \{fileID: \d+, guid: [a-f0-9]{32}, type: 3\}",
                "m_Script: {fileID: 11500000, guid: " + FontScript + ", type: 3}");
            // Loading labels are built-in English; do not bundle every localization font.
            content = Regex.Replace(content, @"(?m)^  m_FallbackFontAssetTable:\r?\n(?:  - .*\r?\n)*", "  m_FallbackFontAssetTable: []\n");
        }
        foreach (Match reference in Regex.Matches(content, @"\{fileID: \d+, guid: ([a-f0-9]{32})"))
        {
            string dependency = reference.Groups[1].Value;
            if (dependency == FontScript || content.Substring(Math.Max(0, reference.Index - 12), Math.Min(12, reference.Index)).Contains("m_Shader")) continue;
            Copy(dependency);
        }
        File.WriteAllText(dest, content);
    }
    static RectTransform CreateRect(int id, Transform parent)
    {
        var rect = (RectTransform)new GameObject("UI " + id, typeof(RectTransform)).transform;
        rect.SetParent(parent, false); ApplyRect(rect, Blocks[id]); return rect;
    }
    static void ApplyRect(RectTransform rect, string block)
    {
        rect.anchorMin = JsonUtility.FromJson<Vector2>(VectorJson(block, "m_AnchorMin"));
        rect.anchorMax = JsonUtility.FromJson<Vector2>(VectorJson(block, "m_AnchorMax"));
        rect.pivot = JsonUtility.FromJson<Vector2>(VectorJson(block, "m_Pivot"));
        rect.sizeDelta = JsonUtility.FromJson<Vector2>(VectorJson(block, "m_SizeDelta"));
        rect.anchoredPosition = JsonUtility.FromJson<Vector2>(VectorJson(block, "m_AnchoredPosition"));
        rect.localScale = JsonUtility.FromJson<Vector3>(VectorJson(block, "m_LocalScale"));
        rect.localRotation = JsonUtility.FromJson<Quaternion>(VectorJson(block, "m_LocalRotation"));
    }
    static string VectorJson(string block, string key)
        => Regex.Replace(Regex.Match(block, key + @": (\{[^}]+\})").Groups[1].Value, @"([a-z]+):", "\"$1\":");
    static int Reference(string block, string key)
        => int.TryParse(Regex.Match(block, key + @": \{fileID: (\d+)").Groups[1].Value, out int id) ? id : 0;
    static string Argument(string key)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, key);
        if (index < 0 || index + 1 >= args.Length) throw new Exception("Missing " + key);
        return args[index + 1];
    }
}
