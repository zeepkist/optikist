using UnityEngine;
using UnityEngine.Rendering;

// Harness-only readback. Never compile this diagnostic into a production mod.
[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public sealed class TemporalProbe : MonoBehaviour
{
    public RenderTexture Data;
    public bool UseAttachmentDepth;
    public System.Action<RenderTexture> ProcessImage;
    public int CaptureCount { get; private set; }
    private Material _material;
    private void OnEnable()
    {
        GetComponent<Camera>().depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        Shader shader = Shader.Find("Hidden/Optikist/TemporalProbe");
        if (shader == null || !shader.isSupported)
            throw new System.InvalidOperationException("Temporal probe shader is missing or unsupported.");
        _material = new Material(shader);
    }
    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (Data != null)
        {
            if (_material == null)
                throw new System.InvalidOperationException("Temporal probe was not initialized in Edit Mode.");
            _material.SetFloat("_UseAttachmentDepth", UseAttachmentDepth ? 1 : 0);
            if (UseAttachmentDepth)
            {
                using (var commands = new CommandBuffer { name = "Independent raster depth/motion reference" })
                {
                    commands.SetGlobalTexture("_OptikistGateFullDepth", BuiltinRenderTextureType.CameraTarget, RenderTextureSubElement.Depth);
                    commands.Blit(source, Data, _material);
                    commands.SetGlobalTexture("_OptikistGateFullDepth", Texture2D.blackTexture);
                    Graphics.ExecuteCommandBuffer(commands);
                }
            }
            else Graphics.Blit(source, Data, _material);
            CaptureCount++;
        }
        ProcessImage?.Invoke(source);
        Graphics.Blit(source, destination);
    }
    private void OnDisable()
    {
        if (_material != null) DestroyImmediate(_material);
    }
}
