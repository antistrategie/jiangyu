using Jiangyu.Core.Assets;

namespace Jiangyu.Core.Tests.Glb;

public class StandardChannelMapTests
{
    [Theory]
    [InlineData("_BaseColorMap", "BaseColor")]
    [InlineData("_MainTex", "BaseColor")]
    [InlineData("_BaseMap", "BaseColor")]
    [InlineData("_NormalMap", "Normal")]
    [InlineData("_BumpMap", "Normal")]
    [InlineData("_MetallicGlossMap", "MetallicRoughness")]
    [InlineData("_EmissionMap", "Emissive")]
    [InlineData("_OcclusionMap", "Occlusion")]
    public void KnownProperties_MapToExpectedChannels(string property, string expectedChannel)
    {
        Assert.True(ModelExportService.StandardChannelMap.TryGetValue(property, out var channel));
        Assert.Equal(expectedChannel, channel);
    }

    [Theory]
    [InlineData("_MaskMap")]
    [InlineData("_Effect_Map")]
    [InlineData("_DetailAlbedoMap")]
    public void NonStandardProperties_NotMapped(string property)
    {
        Assert.False(ModelExportService.StandardChannelMap.ContainsKey(property));
    }

    [Fact]
    public void Lookup_IsCaseInsensitive()
    {
        Assert.True(ModelExportService.StandardChannelMap.ContainsKey("_basecolormap"));
        Assert.True(ModelExportService.StandardChannelMap.ContainsKey("_NORMALMAP"));
    }
}
