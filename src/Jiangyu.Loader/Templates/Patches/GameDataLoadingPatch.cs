using System.Reflection;
using HarmonyLib;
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
/// <summary>Releases a held template pass at the first resumption of the game's own loading
/// step.</summary>
internal sealed class GameDataLoadingPatch : IHarmonyPatchModule
{
    private const string OwnerTypeName = "Il2CppMenace.GameStartConfig";
    private const string CoroutinePrefix = "_InitializeGame_d__";

    private static TemplatePassHold _hold;
    private static MelonLogger.Instance _log;
    private static PropertyInfo _state;

    public GameDataLoadingPatch(TemplatePassHold hold) => _hold = hold;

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
            if (moveNext == null || _state == null)
                throw new MissingMethodException($"{OwnerTypeName}.InitializeGame coroutine");
            harmony.Patch(moveNext, prefix: new HarmonyMethod(typeof(GameDataLoadingPatch), nameof(Prefix)));
            HarmonyPatching.Installed(_log, "Patched GameStartConfig.InitializeGame's loading step for the held template pass.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Held template pass: the game's loading step cannot be hooked, so the pass runs at startup instead: {ex.Message}");
            _hold.Cancel();
        }
    }

    private static void Prefix(object __instance)
    {
        if (!_hold.Holding || _state.GetValue(__instance) is not int state || state < 1)
            return;
        try
        {
            _hold.Release("GameStartConfig.InitializeGame loading step");
            // The pass leaves behind what its folder loads read and nothing kept, about 0.4 GB
            // with a large mod. Unity drops such assets as a scene opens, and the title scene
            // is open already.
            Resources.UnloadUnusedAssets();
        }
        catch (Exception ex)
        {
            _log.Error($"Held template pass failed: {ex}");
        }
    }
}
