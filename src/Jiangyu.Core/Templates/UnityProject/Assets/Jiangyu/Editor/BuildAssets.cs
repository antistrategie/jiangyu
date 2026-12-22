using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jiangyu.Mod
{
    /// <summary>
    /// Builds the mod's added textures, sprites and audio into the bundles the compile
    /// pipeline planned. Invoked in batchmode by Jiangyu's AssetBundleBuild.
    /// </summary>
    public static class BuildAssets
    {
        // Vorbis quality for clips that compress. 0.7 is transparent for speech and
        // ambience at about a tenth of the PCM size.
        private const float VorbisQuality = 0.7f;

        // Clips above this sample rate keep PCM. A rate above 48 kHz is a deliberate
        // effects-fidelity choice (the game's own gunfire and impacts ship as 96 kHz PCM
        // while its speech is 48 kHz Vorbis), and short effects fire in quantity, where
        // dozens of concurrent Vorbis decodes cost more than the few megabytes PCM keeps
        // resident. Speech never arrives above 48 kHz, so the rate carries the intent
        // without a per-clip setting.
        private const int VorbisMaximumSampleRate = 48000;

        private const string StagingRoot = "Assets/Jiangyu/Staging/Additions";
        private const string GeneratedDir = StagingRoot + "/Generated";
        private const string SpritesDir = StagingRoot + "/Sprites";
        private const string AudioDir = StagingRoot + "/Audio";

        private static bool IsSpriteSourceExtension(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg";
        }

        public static void BuildAll()
        {
            var args = Environment.GetCommandLineArgs();
            var outputDir = GetArg(args, "-outputDir");
            var bundlePlanPath = GetArg(args, "-bundlePlanPath");
            var completionToken = GetArg(args, "-completionToken");
            var runPrefabs = string.Equals(GetArg(args, "-runPrefabs"), "true", StringComparison.OrdinalIgnoreCase);

            // Co-locating the prefab pass with the asset pass in one Unity
            // batchmode session saves the second cold start (~5-8s on a
            // Linux Editor) when a mod has both. The compile pipeline
            // sets -runPrefabs true when both passes have work; the standalone
            // BuildBundles entry still exists for prefab-only builds.
            if (runPrefabs)
            {
                if (!BuildBundles.RunCore())
                {
                    EditorApplication.Exit(1);
                    return;
                }
            }

            if (string.IsNullOrEmpty(outputDir) || string.IsNullOrEmpty(bundlePlanPath))
            {
                Debug.LogError("[Jiangyu] Missing required args: -outputDir and -bundlePlanPath");
                EditorApplication.Exit(1);
                return;
            }

            var plan = BundlePlan.Load(bundlePlanPath);

            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var modRoot = Path.GetFullPath(Path.Combine(projectRoot, ".."));
            var bakedStatePath = Path.Combine(modRoot, ".jiangyu", "generated_baked");
            // What the previous successful build materialised under Generated/, by input
            // hash. An unchanged input keeps its .asset (and with it the GUID Unity's
            // per-bundle hashing sees), so its bundle hashes as current and is skipped.
            // A changed one is deleted and recreated, which is exactly the signal that
            // rebuilds its bundle. The file is written only after a verified build, so a
            // failed bake re-bakes on the next run.
            var bakedState = LoadBakedState(bakedStatePath);
            var newBakedState = new Dictionary<string, string>();
            var expectedGenerated = new HashSet<string>();

            Directory.CreateDirectory(GeneratedDir);
            AssetDatabase.Refresh();

            // Every asset is collected into its planned bundle and shipped via the explicit
            // AssetBundleBuild map passed to BuildAssetBundles below. Nothing gets a
            // persistent assetBundleName: the prefab pass (BuildBundles) builds every
            // assignment in the project, so an assignment on a staged or generated asset
            // would fold every added asset into that pass as well.
            var assetsByBundle = new Dictionary<string, List<string>>();
            var textureFormats = new Dictionary<TextureFormat, int>();
            foreach (var planned in plan.Textures)
            {
                var assetPath = $"{GeneratedDir}/{planned.Name}.asset";
                string bakedHash;
                if (!(bakedState.TryGetValue(planned.Name, out bakedHash) && bakedHash == planned.Hash && File.Exists(assetPath)))
                {
                    if (File.Exists(assetPath))
                        AssetDatabase.DeleteAsset(assetPath);
                    var texture = CreateTexture(planned);
                    CompressToBlocks(texture);
                    if (planned.StandingPortrait)
                    {
                        // Standing artwork is sampled on the GPU. Set the serialised flag
                        // so the bundle retains its pixels but the player omits their CPU copy.
                        using (var serialised = new SerializedObject(texture))
                        {
                            serialised.FindProperty("m_IsReadable").boolValue = false;
                            serialised.ApplyModifiedPropertiesWithoutUndo();
                        }
                    }
                    textureFormats.TryGetValue(texture.format, out var formatCount);
                    textureFormats[texture.format] = formatCount + 1;
                    AssetDatabase.CreateAsset(texture, assetPath);
                }
                newBakedState[planned.Name] = planned.Hash;
                expectedGenerated.Add($"{planned.Name}.asset");
                AddToBundle(assetsByBundle, planned.Bundle, assetPath);
            }

            if (textureFormats.Count > 0)
                Debug.Log("[Jiangyu] Textures baked as: " + string.Join(", ",
                    textureFormats.OrderByDescending(pair => pair.Value).Select(pair => pair.Value + " " + pair.Key)));

            var spriteAssetCount = 0;
            // Sprites go through Unity's standard TextureImporter path. A Sprite created
            // over a runtime Texture2D leaves m_RD.texture serialised as an unresolvable
            // PPtr in the bundle, which the runtime aliases with whatever asset shares the
            // fileID slot, and the UI canvas that renders the sprite is trashed. The file
            // sits as a project asset and Unity's importer produces a properly
            // serialisable Texture2D + Sprite pair.
            if (Directory.Exists(SpritesDir))
            {
                foreach (var pngFile in Directory.GetFiles(SpritesDir, "*.*", SearchOption.TopDirectoryOnly))
                {
                    if (!IsSpriteSourceExtension(pngFile))
                        continue;

                    var importer = AssetImporter.GetAtPath(pngFile) as TextureImporter;
                    if (importer == null)
                    {
                        // A freshly staged file has no meta yet, so import once to
                        // materialise the importer before configuring it.
                        AssetDatabase.ImportAsset(pngFile, ImportAssetOptions.ForceSynchronousImport);
                        importer = AssetImporter.GetAtPath(pngFile) as TextureImporter;
                    }
                    if (importer == null)
                        throw new InvalidDataException($"Failed to acquire TextureImporter for '{pngFile}'");

                    // Reconfigure and reimport only when the saved settings differ.
                    // Staging keeps unchanged files and their metas in place across
                    // builds, so on a warm project this loop costs no imports.
                    // A sprite compresses to BC7, the importer's high-quality setting on
                    // desktop, which needs dimensions that divide by four. A PNG whose
                    // dimensions do not is padded in its staged copy, and its sprite is
                    // the original rectangle of the padded texture, so it is drawn at
                    // the size it was authored at. Any other unaligned file stays
                    // uncompressed because block formats cannot encode it.
                    var paddedRect = PadToBlocks(pngFile, importer);
                    var wantCompression = paddedRect.HasValue || IsBlockAligned(importer)
                        ? TextureImporterCompression.CompressedHQ
                        : TextureImporterCompression.Uncompressed;
                    var wantMode = paddedRect.HasValue ? SpriteImportMode.Multiple : SpriteImportMode.Single;
                    if (importer.textureType != TextureImporterType.Sprite
                        || importer.spriteImportMode != wantMode
                        || (paddedRect.HasValue && !HasSpriteRect(importer, paddedRect.Value))
                        || !importer.alphaIsTransparency
                        || importer.alphaSource != TextureImporterAlphaSource.FromInput
                        || importer.mipmapEnabled
                        || importer.filterMode != FilterMode.Bilinear
                        || importer.wrapMode != TextureWrapMode.Clamp
                        || importer.maxTextureSize != SpriteMaximumSize
                        || importer.textureCompression != wantCompression)
                    {
                        importer.textureType = TextureImporterType.Sprite;
                        importer.spriteImportMode = wantMode;
                        if (paddedRect.HasValue)
                            SetSpriteRect(importer, Path.GetFileNameWithoutExtension(pngFile), paddedRect.Value);
                        importer.alphaIsTransparency = true;
                        importer.alphaSource = TextureImporterAlphaSource.FromInput;
                        importer.mipmapEnabled = false;
                        importer.filterMode = FilterMode.Bilinear;
                        importer.wrapMode = TextureWrapMode.Clamp;
                        importer.maxTextureSize = SpriteMaximumSize;
                        importer.textureCompression = wantCompression;
                        importer.SaveAndReimport();
                    }

                    // Persistent staging means this meta survives into prefab-pass runs,
                    // so scrub any bundle assignment it carries.
                    if (!string.IsNullOrEmpty(importer.assetBundleName))
                        importer.assetBundleName = string.Empty;

                    var importedSprite = AssetDatabase.LoadAssetAtPath<Sprite>(pngFile);
                    if (importedSprite == null)
                        throw new InvalidDataException($"Failed to import sprite '{pngFile}'");

                    AddToBundle(assetsByBundle, plan.SpritesBundle, pngFile);
                    spriteAssetCount++;
                }
            }

            var audioAssetCount = 0;
            var audioGuids = AssetDatabase.FindAssets("t:AudioClip", new[] { AudioDir });
            foreach (var guid in audioGuids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(assetPath))
                    continue;

                var importer = AssetImporter.GetAtPath(assetPath);
                if (importer == null)
                    continue;

                var clipName = Path.GetFileNameWithoutExtension(assetPath);

                // Speech and ambience compile to Vorbis held compressed in memory: the
                // decode runs at play time for a fraction of a core, and the clip sits in
                // memory at a tenth of its PCM size, where PCM decoded at load would pin the
                // whole clip set from the moment the bundle catalog touches it. Clips above
                // VorbisMaximumSampleRate keep PCM decoded at load, see that constant.
                if (importer is AudioImporter audioImporter)
                {
                    var keepPcm = KeepsPcm(assetPath);
                    var wantFormat = keepPcm ? AudioCompressionFormat.PCM : AudioCompressionFormat.Vorbis;
                    var wantLoadType = keepPcm ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
                    var settings = audioImporter.defaultSampleSettings;
                    if (settings.compressionFormat != wantFormat
                        || settings.loadType != wantLoadType
                        || (!keepPcm && Math.Abs(settings.quality - VorbisQuality) > 0.001f))
                    {
                        settings.compressionFormat = wantFormat;
                        settings.loadType = wantLoadType;
                        if (!keepPcm)
                            settings.quality = VorbisQuality;
                        audioImporter.defaultSampleSettings = settings;
                        audioImporter.SaveAndReimport();
                    }
                }

                // Persistent staging means this meta survives into prefab-pass runs,
                // so scrub any bundle assignment it carries.
                if (!string.IsNullOrEmpty(importer.assetBundleName))
                    importer.assetBundleName = string.Empty;
                string audioBundle;
                if (!plan.AudioBundles.TryGetValue(clipName, out audioBundle))
                    throw new InvalidDataException($"Bundle plan has no entry for audio clip '{clipName}'");
                AddToBundle(assetsByBundle, audioBundle, assetPath);
                audioAssetCount++;
            }

            if (assetsByBundle.Count == 0)
            {
                Debug.LogError("[Jiangyu] No textures, sprites, or audio assets found to bundle");
                EditorApplication.Exit(1);
                return;
            }

            // Anything materialised by a previous plan but absent from this one is dead:
            // its input left the mod, so its asset (and meta) must not linger in Generated/
            // where a later bundle could still pull it in.
            foreach (var file in Directory.GetFiles(GeneratedDir, "*.asset", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(file);
                if (!expectedGenerated.Contains(fileName))
                    AssetDatabase.DeleteAsset($"{GeneratedDir}/{fileName}");
            }

            AssetDatabase.SaveAssets();

            Directory.CreateDirectory(outputDir);

            Debug.Log($"[Jiangyu] Prepared {plan.Textures.Count} texture(s), {spriteAssetCount} sprite(s), {audioAssetCount} audio clip(s) across {assetsByBundle.Count} bundle(s)");

            var builds = assetsByBundle
                .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
                .Select(kvp => new AssetBundleBuild
                {
                    assetBundleName = kvp.Key,
                    assetNames = kvp.Value.ToArray(),
                })
                .ToArray();
            var expectedBundles = new List<string>(assetsByBundle.Keys);

            // LZ4 (chunk-based): compresses each bundle FILE on disk without changing the assets
            // inside. It is block compression decoded on demand by LoadFromFile, so load stays
            // streamed and runtime memory is unchanged.
            //
            // Incremental first: with stable staged GUIDs and the baked-state skip above, an
            // unchanged group's bundle hashes as current and is not rebuilt, which is the whole
            // point of splitting. The stale-manifest hazard (Unity skipping a bundle yet writing
            // nothing while reporting success) is caught by the verify below and recovered with
            // one forced rebuild.
            var manifest = BuildPipeline.BuildAssetBundles(
                outputDir,
                builds,
                BuildAssetBundleOptions.ChunkBasedCompression,
                EditorUserBuildSettings.activeBuildTarget);

            if (manifest == null)
            {
                Debug.LogError("[Jiangyu] BuildAssetBundles returned null");
                EditorApplication.Exit(1);
                return;
            }

            if (!BundleBuildVerify.AllWritten(outputDir, expectedBundles, manifest, "[Jiangyu] (incremental)"))
            {
                Debug.LogWarning("[Jiangyu] incremental asset build left expected bundle(s) unwritten, retrying with ForceRebuildAssetBundle.");
                manifest = BuildPipeline.BuildAssetBundles(
                    outputDir,
                    builds,
                    BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                    EditorUserBuildSettings.activeBuildTarget);
                if (manifest == null || !BundleBuildVerify.AllWritten(outputDir, expectedBundles, manifest, "[Jiangyu] (forced)"))
                {
                    EditorApplication.Exit(1);
                    return;
                }
            }

            SaveBakedState(bakedStatePath, newBakedState);
            // Written last: the compile pipeline treats a fresh marker carrying its token
            // as the only proof this script ran to completion, since the bundle files
            // themselves persist across compiles as incremental state.
            if (!string.IsNullOrEmpty(completionToken))
                File.WriteAllText(Path.Combine(modRoot, ".jiangyu", "unity_build_assets.done"), completionToken);
            EditorApplication.Exit(0);
        }

        private static void AddToBundle(Dictionary<string, List<string>> assetsByBundle, string bundle, string assetPath)
        {
            if (string.IsNullOrEmpty(bundle))
                throw new InvalidDataException($"Bundle plan assigns no bundle for '{assetPath}'");
            List<string> assets;
            if (!assetsByBundle.TryGetValue(bundle, out assets))
            {
                assets = new List<string>();
                assetsByBundle[bundle] = assets;
            }
            assets.Add(assetPath);
        }

        private static Dictionary<string, string> LoadBakedState(string path)
        {
            var state = new Dictionary<string, string>();
            if (!File.Exists(path))
                return state;
            foreach (var line in File.ReadAllLines(path))
            {
                var parts = line.Split('\t');
                if (parts.Length == 2)
                    state[parts[0]] = parts[1];
            }
            return state;
        }

        private static void SaveBakedState(string path, Dictionary<string, string> state)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var lines = new List<string>(state.Count);
            foreach (var kvp in state)
                lines.Add(kvp.Key + "\t" + kvp.Value);
            lines.Sort(StringComparer.Ordinal);
            File.WriteAllLines(path, lines);
        }

        private sealed class PlannedTexture
        {
            public string Name;
            public string Bundle;
            public string Hash;
            public bool StandingPortrait;
            public string SourcePath;
        }

        /// <summary>
        /// The compile-side bundle plan (see Jiangyu's AssetBundlePlan): which bundle each
        /// asset ships in, plus the source file and input hash of each texture, so an
        /// unchanged one can keep its generated asset and GUID across builds.
        /// </summary>
        private sealed class BundlePlan
        {
            public readonly Dictionary<string, string> AudioBundles = new Dictionary<string, string>();
            public readonly List<PlannedTexture> Textures = new List<PlannedTexture>();
            public string SpritesBundle;

            public static BundlePlan Load(string path)
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length == 0 || lines[0] != "jiangyu-bundle-plan 3")
                    throw new InvalidDataException($"Unrecognised bundle plan at '{path}'");

                var plan = new BundlePlan();
                for (var i = 1; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i]))
                        continue;
                    var parts = lines[i].Split('\t');
                    switch (parts[0])
                    {
                        case "audio":
                            plan.AudioBundles[parts[1]] = parts[2];
                            break;
                        case "sprites":
                            plan.SpritesBundle = parts[1];
                            break;
                        case "texture":
                            plan.Textures.Add(new PlannedTexture
                            {
                                Name = parts[1],
                                Bundle = parts[2],
                                Hash = parts[3],
                                StandingPortrait = parts[4] == "standing-portrait",
                                SourcePath = parts[5],
                            });
                            break;
                        default:
                            throw new InvalidDataException($"Unrecognised bundle plan entry '{parts[0]}' at '{path}'");
                    }
                }
                return plan;
            }
        }

        // DXT5 (DXT1 for a texture without alpha) holds 8 bits per pixel against 32 for
        // an uncompressed one, and is the format the game uses for its own portraits, so
        // a compressed addition matches the vanilla art beside it. Block formats need both
        // dimensions divisible by four, so a texture that is not is first scaled up to the
        // next size that is, by at most three pixels each way. A texture is addressed by
        // normalised coordinates, so the scale moves nothing that samples it.
        // Texture2D.Compress is the encoder because EditorUtility.CompressTexture declines,
        // without a word, any texture carrying a mip chain, and additions keep theirs for
        // 3D use. A texture is regenerated whenever this policy changes, so it only ever
        // compresses once, from source pixels.
        private static void CompressToBlocks(Texture2D texture)
        {
            var width = (texture.width + 3) / 4 * 4;
            var height = (texture.height + 3) / 4 * 4;
            if (width != texture.width || height != texture.height)
            {
                var scaled = new Color[width * height];
                for (var y = 0; y < height; y++)
                {
                    var v = (y + 0.5f) / height;
                    for (var x = 0; x < width; x++)
                        scaled[y * width + x] = texture.GetPixelBilinear((x + 0.5f) / width, v);
                }
                texture.Reinitialize(width, height);
                texture.SetPixels(scaled);
                texture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            }
            texture.Compress(highQuality: true);
        }

        // The rate comes from the source file's own header. The imported clip cannot
        // supply it: a Vorbis import resamples anything above 48 kHz down to 48 kHz, so
        // reading the asset would answer its own previous import rather than the source.
        private static bool KeepsPcm(string assetPath)
            => SourceSampleRate(assetPath) > VorbisMaximumSampleRate;

        // Sample rate declared by a WAV (RIFF fmt chunk) or Ogg Vorbis (identification
        // header) file; 0 for anything else, including MP3, which then compresses.
        private static int SourceSampleRate(string assetPath)
        {
            try
            {
                using (var stream = File.OpenRead(assetPath))
                using (var reader = new BinaryReader(stream))
                {
                    var head = reader.ReadBytes(12);
                    if (head.Length == 12 && Ascii(head, 0, "RIFF") && Ascii(head, 8, "WAVE"))
                        return WavSampleRate(stream, reader);
                    if (head.Length >= 4 && Ascii(head, 0, "OggS"))
                    {
                        stream.Position = 0;
                        return OggSampleRate(reader.ReadBytes(64 * 1024));
                    }
                }
            }
            catch (IOException)
            {
            }

            return 0;
        }

        // Walk the RIFF chunk list from just after the WAVE tag until "fmt ": <id 4>
        // <size 4> <body>, with the rate at body byte 4 and odd-sized bodies padded by
        // one. The walk seeks chunk to chunk, so a large LIST or JUNK chunk ahead of the
        // format chunk costs nothing and cannot hide it.
        private static int WavSampleRate(Stream stream, BinaryReader reader)
        {
            while (stream.Position + 8 <= stream.Length)
            {
                var id = reader.ReadBytes(4);
                var size = reader.ReadInt32();
                if (size < 0)
                    return 0;
                if (Ascii(id, 0, "fmt "))
                {
                    if (size < 8 || stream.Position + 8 > stream.Length)
                        return 0;
                    stream.Seek(4, SeekOrigin.Current);
                    return reader.ReadInt32();
                }
                stream.Seek(size + (size & 1), SeekOrigin.Current);
            }
            return 0;
        }

        // The identification header sits in the first Ogg page: 0x01 "vorbis" <version 4>
        // <channels 1> <rate 4>.
        private static int OggSampleRate(byte[] head)
        {
            for (var i = 0; i + 16 <= head.Length; i++)
            {
                if (head[i] == 0x01 && Ascii(head, i + 1, "vorbis"))
                    return BitConverter.ToInt32(head, i + 12);
            }
            return 0;
        }

        private static bool Ascii(byte[] bytes, int offset, string literal)
        {
            if (offset + literal.Length > bytes.Length) return false;
            for (var i = 0; i < literal.Length; i++)
                if (bytes[offset + i] != literal[i]) return false;
            return true;
        }

        // The staged copy of a sprite is rewritten once with its last column and row
        // repeated out to the next multiple of four, and the importer's user data records
        // the sprite's own size and the padded file's hash. A staged file that no longer
        // has that hash is a new source, and is looked at afresh. Returns the sprite's
        // rectangle in a padded file, or null for a file that is the sprite as it is.
        private const string PaddedMarker = "jiangyu-padded:";

        // A sprite is imported at the size it was authored at. The importer's default
        // limit scales a larger one down, to dimensions that need not divide by four,
        // and such a sprite is then left uncompressed without a word.
        private const int SpriteMaximumSize = 8192;

        private static Rect? PadToBlocks(string file, TextureImporter importer)
        {
            var bytes = File.ReadAllBytes(file);
            var marker = importer.userData ?? string.Empty;
            if (marker.StartsWith(PaddedMarker, StringComparison.Ordinal))
            {
                var parts = marker.Substring(PaddedMarker.Length).Split(',');
                if (parts.Length == 3
                    && int.TryParse(parts[0], out var ownWidth)
                    && int.TryParse(parts[1], out var ownHeight)
                    && parts[2] == ContentHash(bytes))
                    return new Rect(0f, 0f, ownWidth, ownHeight);
                importer.userData = string.Empty;
            }

            if (!TryPngSize(bytes, out var width, out var height) || (width % 4 == 0 && height % 4 == 0))
                return null;

            var source = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: false);
            Texture2D padded = null;
            try
            {
                if (!ImageConversion.LoadImage(source, bytes, markNonReadable: false)
                    || source.width != width || source.height != height)
                    return null;
                var paddedWidth = (width + 3) / 4 * 4;
                var paddedHeight = (height + 3) / 4 * 4;
                var from = source.GetPixels32();
                var to = new Color32[paddedWidth * paddedHeight];
                // Row zero is the bottom of the picture, so the padding is its right and top.
                for (var y = 0; y < paddedHeight; y++)
                {
                    var fromRow = Math.Min(y, height - 1) * width;
                    for (var x = 0; x < paddedWidth; x++)
                        to[y * paddedWidth + x] = from[fromRow + Math.Min(x, width - 1)];
                }
                padded = new Texture2D(paddedWidth, paddedHeight, TextureFormat.RGBA32, mipChain: false, linear: false);
                padded.SetPixels32(to);
                var written = padded.EncodeToPNG();
                File.WriteAllBytes(file, written);
                importer.userData = $"{PaddedMarker}{width},{height},{ContentHash(written)}";
                return new Rect(0f, 0f, width, height);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                if (padded != null)
                    UnityEngine.Object.DestroyImmediate(padded);
            }
        }

        private static string ContentHash(byte[] bytes)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        // Width and height from a PNG's header: the IHDR chunk follows the eight byte signature.
        private static bool TryPngSize(byte[] bytes, out int width, out int height)
        {
            width = height = 0;
            if (bytes.Length < 24 || bytes[0] != 0x89 || !Ascii(bytes, 1, "PNG") || !Ascii(bytes, 12, "IHDR"))
                return false;
            width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            return width > 0 && height > 0;
        }

#pragma warning disable CS0618 // The sprite sheet property is the one way to set a rectangle without the sprite editor package.
        private static bool HasSpriteRect(TextureImporter importer, Rect rect)
        {
            var sheet = importer.spritesheet;
            return sheet != null && sheet.Length == 1 && sheet[0].rect == rect;
        }

        private static void SetSpriteRect(TextureImporter importer, string name, Rect rect)
        {
            importer.spritesheet = new[]
            {
                new SpriteMetaData { name = name, rect = rect, alignment = (int)SpriteAlignment.Center, pivot = new Vector2(0.5f, 0.5f) },
            };
        }
#pragma warning restore CS0618

        private static bool IsBlockAligned(TextureImporter importer)
        {
            importer.GetSourceTextureWidthAndHeight(out var width, out var height);
            return width % 4 == 0 && height % 4 == 0;
        }

        private static Texture2D CreateTexture(PlannedTexture planned)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear: false);
            texture.name = planned.Name;
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(planned.SourcePath), markNonReadable: false))
                throw new InvalidDataException($"Failed to decode texture '{planned.SourcePath}'");

            texture.wrapMode = TextureWrapMode.Repeat;
            // Blend between mip levels as standing artwork scales, favouring a little
            // more detail than the default bilinear selection without dropping mipmaps.
            texture.filterMode = planned.StandingPortrait ? FilterMode.Trilinear : FilterMode.Bilinear;
            texture.mipMapBias = planned.StandingPortrait ? -0.5f : 0f;
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return texture;
        }

        private static string? GetArg(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name)
                    return args[i + 1];
            }

            return null;
        }
    }
}
