using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class RepeatedFolderLoadsTests
{
    private readonly RepeatedFolderLoads<string> _folders = new();
    private readonly List<string> _loads = new();

    private string Request(string folder) => _folders.Request(folder, Load);

    private string Load(string folder)
    {
        _loads.Add(folder);
        return "load " + _loads.Count;
    }

    [Fact]
    public void AFoldersSecondRequestLoadsItForEveryLaterOne()
    {
        using var pass = _folders.Begin();

        Assert.Null(Request("Data/Items/"));
        Assert.Equal("load 1", Request("Data/Items/"));
        Assert.Equal("load 1", Request("Data/Items/"));
        Assert.Equal(new[] { "Data/Items/" }, _loads);
    }

    [Fact]
    public void AFolderIsTheSameWithoutItsTrailingSlashAndInAnyCase()
    {
        using var pass = _folders.Begin();

        Assert.Null(Request("Data/Conversations"));
        Assert.Equal("load 1", Request("data/conversations/"));
    }

    [Fact]
    public void AFolderInsideAnotherIsItsOwn()
    {
        using var pass = _folders.Begin();

        Assert.Null(Request("Data/Skills/"));
        Assert.Equal("load 1", Request("Data/Skills/"));
        Assert.Null(Request("Data/Skills/Perks/"));
    }

    [Fact]
    public void NothingIsSharedOutsideAPass()
    {
        Assert.Null(Request("Data/Items/"));
        Assert.Null(Request("Data/Items/"));
        Assert.Empty(_loads);
    }

    [Fact]
    public void ANestedPassSharesTheOuterOnesLoads()
    {
        using (_folders.Begin())
        {
            Request("Data/Items/");
            using (_folders.Begin())
                Assert.Equal("load 1", Request("Data/Items/"));
            Assert.Equal("load 1", Request("Data/Items/"));
        }
    }

    // What a folder holds can change between passes: clones and other mods' templates arrive.
    [Fact]
    public void TheNextPassLoadsAfresh()
    {
        using (_folders.Begin())
        {
            Request("Data/Items/");
            Request("Data/Items/");
        }
        using (_folders.Begin())
        {
            Assert.Null(Request("Data/Items/"));
            Assert.Equal("load 2", Request("Data/Items/"));
        }
    }

    // The shared load goes through the same hook as the requests it answers.
    [Fact]
    public void ARequestFromInsideTheLoadIsLeftToTheEngine()
    {
        using var pass = _folders.Begin();
        Request("Data/Items/");

        string inner = "unset";
        Assert.Equal("outer", _folders.Request("Data/Items/", folder =>
        {
            inner = Request(folder);
            return "outer";
        }));

        Assert.Null(inner);
        Assert.Empty(_loads);
    }

    [Fact]
    public void ALoadThatThrowsIsTriedAgain()
    {
        using var pass = _folders.Begin();
        Request("Data/Items/");

        Assert.Throws<InvalidOperationException>(() =>
            _folders.Request("Data/Items/", _ => throw new InvalidOperationException()));

        Assert.Equal("load 1", Request("Data/Items/"));
    }

    [Fact]
    public void AnEmptyFolderNameIsLeftToTheEngine()
    {
        using var pass = _folders.Begin();

        Assert.Null(Request(""));
        Assert.Null(Request(""));
        Assert.Null(Request(null!));
    }
}
