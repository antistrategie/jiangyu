using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Jiangyu.Loader.Logging;
using Il2CppMenace.UI;
using Il2CppMenace.UI.Menu;
using MelonLoader;
using UnityEngine;
using EngineSpan = UnityEngine.Bindings.ManagedSpanWrapper;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: SplashUIScreen is the active screen for as long as the film plays, and
// leaves the open screens before the title scene is asked for. StrategyConfig is one asset in
// its folder, and the game loads it by its path during GameStartConfig.InitializeGame on every
// boot. Read from GameAssembly.dll and a trace of Resources.Load on an unmodded boot, 2026-12-22.
/// <summary>
/// Loads the game's gameplay data in the background while a held template pass waits, in small
/// pieces (<see cref="GameDataLoadOrder"/>): what the pass will ask for, and what the game's own
/// loading step reads after it. It starts with the intro film, and whatever the film was too short
/// for loads behind the loading bar, ahead of the pass. Unity drops unused assets as a scene opens
/// and sees no reference held on the .NET side, so what has loaded is marked to stay until the
/// title scene is open (<see cref="Keep"/>).
/// </summary>
internal static class GameDataPreload
{
    private const string StrategyConfigFolder = "Data/Configs/Strategy/";

    // Loading in the background leaves the process larger at the title than the same loads made in
    // blocking calls, by 0.2 to 0.3 GB, and a PC with 8 GB has little to spare there.
    private const int LeastMemoryMb = 12000;

    // Unity goes through everything an asset refers to as its load starts, which takes up to 20 ms.
    // Two of those in one frame are seen in the film.
    private static readonly TimeSpan StartsPerFilmFrame = TimeSpan.FromMilliseconds(4);

    // Skipping the film waits for the loads that have started.
    private const int LoadsAtOnceInFilm = 32;

    // Behind the loading bar only the bar has to keep moving.
    private static readonly TimeSpan StartsPerBarFrame = TimeSpan.FromMilliseconds(100);
    private const int LoadsAtOnceBehindBar = 128;

    private static readonly Queue<(IntPtr Operation, string Path)> UnderWay = new();
    private static readonly List<UnityEngine.Object> Kept = new();
    private static Queue<string> _left;
    private static Func<IEnumerable<string>> _moddedTypeNames;
    private static bool _started;
    private static bool _loading;
    private static bool _titleOpen;
    private static UnityEngine.ThreadPriority? _gamesPriority;
    private static MelonLogger.Instance _log;

    /// <summary>About how many seconds the rest takes to load behind the bar. Null when nothing
    /// loads in the background.</summary>
    public static double? SecondsLeft { get; private set; }

    /// <summary>Leaves everything to load with the pass.</summary>
    public static void Cancel() => _started = true;

    public static void Start(TemplatePassHold hold, Func<IEnumerable<string>> moddedTypeNames, MelonLogger.Instance log)
    {
        if (_started)
            return;
        _started = true;
        _log = log;
        _moddedTypeNames = moddedTypeNames;
        if (SystemInfo.systemMemorySize < LeastMemoryMb)
            return;
        _loading = true;
        MelonCoroutines.Start(LoadDuringFilm(hold));
    }

    // Laid out as the engine's ManagedSpanWrapper, whose interop fields are read-only.
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PathSpan
    {
        public char* Begin;
        public int Length;
    }

    private static IEnumerator LoadDuringFilm(TemplatePassHold hold)
    {
        // The splash scene opens its screen with blocking loads, and Unity finishes every
        // background load ahead of a blocking one. For the same reason none may start once the
        // film has ended, until the title scene is open.
        while (hold.Holding && !FilmOnScreen())
            yield return null;
        var started = Time.realtimeSinceStartup;
        while (hold.Holding && FilmOnScreen())
        {
            if (!Continue(StartsPerFilmFrame, LoadsAtOnceInFilm))
            {
                LoaderDebug.Write(_log, $"Game data preload: finished {Time.realtimeSinceStartup - started:F1}s into the film.");
                break;
            }
            yield return null;
        }
        while (_loading || UnderWay.Count > 0)
        {
            yield return null;
            FreeFinished();
        }
    }

    /// <summary>A frame's worth of what the film was too short for. Returns whether anything is
    /// still to load.</summary>
    public static bool ContinueBehindBar()
    {
        if (_loading && _gamesPriority == null)
        {
            // How much of each frame Unity spends on what the loads have read: 50 ms instead of 4.
            _gamesPriority = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = UnityEngine.ThreadPriority.High;
        }
        return Continue(StartsPerBarFrame, LoadsAtOnceBehindBar);
    }

    private static bool Continue(TimeSpan budget, int atOnce)
    {
        if (!_loading)
            return false;
        if (_left == null)
        {
            _left = new Queue<string>(PathsToLoad());
            SecondsLeft = SecondsFor(_left);
            LoaderDebug.Write(_log, $"Game data preload: {_left.Count} paths to load.");
        }
        FreeFinished();
        var starts = Stopwatch.StartNew();
        while (_left.Count > 0 && UnderWay.Count < atOnce && starts.Elapsed < budget)
        {
            var path = _left.Dequeue();
            var operation = Begin(path, Il2CppType.Of<ScriptableObject>());
            if (operation == IntPtr.Zero)
            {
                _left.Clear();
                SecondsLeft = SecondsFor(UnderWay.Select(load => load.Path));
                break;
            }
            UnderWay.Enqueue((operation, path));
        }
        return _left.Count > 0 || UnderWay.Count > 0;
    }

    private static double? SecondsFor(IEnumerable<string> paths)
        => paths.Any() ? paths.Sum(GameDataLoadOrder.Seconds) : null;

    private static IEnumerable<string> PathsToLoad()
    {
        try
        {
            var folders = _moddedTypeNames().Select(TemplateRuntimeAccess.ResourcesFolderOf)
                .Where(folder => folder != null)
                .Concat(GameDataLoadOrder.First)
                .Append(StrategyConfigFolder);
            return GameDataLoadOrder.Sort(TemplateFolderLookup.PathsIn(folders, _log)).ToList();
        }
        catch (Exception ex)
        {
            LoaderDebug.Write(_log, $"Game data preload: everything loads with the pass ({ex.GetType().Name}: {ex.Message}).");
            return Array.Empty<string>();
        }
    }

    /// <summary>Ends the background load, for a pass that is about to run, and takes the marks off
    /// for as long as it does, because mods hear of the pass at its end and may mark an asset to
    /// stay themselves. Returns whether there were any, for <see cref="Keep"/> to set again. With no
    /// scene about to open there are none, and marking everything would hide a mod's own.</summary>
    public static bool Stop()
    {
        _loading = false;
        if (_gamesPriority is { } priority)
            Application.backgroundLoadingPriority = priority;
        _gamesPriority = null;
        // The pass must not find an asset half loaded, and a blocking load returns a whole one.
        foreach (var load in UnderWay)
            Resources.Load(load.Path, Il2CppType.Of<ScriptableObject>());
        var marked = Kept.Count > 0;
        TakeMarksOff();
        return marked;
    }

    /// <summary>Marks what has loaded to stay in memory. Does nothing once the title scene is open,
    /// because Unity has unloaded what it does not use by then.</summary>
    public static void Keep()
    {
        if (_left == null || _titleOpen)
            return;
        foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ScriptableObject>()))
        {
            if (asset == null || (asset.hideFlags & HideFlags.DontUnloadUnusedAsset) != 0)
                continue;
            asset.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            Kept.Add(asset);
        }
    }

    /// <summary>Takes the marks off for good. Unity unloads only after the mods have heard of the
    /// scene, so this waits for the game's loading step.</summary>
    public static void TitleOpened()
    {
        _titleOpen = true;
        TakeMarksOff();
    }

    private static void TakeMarksOff()
    {
        foreach (var asset in Kept)
        {
            if (asset != null)
                asset.hideFlags &= ~HideFlags.DontUnloadUnusedAsset;
        }
        Kept.Clear();
    }

    private static void FreeFinished()
    {
        while (UnderWay.Count > 0 && IsDone(UnderWay.Peek().Operation))
            SecondsLeft -= GameDataLoadOrder.Seconds(UnderWay.Dequeue().Path);
    }

    // Frees an operation that is done, as its wrapper's finaliser would.
    private static bool IsDone(IntPtr operation)
    {
        if (!AsyncOperation.get_isDone_Injected(operation))
            return false;
        AsyncOperation.InternalDestroy(operation);
        return true;
    }

    private static bool FilmOnScreen()
    {
        var ui = UIManager.Get();
        return ui != null && ui.GetActiveScreen()?.TryCast<SplashUIScreen>() != null;
    }

    // Resources.LoadAsync cannot be called here: its interop body needs
    // ReadOnlySpan<char>.GetPinnableReference, which the generated assemblies lack. The engine
    // function beneath it takes the path as a pointer and a length, and returns the engine's
    // own operation, which has no wrapper here to free it.
    private static unsafe IntPtr Begin(string path, Il2CppSystem.Type type)
    {
        try
        {
            fixed (char* text = path)
            {
                var span = new PathSpan { Begin = text, Length = path.Length };
                return ResourcesAPIInternal.LoadAsyncInternal_Injected(ref Unsafe.AsRef<EngineSpan>(&span), type);
            }
        }
        catch (Exception ex)
        {
            LoaderDebug.Write(_log, $"Game data preload: '{path}' cannot start, so the rest loads with the pass ({ex.GetType().Name}: {ex.Message}).");
            return IntPtr.Zero;
        }
    }
}
