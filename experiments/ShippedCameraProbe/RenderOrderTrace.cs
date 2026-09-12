#nullable disable
using System.Collections.Generic;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    // CPU callback sequence only; never interpreted as GPU command execution order.
    internal sealed class RenderOrderTrace
    {
        private readonly List<string> _events = new List<string>();
        private int _frame = -1, _nextFrame, _samples;
        private bool _truncated;
        public void Record(int frame, string value)
        {
            if (_frame < 0)
            {
                if (_samples >= 16 || frame < _nextFrame) return;
                _frame = frame;
            }
            if (frame != _frame) return; // Caller must drain before starting another sample.
            if (_events.Count < 64) _events.Add(value);
            else _truncated = true;
        }
        public string Drain(int frame, bool force = false)
        {
            if (_frame < 0 || (!force && frame <= _frame)) return null;
            string result = $"Gate A render order: frame={_frame}, sample={++_samples}, truncated={_truncated}, CPU-callbacks-only: " + string.Join(" -> ", _events);
            _nextFrame = _frame + 120;
            _frame = -1;
            _events.Clear();
            _truncated = false;
            return result;
        }
        public void Reset()
        {
            _events.Clear(); _frame = -1; _nextFrame = _samples = 0; _truncated = false;
        }
    }
}
