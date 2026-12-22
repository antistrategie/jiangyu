namespace Jiangyu.Loader.Templates;

/// <summary>
/// How far a held template pass has come, with the loads ahead of it, and how much of the game's
/// loading step it is, both judged from what the mods ask for before any of it has run.
/// </summary>
internal sealed class TemplatePassProgress
{
    // Rough seconds, fitted to boots with 1,425 clones over 29 types and 16,059 patch ops over 36,
    // 2026-12-22. Only their proportions matter.
    private const double PerType = 0.0025;
    private const double PerClone = 0.00025;
    private const double PerOp = 0.00008;

    // Without a background load ahead of it, the pass loads the folder of each type itself.
    private const double PerTypeWithItsFolder = 0.05;

    // The game's own step reads the same folders, so what has loaded by then is no work for it.
    private const double GameLoadingAll = 5;
    private const double GameLoadingNothing = 0.3;

    private readonly Dictionary<(string TemplateType, bool Clones), double> _left = new();
    private readonly double _total;
    private readonly double _game;
    private double _toLoad;
    private double _done;

    /// <param name="work">For each type, its clones or its patches and how many there are.</param>
    /// <param name="secondsToLoad">What is still to load ahead of the pass. Null when the pass and
    /// the game load it themselves.</param>
    public TemplatePassProgress(IEnumerable<(string TemplateType, bool Clones, int Count)> work, double? secondsToLoad)
    {
        _total = _toLoad = secondsToLoad ?? 0;
        var perType = secondsToLoad == null ? PerTypeWithItsFolder : PerType;
        foreach (var (templateType, clones, count) in work)
        {
            var cost = perType + count * (clones ? PerClone : PerOp);
            _left[(templateType, clones)] = cost;
            _total += cost;
        }
        _game = secondsToLoad == null ? Math.Max(GameLoadingAll - _total, GameLoadingNothing) : GameLoadingNothing;
    }

    /// <summary>The pass's part of the whole loading step, from 0 up to but never reaching 1.</summary>
    public double ShareOfLoading => _total / (_total + _game);

    /// <summary>The part of the pass that is done, from 0 to 1.</summary>
    public double Fraction => _total > 0 ? Math.Min(_done / _total, 1) : 1;

    /// <summary>Counts what has loaded since the last call.</summary>
    public void Loading(double secondsLeft)
    {
        _done += _toLoad - secondsLeft;
        _toLoad = secondsLeft;
    }

    /// <summary>Counts a step. A type the pass goes over a second time counts once.</summary>
    public void Done(TemplatePassStep step)
    {
        if (_left.Remove((step.TemplateType, step.Clones), out var cost))
            _done += cost;
    }
}
