using System.Diagnostics;

namespace Jiangyu.Loader.Templates;

/// <summary>One type's clones or patches applied, which is where a template pass can stop
/// and go on later.</summary>
internal readonly record struct TemplatePassStep(string TemplateType, bool Clones, int Applied);

/// <summary>
/// Holds the whole clone and patch pass back at boot until the game is about to read its
/// gameplay templates. The pass needs most of the game's template folders in memory, and the
/// game itself loads them behind a loading bar after the splash screen. Run any earlier, the
/// pass loads them ahead of the splash with nothing on screen.
/// The pass runs over several frames, so the loading bar can move, but nothing reads a modded
/// template between two of its steps: a clone may copy, and a patch may refer to, a template of
/// any other family, and the game reaches most templates through references from another family
/// rather than through a load of their own. Whoever asks for one runs the rest first.
/// </summary>
internal sealed class TemplatePassHold
{
    private Func<string, IEnumerable<TemplatePassStep>> _pass;
    private IEnumerator<TemplatePassStep> _steps;
    private bool _held;
    private bool _stepping;
    private bool _startupReached;

    /// <summary>True while any of the pass is still to run, except from inside one of its own
    /// steps. Nothing may look a modded template up meanwhile without releasing it first.</summary>
    public bool Holding => _held && !_stepping;

    /// <summary>True between two steps of a pass that has started.</summary>
    public bool UnderWay => Holding && _steps != null;

    public void Begin(Func<string, IEnumerable<TemplatePassStep>> pass)
    {
        _pass = pass;
        _held = true;
    }

    /// <summary>Marks the first startup entry point as reached, where the pass runs without a
    /// hold. Before it the game has not brought up everything the pass writes to, and code
    /// mods may still be initialising.</summary>
    public void StartupReached() => _startupReached = true;

    /// <summary>Gives the hold up without running anything, for a loader hook it depends on
    /// that could not be installed. The startup entry points then run the pass as they do
    /// without a hold.</summary>
    public void Cancel() => _held = false;

    /// <summary>Runs all that is left of the held pass now, and returns whether it did. Does
    /// nothing once it has run. Asked for ahead of the first startup entry point, it cancels the
    /// hold instead, which leaves the pass to that entry point.</summary>
    public bool Release(string trigger)
    {
        if (!CanRun())
            return false;
        while (Step(trigger))
        {
        }
        return true;
    }

    /// <summary>Runs steps of the held pass until <paramref name="budget"/> is used up, telling
    /// <paramref name="done"/> of each, and returns whether any are left. A step is never cut
    /// short, so a slow one overruns.</summary>
    public bool Advance(string trigger, TimeSpan budget, Action<TemplatePassStep> done)
    {
        if (!CanRun())
            return false;
        var elapsed = Stopwatch.StartNew();
        do
        {
            if (!Step(trigger))
                return false;
            done(_steps.Current);
        }
        while (elapsed.Elapsed < budget);
        return true;
    }

    /// <summary>Runs work that nothing else in the pass depends on ahead of it, as one of its own
    /// steps would run. Does nothing once the pass has started, or before it could.</summary>
    public void RunAhead(Action work)
    {
        if (!Holding || UnderWay || !_startupReached)
            return;
        _stepping = true;
        try
        {
            work();
        }
        finally
        {
            _stepping = false;
        }
    }

    private bool CanRun()
    {
        if (!Holding)
            return false;
        if (!_startupReached)
            _held = false;
        return _held;
    }

    // A pass that throws is over: the scene polls retry whatever it left pending.
    private bool Step(string trigger)
    {
        var more = false;
        _stepping = true;
        try
        {
            _steps ??= _pass(trigger).GetEnumerator();
            return more = _steps.MoveNext();
        }
        finally
        {
            _stepping = false;
            if (!more)
            {
                _held = false;
                _steps?.Dispose();
                _steps = null;
            }
        }
    }
}
