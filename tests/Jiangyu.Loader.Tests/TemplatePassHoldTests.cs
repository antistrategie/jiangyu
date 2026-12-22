using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class TemplatePassHoldTests
{
    private static TemplatePassHold Ready()
    {
        var hold = new TemplatePassHold();
        hold.StartupReached();
        return hold;
    }

    [Fact]
    public void ReleaseRunsThePassOnceAndNamesItsTrigger()
    {
        var hold = Ready();
        var triggers = new List<string>();
        hold.Begin(triggers.Add);

        Assert.True(hold.Holding);
        Assert.True(hold.Release("first"));
        Assert.False(hold.Release("second"));

        Assert.False(hold.Holding);
        Assert.Equal(new[] { "first" }, triggers);
    }

    // The pass looks modded templates up itself, which asks for a release again.
    [Fact]
    public void AReleaseFromInsideThePassDoesNotRunItAgain()
    {
        var hold = Ready();
        var runs = 0;
        hold.Begin(_ =>
        {
            runs++;
            Assert.False(hold.Holding);
            hold.Release("nested");
        });

        hold.Release("outer");

        Assert.Equal(1, runs);
    }

    [Fact]
    public void ACancelledHoldLeavesThePassToTheStartupEntryPoints()
    {
        var hold = Ready();
        var runs = 0;
        hold.Begin(_ => runs++);

        hold.Cancel();
        hold.Release("load of SkillTemplate");

        Assert.False(hold.Holding);
        Assert.Equal(0, runs);
    }

    [Fact]
    public void NothingIsHeldUntilItBegins()
    {
        var hold = Ready();

        hold.Release("startup");

        Assert.False(hold.Holding);
    }

    // A mod's OnInit can look a template up, before the game is ready for the pass.
    [Fact]
    public void AReleaseAheadOfTheStartupEntryPointCancelsTheHold()
    {
        var hold = new TemplatePassHold();
        var runs = 0;
        hold.Begin(_ => runs++);

        Assert.False(hold.Release("load of SkillTemplate"));
        hold.StartupReached();

        Assert.False(hold.Holding);
        Assert.False(hold.Release("loading step"));
        Assert.Equal(0, runs);
    }
}
