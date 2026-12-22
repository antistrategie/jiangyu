namespace Jiangyu.Core.Compile;

/// <summary>
/// Compile-side authority for how a mod's added assets split into AssetBundles. Audio and
/// textures group per character folder (the segment before the first <c>__</c> the additions
/// tree flattens in) and sprites ship as one bundle, so an edit rebuilds only the group it
/// touches. The plan is written as a tab-separated file the Unity build consumes verbatim,
/// keeping the grouping rule in one place. Each texture carries its source file and an input
/// hash, because the Unity build bakes textures into generated assets and skips the ones
/// whose hash it has baked before. Staged source files (sprites, audio) need none, because
/// Unity's own per-bundle hashing sees their stable GUIDs and content directly.
///
/// <para>Bundle files build extensionless into <c>unity_build/</c> (so the prefab staging's
/// <c>*.bundle</c> glob never picks them up) and ship as
/// <c>compiled/bundles/&lt;name&gt;.bundle</c>. Names are lowercase because Unity
/// lowercases bundle names on write.</para>
/// </summary>
internal sealed class AssetBundlePlan
{
    private const string Header = "jiangyu-bundle-plan 3";

    // Part of every texture hash, so a change in how the Unity pass encodes textures
    // re-bakes them even when their bytes and the toolchain version are unchanged.
    private const string TextureBakePolicy = "dxt-with-mips-portrait-gpu-only-scaled-to-blocks";

    /// <summary>Extensionless bundle file names this plan produces, sorted.</summary>
    public required IReadOnlyList<string> BundleFiles { get; init; }

    /// <summary>The plan file content the Unity build parses.</summary>
    public required string PlanText { get; init; }

    public static AssetBundlePlan Build(
        string bundleName,
        IReadOnlyCollection<AddedAsset> textures,
        IReadOnlyCollection<AddedAsset> sprites,
        IReadOnlyCollection<AddedAsset> audio)
    {
        var mod = bundleName.ToLowerInvariant();
        var bundles = new SortedSet<string>(StringComparer.Ordinal);
        var lines = new List<string> { Header };

        foreach (var clip in audio.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            var bundle = GroupedBundleFile(mod, "audio", clip.Name);
            bundles.Add(bundle);
            lines.Add($"audio\t{clip.Name}\t{bundle}");
        }

        if (sprites.Count > 0)
        {
            var bundle = $"{mod}__sprites";
            bundles.Add(bundle);
            lines.Add($"sprites\t{bundle}");
        }

        foreach (var texture in textures.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            var bundle = GroupedBundleFile(mod, "textures", texture.Name);
            bundles.Add(bundle);
            var sampling = texture.IsStandingPortrait ? "standing-portrait" : "default";
            // The Jiangyu version is part of every bake hash: the baked output is a
            // function of the bake code as well as the input bytes, so a Jiangyu upgrade
            // re-bakes everything once rather than serving assets baked by removed logic.
            var hash = FileFingerprint.Combine(
                FileFingerprint.OfFile(texture.SourceFilePath),
                sampling,
                TextureBakePolicy,
                JiangyuVersion.Current);
            lines.Add($"texture\t{texture.Name}\t{bundle}\t{hash}\t{sampling}\t{Path.GetFullPath(texture.SourceFilePath)}");
        }

        return new AssetBundlePlan
        {
            BundleFiles = [.. bundles],
            PlanText = string.Join("\n", lines) + "\n",
        };
    }

    // <mod>__<category>__<group> with <mod>__<category> as the fallback for names
    // that carry no group prefix.
    private static string GroupedBundleFile(string mod, string category, string assetName)
    {
        var separator = assetName.IndexOf("__", StringComparison.Ordinal);
        var group = separator > 0 ? assetName[..separator].ToLowerInvariant() : null;
        return group is null ? $"{mod}__{category}" : $"{mod}__{category}__{group}";
    }
}
