namespace Jiangyu.Loader.Templates;

/// <summary>
/// Which of a pass's requests for a folder go to the engine and which share one load. The first
/// is left alone, since many folders are asked for once. The second loads the folder for every
/// type, and that request and all later ones are answered from it.
/// </summary>
internal sealed class RepeatedFolderLoads<TFolder> where TFolder : class
{
    // The folders asked for during the current pass, null outside one. A null entry has been
    // asked for once.
    private Dictionary<string, TFolder> _folders;
    private int _depth;
    private bool _loading;

    /// <summary>Opens a pass, or joins the one under way.</summary>
    public Pass Begin()
    {
        if (_depth++ == 0)
            _folders = new Dictionary<string, TFolder>(StringComparer.OrdinalIgnoreCase);
        return new Pass(this);
    }

    /// <summary>The folder's shared load, or null to leave the request to the engine: outside a
    /// pass, on a folder's first request, and from inside <paramref name="load"/> itself. A load
    /// that throws is tried again by the next request.</summary>
    public TFolder Request(string folder, Func<string, TFolder> load)
    {
        if (_folders == null || _loading || string.IsNullOrEmpty(folder))
            return null;
        var key = folder.TrimEnd('/');
        if (!_folders.TryGetValue(key, out var shared))
        {
            _folders[key] = null;
            return null;
        }
        if (shared != null)
            return shared;
        _loading = true;
        try
        {
            return _folders[key] = load(folder);
        }
        finally
        {
            _loading = false;
        }
    }

    public readonly struct Pass : IDisposable
    {
        private readonly RepeatedFolderLoads<TFolder> _owner;
        internal Pass(RepeatedFolderLoads<TFolder> owner) => _owner = owner;

        public void Dispose()
        {
            if (_owner != null && --_owner._depth == 0)
                _owner._folders = null;
        }
    }
}
