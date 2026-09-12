using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using ZeepCentraal.Optikist;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    // Metadata only: no Render invocation, patches, AA leases or resources allocated.
    internal sealed class PipelineObservation
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly Dictionary<Assembly, string> _contracts = new Dictionary<Assembly, string>();

        public string Describe(Camera camera)
        {
            try
            {
                var text = new StringBuilder();
                text.Append($"path={camera.actualRenderingPath}, HDR={camera.allowHDR}, MSAA={camera.allowMSAA}, depth={camera.depthTextureMode}, colourSpace={QualitySettings.activeColorSpace}");
                var components = camera.GetComponents<MonoBehaviour>();
                int layers = 0, activeLayers = 0;
                for (int i = 0; i < components.Length && i < 64; i++)
                {
                    var component = components[i];
                    if (component == null) continue;
                    Type type = component.GetType();
                    if (type.FullName == "HxVolumetricCamera")
                    {
                        text.Append($"; hxCamera[{i}]:active={component.isActiveAndEnabled}");
                        foreach (string name in new[] { "RenderOrder", "TransparencySupport", "TemporalSampling", "resolution", "RemoveColorBanding" })
                            text.Append($",{name}={type.GetField(name, Fields)?.GetValue(component) ?? "missing"}");
                    }
                    if (type.GetMethod("OnRenderImage", Fields, null,
                        new[] { typeof(RenderTexture), typeof(RenderTexture) }, null) != null)
                        text.Append($"; imageEffect[{i}]={type.FullName},active={component.isActiveAndEnabled}");
                    if (type.FullName != "UnityEngine.Rendering.PostProcessing.PostProcessLayer") continue;
                    layers++;
                    if (component.isActiveAndEnabled) activeLayers++;
                    text.Append($"; postLayer[{i}]:active={component.isActiveAndEnabled},contract={Contract(type.Assembly)}");
                    foreach (string name in new[] { "antialiasingMode", "finalBlitToCameraTarget", "stopNaNPropagation", "breakBeforeColorGrading" })
                        text.Append($",{name}={type.GetField(name, Fields)?.GetValue(component) ?? "missing"}");
                    var resources = type.GetField("m_Resources", Fields)?.GetValue(component) as UnityEngine.Object;
                    if (resources == null) { text.Append(",resources=missing"); continue; }
                    object shaders = resources.GetType().GetField("shaders", Fields)?.GetValue(resources);
                    foreach (string name in new[] { "copyStd", "uber", "finalPass", "temporalAntialiasing", "motionBlur" })
                    {
                        var shader = shaders?.GetType().GetField(name, Fields)?.GetValue(shaders) as Shader;
                        text.Append($",shader.{name}={(shader == null ? "missing" : shader.name + "/supported=" + shader.isSupported)}");
                    }
                }
                text.Append($"; postLayers={layers},activePostLayers={activeLayers},componentsTruncated={components.Length > 64}");
                // Component list order is observation, not proof of actual execution order.
                return text.ToString();
            }
            catch (Exception exception) { return "pipeline-metadata-unavailable: " + exception.GetType().Name + ": " + exception.Message; }
        }

        private string Contract(Assembly assembly)
        {
            if (_contracts.TryGetValue(assembly, out string result)) return result;
            if (_contracts.Count >= 16) return "cache-limit";
            try
            {
                var contract = new UpscalingPostProcessContract(assembly);
                result = "validated-SHA256=" + UpscalingPostProcessContract.AssemblySha256 + "/temporalIL=" + contract.TemporalPredicateOffset;
            }
            catch (Exception exception) { result = "unsupported-" + exception.GetType().Name + ":" + exception.Message; }
            _contracts.Add(assembly, result);
            return result;
        }
    }
}
