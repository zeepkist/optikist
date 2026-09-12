using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    // Metadata only. Never accesses renderer.material or modifies motion flags.
    internal sealed class MotionInventory
    {
        private Renderer[] _renderers;
        private int _index, _active, _slots;
        private readonly Dictionary<string, int> _groups = new Dictionary<string, int>();
        private bool _requested;
        public void Request() { if (_renderers == null) _requested = true; }
        public void Cancel() { _renderers = null; _requested = false; _groups.Clear(); }

        public void Tick(Action<string> log)
        {
            if (_requested)
            {
                _requested = false;
                _renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
                _index = _active = _slots = 0;
                _groups.Clear();
                log($"Gate A motion inventory BEGIN: discovered={_renderers.Length}, scanLimit=4096; metadata only, no GPU motion validation.");
            }
            if (_renderers == null) return;
            int end = Math.Min(Math.Min(_index + 32, _renderers.Length), 4096);
            for (; _index < end; _index++)
            {
                var renderer = _renderers[_index];
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                _active++;
                var skin = renderer as SkinnedMeshRenderer;
                var materials = renderer.sharedMaterials;
                foreach (var material in materials)
                {
                    _slots++;
                    var shader = material == null ? null : material.shader;
                    int motion = material == null ? -1 : material.FindPass("MOTIONVECTORS");
                    if (motion < 0 && material != null) motion = material.FindPass("MotionVectors");
                    string key = $"renderer={renderer.GetType().Name}, mode={renderer.motionVectorGenerationMode}, skinnedMotion={(skin == null ? "n/a" : skin.skinnedMotionVectors.ToString())}, shader={(shader == null ? "missing" : shader.name)}, supported={shader != null && shader.isSupported}, namedMotionPass={motion >= 0}";
                    if (_groups.TryGetValue(key, out int count)) _groups[key] = count + 1;
                    else if (_groups.Count < 128) _groups.Add(key, 1);
                    else
                    {
                        const string overflow = "inventory-group-limit";
                        _groups.TryGetValue(overflow, out count);
                        _groups[overflow] = count + 1;
                    }
                }
            }
            if (_index < _renderers.Length && _index < 4096) return;
            foreach (var pair in _groups) log($"Gate A motion inventory: slots={pair.Value}, {pair.Key}");
            log($"Gate A motion inventory END: scanned={_index}, active={_active}, materialSlots={_slots}, truncated={_index < _renderers.Length}; named passes alone do not establish velocity correctness.");
            _renderers = null;
            _groups.Clear();
        }
    }
}
