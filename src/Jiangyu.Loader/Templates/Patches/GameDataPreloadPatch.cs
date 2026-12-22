using HarmonyLib;
using Jiangyu.Loader.Runtime.Patching;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: SplashUIScreen.ContinueToTitleScreen is where the intro film ends, whether
// it ran out or was skipped. It stops the film and then calls
// SceneManagerHelper.EnsureSceneIsLoaded, which asks Unity for the title scene. Read from
// GameAssembly.dll (RVAs 0x52BB40 and 0x62C310), 2026-12-22.
/// <summary>Finishes the background load of the game's data before a scene opens. Unity waits
/// for that load at this point anyway, and then drops everything it brought in.</summary>
internal sealed class GameDataPreloadPatch : IHarmonyPatchModule
{
    private static MelonLoader.MelonLogger.Instance _log;

    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        _log = context.Log;
        try
        {
            var open = AccessTools.Method(typeof(Il2CppMenace.Tools.SceneManagerHelper),
                nameof(Il2CppMenace.Tools.SceneManagerHelper.EnsureSceneIsLoaded))
                ?? throw new MissingMethodException("SceneManagerHelper.EnsureSceneIsLoaded");
            harmony.Patch(open, prefix: new HarmonyMethod(typeof(GameDataPreloadPatch), nameof(Prefix)));
            HarmonyPatching.Installed(_log, "Patched SceneManagerHelper.EnsureSceneIsLoaded for the game data preload.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Game data preload: scene changes cannot be watched, so skipping the intro film early loads the game's data twice: {ex.Message}");
        }
    }

    private static void Prefix()
    {
        try
        {
            GameDataPreload.Finish();
        }
        catch (Exception ex)
        {
            _log.Error($"Game data preload failed: {ex}");
        }
    }
}
