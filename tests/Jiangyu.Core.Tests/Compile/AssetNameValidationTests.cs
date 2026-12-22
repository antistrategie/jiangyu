using Jiangyu.Core.Compile;

namespace Jiangyu.Core.Tests.Compile;

public class AssetNameValidationTests
{
    private static AddedAsset Asset(string name, string source = "unused")
        => new() { Name = name, SourceFilePath = source };

    private static List<string> Find(
        AddedAsset[]? audio = null,
        AddedAsset[]? sprites = null,
        AddedAsset[]? textures = null,
        string bundleName = "mymod",
        string[]? prefabStems = null)
        => AssetNameValidation.FindConflicts(audio ?? [], sprites ?? [], textures ?? [], bundleName, prefabStems ?? []);

    [Fact]
    public void DisjointNamesProduceNoConflicts()
    {
        var conflicts = Find(
            audio: [Asset("cheyanne__hello")],
            sprites: [Asset("portrait")],
            textures: [Asset("skin")],
            prefabStems: ["cheyanne/main"]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void DuplicateNameAcrossSourcesIsAConflictNamingBoth()
    {
        var conflicts = Find(audio:
        [
            Asset("hello", "assets/audio/hello.wav"),
            Asset("hello", "assets/additions/audio/hello.wav"),
        ]);

        var conflict = Assert.Single(conflicts);
        Assert.Contains("audio name 'hello'", conflict);
        Assert.Contains("assets/audio/hello.wav", conflict);
        Assert.Contains("assets/additions/audio/hello.wav", conflict);
    }

    [Fact]
    public void DuplicateSpriteAndTextureNamesAreConflicts()
    {
        var conflicts = Find(
            sprites: [Asset("icon", "a.png"), Asset("icon", "b.png")],
            textures: [Asset("skin", "a.png"), Asset("skin", "b.png")]);

        Assert.Contains(conflicts, c => c.Contains("sprite name 'icon'"));
        Assert.Contains(conflicts, c => c.Contains("texture name 'skin'"));
    }

    [Fact]
    public void ASpriteAndATextureMayShareAName()
    {
        Assert.Empty(Find(textures: [Asset("icon")], sprites: [Asset("icon")]));
    }

    [Fact]
    public void PrefabStemInTheAssetBundleNamespaceIsAConflict()
    {
        // Asset bundles ship as <mod>__<category>[__<group>].bundle, so any prefab
        // flattening onto one of those shapes would clobber it.
        var conflicts = Find(bundleName: "mymod", prefabStems: ["mymod/audio", "mymod__sprites", "mymod/textures/skin"]);

        Assert.Equal(3, conflicts.Count);
    }

    [Fact]
    public void PrefabBundleNameComparisonIsCaseInsensitive()
    {
        Assert.Single(Find(bundleName: "mymod", prefabStems: ["MyMod/Audio"]));
    }

    [Fact]
    public void PrefabStemMerelySharingThePrefixTextIsNoConflict()
    {
        // A mod named after its character keeps the documented Character/Character prefab
        // convention: mymod__mymod is not an asset bundle shape.
        var conflicts = Find(
            bundleName: "mymod",
            prefabStems: ["mymod", "mymodextra", "my/mod", "mymod/mymod", "mymod__voymastina", "mymod/audiolog"]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void CaseOnlyDuplicatesAreConflicts()
    {
        // Staged files, Generated/ assets, and Unity's asset database are all
        // case-insensitive on Windows and macOS, so case-only name pairs clobber there.
        Assert.Single(Find(audio: [Asset("Hello", "assets/audio/Hello.wav"), Asset("hello", "assets/additions/audio/hello.wav")]));
    }
}
