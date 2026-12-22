# Troubleshooting

::: tip Need help?
If this page doesn't cover your issue, the [Antistratégie Discord](https://discord.com/invite/XcfYGmxvde) is the fastest place to ask as it's where we (the devs) are the most active. You can also find us in the "Jiangyu Modding Platform" thread in the MENACE Modding Discord.
:::

When things go sideways, two places to check first:

- **`<MENACE>/MelonLoader/Latest.log`** has everything the loader did this session: which mods it discovered, which bundles it loaded, which template patches succeeded or failed.
- **Studio's compile dossier** logs every step of the build. If a compile fails, the cause is the last red line in the log column.

Most issues fall out of one of those two logs. The rest of this page covers the symptoms that aren't immediately obvious from the log line itself.

## The game crashes at the title screen on a low-spec machine

`Latest.log` carries two `Memory` lines: one after the loader has read every mod bundle, naming the machine's RAM, graphics memory and GPU, and one after the first scene's template passes have settled. They show how much the loaded mods hold resident before a campaign exists. Include both lines in a crash report, and compare the texture figure against the machine's graphics memory: a mod whose textures alone exceed it will not boot there whatever else is done. The [texture](/assets/additions/textures#how-textures-are-imported), [sprite](/assets/additions/sprites#authoring-at-the-right-size) and [audio](/assets/additions/audio#how-clips-are-imported) pages describe what the compile does to keep those figures down.

## My mod doesn't load

Open `MelonLoader/Latest.log` and search for your mod's name. The loader logs a line per mod that loads. If your mod has no such line, it was either blocked or never discovered, and a `Skipping mod` line carries the block reason.

Common causes:

- **`Jiangyu.Loader.dll` is missing from `Mods/`.** No Jiangyu = no Jiangyu mods. Drop the DLL into `<MENACE>/Mods/` and relaunch.
- **Your mod folder isn't under `Mods/`.** The loader recursively scans `<MENACE>/Mods/**/jiangyu.json`. Your project's `compiled/` directory has to be copied (or symlinked) into `Mods/`, typically under a folder named after the mod.
- **`jiangyu.json` is missing or unreadable.** The loader logs a parse error.
- **Manifest has no `name`.** Required field. Without it the loader can't identify the mod.
- **Two mod folders share the same `name`.** Both copies are blocked. The error names every duplicate location. Rename one.
- **A required dependency isn't installed.** `depends: ["SomeMod"]` blocks your mod when `SomeMod` isn't in `Mods/`. The literal name `Jiangyu` always satisfies because it's the loader itself.
- **A required dependency is installed but blocked.** The reason reads `requires SomeMod, which is blocked`. Fix `SomeMod` first: its own block reason is logged beside yours.
- **Your dependencies form a cycle.** Two mods that require each other are both blocked, with `dependency cycle with` naming the other. Make one side an `optionalDepends` entry, or drop it.
- **The manifest `name` is `Jiangyu`.** That name is reserved for the loader. Rename the mod.

## My mods load in the wrong order

Search the log for `Load order:`. Each line names a mod and an entry the loader could not honour: an optional dependency that is installed but blocked or outside its version constraint, an entry ignored because honouring it would form a cycle, or an entry that names the mod itself. Without such a line, the order is folder order with dependencies pulled ahead, as [Load order](/reference/manifest#load-order) describes.

## My mod loaded but my asset doesn't show up

An asset shows up only where a template or your mod code uses it, so start from the patch that references it.

- **Did the patch apply?** See [Template patch didn't apply](#template-patch-didn-t-apply).
- **Is it the right template and field?** The same picture or sound often sits in several fields, and one screen may read another one. The Template Browser shows which asset each field of a template holds.
- **Is the file under `assets/<category>/` with a supported extension?** Textures and sprites need `.png`, `.jpg` or `.jpeg`. Audio needs `.wav`, `.ogg` or `.mp3`. The compile log says how many of each it added. Models ship inside a [prefab](/assets/additions/prefabs), and the compiler warns about model files under `assets/`.
- **Did you re-run compile after the edit, and copy `compiled/` to `Mods/`?** The loader reads from `<MENACE>/Mods/`, not from your project.

## Compile fails

The compile log column always names the failing step. The most common cases:

- **`game path not found` / `Unity editor not found`.** Set them in the Welcome screen's Configuration panel, or via Settings once a project is open.
- **`Configured Unity editor version does not match MENACE`.** Your installed Editor doesn't match what MENACE was built with. The message gives both versions. Install the right Editor via Unity Hub.
- **`asset="<name>" was not found`.** No file in your project and no vanilla asset has that name. Check the spelling against the file's path under `assets/<category>/`, or search for the vanilla name in the Asset Browser.
- **`Asset name conflict`.** Two files in your project have the same name in the same category (e.g., both `foo.png` and `foo.jpg`). Rename or delete one.
- **`assets/replacements/ is not supported`.** Files there would swap a vanilla asset by name, which Jiangyu does not do. Move the file to `assets/<category>/` and [patch the template](/assets/additions/#changing-a-vanilla-asset) that shows or plays the asset. To change an asset no template references, use [mod code](/sdk/).
- **KDL parse error.** Your `templates/*.kdl` file doesn't parse. The error names the file and line.

## Model looks wrong

Several distinct symptoms. Pick the one that matches:

- **Mesh stretches or shrinks while moving** (typical on vehicle wheels): you've blended a rig that should be rigid. Rework with hard parenting in Blender so each vertex is bound 100% to a single bone.
- **Mesh deforms strangely on character joints**: opposite problem. You've rigid-skinned where the original was blended. Re-add per-vertex weight blending.
- **Mesh is way too big or way too small**: the model's units don't match the game's. Unity works in metres. Check the scene scale in Blender and the import scale in Unity.
- **Lighting on a normal map looks wrong**: the texture was imported as colour. In the Unity Editor, set its texture type to **Normal map**, and clear **sRGB** on mask and effect maps.

## Template patch didn't apply

The loader logs a `Template patch '<id>' ...` line per operation. Missing line = the patch isn't running. Visible line with an error = the field path or value doesn't match the schema.

Common causes:

- **The template id doesn't exist.** Check the Template Browser or `jiangyu templates list --type <TypeName>`.
- **A template id belongs to another loader's mod.** Your operations on a template are held as one block while that template, or any template a value in the block refers to, does not exist, and retried on every later pass, every five seconds while held, on every scene load, and when a new game starts or a save loads. A `Template patch '<Type>:<id>': waiting on ...` warning at the end of a scene's passes names what is still missing. Check that the other mod loaded and that each id matches exactly. Nothing in a held block is applied until all of it can be.
- **The field path doesn't resolve.** Use `jiangyu templates query <Type>.<path>` to navigate the type tree and confirm the path.
- **The value kind doesn't match the field type.** Writing a `String` into a `Single` field fails loudly. The error names the expected type.
- **The field is an interface-typed slot.** A field typed `ITacticalCondition`, `IValueProvider` or a filter interface takes a constructed subtype, `set "<Field>" type="<Subtype>" { ... }`, not a scalar. The [event handler reference](/reference/event-handlers) lists the subtypes and their fields.
- **Save-frozen field vs new campaign.** Some fields are read once when a save is created and frozen on disk. If your stat change isn't visible on an existing save, start a new campaign before assuming the patch failed.
