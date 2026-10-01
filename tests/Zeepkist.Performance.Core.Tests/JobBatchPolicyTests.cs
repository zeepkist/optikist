using Xunit;
namespace ZeepCentraal.Optikist.Tests;
public sealed class JobBatchPolicyTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(31, false)]
    [InlineData(32, true)]
    [InlineData(100, true)]
    public void SmallWheelWorkloadsStaySynchronous(int count, bool expected)
        => Assert.Equal(expected, JobBatchPolicy.UseJobs(count, JobBatchPolicy.RemoteWheelThreshold));
    [Theory]
    [InlineData(2, 2, 40, 40, true, true)]
    [InlineData(2, 3, 40, 40, true, false)]
    [InlineData(2, 2, 40, 41, true, false)]
    [InlineData(2, 2, 40, 40, false, false)]
    public void StaleSettingsFramesAndDestroyedOwnersRejectResults(int captured, int current, int frame, int now, bool active, bool expected)
        => Assert.Equal(expected, JobBatchPolicy.CanApply(captured, current, frame, now, active));
}
