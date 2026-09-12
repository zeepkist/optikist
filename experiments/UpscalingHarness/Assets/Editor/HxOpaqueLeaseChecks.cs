using System;
using System.Reflection;
using UnityEngine;
using ZeepCentraal.Optikist;

public static class HxOpaqueLeaseChecks
{
    public static void Run()
    {
        var assembly = Assembly.LoadFrom(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\HxVolumetricLighting.dll");
        var type = assembly.GetType("HxVolumetricCamera", true);
        foreach (bool existingOpaque in new[] { false, true })
        {
            var go = new GameObject("Inactive Hx lease lifecycle fixture"); go.SetActive(false);
            try
            {
                var hx = go.AddComponent(type);
                var normal = (Behaviour)go.AddComponent(assembly.GetType("HxVolumetricImageEffect", true));
                type.GetField("callBackImageEffect").SetValue(hx, normal);
                Behaviour opaque = null;
                if (existingOpaque)
                {
                    opaque = (Behaviour)go.AddComponent(assembly.GetType("HxVolumetricImageEffectOpaque", true)); opaque.enabled = false;
                    type.GetField("callBackImageEffectOpaque").SetValue(hx, opaque);
                }
                object originalOrder = type.GetField("RenderOrder").GetValue(hx);
                int count = go.GetComponents<Component>().Length;
                var lease = new UpscalingHxOpaqueLease(hx);
                if (normal.enabled || type.GetField("RenderOrder").GetValue(hx).ToString() != "ImageEffectOpaque")
                    throw new InvalidOperationException("Hx opaque lease did not change compositor order.");
                lease.Dispose(); lease.Dispose();
                if (!normal.enabled || (opaque != null && opaque.enabled) ||
                    !Equals(originalOrder, type.GetField("RenderOrder").GetValue(hx)) || count != go.GetComponents<Component>().Length ||
                    (Behaviour)type.GetField("callBackImageEffectOpaque").GetValue(hx) != opaque)
                    throw new InvalidOperationException("Hx lease failed exact callback/order restoration.");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
        Debug.Log("Hx opaque lease lifecycle PASSED: actual pinned Hx assembly, existing/new callbacks, exact restoration, idempotent disposal. Inactive fixture, not visual validation.");
    }
}
