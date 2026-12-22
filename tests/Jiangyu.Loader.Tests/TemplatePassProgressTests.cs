using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class TemplatePassProgressTests
{
    private static TemplatePassStep Clones(string type) => new(type, Clones: true, 1);
    private static TemplatePassStep Patches(string type) => new(type, Clones: false, 1);

    [Fact]
    public void EveryStepMovesItForwardToTheEnd()
    {
        var progress = new TemplatePassProgress(new[]
        {
            ("SkillTemplate", true, 250), ("SkillTemplate", false, 2500), ("ArmyTemplate", false, 5),
        }, secondsToLoad: 0);

        Assert.Equal(0, progress.Fraction);
        var last = 0.0;
        foreach (var step in new[] { Clones("SkillTemplate"), Patches("SkillTemplate"), Patches("ArmyTemplate") })
        {
            progress.Done(step);
            Assert.True(progress.Fraction > last);
            last = progress.Fraction;
        }
        Assert.Equal(1, last, precision: 9);
    }

    // The late pass goes over a type again when it was not live the first time.
    [Fact]
    public void ATypeGoneOverTwiceCountsOnce()
    {
        var progress = new TemplatePassProgress(new[] { ("SkillTemplate", true, 1), ("WeaponTemplate", true, 1) }, secondsToLoad: 0);

        progress.Done(Clones("SkillTemplate"));
        progress.Done(Clones("SkillTemplate"));
        progress.Done(Patches("SkillTemplate"));

        Assert.Equal(0.5, progress.Fraction, precision: 9);
    }

    [Fact]
    public void ASmallModTakesLittleOfTheBarAndALargeOneMostOfIt()
    {
        foreach (var secondsToLoad in new double?[] { 0, null })
        {
            var small = new TemplatePassProgress(new[] { ("SkillTemplate", true, 1), ("SkillTemplate", false, 5) }, secondsToLoad);
            var large = new TemplatePassProgress(
                Enumerable.Range(0, 65).Select(i => ($"Type{i}", i % 2 == 0, i % 2 == 0 ? 45 : 500)), secondsToLoad);

            Assert.InRange(small.ShareOfLoading, 0.001, 0.05);
            Assert.InRange(large.ShareOfLoading, 0.8, 0.99);
        }
    }

    // The film was skipped with most of the game's data still to load.
    [Fact]
    public void WhatIsStillToLoadComesAheadOfThePass()
    {
        var work = new[] { ("SkillTemplate", true, 250) };
        var progress = new TemplatePassProgress(work, secondsToLoad: 6);

        Assert.True(progress.ShareOfLoading > new TemplatePassProgress(work, secondsToLoad: 0).ShareOfLoading);
        progress.Loading(6);
        Assert.Equal(0, progress.Fraction);
        progress.Loading(3);
        var half = progress.Fraction;
        Assert.InRange(half, 0.45, 0.5);
        progress.Loading(0);
        Assert.Equal(2 * half, progress.Fraction, precision: 9);
        progress.Done(Clones("SkillTemplate"));
        Assert.Equal(1, progress.Fraction, precision: 9);
    }

    [Fact]
    public void APassWithNothingToDoIsDone()
    {
        var progress = new TemplatePassProgress(Array.Empty<(string, bool, int)>(), secondsToLoad: 0);

        Assert.Equal(1, progress.Fraction);
        Assert.Equal(0, progress.ShareOfLoading);
    }
}
