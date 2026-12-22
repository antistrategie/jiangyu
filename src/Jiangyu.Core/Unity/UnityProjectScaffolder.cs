using Jiangyu.Core.Abstractions;

namespace Jiangyu.Core.Unity;

/// <summary>
/// Scaffolds the per-mod Unity Editor project at <c>&lt;modRoot&gt;/unity/</c>.
/// The scaffolded project is where modders author prefabs for the
/// <c>assets/prefabs/</c> bundle pipeline.
///
/// Layout (Jiangyu-managed vs modder-owned):
/// <code>
/// unity/
/// ├── Assets/
/// │   ├── Jiangyu/                  Jiangyu-managed (re-init overwrites)
/// │   │   ├── Editor/BuildBundles.cs
/// │   │   └── README.md
/// │   └── Prefabs/                  modder-authored (.gitkeep only on init)
/// ├── Packages/manifest.json        Jiangyu seeds, modder may extend
/// ├── ProjectSettings/              Unity-owned (auto-created on first open)
/// └── .gitignore                    Jiangyu-managed
/// </code>
///
/// <see cref="Init"/> is idempotent: re-running overwrites only files under
/// <c>Assets/Jiangyu/</c> plus <c>.gitignore</c>. Modder content under
/// <c>Assets/Prefabs/</c> (and elsewhere) is never touched. The Packages
/// manifest is seeded once and left alone on subsequent runs so a modder
/// can declare extra package dependencies.
/// </summary>
public sealed class UnityProjectScaffolder
{
    private static readonly IReadOnlyList<(string TemplateLogicalPath, string[] DestRelativeParts)> OverwriteManagedTemplates = new[]
    {
        ("UnityProject/Assets/Jiangyu/Editor/BuildBundles.cs", new[] { "Assets", "Jiangyu", "Editor", "BuildBundles.cs" }),
        ("UnityProject/Assets/Jiangyu/Editor/BuildAssets.cs", new[] { "Assets", "Jiangyu", "Editor", "BuildAssets.cs" }),
        ("UnityProject/Assets/Jiangyu/Editor/ImportedPrefabPostProcessor.cs", new[] { "Assets", "Jiangyu", "Editor", "ImportedPrefabPostProcessor.cs" }),
        ("UnityProject/Assets/Jiangyu/Editor/BakeHumanoid.cs", new[] { "Assets", "Jiangyu", "Editor", "BakeHumanoid.cs" }),
        ("UnityProject/Assets/Jiangyu/Editor/BakeWeapon.cs", new[] { "Assets", "Jiangyu", "Editor", "BakeWeapon.cs" }),
        ("UnityProject/Assets/Jiangyu/Editor/BakeVehicle.cs", new[] { "Assets", "Jiangyu", "Editor", "BakeVehicle.cs" }),
        ("UnityProject/Assets/Jiangyu/README.md", new[] { "Assets", "Jiangyu", "README.md" }),
        ("UnityProject/.gitignore", new[] { ".gitignore" }),
    };

    // Managed scripts a project may still hold that this Jiangyu version does not ship. They
    // compile in the same assembly as the shipped ones, so a leftover would break the whole
    // Unity project as soon as a helper it calls changes.
    private static readonly string[] RetiredEditorScripts = { "BuildMeshReplacementBundle.cs", "BuildModelBundles.cs" };

    private readonly ILogSink _log;

    public UnityProjectScaffolder(ILogSink log)
    {
        _log = log;
    }

    public ScaffoldResult Init(string projectRoot)
    {
        if (string.IsNullOrWhiteSpace(projectRoot))
            throw new ArgumentException("Project root must be a non-empty path.", nameof(projectRoot));

        var unityDir = Path.Combine(projectRoot, "unity");
        Directory.CreateDirectory(unityDir);

        var result = new ScaffoldResult { RootDir = unityDir };

        // Jiangyu-managed directories created (or confirmed) each run.
        Directory.CreateDirectory(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor"));
        Directory.CreateDirectory(Path.Combine(unityDir, "Assets", "Prefabs"));
        Directory.CreateDirectory(Path.Combine(unityDir, "Packages"));

        // Jiangyu-owned files: overwrite on every run.
        foreach (var (templatePath, destParts) in OverwriteManagedTemplates)
        {
            WriteFromTemplate(
                unityDir,
                templateLogicalPath: templatePath,
                destRelative: Path.Combine(destParts),
                result);
        }

        RemoveRetiredEditorScripts(unityDir);

        // Modder-extensible: seed only if missing.
        WriteFromTemplateIfMissing(
            unityDir,
            templateLogicalPath: "UnityProject/Packages/manifest.json",
            destRelative: Path.Combine("Packages", "manifest.json"),
            result);

        // .gitkeep so the Prefabs dir survives a fresh git checkout even
        // when the modder has not committed any prefabs yet.
        ScaffoldFiles.WriteIfMissing(
            Path.Combine(unityDir, "Assets", "Prefabs", ".gitkeep"),
            string.Empty,
            result);

        _log.Info($"Scaffolded Unity project at {unityDir}");
        _log.Info("  Open in Unity Editor 6000.0.82f1 to bootstrap ProjectSettings/ and Library/.");
        _log.Info("  Author prefabs under unity/Assets/Prefabs/.");

        return result;
    }

    /// <summary>
    /// Returns absolute paths of Jiangyu-managed files under <c>unity/</c>
    /// whose contents differ from their embedded templates in this Jiangyu
    /// version. Missing files and leftover retired scripts count as drift.
    /// Empty when <c>unity/</c> is absent.
    /// </summary>
    public IReadOnlyList<string> FindDriftedManagedFiles(string projectRoot)
        => FindDrifted(projectRoot, entry => true);

    /// <summary>
    /// Like <see cref="FindDriftedManagedFiles"/>, but only the managed editor
    /// scripts under <c>Assets/Jiangyu/Editor/</c>: the files whose content is a
    /// hard protocol with the compile pipeline. The other managed files
    /// (README, <c>.gitignore</c>) do not affect a build and stay untouched
    /// outside an explicit <c>jiangyu unity sync</c>.
    /// </summary>
    public IReadOnlyList<string> FindDriftedEditorScripts(string projectRoot)
        => FindDrifted(projectRoot, IsEditorScript);

    /// <summary>
    /// Rewrites the drifted managed editor scripts from this Jiangyu version's
    /// embedded templates and deletes retired ones, returning how many changed.
    /// </summary>
    public int RefreshDriftedEditorScripts(string projectRoot)
    {
        if (string.IsNullOrWhiteSpace(projectRoot))
            return 0;
        var unityDir = Path.Combine(projectRoot, "unity");
        if (!Directory.Exists(unityDir))
            return 0;
        var refreshed = RemoveRetiredEditorScripts(unityDir);
        foreach (var (templatePath, destParts) in OverwriteManagedTemplates)
        {
            if (!IsEditorScript(destParts))
                continue;
            var destPath = Path.Combine(unityDir, Path.Combine(destParts));
            var expected = ScaffoldFiles.LoadEmbeddedTemplate(templatePath);
            if (File.Exists(destPath) && string.Equals(expected, File.ReadAllText(destPath), StringComparison.Ordinal))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            File.WriteAllText(destPath, expected);
            refreshed++;
        }
        return refreshed;
    }

    private static IEnumerable<string> FindRetiredEditorScripts(string unityDir)
        => RetiredEditorScripts
            .Select(name => Path.Combine(unityDir, "Assets", "Jiangyu", "Editor", name))
            .Where(File.Exists);

    private int RemoveRetiredEditorScripts(string unityDir)
    {
        var retired = FindRetiredEditorScripts(unityDir).ToList();
        foreach (var path in retired)
        {
            File.Delete(path);
            File.Delete($"{path}.meta");
            _log.Info($"Removed {Path.GetRelativePath(unityDir, path)}, which this Jiangyu version does not use.");
        }
        return retired.Count;
    }

    private static bool IsEditorScript(string[] destParts)
        => destParts.Length >= 4
            && destParts[0] == "Assets"
            && destParts[1] == "Jiangyu"
            && destParts[2] == "Editor";

    private IReadOnlyList<string> FindDrifted(string projectRoot, Func<string[], bool> include)
    {
        if (string.IsNullOrWhiteSpace(projectRoot))
            return Array.Empty<string>();

        var unityDir = Path.Combine(projectRoot, "unity");
        if (!Directory.Exists(unityDir))
            return Array.Empty<string>();

        var drifted = new List<string>();
        foreach (var (templatePath, destParts) in OverwriteManagedTemplates)
        {
            if (!include(destParts))
                continue;
            var destPath = Path.Combine(unityDir, Path.Combine(destParts));
            if (!File.Exists(destPath))
            {
                drifted.Add(destPath);
                continue;
            }

            var expected = ScaffoldFiles.LoadEmbeddedTemplate(templatePath);
            var actual = File.ReadAllText(destPath);
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                drifted.Add(destPath);
        }
        drifted.AddRange(FindRetiredEditorScripts(unityDir));
        return drifted;
    }

    private void WriteFromTemplate(
        string unityDir,
        string templateLogicalPath,
        string destRelative,
        ScaffoldResult result)
    {
        var content = ScaffoldFiles.LoadEmbeddedTemplate(templateLogicalPath);
        var destPath = Path.Combine(unityDir, destRelative);
        ScaffoldFiles.WriteFile(destPath, content, overwrite: true, result);
    }

    private void WriteFromTemplateIfMissing(
        string unityDir,
        string templateLogicalPath,
        string destRelative,
        ScaffoldResult result)
    {
        var destPath = Path.Combine(unityDir, destRelative);
        var content = ScaffoldFiles.LoadEmbeddedTemplate(templateLogicalPath);
        ScaffoldFiles.WriteIfMissing(destPath, content, result);
    }
}

public sealed class ScaffoldResult
{
    public string RootDir { get; set; } = string.Empty;
    public List<string> CreatedFiles { get; } = new();
    public List<string> OverwrittenFiles { get; } = new();
    public List<string> PreservedFiles { get; } = new();
}
