using HarmonyLib;
using Il2CppMenace.Strategy;
using Jiangyu.Loader.Logging;
using Jiangyu.Loader.Runtime.Patching;
using MelonLoader;

namespace Jiangyu.Loader.Templates;

/// <summary>
/// Guards tactical spawn of a modular vehicle that carries no mountable
/// weapons. MENACE's <c>ModularVehicleSystem.VisuallyMountWeapons</c> calls
/// <c>ItemsModularVehicle.CheckForTwinFire</c>, which reads the first weapon
/// slot without a bounds check. A modkit vehicle whose <c>ModularVehicle</c> has
/// no slots (e.g. a cosmetic chassis that fights through its pilot's skills) makes
/// that read throw <see cref="IndexOutOfRangeException"/>. The throw propagates out
/// of <c>Element.Create</c>, leaving the element half-built so its per-frame
/// <c>Element.Update</c> then null-refs forever and the mission appears frozen.
///
/// A Harmony prefix skips CheckForTwinFire for a vehicle with no slots, which has
/// no weapons to pair, so nothing throws and the rest of VisuallyMountWeapons runs.
/// The skip has to sit on CheckForTwinFire itself: when another mod patches that
/// method, its interop trampoline catches the throw and logs it as an error before
/// a guard on the caller can see it.
///
/// A finalizer swallows any other exception escaping VisuallyMountWeapons so
/// <c>Element.Create</c> still runs to completion. Both are inert for vanilla
/// vehicles, which always have slots.
/// </summary>
internal sealed class ModularVehicleSpawnGuardPatch : IHarmonyPatchModule
{
    private const string TypeNameSuffix = "ModularVehicleSystem";
    private const string MethodName = "VisuallyMountWeapons";
    private const string TwinFireTypeName = "ItemsModularVehicle";
    private const string TwinFireMethodName = "CheckForTwinFire";

    private static MelonLogger.Instance _log;
    private static readonly HashSet<string> _warnedSignatures = new();

    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        _log = context.Log;
        InstallTwinFireSkip(harmony);

        var method = Il2CppMethodResolver.Find(TypeNameSuffix, MethodName, new[] { "ItemContainer", "Transform" }, exact: false, _log, "Modular vehicle spawn guard");
        if (method == null)
        {
            _log.Warning($"Modular vehicle spawn guard: {TypeNameSuffix}.{MethodName} not found; weaponless modular vehicles may crash on spawn.");
            return;
        }

        try
        {
            harmony.Patch(method,
                finalizer: new HarmonyMethod(typeof(ModularVehicleSpawnGuardPatch), nameof(Finalizer)));
            HarmonyPatching.Installed(_log, $"Modular vehicle spawn guard: hooked {method.DeclaringType?.Name}.{MethodName}.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Modular vehicle spawn guard: patch failed: {ex.Message}");
        }
    }

    private static void InstallTwinFireSkip(HarmonyLib.Harmony harmony)
    {
        var method = Il2CppMethodResolver.Find(TwinFireTypeName, TwinFireMethodName, Array.Empty<string>(), exact: true, _log, "Modular vehicle spawn guard");
        if (method == null)
        {
            _log.Warning($"Modular vehicle spawn guard: {TwinFireTypeName}.{TwinFireMethodName} not found; slotless modular vehicles may log an error on spawn.");
            return;
        }

        try
        {
            harmony.Patch(method,
                prefix: new HarmonyMethod(typeof(ModularVehicleSpawnGuardPatch), nameof(TwinFirePrefix)));
            HarmonyPatching.Installed(_log, $"Modular vehicle spawn guard: hooked {method.DeclaringType?.Name}.{TwinFireMethodName}.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Modular vehicle spawn guard: {TwinFireMethodName} patch failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Prefix. Returning false skips the pairing check for a vehicle with no slots, after
    /// clearing the flag as the original does first. Any other vehicle runs the original.
    /// </summary>
    public static bool TwinFirePrefix(ItemsModularVehicle __instance)
    {
        var slots = __instance.Slots;
        if (slots == null || slots.Length > 0)
            return true;
        __instance.IsTwinFire = false;
        return false;
    }

    /// <summary>
    /// Finalizer. Returning null clears any pending exception from the original
    /// method, so a weapon-mount failure no longer aborts the surrounding
    /// <c>Element.Create</c>. Each distinct signature is logged once, which leaves a
    /// breadcrumb for whatever failure is hidden here.
    /// </summary>
    public static Exception Finalizer(Exception __exception)
    {
        if (__exception != null)
        {
            // Il2CppException.Message embeds a "--- BEGIN IL2CPP STACK TRACE ---" block, which reads
            // like an unhandled error in the log even though this exception was caught and swallowed.
            // Keep only the first line: enough to identify the case, without the alarming trace text.
            var message = __exception.Message ?? string.Empty;
            var firstLineBreak = message.IndexOfAny(new[] { '\r', '\n' });
            if (firstLineBreak >= 0)
                message = message.Substring(0, firstLineBreak);
            var signature = __exception.GetType().Name + ": " + message;
            if (signature.Length > 200)
                signature = signature.Substring(0, 200);
            if (_warnedSignatures.Add(signature))
                LoaderDebug.Write(_log, $"Modular vehicle spawn guard: swallowed in {MethodName}, spawn continues. {signature}");
        }
        return null;
    }
}
