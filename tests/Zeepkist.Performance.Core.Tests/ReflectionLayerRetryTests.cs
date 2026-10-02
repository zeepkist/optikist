using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class ReflectionLayerRetryTests
{
    [Fact]
    public void FailedSearchRetriesOnlyAfterOneSecondOrChangedOwnerMasks()
    {
        var retry = new ReflectionLayerRetry(); var key = new ReflectionLayerSearchKey(1, 2, 3, 4, 5, 6, 7);
        Assert.True(retry.ShouldSearch(key, 0)); retry.Failed(key, 0);
        Assert.False(retry.ShouldSearch(key, 0)); Assert.False(retry.ShouldSearch(key, 0.999)); Assert.True(retry.ShouldSearch(key, 1));
        foreach (var changed in new[] { new ReflectionLayerSearchKey(8, 2, 3, 4, 5, 6, 7), new ReflectionLayerSearchKey(1, 8, 3, 4, 5, 6, 7),
            new ReflectionLayerSearchKey(1, 2, 8, 4, 5, 6, 7), new ReflectionLayerSearchKey(1, 2, 3, 8, 5, 6, 7),
            new ReflectionLayerSearchKey(1, 2, 3, 4, 8, 6, 7), new ReflectionLayerSearchKey(1, 2, 3, 4, 5, 8, 7), new ReflectionLayerSearchKey(1, 2, 3, 4, 5, 6, 8) })
            Assert.True(retry.ShouldSearch(changed, 0.1));
        retry.Reset(); Assert.True(retry.ShouldSearch(key, 0.1));
        retry.Failed(key, 5); Assert.True(retry.ShouldSearch(key, 0));
    }
}
