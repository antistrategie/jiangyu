using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Loader.Runtime;
using Jiangyu.Loader.Runtime.Patching;
using MelonLoader;
using UnityEngine;
using DataTemplate = Il2CppMenace.Tools.DataTemplate;
using DataTemplateLoader = Il2CppMenace.Tools.DataTemplateLoader;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: DataTemplateLoader.LoadTemplates<T> calls the non-generic
// Resources.LoadAll(string, Type), then builds both lookup tables from its result.
// Appending here preserves the first GetAll<Ancestor>() snapshot without forcing
// a broad ancestor folder such as EffectListTemplate's Data/ to load during cloning.
internal sealed class TemplateCloneAncestorPatch : IHarmonyPatchModule
{
    private static readonly TemplateAncestorRegistry<DataTemplate> Registry = new();
    // Clones under their own type, which only the family load that released a held pass takes.
    private static readonly TemplateAncestorRegistry<DataTemplate> OwnTypeRegistry = new();
    private static readonly Dictionary<Type, (IntPtr NativeType, string Folder)> Types = new();
    private static IntPtr _loadUnderWay;
    private static MelonLogger.Instance _log;
    private readonly TemplateCloneApplier _clones;

    public static bool Installed { get; private set; }

    private readonly TemplatePassHold _hold;

    public TemplateCloneAncestorPatch(TemplateCloneApplier clones, TemplatePassHold hold)
    {
        _clones = clones;
        _hold = hold;
    }

    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        if (!_clones.HasConfiguredClones)
            return;
        _log = context.Log;
        var target = AccessTools.Method(typeof(Resources), nameof(Resources.LoadAll),
            new[] { typeof(string), typeof(Il2CppSystem.Type) });
        try
        {
            if (target == null)
                throw new MissingMethodException("Resources.LoadAll(string, Type)");
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(TemplateCloneAncestorPatch), nameof(Postfix)));
            Installed = true;
            HarmonyPatching.Installed(_log, "Patched Resources.LoadAll for deferred template ancestor registration.");
        }
        catch (Exception ex)
        {
            _log.Warning($"Deferred template ancestor registration unavailable, using eager registration: {ex.Message}");
            // A family load that released a held pass would come back without its clones.
            _hold.Cancel();
        }
    }

    public static void Remember(Type type, string id, DataTemplate clone)
        => Remember(Registry, type, id, clone);

    /// <summary>Remembers a clone under its own type, for <see cref="LoadUnderWay"/>.</summary>
    public static void RememberOwnType(Type type, string id, DataTemplate clone)
        => Remember(OwnTypeRegistry, type, id, clone);

    /// <summary>Marks the load of <paramref name="type"/> now under way as one the clones of
    /// that very type registered during. The game builds the family's table from its result
    /// and replaces the one the clones went into, so this one result has to carry them. Any
    /// other load of the type's folder returns the packaged assets alone.</summary>
    public static void LoadUnderWay(Il2CppSystem.Type type) => _loadUnderWay = type.Pointer;

    private static void Remember(TemplateAncestorRegistry<DataTemplate> registry, Type type, string id, DataTemplate clone)
    {
        if (!Types.TryGetValue(type, out var slot))
        {
            var nativeType = Il2CppType.From(type);
            slot = (nativeType.Pointer, DataTemplateLoader.GetBaseFolder(nativeType));
            Types[type] = slot;
        }
        registry.Remember(slot.NativeType, slot.Folder, id, clone);
    }

    private static void Postfix(string __0, Il2CppSystem.Type __1,
        ref Il2CppReferenceArray<UnityEngine.Object> __result)
    {
        if (__1 == null)
            return;
        var underWay = _loadUnderWay != IntPtr.Zero && _loadUnderWay == __1.Pointer;
        if (underWay)
            _loadUnderWay = IntPtr.Zero;
        if (__result == null)
            return;
        if (underWay && OwnTypeRegistry.TryGet(__1.Pointer, __0, out var clones))
            Append(ref __result, clones, __0);
        // Conversations are not DataTemplates and keep a registry of their own.
        if (underWay && ConversationManagerRegistry.ClonesOf(__1) is { Count: > 0 } conversations)
            Append(ref __result, conversations);
        if (Registry.TryGet(__1.Pointer, __0, out clones))
            Append(ref __result, clones, __0);
    }

    private static void Append(
        ref Il2CppReferenceArray<UnityEngine.Object> result, IReadOnlyDictionary<string, DataTemplate> clones, string folder)
    {
        using var timing = StartupTimings.Measure("deferred ancestor registration", folder);
        var missing = TemplateAncestorRegistry<DataTemplate>.Missing(clones, LoadedIds(result));
        if (missing.Count > 0)
            Append(ref result, missing);
    }

    private static void Append<T>(ref Il2CppReferenceArray<UnityEngine.Object> result, IReadOnlyList<T> missing)
        where T : UnityEngine.Object
    {
        var merged = new Il2CppReferenceArray<UnityEngine.Object>(result.Length + missing.Count);
        Il2CppGcWrites.CopyElements(result.Pointer, 0, merged.Pointer, 0, result.Length);
        for (var i = 0; i < missing.Count; i++)
            Il2CppGcWrites.SetElement(merged, result.Length + i, missing[i]);
        result = merged;
    }

    private static IEnumerable<string> LoadedIds(Il2CppReferenceArray<UnityEngine.Object> loaded)
    {
        foreach (var asset in loaded)
        {
            var template = asset?.TryCast<DataTemplate>();
            if (template != null)
                yield return template.GetID();
        }
    }
}
