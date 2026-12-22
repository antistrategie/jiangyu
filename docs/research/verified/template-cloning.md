# Template Cloning

Status: **verified** (Jiangyu in-game cache readback and save loading,
including deferred ancestor registration on 2026-09-10).

## Contract

Jiangyu's template cloning primitive deep-copies an existing live
`DataTemplate`-derived `ScriptableObject` and registers the copy under a new
`m_ID`, so it resolves through the same surfaces vanilla templates do:
`Get<T>` / `TryGet<T>` for direct lookup, and `GetAll<T>` for any `T` from
the most-derived type up to `DataTemplate`. Modders drive it via a top-level
`templateClones` block in `jiangyu.json`:

```json
"templateClones": [
  { "templateType": "UnitLeaderTemplate",
    "sourceId": "squad_leader.darby",
    "cloneId": "squad_leader.darby_jiangyu_clone" }
]
```

Clones run before `templatePatches` apply so subsequent patches can target
the newly registered `cloneId`. Compile-time validation in
`TemplatePatchEmitter.EmitClones` rejects missing `templateType`, empty
`sourceId`/`cloneId`, `sourceId == cloneId`, and batch-internal duplicate
cloneIds.

A `clone` block in KDL may carry inline `set`/`append`/`insert`/`remove`/
`clear` ops as children. The parser splits each such block into a
`CompiledTemplateClone` directive plus a synthetic `CompiledTemplatePatch`
targeting the new `cloneId`, so the inline ops apply against the freshly
registered clone after the clone phase finishes. Authoring shape:

```kdl
clone "WeaponTemplate" from="weapon.foo" id="weapon.foo_buffed" {
    set "Damage" 50.0
    set "Range" 100
}
```

Clone-backed saves are supported by re-registering configured clones on every
session before MENACE's save-slot discovery and save-load paths touch template
IDs. The save does not persist the clone object itself; it persists the
`cloneId`, and Jiangyu restores that ID-to-template registration from the
manifest on the next launch.

## Runtime steps

Implemented in `src/Jiangyu.Loader/Templates/Clones/TemplateCloneApplier.cs`:

1. `TemplateRuntimeAccess.GetAllTemplates(templateType)` — forces
   `DataTemplateLoader.GetAll<T>()` to materialise the per-type cache. An
   empty result means the cache isn't ready yet and the scheduled apply
   coroutine retries later.
2. Read the source template directly from
   `DataTemplateLoader.GetSingleton().m_TemplateMaps[type][sourceId]`. Jiangyu
   uses the already-materialised per-type lookup map instead of a second
   reflective `TryGet<T>` call.
3. `UnityEngine.Object.Instantiate(source.Cast<UnityEngine.Object>())` —
   deep-copies all serialised fields. `m_ID` is `[NonSerialized]` and is not
   propagated by `Instantiate`, so it is written separately.
4. Set `clone.name = cloneId` and `clone.hideFlags =
   HideFlags.DontUnloadUnusedAsset` so scene-change GC does not sweep the
   clone.
5. Walk the IL2CPP class hierarchy via `il2cpp_class_get_parent` to find
   `m_ID` (declared on the `DataTemplate` base), read its offset via
   `il2cpp_field_get_offset`, and `Marshal.WriteIntPtr` the new
   `ManagedStringToIl2Cpp` pointer at that offset.
6. Insert into `DataTemplateLoader.GetSingleton().m_TemplateMaps[type][cloneId]`
   via direct typed property access on the Il2CppInterop-generated wrapper.
7. Allocate a length+1 native IL2CPP array via `il2cpp_array_new(elementClass,
   newLength)`, copy existing element pointers across, append the clone,
   wrap it in the original wrapper's runtime type via the generated
   `(IntPtr)` ctor, and replace the entry in `m_TemplateArrays[type]`. The
   element class comes from the original native array
   (`il2cpp_class_get_element_class(il2cpp_object_get_class(oldArrayPtr))`),
   not from the wrapper's generic `T`. This is the load-bearing detail: a
   prior attempt that allocated via `new Il2CppReferenceArray<DataTemplate>(managedArray)`
   used the base type's class and the game's own `GetAll<T>` consumer hung
   on the result. Using the original's element class keeps the replacement
   byte-identical to what the dict slot expects.
8. Walk `resolvedType.BaseType` through every ancestor, including
   `DataTemplate`. Insert into each existing ancestor map and extend its
   array with the same native element class. Remember the clone for every
   ancestor, including those already loaded. A postfix on
   `Resources.LoadAll(string, Type)` appends remembered clones to that
   ancestor's resource result before MENACE builds its map and typed array.
   The match requires both the ancestor type and its exact `GetBaseFolder`
   path. A query for a narrower subfolder does not receive unrelated clones.
   An ID already returned by the game or another mod retains precedence.

   Ancestor visibility must hold on the first `GetAll<Ancestor>()` call.
   `OwnedItems.Init` snapshots `GetAll<BaseItemTemplate>()` into
   `m_ItemInstances`, which `OwnedItems.ProcessSaveState` indexes strictly.
   Backfilling the ancestor cache on a later frame cannot repair that
   private snapshot. Inserting at the resource boundary preserves the
   first result without loading an ancestor folder merely to register a
   clone. The registry also serves subsequent cache rebuilds.

   `EffectListTemplate`, the parent of `ShipUpgradeTemplate`, resolves to
   `Data/`. Loading that family can pull in unrelated template assets and
   their dependencies. If the resource hook cannot install, the loader
   warns and materialises non-root ancestor caches before insertion.

Non-DataTemplate sources such as `ConversationTemplate` load from their
Resources folder before the by-name lookup. `NonDataTemplateIdentityRegistry`
defines that folder.

### Ancestor resource boundary

Native inspection of the installed MENACE `GameAssembly.dll` confirms:

- The shared `DataTemplateLoader.LoadTemplates<T>` body at RVA `0x9F1110`
  calls `GetBaseFolder(Type)` at `0x9F12DD`, then `Resources.LoadAll<T>`
  at `0x9F1354`, before constructing `m_TemplateMaps` and `m_TemplateArrays`.
- `Resources.LoadAll<T>` at `0xB230B0` calls the non-generic
  `Resources.LoadAll(string, Type)` at `0xB23103`. The non-generic method
  is at `0x2842320` and returns an `Object[]`. MENACE's typed cache arrays
  are constructed from that result, so the postfix returns an `Object[]`
  rather than changing the array element type expected by an existing cache.
- `DataTemplate.GetID` at `0x504930` initialises an empty `m_ID` from the
  Unity object name. It can identify loaded resources before their cache
  initialisation without invoking another template-family load.

### Deferred registration verification

WOMENACE live checks on 2026-09-10, with all 961 clones registered and all
9,661 patch operations matching:

- The title-screen cache dump contains no `DataTemplate` or
  `EffectListTemplate` slot. The concrete `ShipUpgradeTemplate` slot
  contains all nine Fairy upgrades.
- `BaseItemTemplate` contains all 290 configured item clones, each at the
  same native pointer as its concrete-type entry.
- The first `BaseItemTemplate` resource load occurs while resolving
  `GlobalDifficultyTemplate.InitialAdditionalUnlockedItems`. Its references
  to `vehicle.voymastina_mech` and `vehicle.voymastina_mech_erwin` apply
  successfully before another clone-registration prefix runs. All three
  difficulty templates contain the expected references on readback.
- An existing campaign loads through `OwnedItems.ProcessSaveState` without
  missing-template or missing-key errors. The inspected inventory includes
  cloned Doll weapons, calibration components and affinity gifts.
- Blackmarket stock resolves, all three Fairy slots are present, and the
  Fairy Lodge and Rescue Fairy installation-cost queries resolve.

In one before/after pair on the same PC with the same mods and assets,
early registration falls from 12.070 s to 5.351 s. Time from Jiangyu
initialisation to the title scene falls from 23.950 s to 18.027 s.
The 5.760 s eager `EffectListTemplate` cache load disappears. Resident
process memory after startup remains similar at 3.7 GB versus 3.6 GB.
These are local startup measurements, not a prediction for another PC.

## Folder lookups

Implemented in `src/Jiangyu.Loader/Templates/TemplateFolderLookup.cs`.

`Resources.LoadAll(folder, type)` goes through every asset that each asset in the folder refers
to, at any depth, for one asset after another and again on every call, whether or not anything
still has to load. The time follows the length of those lists, at 0.2 to 0.3 s for each million
entries. With everything in memory already:

| Folder | Assets | Entries | Time |
| --- | --- | --- | --- |
| `Data/Armies/` | 46 | 3,785,000 | 0.99 s |
| `Data/Skills/` | 845 | 3,493,000 | 0.67 s |
| `Data/Configs/` | 33 | 1,373,000 | 0.41 s |
| `Data/Items/` | 342 | 1,179,000 | 0.24 s |
| `Data/Entities/` | 344 | 1,028,000 | 0.23 s |

A `Resources.Load` of one path costs the same per asset. While a template pass runs, and for the
rest of the game's own loading step after a held one, the loader answers these calls itself when
the type asked for is one of the game's own:

- `Menace_Data/globalgamemanagers` holds Unity's index of packaged paths (`PackagedAssetPaths`).
  Reading it takes 3 to 9 ms.
- An asset in memory is matched to its path by name (`PackagedAssetLookup`). Listing what is in
  memory takes about 17 ms and happens again only when a path has no match.
- A path loads by itself when nothing in memory has its name, or when two paths or two assets in
  memory share it. 337 names in `Data/` are at more than one path, most of them barks.
- Objects made at run time have a negative instance id and are left out. So are skill event
  handlers, which are stored as parts of their skill, and objects whose class is not the game's
  own: a Unity default resource is named `default`, like one of the speakers.
- A name that a mounted bundle lists is loaded by path too, because a mod's bundle can hold a copy
  of one of the game's assets. A bundle does not list an asset that is only in it because another
  one refers to it. In the folders it covers, the background load brings in the game's own as
  well, and a name that two assets have is loaded by path. In the others, or without a background
  load, such a copy can still be taken for the game's when nothing has loaded the original.

What the matching relies on was checked offline against the files of game version 0.8.2, for the
8,409 packaged assets with a class of the game's own: each has the last part of its path as its
name, no path holds two of them besides a skill's event handlers, and no other such asset has the
name of a path. Assets of Unity's own types do not hold to this, since 182 paths under `UI/` have
both a document and its style sheet. A game update can change any of these. The `lookups` dev flag
has Unity answer each call too and logs an error where the two differ. All 39 calls up to the
title menu match, order included. If the index cannot be read, Unity answers every call and the
log says so.

## Holding the pass for the loading bar

Implemented in `src/Jiangyu.Loader/Templates/TemplatePassHold.cs`.

The game reads its gameplay templates in the `GameStartConfig.InitializeGame` coroutine, after
the splash and behind a loading bar. A pass run from `SceneStateSettings.Awake` makes the game
load the same data ahead of the splash instead, so the whole pass waits for the coroutine's
first resumption. From there it runs one type's clones or patches after another, with a frame
drawn about every 100 ms, and the game's own step starts once it is done.

- A pass that has started stays held between two of its steps, because the game reaches most
  templates through another family's references and clones and patches refer across families.
  Whoever asks for a modded family then runs the rest at once.
- A `Resources.LoadAll` for a family any mod clones or patches releases the pass first, whoever
  asks. That load's own result also carries the clones, because the game replaces the family's
  table with it. A `Resources.Load` of a modded type by path releases the pass too.
- A family that is already in the game's tables is read without either call, so code that looks
  templates up every frame ahead of `OnTemplatesApplied` can find a clone before its patches.
- The splash reads `UIConfig`, `GameConfig` and every player setting's default, and keeps the
  defaults for the session. When any mod edits one of those types nothing is held.
- The loading overlay picks its quote from `LoadingQuoteConfig` before the loading bar is drawn, so
  the patches of that type go in on their own as it is read. The config holds text alone and refers
  to no other template. Translations of it follow with the pass, so that one screen shows a mod's
  quote as the mod wrote it.
- A template the splash reaches only through a reference from an unmodded asset passes neither
  hook. Player settings are the one such case known to keep what it read.
- A lookup of a modded family before `SceneStateSettings.Awake`, such as in a mod's `OnInit`,
  cancels the hold, so the pass runs at that `Awake`. A pass run sooner leaves clones pending
  and builds some skills' event handlers twice, and `OnTemplatesApplied` would reach systems
  that have not had their `OnInit`.
- `Resources.UnloadUnusedAssets` follows the game's own step. Unity otherwise drops what the pass
  loaded and nothing kept as the title scene opens, which is already open by then.
- `OnTemplatesApplied` fires after the splash. A mod that changes the splash from it is too late.

### The loading bar

The overlay fills its bar to `m_Progress / (m_MaxProgress - 1)`, and `InitializeGame` adds 1 for
each of its own steps, up to 9 on the way to the title. The loader raises the maximum by the
share of what comes ahead of the game's own steps and adds to the progress after each frame
(`LoadingBarSpan`). The share and the weight of each step come from what is still to load, by the
time each folder takes (`GameDataLoadOrder`), and from how many types, clones and patch operations
the mods have (`TemplatePassProgress`). With all of the data in memory by then, a small mod takes
little of the bar and WOMENACE takes most of it. With a background load the bar stays within 20
points of the time that has passed, up to the game's own last 0.3 s. Without one it stands still
for up to 1.4 s, because the pass then loads whole folders in single steps.

### Loading during the intro film

`GameDataPreload` loads in the background while the film plays: every path in the folders of the
types the mods edit, in those of the game's accessories, armour, weapons, units and skills, and in
the one of `StrategyConfig`. What the film was too short for loads behind the loading bar,
ahead of the pass.

- It starts once the film is on screen, and stops once it is not. A blocking load waits for every
  background load ahead of it, so an earlier start holds the film back, and skipping the film
  waits for what has started, 32 paths at most.
- Unity loads an asset and everything it refers to as one piece. One squad leader, army, dossier or
  config reaches nearly all of the game's data. `StrategyConfig` on its own is a piece of about
  5 s, and a blocking load that comes along meanwhile stops the film for all of it. With the
  equipment, units and skills first, no piece takes longer than 0.5 s (`GameDataLoadOrder`).
- Starting a load goes through everything the asset refers to on the main thread, which takes up to
  20 ms for an army. So a frame of the film starts no more once it has spent 4 ms on that. The
  6,497 paths that load for WOMENACE are in memory 11 s into the film, which stays at 60 frames a
  second. Its first second has a frame of about 100 ms with or without a background load.
- Behind the loading bar Unity gets 50 ms of each frame for what the loads have read instead of
  the game's 4 ms (`Application.backgroundLoadingPriority`). All of it then takes 6 s.
- The pass itself does not run during the film. Its longest steps take 0.2 to 0.6 s each, and the
  film would stand still for them.
- It leaves the process 0.2 to 0.3 GB larger, so a PC with under 12 GB of RAM goes without.
- Unity drops unused assets as a scene opens, and a reference held in a .NET static does not
  count as a use. What has loaded is marked `HideFlags.DontUnloadUnusedAsset` before the title
  scene opens. Without the mark the title scene unloads 116,845 objects instead of 127, and the
  game reads 5.4 GB a second time.
- The marks come off as the game's loading step begins. They cannot come off as the scene loads:
  Unity unloads after `OnSceneLoaded`, and dropped 13,513 assets in a boot that tried it. A pass
  that runs sooner takes them off while it runs, so a mark that a mod sets in `OnTemplatesApplied`
  stays. One that a mod sets between the scene opening and the loading step does not.
- What nothing refers to once the game's own step is done is unloaded then, as the title menu
  opens. Any sooner would drop what a small mod's pass does not touch and the game reads next.

### Timings

WOMENACE on the reference PC, alternating with a loader that holds the same pass but runs it in one
go, with Unity's own folder loads and `StrategyConfig` as the only background load. The 2 s row is
the median of three boots each and the others are one boot each.

| Film skipped after | Loading bar | Launch to title | Bar, in one go | Title, in one go |
| --- | --- | --- | --- | --- |
| 2 s | 6.3 s | 24.1 s | 6.6 s | 25.8 s |
| 7 s | 3.7 s | 25.2 s | 6.9 s | 28.5 s |
| 14 s | 2.3 s | 32.6 s | 6.8 s | 36.1 s |

A PC under 12 GB has no background load, so its film does not shorten the bar. With that switched off
and under the limits of an 8 GB laptop (5 GB for the game, two cores), the bar takes 11 s, and 13 s in
one go. A mod with three clones and six patch operations takes 0.6 s after 14 s of film and 4.6 s
after 2 s, with the background load.

A walk of every instance field of every loaded `ScriptableObject` (14,144 at the title and 14,239
in a loaded save) finds the same objects and values as a pass run in one go with Unity's own
folder loads, apart from random seeds and picks, input timing and text caches. That holds with
the film skipped or played, without the background load, and with a lookup by another mod during
the splash, during the film or behind the loading bar.

## Session re-registration

Implemented in `src/Jiangyu.Loader/Templates/Clones/TemplateCloneEarlyInjectionPatch.cs`.

Jiangyu installs Harmony prefixes on the earliest validated startup/load
surfaces in the current MENACE build:

- `SceneStateSettings.Awake`
- `GameStartConfig.InitializeGame`
- `SaveSystem.TryGetLatestSaveState`
- `SaveSystem.TryGetSaveState`
- `SaveSystem.GetSortedSaveStates`
- `SaveSystem.Load`
- `SaveSystem.ExecLoad`
- `SaveSystem.LoadSaveGameCoroutine`
- `StrategyState.CreateNewGame` when present

Each prefix clears the per-type "already applied" set and re-runs
`TemplateCloneApplier.ApplyByType(log)`. The important verified boundary is
`SceneStateSettings.Awake`: on the 2026-04-20 cold-restart smoke run it fired
before save-slot discovery and before the later save-load path, so the clone
IDs referenced by the save were already present in `m_TemplateMaps`.

## Verification

Confirmed by Jiangyu against the live game, 2026-04-20:

1. EntityPatchSmoke mod with
   `templateClones: [{ templateType: "UnitLeaderTemplate", sourceId: "squad_leader.darby", cloneId: "squad_leader.darby_jiangyu_clone" }]`
   and a companion patch targeting
   `squad_leader.darby_jiangyu_clone.InitialAttributes.Vitality = 77`.
2. Loader log:
   `Template clone registered: UnitLeaderTemplate:squad_leader.darby -> squad_leader.darby_jiangyu_clone (mod 'EntityPatchSmoke').`
3. Loader log:
   `Template patch 'UnitLeaderTemplate:squad_leader.darby_jiangyu_clone.InitialAttributes[4]' (mod 'EntityPatchSmoke'): set to 77, readback matches.`
4. Apply summary reported `Applied 2 UnitLeaderTemplate patch op(s). [skipped: missingTemplate=0 …]` — the clone was resolvable by `TryGet<UnitLeaderTemplate>("squad_leader.darby_jiangyu_clone")`.
5. Scene transitioned cleanly from Splash → Title → gameplay without crash
   or hang.

Save/reload persistence was then confirmed with a separate smoke case:

1. ClonePersistenceSmoke cloned `EntityTemplate:player_squad.darby` to
   `player_squad.darby_jiangyu_save_clone` and patched
   `UnitLeaderTemplate:squad_leader.darby.InfantryUnitTemplate` to reference
   that clone.
2. A new campaign was started, saved as `clean_smoke`, the game was fully
   closed, then the save was loaded from a fresh launch.
3. `clean_smoke.save` contained the clone-backed IDs, so the reload path was
   forced to resolve them after restart.
4. `MelonLoader/Latest.log` showed:
   `Template clone registered: EntityTemplate:player_squad.darby -> player_squad.darby_jiangyu_save_clone`
   and
   `Template clone early injection via SceneStateSettings.Awake: applied 2 clone registration(s).`
5. `Player.log` contained no
   `Failed to get DataTemplate ... player_squad.darby_jiangyu_save_clone`
   or
   `Failed to get DataTemplate ... squad_leader.darby_jiangyu_clone`
   lines on the final validated run.

That proves Jiangyu's shipped clone contract is not "new game only": clone IDs
referenced by a save survive a cold restart because the loader restores the
`m_TemplateMaps` entries before MENACE consumes them.

Ancestor visibility was confirmed end-to-end against the live game,
2026-04-30:

1. WOMENACE LRM5 directive
   (`templateType: ModularVehicleWeaponTemplate`,
   `sourceId: mod_weapon.medium.rocket_launcher`,
   `cloneId: mod_weapon.medium.lrm5`) reaches the BlackMarket pool, which
   enumerates `GetAll<BaseItemTemplate>()` filtered by
   `BlackMarketMaxQuantity > 0`.
2. Inspect dump (`UserData/jiangyu-inspect/*-templates-*.json`) showed 259
   distinct vanilla native pointers registered under more than one
   `m_TemplateMaps` slot in a typical Strategy scene. The source for the
   smoke (`mod_weapon.medium.rocket_launcher`, native pointer
   `0x74D2BC40`) appears under both `BaseItemTemplate` and
   `WeaponTemplate`. The walk reproduces this multi-key registration for
   clones.
3. Loader log on the validated run reports the
   `Template clone registered: ModularVehicleWeaponTemplate:... -> mod_weapon.medium.lrm5`
   line and zero `failed to mirror into m_TemplateArrays[<ancestor>]`
   warnings. Idempotent re-registration ticks report
   `applied 0 clone registration(s)`, confirming the walk does not
   double-insert.

`OwnedItems` save-reload was confirmed end-to-end against the live game,
2026-05-04:

1. WOMENACE clones four `ModularVehicleWeaponTemplate` variants (lrm5,
   lrm10, lrm15, lrm20) from `mod_weapon.medium.rocket_launcher`. A campaign
   acquired all three smaller variants and saved.
2. Cold restart: the save loaded cleanly through `OwnedItems.ProcessSaveState`
   without `KeyNotFoundException`. `OwnedItems.Init` snapshots
   `GetAll<BaseItemTemplate>()` into `m_ItemInstances`. Clones must be
   present in that first snapshot before the strict-indexer access in
   `ProcessSaveState`. A clone-free first result causes
   `KeyNotFoundException: 'mod_weapon.heavy.rocket_launcher_lrm15
   (Menace.Strategy.ModularVehicleWeaponTemplate)' was not present in the
   dictionary` from `OwnedItems.ProcessSaveState`.
3. Dangling-reference behaviour was characterised in the same session by
   deleting `lrm5` and renaming `lrm10` between save and reload. MENACE's
   own resolver (`SaveState.ProcessDataTemplate<T>`) sets the ref to null
   when `DataTemplateLoader.TryGet<T>` returns false; `OwnedItems` then
   skips null-template entries silently, the in-memory inventory loads
   without the dropped items, and the original save bytes remain
   untouched. Restoring the clones and reloading the same save brought
   the items back. Saving in the broken state, however, re-serialises
   the in-memory state and the dropped m_IDs do not roundtrip; this is
   acceptable behaviour and lives outside Jiangyu's responsibility.

## Reference cross-check

Same-game prior art: `p0ss/MenaceAssetPacker`'s
`src/Menace.ModpackLoader/TemplateCloning.cs` uses the same
Instantiate + IL2CPP `m_ID` offset write + `m_TemplateMaps` insertion path.
Jiangyu diverges by:

- accessing `m_TemplateMaps` through the typed Il2CppInterop wrapper property
  (`singleton.m_TemplateMaps`) rather than via hardcoded 0x18 struct-offset
  pointer arithmetic — a game-side rename becomes a compile error instead of
  a runtime silent-fail;
- requiring `templateType` explicitly on each directive (no silent
  `EntityTemplate` default);
- routing the patch applier through `DataTemplateLoader.TryGet<T>` so clones
  and vanilla templates resolve through the same API.

## Owned-reference deep-copy

`Object.Instantiate` deep-copies the asset's serialised data but *shallow-
copies* PPtr lists: the clone's reference arrays start out pointing at the
source's referenced assets. For most cross-template references this is
correct (icons, damage types, shared sub-templates, registry entries
identified by `m_ID`). For one specific shape it is not: collections whose
element type is an abstract-polymorphic non-`DataTemplate` ScriptableObject
(currently `SkillEventHandlerTemplate` on `SkillTemplate.EventHandlers` and
`PerkTemplate.EventHandlers`) are conceptually *owned* by their parent —
each parent has its own handler instances configuring its own behaviour.
Sharing those PPtrs across a clone means clone-side patches mutate the
source's handlers.

Immediately after the `Instantiate` step and before
`m_TemplateMaps`/`m_TemplateArrays` registration, the applier walks the
concrete-typed clone's collection-typed properties and fields. For each
collection whose element type matches the owned shape:

1. `Object.Instantiate(element)` → fresh asset.
2. `hideFlags = HideFlags.DontUnloadUnusedAsset` so scene-change GC doesn't
   sweep the freshly-created handler.
3. `TryCast<element-type>` to get the indexer-compatible wrapper, then
   write back into the same list slot via the `Item` indexer.

The owned shape is detected structurally: element type descends from
`UnityEngine.ScriptableObject`, does *not* descend from `DataTemplate`
(those are intentional registry sharing), and has at least one strict
subtype in the same assembly (concrete wrappers like `SkillGroup` and
`DefectGroup` carry no subtypes and stay shared). The decision is cached
per element type. The applier reflects against the concrete wrapper type
(via `TryCast<concreteType>`) because the `clone` variable arrives as a
`DataTemplate` wrapper and base-typed reflection misses subtype-declared
collections like `PerkTemplate.EventHandlers`.

Verified in-game 2026-05-01: cloning Darby's
`perk.unique_darby_high_value_targets` produces a clone whose
`EventHandlers[0]` PPtr is a fresh `AddSkill(Clone)` asset at a different
native pointer from the source's handler. Loader log on the validated
run reads:

```
Template clone 'perk.unique_darby_high_value_targets_clone_leak_smoke':
    deep-copied 1 owned-PPtr element(s) across 1 list field(s) so
    clone-side patches don't leak into the source.
```

## Non-`DataTemplate` ScriptableObject clones

A subset of MENACE's authored data lives on `ScriptableObject`s that don't
descend from `DataTemplate` (`PerkTreeTemplate` is the worked case;
`SpeakerTemplate` ancestors land in the same bucket on builds where they
don't inherit `DataTemplate`). These are still cloneable, with the same
authoring shape and modder-facing contract — `clone "PerkTreeTemplate"
from="..." id="..."`, addressable by `ref="..."` from subsequent patches —
but a smaller runtime registration step:

1. `Object.Instantiate(source)` against the loaded source ScriptableObject.
2. `cloneObj.name = cloneId`.
3. `hideFlags = DontUnloadUnusedAsset` + `DontDestroyOnLoad` so scene
   changes don't sweep the clone.

No `m_TemplateMaps` insertion, no `m_ID` rewrite, no ancestor mirroring:
non-`DataTemplate` SOs aren't registered with `DataTemplateLoader`. Runtime
resolution for them goes through
`TemplateRuntimeAccess.TryGetTemplateById`'s by-name branch
(`Resources.FindObjectsOfTypeAll<T>` + `Object.name` match), which finds
the clone the moment `Instantiate` returns.

The applier routes between the two tracks structurally:
`typeof(DataTemplate).IsAssignableFrom(resolvedType)` selects the
`DataTemplateLoader` path; everything else flows through
`TryApplyScriptableObjectType`. Studio's RPC layer mirrors the same
distinction: any concrete non-`DataTemplate` ScriptableObject with no
polymorphic ref-subtypes surfaces as a `TemplateReference` destination
(modder picks an existing instance or a clone id from the ref combobox),
so both tracks share the authoring UX.

## Scope limits

- **Non-serialised fields beyond `m_ID` stay at their pre-clone values.**
  `Instantiate` does not copy `[NonSerialized]` fields; only `m_ID` is
  rewritten. A specific non-serialised field that needs resetting on clone
  carries a `JIANGYU-CONTRACT:` marker at its IL2CPP offset-write site and
  documents the reason; there's no generic "reset all non-serialised"
  primitive because most such fields hold legitimate derived state that
  the source's value is correct for.
- **No cascade cloning of named DataTemplate references.** Cloning a
  template whose referenced sub-templates should also be cloned is
  authored explicitly: one `clone` directive per template that needs an
  independent identity. The owned-reference deep-copy above is structural
  (it triggers on the polymorphic-abstract non-DataTemplate shape, not on
  every reference) so cross-template references — icons, damage types,
  shared sub-templates, registry-identified DataTemplates — keep their
  intentional sharing. Genuine cascade cloning of DataTemplate refs is
  modder-driven, one directive per identity.

## Jiangyu Implementation

- Schema: `CompiledTemplateClone` in
  `src/Jiangyu.Shared/Templates/CompiledTemplatePatchManifest.cs`.
- Compile-time validation:
  `src/Jiangyu.Core/Compile/TemplatePatchEmitter.cs:EmitClones`.
- Runtime catalogue:
  `src/Jiangyu.Loader/Templates/TemplateCloneCatalog.cs`.
- Runtime applier:
  `src/Jiangyu.Loader/Templates/TemplateCloneApplier.cs`.
- Ancestor mirror walk:
  `src/Jiangyu.Loader/Templates/TemplateCloneApplier.cs:MirrorCloneToAncestors`.
- Session re-registration hooks:
  `src/Jiangyu.Loader/Templates/TemplateCloneEarlyInjectionPatch.cs`.
- Direct-lookup helper:
  `src/Jiangyu.Loader/Templates/TemplateRuntimeAccess.cs:TryGetTemplateById`.
- Apply ordering: clones run before patches in
  `src/Jiangyu.Loader/Runtime/ModContentCoordinator.cs`.
- Owned-reference deep-copy:
  `src/Jiangyu.Loader/Templates/TemplateCloneApplier.cs:DeepCopyOwnedReferences`
  and `IsOwnedElementType`.
- Non-`DataTemplate` ScriptableObject clone path:
  `src/Jiangyu.Loader/Templates/TemplateCloneApplier.cs:TryApplyScriptableObjectType`.
