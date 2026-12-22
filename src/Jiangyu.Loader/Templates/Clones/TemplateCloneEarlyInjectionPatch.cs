using System.Reflection;
using HarmonyLib;
using Jiangyu.Loader.Logging;
using Jiangyu.Loader.Runtime;
using Jiangyu.Loader.Runtime.Patching;
using MelonLoader;

namespace Jiangyu.Loader.Templates;

/// <summary>
/// Installs early campaign-lifecycle hooks that ensure Jiangyu clone IDs are
/// present before MENACE starts a new campaign or deserialises a save.
/// </summary>
internal sealed class TemplateCloneEarlyInjectionPatch : IHarmonyPatchModule
{
    private static readonly string[] StrategyStateTypeCandidates =
    {
        "Il2CppMenace.States.StrategyState",
        "Il2CppMenace.Strategy.StrategyState",
        "Menace.States.StrategyState",
        "Menace.Strategy.StrategyState",
    };
    private static readonly string[] SaveSystemTypeCandidates =
    {
        "Il2CppMenace.Strategy.SaveSystem",
        "Menace.Strategy.SaveSystem",
    };
    private static readonly string[] SceneStateSettingsTypeCandidates =
    {
        "Il2CppMenace.States.SceneStateSettings",
        "Menace.States.SceneStateSettings",
    };
    private static readonly string[] GameStartConfigTypeCandidates =
    {
        "Il2CppMenace.GameStartConfig",
        "Menace.GameStartConfig",
    };
    private static readonly string[] SaveSystemLoadMethodNames =
    {
        "Load",
        "ExecLoad",
        "LoadSaveGameCoroutine",
        "TryLoadQuickSave",
    };
    private static readonly string[] SaveSystemDiscoveryMethodNames =
    {
        "TryGetLatestSaveState",
        "TryGetSaveState",
        "GetSortedSaveStates",
    };

    private static TemplateCloneApplier _templateCloneApplier;
    private static TemplatePatchCatalog _patches;
    private static TemplatePassHold _hold;
    private static MelonLogger.Instance _log;

    /// <summary>The late template pass, run as the last prefix on every entry point this
    /// patch hooks, after every other mod's prefix on the same method. An id another loader
    /// registered since Jiangyu's last pass is patched here, before the campaign is built or
    /// the save is read. Set by the content coordinator.</summary>
    public static Func<MelonLogger.Instance, string, IEnumerable<TemplatePassStep>> LatePass { get; set; }

    public TemplateCloneEarlyInjectionPatch(TemplateCloneApplier templateCloneApplier, TemplatePatchCatalog patches, TemplatePassHold hold)
    {
        _hold = hold;
        _templateCloneApplier = templateCloneApplier;
        _patches = patches;
    }

    // Installed when any mod ships clones or patches: the clone prefix needs clones, the
    // late pass needs either, since a patch can target a template another mod's prefix
    // on the same entry point registers.
    public void Install(HarmonyLib.Harmony harmony, LoaderHarmonyPatchContext context)
    {
        _log = context.Log;

        var hasClones = _templateCloneApplier is { HasConfiguredClones: true };
        var hasPatches = _patches is { HasPatches: true };
        if (!hasClones && !hasPatches)
            return;

        var strategyStateType = ResolveStrategyStateType();
        if (strategyStateType != null)
            PatchCreateNewGame(harmony, strategyStateType);
        else
            _log.Warning("Template clone early injection: StrategyState type not found.");

        PatchStartupMethods(harmony);
        PatchLoadMethods(harmony, strategyStateType);
    }

    // JIANGYU-CONTRACT: In the current MENACE build validated by the
    // 2026-04-20 clone-persistence smoke run, clone registration at
    // SceneStateSettings.Awake occurs early enough for both save-slot
    // discovery and the later SaveSystem.Load/ExecLoad path. The additional
    // SaveSystem discovery/load prefixes keep Jiangyu on the same pre-load
    // boundary if MENACE reorders startup work, but scene-load polling alone
    // is too late for clone-backed saves.
    private static Type ResolveStrategyStateType()
    {
        foreach (var candidate in StrategyStateTypeCandidates)
        {
            var resolved = AccessTools.TypeByName(candidate);
            if (resolved != null)
                return resolved;
        }

        return null;
    }

    private static void PatchCreateNewGame(HarmonyLib.Harmony harmony, Type strategyStateType)
    {
        var target = strategyStateType.GetMethod(
            "CreateNewGame",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        if (target == null)
        {
            _log.Warning("Template clone early injection: StrategyState.CreateNewGame not found.");
            return;
        }

        PatchMethod(harmony, target, nameof(CreateNewGamePrefix));
    }

    private static void PatchStartupMethods(HarmonyLib.Harmony harmony)
    {
        var sceneStateSettingsType = ResolveType(SceneStateSettingsTypeCandidates);
        if (sceneStateSettingsType != null)
        {
            var awake = sceneStateSettingsType.GetMethod(
                "Awake",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (awake != null)
                PatchMethod(harmony, awake, nameof(StartupEntryPrefix));
        }

        var gameStartConfigType = ResolveType(GameStartConfigTypeCandidates);
        if (gameStartConfigType != null)
        {
            var beforeSceneLoad = gameStartConfigType.GetMethod(
                "BeforeSceneLoad",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (beforeSceneLoad != null)
                PatchMethod(harmony, beforeSceneLoad, nameof(StartupEntryPrefix));

            var initializeGame = gameStartConfigType.GetMethod(
                "InitializeGame",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (initializeGame != null)
                PatchMethod(harmony, initializeGame, nameof(StartupEntryPrefix));
        }
    }

    private static void PatchLoadMethods(HarmonyLib.Harmony harmony, Type strategyStateType)
    {
        var patchedAny = false;
        var strategyStateTargets = strategyStateType == null
            ? Array.Empty<MethodInfo>()
            : strategyStateType
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(static method =>
                    method.Name.Contains("LoadGame", StringComparison.Ordinal) ||
                    method.Name.Contains("LoadSave", StringComparison.Ordinal))
                .ToArray();

        foreach (var target in strategyStateTargets)
        {
            PatchMethod(harmony, target, nameof(LoadEntryPrefix));
            patchedAny = true;
        }

        var saveSystemType = ResolveSaveSystemType();
        if (saveSystemType == null)
        {
            if (!patchedAny)
                _log.Warning("Template clone early injection: SaveSystem type not found and no StrategyState load methods found.");

            return;
        }

        patchedAny |= PatchNamedStaticMethods(
            harmony,
            saveSystemType,
            SaveSystemLoadMethodNames,
            nameof(LoadEntryPrefix));
        patchedAny |= PatchNamedStaticMethods(
            harmony,
            saveSystemType,
            SaveSystemDiscoveryMethodNames,
            nameof(LoadEntryPrefix));

        if (!patchedAny)
            _log.Warning("Template clone early injection: no recognised StrategyState/SaveSystem load methods found.");
    }

    private static bool PatchNamedStaticMethods(
        HarmonyLib.Harmony harmony,
        Type targetType,
        IEnumerable<string> methodNames,
        string prefixName)
    {
        var patchedAny = false;
        foreach (var methodName in methodNames)
        {
            var targets = targetType
                .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(method => string.Equals(method.Name, methodName, StringComparison.Ordinal))
                .ToArray();

            foreach (var target in targets)
            {
                PatchMethod(harmony, target, prefixName);
                patchedAny = true;
            }
        }

        return patchedAny;
    }

    private static void PatchMethod(HarmonyLib.Harmony harmony, MethodInfo target, string prefixName)
    {
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(TemplateCloneEarlyInjectionPatch), prefixName));
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(TemplateCloneEarlyInjectionPatch), nameof(LatePrefix))
        {
            priority = Priority.Last,
        });
        HarmonyPatching.Installed(_log, $"Patched {target.DeclaringType?.Name}.{target.Name} for early template clone injection.");
    }

    // Priority.Last: runs after the other prefixes on the method, so a template another
    // mod's prefix registered is visible to the pass.
    private static void LatePrefix(MethodBase __originalMethod)
    {
        var trigger = __originalMethod == null
            ? "entry"
            : $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}";
        // Only a startup entry point still finds the pass held here.
        if (_hold.Holding)
            return;
        RunLatePass(trigger);
    }

    private static void RunLatePass(string trigger)
    {
        foreach (var _ in LateSteps(trigger))
        {
        }
    }

    private static IEnumerable<TemplatePassStep> LateSteps(string trigger) => LatePass == null
        ? Array.Empty<TemplatePassStep>()
        : Guarded(LatePass(_log, trigger), $"Template late pass at {trigger}");

    // Steps that throw are reported and end there, and the entry point goes on.
    private static IEnumerable<TemplatePassStep> Guarded(IEnumerable<TemplatePassStep> pass, string what)
    {
        using var steps = pass.GetEnumerator();
        while (true)
        {
            try
            {
                if (!steps.MoveNext())
                    break;
            }
            catch (Exception ex)
            {
                _log?.Error($"{what} failed: {ex}");
                break;
            }
            yield return steps.Current;
        }
    }

    /// <summary>The pass a startup entry point runs, in steps: the clones, then everything that
    /// follows them.</summary>
    public static IEnumerable<TemplatePassStep> HeldPass(string trigger)
    {
        StartupTimings.MarkOnce("held template pass", detail: trigger);
        var marked = GameDataPreload.Stop();
        using var folders = TemplateFolderLookup.Begin();
        foreach (var step in Guarded(CloneSteps(trigger), $"Template clones at {trigger}"))
            yield return step;
        foreach (var step in LateSteps(trigger))
            yield return step;
        if (marked)
            GameDataPreload.Keep();
    }

    private static Type ResolveSaveSystemType()
        => ResolveType(SaveSystemTypeCandidates);

    private static Type ResolveType(IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            var resolved = AccessTools.TypeByName(candidate);
            if (resolved != null)
                return resolved;
        }

        return null;
    }

    private static void CreateNewGamePrefix()
    {
        _hold.Release("CreateNewGame");
        EnsureClonesNow("CreateNewGame");
    }

    private static void StartupEntryPrefix(MethodBase __originalMethod)
    {
        var trigger = __originalMethod == null
            ? "Startup"
            : $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}";
        _hold.StartupReached();
        if (!_hold.Holding)
            EnsureClonesNow(trigger);
    }

    private static void LoadEntryPrefix(MethodBase __originalMethod)
    {
        var trigger = __originalMethod == null
            ? "LoadGame"
            : $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}";
        _hold.Release(trigger);
        EnsureClonesNow(trigger);

        // A save resolves its conversations through ConversationTemplate.GetAll(). Anything
        // that cleared the game's list since the clone pass would leave every cloned
        // conversation in this save unresolved.
        ConversationManagerRegistry.AddClonesToGameList();
    }

    private static void EnsureClonesNow(string trigger)
    {
        foreach (var _ in CloneSteps(trigger))
        {
        }
    }

    private static IEnumerable<TemplatePassStep> CloneSteps(string trigger)
    {
        if (_templateCloneApplier == null || !_templateCloneApplier.HasConfiguredClones)
            yield break;

        StartupTimings.MarkOnce("starting early template registration");
        using var timing = StartupTimings.Measure("early template registration", trigger);
        using var folders = TemplateFolderLookup.Begin();
        _templateCloneApplier.ResetApplyState();
        var applied = 0;
        foreach (var step in _templateCloneApplier.ApplyByType(new Jiangyu.Loader.Logging.LoaderLog(_log)))
        {
            applied += step.Applied;
            yield return step;
        }
        StartupTimings.MarkOnce("after first early template registration", memory: true);

        if (_templateCloneApplier.HasPendingClones)
        {
            _log.Warning(
                $"Template clone early injection via {trigger} completed with unresolved directives still pending.");
            yield break;
        }

        LoaderDebug.Write(_log, $"Template clone early injection via {trigger}: applied {applied} clone registration(s).");
    }
}
