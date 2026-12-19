using Il2CppMenace.Conversations;
using Il2CppMenace.Strategy;
using Jiangyu.Loader.Runtime.Patching;
using MelonLoader;

namespace Jiangyu.Loader.Templates;

/// <summary>
/// Drops events that a save holds without their conversation, once <c>EventManager</c> has
/// read them.
///
/// <para>A save names an event's conversation by path, and a path the game cannot resolve leaves
/// the event with no template. That happens when the mod that added the conversation is gone,
/// and in a save written after such a load, which no longer names the conversation at all.
/// <c>EventMessageElement.Init</c> throws on such an event when the system map screen opens, so
/// the rest of the screen is never set up and no operation can be selected. A scheduled
/// menace-detected event is held as the conversation itself, which comes back null.</para>
/// </summary>
internal sealed class SavedEventGuardPatch : IHarmonyPatchModule
{
    private const string Label = "Saved event guard";

    private static MelonLogger.Instance _log;

    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        _log = context.Log;
        HarmonyPatching.TryPostfix(
            harmony, "Il2CppMenace.Strategy.EventManager", "ProcessSaveState",
            typeof(SavedEventGuardPatch), nameof(ProcessSaveStatePostfix), _log, Label);
    }

    private static void ProcessSaveStatePostfix(EventManager __instance, SaveState __0)
    {
        try
        {
            if (__instance == null || __0 == null || !__0.IsLoading())
                return;
            var dropped = DropWhere(__instance.m_SystemMapEvents, HasNoTemplate)
                + DropWhere(__instance.m_MissionSelectEvents, HasNoTemplate)
                + DropWhere(__instance.m_CatastrophicAuthorityEvents, HasNoTemplate)
                + DropWhere(__instance.m_ScheduledMenaceDetectedEvents, IsMissing);
            if (dropped > 0)
                _log.Warning($"{Label}: dropped {dropped} event(s) whose conversation the save could not find.");
        }
        catch (Exception ex)
        {
            _log.Warning($"{Label}: checking the loaded events failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool HasNoTemplate(ConversationInstance instance) => instance?.GetTemplate() == null;

    private static bool IsMissing(ConversationTemplate template) => template == null;

    private static int DropWhere<T>(Il2CppSystem.Collections.Generic.List<T> list, Func<T, bool> drop)
    {
        var dropped = 0;
        for (var i = (list?.Count ?? 0) - 1; i >= 0; i--)
        {
            if (!drop(list[i]))
                continue;
            list.RemoveAt(i);
            dropped++;
        }
        return dropped;
    }
}
