using Jiangyu.Loader.Bundles;
using Xunit;

namespace Jiangyu.Loader.Tests;

// The catalog indexes a bundle from its asset table alone, so what an asset is has to
// follow from its path. These pin that reading, and the stem the object inside answers to.
public class BundleAssetClassificationTests
{
    [Theory]
    [InlineData("assets/jiangyu/staging/additions/audio/lenna__click_bark.wav", "Audio")]
    [InlineData("assets/audio/theme.OGG", "Audio")]
    [InlineData("assets/jiangyu/staging/additions/sprites/asteria__armor__default__icon.png", "Image")]
    [InlineData("assets/textures/skin.tga", "Image")]
    [InlineData("assets/jiangyu/staging/additions/generated/klukai__stand_look_left.asset", "Serialised")]
    [InlineData("assets/prefabs/klukai/default/main.prefab", "Prefab")]
    [InlineData("assets/models/rig.fbx", "Prefab")]
    [InlineData("assets/models/rig.psd", "Prefab")]
    [InlineData("assets/ui/transmog/outfit-modal.uxml", "Other")]
    [InlineData("assets/ui/transmog/outfit-modal", "Other")]
    public void ClassifiesByExtension(string assetName, string expected)
        => Assert.Equal(expected, ModBundleCatalog.ClassifyAssetName(assetName).ToString());

    [Theory]
    [InlineData("assets/jiangyu/staging/additions/audio/weapons__ar__ar_burst_01.wav", "weapons__ar__ar_burst_01")]
    [InlineData("assets/jiangyu/staging/additions/generated/klukai__skin.asset", "klukai__skin")]
    [InlineData("main.prefab", "main")]
    [InlineData("assets/ui/outfit-modal", "outfit-modal")]
    public void StemIsTheLeafWithoutItsExtension(string assetName, string expected)
        => Assert.Equal(expected, ModBundleCatalog.AssetStem(assetName));

    [Fact]
    public void AdditionBundleLoadsByItsPrefabWhenItListsOne()
    {
        var names = new[] { "assets/prefabs/klukai/default/main.prefab", "assets/prefabs/klukai/default/extra.png" };
        Assert.Equal("assets/prefabs/klukai/default/main.prefab", ModBundleCatalog.PrefabEntryName(names));

        var reordered = new[] { "assets/prefabs/klukai/default/extra.png", "assets/prefabs/klukai/default/main.prefab" };
        Assert.Equal("assets/prefabs/klukai/default/main.prefab", ModBundleCatalog.PrefabEntryName(reordered));
    }

    [Fact]
    public void AdditionBundleWithoutAPrefabClaimsNoPrefabKey()
    {
        var ui = new[] { "assets/ui/transmog/outfit-modal.uxml", "assets/ui/transmog/outfit-modal.uss" };
        Assert.Null(ModBundleCatalog.PrefabEntryName(ui));
        Assert.Null(ModBundleCatalog.PrefabEntryName(Array.Empty<string>()));
    }
}
