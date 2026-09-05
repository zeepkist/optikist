using System.Globalization;
using Xunit;

namespace ZeepCentraal.ZeepkistPerformance.Tests;

public sealed class SkipIntroTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void OnlyBypassPresentationAfterLoadingCompletes(bool enabled, bool complete, bool expected)
        => Assert.Equal(expected, SkipIntroPolicy.BypassPresentation(enabled, complete));

    [Fact]
    public void DefaultEnabledAndChangesWaitForNextLaunch()
    {
        Assert.True(new PerformanceOptions().SkipIntro);
        var latch = new LaunchOptionLatch();
        Assert.True(latch.Latch(true));
        Assert.True(latch.Latch(false));
        latch.Reset();
        Assert.False(latch.Latch(false));
    }

    [Theory]
    [InlineData(false, "3D_MainMenu")]
    [InlineData(true, "Online Lobby")]
    public void FriendInvitationsKeepVanillaRouting(bool joining, string expected)
        => Assert.Equal(expected, SkipIntroPolicy.Destination(joining));

    [Theory]
    [InlineData("Adventure 24/120")]
    [InlineData("Steam batch 3/7")]
    [InlineData("Activating scene")]
    [InlineData("Using standard loader")]
    public void ModLabelsNeverLookupMissingGameTerms(string label)
        => Assert.Equal(label, FastLoadText.Format(label));

    [Fact]
    public void LabelsStillRespectUnicodeWidthAndSingleLine()
    {
        string label = FastLoadText.Format("e\u0301e\u0301e\u0301\nLoading\r\nabcdefghijklmnopqrstuvwxyz");
        Assert.True(new StringInfo(label).LengthInTextElements <= 26);
        Assert.DoesNotContain("\n", label);
        Assert.DoesNotContain("\r", label);
    }
}
