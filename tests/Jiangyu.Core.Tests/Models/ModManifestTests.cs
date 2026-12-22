using Jiangyu.Core.Compile;
using Jiangyu.Core.Models;
using Jiangyu.Shared.Bundles;

namespace Jiangyu.Core.Tests.Models;

public class ModManifestTests
{
    [Fact]
    public void CreateDefault_SetsNameAndDefaults()
    {
        var manifest = ModManifest.CreateDefault("TestMod");

        Assert.Equal("TestMod", manifest.Name);
        Assert.Equal("0.1.0", manifest.Version);
        // The Jiangyu requirement is stamped at compile (compiledForJiangyu), not seeded
        // into the scaffold, so a fresh manifest declares no dependencies.
        Assert.Null(manifest.Depends);
    }

    [Fact]
    public void Roundtrip_PreservesAllFields()
    {
        var original = new ModManifest
        {
            Name = "My Mod",
            Version = "1.2.3",
            Author = "Test Author",
            Description = "A test mod",
            Depends = ["Jiangyu >= 1.0.0", "OtherMod >= 2.0"],
            OptionalDepends = ["WeaponPack >= 2.0.0"],
            Conflicts = ["IncompatibleMod"],
        };

        var json = original.ToJson();
        var restored = ModManifest.FromJson(json);
        var loaded = LoaderManifest.FromJson(json)!;

        Assert.Equal(original.Name, restored.Name);
        Assert.Equal(original.Version, restored.Version);
        Assert.Equal(original.Author, restored.Author);
        Assert.Equal(original.Description, restored.Description);
        Assert.Equal(original.Depends, restored.Depends);
        Assert.Equal(original.OptionalDepends, restored.OptionalDepends);
        Assert.Equal(original.Conflicts, restored.Conflicts);
        Assert.Equal(original.Depends, loaded.Depends);
        Assert.Equal(original.OptionalDepends, loaded.OptionalDepends);
        Assert.Equal(original.Conflicts, loaded.Conflicts);
    }

    [Fact]
    public void FromJson_MinimalJson_NullableFieldsDefaultToNull()
    {
        var json = """{"name": "Minimal"}""";
        var manifest = ModManifest.FromJson(json);

        Assert.Equal("Minimal", manifest.Name);
        Assert.Null(manifest.Author);
        Assert.Null(manifest.Description);
    }

    // Loaders up to 1.4.16 match every texture by name when the field is missing.
    [Fact]
    public void ACompiledManifestTellsOlderLoadersToReplaceNoTextures()
    {
        var compiled = CompilationService.CompiledManifest(ModManifest.CreateDefault("MyMod"), "6000.0.1f1");

        Assert.Contains("\"textureReplacements\": []", compiled.ToJson());
    }

    [Fact]
    public void FieldsTheLoaderDoesNotKnow_AreIgnored()
    {
        // A mod compiled by another Jiangyu version may carry fields this one has none for.
        const string json = """
            {
                "name": "MyMod",
                "version": "1.2.3",
                "meshes": { "body": { "source": "x", "compiled": { "boneNames": ["Hips"] } } },
                "textureReplacements": ["portrait"]
            }
            """;

        var loaded = LoaderManifest.FromJson(json);

        Assert.NotNull(loaded);
        Assert.Equal("MyMod", loaded.Name);
        Assert.Equal("1.2.3", loaded.Version);
    }
}
