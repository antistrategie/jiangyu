using Jiangyu.Core.Abstractions;
using Jiangyu.Core.Unity;
using Xunit;

namespace Jiangyu.Core.Tests.Unity;

public sealed class UnityProjectScaffolderTests : IDisposable
{
    private readonly string _tempRoot;

    public UnityProjectScaffolderTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"jiangyu-scaffolder-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void FreshInit_CreatesExpectedTree()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());

        scaffolder.Init(_tempRoot);

        var unityDir = Path.Combine(_tempRoot, "unity");
        Assert.True(Directory.Exists(unityDir));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", "BuildBundles.cs")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", "BuildAssets.cs")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", "ImportedPrefabPostProcessor.cs")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", "BakeHumanoid.cs")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", "BakeWeapon.cs")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", "BakeVehicle.cs")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Jiangyu", "README.md")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Assets", "Prefabs", ".gitkeep")));
        Assert.True(File.Exists(Path.Combine(unityDir, "Packages", "manifest.json")));
        Assert.True(File.Exists(Path.Combine(unityDir, ".gitignore")));
    }

    // The expected set is derived from the embedded templates rather than
    // listed by hand. A hand-written list cannot catch the failure this guards
    // against: an editor script that ships as a template but was never added
    // to the scaffolder, so no scaffolded project ever receives it. Adding a
    // template without scaffolding it fails here, and so does scaffolding a
    // path with no matching template.
    [Fact]
    public void FreshInit_WritesEveryEmbeddedEditorScript()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        const string prefix = "UnityProject/Assets/Jiangyu/Editor/";
        var expected = typeof(UnityProjectScaffolder).Assembly
            .GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal)
                        && n.EndsWith(".cs", StringComparison.Ordinal))
            .Select(n => n.Substring(prefix.Length))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        // Guard against a silently vacuous pass if the resource naming ever
        // changes: an empty expectation would match an empty directory.
        Assert.NotEmpty(expected);
        Assert.Contains("BakeVehicle.cs", expected);

        var editorDir = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "Editor");
        var actual = Directory.GetFiles(editorDir, "*.cs")
            .Select(Path.GetFileName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    // BakeVehicle is managed like its BakeHumanoid and BakeWeapon siblings, so
    // the compile-time refresh has to see it drift and put it back. Without
    // this the template and a modder's copy diverge unnoticed.
    [Fact]
    public void RefreshDriftedEditorScripts_RestoresBakeVehicle()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var bakeVehiclePath = Path.Combine(
            _tempRoot, "unity", "Assets", "Jiangyu", "Editor", "BakeVehicle.cs");
        File.WriteAllText(bakeVehiclePath, "// modder hacked this");

        Assert.Contains(bakeVehiclePath, scaffolder.FindDriftedEditorScripts(_tempRoot));

        var refreshed = scaffolder.RefreshDriftedEditorScripts(_tempRoot);

        Assert.Equal(1, refreshed);
        var content = File.ReadAllText(bakeVehiclePath);
        Assert.DoesNotContain("modder hacked this", content);
        Assert.Contains("class BakeVehicle", content);
        Assert.Empty(scaffolder.FindDriftedEditorScripts(_tempRoot));
    }

    [Fact]
    public void Rerun_OverwritesJiangyuOwnedFiles()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var buildBundlesPath = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "Editor", "BuildBundles.cs");
        File.WriteAllText(buildBundlesPath, "// modder hacked this");

        var result = scaffolder.Init(_tempRoot);

        var content = File.ReadAllText(buildBundlesPath);
        Assert.Contains("Jiangyu.Mod", content);
        Assert.DoesNotContain("modder hacked this", content);
        Assert.Equal(new[] { buildBundlesPath }, result.OverwrittenFiles);
    }

    [Fact]
    public void Rerun_OnUntouchedTree_ReportsNoChanges()
    {
        // The signal modders care about is "did anything change?". A no-op
        // re-sync (templates match disk exactly) must report 0 created and
        // 0 overwritten, otherwise the count is just measuring file count
        // rather than drift.
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var result = scaffolder.Init(_tempRoot);

        Assert.Empty(result.CreatedFiles);
        Assert.Empty(result.OverwrittenFiles);
    }

    [Fact]
    public void Rerun_AfterPartialDrift_ReportsOnlyChangedFiles()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var readmePath = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "README.md");
        var gitignorePath = Path.Combine(_tempRoot, "unity", ".gitignore");
        File.WriteAllText(readmePath, "stale");
        File.WriteAllText(gitignorePath, "stale");

        var result = scaffolder.Init(_tempRoot);

        Assert.Empty(result.CreatedFiles);
        Assert.Equal(2, result.OverwrittenFiles.Count);
        Assert.Contains(readmePath, result.OverwrittenFiles);
        Assert.Contains(gitignorePath, result.OverwrittenFiles);
    }

    [Fact]
    public void Rerun_PreservesModderPrefabs()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var modderPrefab = Path.Combine(_tempRoot, "unity", "Assets", "Prefabs", "MyPrefab.prefab");
        File.WriteAllText(modderPrefab, "fake prefab content");

        scaffolder.Init(_tempRoot);

        Assert.True(File.Exists(modderPrefab));
        Assert.Equal("fake prefab content", File.ReadAllText(modderPrefab));
    }

    [Fact]
    public void Rerun_PreservesModderPackageManifest()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var manifestPath = Path.Combine(_tempRoot, "unity", "Packages", "manifest.json");
        var customManifest = "{ \"dependencies\": { \"com.unity.fake\": \"1.0.0\" } }";
        File.WriteAllText(manifestPath, customManifest);

        var result = scaffolder.Init(_tempRoot);

        Assert.Equal(customManifest, File.ReadAllText(manifestPath));
        Assert.Contains(manifestPath, result.PreservedFiles);
    }

    [Fact]
    public void Rerun_PreservesUnknownContent()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var projectSettingsDir = Path.Combine(_tempRoot, "unity", "ProjectSettings");
        Directory.CreateDirectory(projectSettingsDir);
        var unityFile = Path.Combine(projectSettingsDir, "ProjectVersion.txt");
        File.WriteAllText(unityFile, "m_EditorVersion: 6000.0.72f1");

        var modderScript = Path.Combine(_tempRoot, "unity", "Assets", "Editor", "MyTool.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(modderScript)!);
        File.WriteAllText(modderScript, "// modder's helper");

        scaffolder.Init(_tempRoot);

        Assert.Equal("m_EditorVersion: 6000.0.72f1", File.ReadAllText(unityFile));
        Assert.Equal("// modder's helper", File.ReadAllText(modderScript));
    }

    [Fact]
    public void BakeHumanoid_TemplateContractsAreStable()
    {
        // BakeHumanoid is invoked by external pipelines via fixed CLI flags
        // and a fixed batchmode method name. Lock the contract here so a
        // future edit that drops a flag or renames the method fails loud.
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var content = File.ReadAllText(
            Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "Editor", "BakeHumanoid.cs"));

        // Namespace and class identity.
        Assert.Contains("namespace Jiangyu.Mod", content);
        Assert.Contains("class BakeHumanoid", content);
        Assert.Contains("public static void BakeBatch()", content);

        // Batchmode CLI flags consumed by external invokers.
        Assert.Contains("\"-gltfFolder\"", content);
        Assert.Contains("\"-referencePrefab\"", content);
        Assert.Contains("\"-outputDir\"", content);
        Assert.Contains("\"-outputName\"", content);
        // Dropped in this generation: -meshBasename (auto-detected now).
        Assert.DoesNotContain("\"-meshBasename\"", content);

        // T-pose requirement must stay documented; without it modders ship
        // broken Mecanim retargets.
        Assert.Contains("T-pose", content);

        // The "main.prefab" convention is the KDL contract surface (asset=
        // "<name>/main"); locking it here so a future rename doesn't
        // silently break every existing mod's KDL.
        Assert.Contains("main.prefab", content);

        // MENACE humanoid bone naming convention is the public contract.
        Assert.Contains("Hips", content);
        Assert.Contains("UpperArm_L", content);
        Assert.Contains("Foot_R", content);
    }

    [Theory]
    [InlineData("BuildMeshReplacementBundle.cs")]
    [InlineData("BuildModelBundles.cs")]
    public void RetiredEditorScripts_AreDriftThatARefreshDeletesWithTheirMeta(string script)
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);
        var path = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "Editor", script);
        File.WriteAllText(path, "class Retired { }");
        File.WriteAllText($"{path}.meta", "guid: retired");

        Assert.Contains(scaffolder.FindDriftedManagedFiles(_tempRoot), drifted => drifted.Contains(script));
        Assert.Equal(1, scaffolder.RefreshDriftedEditorScripts(_tempRoot));

        Assert.False(File.Exists(path));
        Assert.False(File.Exists($"{path}.meta"));
        Assert.Empty(scaffolder.FindDriftedManagedFiles(_tempRoot));

        // The whole-project sync removes them too, and says so.
        File.WriteAllText(path, "class Retired { }");
        var log = new RecordingLog();
        new UnityProjectScaffolder(log).Init(_tempRoot);
        Assert.False(File.Exists(path));
        Assert.Contains(log.Infos, line => line.StartsWith("Removed ", StringComparison.Ordinal) && line.Contains(script));
    }

    [Fact]
    public void FindDriftedManagedFiles_FreshInit_ReportsNoDrift()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var result = scaffolder.FindDriftedManagedFiles(_tempRoot);

        Assert.Empty(result);
    }

    [Fact]
    public void FindDriftedManagedFiles_NoUnityDir_ReportsNoDrift()
    {
        // Template-only mods omit unity/ entirely. Drift detection must not
        // false-positive on a missing directory.
        var scaffolder = new UnityProjectScaffolder(new NullLog());

        var result = scaffolder.FindDriftedManagedFiles(_tempRoot);

        Assert.Empty(result);
    }

    [Fact]
    public void FindDriftedManagedFiles_EmptyProjectRoot_ReportsNoDrift()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());

        var result = scaffolder.FindDriftedManagedFiles("");

        Assert.Empty(result);
    }

    [Fact]
    public void FindDriftedManagedFiles_ModifiedScript_IsFlagged()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var buildBundlesPath = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "Editor", "BuildBundles.cs");
        File.WriteAllText(buildBundlesPath, "// modder hacked this");

        var result = scaffolder.FindDriftedManagedFiles(_tempRoot);

        Assert.Equal(new[] { buildBundlesPath }, result);
    }

    [Fact]
    public void FindDriftedManagedFiles_MissingScript_IsFlagged()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var readmePath = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "README.md");
        File.Delete(readmePath);

        var result = scaffolder.FindDriftedManagedFiles(_tempRoot);

        Assert.Contains(readmePath, result);
    }

    [Fact]
    public void FindDriftedManagedFiles_MultipleDrifts_AllFlagged()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var readmePath = Path.Combine(_tempRoot, "unity", "Assets", "Jiangyu", "README.md");
        var gitignorePath = Path.Combine(_tempRoot, "unity", ".gitignore");
        File.WriteAllText(readmePath, "stale");
        File.WriteAllText(gitignorePath, "stale");

        var result = scaffolder.FindDriftedManagedFiles(_tempRoot);

        Assert.Equal(2, result.Count);
        Assert.Contains(readmePath, result);
        Assert.Contains(gitignorePath, result);
    }

    [Fact]
    public void FindDriftedManagedFiles_PrefabChangesIgnored()
    {
        // Drift detection covers only Jiangyu-managed templates. Modder-owned
        // files under Assets/Prefabs/ must never be flagged.
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var modderPrefab = Path.Combine(_tempRoot, "unity", "Assets", "Prefabs", "MyPrefab.prefab");
        File.WriteAllText(modderPrefab, "fake prefab content");

        var result = scaffolder.FindDriftedManagedFiles(_tempRoot);

        Assert.Empty(result);
    }

    [Fact]
    public void FreshInit_GitignoreCoversUnityArtifacts()
    {
        var scaffolder = new UnityProjectScaffolder(new NullLog());
        scaffolder.Init(_tempRoot);

        var gitignore = File.ReadAllText(Path.Combine(_tempRoot, "unity", ".gitignore"));
        Assert.Contains("Library/", gitignore);
        Assert.Contains("Temp/", gitignore);
        Assert.Contains("Logs/", gitignore);
    }

    private sealed class RecordingLog : ILogSink
    {
        public List<string> Infos { get; } = [];
        public void Info(string message) => Infos.Add(message);
        public void Warning(string message) { }
        public void Error(string message) { }
    }

    private sealed class NullLog : ILogSink
    {
        public void Info(string message) { }
        public void Warning(string message) { }
        public void Error(string message) { }
    }
}
