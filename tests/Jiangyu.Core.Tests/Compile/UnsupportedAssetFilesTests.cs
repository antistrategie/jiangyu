using Jiangyu.Core.Abstractions;
using Jiangyu.Core.Compile;
using Jiangyu.Core.Config;
using Jiangyu.Core.Models;

namespace Jiangyu.Core.Tests.Compile;

public sealed class UnsupportedAssetFilesTests : IDisposable
{
    private readonly string _projectDir = Path.Combine(Path.GetTempPath(), $"jiangyu-unsupported-assets-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_projectDir))
            Directory.Delete(_projectDir, recursive: true);
    }

    private void Touch(string relative)
    {
        var path = Path.Combine(_projectDir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0]);
    }

    [Fact]
    public void AProjectWithoutTheFolder_HasNoErrorOrWarning()
    {
        Assert.Null(AdditionDiscovery.ReplacementsError(_projectDir));
        Assert.Null(AdditionDiscovery.ModelFilesWarning(_projectDir));
    }

    [Fact]
    public void EmptyAndDotfileOnlyReplacementFolders_AreNoError()
    {
        Directory.CreateDirectory(Path.Combine(_projectDir, "assets", "replacements", "textures"));
        Touch("assets/replacements/sprites/.gitkeep");

        Assert.Null(AdditionDiscovery.ReplacementsError(_projectDir));
    }

    [Fact]
    public void ReplacementFiles_AreAnErrorNamingTheFilesAndTheAlternative()
    {
        Touch("assets/replacements/audio/shot.wav");
        Touch("assets/replacements/models/soldier--12/model.gltf");

        var error = AdditionDiscovery.ReplacementsError(_projectDir);

        Assert.NotNull(error);
        Assert.Contains("assets/replacements/audio/shot.wav, assets/replacements/models/soldier--12/model.gltf", error);
        Assert.Contains("assets/<category>/", error);
        Assert.Contains("asset=", error);
    }

    [Fact]
    public async Task Compile_FailsOnReplacementFiles()
    {
        Touch("assets/replacements/textures/skin.png");
        var service = new CompilationService(NullLogSink.Instance, NullProgressSink.Instance);

        var result = await service.CompileAsync(new CompilationInput
        {
            Manifest = ModManifest.CreateDefault("test"),
            Config = new GlobalConfig(),
            ProjectDirectory = _projectDir,
        });

        Assert.False(result.Success);
        Assert.Contains("assets/replacements/textures/skin.png", result.ErrorMessage);
    }

    [Fact]
    public void ModelFilesUnderAssets_AreAWarningThatCountsThem()
    {
        for (var i = 0; i < 7; i++)
            Touch($"assets/models/soldier_{i}/model.gltf");

        var warning = AdditionDiscovery.ModelFilesWarning(_projectDir);

        Assert.NotNull(warning);
        Assert.Contains("7 model file(s)", warning);
        Assert.Contains("and 2 more", warning);
        Assert.Contains("unity/Assets/Prefabs/", warning);
    }
}
