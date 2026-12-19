using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class SkipIntroPatch
{
    // BeginLoading requests this fade after setting progress to 100% and preparing cosmetics.
    public static bool Prefix(bool animateIn, PressAnyKeyToStartGame ___StartGame)
    {
        if (!PerformanceRuntime.Active || !animateIn || !PerformanceRuntime.Options.SkipIntro || ___StartGame == null)
            return true;

        var player = PlayerManager.Instance;
        bool joining = player != null && player.photoZeepkist != null && player.photoZeepkist.AreJoiningAFriend();
        string destination = joining ? "Online Lobby" : ___StartGame.nextLevel;
        return string.IsNullOrEmpty(destination) || SceneManager.LoadSceneAsync(destination) == null;
    }
}
