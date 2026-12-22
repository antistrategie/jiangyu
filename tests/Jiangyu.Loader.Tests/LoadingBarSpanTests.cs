using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class LoadingBarSpanTests
{
    [Theory]
    [InlineData(2, 9, 0.95)]
    [InlineData(2, 9, 0.02)]
    [InlineData(2, 20, 0.5)]
    [InlineData(4, 9, 0.9)]
    public void TheSpanTakesItsShareAndTheGamesStepsFillTheRest(float progress, int max, double share)
    {
        var bar = LoadingBarSpan.Open(progress, max, share)!.Value;
        var remaining = max - 1 - progress;

        Assert.Equal(progress, bar.At(0));
        // The whole steps the bar counts in round the share up.
        Assert.InRange(bar.Steps, share / (1 - share) * remaining, share / (1 - share) * remaining + 1);
        Assert.Equal(max + bar.Steps - 1, bar.At(1) + remaining);
    }

    [Fact]
    public void AFractionOutsideTheSpanIsKeptInside()
    {
        var bar = LoadingBarSpan.Open(2, 9, 0.9)!.Value;

        Assert.Equal(bar.At(0), bar.At(-1));
        Assert.Equal(bar.At(1), bar.At(2));
    }

    [Theory]
    [InlineData(8, 9, 0.5)]
    [InlineData(1, 1, 0.5)]
    [InlineData(1, 0, 0.5)]
    [InlineData(2, 9, 0)]
    [InlineData(2, 9, 1)]
    [InlineData(2, 9, double.NaN)]
    public void ABarWithNoRoomIsLeftAlone(float progress, int max, double share)
        => Assert.Null(LoadingBarSpan.Open(progress, max, share));
}
