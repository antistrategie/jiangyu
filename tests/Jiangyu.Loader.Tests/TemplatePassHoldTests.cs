using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class TemplatePassHoldTests
{
    private static readonly TemplatePassStep Skills = new("SkillTemplate", Clones: true, 1);
    private static readonly TemplatePassStep Weapons = new("WeaponTemplate", Clones: false, 2);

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
        hold.Begin(trigger =>
        {
            triggers.Add(trigger);
            return new[] { Skills, Weapons };
        });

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
        IEnumerable<TemplatePassStep> Pass()
        {
            runs++;
            Assert.False(hold.Holding);
            Assert.False(hold.Release("nested"));
            yield return Skills;
            Assert.False(hold.Holding);
            Assert.False(hold.Release("nested"));
        }
        hold.Begin(_ => Pass());

        hold.Release("outer");

        Assert.Equal(1, runs);
    }

    [Fact]
    public void ThePassStopsBetweenStepsAndIsHeldUntilTheLast()
    {
        var hold = Ready();
        var finished = false;
        IEnumerable<TemplatePassStep> Pass()
        {
            yield return Skills;
            yield return Weapons;
            finished = true;
        }
        hold.Begin(_ => Pass());
        var done = new List<TemplatePassStep>();

        Assert.False(hold.UnderWay);
        Assert.True(hold.Advance("bar", TimeSpan.Zero, done.Add));
        Assert.True(hold.Holding);
        Assert.True(hold.UnderWay);
        Assert.Equal(new[] { Skills }, done);

        Assert.True(hold.Advance("bar", TimeSpan.Zero, done.Add));
        Assert.True(hold.Holding);
        Assert.False(finished);

        Assert.False(hold.Advance("bar", TimeSpan.Zero, done.Add));
        Assert.True(finished);
        Assert.False(hold.Holding);
        Assert.False(hold.UnderWay);
        Assert.Equal(new[] { Skills, Weapons }, done);
        Assert.False(hold.Advance("bar", TimeSpan.Zero, done.Add));
    }

    [Fact]
    public void StepsShareAFrameUntilItsBudgetIsUsedUp()
    {
        var hold = Ready();
        hold.Begin(_ => new[] { Skills, Weapons });
        var done = new List<TemplatePassStep>();

        Assert.False(hold.Advance("bar", TimeSpan.FromMinutes(1), done.Add));

        Assert.Equal(new[] { Skills, Weapons }, done);
    }

    // Something asks for a modded template between two frames of the pass.
    [Fact]
    public void AReleaseBetweenStepsRunsTheRestAtOnce()
    {
        var hold = Ready();
        var ran = new List<string>();
        IEnumerable<TemplatePassStep> Pass(string trigger)
        {
            ran.Add($"first for {trigger}");
            yield return Skills;
            ran.Add("second");
            yield return Weapons;
            ran.Add("last");
        }
        hold.Begin(Pass);

        hold.Advance("bar", TimeSpan.Zero, _ => { });
        Assert.True(hold.Release("load of SkillTemplate"));

        Assert.Equal(new[] { "first for bar", "second", "last" }, ran);
        Assert.False(hold.Holding);
        Assert.False(hold.Advance("bar", TimeSpan.Zero, _ => { }));
    }

    // The scene polls retry what a failed pass left pending, so it must not stay held, and the
    // scopes it opened have to close.
    [Fact]
    public void APassThatThrowsIsOverAndClosesItsScopes()
    {
        var hold = Ready();
        var closed = false;
        IEnumerable<TemplatePassStep> Pass()
        {
            try
            {
                yield return Skills;
                throw new InvalidOperationException("broken");
            }
            finally
            {
                closed = true;
            }
        }
        hold.Begin(_ => Pass());

        Assert.True(hold.Advance("bar", TimeSpan.Zero, _ => { }));
        Assert.False(closed);
        Assert.Throws<InvalidOperationException>(() => hold.Release("load"));

        Assert.True(closed);
        Assert.False(hold.Holding);
        Assert.False(hold.UnderWay);
        Assert.False(hold.Release("again"));
    }

    // The loading bar is told of each step, and an error there is not one of the pass.
    [Fact]
    public void AnErrorInTheReportOfAStepLeavesTheRestOfThePassToRun()
    {
        var hold = Ready();
        var applied = new List<string>();
        IEnumerable<TemplatePassStep> Pass()
        {
            foreach (var type in new[] { "SkillTemplate", "ArmyTemplate" })
            {
                applied.Add(type);
                yield return new TemplatePassStep(type, Clones: true, 1);
            }
        }
        hold.Begin(_ => Pass());

        Assert.Throws<InvalidOperationException>(
            () => hold.Advance("bar", TimeSpan.Zero, _ => throw new InvalidOperationException()));
        Assert.True(hold.UnderWay);
        Assert.True(hold.Release("bar, after an error"));

        Assert.Equal(new[] { "SkillTemplate", "ArmyTemplate" }, applied);
    }

    [Fact]
    public void ACancelledHoldLeavesThePassToTheStartupEntryPoints()
    {
        var hold = Ready();
        var runs = 0;
        hold.Begin(_ =>
        {
            runs++;
            return Array.Empty<TemplatePassStep>();
        });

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
        hold.Begin(_ =>
        {
            runs++;
            return Array.Empty<TemplatePassStep>();
        });

        Assert.False(hold.Release("load of SkillTemplate"));
        hold.StartupReached();

        Assert.False(hold.Holding);
        Assert.False(hold.Advance("loading step", TimeSpan.Zero, _ => { }));
        Assert.Equal(0, runs);
    }

    // The loading screen's quotes are edited as the game reads them, which is ahead of the bar.
    [Fact]
    public void WorkAheadOfThePassRunsAsAStepAndLeavesThePassHeld()
    {
        var hold = Ready();
        var passes = 0;
        IEnumerable<TemplatePassStep> Pass()
        {
            passes++;
            yield return Skills;
            yield return Weapons;
        }
        hold.Begin(_ => Pass());
        var ran = 0;
        void Work()
        {
            ran++;
            Assert.False(hold.Holding);
            Assert.False(hold.Release("nested"));
        }

        hold.RunAhead(Work);
        Assert.Equal(1, ran);
        Assert.Equal(0, passes);
        Assert.True(hold.Holding);
        Assert.False(hold.UnderWay);

        Assert.Throws<InvalidOperationException>(() => hold.RunAhead(() => throw new InvalidOperationException()));
        Assert.True(hold.Holding);

        hold.Advance("bar", TimeSpan.Zero, _ => { });
        hold.RunAhead(Work);
        hold.Release("rest");
        hold.RunAhead(Work);
        Assert.Equal(1, ran);
        Assert.Equal(1, passes);
    }

    [Fact]
    public void NothingRunsAheadOfThePassBeforeItCouldRunItself()
    {
        var hold = new TemplatePassHold();
        hold.Begin(_ => new[] { Skills });

        hold.RunAhead(() => Assert.Fail("ran too soon"));

        Assert.True(hold.Holding);
    }
}
