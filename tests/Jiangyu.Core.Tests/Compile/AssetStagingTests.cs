using Jiangyu.Core.Compile;

namespace Jiangyu.Core.Tests.Compile;

/// <summary>
/// Staging into <c>unity/Assets/Jiangyu/Staging/Additions/</c> must be a
/// content-stable sync: unchanged files (and the Unity <c>.meta</c> GUIDs beside
/// them) survive across builds so Unity's import cache can absorb them, while
/// changed files are rewritten and removed files are cleaned up with their metas.
/// </summary>
public sealed class AssetStagingTests : IDisposable
{
    private readonly string _root;
    private readonly string _sourceDir;
    private readonly string _unityDir;

    public AssetStagingTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"jiangyu-staging-sync-{Guid.NewGuid():N}");
        _sourceDir = Path.Combine(_root, "assets");
        _unityDir = Path.Combine(_root, "unity");
        Directory.CreateDirectory(_sourceDir);
        Directory.CreateDirectory(_unityDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string StagingRoot => Path.Combine(_unityDir, "Assets", "Jiangyu", "Staging");
    private string AudioDir => Path.Combine(StagingRoot, "Additions", "Audio");
    private string SpritesDir => Path.Combine(StagingRoot, "Additions", "Sprites");

    private string WriteSource(string name, string content)
    {
        var path = Path.Combine(_sourceDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static AddedAsset Asset(string name, string sourcePath)
        => new() { Name = name, SourceFilePath = sourcePath };

    private void Sync(IReadOnlyList<AddedAsset>? sprites = null, IReadOnlyList<AddedAsset>? audio = null)
        => AssetBundleBuild.Stage(_unityDir, sprites ?? [], audio ?? []);

    [Fact]
    public void StagesEachKindIntoItsDirectory()
    {
        var wav = WriteSource("clip.wav", "wav-bytes");
        var png = WriteSource("icon.png", "png-bytes");

        Sync(sprites: [Asset("lrm5__icon", png)], audio: [Asset("clip", wav)]);

        Assert.Equal("wav-bytes", File.ReadAllText(Path.Combine(AudioDir, "clip.wav")));
        Assert.Equal("png-bytes", File.ReadAllText(Path.Combine(SpritesDir, "lrm5__icon.png")));
    }

    [Fact]
    public void StagingFoldersTheBuildDoesNotWriteAreRemoved()
    {
        var wav = WriteSource("clip.wav", "wav-bytes");
        var leftover = Path.Combine(StagingRoot, "Other");
        Directory.CreateDirectory(Path.Combine(leftover, "Audio"));
        File.WriteAllText(Path.Combine(leftover, "Audio", "old.wav"), "old");
        File.WriteAllText($"{leftover}.meta", "guid: other");

        Sync(audio: [Asset("clip", wav)]);

        Assert.False(Directory.Exists(leftover));
        Assert.False(File.Exists($"{leftover}.meta"));
        Assert.True(File.Exists(Path.Combine(AudioDir, "clip.wav")));
    }

    [Fact]
    public void UnchangedFileIsNotRewritten()
    {
        var wav = WriteSource("clip.wav", "original!");
        Sync(audio: [Asset("clip", wav)]);

        // Same length and mtime as the source, different content: only a skipped copy
        // leaves this tampered marker in place.
        var staged = Path.Combine(AudioDir, "clip.wav");
        File.WriteAllText(staged, "tampered!");
        File.SetLastWriteTimeUtc(staged, File.GetLastWriteTimeUtc(wav));

        Sync(audio: [Asset("clip", wav)]);

        Assert.Equal("tampered!", File.ReadAllText(staged));
    }

    [Fact]
    public void UnchangedFileKeepsItsMeta()
    {
        var wav = WriteSource("clip.wav", "wav-bytes");
        Sync(audio: [Asset("clip", wav)]);

        var meta = Path.Combine(AudioDir, "clip.wav.meta");
        File.WriteAllText(meta, "guid: stable");

        Sync(audio: [Asset("clip", wav)]);

        Assert.Equal("guid: stable", File.ReadAllText(meta));
    }

    [Fact]
    public void ChangedSourceIsRecopied()
    {
        var wav = WriteSource("clip.wav", "before");
        Sync(audio: [Asset("clip", wav)]);

        WriteSource("clip.wav", "after with different length");
        Sync(audio: [Asset("clip", wav)]);

        Assert.Equal("after with different length", File.ReadAllText(Path.Combine(AudioDir, "clip.wav")));
    }

    [Fact]
    public void SameLengthEditIsRecopied()
    {
        var wav = WriteSource("clip.wav", "aaaa");
        Sync(audio: [Asset("clip", wav)]);

        File.WriteAllText(wav, "bbbb");
        Sync(audio: [Asset("clip", wav)]);

        Assert.Equal("bbbb", File.ReadAllText(Path.Combine(AudioDir, "clip.wav")));
    }

    [Fact]
    public void TimestampPreservingEditIsStillRecopied()
    {
        // The decision is a recorded content hash, never file times: an export pipeline
        // that preserves timestamps (zip extraction, reproducible bakes) must restage.
        var wav = WriteSource("clip.wav", "aaaa");
        var originalMtime = File.GetLastWriteTimeUtc(wav);
        Sync(audio: [Asset("clip", wav)]);

        File.WriteAllText(wav, "bbbb");
        File.SetLastWriteTimeUtc(wav, originalMtime);
        Sync(audio: [Asset("clip", wav)]);

        Assert.Equal("bbbb", File.ReadAllText(Path.Combine(AudioDir, "clip.wav")));
    }

    [Fact]
    public void RemovedAssetIsDeletedWithItsMeta()
    {
        var keep = WriteSource("keep.wav", "keep");
        var drop = WriteSource("drop.wav", "drop");
        Sync(audio: [Asset("keep", keep), Asset("drop", drop)]);
        File.WriteAllText(Path.Combine(AudioDir, "keep.wav.meta"), "guid: keep");
        File.WriteAllText(Path.Combine(AudioDir, "drop.wav.meta"), "guid: drop");

        Sync(audio: [Asset("keep", keep)]);

        Assert.True(File.Exists(Path.Combine(AudioDir, "keep.wav")));
        Assert.True(File.Exists(Path.Combine(AudioDir, "keep.wav.meta")));
        Assert.False(File.Exists(Path.Combine(AudioDir, "drop.wav")));
        Assert.False(File.Exists(Path.Combine(AudioDir, "drop.wav.meta")));
    }

    [Fact]
    public void EmptyCategoryRemovesItsDirectoryAndMeta()
    {
        var wav = WriteSource("clip.wav", "wav-bytes");
        Sync(audio: [Asset("clip", wav)]);
        File.WriteAllText($"{AudioDir}.meta", "guid: dir");

        Sync();

        Assert.False(Directory.Exists(AudioDir));
        Assert.False(File.Exists($"{AudioDir}.meta"));
    }

    [Fact]
    public void OrphanMetaIsSwept()
    {
        var wav = WriteSource("clip.wav", "wav-bytes");
        Sync(audio: [Asset("clip", wav)]);
        File.WriteAllText(Path.Combine(AudioDir, "ghost.wav.meta"), "guid: ghost");

        Sync(audio: [Asset("clip", wav)]);

        Assert.False(File.Exists(Path.Combine(AudioDir, "ghost.wav.meta")));
    }

    [Fact]
    public void MetaOfRestagedFileSurvives()
    {
        var wav = WriteSource("clip.wav", "wav-bytes");
        Sync(audio: [Asset("clip", wav)]);
        File.WriteAllText(Path.Combine(AudioDir, "clip.wav.meta"), "guid: stable");

        // The asset vanished (say, a crash mid-write) but its meta survived. Restaging
        // the file must keep the meta so the GUID, and any references to it, hold.
        File.Delete(Path.Combine(AudioDir, "clip.wav"));
        Sync(audio: [Asset("clip", wav)]);

        Assert.True(File.Exists(Path.Combine(AudioDir, "clip.wav")));
        Assert.Equal("guid: stable", File.ReadAllText(Path.Combine(AudioDir, "clip.wav.meta")));
    }
}
