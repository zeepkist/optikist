using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public static class CompositionUiFixture
{
    public static void CreateUi(Camera ui, List<UnityEngine.Object> owned, out Color[] expectedUi)
    {
        var canvasObject = new GameObject("Full resolution canvas", typeof(RectTransform), typeof(Canvas));
        owned.Add(canvasObject);
        canvasObject.layer = 5;
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = ui;
        canvas.planeDistance = 1;
        canvas.pixelPerfect = true;
        var pattern = new Texture2D(16, 16, TextureFormat.RGBA32, false, true);
        owned.Add(pattern);
        pattern.filterMode = FilterMode.Point;
        pattern.wrapMode = TextureWrapMode.Clamp;
        expectedUi = new Color[256];
        for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
            expectedUi[y * 16 + x] = ((x + y) % 2 == 0) ? Color.white : Color.black;
        expectedUi[0] = Color.red;
        expectedUi[15] = Color.green;
        expectedUi[240] = Color.blue;
        expectedUi[255] = Color.yellow; // Asymmetric corners detect flips and mirroring.
        pattern.SetPixels(expectedUi); pattern.Apply();
        var imageObject = new GameObject("One pixel checker", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        imageObject.layer = 5;
        imageObject.transform.SetParent(canvasObject.transform, false);
        RawImage image = imageObject.GetComponent<RawImage>();
        image.texture = pattern;
        image.raycastTarget = false;
        RectTransform rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(8, 8);
        rect.sizeDelta = new Vector2(16, 16);
    }
}
