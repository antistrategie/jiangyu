using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Loader.Diagnostics;
using Jiangyu.Loader.Runtime;
using MelonLoader;
using UnityEngine;
using DataTemplate = Il2CppMenace.Tools.DataTemplate;
using SkillEventHandlerTemplate = Il2CppMenace.Tactical.Skills.SkillEventHandlerTemplate;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: Resources.LoadAll goes through every asset that each asset in the folder
// refers to, at any depth, and again for the next asset and the next call, whether or not any
// of it still has to load. That is 3.8 million steps and 1 s for the 46 armies, and most of the
// time a template pass takes. Of the assets with a class of the game's own, each has the last part
// of its path as its name, no path holds two besides a skill's event handlers, and none without a
// path has the name of one with a path. The rest do not hold to this: a path of the UI's holds a
// document and its style sheet. Verified against the shipped files, 8,409 such assets, 2026-12-22.
// The "lookups" dev flag checks every answer.
/// <summary>
/// Answers <c>Resources.LoadAll(folder, type)</c> from the assets already in memory while a
/// template pass or the game's own loading step runs, with the same assets in the same order.
/// Only for the game's own types, and Unity answers for the others.
/// </summary>
internal static class TemplateFolderLookup
{
    private static PackagedAssetPaths _paths;
    private static bool _unavailable;
    private static PackagedAssetLookup<UnityEngine.Object> _lookup;
    private static int _depth;
    private static bool _checking;

    /// <summary>Starts answering, until the scope closes. One opened inside another shares what
    /// it has found.</summary>
    public static IDisposable Begin()
    {
        _depth++;
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private bool _closed;

        public void Dispose()
        {
            if (_closed)
                return;
            _closed = true;
            if (--_depth == 0)
                _lookup = null;
        }
    }

    /// <summary>The assets of the requested type, or null to leave the call to Unity.</summary>
    public static Il2CppReferenceArray<UnityEngine.Object> TryServe(string folder, Il2CppSystem.Type type, MelonLogger.Instance log)
    {
        if (_depth == 0 || _unavailable || _checking || type == null || string.IsNullOrEmpty(folder))
            return null;
        var requested = IL2CPP.il2cpp_class_from_system_type(type.Pointer);
        if (requested == IntPtr.Zero || !IsGameAsset(requested) || MayBePart(requested))
            return null;
        using var timing = StartupTimings.Measure("folder lookup", folder);
        List<UnityEngine.Object> assets;
        try
        {
            assets = (_lookup ??= Open()).In(folder);
        }
        catch (Exception ex)
        {
            TurnOff(ex, log);
            return null;
        }
        assets.RemoveAll(asset => !IsA(IL2CPP.il2cpp_object_get_class(asset.Pointer), requested));
        var result = new Il2CppReferenceArray<UnityEngine.Object>(assets.Count);
        for (var i = 0; i < assets.Count; i++)
            Il2CppGcWrites.SetElement(result, i, assets[i]);
        if (DevFlags.IsEnabled("lookups"))
            Check(folder, type, assets, log);
        return result;
    }

    /// <summary>The paths in the folders, each of them once.</summary>
    public static IEnumerable<string> PathsIn(IEnumerable<string> folders, MelonLogger.Instance log)
    {
        if (_unavailable)
            return Array.Empty<string>();
        try
        {
            var paths = Paths();
            var seen = new HashSet<string>();
            var found = new List<string>();
            foreach (var folder in folders)
            {
                foreach (var path in paths.In(folder))
                {
                    if (seen.Add(path))
                        found.Add(path);
                }
            }
            return found;
        }
        catch (Exception ex)
        {
            TurnOff(ex, log);
            return Array.Empty<string>();
        }
    }

    // Unity's own answer carries the clones a loader patch adds to it, which are no part of this.
    private static void Check(string folder, Il2CppSystem.Type type, List<UnityEngine.Object> found, MelonLogger.Instance log)
    {
        _checking = true;
        try
        {
            var packaged = Resources.LoadAll(folder, type).Where(IsPackaged).Select(asset => asset.Pointer).ToList();
            if (packaged.SequenceEqual(found.Select(asset => asset.Pointer)))
                log.Msg($"Folder lookup of {type.Name} in '{folder}': {found.Count} asset(s), as Unity finds them.");
            else
                log.Error($"Folder lookup of {type.Name} in '{folder}': {found.Count} asset(s) where Unity finds {packaged.Count}, or in another order.");
        }
        finally
        {
            _checking = false;
        }
    }

    // An object made at run time, such as a clone, has a negative instance id.
    private static bool IsPackaged(UnityEngine.Object asset) => asset != null && asset.GetInstanceID() > 0;

    private static PackagedAssetPaths Paths()
        => _paths ??= PackagedAssetPaths.Parse(File.ReadAllBytes(Path.Combine(Application.dataPath, "globalgamemanagers")));

    private static PackagedAssetLookup<UnityEngine.Object> Open() => new(
        Paths(), InMemory, path => Resources.Load(path, Il2CppType.Of<ScriptableObject>()), asset => asset != null);

    // Unity answers every call from here on, to the same effect.
    private static void TurnOff(Exception ex, MelonLogger.Instance log)
    {
        _unavailable = true;
        log.Warning($"Template folder lookups are off, so loading takes a few seconds longer: {ex.Message}");
    }

    private static IEnumerable<(string Name, UnityEngine.Object Asset)> InMemory()
    {
        var bundled = BundledNames();
        foreach (var asset in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ScriptableObject>()))
        {
            if (!IsPackaged(asset))
                continue;
            var type = IL2CPP.il2cpp_object_get_class(asset.Pointer);
            if (!IsGameAsset(type) || IsA(type, ClassOf<SkillEventHandlerTemplate>()))
                continue;
            var name = asset.name;
            if (!bundled.Contains(name))
                yield return (name, asset);
        }
    }

    // A mod's bundle can hold a copy of one of the game's assets, which looks the same in memory.
    // A bundle lists what was put in it by name, and not what came along because that refers to it.
    private static HashSet<string> BundledNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // MelonLoader's bundle type, because the game ships without Unity's.
        foreach (var bundle in Il2CppAssetBundleManager.GetAllLoadedAssetBundles())
        {
            if (bundle.GetAllAssetNames() is not { } paths)
                continue;
            foreach (var path in paths)
                names.Add(Path.GetFileNameWithoutExtension(path));
        }
        return names;
    }

    private static bool IsGameAsset(IntPtr type)
        => IL2CPP.il2cpp_class_get_image(type) == IL2CPP.il2cpp_class_get_image(ClassOf<DataTemplate>())
            && IsA(type, ClassOf<ScriptableObject>());

    // A type that takes in assets stored as parts of others, which have no path of their own.
    private static bool MayBePart(IntPtr requested)
        => IsA(requested, ClassOf<SkillEventHandlerTemplate>()) || IsA(ClassOf<SkillEventHandlerTemplate>(), requested);

    private static IntPtr ClassOf<T>() => Il2CppClassPointerStore<T>.NativeClassPtr;

    private static bool IsA(IntPtr type, IntPtr parent) => IL2CPP.il2cpp_class_is_assignable_from(parent, type);
}
