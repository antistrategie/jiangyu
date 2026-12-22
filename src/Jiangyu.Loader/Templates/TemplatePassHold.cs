namespace Jiangyu.Loader.Templates;

/// <summary>
/// Holds the whole clone and patch pass back at boot until the game is about to read its
/// gameplay templates. The pass needs most of the game's template folders in memory, and the
/// game itself loads them behind a loading bar after the splash screen. Run any earlier, the
/// pass loads them ahead of the splash with nothing on screen.
/// The pass is never split: a clone may copy, and a patch may refer to, a template of any
/// other family, and the game reaches most templates through references from another family
/// rather than through a load of their own.
/// </summary>
internal sealed class TemplatePassHold
{
    private Action<string> _run;
    private bool _startupReached;

    /// <summary>True while the pass waits. Nothing may look a modded template up meanwhile
    /// without releasing it first.</summary>
    public bool Holding { get; private set; }

    public void Begin(Action<string> run)
    {
        _run = run;
        Holding = true;
    }

    /// <summary>Marks the first startup entry point as reached, where the pass runs without a
    /// hold. Before it the game has not brought up everything the pass writes to, and code
    /// mods may still be initialising.</summary>
    public void StartupReached() => _startupReached = true;

    /// <summary>Gives the hold up without running anything, for a loader hook it depends on
    /// that could not be installed. The startup entry points then run the pass as they do
    /// without a hold.</summary>
    public void Cancel() => Holding = false;

    /// <summary>Runs the held pass now, and returns whether it did. Does nothing once it has
    /// run. Asked for ahead of the first startup entry point, it cancels the hold instead,
    /// which leaves the pass to that entry point.</summary>
    public bool Release(string trigger)
    {
        if (!Holding)
            return false;
        // Cleared first: the pass looks templates up itself.
        Holding = false;
        if (!_startupReached)
            return false;
        _run(trigger);
        return true;
    }
}
