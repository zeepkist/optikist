using UnityEngine;

// Synthetic image effect for read-only compatibility tests only.
public class ImageEffectOrderingFixture : MonoBehaviour
{
    private void OnRenderImage(RenderTexture source, RenderTexture destination) => Graphics.Blit(source, destination);
}
