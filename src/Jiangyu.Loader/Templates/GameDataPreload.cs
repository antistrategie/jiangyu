using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Jiangyu.Loader.Logging;
using Il2CppMenace.UI;
using Il2CppMenace.UI.Menu;
using MelonLoader;
using UnityEngine;
using EngineSpan = UnityEngine.Bindings.ManagedSpanWrapper;
using StrategyConfig = Il2CppMenace.Strategy.StrategyConfig;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: StrategyConfig is one asset at this Resources path, and the game loads it
// by that path during GameStartConfig.InitializeGame on every boot. Its references reach most
// of the game's items, units and their art, so it is most of what the template pass and the
// game's own loading step wait for. Path read from a trace of Resources.Load on an unmodded
// boot, 2026-12-22. SplashUIScreen is the active screen for as long as the film plays.
/// <summary>
/// Loads the game's gameplay data in the background while a held template pass waits, which is
/// for as long as the intro film plays. The game loads the same asset after the film in one
/// blocking call, which then finds it in memory. Unity drops unused assets as a scene opens and
/// sees no reference held on the .NET side, so the asset is marked to stay and a load still
/// under way is finished before the scene opens (<see cref="GameDataPreloadPatch"/>). The game
/// keeps the asset for the whole session, so the mark is never taken off.
/// </summary>
internal static class GameDataPreload
{
    private const string StrategyConfigPath = "Data/Configs/Strategy/strategy_config";

    // Loading in the background leaves the process about 0.3 GB larger at the title than the same
    // load made in one call, and a PC with 8 GB has little to spare there.
    private const int LeastMemoryMb = 12000;

    private static bool _started;
    private static bool _underWay;
    private static float _startedAt;
    private static MelonLogger.Instance _log;

    /// <summary>Whether the load under way is this one, which reads the asset without looking
    /// anything up in it.</summary>
    public static bool Loading { get; private set; }

    public static void Start(TemplatePassHold hold, MelonLogger.Instance log)
    {
        if (_started)
            return;
        _started = true;
        _log = log;
        if (SystemInfo.systemMemorySize < LeastMemoryMb)
            return;
        MelonCoroutines.Start(Load(hold));
    }

    // Laid out as the engine's ManagedSpanWrapper, whose interop fields are read-only.
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PathSpan
    {
        public char* Begin;
        public int Length;
    }

    private static IEnumerator Load(TemplatePassHold hold)
    {
        // The splash scene opens its screen with blocking loads, and Unity finishes every
        // background load ahead of a blocking one. Started any sooner, this would hold the
        // film back until it had finished.
        while (hold.Holding && !FilmOnScreen())
            yield return null;
        if (!hold.Holding)
            yield break;

        _startedAt = Time.realtimeSinceStartup;
        var operation = Begin();
        _underWay = operation != IntPtr.Zero;
        while (_underWay && !AsyncOperation.get_isDone_Injected(operation))
            yield return null;
        Finish();
    }

    /// <summary>Waits for a load under way and marks its asset to stay in memory. Does nothing
    /// when none is.</summary>
    public static void Finish()
    {
        if (!_underWay)
            return;
        _underWay = false;
        UnityEngine.Object loaded;
        Loading = true;
        try { loaded = Resources.Load(StrategyConfigPath, Il2CppType.Of<StrategyConfig>()); }
        finally { Loading = false; }
        if (loaded != null)
            loaded.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        LoaderDebug.Write(_log, loaded == null
            ? $"Game data preload: nothing at '{StrategyConfigPath}', the game loads it itself."
            : $"Game data preload: finished in {Time.realtimeSinceStartup - _startedAt:F1}s.");
    }

    private static bool FilmOnScreen()
    {
        var ui = UIManager.Get();
        return ui != null && ui.GetActiveScreen()?.TryCast<SplashUIScreen>() != null;
    }

    // Resources.LoadAsync cannot be called here: its interop body needs
    // ReadOnlySpan<char>.GetPinnableReference, which the generated assemblies lack. The engine
    // function beneath it takes the path as a pointer and a length, and returns the engine's
    // own operation. That operation is never wrapped or freed, which leaves a few hundred bytes
    // for the one load a boot makes.
    private static unsafe IntPtr Begin()
    {
        try
        {
            fixed (char* path = StrategyConfigPath)
            {
                var span = new PathSpan { Begin = path, Length = StrategyConfigPath.Length };
                return ResourcesAPIInternal.LoadAsyncInternal_Injected(ref Unsafe.AsRef<EngineSpan>(&span), Il2CppType.Of<StrategyConfig>());
            }
        }
        catch (Exception ex)
        {
            LoaderDebug.Write(_log, $"Game data preload: not started ({ex.GetType().Name}: {ex.Message}), the game loads it itself.");
            return IntPtr.Zero;
        }
    }
}
