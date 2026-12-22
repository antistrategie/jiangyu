using Jiangyu.Core.Compile;

namespace Jiangyu.Core.Tests.Compile;

public sealed class AssetBundlePlanTests : IDisposable
{
    private readonly string _dir;

    public AssetBundlePlanTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"jiangyu-bundle-plan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static AddedAsset Unread(string name, string extension)
        => new() { Name = name, SourceFilePath = $"unused{extension}" };

    private AddedAsset Texture(string name, string content = "png", bool isStandingPortrait = false)
    {
        var path = Path.Combine(_dir, $"{name}.png");
        File.WriteAllText(path, content);
        return new() { Name = name, SourceFilePath = path, IsStandingPortrait = isStandingPortrait };
    }

    private static AssetBundlePlan Build(
        string bundleName = "mymod",
        AddedAsset[]? textures = null,
        AddedAsset[]? sprites = null,
        AddedAsset[]? audio = null)
        => AssetBundlePlan.Build(bundleName, textures ?? [], sprites ?? [], audio ?? []);

    private static string[] TextureLine(AssetBundlePlan plan)
        => plan.PlanText.Split('\n').Single(line => line.StartsWith("texture\t", StringComparison.Ordinal)).Split('\t');

    [Fact]
    public void AudioGroupsByCharacterPrefix()
    {
        var plan = Build(audio:
        [
            Unread("cheyanne__BarrackEntrance", ".wav"),
            Unread("cheyanne__Bedroom", ".wav"),
            Unread("robella__BarrackEntrance", ".wav"),
        ]);

        Assert.Equal(["mymod__audio__cheyanne", "mymod__audio__robella"], plan.BundleFiles);
        Assert.Contains("audio\tcheyanne__BarrackEntrance\tmymod__audio__cheyanne", plan.PlanText);
        Assert.Contains("audio\trobella__BarrackEntrance\tmymod__audio__robella", plan.PlanText);
    }

    [Fact]
    public void TextureLineNamesTheBundleAndTheSourceFile()
    {
        var texture = Texture("cheyanne__art");

        var line = TextureLine(Build(textures: [texture]));

        Assert.Equal("cheyanne__art", line[1]);
        Assert.Equal("mymod__textures__cheyanne", line[2]);
        Assert.Equal(texture.SourceFilePath, line[5]);
    }

    [Fact]
    public void PortraitSamplingChangesTheBakeHashWithoutChangingBundleGrouping()
    {
        var ordinary = Build(textures: [Texture("character__art")]);
        var portrait = Build(textures: [Texture("character__art", isStandingPortrait: true)]);

        Assert.Equal(ordinary.BundleFiles, portrait.BundleFiles);
        Assert.NotEqual(TextureLine(ordinary)[3], TextureLine(portrait)[3]);
        Assert.Equal("default", TextureLine(ordinary)[4]);
        Assert.Equal("standing-portrait", TextureLine(portrait)[4]);
    }

    [Fact]
    public void UnprefixedNamesFallBackToTheCategoryBundle()
    {
        var plan = Build(
            audio: [Unread("gunshot", ".wav")],
            textures: [Texture("bare_texture")]);

        Assert.Equal(["mymod__audio", "mymod__textures"], plan.BundleFiles);
    }

    [Fact]
    public void SpritesShareOneBundle()
    {
        var plan = Build(sprites: [Unread("cheyanne__icon", ".png"), Unread("robella__icon", ".png")]);

        Assert.Equal(["mymod__sprites"], plan.BundleFiles);
        Assert.Contains("sprites\tmymod__sprites\n", plan.PlanText);
    }

    [Fact]
    public void BundleFileNamesAreLowercase()
    {
        var plan = Build(bundleName: "MyMod", audio: [Unread("Cheyanne__Line", ".wav")]);

        Assert.Equal(["mymod__audio__cheyanne"], plan.BundleFiles);
    }

    [Fact]
    public void TextureContentChangeChangesItsHash()
    {
        var before = TextureLine(Build(textures: [Texture("skin", "one")]))[3];
        var after = TextureLine(Build(textures: [Texture("skin", "two")]))[3];
        var restored = TextureLine(Build(textures: [Texture("skin", "one")]))[3];

        Assert.NotEqual(before, after);
        Assert.Equal(before, restored);
    }

    [Fact]
    public void PlanTextCarriesTheVersionHeader()
    {
        var plan = Build(audio: [Unread("a__b", ".wav")]);

        Assert.StartsWith("jiangyu-bundle-plan 3\n", plan.PlanText);
    }
}
