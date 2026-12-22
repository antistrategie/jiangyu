using System.Diagnostics;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Loader.Logging;
using Jiangyu.Loader.Runtime.Patching;
using MelonLoader;
using UnityEngine;

namespace Jiangyu.Loader.Templates;

/// <summary>
/// The prefix on <c>Resources.LoadAll(string, Type)</c>, which every template family the game
/// loads passes through. Releases a held template pass when something asks for a family the
/// mods clone or patch, so a caller sees no less of the mods' work than it does without a hold,
/// and answers the call from <see cref="TemplateFolderLookup"/> while the game loads.
/// While a pass is held, a prefix on <c>Resources.Load(string, Type)</c> does the same for a
/// modded template read by its own path, as the game reads its config assets. The loading
/// screen's quotes are edited there on their own. A template reached through a reference from an
/// unmodded asset passes neither.
/// </summary>
internal sealed class TemplateFolderLoadPatch : IHarmonyPatchModule
{
    // JIANGYU-CONTRACT: LoadingOverlay.Show (RVA 0x88D030) reads this config by path and picks
    // one quote as the game's loading step opens, before the overlay has been drawn. A release
    // there would run the pass on the film's last frame, so its patches go in ahead of the rest.
    // The config holds text alone and refers to no other template.
    public const string LoadingQuoteTypeName = "LoadingQuoteConfig";

    private static TemplatePassHold _hold;
    private static MelonLogger.Instance _log;
    private static Func<IEnumerable<string>> _moddedTypeNames;
    private static Action<MelonLogger.Instance> _editLoadingQuotes;
    private static List<IntPtr> _moddedClasses;

    public TemplateFolderLoadPatch(TemplatePassHold hold, Func<IEnumerable<string>> moddedTypeNames,
        Action<MelonLogger.Instance> editLoadingQuotes)
    {
        _editLoadingQuotes = editLoadingQuotes;
        _hold = hold;
        _moddedTypeNames = moddedTypeNames;
    }

    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        _log = context.Log;
        var target = AccessTools.Method(typeof(Resources), nameof(Resources.LoadAll),
            new[] { typeof(string), typeof(Il2CppSystem.Type) });
        try
        {
            if (target == null)
                throw new MissingMethodException("Resources.LoadAll(string, Type)");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(TemplateFolderLoadPatch), nameof(Prefix)));
            HarmonyPatching.Installed(_log, "Patched Resources.LoadAll for template folder lookups.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Template folder loads cannot be watched, so the template pass runs at startup and takes a few seconds longer: {ex.Message}");
            _hold.Cancel();
        }
        if (!_hold.Holding)
            return;
        if (SplashReadsModdedType() is { } read)
        {
            LoaderDebug.Write(_log, $"Held template pass: a mod edits {read.Name}, which the splash reads, so the pass runs at startup.");
            _hold.Cancel();
            return;
        }
        try
        {
            var byPath = AccessTools.Method(typeof(Resources), nameof(Resources.Load),
                new[] { typeof(string), typeof(Il2CppSystem.Type) })
                ?? throw new MissingMethodException("Resources.Load(string, Type)");
            harmony.Patch(byPath, prefix: new HarmonyMethod(typeof(TemplateFolderLoadPatch), nameof(PathPrefix)));
            HarmonyPatching.Installed(_log, "Patched Resources.Load for the held template pass.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Held template pass: loads by path cannot be watched, so the pass runs at startup instead: {ex.Message}");
            _hold.Cancel();
        }
    }

    // JIANGYU-CONTRACT: UIManager.Awake reads UIConfig ahead of the first scene. The first
    // SceneStateSettings.Awake runs PersistentPlayerSettings' static constructor, which reads
    // GameConfig and keeps every player setting's default for the session, from templates it
    // reaches by reference. Read from GameAssembly.dll and a trace of Resources.Load on an
    // unmodded boot, 2026-12-22.
    // The first modded type of those, or null.
    private static Type SplashReadsModdedType()
    {
        var read = new[]
        {
            typeof(Il2CppMenace.GameConfig),
            typeof(Il2CppMenace.UI.UIConfig),
            typeof(Il2CppMenace.PlayerSettings.BasePlayerSettingTemplate),
        };
        return _moddedTypeNames()
            .Distinct(StringComparer.Ordinal)
            .Select(name => TemplateRuntimeAccess.ResolveTemplateType(name, out _))
            .FirstOrDefault(type => type != null && read.Any(early => early.IsAssignableFrom(type)));
    }

    private static void PathPrefix(Il2CppSystem.Type __1)
    {
        try
        {
            if (!_hold.Holding || !IsModded(__1, orAncestor: false))
                return;
            if (__1.Name == LoadingQuoteTypeName)
                _hold.RunAhead(() => _editLoadingQuotes(_log));
            else
                Release(__1);
        }
        catch (Exception ex)
        {
            _log.Error($"Held template pass failed: {ex}");
        }
    }

    private static bool Release(Il2CppSystem.Type type)
    {
        var requester = Requester();
        var underWay = _hold.UnderWay;
        var ran = _hold.Release($"load of {type.Name}");
        LoaderDebug.Write(_log, $"Held template pass: {requester} asked for {type.Name}, so the pass "
            + (underWay ? "ran to its end at once." : ran ? "ran ahead of the loading bar." : "runs at startup."));
        return ran;
    }

    private static bool Prefix(string __0, Il2CppSystem.Type __1,
        ref Il2CppReferenceArray<UnityEngine.Object> __result, bool __runOriginal)
    {
        try
        {
            var released = _hold.Holding && IsModded(__1, orAncestor: true) && Release(__1);
            try
            {
                // Another mod's prefix may have answered this call.
                if (!__runOriginal || TemplateFolderLookup.TryServe(__0, __1, _log) is not { } served)
                    return true;
                __result = served;
                return false;
            }
            finally
            {
                // Last, because looking the folder up can load it as well.
                if (released)
                    TemplateCloneAncestorPatch.LoadUnderWay(__1);
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Template folder load of '{__0}' failed, left to the game: {ex}");
            return true;
        }
    }

    // The mod method that asked, for a mod author who wants the pass to stay held. The game
    // itself has no managed frame.
    private static string Requester()
    {
        var loader = typeof(TemplateFolderLoadPatch).Assembly;
        foreach (var frame in new StackTrace(1, false).GetFrames())
        {
            var method = frame.GetMethod();
            var assembly = method?.DeclaringType?.Assembly;
            if (assembly == null || assembly == loader || assembly.IsDynamic)
                continue;
            if (assembly.Location.Contains($"{Path.DirectorySeparatorChar}Mods{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                return $"{method.DeclaringType.FullName}.{method.Name}";
        }
        return "the game";
    }

    // A family is modded when a mod clones or patches it, one of its base types or one of its
    // subtypes, since a template is registered under every type from its own up. One asset read
    // by path is only as modded as its own type.
    private static bool IsModded(Il2CppSystem.Type type, bool orAncestor)
    {
        if (type == null)
            return false;
        var requested = IL2CPP.il2cpp_class_from_system_type(type.Pointer);
        if (requested == IntPtr.Zero)
            return false;
        _moddedClasses ??= _moddedTypeNames()
            .Distinct(StringComparer.Ordinal)
            .Select(name => TemplateRuntimeAccess.ResolveTemplateType(name, out _))
            .Where(resolved => resolved != null)
            .Select(Il2CppClassPointerStore.GetNativeClassPointer)
            .Where(pointer => pointer != IntPtr.Zero)
            .Distinct()
            .ToList();
        return _moddedClasses.Any(modded =>
            (orAncestor && IL2CPP.il2cpp_class_is_assignable_from(requested, modded))
            || IL2CPP.il2cpp_class_is_assignable_from(modded, requested));
    }
}
