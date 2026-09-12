using System;

namespace ZeepCentraal.Optikist
{
    /// <summary>CPU submission ordering, not a GPU fence. One Hx composite and one
    /// late-callback bypass per frame. Failure must stop ownership, not force success.</summary>
    public sealed class UpscalingHxFrameState
    {
        private int _frame = -1;
        private bool _submitted, _consumed, _cancelled;
        public bool Pending => _frame >= 0 && !_consumed;
        public void Record(int frame)
        {
            if (Pending || frame <= _frame) throw new InvalidOperationException("Previous Hx frame unfinished or duplicate recording.");
            _frame = frame; _submitted = _consumed = _cancelled = false;
        }
        public void ConfirmPostProcessingSubmitted(int frame)
        {
            if (frame != _frame || !Pending || _submitted) throw new InvalidOperationException("Unexpected Hx submission acknowledgement.");
            _submitted = true;
        }
        public bool ConsumeLate(int frame)
        {
            if (frame != _frame)
            {
                if (Pending) throw new InvalidOperationException("Owned Hx frame missed its late callback.");
                return false;
            }
            if (_cancelled) return false;
            if (!_submitted || _consumed) throw new InvalidOperationException("Hx late callback preceded submission or ran twice.");
            _consumed = true; return true;
        }
        public void CancelUnsubmitted(int frame)
        {
            if (frame != _frame || _submitted || _consumed) throw new InvalidOperationException("Only discarded, unsubmitted Hx work can be cancelled.");
            _consumed = _cancelled = true;
        }
    }
}
