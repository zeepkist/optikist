namespace ZeepCentraal.ZeepkistPerformance;

public static class SkipIntroPolicy
{
    // Both boot scenes still load: IntroScene3 owns the original loading panel.
    public static bool BypassPresentation(bool enabled, bool loadingComplete)
        => enabled && loadingComplete;

    public static string Destination(bool joiningFriend)
        => joiningFriend ? "Online Lobby" : "3D_MainMenu";
}
