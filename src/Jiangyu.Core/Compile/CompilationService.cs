using System.Diagnostics;
using Jiangyu.Core.Abstractions;
using Jiangyu.Core.Assets;
using Jiangyu.Core.Code;
using Jiangyu.Core.Config;
using Jiangyu.Core.Il2Cpp;
using Jiangyu.Core.IO;
using Jiangyu.Core.Localisation;
using Jiangyu.Core.Models;
using Jiangyu.Core.Templates;
using Jiangyu.Core.Unity;
using Jiangyu.Shared.Bundles;
using Jiangyu.Shared.Localisation;
using Jiangyu.Shared.Assets;
using Jiangyu.Shared.Templates;

namespace Jiangyu.Core.Compile;

/// <summary>
/// Input to <see cref="CompilationService.CompileAsync"/>.
/// </summary>
public sealed class CompilationInput
{
    public required ModManifest Manifest { get; init; }
    public required GlobalConfig Config { get; init; }
    public required string ProjectDirectory { get; init; }

    /// <summary>Force a full rebuild, ignoring (and overwriting) the incremental build state.
    /// Defaults to incremental.</summary>
    public bool Clean { get; init; }

    /// <summary>Build for release: exclude dev-only <c>*.Dev.cs</c> sources (dev verbs, debug probes)
    /// from the code DLL. Defaults to a dev build, which includes them for local testing.</summary>
    public bool Release { get; init; }
}

/// <summary>
/// Result from <see cref="CompilationService.CompileAsync"/>.
/// </summary>
public sealed class CompilationResult
{
    public required bool Success { get; init; }
    public string? BundlePath { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Orchestrates compilation of a mod project: templates, code, translations, and the
/// Unity passes that build its prefabs and added assets into bundles.
/// </summary>
public sealed class CompilationService(ILogSink log, IProgressSink progress)
{
    private readonly ILogSink _log = log;
    private readonly IProgressSink _progress = progress;

    public async Task<CompilationResult> CompileAsync(CompilationInput input)
    {
        var manifest = input.Manifest;
        var config = input.Config;
        var projectDir = input.ProjectDirectory;
        var totalSw = Stopwatch.StartNew();
        var phaseSw = Stopwatch.StartNew();

        if (AdditionDiscovery.ReplacementsError(projectDir) is { } replacementsError)
            return Fail(replacementsError);

        // Resolve game data first — needed to detect the Unity version for editor discovery
        var (gameDataPath, gameDataError) = GlobalConfig.ResolveGameDataPath(config);
        if (gameDataPath is null)
            return Fail(gameDataError ?? "Could not resolve game data path.");

        // Detect game Unity version and use it to find the matching editor
        var gameVersion = UnityVersionValidationService.DetectGameVersion(gameDataPath);
        var (unityEditorPath, editorError) = GlobalConfig.ResolveUnityEditorPath(config, gameVersion?.ToString());
        if (unityEditorPath is null)
            return Fail(editorError!);

        var versionValidation = await new UnityVersionValidationService(_log).ValidateAsync(gameDataPath, unityEditorPath);
        if (!versionValidation.Success)
            return Fail(versionValidation.ErrorMessage ?? "Unity version validation failed.");

        var assetPipeline = new AssetPipelineService(gameDataPath, config.GetCachePath(), _progress, _log);

        var additionRoots = AdditionPaths.Roots(projectDir);
        var prefabAdditionDirs = AdditionPaths.CategoryDirs(projectDir, AssetCategory.Prefabs);

        if (AdditionDiscovery.ModelFilesWarning(projectDir) is { } modelFiles)
            _log.Warning(modelFiles);

        // Auto-import host-game prefabs declared in manifest.imports,
        // and auto-build the asset index when stale. Both steps need
        // GameData, which is multi-second to load, so load it lazily and at
        // most once per compile.
        var importedRoot = Path.Combine(projectDir, "unity", "Assets", "Imported");
        var missingImports = manifest.Imports is { Count: > 0 }
            ? manifest.Imports
                .Where(name => !Directory.Exists(Path.Combine(importedRoot, name)))
                .ToList()
            : new List<string>();
        var needsIndex = HasAnyAssetSources(projectDir)
            && !assetPipeline.GetIndexStatus().IsCurrent;

        if (missingImports.Count > 0 || needsIndex)
        {
            var reasons = new List<string>();
            if (missingImports.Count > 0) reasons.Add($"{missingImports.Count} host prefab(s) to import");
            if (needsIndex) reasons.Add("asset index missing/stale");
            _log.Info($"Loading game data ({string.Join(", ", reasons)})...");

            using var session = assetPipeline.LoadAndProcessGameData();

            foreach (var name in missingImports)
            {
                _log.Info($"  importing host prefab: {name}");
                try
                {
                    assetPipeline.ImportPrefabAsUnityAssets(
                        session.GameData,
                        assetName: name,
                        destDir: Path.Combine(importedRoot, name),
                        collection: null,
                        pathId: -1);
                }
                catch (InvalidOperationException ex)
                {
                    return Fail($"Failed to import host prefab '{name}' from imports: {ex.Message}");
                }
            }

            if (needsIndex)
            {
                _log.Info("  building asset index...");
                assetPipeline.BuildIndexFromGameData(session.GameData);
            }
        }

        // Validate that every host-rip GUID referenced outside Imported/ has
        // its rip declared in imports. Catches the silent-pink-
        // material failure where a contributor bakes against a vanilla rip
        // but forgets to add it to the manifest.
        var importValidationError = ImportedPrefabValidator.Validate(projectDir, manifest);
        if (importValidationError != null)
            return Fail(importValidationError);

        // Stale Jiangyu-managed editor scripts would run an older batchmode pipeline
        // against this compiler's expectations (wrong bundle layout, missing steps), and
        // the bundle plan the compiler hands the Unity build is a hard protocol between
        // the two sides. The scripts are Jiangyu-owned, so refresh them in place rather
        // than warning and failing later. Only the editor scripts: the other managed
        // files (README, unity/.gitignore) do not affect a build, so a modder's local
        // edits to them survive until an explicit 'jiangyu unity sync'.
        var refreshedScripts = new UnityProjectScaffolder(_log).RefreshDriftedEditorScripts(projectDir);
        if (refreshedScripts > 0)
            _log.Info($"  Refreshed {refreshedScripts} Jiangyu-managed Unity Editor script(s) to this Jiangyu version.");

        _log.Info($"  [timing] Setup/validation: {phaseSw.Elapsed.TotalSeconds:F1}s");
        phaseSw.Restart();

        // Files under assets/<category>/ or assets/additions/<category>/ are bundled with
        // their relative path (extension stripped) as the Unity Object name, so a template's
        // asset="item/fancy-pen-icon" resolves to the bundle entry of the same name.
        var textures = AdditionDiscovery.Discover(additionRoots, AssetCategory.Textures);
        var sprites = AdditionDiscovery.Discover(additionRoots, AssetCategory.Sprites);
        var audio = AdditionDiscovery.Discover(additionRoots, AssetCategory.Audio);
        var assetCount = textures.Count + sprites.Count + audio.Count;
        _log.Info($"  [timing] Discovery: {phaseSw.Elapsed.TotalSeconds:F1}s");

        // Discover KDL template authoring files
        var templatesDir = Path.Combine(projectDir, "templates");
        var hasKdlTemplates = Directory.Exists(templatesDir)
            && Directory.EnumerateFiles(templatesDir, "*.kdl", SearchOption.AllDirectories).Any();

        if (!HasCompileInputs(projectDir, assetCount))
        {
            // A previous compile's output would otherwise outlive the inputs that made it, and
            // deploy or package would ship it.
            CompiledOutput.Clear(projectDir);
            _log.Info("No assets, prefabs, UI, templates, translations or code found. Nothing to compile, so any previous compiled/ output was removed.");
            return new CompilationResult { Success = true };
        }

        _log.Info($"Compiling {manifest.Name}...");
        _log.Info($"  {textures.Count} texture(s), {sprites.Count} sprite(s) and {audio.Count} audio clip(s) added");

        var bundleName = manifest.Name.ToLowerInvariant().Replace(" ", "_");

        var additionsCatalog = new FileSystemAssetAdditionsCatalog(
            additionRoots,
            unityPrefabsDir: Path.Combine(projectDir, "unity", "Assets", "Prefabs"));
        var nameConflicts = AssetNameValidation.FindConflicts(
            audio,
            sprites,
            textures,
            bundleName,
            additionsCatalog.Names(AssetCategory.Prefabs));
        if (nameConflicts.Count > 0)
        {
            foreach (var conflict in nameConflicts)
                _log.Error($"Asset name conflict: {conflict}");
            return Fail($"Asset name validation failed with {nameConflicts.Count} conflict(s). See errors above.");
        }

        // Start every compile from a clean output tree: everything under compiled/ is build
        // output regenerated below, so wiping first is the one step that clears whatever a
        // previous compile left (a removed bundle, a now-empty templates.json, a renamed code
        // DLL, an older flat layout) instead of a separate stale-delete per artefact.
        var outputDir = CompiledOutput.Reset(projectDir);
        var bundlesDir = Path.Combine(outputDir, Jiangyu.Shared.Bundles.CompiledLayout.BundlesDirName);
        var userUnityDir = Path.Combine(projectDir, "unity");
        var unityBuildDir = Path.Combine(projectDir, ".jiangyu", "unity_build");

        // Incremental build state: per-phase input fingerprints from the last successful
        // compile. --clean starts empty (rebuilds everything) and overwrites the file.
        // compiled/ is wiped and reassembled every compile regardless, so incremental only
        // skips expensive generation (the Unity prefab batchmode) when its inputs are
        // unchanged and its cached output is still present, never reuses a stale compiled/.
        var buildState = input.Clean ? new BuildState() : BuildState.Load(projectDir);
        if (input.Clean)
        {
            // --clean means "trust nothing cached": drop every incremental cache the
            // compile maintains, not just the fingerprint state, so the escape hatch
            // covers the caches too.
            var jiangyuDir = Path.Combine(projectDir, ".jiangyu");
            foreach (var file in new[] { "staged_inputs", "generated_baked", "code_build_state" })
            {
                var path = Path.Combine(jiangyuDir, file);
                if (File.Exists(path))
                    File.Delete(path);
            }
            var restoredCache = Path.Combine(jiangyuDir, "restored_bundles");
            if (Directory.Exists(restoredCache))
                Directory.Delete(restoredCache, recursive: true);
            // The cached bundles and their Unity manifests are incremental state too.
            if (Directory.Exists(unityBuildDir))
                Directory.Delete(unityBuildDir, recursive: true);
        }

        var hasAssets = assetCount > 0;

        // Emit templatePatches + templateClones from KDL: sugar rewrite, path/value
        // validation, clone field checks. Runs before the Unity build so
        // malformed inputs fail fast instead of surfacing as loader-time drops
        // after a slow build succeeded.
        List<CompiledTemplatePatch>? patchSource = null;
        List<CompiledTemplateClone>? cloneSource = null;

        phaseSw.Restart();
        if (hasKdlTemplates)
        {
            var kdlResult = KdlTemplateParser.ParseAll(templatesDir, _log);
            if (kdlResult.ErrorCount > 0)
                return Fail($"KDL template parsing failed with {kdlResult.ErrorCount} error(s). See errors above.");
            _log.Info($"  Parsed {kdlResult.Patches.Count} template patch(es) and {kdlResult.Clones.Count} clone(s) from KDL.");
            patchSource = kdlResult.Patches;
            cloneSource = kdlResult.Clones;
        }

        var templatePatchResult = TemplatePatchEmitter.Emit(patchSource, _log);
        var templateCloneResult = TemplatePatchEmitter.EmitClones(cloneSource, _log);
        var totalEmitErrors = templatePatchResult.ErrorCount + templateCloneResult.ErrorCount;
        if (totalEmitErrors > 0)
            return Fail($"Template compilation failed with {totalEmitErrors} error(s). See errors above.");

        // Build the mod's code/ C# project (if present), injecting game + SDK
        // paths so a fresh clone compiles without `code sync` first, then
        // cross-check every type="ns:Name" against the [JiangyuType]s it produced.
        var gameRoot = Path.GetDirectoryName(gameDataPath)!;
        var (codeSdkDir, _) = GlobalConfig.ResolveSdkDir(config);
        var codeBuild = await new CodeBuildService(_log).BuildAsync(
            projectDir, gameRoot, codeSdkDir, devSources: !input.Release, cacheContext: gameVersion?.ToString());
        if (codeBuild is { Success: false })
            return Fail(codeBuild.Error!);

        var knownCodeTypes = codeBuild?.JiangyuTypeNames ?? (IReadOnlySet<string>)new HashSet<string>();
        var codeTypeErrors = ModCodeValidation.Validate(templatePatchResult.Patches, knownCodeTypes, _log);
        if (codeTypeErrors > 0)
            return Fail($"Code type validation failed with {codeTypeErrors} error(s). See errors above.");

        if (codeBuild is { Success: true })
        {
            var codeOutputDir = Path.Combine(outputDir, Jiangyu.Shared.Bundles.CompiledLayout.CodeDirName);
            Directory.CreateDirectory(codeOutputDir);
            foreach (var dll in codeBuild.DllPaths)
                File.Copy(dll, Path.Combine(codeOutputDir, Path.GetFileName(dll)), overwrite: true);
            _log.Info($"  Packaged {codeBuild.DllPaths.Count} code dll(s) -> {codeOutputDir}");
        }

        // Catalog-aware semantic validation: unknown template types / fields,
        // op-shape rules that depend on collection-vs-scalar (Set on a whole
        // collection, etc.), and NamedArray restrictions. The supplement is
        // optional — when it's present, NamedArray pairings flow through and
        // append/insert/remove on those fields fail loudly here too.
        var assemblyDir = Path.GetDirectoryName(gameDataPath);
        if (assemblyDir is not null
            && (templatePatchResult.Patches?.Count > 0 || templateCloneResult.Clones?.Count > 0))
        {
            var assemblyPath = Path.Combine(assemblyDir, "MelonLoader", "Il2CppAssemblies", "Assembly-CSharp.dll");
            if (File.Exists(assemblyPath))
            {
                var additionalSearchDirs = new List<string>();
                var melonNet6 = Path.Combine(assemblyDir, "MelonLoader", "net6");
                if (Directory.Exists(melonNet6))
                    additionalSearchDirs.Add(melonNet6);

                // Scan the mod's just-built code DLLs into the catalog so a type="ns:Name"
                // construction resolves to its [JiangyuType] and its fields are validated
                // (own plus inherited game members) rather than skipped.
                IReadOnlyList<string> codeAssemblies = codeBuild?.DllPaths ?? [];
                if (codeAssemblies.Count > 0)
                {
                    additionalSearchDirs.Add(Path.GetDirectoryName(codeAssemblies[0])!);
                    if (codeSdkDir is not null)
                        additionalSearchDirs.Add(codeSdkDir);
                }

                var supplement = Il2CppMetadataCache.LoadIfPresent(input.Config.GetCachePath());
                using var catalog = TemplateTypeCatalog.Load(assemblyPath, additionalSearchDirs, supplement, codeAssemblies);
                foreach (var conflict in additionsCatalog.ConflictingNames)
                {
                    _log.Error($"Asset addition '{conflict}': two files share the same logical name in the same category, counting assets/ and assets/additions/ together. Rename one or remove the duplicate.");
                }
                // Load the vanilla game asset index so the validator also
                // accepts asset="..." references targeting in-game assets,
                // not just mod-shipped additions. Null when the index hasn't
                // been built yet — validator falls back to additions-only.
                var loadedAssetIndex = assetPipeline.LoadIndex();
                IGameAssetIndex? gameAssetIndex = loadedAssetIndex != null
                    ? new GameAssetIndex(loadedAssetIndex)
                    : null;

                // Build a SoundBank-name→bankId resolver from the asset index
                // for string-keyed Stem.ID.bankId fields. The names and ids
                // come from the asset index's per-SoundBank BankId metadata,
                // populated by the indexer's pre-pass. When the index is
                // unavailable we pass null; modders writing string-keyed
                // bankIds get a clean error instead of a stale hardcoded
                // answer.
                //
                // Mod-defined SoundBank clones are added too: their bankId
                // is FNV-1a(cloneId), the same hash the loader will apply
                // when patching the clone. Lets cross-references inside the
                // same compile unit (a SAY node's Sound.bankId pointing at
                // a freshly-cloned SoundBank) resolve at validate time.
                IBankIdResolver? bankIdResolver;
                {
                    var bankPairs = new List<KeyValuePair<string, int>>();
                    if (loadedAssetIndex?.Assets is { } indexedAssets)
                    {
                        bankPairs.AddRange(indexedAssets
                            .Where(a => a.Name != null && a.SoundBank?.BankId is not null)
                            .Select(a => new KeyValuePair<string, int>(a.Name!, a.SoundBank!.BankId!.Value)));
                    }
                    if (templateCloneResult.Clones is { } clones)
                    {
                        foreach (var clone in clones)
                        {
                            if (string.Equals(clone.TemplateType, "SoundBank", StringComparison.Ordinal)
                                && !string.IsNullOrEmpty(clone.CloneId))
                            {
                                bankPairs.Add(new KeyValuePair<string, int>(
                                    clone.CloneId,
                                    HashableIdFieldRegistry.Fnv1a32(clone.CloneId)));
                            }
                        }
                    }
                    bankIdResolver = new InMemoryBankIdResolver(bankPairs);
                }

                // Install the indexed tagged-discriminator allowlist so
                // ResolveTaggedDiscriminator only accepts vanilla forms.
                TaggedDiscriminatorIndex.Install(loadedAssetIndex?.TaggedDiscriminators);

                // Resolve modder-authored RoleGuid strings (e.g.
                // `set "RoleGuid" "Entity"` in a SAY composite) against
                // the source conversation's Roles list before the catalog
                // validator's numeric-coercion pass sees them. The pass
                // mutates compiled values in place: String → Int32.
                var roleResolveErrors = RoleGuidResolver.Apply(
                    templatePatchResult.Patches,
                    templateCloneResult.Clones,
                    loadedAssetIndex?.Assets,
                    _log);
                if (roleResolveErrors > 0)
                    return Fail($"Template validation failed with {roleResolveErrors} error(s). See errors above.");

                // Pre-validation auto-fills: clone-identity (bankId/Path)
                // injection. Patch-level — TemplateType + TemplateId are
                // already known from parse, no validator-side inference
                // needed.
                CompositeAutoFillers.ApplyPreValidation(templatePatchResult.Patches);

                var catalogErrors = TemplateCatalogValidator.Validate(
                    templatePatchResult.Patches,
                    templateCloneResult.Clones,
                    catalog,
                    _log,
                    additionsCatalog,
                    gameAssetIndex,
                    bankIdResolver: bankIdResolver);
                if (catalogErrors > 0 || additionsCatalog.ConflictingNames.Count > 0)
                    return Fail($"Template validation failed with {catalogErrors + additionsCatalog.ConflictingNames.Count} error(s). See errors above.");

                // Inject deterministic Guids on ConversationNode/Container
                // composites that the modder didn't number. Vanilla data
                // carries arbitrary editor-allocated ints; clones need
                // distinct values to avoid colliding with the source.
                NodeGuidAutoFiller.Apply(templatePatchResult.Patches, catalog);

                // Post-validation auto-fills that key off composite TypeName
                // (Stem.Sound.id from name; VariationCopyCount parallel-
                // array sync). Inferred composites only get a TypeName
                // after the validator's pass, so these fillers run last.
                CompositeAutoFillers.ApplyPostValidation(templatePatchResult.Patches);
            }
            else if (templatePatchResult.Patches?.Count > 0)
            {
                _log.Warning(
                    $"Template patches were not validated: {assemblyPath} is missing. "
                    + "Template references stay untyped, so the loader cannot hold a patch block for a template another mod registers later.");
            }
        }
        _log.Info($"  [timing] Template compilation: {phaseSw.Elapsed.TotalSeconds:F1}s");

        var compiledManifest = CompiledManifest(manifest, gameVersion?.ToString());

        // The compiled template program ships beside the manifest in its own
        // templates.json, so jiangyu.json stays a lean identity record the loader scans
        // cheaply. Written only when there's something to ship; the clean output tree means
        // there is never a stale file to clear.
        var compiledTemplates = new CompiledTemplatePatchManifest
        {
            TemplatePatches = templatePatchResult.Patches,
            TemplateClones = templateCloneResult.Clones,
        };
        if (!compiledTemplates.IsEmpty)
            await File.WriteAllTextAsync(
                Path.Combine(outputDir, CompiledTemplatePatchManifest.FileName),
                compiledTemplates.ToJson());

        phaseSw.Restart();
        await EmitLocalisationAsync(projectDir, outputDir, manifest.Name, compiledTemplates);
        _log.Info($"  [timing] Localisation: {phaseSw.Elapsed.TotalSeconds:F1}s");

        PortraitTexturePolicy.Apply(textures, templatePatchResult.Patches);

        // A mod with both prefabs and added assets would pay two Unity cold starts. When both
        // have work the prefab pass is folded into the asset pass below (one launch instead of
        // two), and Stage runs after that returns. Otherwise the standalone
        // BuildUnityAdditionPrefabs runs here.
        var hasPrefabWork = AdditionPrefabStaging.ShouldInvokeUnityForBundles(projectDir);
        var combinedUnityPass = hasPrefabWork && hasAssets;

        const string PrefabPhase = "prefabs";
        const string AssetsPhase = "assets";
        // The two Unity outputs read DISJOINT mod inputs: the prefab bundles come from
        // unity/Assets (prefabs, UXML, and the authored/imported assets they depend on),
        // the asset bundles from assets/. Only the surrounding Unity project (editor scripts,
        // ProjectSettings, package versions) is shared. Fingerprinting them separately is
        // what lets a prefab edit skip the asset bundles and an audio or sprite edit skip the
        // prefab bundles, instead of either one invalidating both.
        phaseSw.Restart();
        var unityProjectFingerprint = (hasAssets || hasPrefabWork)
            ? UnityProjectFingerprint(userUnityDir, gameVersion?.ToString())
            : string.Empty;
        // Only computed when a pass that reads it will run, since hashing the tree (which
        // can include large imported rips and authored sources) is wasted otherwise.
        var prefabInputsFingerprint = hasPrefabWork
            ? PrefabInputsFingerprint(userUnityDir, unityProjectFingerprint)
            : string.Empty;
        // Reuse the asset pass when its own inputs are unchanged and the cached output
        // survives. This is the most expensive single part of a compile, so skipping it is
        // the main incremental win. --clean starts from an empty build state.
        var assetsFingerprint = hasAssets
            ? AssetInputsFingerprint(projectDir, unityProjectFingerprint, bundleName, textures)
            : string.Empty;
        _log.Info($"  [timing] Input fingerprints: {phaseSw.Elapsed.TotalSeconds:F1}s");
        // Each half's output is a SET of bundle files recorded with its phase. Reuse
        // requires every recorded file to still be present: an any-file-exists test would
        // silently ship a mod minus whichever bundle went missing.
        var assetBundles = buildState.GetData<List<string>>(AssetsPhase) ?? [];
        var reuseAssets = hasAssets
            && buildState.Matches(AssetsPhase, assetsFingerprint)
            && assetBundles.Count > 0
            && assetBundles.All(name => File.Exists(Path.Combine(unityBuildDir, name)));
        var recordedPrefabBundles = buildState.GetData<List<string>>(PrefabPhase) ?? [];
        var reusePrefabs = hasPrefabWork
            && buildState.Matches(PrefabPhase, prefabInputsFingerprint)
            && recordedPrefabBundles.Count > 0
            && recordedPrefabBundles.All(name => File.Exists(Path.Combine(unityBuildDir, name)));

        void StagePrefabs()
        {
            phaseSw.Restart();
            AdditionPrefabStaging.Stage(
                sourceDirs: [.. prefabAdditionDirs, unityBuildDir],
                bundlesDir,
                compiledManifest,
                gameDataPath,
                _log,
                restoredCacheDir: Path.Combine(projectDir, ".jiangyu", "restored_bundles"),
                cacheKeyContext: gameVersion?.ToString());
            _log.Info($"  [timing] Prefab bundle staging: {phaseSw.Elapsed.TotalSeconds:F1}s");
        }

        if (!combinedUnityPass)
        {
            // Skip the prefab batchmode (a Unity cold start) when its inputs are unchanged
            // since the last successful compile and its cached bundles are still present.
            // Staging below always reruns from the cached output, so compiled/ is reassembled
            // either way; only the slow Unity invocation is avoided.
            if (reusePrefabs)
            {
                _log.Info("  Incremental: prefab inputs unchanged, reusing cached bundles.");
            }
            else
            {
                await BuildUnityAdditionPrefabs(projectDir, unityBuildDir, unityEditorPath);
                if (hasPrefabWork)
                    buildState.Record(PrefabPhase, prefabInputsFingerprint, PrefabBundleFileNames(unityBuildDir));
                else
                    buildState.Remove(PrefabPhase);
            }

            StagePrefabs();
        }
        // No pre-wipe when the prefab build is about to rerun: the cached bundles and
        // their Unity manifests ARE the incremental state that lets an unchanged prefab's
        // bundle skip rebuilding. BuildBundles prunes bundles whose prefab no longer
        // exists, and its verify-with-forced-retry covers the stale-manifest hazard the
        // wipe used to paper over.

        if (!hasAssets)
        {
            await File.WriteAllTextAsync(Path.Combine(outputDir, ModManifest.FileName), compiledManifest.ToJson());
            buildState.Save(projectDir);
            _log.Info($"  -> {Path.Combine(outputDir, ModManifest.FileName)}");
            _log.Info("Done.");
            return new CompilationResult { Success = true };
        }

        // In the combined case the prefab bundles ship from the same Unity launch, so they
        // have their own reuse test against their own fingerprint. Either half being stale
        // launches Unity; each half is then told whether to do its work.
        var assetPassPlan = PlanUnityAssetPass(combinedUnityPass, reuseAssets, reusePrefabs);
        if (assetPassPlan == UnityAssetPassPlan.RebuildPrefabsOnly)
        {
            // The expensive half (staging and baking every added asset) is current while the
            // prefab bundles are not. Run the standalone prefab pass instead of the combined
            // one: Unity's own per-bundle hashing means only the prefabs that actually
            // changed rebuild.
            _log.Info("  Incremental: asset inputs unchanged, rebuilding prefab bundles only.");
            await BuildUnityAdditionPrefabs(projectDir, unityBuildDir, unityEditorPath);
        }
        else if (assetPassPlan == UnityAssetPassPlan.ReuseCachedBundles)
        {
            _log.Info("  Incremental: asset inputs unchanged, reusing cached bundles.");
        }
        else
        {
            phaseSw.Restart();
            Directory.CreateDirectory(unityBuildDir);
            try
            {
                assetBundles = [.. await AssetBundleBuild.RunAsync(
                    unityEditorPath,
                    userUnityDir,
                    bundleName,
                    unityBuildDir,
                    textures,
                    sprites,
                    audio,
                    // Fold the prefab build in only when the prefab half is actually
                    // stale. An audio or sprite edit reruns this pass with the prefab
                    // bundles already current, and rebuilding all of them would add the
                    // whole prefab bundle cost back for nothing.
                    runPrefabs: assetPassPlan == UnityAssetPassPlan.RunAssetsWithPrefabs,
                    log: _log)];
            }
            catch (Exception ex)
            {
                return Fail($"Asset bundle build failed: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
            _log.Info($"  [timing] Asset bundle build: {phaseSw.Elapsed.TotalSeconds:F1}s");
            buildState.Record(AssetsPhase, assetsFingerprint, assetBundles);
        }

        if (combinedUnityPass)
        {
            StagePrefabs();
            // Recorded here for either plan that built them, so a later compile can reuse
            // the cached prefab bundles too.
            buildState.Record(PrefabPhase, prefabInputsFingerprint, PrefabBundleFileNames(unityBuildDir));
        }

        // Asset bundle files and prefab bundles share compiled/bundles/ (and the loader's mod
        // dir), so a name landing in both would clobber on copy.
        phaseSw.Restart();
        var prefabClash = assetBundles
            .Intersect(compiledManifest.AdditionPrefabs ?? [], StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (prefabClash.Count > 0)
            return Fail($"Asset bundle name(s) [{string.Join(", ", prefabClash)}] collide with prefab bundle names. Rename the colliding prefab, UXML, or icon.");

        Directory.CreateDirectory(bundlesDir);
        foreach (var name in assetBundles)
            File.Copy(Path.Combine(unityBuildDir, name), Path.Combine(bundlesDir, $"{name}.bundle"), overwrite: true);
        // Drop outputs a previous plan produced but this one does not (any extensionless
        // file plus its Unity .manifest sibling that is not in the current plan), so
        // unity_build/ never accumulates dead bundles. Not limited to the current name
        // prefix: a mod rename leaves the old prefix behind, and prefab bundles are
        // excluded by their .bundle extension.
        var live = assetBundles.ToHashSet(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(unityBuildDir))
        {
            var name = Path.GetFileName(file);
            var stem = name.EndsWith(".manifest", StringComparison.Ordinal)
                ? name[..^".manifest".Length]
                : name;
            if (stem.EndsWith(".bundle", StringComparison.Ordinal))
                continue;
            if (stem == Path.GetFileName(unityBuildDir))
                continue;
            if (live.Contains(stem))
                continue;
            ResilientFs.DeleteFile(file);
        }
        _log.Info($"  [timing] Asset bundle copy: {phaseSw.Elapsed.TotalSeconds:F1}s ({assetBundles.Count} bundle(s))");

        // Copy manifest alongside the bundles
        await File.WriteAllTextAsync(Path.Combine(outputDir, ModManifest.FileName), compiledManifest.ToJson());
        buildState.Save(projectDir);

        _log.Info($"  -> {bundlesDir}");
        _log.Info($"  [timing] Total: {totalSw.Elapsed.TotalSeconds:F1}s");
        _log.Info("Done.");

        return new CompilationResult { Success = true, BundlePath = Path.Combine(bundlesDir, $"{assetBundles[0]}.bundle") };
    }

    // Relative paths under unity/Assets/ that Unity or Jiangyu regenerate during compile, so they
    // must NOT feed the input fingerprint: Assets/Jiangyu/Staging/ is repopulated every compile from
    // assets/ (already hashed via AssetInputsFingerprint, so hashing it here is both
    // redundant AND unstable — its Unity .meta GUIDs and staged copies change run-to-run, which
    // otherwise defeats incremental reuse entirely), and Library/Temp/obj are editor caches.
    // Assets/Imported/ is left in: baked prefabs reference it and it only changes when the
    // mod's import list does.
    private static bool IsRegeneratedAssetPath(string relative)
        => relative.StartsWith("Jiangyu/Staging/", StringComparison.Ordinal)
            || relative.StartsWith("Library/", StringComparison.Ordinal)
            || relative.StartsWith("Temp/", StringComparison.Ordinal)
            || relative.StartsWith("obj/", StringComparison.Ordinal);

    /// <summary>
    /// Which Unity work the asset section of a compile runs, given the reuse state of its two
    /// independently fingerprinted halves (the asset bundles and the prefab bundles).
    /// </summary>
    internal enum UnityAssetPassPlan
    {
        /// <summary>Both halves current: no Unity launch, cached bundles feed staging.</summary>
        ReuseCachedBundles,
        /// <summary>Asset half current, prefab half stale: the standalone prefab pass runs,
        /// paying one Unity cold start to skip the asset work entirely.</summary>
        RebuildPrefabsOnly,
        /// <summary>Asset half stale, prefab half current (or the mod has no prefab half):
        /// the asset pass runs without the folded prefab build.</summary>
        RunAssets,
        /// <summary>Both halves stale: the asset pass runs with the prefab build folded in,
        /// one Unity launch covering both.</summary>
        RunAssetsWithPrefabs,
    }

    // The prefab phase's cached payload: the bundle files the pass produced, recorded so
    // reuse can demand every one of them rather than accepting any surviving file.
    private static List<string> PrefabBundleFileNames(string unityBuildDir)
        => Directory.Exists(unityBuildDir)
            ? [.. Directory.EnumerateFiles(unityBuildDir, "*.bundle")
                .Select(Path.GetFileName)
                .Where(name => name is not null)
                .Cast<string>()
                .OrderBy(name => name, StringComparer.Ordinal)]
            : [];

    // The whole point of the split fingerprints: each half's staleness triggers only its own
    // work. Kept pure so the truth table is directly testable.
    internal static UnityAssetPassPlan PlanUnityAssetPass(bool combinedUnityPass, bool reuseAssets, bool reuseCombinedPrefabs)
    {
        var prefabHalfCurrent = !combinedUnityPass || reuseCombinedPrefabs;
        if (reuseAssets && !prefabHalfCurrent)
            return UnityAssetPassPlan.RebuildPrefabsOnly;
        if (reuseAssets)
            return UnityAssetPassPlan.ReuseCachedBundles;
        return combinedUnityPass && !reuseCombinedPrefabs
            ? UnityAssetPassPlan.RunAssetsWithPrefabs
            : UnityAssetPassPlan.RunAssets;
    }

    // Fingerprint of the surrounding Unity project, shared by both bundle passes because both
    // run inside it: editor scripts, project settings, package versions. Deliberately excludes
    // Assets/ content, so each pass can add just the part of Assets/ it actually reads and a
    // change to one pass's inputs cannot invalidate the other's.
    internal static string UnityProjectFingerprint(string unityDir, string? gameVersion)
        => FileFingerprint.Combine(
            FileFingerprint.OfDirectory(Path.Combine(unityDir, "Assets", "Jiangyu", "Editor")),
            // Any C# under Assets/ (a modder's AssetPostprocessor, editor utilities) is
            // compiled into every batchmode session and can change how BOTH passes import
            // and bake, so it belongs to the shared project fingerprint, not just the
            // prefab half's full-tree hash.
            FileFingerprint.OfDirectory(Path.Combine(unityDir, "Assets"), IsRegeneratedAssetPath, "*.cs"),
            FileFingerprint.OfDirectory(Path.Combine(unityDir, "ProjectSettings")),
            FileFingerprint.OfFile(Path.Combine(unityDir, "Packages", "manifest.json")),
            // Bundle format tracks the Unity editor (resolved from the game's Unity version),
            // and the bundle-build logic tracks the Jiangyu toolchain version, so a game or
            // compiler upgrade must invalidate the cache even when the mod's own files are
            // unchanged.
            gameVersion ?? string.Empty,
            JiangyuVersion.Current);

    // Fingerprint of the inputs Unity reads when building the addition-prefab bundles: the
    // mod's unity/Assets content. Build-generated subtrees (Assets/Jiangyu/Staging/ and editor
    // caches) are excluded so an unchanged source tree yields a stable fingerprint and
    // incremental reuse can hit.
    //
    // This hashes all of Assets/, not just Assets/Prefabs and Assets/UI, because a prefab's
    // bundle pulls in whatever it references: baked meshes under Assets/Authored (a doll's
    // main.prefab points at its model.gltf) and shared rig assets under Assets/Imported (the
    // animator controller, the ragdoll physics material). Narrowing this to the two bundle-root
    // folders would under-invalidate and ship a stale prefab bundle after a retexture or a
    // re-bake, which is far worse than hashing some source files that no bundle reads.
    internal static string PrefabInputsFingerprint(string unityDir, string unityProjectFingerprint)
        => FileFingerprint.Combine(
            FileFingerprint.OfDirectory(Path.Combine(unityDir, "Assets"), IsRegeneratedAssetPath),
            unityProjectFingerprint);

    // Fingerprint of the inputs the asset pass reads: the mod's assets/ tree (every texture,
    // sprite and audio clip) plus the surrounding Unity project, which carries the game and toolchain versions. Deliberately NOT the unity/Assets
    // content: that pass stages everything it needs out of assets/, so a prefab re-bake leaves
    // this bundle current.
    // The bundle name is an input too: it prefixes every planned bundle file, so a mod
    // rename must rebuild rather than reuse bundles recorded under the old name.
    // Portrait assignments affect texture sampling even when the image bytes are unchanged.
    internal static string AssetInputsFingerprint(
        string projectDir, string unityProjectFingerprint, string bundleName,
        IEnumerable<AddedAsset> textures)
        => FileFingerprint.Combine(
            FileFingerprint.OfDirectory(Path.Combine(projectDir, "assets")),
            unityProjectFingerprint,
            bundleName,
            string.Join("\n", textures.Where(texture => texture.IsStandingPortrait)
                .Select(texture => texture.Name).Order(StringComparer.Ordinal)));

    /// <summary>
    /// Emits the localisation outputs under <c>compiled/locales/</c>: the source catalogue
    /// (<c>&lt;mod&gt;.pot</c>) extracted from the compiled template program, and one
    /// <c>&lt;code&gt;.json</c> translation table plus optional <c>&lt;code&gt;.ui.json</c> map
    /// per locale found under the mod's <c>locales/</c> folder. PO files are scanned recursively
    /// so a localisation-only mod can carry one target per subfolder. Multiple PO files sharing a
    /// locale code merge into one table.
    /// </summary>
    private async Task EmitLocalisationAsync(
        string projectDir, string outputDir, string modName, CompiledTemplatePatchManifest compiledTemplates)
    {
        var catalogue = LocalisationCompiler.ExtractCatalogue(compiledTemplates, modName, out var skippedNested);
        await AddUiKeysFromSourceAsync(projectDir, catalogue);

        var sourceDir = Path.Combine(projectDir, LocaleLayout.SourceDirName);
        var sourcePoFiles = Directory.Exists(sourceDir)
            ? Directory.EnumerateFiles(sourceDir, "*.po", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.Ordinal).ToList()
            : [];

        if (catalogue.Entries.Count == 0 && sourcePoFiles.Count == 0)
            return;

        var localesOut = Path.Combine(outputDir, CompiledLayout.LocalesDirName);
        Directory.CreateDirectory(localesOut);

        if (catalogue.Entries.Count > 0)
        {
            await File.WriteAllTextAsync(
                Path.Combine(localesOut, LocaleLayout.CatalogueFileName(modName)),
                PoFormat.Write(catalogue));
            var skipNote = skippedNested > 0 ? $" ({skippedNested} string(s) not extractable)" : string.Empty;
            _log.Info($"  Localisation: {catalogue.Entries.Count} translatable string(s) -> {LocaleLayout.CatalogueFileName(modName)}{skipNote}");
        }

        // Stage each hand-written .po into compiled/locales/ (preserving subfolders) so it deploys
        // with the mod. The loader reads the .po directly, so there is no compiled table. Compiling
        // here only validates the keys and copies the file.
        foreach (var poPath in sourcePoFiles)
        {
            var code = Path.GetFileNameWithoutExtension(poPath);
            if (!LocaleCatalogue.IsKnownCode(code))
            {
                _log.Warning($"  Localisation: '{Path.GetRelativePath(projectDir, poPath)}' is not a known locale code; skipping.");
                continue;
            }

            var result = LocaleTable.Compile(await File.ReadAllTextAsync(poPath));
            if (result.Malformed > 0)
                _log.Warning($"  Localisation: {result.Malformed} entry(ies) in '{Path.GetFileName(poPath)}' had an unparseable key.");

            var relative = Path.GetRelativePath(sourceDir, poPath);
            var dest = Path.Combine(localesOut, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(poPath, dest, overwrite: true);

            var fieldCount = (result.Translations.TemplatePatches ?? []).Sum(p => p.Set.Count);
            _log.Info($"  Localisation: staged {relative} ({fieldCount} translated field(s), {result.Ui.Count} UI string(s)).");
        }
    }

    // Add UI strings to the catalogue so code and UXML strings appear in the POT for translators
    // without a separate authoring step: literal Locale.Text("key","fallback") calls under code/, and
    // name="@key"-marked elements under unity/. Deduped against entries already present.
    private static async Task AddUiKeysFromSourceAsync(string projectDir, PoFile catalogue)
    {
        var seen = new HashSet<string>(
            catalogue.Entries.Where(e => e.Context != null).Select(e => e.Context!), StringComparer.Ordinal);

        void Add(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key) || !seen.Add(key))
                return;
            var entry = new PoEntry { Context = key, Id = fallback, Str = string.Empty };
            entry.ExtractedComments.Add($"UI · {key}");
            catalogue.Entries.Add(entry);
        }

        async Task ScanAsync(string subDir, string glob, Func<string, IEnumerable<(string Key, string Fallback)>> extract)
        {
            var dir = Path.Combine(projectDir, subDir);
            if (!Directory.Exists(dir))
                return;
            foreach (var file in Directory.EnumerateFiles(dir, glob, SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                string text;
                try { text = await File.ReadAllTextAsync(file); }
                catch { continue; }
                foreach (var (key, fallback) in extract(text))
                    Add(key, fallback);
            }
        }

        await ScanAsync("code", "*.cs", LocalisationCompiler.ExtractUiKeys);
        await ScanAsync("unity", "*.uxml", LocalisationCompiler.ExtractUxmlUiKeys);
    }

    internal static ModManifest CompiledManifest(ModManifest manifest, string? gameUnityVersion)
    {
        var compiled = ModManifest.FromJson(manifest.ToJson());
        compiled.CompiledForUnity = gameUnityVersion;
        compiled.CompiledForJiangyu = JiangyuVersion.Current;
        compiled.TextureReplacements = [];
        // `imports` is a compile-time build input (which host rips to pull before the
        // bake), not runtime metadata. The loader never reads it, so keep it out of the
        // shipped manifest rather than leaking host-asset names into every distribution.
        compiled.Imports = null;
        return compiled;
    }

    /// <summary>
    /// Invokes Unity batchmode against the modder's <c>unity/</c> project to
    /// build each prefab under <c>Assets/Prefabs/</c>, each UXML under <c>Assets/UI/</c> and
    /// each icon under <c>Assets/UI/Icons/</c> into its own AssetBundle (the icons in one
    /// subfolder share a bundle).
    /// Bundles land in <c>&lt;projectDir&gt;/.jiangyu/unity_build/</c> where
    /// <see cref="AdditionPrefabStaging.Stage"/> picks them up. No-op when
    /// <see cref="AdditionPrefabStaging.ShouldInvokeUnityForBundles"/> returns
    /// false.
    /// </summary>
    private async Task BuildUnityAdditionPrefabs(string projectDir, string unityBuildOutputDir, string unityEditorPath)
    {
        if (!AdditionPrefabStaging.ShouldInvokeUnityForBundles(projectDir))
        {
            // The modder removed their last prefab, UXML or icon: clear the previous
            // compile's bundles so Stage does not re-ship them. Asset bundles and their
            // manifests stay. When any of them DO exist there is no wipe at all: the cached
            // bundles and their Unity manifests are the incremental state that lets
            // unchanged sources skip rebuilding, and BuildBundles prunes individual
            // stale bundles itself.
            AdditionPrefabStaging.ClearStaleBuildOutput(unityBuildOutputDir);
            return;
        }

        Directory.CreateDirectory(unityBuildOutputDir);

        var unityProjectDir = Path.Combine(projectDir, "unity");
        // Counted without touching Assets/Prefabs directly: a UI-only project may have none.
        var sources = AdditionPrefabStaging.CountUnityBundleSources(projectDir);

        _log.Info($"  Building Unity bundles from unity/Assets/: {sources.Prefabs} prefab(s), {sources.Uxml} UXML, {sources.Icons} icon(s)...");

        // Bundle files persist across compiles as incremental state, so their existence
        // proves nothing about this run. The build script writes this token to the
        // marker as its last act; a fresh marker with the right token is the only
        // acceptable success signal (same protocol as the asset pass).
        var markerPath = Path.Combine(projectDir, ".jiangyu", "unity_build_prefabs.done");
        var completionToken = Guid.NewGuid().ToString("N");
        if (File.Exists(markerPath))
            File.Delete(markerPath);

        var logFile = Path.Combine(unityProjectDir, "build.log");
        var result = await UnityBundleInvoker.InvokeAsync(new UnityBundleInvocation
        {
            UnityEditor = unityEditorPath,
            ProjectPath = unityProjectDir,
            ExecuteMethod = "Jiangyu.Mod.BuildBundles.BuildAll",
            LogFile = logFile,
            ExtraArgs = [new("completionToken", completionToken)],
            ExpectedOutputPath = markerPath,
        });

        var completed = File.Exists(markerPath)
            && string.Equals(File.ReadAllText(markerPath).Trim(), completionToken, StringComparison.Ordinal);
        if (!result.Success || !completed)
        {
            _log.Error(result.Success
                ? "Unity exited successfully but never reached the end of the bundle build script (no completion marker)."
                : $"Unity exited with code {result.ExitCode} building unity/ bundles.");
            _log.Error($"  Log: {logFile}");
            foreach (var line in result.LogTailLines)
                _log.Error($"  {line}");
            throw new InvalidOperationException("Unity batchmode build for unity/ bundles failed.");
        }

        var builtBundles = Directory.EnumerateFiles(unityBuildOutputDir, "*.bundle").Count();
        _log.Info($"  Unity built {builtBundles} bundle(s) into {unityBuildOutputDir}");
    }

    /// <summary>True when the project has anything to compile: asset inputs, Unity bundle sources
    /// (prefabs, UXML, icons), prebuilt prefab bundles, KDL templates, translations or a code
    /// project with C# sources. A false answer deletes <c>compiled/</c>, so every source the
    /// compile stages has to count here.</summary>
    internal static bool HasCompileInputs(string projectDir, int assetInputCount)
    {
        if (assetInputCount > 0 || AdditionPrefabStaging.ShouldInvokeUnityForBundles(projectDir))
            return true;

        if (AdditionPaths.CategoryDirs(projectDir, AssetCategory.Prefabs).Any(prebuiltPrefabs =>
                Directory.Exists(prebuiltPrefabs)
                && Directory.EnumerateFiles(prebuiltPrefabs, "*.bundle", SearchOption.AllDirectories).Any()))
            return true;

        var templatesDir = Path.Combine(projectDir, "templates");
        if (Directory.Exists(templatesDir)
            && Directory.EnumerateFiles(templatesDir, "*.kdl", SearchOption.AllDirectories).Any())
            return true;

        // A localisation-only mod (e.g. one that only translates another mod) ships just locales/*.po
        // and must still compile so EmitLocalisationAsync emits its tables.
        var localesDir = Path.Combine(projectDir, LocaleLayout.SourceDirName);
        if (Directory.Exists(localesDir)
            && Directory.EnumerateFiles(localesDir, "*.po", SearchOption.AllDirectories).Any())
            return true;

        // A code-only mod (runtime systems with no templates or assets) still needs its DLL built and packaged.
        return CodeBuildService.HasCode(projectDir);
    }

    internal static bool HasAnyAssetSources(string projectDir)
        => AdditionPaths.ScanDirs(projectDir).Any(DirectoryHasAnyFile);

    private static bool DirectoryHasAnyFile(string path)
    {
        return Directory.Exists(path)
            && Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Any();
    }

    public static string[] CollectAssetFiles(string directory, params string[] patterns)
    {
        if (!Directory.Exists(directory))
            return [];

        return [.. patterns
            .SelectMany(p => Directory.GetFiles(directory, p, SearchOption.AllDirectories))
            .OrderBy(f => f)];
    }

    private CompilationResult Fail(string message)
    {
        _log.Error(message);
        return new CompilationResult { Success = false, ErrorMessage = message };
    }

}
