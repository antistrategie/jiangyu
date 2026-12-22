using System.Diagnostics;
using Jiangyu.Core.Abstractions;
using Jiangyu.Core.IO;
using Jiangyu.Core.Unity;

namespace Jiangyu.Core.Compile;

/// <summary>
/// Builds a mod's added textures, sprites and audio into bundles: mirror the sprite and
/// audio files into the staging tree under
/// <c>unity/Assets/Jiangyu/Staging/Additions/</c>, write the bundle plan, then invoke
/// Unity batchmode against the project. Textures are not staged, because the Unity build
/// decodes them from the source file the plan names and bakes each into a generated asset.
///
/// <para>Staging is a content-stable sync, never a wipe and re-copy. The
/// <c>.meta</c> files Unity writes beside staged files carry the GUIDs its
/// import cache is keyed by, so recreating an unchanged file forces a full
/// re-import of every staged clip and sprite on each build. Rewriting only
/// the files whose content changed keeps GUIDs stable and lets the import
/// cache absorb the rest. Change detection is a recorded content hash per
/// staged file (<c>.jiangyu/staged_inputs</c>), never file times: an export
/// pipeline that preserves timestamps must still restage.</para>
/// </summary>
internal static class AssetBundleBuild
{
    private const string AdditionsDirName = "Additions";

    /// <summary>Runs the build and returns the extensionless bundle files it wrote to
    /// <paramref name="unityBuildDir"/>.</summary>
    public static async Task<IReadOnlyList<string>> RunAsync(
        string unityEditor,
        string userUnityDir,
        string bundleName,
        string unityBuildDir,
        IReadOnlyCollection<AddedAsset> textures,
        IReadOnlyCollection<AddedAsset> sprites,
        IReadOnlyCollection<AddedAsset> audio,
        bool runPrefabs,
        ILogSink log)
    {
        var sw = Stopwatch.StartNew();
        Stage(userUnityDir, sprites, audio);
        var plan = AssetBundlePlan.Build(bundleName, textures, sprites, audio);
        var planPath = Path.Combine(ModStateDir(userUnityDir), "bundle_plan.txt");
        await File.WriteAllTextAsync(planPath, plan.PlanText);
        log.Info($"  [timing]   Write staging data: {sw.Elapsed.TotalSeconds:F1}s ({plan.BundleFiles.Count} planned bundle(s))");

        sw.Restart();
        await InvokeUnityAsync(unityEditor, userUnityDir, unityBuildDir, planPath, plan.BundleFiles, runPrefabs, log);
        log.Info($"  [timing] Unity asset pass: {sw.Elapsed.TotalSeconds:F1}s{(runPrefabs ? " (with prefab pass)" : "")}");
        return plan.BundleFiles;
    }

    internal static void Stage(
        string userUnityDir,
        IEnumerable<AddedAsset> sprites,
        IEnumerable<AddedAsset> audio)
    {
        var stagingRoot = Path.Combine(userUnityDir, "Assets", "Jiangyu", "Staging");
        RemoveOtherStaging(stagingRoot);

        var statePath = Path.Combine(ModStateDir(userUnityDir), "staged_inputs");
        var recordedHashes = LoadStagedInputState(statePath);
        var currentHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (kind, assets) in new[] { ("Audio", audio), ("Sprites", sprites) })
            SyncStagingDirectory(Path.Combine(stagingRoot, AdditionsDirName, kind), kind, assets, recordedHashes, currentHashes);

        SaveStagedInputState(statePath, currentHashes);
    }

    private static string ModStateDir(string userUnityDir)
        => Path.Combine(Path.GetFullPath(Path.Combine(userUnityDir, "..")), ".jiangyu");

    // Staging holds build input only, so a folder this build does not write is a leftover
    // that Unity would go on importing.
    private static void RemoveOtherStaging(string stagingRoot)
    {
        if (!Directory.Exists(stagingRoot))
            return;
        foreach (var directory in Directory.GetDirectories(stagingRoot))
        {
            if (Path.GetFileName(directory) == AdditionsDirName)
                continue;
            ResilientFs.DeleteDirectory(directory);
            ResilientFs.DeleteFile($"{directory}.meta");
        }
    }

    // Mirror the expected files into one staging directory: copy entries whose source
    // content hash differs from the recorded one, delete entries with no surviving
    // source, and leave everything else (files and their .meta GUIDs) untouched. The
    // decision is a content hash, not file times: the hash reads the same bytes the
    // asset fingerprint already pulled through the page cache, and times can lie (a
    // timestamp-preserving export changes content without moving the mtime).
    private static void SyncStagingDirectory(
        string directory,
        string stateKeyPrefix,
        IEnumerable<AddedAsset> assets,
        IReadOnlyDictionary<string, string> recordedHashes,
        Dictionary<string, string> currentHashes)
    {
        var expectedByName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var asset in assets)
            expectedByName[asset.Name + Path.GetExtension(asset.SourceFilePath)] = asset.SourceFilePath;

        if (expectedByName.Count == 0)
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            var directoryMeta = $"{directory}.meta";
            if (File.Exists(directoryMeta))
                File.Delete(directoryMeta);
            return;
        }

        Directory.CreateDirectory(directory);

        foreach (var existing in Directory.GetFiles(directory))
        {
            if (existing.EndsWith(".meta", StringComparison.Ordinal))
                continue;
            if (expectedByName.ContainsKey(Path.GetFileName(existing)))
                continue;
            File.Delete(existing);
        }

        foreach (var (fileName, sourcePath) in expectedByName)
        {
            var destinationPath = Path.Combine(directory, fileName);
            var stateKey = $"{stateKeyPrefix}/{fileName}";
            var sourceHash = FileFingerprint.OfFile(sourcePath);
            currentHashes[stateKey] = sourceHash;
            if (File.Exists(destinationPath)
                && recordedHashes.TryGetValue(stateKey, out var recorded)
                && recorded == sourceHash)
                continue;
            File.Copy(sourcePath, destinationPath, overwrite: true);
        }

        // A meta whose asset no longer exists would draw an orphan warning from Unity.
        // Swept after the copies so a meta belonging to a file restaged this run (its GUID,
        // and with it any references) survives.
        foreach (var meta in Directory.GetFiles(directory, "*.meta"))
        {
            var assetPath = meta[..^".meta".Length];
            if (!File.Exists(assetPath))
                File.Delete(meta);
        }
    }

    private static Dictionary<string, string> LoadStagedInputState(string path)
    {
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
            return state;
        foreach (var line in File.ReadAllLines(path))
        {
            var separator = line.LastIndexOf('\t');
            if (separator > 0)
                state[line[..separator]] = line[(separator + 1)..];
        }
        return state;
    }

    private static void SaveStagedInputState(string path, Dictionary<string, string> state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, state
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}\t{kvp.Value}"));
    }

    private static async Task InvokeUnityAsync(
        string unityEditor,
        string userUnityDir,
        string unityBuildDir,
        string planPath,
        IReadOnlyList<string> bundleFiles,
        bool runPrefabs,
        ILogSink log)
    {
        var stateDir = ModStateDir(userUnityDir);
        var logFile = Path.Combine(stateDir, "unity_build_assets.log");
        // The planned bundle files persist across compiles (they ARE the incremental
        // state), so their existence proves nothing about THIS run. The build script
        // writes this token to the marker as its last act after verifying its outputs;
        // a fresh marker with the right token is the only acceptable success signal.
        var markerPath = Path.Combine(stateDir, "unity_build_assets.done");
        var completionToken = Guid.NewGuid().ToString("N");
        if (File.Exists(markerPath))
            File.Delete(markerPath);

        var extra = new List<KeyValuePair<string, string>>
        {
            new("bundlePlanPath", planPath),
            new("outputDir", unityBuildDir),
            new("completionToken", completionToken),
        };
        // When set, BuildAssets runs BuildBundles.RunCore() first in the same Unity
        // batchmode session. CompilationService turns this on when a mod has both prefab
        // work and asset work, saving one Unity cold start.
        if (runPrefabs)
            extra.Add(new("runPrefabs", "true"));

        var result = await UnityBundleInvoker.InvokeAsync(new UnityBundleInvocation
        {
            UnityEditor = unityEditor,
            ProjectPath = userUnityDir,
            ExecuteMethod = "Jiangyu.Mod.BuildAssets.BuildAll",
            LogFile = logFile,
            ExtraArgs = extra,
            // Retry a cold-project run that never reached the build script. The marker is
            // deleted above, so unlike the bundle files it cannot be satisfied by a
            // previous run.
            ExpectedOutputPath = markerPath,
            Log = log,
        });

        var completed = File.Exists(markerPath)
            && string.Equals(File.ReadAllText(markerPath).Trim(), completionToken, StringComparison.Ordinal);
        var missing = bundleFiles.Where(name => !File.Exists(Path.Combine(unityBuildDir, name))).ToList();
        if (result.Success && completed && missing.Count == 0)
            return;

        var logTail = string.Join(Environment.NewLine, result.LogTailLines);
        var reason = !result.Success
            ? $"failed (exit code {result.ExitCode})"
            : !completed
                ? "exited successfully but never reached the end of the build script (no completion marker)"
                : $"exited successfully but did not write [{string.Join(", ", missing)}]";
        throw new InvalidOperationException(
            $"Unity asset build {reason}, even after a cold-project retry. Log: {logFile}{Environment.NewLine}{logTail}".Trim());
    }
}
