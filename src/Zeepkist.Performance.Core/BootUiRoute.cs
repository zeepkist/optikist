namespace ZeepCentraal.Optikist;

public sealed class BootUiRoute
{
    public bool Decided { get; private set; }
    public bool Consolidated { get; private set; }
    public bool Decide(bool ready)
    {
        if (!Decided) { Decided = true; Consolidated = ready; }
        return Consolidated;
    }
}
