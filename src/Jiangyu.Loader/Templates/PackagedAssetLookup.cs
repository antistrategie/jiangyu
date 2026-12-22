namespace Jiangyu.Loader.Templates;

/// <summary>
/// Finds the asset at a packaged path, among those already in memory where its name settles
/// which one it is, and through a load of that one path where it does not.
/// </summary>
internal sealed class PackagedAssetLookup<TAsset> where TAsset : class
{
    private readonly PackagedAssetPaths _paths;
    private readonly Func<IEnumerable<(string Name, TAsset Asset)>> _inMemory;
    private readonly Func<string, TAsset> _load;
    private readonly Func<TAsset, bool> _alive;

    // By lower-case name, null where several assets in memory have it.
    private Dictionary<string, TAsset> _byName;
    // What a load returned, null for a path with no asset of the kind looked for.
    private readonly Dictionary<string, TAsset> _loaded = new(StringComparer.Ordinal);

    /// <param name="inMemory">Lists the packaged assets in memory with their names.</param>
    /// <param name="load">Loads the asset at one path, or returns null.</param>
    /// <param name="alive">Whether an asset found earlier is still in memory.</param>
    public PackagedAssetLookup(
        PackagedAssetPaths paths,
        Func<IEnumerable<(string Name, TAsset Asset)>> inMemory,
        Func<string, TAsset> load,
        Func<TAsset, bool> alive)
    {
        _paths = paths;
        _inMemory = inMemory;
        _load = load;
        _alive = alive;
    }

    /// <summary>The assets <c>Resources.LoadAll</c> finds in <paramref name="folder"/>, in its
    /// order. Assets come into memory as others load, so the first one missing from the list of
    /// what is there has the list taken again, once for each call.</summary>
    public List<TAsset> In(string folder)
    {
        var listed = false;
        var assets = new List<TAsset>();
        foreach (var path in _paths.In(folder))
        {
            if (!TryFind(path, out var asset) && !listed)
            {
                listed = true;
                List();
                TryFind(path, out asset);
            }
            asset ??= Load(path);
            if (asset != null)
                assets.Add(asset);
        }
        return assets;
    }

    // Whether the path is settled: its asset is in memory, or a load found nothing there.
    private bool TryFind(string path, out TAsset asset)
    {
        if (_loaded.TryGetValue(path, out asset))
        {
            if (asset == null || _alive(asset))
                return true;
            _loaded.Remove(path);
        }
        asset = null;
        var name = PackagedAssetPaths.NameOf(path);
        // Listing again does not settle a name that several paths share.
        if (_paths.IsShared(name))
            return true;
        if (_byName == null || !_byName.TryGetValue(name, out var found))
            return false;
        if (found != null && !_alive(found))
            return false;
        asset = found;
        return true;
    }

    private TAsset Load(string path)
        => _loaded.TryGetValue(path, out var known) ? known : _loaded[path] = _load(path);

    private void List()
    {
        _byName = new Dictionary<string, TAsset>(StringComparer.Ordinal);
        foreach (var (name, asset) in _inMemory())
        {
            var key = name.ToLowerInvariant();
            _byName[key] = _byName.ContainsKey(key) ? null : asset;
        }
    }
}
