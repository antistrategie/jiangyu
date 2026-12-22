using Jiangyu.Shared.Assets;

namespace Jiangyu.Core.Compile;

/// <summary>A texture, sprite or audio file the mod adds, under the name it has in its bundle.</summary>
internal sealed class AddedAsset
{
    public required string Name { get; init; }
    public required string SourceFilePath { get; init; }

    /// <summary>Whether a speaker shows this texture as standing artwork, which it is sampled for.</summary>
    public bool IsStandingPortrait { get; set; }
}

/// <summary>
/// Discovers the asset files a mod adds under <c>assets/&lt;category&gt;/</c> and
/// <c>assets/additions/&lt;category&gt;/</c> and produces the entries the compile pipeline
/// feeds into the bundle build.
///
/// <para>An asset's name is its path under the category folder, in the bundle's flat
/// <c>__</c>-form (<see cref="AssetCategory.ToBundleAssetName"/>).</para>
/// </summary>
internal static class AdditionDiscovery
{
    /// <summary>
    /// Every file under the <paramref name="category"/> folder of each addition root whose
    /// extension is in the category's shared allowlist, sorted by name. Routing through
    /// <see cref="AssetCategory.AdditionExtensionsForCategory"/> keeps the compile pipeline
    /// and the studio picker in lockstep so the dropdown can never advertise a file the
    /// build wouldn't include.
    /// </summary>
    public static List<AddedAsset> Discover(IEnumerable<string> additionRoots, string category)
    {
        var globs = AssetCategory.AdditionExtensionsForCategory(category).Select(extension => "*" + extension).ToArray();
        return [.. additionRoots
            .Select(root => Path.Combine(root, category))
            .SelectMany(dir => CompilationService.CollectAssetFiles(dir, globs)
                .Select(file => new AddedAsset
                {
                    Name = AssetCategory.ToBundleAssetName(AssetCategory.LogicalAdditionName(dir, file)),
                    SourceFilePath = file,
                }))
            .OrderBy(asset => asset.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The compile error for a project with files under <c>assets/replacements/</c>, or null
    /// when it has none. Dotfiles (<c>.gitkeep</c>) do not count.
    /// </summary>
    public static string? ReplacementsError(string projectDir)
    {
        var root = Path.Combine(projectDir, "assets", "replacements");
        if (!Directory.Exists(root))
            return null;

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => !Path.GetFileName(file).StartsWith('.'))
            .Select(file => Path.GetRelativePath(projectDir, file).Replace('\\', '/'))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        return files.Count == 0
            ? null
            : $"assets/replacements/ is not supported. Found: {Preview(files)}. "
              + "To change an asset a template references, ship the new file under assets/<category>/ and point the template at it "
              + "with a patch: set \"<Field>\" asset=\"<name>\". To change any other asset, use mod code.";
    }

    /// <summary>
    /// The compile warning for model files under <c>assets/</c>, or null when there are none.
    /// </summary>
    public static string? ModelFilesWarning(string projectDir)
    {
        var files = CompilationService.CollectAssetFiles(Path.Combine(projectDir, "assets"), "*.gltf", "*.glb", "*.fbx", "*.obj")
            .Select(file => Path.GetRelativePath(projectDir, file).Replace('\\', '/'))
            .ToList();
        return files.Count == 0
            ? null
            : $"  {files.Count} model file(s) under assets/ are not compiled ({Preview(files)}). "
              + "A model ships inside a prefab built in the mod's Unity project, under unity/Assets/Prefabs/.";
    }

    private static string Preview(List<string> files)
        => string.Join(", ", files.Take(5)) + (files.Count > 5 ? $" and {files.Count - 5} more" : string.Empty);
}
