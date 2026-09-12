namespace ZeepCentraal.Optikist;

// Only actual activations require a frame barrier for Unity Start callbacks.
public sealed class BetaPreloadSequence
{
    private int _activatedFrame = -1;
    public int NextIndex { get; private set; }
    public bool Ready(int frame, int count) => NextIndex >= count && frame > _activatedFrame;
    public bool TryNext(int frame, int count, out int index)
    {
        index = NextIndex;
        if (frame <= _activatedFrame || NextIndex >= count) return false;
        NextIndex++;
        return true;
    }
    public void Activated(int frame) => _activatedFrame = frame;
}
