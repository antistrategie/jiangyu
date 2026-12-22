# Changelog

Changes relevant to modders building with Jiangyu, and to players running Jiangyu mods where they can see the difference. Entries are scoped Loader, Compiler, Studio, CLI, MCP or SDK.

## 1.5.0

- (Loader) Faster boot: template edits load behind the game's loading bar, which now moves with them, instead of before the splash screen
- (Loader) With 12 GB of RAM or more, the longer the intro film plays, the less is left to load after it
- (Loader) Fixed an error on spawning a vehicle with no weapon slots while another mod patches the game's twin-fire check
- (SDK) `OnTemplatesApplied` usually runs after the splash screen, so change the splash from `OnSceneLoaded`
- (Compiler, Loader) Removed asset replacements: a project with files under `assets/replacements/` no longer compiles, and the loader ignores the ones in older mods

## 1.4.16

- (Loader) Fixed one-time cloned events playing twice and cloned barks playing twice as often
- (Loader) Fixed mod handler templates not loading under MelonLoader 0.7.4

## 1.4.15

- (Loader) Fixed cloned conversations being lost on save load: a cloned event's message no longer locks the operations screen, and cloned conversations keep their play counts

## 1.4.14

- (Loader) Fixed the newest save's mod state being lost or overwritten whenever the main menu or mission select opened

## 1.4.13

- (SDK) Fixes for the MENACE v0.8.0 game update

## 1.4.12

- (SDK) `BakeVehicle` puts the model and its Animator under a `rotator` child, so slope-hugging vehicles tilt to the ground
- (Loader) Fixed a cloned event or bark softlocking the game on the full-screen conversation stage at the end of an operation

## 1.4.11

- (Loader) Fixed an intermittent crash on reaching the main menu
- (Compiler) Additions can sit directly under `assets/<category>/`, with `assets/additions/<category>/` still read
- (Compiler) Deprecated `assets/replacements/`: a project with files there compiles with a warning
- (Studio) Removed the `Replace` row from the Asset Browser
- (CLI) `assets search` no longer suggests replacement paths
- (SDK) `Locale.Replace` replaces one of the game's own interface strings by its localisation key

## 1.4.10

- (Compiler) Fixed a mod with only code or only prefabs reporting nothing to compile instead of building it
- (Compiler) A compile with nothing left to build now removes the previous output instead of leaving it for deploy and package to ship
- (Compiler) Fixed UXML and icon bundles under `unity/Assets/UI` not building when the mod has no prefabs
- (Loader) Fixed `OnTemplatesApplied` never running when no installed mod changes templates
- (SDK) Fixed mod UI disappearing from a screen returned to through Escape or the game menu
- (SDK) Fixed mod UI never injecting into the tactical screen
- (SDK) `StackAfter` now places the target once the reference has been laid out and follows it when it moves, so it works from a `bind` callback
- (Studio) Fixed the UI Inspector showing an empty tree on the tactical screen

## 1.4.9

- (SDK) Fixes for the MENACE v0.7.16 game update
- (Loader) Fixed mod UI disappearing from a screen returned to through Escape, the pause menu or back, since the MENACE v0.7.15 update

## 1.4.8

- (SDK) Fixed `ItemTile` hover taking its glow from whichever screen opened first, which showed green on some screens
- (SDK) Fixed a chosen `ItemTile` covering its item icon
- (Compiler) Fixed setting the fields of a Unity value such as `Vector2Int` or `Color` inside a block failing with "no type prefix matched a known type"
- (Studio) Fixed the visual editor showing no fields for a Unity value such as `Vector2Int` or `Color`

## 1.4.7

- (Loader) Fixes for the MENACE v0.7.15 game update
- (Loader) Refuses a mod patch on a game method whose code the game shares with other methods, and logs which ones, so a game update cannot silently redirect it
- (SDK) `TextButton` and `IconButton` match the game's reworked buttons, and `TextButton.WithStyle` applies the game's button styles

## 1.4.6

- (SDK) Fixed UXML injections by name silently injecting nothing on some players' .NET runtimes
- (Loader) A mod now loads after the mods it depends on, whatever their folder names
- (Loader) A mod is now blocked when a dependency is itself blocked or when required dependencies form a cycle
- (Loader) Added `optionalDepends` to the manifest: listed mods load first when they load and match with their absence being non-blocking
- (Compiler) A `type=`, `ref=` or `bind=` short name shared with another game class now resolves to the candidate that fits, so the mod still loads
- (Compiler) An ambiguous template type now raises an error that names its candidates
- (Loader) A short type name the game holds twice resolves by the field it is written to, so mods compiled before this change load too
- (Studio) The subtype picker shows the full name of a subtype whose short name another subtype of the same family shares
- (Compiler) Release builds of mod code ship without symbols, so no build path is embedded for antivirus URL scanners to flag

## 1.4.5

- (Compiler) Added `bind=` so descriptions can take numbers directly from item and skill settings, with number and percentage formatting
- (Loader) Keeps linked description numbers up to date with changes made by mods, while allowing the game to supply its own values
- (Studio) Added searchable template and effect pickers for description values, compact format controls, and a choice between fixed text and linked values
- (Studio) Fixed description placeholders being missing from the Add field menu
- (Studio) Fixed the visual editor reporting missing fields on custom skill and perk effects even though those fields were defined in the mod's code
- (Studio) Fixed Edit slot showing a skill's settings instead of letting you choose a replacement skill. Other lists now also use the correct controls for editing their entries
- (Studio) Fixed asset pickers in lists failing to show assets of the correct type
- (Studio) Reduced pauses when opening searchable template dropdowns. Closing and reopening a dropdown now keeps its pending lookup instead of starting it again
- (MCP) Added `jiangyu_templates_suggestions` to look up template names without downloading their full details, reducing the amount of data sent to agents

## 1.4.4

- (Loader) Reduced start-up loading by leaving unused ancestor template families unloaded while registering clones, preserving their availability when gameplay first requests them
- (Loader) Speeds up conversation cloning by indexing source names and alternate identities once per pass
- (Loader) Uses compiler-provided texture replacement lists to skip unnecessary scans, retaining compatibility with older compiled mods
- (Compiler) Automatically gives standing portrait additions sharper sampling when scaled, based on their KDL references
- (Compiler) Reduces standing portrait RAM use by omitting CPU-readable pixel copies, preserving resolution, compression and mipmaps. Pixel access such as `GetPixels` requires a separate readable copy
- (Loader) Automatically loads standing portrait additions when first requested by the game or mod code, reducing initial graphics memory use
- (Loader) Added detailed start-up timings behind the `debug` dev flag and peak resident memory in startup reports
- (MCP) Added texture, mesh and audio memory details to scene inspection

## 1.4.3

- (Loader) A patch, clone or `ref` that depends on a template another mod registers later waits for it and then applies whole
- (Compiler) Stamps every `ref` value with the destination field's declared template type
- (Loader) Fixed mod UI disappearing when returning to cached screens and splash-screen cleanup errors caused by UI discovery and inspection
- (Studio) Fixed Open Project failing on Windows after a project had already been opened
- (Studio) Keeps the browser profile across launches so recent projects and session restoration persist on Windows
- (Studio) Keeps template-editor dropdowns inside the window, opening upwards when needed
- (Studio) Shows Odin-routed enum fields by member name instead of number
- (Compiler) Compiles a number on an enum field to the member name, and rejects a decimal or boolean on one
- (Compiler) Documented conditions, value providers and filters, and the `type=` shape that fills a handler's interface-typed field
- (CLI) Made `jiangyu templates index` refresh the IL2CPP metadata supplement when it is stale
- (Studio) Reports the templates an index build skipped

## 1.4.2

- (Loader) Stopped the clone pass loading every template asset in the game at the title screen
- (Loader) Loads a mod's bundled sprites, textures, audio clips and prefabs on first use instead of all at start-up
- (Compiler) Compiled addition textures to DXT5 and addition sprites to BC7 wherever their dimensions divide by four
- (Compiler) Compiled audio clips to Vorbis held compressed in memory, in place of PCM decoded at load. Clips above 48 kHz keep PCM
- (Studio) Added the visual editor's subtype picker to every polymorphic list

## 1.4.1

- (SDK) Added `Locale.Format(key, fallback, args)` for a translatable string carrying placeholders, falling back to the mod's own English when a translation breaks one
- (Loader) Fixed a clone showing English for text it inherited from its source, so a cloned skill now translates wherever the vanilla skill it came from does
- (Loader) Fixed text inside an appended list element never reaching the POT, which left appended barks and tooltip entries untranslatable
- (Loader) Fixed text written through an indexed `set` being keyed as if the field were not a collection, and made a negative `index=` a compile error. Retranslate any entry whose key gains an `[N]`
- (Loader) Fixed a mod's cloned conversations going silent partway through a session, leaving the game's own dialogue working until a restart
- (Loader) Fixed replaced textures reverting after a scene change, not applying when their mipmap chain differed from the game's, and flashing the original before a UI replacement landed
- (Loader) Fixed a mod losing its bundled UI and icons when its folder was renamed. A mod's folder can now be named anything and sit anywhere under `Mods/`
- (Loader) Stopped a blocked mod loading its code, which used to run against the bundles and templates the mod was denied
- (Loader) Set the loader to load before other MelonLoader mods
- (Loader) Cut the play log to one line per mod plus one summary per subsystem. Per-item detail (each hook, system, patch, template type, mesh or texture) now needs the `debug` dev flag

## 1.4.0

- (SDK) Added prefix patches that skip the original and set its return value (`info.Skip` + `info.Result`, typed and boxed returns, `null` for nullable returns)
- (SDK) Updated `Tooltip.OnHover` to wait the player's tooltip delay before showing, matching vanilla tooltips
- (SDK) Added weapon bakes that build an Animator from a controller spec, for weapons with moving parts
- (Loader) Fixed index patches on a clone of another mod clone applying against the wrong handler list and warning about missing members at boot
- (Studio) Added a dark theme setting
- (Studio) Added the Open Project picker opening in the folder that holds the most recent project
- (Studio) Fixed the Open Project picker discarding the chosen folder when the dialog stayed open past two minutes
- (Studio) Fixed the UI capture view failing to render captures with omitted fields
- (Studio) Fixed an edit made in the template visual editor overwriting work typed in the source view after switching modes, and reaching the wrong file when the switch was to another tab
- (Studio) Fixed a visual-editor edit dropping the comments at the end of a template file
