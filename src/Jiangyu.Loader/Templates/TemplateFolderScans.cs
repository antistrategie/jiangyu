using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Loader.Runtime;
using UnityEngine;
using DataTemplate = Il2CppMenace.Tools.DataTemplate;

namespace Jiangyu.Loader.Templates;

/// <summary>
/// Answers repeated <c>Resources.LoadAll(folder, type)</c> calls on one folder from a single
/// load while a template pass runs. Several template types share a folder (every item type is
/// under <c>Data/Items/</c>), and Unity has to load each asset in it to tell its script class,
/// so each call after the first costs a walk of the whole folder and loads nothing new.
/// </summary>
internal static class TemplateFolderScans
{
    private sealed class Folder
    {
        public Il2CppReferenceArray<UnityEngine.Object> Assets;
        public IntPtr[] Classes;
    }

    private static readonly RepeatedFolderLoads<Folder> Folders = new();

    public static IDisposable BeginPass() => Folders.Begin();

    /// <summary>The assets of the requested type, or null to leave the call to Unity.</summary>
    public static Il2CppReferenceArray<UnityEngine.Object> TryServe(string folder, Il2CppSystem.Type type)
    {
        if (type == null)
            return null;
        var requested = IL2CPP.il2cpp_class_from_system_type(type.Pointer);
        if (requested == IntPtr.Zero
            || !IL2CPP.il2cpp_class_is_assignable_from(Il2CppClassPointerStore<DataTemplate>.NativeClassPtr, requested))
            return null;
        var scan = Folders.Request(folder, Load);
        if (scan == null)
            return null;

        var matches = new List<int>();
        var fits = new Dictionary<IntPtr, bool>();
        for (var i = 0; i < scan.Classes.Length; i++)
        {
            var candidate = scan.Classes[i];
            if (!fits.TryGetValue(candidate, out var fit))
                fits[candidate] = fit = candidate != IntPtr.Zero && IL2CPP.il2cpp_class_is_assignable_from(requested, candidate);
            if (fit)
                matches.Add(i);
        }

        var result = new Il2CppReferenceArray<UnityEngine.Object>(matches.Count);
        for (var i = 0; i < matches.Count; i++)
            Il2CppGcWrites.CopyElements(scan.Assets.Pointer, matches[i], result.Pointer, i, 1);
        return result;
    }

    private static Folder Load(string folder)
    {
        using var timing = StartupTimings.Measure("shared folder scan", folder);
        var assets = Resources.LoadAll(folder, Il2CppType.Of<DataTemplate>());
        var classes = new IntPtr[assets?.Length ?? 0];
        for (var i = 0; i < classes.Length; i++)
        {
            var asset = Il2CppGcWrites.ElementPointer(assets.Pointer, i);
            classes[i] = asset == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_object_get_class(asset);
        }
        return new Folder { Assets = assets, Classes = classes };
    }
}
