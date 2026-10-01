using System.Threading.Tasks;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ThumbnailPolicyTests
{
    [Fact]
    public void FingerprintIncludesPathLengthTimestampAndExistence()
    {
        var original = new ThumbnailFingerprint("C:/A/Thumbnail.jpg", 10, 20, true);
        Assert.Equal(original, new ThumbnailFingerprint("c:/a/thumbnail.jpg", 10, 20, true));
        Assert.NotEqual(original, new ThumbnailFingerprint("C:/B/Thumbnail.jpg", 10, 20, true));
        Assert.NotEqual(original, new ThumbnailFingerprint("C:/A/Thumbnail.jpg", 11, 20, true));
        Assert.NotEqual(original, new ThumbnailFingerprint("C:/A/Thumbnail.jpg", 10, 21, true));
        Assert.NotEqual(original, new ThumbnailFingerprint("C:/A/Thumbnail.jpg", 10, 20, false));
    }

    [Fact]
    public void PendingRequestsDeduplicateAndCompletedOrFailedRequestsCanRetry()
    {
        var requests = new InFlightRequests<string, int>();
        var completion = new TaskCompletionSource<int>();
        int starts = 0;
        Task<int> Start() { starts++; return completion.Task; }
        Assert.Same(requests.GetOrStart("a", Start), requests.GetOrStart("a", Start));
        Assert.Equal(1, starts);
        completion.SetException(new System.IO.IOException());
        var replacement = Task.FromResult(2);
        Assert.Same(replacement, requests.GetOrStart("a", () => replacement));
        requests.RemoveCompleted();
        Assert.Equal(0, requests.Count);
    }

    [Fact]
    public void DisplayedAndPendingTexturesAreProtectedAndStalePagesAreRejected()
    {
        Assert.True(ThumbnailPolicy.CanEvict(false, false));
        Assert.False(ThumbnailPolicy.CanEvict(true, false));
        Assert.False(ThumbnailPolicy.CanEvict(false, true));
        Assert.True(ThumbnailPolicy.AcceptPage(1, 1, 2, 2, true, true));
        Assert.False(ThumbnailPolicy.AcceptPage(1, 2, 2, 2, true, true));
        Assert.False(ThumbnailPolicy.AcceptPage(1, 1, 2, 3, true, true));
        Assert.False(ThumbnailPolicy.AcceptPage(1, 1, 2, 2, false, true));
        Assert.False(ThumbnailPolicy.AcceptPage(1, 1, 2, 2, true, false));
    }
}
