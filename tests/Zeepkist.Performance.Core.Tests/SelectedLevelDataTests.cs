using System;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class SelectedLevelDataTests
{
    public sealed class JsonLevel { public int version; public string? uid; }

    [Theory]
    [InlineData("{\"version\":18}", true, 0)]
    [InlineData("[{}]", true, 0)]
    [InlineData(" {\"version\":18}", false, 1)]
    [InlineData("author,uid\r\n\r\n1,2,3,4\r\n", false, 3)]
    [InlineData("", false, 0)]
    public void DiskReaderPreservesV18FormatDetectionAndReadAllLinesSemantics(string text, bool json, int rows)
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, text, new UTF8Encoding(true));
            SelectedLevelData result = SelectedLevelData.Read(file, "prior JSON", Array.Empty<string>(), false, CancellationToken.None);
            Assert.Equal(json, result.IsJson);
            Assert.Equal(rows, result.Lines.Length);
            Assert.Equal(json, result.WroteJson);
            Assert.Equal(!json, result.WroteLines);
            Assert.Equal(json ? text : "prior JSON", result.Json);
            if (!json) Assert.Equal(File.ReadAllLines(file), result.Lines);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void CachedDataDoesNotPretendToWriteFieldsAndCancelledWorkDoesNotRead()
    {
        var rows = new[] { "resource\r", "", "" };
        SelectedLevelData result = SelectedLevelData.Read("", "json", rows, true, CancellationToken.None);
        Assert.Same(rows, result.Lines);
        Assert.False(result.WroteJson);
        Assert.False(result.WroteLines);
        Assert.Throws<OperationCanceledException>(() => SelectedLevelData.Read("missing", "", rows, false, new CancellationToken(true)));
        Assert.Throws<FileNotFoundException>(() => SelectedLevelData.Read(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), "", rows, false, CancellationToken.None));
    }

    [Fact]
    public void SupersededCancelledAndDuplicateHandoffsCannotCommit()
    {
        var handoff = new SelectedLevelHandoff();
        int first = handoff.Begin(), second = handoff.Begin();
        Assert.False(handoff.TryConsume(first));
        Assert.True(handoff.TryConsume(second));
        Assert.False(handoff.TryConsume(second));
        int third = handoff.Begin();
        handoff.Cancel();
        Assert.False(handoff.TryConsume(third));
        Assert.True(handoff.TryConsume(handoff.Begin()));
    }

    [Theory]
    [InlineData("{\"version\":18,\"uid\":\"x\"}")]
    [InlineData("{\"version\":\"bad\",\"unknown\":1}")]
    [InlineData("null")]
    [InlineData("")]
    public void PureParserMatchesNativeSettingsValuesWarningsAndFailure(string text)
    {
        FastLoadJsonResult<JsonLevel> native = FastLoadJsonResult<JsonLevel>.Parse(text);
        FastLoadJsonResult<JsonLevel> pure = FastLoadJsonResult<JsonLevel>.ParsePure(text);
        Assert.Equal(native.Failed, pure.Failed);
        Assert.Equal(native.Errors, pure.Errors);
        Assert.Equal(native.Value.version, pure.Value.version);
        Assert.Equal(native.Value.uid, pure.Value.uid);
    }
}
