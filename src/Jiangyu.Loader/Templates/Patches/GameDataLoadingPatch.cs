using System.Reflection;
using HarmonyLib;
using Il2CppMenace.UI;
using Jiangyu.Loader.Logging;
using Jiangyu.Loader.Runtime.Patching;
using MelonLoader;
using UnityEngine;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: GameStartConfig.InitializeGame is the coroutine that loads the game's
// gameplay data between the splash and the title menu. It shows the loading overlay before
// its first yield and loads its first template family (SurfaceTypeTemplate) two yields later,
// so its first resumption has the loading bar on screen and none of its own families read. The
// overlay itself has picked its loading quote by then (see TemplateFolderLoadPatch). Read from
// GameAssembly.dll (MoveNext at RVA 0x4FEDB0) and confirmed by a trace of Resources.LoadAll
// on an unmodded boot, 2026-12-22.
// JIANGYU-CONTRACT: LoadingOverlay fills its bar to m_Progress / (m_MaxProgress - 1), and only
// when UIManager.IncrementLoadingProgress adds to it. InitializeGame opens the overlay at
// progress 1 and adds 1 for each step it finishes. The first frame draws the bar empty whatever
// the progress, because the bar has no width until it has been laid out. The slow disk warning
// counts from the end of the film and first shows after 30 s. Read from GameAssembly.dll (RVAs
// 0x88D4D0, 0x88CE30 and 0x4F4200), 2026-12-22.
/// <summary>Runs a held template pass from the first resumption of the game's own loading step, a
/// few of its steps a frame, after whatever the film was too short to load. Moves the game's
/// loading bar along with it.</summary>
internal sealed class GameDataLoadingPatch : IHarmonyPatchModule
{
    private const string OwnerTypeName = "Il2CppMenace.GameStartConfig";
    private const string CoroutinePrefix = "_InitializeGame_d__";

    // Long enough that drawing the frames in between costs next to nothing, short enough that the
    // bar is seen to move. Most of the pass is a few steps longer than this by themselves.
    private static readonly TimeSpan StepsPerFrame = TimeSpan.FromMilliseconds(100);

    private static TemplatePassHold _hold;
    private static Func<TemplatePassProgress> _measure;
    private static MelonLogger.Instance _log;
    private static PropertyInfo _state;
    private static PropertyInfo _current;
    private static TemplatePassProgress _progress;
    private static LoadingBarSpan? _bar;
    private static IDisposable _folders;
    private static bool _done;

    public GameDataLoadingPatch(TemplatePassHold hold, Func<TemplatePassProgress> measure)
    {
        _hold = hold;
        _measure = measure;
    }

    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        if (!_hold.Holding)
            return;
        _log = context.Log;
        try
        {
            var coroutine = AccessTools.TypeByName(OwnerTypeName)?
                .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(type => type.Name.StartsWith(CoroutinePrefix, StringComparison.Ordinal));
            var moveNext = coroutine?.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _state = coroutine?.GetProperty("__1__state");
            _current = coroutine?.GetProperty("__2__current");
            if (moveNext == null || _state == null || _current == null)
                throw new MissingMethodException($"{OwnerTypeName}.InitializeGame coroutine");
            harmony.Patch(moveNext,
                prefix: new HarmonyMethod(typeof(GameDataLoadingPatch), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(GameDataLoadingPatch), nameof(Postfix)));
            HarmonyPatching.Installed(_log, "Patched GameStartConfig.InitializeGame's loading step for the held template pass.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Held template pass: the game's loading step cannot be hooked, so the pass runs at startup instead: {ex.Message}");
            _hold.Cancel();
        }
    }

    // While any of the work is left, the coroutine goes back to Unity with nothing to wait for
    // instead of taking its own step. Unity draws a frame and resumes it on the next.
    private static bool Prefix(object __instance, ref bool __result)
    {
        if (_done || _state.GetValue(__instance) is not int state || state < 1)
            return true;
        try
        {
            if (_folders == null)
            {
                _folders = TemplateFolderLookup.Begin();
                GameDataPreload.TitleOpened();
            }
            var loading = false;
            if (_hold.Holding && !_hold.UnderWay)
            {
                loading = GameDataPreload.ContinueBehindBar();
                if (_progress == null)
                    OpenBar();
                _progress.Loading(GameDataPreload.SecondsLeft ?? 0);
            }
            if (loading || _hold.Advance("GameStartConfig.InitializeGame loading step", StepsPerFrame, step => _progress.Done(step)))
            {
                MoveBar(_progress.Fraction);
                _current.SetValue(__instance, null);
                __result = true;
                return false;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Held template pass failed: {ex}");
            FinishPass();
        }
        _done = true;
        MoveBar(1);
        return true;
    }

    // The coroutine ends once the game's data is loaded, and the title menu opens. What the pass
    // and the background load brought in and nothing refers to by then is about 0.4 GB with a
    // large mod. Unity drops such assets as a scene opens, and the title scene is open already.
    private static void Postfix(bool __result)
    {
        if (__result || _folders == null)
            return;
        _folders.Dispose();
        _folders = null;
        Resources.UnloadUnusedAssets();
    }

    // The game's own step must not start on a pass that stopped part way.
    private static void FinishPass()
    {
        try
        {
            _hold.Release("GameStartConfig.InitializeGame loading step, after an error");
        }
        catch (Exception ex)
        {
            _log.Error($"Held template pass failed: {ex}");
        }
    }

    private static void OpenBar()
    {
        _progress = _measure();
        TryWithBar(overlay =>
        {
            _bar = LoadingBarSpan.Open(overlay.m_Progress, overlay.m_MaxProgress, _progress.ShareOfLoading);
            overlay.m_MaxProgress += _bar?.Steps ?? 0;
        });
    }

    private static void MoveBar(double fraction)
    {
        if (_bar is { } bar)
            TryWithBar(overlay => UIManager.IncrementLoadingProgress(Math.Max(bar.At(fraction) - overlay.m_Progress, 0)));
    }

    // The bar is only for show: whatever goes wrong with it, the pass goes on without it.
    private static void TryWithBar(Action<LoadingOverlay> action)
    {
        try
        {
            var ui = UIManager.Get();
            if (ui != null && ui.IsLoadingOverlayVisible())
                action(ui.m_LoadingOverlay);
        }
        catch (Exception ex)
        {
            _bar = null;
            LoaderDebug.Write(_log, $"Held template pass: the loading bar cannot be moved ({ex.GetType().Name}: {ex.Message}).");
        }
    }
}
