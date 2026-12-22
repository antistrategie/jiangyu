using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class PackagedAssetLookupTests
{
    private sealed record Asset(string Path);

    private readonly Dictionary<string, Asset> _packaged = new();
    private readonly List<(string Name, Asset Asset)> _memory = new();
    private readonly HashSet<Asset> _unloaded = new();
    private readonly List<string> _loads = new();
    private int _lists;

    private PackagedAssetLookup<Asset> Lookup(params string[] paths)
    {
        foreach (var path in paths)
            _packaged[path] = new Asset(path);
        return new PackagedAssetLookup<Asset>(
            PackagedAssetPaths.Parse(PackagedAssetPathsTests.File(paths)),
            () =>
            {
                _lists++;
                return _memory.ToList();
            },
            path =>
            {
                _loads.Add(path);
                return _packaged[path];
            },
            asset => !_unloaded.Contains(asset));
    }

    private void InMemory(string name, string path) => _memory.Add((name, _packaged[path]));

    private static string[] Paths(IEnumerable<Asset> assets) => assets.Select(asset => asset.Path).ToArray();

    [Fact]
    public void AnAssetInMemoryIsFoundByItsNameWithoutALoad()
    {
        var lookup = Lookup("data/a", "data/b");
        InMemory("B", "data/b");
        InMemory("a", "data/a");

        Assert.Equal(new[] { "data/a", "data/b" }, Paths(lookup.In("data")));
        Assert.Empty(_loads);
        Assert.Equal(1, _lists);
    }

    [Fact]
    public void AMissingAssetIsLoadedOnceAndKeepsItsPlace()
    {
        var lookup = Lookup("data/a", "data/b", "data/c");
        InMemory("a", "data/a");
        InMemory("c", "data/c");

        Assert.Equal(new[] { "data/a", "data/b", "data/c" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/a", "data/b", "data/c" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/b" }, _loads);
    }

    // Listing takes longer than a load, and a folder can have thousands of paths to load.
    [Fact]
    public void WhatIsInMemoryIsListedOnceForACallHoweverMuchIsMissing()
    {
        var lookup = Lookup("data/a", "data/b", "data/c", "data/picture");
        _packaged["data/picture"] = null!;

        lookup.In("data");
        Assert.Equal(1, _lists);

        lookup.In("data");
        Assert.Equal(1, _lists);
    }

    // Two barks of one name: only their paths tell them apart, even with one of them in memory.
    [Fact]
    public void ANameSharedByTwoPathsIsLoadedByPath()
    {
        var lookup = Lookup("data/bog/hit", "data/pike/hit");
        InMemory("hit", "data/pike/hit");

        Assert.Equal(new[] { "data/bog/hit", "data/pike/hit" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/bog/hit", "data/pike/hit" }, _loads);
        Assert.Equal(0, _lists);
    }

    [Fact]
    public void ANameSharedByTwoAssetsInMemoryIsLoadedByPath()
    {
        var lookup = Lookup("data/a", "other/b");
        InMemory("a", "data/a");
        InMemory("A", "other/b");

        Assert.Equal(new[] { "data/a" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/a" }, _loads);
    }

    [Fact]
    public void WhatCameIntoMemorySinceTheLastListIsFound()
    {
        var lookup = Lookup("data/a", "more/b", "more/c");
        InMemory("a", "data/a");
        lookup.In("data");

        InMemory("b", "more/b");
        InMemory("c", "more/c");

        Assert.Equal(new[] { "more/b", "more/c" }, Paths(lookup.In("more")));
        Assert.Empty(_loads);
        Assert.Equal(2, _lists);
    }

    [Fact]
    public void AnAssetThatLeftMemoryIsLoadedAgain()
    {
        var lookup = Lookup("data/a", "data/b");
        InMemory("a", "data/a");
        lookup.In("data");
        _loads.Clear();

        _unloaded.Add(_packaged["data/a"]);
        _unloaded.Add(_packaged["data/b"]);
        _memory.Clear();
        _packaged["data/a"] = new Asset("data/a again");
        _packaged["data/b"] = new Asset("data/b again");

        Assert.Equal(new[] { "data/a again", "data/b again" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/a", "data/b" }, _loads);
    }

    // A texture among the templates.
    [Fact]
    public void APathWithNothingToFindIsLeftOutAndAskedForOnce()
    {
        var lookup = Lookup("data/a", "data/picture");
        InMemory("a", "data/a");
        _packaged["data/picture"] = null!;

        Assert.Equal(new[] { "data/a" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/a" }, Paths(lookup.In("data")));
        Assert.Equal(new[] { "data/picture" }, _loads);
    }
}
