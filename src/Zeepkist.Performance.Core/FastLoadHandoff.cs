namespace ZeepCentraal.ZeepkistPerformance;

public sealed class FastLoadHandoff
{
    private bool _presentationPending;
    public void CompleteBootstrap(bool skipIntro) => _presentationPending = !skipIntro;
    public bool TryConsume(string scene)
    {
        if (!_presentationPending || scene != "IntroScene3") return false;
        _presentationPending = false;
        return true;
    }
    public void Reset() => _presentationPending = false;
}
