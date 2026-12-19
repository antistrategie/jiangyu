using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Jiangyu.Loader.Logging;

namespace Jiangyu.Loader.Sdk.Types;

/// <summary>
/// Injects a mod's <c>[JiangyuType]</c> subtypes into the IL2CPP type system and
/// maps each ns:Name to its managed type, so the template applier can resolve a
/// KDL <c>type="ns:Name"</c> to the injected type and construct it into a slot.
/// </summary>
internal static class JiangyuTypeRegistry
{
    private static readonly Dictionary<string, Type> ByQualifiedName = new(StringComparer.Ordinal);
    private static readonly HashSet<Type> Injected = new();
    // IL2CPP-side full names of the injected types, for recognising a native
    // instance whose class is mod-injected (its wrapper is typed as the
    // declared base, so the managed Type alone cannot tell).
    private static readonly HashSet<string> InjectedFullNames = new(StringComparer.Ordinal);

    // ClassInjector only exposes the interface-options overload generically
    // (RegisterTypeInIl2Cpp<T>(RegisterTypeOptions)), so an interface-satisfying
    // type registered from a runtime Type goes through the generic via reflection.
    private static readonly MethodInfo RegisterWithOptions = typeof(ClassInjector).GetMethods()
        .First(m => m.Name == nameof(ClassInjector.RegisterTypeInIl2Cpp)
                    && m.IsGenericMethodDefinition
                    && m.GetParameters() is { Length: 1 } p
                    && p[0].ParameterType == typeof(RegisterTypeOptions));

    /// <summary>Inject and record every discovered type from a mod-assembly scan.</summary>
    public static int Register(JiangyuTypeScan scan, IModHostLog log)
    {
        foreach (var error in scan.Errors)
            log.Error(error);

        var injected = 0;
        foreach (var entry in scan.Entries)
        {
            try
            {
                // Mark injected only after Inject() succeeds: a throw must neither latch
                // the type as done (so a re-scan can retry) nor publish a ns:Name that
                // resolves to a type the runtime never actually injected.
                if (!Injected.Contains(entry.ManagedType))
                {
                    Inject(entry);
                    Injected.Add(entry.ManagedType);
                    if (entry.ManagedType.FullName != null)
                        InjectedFullNames.Add(entry.ManagedType.FullName);
                }

                ByQualifiedName[entry.QualifiedName] = entry.ManagedType;
                injected++;
                log.Debug($"injected {entry.QualifiedName} ({entry.ManagedType.Name})");
            }
            catch (Exception ex)
            {
                log.Error($"injection failed for {entry.QualifiedName}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return injected;
    }

    private static void Inject(JiangyuTypeEntry entry)
    {
        InitialiseNativeBases(entry.ManagedType);
        if (entry.Interfaces.Count == 0)
        {
            ClassInjector.RegisterTypeInIl2Cpp(entry.ManagedType);
            return;
        }

        var options = new RegisterTypeOptions { Interfaces = new Il2CppInterfaceCollection(entry.Interfaces) };
        RegisterWithOptions.MakeGenericMethod(entry.ManagedType).Invoke(null, new object[] { options });
    }

    // ClassInjector copies the base class's vtable, and first initialises the base through a
    // Class::Init it finds by signature. The signature Il2CppInterop 1.6 (MelonLoader 0.7.4) adds
    // for Unity 2022.3 also matches MENACE's Unity 6000.0 build, in il2cpp_class_has_references,
    // whose call there sets up fields only and leaves the vtable empty. A base the game has not
    // used yet, such as SkillEventHandlerTemplate at boot, then fails the copy: an abstract base
    // throws ArgumentOutOfRangeException and the type is never injected. mono_class_instance_size
    // runs the real Class::Init before reading the size, so each native base is initialised
    // through it first. Class::Init returns at once for a class already initialised.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint ClassInstanceSize(IntPtr klass);

    private static ClassInstanceSize _classInit;
    private static bool _classInitResolved;

    private static void InitialiseNativeBases(Type type)
    {
        if (!_classInitResolved)
        {
            _classInitResolved = true;
            if (NativeLibrary.TryLoad("GameAssembly.dll", out var module)
                && NativeLibrary.TryGetExport(module, "mono_class_instance_size", out var export))
                _classInit = Marshal.GetDelegateForFunctionPointer<ClassInstanceSize>(export);
        }

        if (_classInit == null)
            return;
        // The managed interop roots above Il2CppSystem.Object have no native class.
        for (var baseType = type.BaseType;
             baseType != null && baseType != typeof(Il2CppObjectBase) && typeof(Il2CppObjectBase).IsAssignableFrom(baseType);
             baseType = baseType.BaseType)
        {
            var klass = Il2CppClassPointerStore.GetNativeClassPointer(baseType);
            if (klass != IntPtr.Zero)
                _classInit(klass);
        }
    }

    /// <summary>Resolve a ns:Name to its injected managed type, if registered.</summary>
    public static bool TryResolve(string qualifiedName, out Type type)
        => ByQualifiedName.TryGetValue(qualifiedName, out type);

    /// <summary>
    /// Whether the native instance's IL2CPP class is a mod-injected type. Matched by the
    /// runtime class full name because the managed wrapper in hand is typed as the declared
    /// base (e.g. SkillEventHandlerTemplate), never as the injected subtype.
    /// </summary>
    public static bool IsInjectedInstance(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase instance)
    {
        if (instance == null || InjectedFullNames.Count == 0)
            return false;
        try
        {
            var fullName = instance.Cast<Il2CppSystem.Object>().GetIl2CppType()?.FullName;
            return fullName != null && InjectedFullNames.Contains(fullName);
        }
        catch
        {
            return false;
        }
    }
}
