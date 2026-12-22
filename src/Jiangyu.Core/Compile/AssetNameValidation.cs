namespace Jiangyu.Core.Compile;

/// <summary>
/// Name validation across every source that feeds the Unity asset-bundle build.
/// Each runtime catalogue (audio, sprite, texture) is keyed by bare asset name, staged
/// sprites and audio land flat in one directory per kind, and each texture bakes to
/// <c>Generated/&lt;name&gt;.asset</c>, so two sources resolving to the same name
/// clobber silently: whichever lands last wins the staged file, the baked asset, or
/// the catalogue slot. Surfaced here as compile errors before any Unity work runs.
/// The per-category checks in <see cref="Templates.FileSystemAssetAdditionsCatalog"/>
/// cover same-stem files inside one category; this covers the flattened names the
/// files bake to.
/// </summary>
internal static class AssetNameValidation
{
    internal static List<string> FindConflicts(
        IReadOnlyList<AddedAsset> audio,
        IReadOnlyList<AddedAsset> sprites,
        IReadOnlyList<AddedAsset> textures,
        string bundleName,
        IEnumerable<string> additionPrefabStems)
    {
        var conflicts = new List<string>();

        AddDuplicates(conflicts, "audio", audio.Select(a => (a.Name, a.SourceFilePath)));
        AddDuplicates(conflicts, "sprite", sprites.Select(s => (s.Name, s.SourceFilePath)));
        AddDuplicates(conflicts, "texture", textures.Select(t => (t.Name, t.SourceFilePath)));

        // Prefab bundles and asset bundles ship side by side in compiled/bundles/. The
        // asset bundle files are named <mod>__<category>[__<group>] over a fixed category
        // set, so only prefab names landing on one of those shapes can overwrite them. A
        // prefab merely named <mod>__<something-else> (the Character/Character folder
        // convention flattens that way for a mod named after its character) is fine. Unity
        // lowercases bundle file names on write, so compare case-insensitively.
        foreach (var stem in additionPrefabStems)
        {
            var flattened = stem.Replace("/", "__");
            if (IsAssetBundleShape(flattened, bundleName))
                conflicts.Add(
                    $"addition prefab '{stem}' builds to bundle '{flattened}.bundle', which collides with one of the mod's asset bundle names ('{bundleName}__<category>[__<group>]'). Rename the prefab.");
        }

        return conflicts;
    }

    private static readonly string[] BundleCategories = ["audio", "sprites", "textures"];

    private static bool IsAssetBundleShape(string flattenedStem, string bundleName)
    {
        foreach (var category in BundleCategories)
        {
            var prefix = $"{bundleName}__{category}";
            if (string.Equals(flattenedStem, prefix, StringComparison.OrdinalIgnoreCase)
                || flattenedStem.StartsWith($"{prefix}__", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // Grouping is case-insensitive because every namespace this guards is: staged files
    // and Generated/ assets land on case-insensitive filesystems on Windows and macOS,
    // and Unity's asset database treats paths the same way.
    private static void AddDuplicates(List<string> conflicts, string kind, IEnumerable<(string Name, string Source)> entries)
    {
        foreach (var group in entries
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var sources = string.Join(", ", group.Select(e => e.Source).Distinct(StringComparer.Ordinal));
            conflicts.Add(
                $"{kind} name '{group.Key}' is produced by more than one source ({sources}). The build would keep only one; rename or remove the duplicates.");
        }
    }
}
