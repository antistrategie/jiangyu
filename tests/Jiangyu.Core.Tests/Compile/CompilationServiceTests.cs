using Jiangyu.Core.Compile;
using Jiangyu.Core.Unity;
using Jiangyu.Core.Abstractions;
using AssetRipper.Primitives;

namespace Jiangyu.Core.Tests.Compile;

public class CollectAssetFilesTests
{
    [Fact]
    public void NonexistentDirectory_ReturnsEmpty()
    {
        var result = CompilationService.CollectAssetFiles("/nonexistent/path/that/does/not/exist");
        Assert.Empty(result);
    }

    [Fact]
    public void MatchesMultiplePatterns()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"jiangyu-test-{Guid.NewGuid()}");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "a.glb"), []);
            File.WriteAllBytes(Path.Combine(dir, "b.gltf"), []);
            File.WriteAllBytes(Path.Combine(dir, "c.txt"), []);

            var result = CompilationService.CollectAssetFiles(dir, "*.glb", "*.gltf");

            Assert.Equal(2, result.Length);
            Assert.Contains(result, f => f.EndsWith("a.glb"));
            Assert.Contains(result, f => f.EndsWith("b.gltf"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ResultsAreSorted()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"jiangyu-test-{Guid.NewGuid()}");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "c.glb"), []);
            File.WriteAllBytes(Path.Combine(dir, "a.glb"), []);
            File.WriteAllBytes(Path.Combine(dir, "b.glb"), []);

            var result = CompilationService.CollectAssetFiles(dir, "*.glb");

            Assert.Equal(3, result.Length);
            Assert.True(string.Compare(result[0], result[1], StringComparison.Ordinal) < 0);
            Assert.True(string.Compare(result[1], result[2], StringComparison.Ordinal) < 0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class UnityVersionValidationServiceTests
{
    [Theory]
    [InlineData("/opt/Unity/Hub/Editor/6000.0.63f1/Editor/Unity", "6000.0.63f1")]
    [InlineData("C:\\Program Files\\Unity\\Hub\\Editor\\6000.0.63f1\\Editor\\Unity.exe", "6000.0.63f1")]
    [InlineData("Unity 6000.0.63f1", "6000.0.63f1")]
    public void TryParseUnityVersionFromText_FindsUnityVersion(string text, string expected)
    {
        var success = UnityVersionValidationService.TryParseUnityVersionFromText(text, out var version);

        Assert.True(success);
        Assert.Equal(expected, version.ToString());
    }

    [Theory]
    [InlineData("/opt/Unity/Hub/Editor/current/Editor/Unity")]
    [InlineData("not a unity version")]
    [InlineData("6000")]
    public void TryParseUnityVersionFromText_RejectsNonVersionText(string text)
    {
        var success = UnityVersionValidationService.TryParseUnityVersionFromText(text, out _);

        Assert.False(success);
    }

    [Fact]
    public async Task ValidateAsync_FailsWhenEditorDoesNotMatchGame()
    {
        var service = new UnityVersionValidationService(
            NullLogSink.Instance,
            _ => ParseVersion("6000.0.63f1"),
            _ => Task.FromResult<UnityVersion?>(ParseVersion("6000.0.55f1")));

        var result = await service.ValidateAsync("/fake/Menace_Data", "/fake/Unity");

        Assert.False(result.Success);
        Assert.Equal("6000.0.63f1", result.GameVersion?.ToString());
        Assert.Equal("6000.0.55f1", result.EditorVersion?.ToString());
        Assert.Contains("does not match MENACE", result.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_SucceedsWhenEditorMatchesGame()
    {
        var service = new UnityVersionValidationService(
            NullLogSink.Instance,
            _ => ParseVersion("6000.0.63f1"),
            _ => Task.FromResult<UnityVersion?>(ParseVersion("6000.0.63f1")));

        var result = await service.ValidateAsync("/fake/Menace_Data", "/fake/Unity");

        Assert.True(result.Success);
        Assert.Equal("6000.0.63f1", result.GameVersion?.ToString());
        Assert.Equal("6000.0.63f1", result.EditorVersion?.ToString());
        Assert.Null(result.ErrorMessage);
    }

    private static UnityVersion ParseVersion(string value) => UnityVersion.Parse(value);
}

public class HasAnyAssetSourcesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"jiangyu-asset-sources-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private void Write(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47]);
    }

    [Fact]
    public void ReturnsFalse_WhenNoAssetDirectoryExists()
    {
        Assert.False(CompilationService.HasAnyAssetSources(_root));
    }

    [Fact]
    public void ReturnsFalse_WhenOnlyEmptySubdirectoriesExist()
    {
        // Scaffolding tools may pre-create assets/additions/textures/ etc.
        // Empty subdirectories must not trigger the asset index requirement.
        Directory.CreateDirectory(Path.Combine(_root, "assets", "additions", "textures"));
        Directory.CreateDirectory(Path.Combine(_root, "assets", "sprites"));

        Assert.False(CompilationService.HasAnyAssetSources(_root));
    }

    [Fact]
    public void ReturnsTrue_WhenAdditionRootHasFile()
    {
        Write("assets/additions/new_prop.glb");

        Assert.True(CompilationService.HasAnyAssetSources(_root));
    }

    [Fact]
    public void ReturnsTrue_WhenCategoryFolderUnderAssetsHasFile()
    {
        Write("assets/sprites/lrm5/icon.png");

        Assert.True(CompilationService.HasAnyAssetSources(_root));
    }

    [Fact]
    public void ReturnsFalse_ForAFileUnderAssetsOutsideAnyCategoryFolder()
    {
        Write("assets/notes/readme.txt");

        Assert.False(CompilationService.HasAnyAssetSources(_root));
    }
}

public sealed class HasCompileInputsTests : IDisposable
{
    private readonly string _projectDir = Path.Combine(Path.GetTempPath(), $"jiangyu-inputs-{Guid.NewGuid():N}");

    public HasCompileInputsTests() => Directory.CreateDirectory(_projectDir);

    public void Dispose()
    {
        if (Directory.Exists(_projectDir))
            Directory.Delete(_projectDir, recursive: true);
    }

    private void Write(string relativePath, string content = "")
    {
        var path = Path.Combine(_projectDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void IsFalse_ForAnEmptyProject()
    {
        Assert.False(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsTrue_WhenThereAreAssetInputs()
    {
        Assert.True(CompilationService.HasCompileInputs(_projectDir, 1));
    }

    [Fact]
    public void IsTrue_ForATemplatesOnlyMod()
    {
        Write("templates/patch.kdl", "patch");

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsTrue_ForALocalesOnlyMod()
    {
        Write("locales/fr.po", "msgid \"\"");

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsTrue_ForACodeOnlyMod()
    {
        Write("code/Mod.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("code/Mod.cs", "public sealed class Mod { }");

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsTrue_ForAUnityPrefabOnlyMod()
    {
        Write("unity/Assets/Prefabs/thing/main.prefab");

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsTrue_ForAUxmlOnlyMod()
    {
        Write("unity/Assets/UI/panel.uxml", "<ui:UXML />");

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsTrue_ForAnIconOnlyMod()
    {
        Write("unity/Assets/UI/Icons/badge.png");

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Theory]
    [InlineData("assets/additions/prefabs/thing.bundle")]
    [InlineData("assets/prefabs/thing.bundle")]
    public void IsTrue_ForAPrebuiltPrefabBundleOnlyMod(string bundlePath)
    {
        Write(bundlePath);

        Assert.True(CompilationService.HasCompileInputs(_projectDir, 0));
    }

    [Fact]
    public void IsFalse_ForAScaffoldedCodeProjectWithNoSource()
    {
        Write("code/Mod.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        Assert.False(CompilationService.HasCompileInputs(_projectDir, 0));
    }
}
