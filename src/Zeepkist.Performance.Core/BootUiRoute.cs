namespace ZeepCentraal.Optikist;

public sealed class BootUiRoute
{
    public bool Decided { get; private set; }
    public bool Consolidated { get; private set; }
    public bool TryDecide(bool preloadsReady, bool uiReady)
    {
        if (Decided) return true;
        if (!preloadsReady) return false;
        Decided = true;
        Consolidated = uiReady;
        return true;
    }
}
