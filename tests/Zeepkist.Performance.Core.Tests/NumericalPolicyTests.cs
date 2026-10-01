using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
namespace ZeepCentraal.Optikist.Tests;
public sealed class NumericalPolicyTests
{
    private static NumericViewer Viewer(float x, int mask = -1) => new NumericViewer
    {
        Position = new NumericVector(x, 0, 0), Mask = mask,
        P0 = new NumericPlane { Normal = new NumericVector(1, 0, 0), Distance = 100 },
        P1 = new NumericPlane { Normal = new NumericVector(-1, 0, 0), Distance = 100 },
        P2 = new NumericPlane { Normal = new NumericVector(0, 1, 0), Distance = 100 },
        P3 = new NumericPlane { Normal = new NumericVector(0, -1, 0), Distance = 100 },
        P4 = new NumericPlane { Normal = new NumericVector(0, 0, 1), Distance = 100 },
        P5 = new NumericPlane { Normal = new NumericVector(0, 0, -1), Distance = 100 },
    };
    [Theory]
    [InlineData(0, 1, false, 0)]
    [InlineData(10, 1, false, 9)]
    [InlineData(10, 2, false, 4.5)]
    [InlineData(10, 2, true, 9)]
    [InlineData(1, 0.01, true, 0)]
    public void LodKeepsInsideBoundariesScaleAndDynamicMultiplier(float x, float scale, bool dynamic, float expected)
    {
        var input = new NumericCandidate { Work = NumericWork.Lod, Scale = scale, Dynamic = dynamic,
            Bounds = new NumericBounds { Extents = new NumericVector(1, 1, 1) } };
        Assert.Equal(expected, NumericalPolicy.Evaluate(input, new[] { Viewer(x), Viewer(x + 30) }).Distance);
    }
    [Fact]
    public void NoViewersRetainVanillaMaximumAndDynamicOverflow()
    {
        Assert.Equal(float.MaxValue, NumericalPolicy.Evaluate(new NumericCandidate { Work = NumericWork.Lod }, Array.Empty<NumericViewer>()).Distance);
        Assert.Equal(float.PositiveInfinity, NumericalPolicy.Evaluate(new NumericCandidate { Work = NumericWork.Lod, Dynamic = true }, Array.Empty<NumericViewer>()).Distance);
    }
    [Fact]
    public void LightScoreMatchesExistingInfluenceAcrossViewersAndMasks()
    {
        var input = new NumericCandidate { Work = NumericWork.Light, Radius = 5, Intensity = 3, Mask = 1,
            Bounds = new NumericBounds { Extents = new NumericVector(5, 5, 5) } };
        NumericResult result = NumericalPolicy.Evaluate(input, new[] { Viewer(20), Viewer(7), Viewer(0, 2) });
        Assert.Equal(3u, result.Relevant);
        Assert.Equal(CustomLightBudgetSelector.CalculateInfluenceScore(3, 5, 2), result.Score);
    }
    [Fact]
    public void OcclusionKeepsStrictMinimumDistanceAndInclusiveFrustumEdges()
    {
        var input = new NumericCandidate { Work = NumericWork.Occlusion, Mask = 1, MinimumDistanceSquared = 81,
            Bounds = new NumericBounds { Extents = new NumericVector(1, 1, 1) } };
        NumericResult result = NumericalPolicy.Evaluate(input, new[] { Viewer(10), Viewer(9.99f), Viewer(0, 2) });
        Assert.Equal(3u, result.Relevant); Assert.Equal(2u, result.Near);
        input.Bounds.Center = new NumericVector(101, 0, 0);
        Assert.Equal(1u, NumericalPolicy.Evaluate(input, new[] { Viewer(0) }).Relevant);
        input.Bounds.Center = new NumericVector(101.01f, 0, 0);
        Assert.Equal(0u, NumericalPolicy.Evaluate(input, new[] { Viewer(0) }).Relevant);
    }
    [Fact]
    public void CorruptLaterPlanesCannotHideAnAlreadyRejectedCandidate()
    {
        NumericViewer viewer = Viewer(0); viewer.P5.Distance = float.NaN;
        var input = new NumericCandidate { Work = NumericWork.Occlusion, Mask = -1,
            Bounds = new NumericBounds { Center = new NumericVector(-200, 0, 0), Extents = new NumericVector(1, 1, 1) } };
        NumericResult result = NumericalPolicy.Evaluate(input, new[] { viewer });
        Assert.True(result.Uncertain); Assert.Equal(1u, result.Relevant); Assert.Equal(1u, result.Near);
    }
    [Fact]
    public void SerialAndParallelKernelsProduceIdenticalOrderedResults()
    {
        var random = new Random(128);
        NumericViewer[] viewers = { Viewer(-10), Viewer(40), Viewer(150, 4) };
        NumericCandidate[] inputs = Enumerable.Range(0, 2048).Select(i => new NumericCandidate {
            Id = i, Work = (NumericWork)(i % 3), Mask = i % 7, Radius = 5, Intensity = i % 10, Scale = 0.01f + i % 5,
            MinimumDistanceSquared = 400, Dynamic = i % 2 == 0,
            Bounds = new NumericBounds { Center = new NumericVector(random.Next(-150, 150), random.Next(-150, 150), random.Next(-150, 150)),
                Extents = new NumericVector(random.Next(1, 20), random.Next(1, 20), random.Next(1, 20)) }
        }).ToArray();
        NumericResult[] serial = inputs.Select(input => NumericalPolicy.Evaluate(input, viewers)).ToArray();
        var parallel = new NumericResult[inputs.Length];
        Parallel.For(0, inputs.Length, i => parallel[i] = NumericalPolicy.Evaluate(inputs[i], viewers));
        Assert.Equal(serial, parallel);
        Assert.Equal(Enumerable.Range(0, 2048), parallel.Select(result => result.Id));
    }
    [Theory]
    [InlineData(127, false)]
    [InlineData(128, true)]
    public void NumericalThresholdKeepsSmallWorkloadsSynchronous(int count, bool expected)
        => Assert.Equal(expected, JobBatchPolicy.UseJobs(count, JobBatchPolicy.NumericalThreshold));
}
