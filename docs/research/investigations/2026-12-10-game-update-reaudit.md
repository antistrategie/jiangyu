# Structural Spot-Check: EntityTemplate, EntityProperties, SkillTemplate, UnitLeaderTemplate and WeaponTemplate (2026-12-10 game update re-audit)

Date: 2026-12-10

## Goal

Re-verify the five types flagged by `templates baseline audit` after the MENACE v0.8.0
update, so the committed structural baseline can be regenerated, replace the baseline
sample the update removed, and record the verb, hook and event handler surface the same
update moved.

## Why These Types

Run against the committed baseline with the updated sources file, the audit flagged five
CHANGED types and no ADDED or REMOVED types:

- `EntityTemplate`: `+ ContentVisibility`, `+ PriorityLootableEnemy`, `+ ReqCampaignVersion`
- `Menace.Tactical.EntityProperties`: `- DamageSustainedSquadLeaderMult`
- `SkillTemplate`: `+ ContentVisibility`, `+ IsBlockedBy`, `+ PickOneSoundRandomly`,
  `+ ReqCampaignVersion`, and ten sound fields changed from
  `` System.Collections.Generic.List`1<ID> `` to `ID[]`
- `UnitLeaderTemplate`: `+ ContentVisibility`, `+ HiringSelectBarkSounds`,
  `+ ReqCampaignVersion`, `- BigBackground`, `- HiringSelectBarkSound`
- `WeaponTemplate`: `+ BlackMarketCondition`, `+ ContentVisibility`, `+ LootCondition`,
  `+ ReqCampaignVersion`, `+ RewardAndEventCondition`

With the committed sources file unchanged, the audit stops before diffing:

```
Error: baseline regeneration failed: Failed to resolve baseline samples:
  Support type sample 'player_vehicle.generic_heavy_attack_walker' not found in template index (for type 'Menace.Tactical.PrefabAttachment').
```

The updated sources file replaces that sample with `enemy.construct_soldier_tier1` and
`enemy.construct_guncrawler_tier1`. `Menace.Tactical.PrefabAttachment` is then not flagged.
Its field set is unchanged and only its sample names differ.

The baseline diff also moves `UnitLeaderTemplate.SlotFactionBackground` from before
`SlotBadge` to after it, into the position `BigBackground` held. The audit report does not
list field order.

The committed structural, verb and hook baselines record v0.7.15 (2026-10-02, structural
`gameAssemblyHash` `877622dd`). The handler reference was regenerated for v0.7.16 on
2026-10-15 and again on 2026-11-15, but those three baselines were not. The drift below
therefore covers every game build from v0.7.15 to v0.8.0, not v0.8.0 alone. Results splits
it where the evidence allows.

## Samples

The curated baseline samples from `validation/template-structure-baseline.sources.json`:

- `EntityTemplate`: `player_squad.darby`, `enemy.pirate_scavengers`
- `Menace.Tactical.EntityProperties` (support type, read through `EntityTemplate.Properties`):
  `player_squad.darby`, `enemy.pirate_scavengers`, `building_military_1x1_bunker`,
  `player_vehicle.modular_ifv`
- `SkillTemplate`: `active.change_plates`, `passive.ammo_armor_piercing`
- `UnitLeaderTemplate`: `pilot.achilleas`, `squad_leader.darby`
- `WeaponTemplate`: `construct.weapon.skirmisher_anti_tank_rifle`,
  `weapon.generic_assault_rifle_tier1_ARC_762`
- `Menace.Tactical.PrefabAttachment` (support type, read through
  `EntityTemplate.AttachedPrefabs`): `player_vehicle.modular_ifv`,
  `enemy.construct_soldier_tier1`, `enemy.construct_guncrawler_tier1`

## Method

- Game version `v0.8.0+23819` from `MelonLoader/Latest.log`. Unity stays at 6000.0.82f1,
  which matches `ExpectedUnityVersion` in `BuildBundles.cs`.
- The template index was already rebuilt for this build: 9769 instances across 284 template
  types (manifest `indexedAt` 2026-12-09T14:11Z, `gameAssemblyHash` `72c2312f`, the hash the
  regenerated baseline records). v0.7.15 had 9446 across 270.
- `templates baseline audit` against the working-tree baseline, then with `--committed` set
  to the HEAD baseline, then with `--sources` also set to the HEAD sources file.
- `templates inspect --type <T> --name <sample> --output json` per sample, reading each field
  out of `m_Structure`, and out of `m_Structure/Properties` for `EntityProperties`. Handler
  instances through `templates inspect --collection resources.assets --path-id <id>`.
- `templates query` for declaring types and enum members.
- Whole-index value counts from the index cache's `template-values.json`, with each hit
  resolved to its template through `template-index.json`.
- A copy of the index cache as it stood before the re-index: built 2026-11-04 from a game
  assembly modified the same day (`gameAssemblyHash` `494c9e21`, 9630 instances across 279
  types). Its game version is not recorded, and no MelonLoader log from that build remains.
  The same reads against it date each change.
- `git diff` for the surface baselines, the handler reference, the verb manifests and the
  call sites changed in this pass.

## Results

### Field counts

| Type | v0.7.15 baseline | v0.8.0 baseline | Samples |
|---|---|---|---|
| `EntityTemplate` | 111 | 114 | 114 on all six entity inspections |
| `EntityProperties` | 104 | 103 | 103 on all six |
| `SkillTemplate` | 125 | 129 | 129 on both |
| `UnitLeaderTemplate` | 43 | 44 | 44 on both |
| `WeaponTemplate` | 50 | 55 | 55 on both |
| `PrefabAttachment` | 3 | 3 | 3 on all five elements |

### When each change arrived

| Change | In the 2026-11-04 cache |
|---|---|
| `ContentVisibility` on the four template types | present |
| `EntityProperties.DamageSustainedSquadLeaderMult` removed | already absent, 103 fields on all four samples |
| `SkillTemplate.IsBlockedBy` and `PickOneSoundRandomly` | present |
| `SkillTemplate` sound fields as `ID[]` | already `ID[]`, all ten on both samples |
| `ReqCampaignVersion` | absent |
| `EntityTemplate.PriorityLootableEnemy` | absent |
| `UnitLeaderTemplate.HiringSelectBarkSounds`, `BigBackground` removed | singular `HiringSelectBarkSound` and `BigBackground` present |
| `WeaponTemplate` condition fields | absent |
| `player_vehicle.generic_heavy_attack_walker` removed | present, `ContentVisibility` `FutureContent`, one `AttachedPrefabs` element |

The first four rows arrived after v0.7.15 and no later than the 2026-11-04 build. The
`DamageSustainedSquadLeaderMult` removal came after v0.7.16, whose handler reference
(`85cceba`) still lists it as an `EntityPropertyType` member. The rest arrived after the
2026-11-04 build, up to `v0.8.0+23819`. This pass cannot tell whether a build between
2026-11-04 and v0.8.0 carried part of the second group.

### Shared DataTemplate fields

`ContentVisibility` and `ReqCampaignVersion` are declared on `Menace.Tools.DataTemplate`
(`templates query DataTemplate`), which is why all four template types gain both.
`ContentVisibility` sits after `m_GameDesignComment` and `ReqCampaignVersion` after
`m_LocaState`. On every sample:

```
"name": "ContentVisibility",
"kind": "enum",
"fieldTypeName": "Menace.Tools.ContentVisibilityType",
"value": "Regular"

"name": "ReqCampaignVersion",
"kind": "int",
"fieldTypeName": "Int32",
"value": 0
```

`ContentVisibilityType` has three members: `Dev`, `FutureContent`, `Regular`. Across the
index, 2886 templates carry the field: 2699 `Regular`, 128 `FutureContent`, 59 `Dev`. In the
baseline types:

- `EntityTemplate`: 10 `FutureContent`, 1 `Dev` (`enemy.pirate_bullet_sponge`)
- `UnitLeaderTemplate`: `squad_leader.kubra` and `pilot.fleetwood`, both `FutureContent`
- `SkillTemplate`: `passive.radar_patrol` and `passive.intel_on_enemies`, both
  `FutureContent`
- `WeaponTemplate`: 4 `FutureContent`

The other 168 are mostly `ShipUpgradeTemplate` (33 `Dev`, 69 `FutureContent`),
`GenericMissionTemplate` (8 `Dev`, 15 `FutureContent`) and `EnemyAssetTemplate` (17 `Dev`).

7174 templates carry `ReqCampaignVersion`. 4288 of them are `ConversationTemplate`, which
declares a field of its own name outside `DataTemplate`, and the other 2886 match the
`ContentVisibility` count. 70 hold 1 and the rest 0. The 70 include construct content (the
`mission.construct*` and `army.construct_second_wave_*` lists, `enemy.construct_carrier`,
`_scarecrow`, `_stalker`, `_gunslinger`, `_soldier_tier2` and `_guncrawler_tier2`), crafted
items and their blueprints, late-game pirate and rogue army lists,
`operation.constructs_war_against_menace` and the fleet arrival conversations.

### EntityTemplate

`PriorityLootableEnemy` is present on both samples:

```
"name": "PriorityLootableEnemy",
"kind": "bool",
"fieldTypeName": "Boolean",
"value": false
```

It is true on 6 of the 314 entity templates: `enemy.construct_gunslinger`,
`enemy.construct_scarecrow`, `enemy.construct_carrier`, `enemy.alien_big_harpy_queen`,
`enemy.alien_01_big_blaster_queen` and `enemy.alien_01_big_warrior_queen`.

`MinSkinQuality` (`enum UnityEngine.SkinQuality`, `Bone1` on both samples) is not part of
this drift. It has been in the committed baseline since 2026-04-16.

### EntityProperties

`DamageSustainedSquadLeaderMult` is absent from all four samples. Its recorded shape in the
previous baseline is `float Single`, between `ArmorDamageSustainedMult` and
`ProvidedCoverBonus`. Those two are now adjacent, with `DamageSustainedMult` 1,
`ArmorDamageSustainedMult` 1 and `ProvidedCoverBonus` 0 on all four samples.

### SkillTemplate

| Field | Shape | Samples | Index |
|---|---|---|---|
| `IsBlockedBy` | `enum Menace.Tactical.EntityFlags` | `None` on both | 842 `None`, 2 `ImmuneToStun`, 1 `ImmuneDesignatedTarget` |
| `PickOneSoundRandomly` | `bool Boolean` | false on both | true on 2 |

The 845 holders are 700 `SkillTemplate` and 145 `PerkTemplate`. `IsBlockedBy` is
`ImmuneToStun` on `effect.stunned` and `effect.disabled`, and `ImmuneDesignatedTarget` on
`effect.designated_target`. `PickOneSoundRandomly` is true on `active.kubra_stim_up` and
`perk.quick_flick_fleetwood`.

The ten sound fields `SoundsOnBeforeUse`, `SoundsOnUse`, `SoundsOnAttackPerElement`,
`SoundsOnAttack`, `SoundsOnHit`, `SoundsOnElementDestroyed`, `SoundsOnBeforeUseFar`,
`SoundsOnUseFar`, `SoundsOnAttackPerElementFar` and `SoundsOnAttackFar` are now
`kind: array`, `fieldTypeName: ID[]`, `elementTypeName: ID`, `storage: inline`.
`templates query` resolves the element to `Il2CppStem.ID`. The element shape is unchanged.
The one populated array on the samples, `active.change_plates.SoundsOnUse`, holds one
element:

```
"fieldTypeName": "ID",
"fields": [
  { "name": "bankId", "kind": "int", "fieldTypeName": "Int32", "value": 631059796 },
  { "name": "itemId", "kind": "int", "fieldTypeName": "Int32", "value": 1699660189 }
]
```

The two flags between the arrays, `IsSoundOnAttackPerElementPlayingAfterAnimationDelay` and
`IsSoundOnAttackPerElementFarPlayingAfterAnimationDelay`, are unchanged. No
`` List`1<ID> `` field remains in the regenerated baseline.

### UnitLeaderTemplate

`HiringSelectBarkSound` (`object ID`) is absent. `HiringSelectBarkSounds` is `array ID[]`,
element `ID`, stored inline. Both samples hold two elements, and element 0 is the single
value the 2026-11-04 cache held:

| Sample | 2026-11-04 `HiringSelectBarkSound` | v0.8.0 `[0]` | v0.8.0 `[1]` |
|---|---|---|---|
| `pilot.achilleas` | -122257430 / 1462325280 | -122257430 / 1462325280 | -122257430 / 685396369 |
| `squad_leader.darby` | -1445448218 / 1532511679 | -1445448218 / 1532511679 | -1445448218 / 170276703 |

Values are `bankId / itemId`. Each sample's `HiredBarkSound` uses the same bank. Of the 22
leaders, 15 hold two hiring barks and 7 hold one.

`BigBackground` is absent from both samples. In the 2026-11-04 cache it referenced the large
faction textures (`background_marines_972x906` 9 times, `background_other_972x906` 9,
`background_pirates_972x906` 2, `background_mercenary_1180x1040` 2), while
`SlotFactionBackground` referenced the 162x162 set. `SlotFactionBackground` still references
the 162x162 set (`background_marines_162x162` on both samples), so the field kept its meaning
and only its position changed. `FactionBackground` is unchanged
(`background_marines_1180x1040` on both samples). No indexed template references a 972x906
texture.

### WeaponTemplate

`LootCondition`, `BlackMarketCondition` and `RewardAndEventCondition` are declared on
`Menace.Items.BaseItemTemplate` (`templates query BaseItemTemplate`). `LootCondition` follows
`Tags`, and the other two follow `BlackMarketMaxQuantity`. On both samples:

```
"name": "LootCondition",
"kind": "object",
"fieldTypeName": "Menace.Conversations.ConversationCondition",
"fields": [ { "name": "ExpressionStr", "kind": "string", "fieldTypeName": "String", "value": "" } ]
```

`BlackMarketCondition` and `RewardAndEventCondition` have the same shape and value. 342 item
templates across 12 item template types carry them. Populated expressions:

- `LootCondition`: `gate_destroyed` on `blueprint_voucher.tier2`
- `RewardAndEventCondition`: `gate_destroyed` on `blueprint_voucher.tier2`
- `BlackMarketCondition`: `gate_destroyed` on 16 templates (seven weapons, three armour
  templates, one accessory, the IFV chassis, three modular vehicle weapons and
  `blueprint_voucher.tier2`), and `blueprint_vouchers_unlocked` on `blueprint_voucher.tier1`

### PrefabAttachment

Three fields on every element: `IsLight` (`bool Boolean`), `AttachmentPointName`
(`string String`), `Prefab` (`reference UnityEngine.GameObject`).

| Sample | Elements |
|---|---|
| `player_vehicle.modular_ifv` | `apc_headlight_container_left` and `_right` on `bone_body` |
| `enemy.construct_soldier_tier1` | `EvilEyeContainer` on `evil_eye_socket` |
| `enemy.construct_guncrawler_tier1` | `EvilEyeContainer` on `Torso_Bone`, `EvilEyeWeaponContainer` on `muzzle2` |

`IsLight` is true on all five. Seven entity templates populate `AttachedPrefabs`:
`player_vehicle.modular_ifv` and six construct enemies. `player_vehicle.generic_heavy_attack_walker`
fails `templates inspect` with `no template named ... found` and `templates search
heavy_attack_walker` returns nothing.

## Interpretation

Classification: stable across samples for every changed field. The added fields are `bool`,
`int`, `enum` and inline objects, all already-handled kinds. `ConversationCondition` is the
single `ExpressionStr` object the inspector already reads on `ConversationTemplate.Condition`.
No parser work is needed.

Eleven fields changed collection kind. The ten `SoundsOn*` fields moved from `List<ID>` to
`ID[]`, and the leader's single hiring bark became `HiringSelectBarkSounds`, an `ID[]` whose first element
carries the old value. The element shape is the same `bankId`, `itemId` pair in both. KDL
that patches by element, such as `set "SoundsOnAttack" index=0 { ... }` in
`site/assets/additions/audio.md`, does not name the collection kind. KDL that set
`HiringSelectBarkSound` must now set `HiringSelectBarkSounds` by index.

`BigBackground` and `DamageSustainedSquadLeaderMult` are removals with no replacement on the
same axis. Leaders keep `FactionBackground` and `SlotFactionBackground`.
`DamageSustainedSquadLeaderMult` was also an `EntityPropertyType` member through v0.7.16.
The enum now holds `UNUSED1` in its place (the handler reference regenerated in `ef31241`),
so a `ChangeProperty` handler that names it no longer resolves.

The names and populated values of the remaining additions point at content gating:
`FutureContent` and `Dev` visibility, `ReqCampaignVersion` 1 on construct and late-game
content, and the `gate_destroyed` and `blueprint_vouchers_unlocked` expressions beside the
new `StrategyState.IsGateDestroyed()` and `GetCampaignVersion()`. One method shows two of
them in use. For each candidate voucher, `BlackMarket.TryFillupBlueprintVouchers` skips a
template whose `ReqCampaignVersion` (offset `0x68`) is above `GetCampaignVersion()`, and
evaluates its `BlackMarketCondition` (offset `0xc8`). This pass validates none of that
behaviour at runtime.

Nothing in Jiangyu's source, tests or living docs references a removed or renamed field. The
only mention is `HiringSelectBarkSound` in the dated
`2026-05-22-cloning-a-leaders-voice.md`, which records the contract as it stood then. The
WOMENACE working tree references none of them either.

## Related API drift fixed in the same pass

- `StoryFaction.GetTrustLevel()` is removed. `GetCurrentTrustLevel()` is added beside a new
  `GetTrustLevel(int)` and `GetTrustProgressTowardsNextLevel(int, int)`, which returns
  `Tuple<int, float>`. `manifests/factions.json` rebinds `Factions.TrustLevel` to
  `GetCurrentTrustLevel`. The verb name is unchanged.
- `BlackMarket.TryFillupBlueprintVouchersAndTokens()` is replaced by
  `TryFillupBlueprintVouchers()` (bool) and `FillupTokens()` (void). `manifests/market.json`
  rebinds `Market.FillBlueprintVouchers` to the first, with the summary "Returns false while
  the campaign has not unlocked blueprint vouchers", and adds `Market.FillTokens`. The
  template data agrees with that gate: `blueprint_voucher.tier1` carries the
  `BlackMarketCondition` `blueprint_vouchers_unlocked`. The method body (RVA `0x5C1AC0`)
  returns false only when a campaign variable read through
  `StrategyState.GetConversationVarValue` is below 1, and true otherwise, whether or not it
  added a voucher. The variable's name is the method's string literal, entry 17374 of
  `global-metadata.dat`, which is `blueprint_vouchers_unlocked`.
- `MissionPrepUIScreen.StartMission` is called statically in the diagnostics `NavDriver`,
  `MissionPrepUIScreen.StartMission(costs, maxSupplies)` in place of
  `prep.StartMission(costs, maxSupplies)`.
- The float `TooltipStats.AddStat` overload takes one more parameter, `bool _isPercentage`
  with a default of false, between the last numeric argument and the nested tooltip function.
  `Tooltip.StatBar` passes `false` for it by name.
- `Actor.CalculateTilesInMovementRange()`, which returned `Task<IEnumerable<Tile>>`, is
  removed. `GetTilesInMovementRange()` returns `HashSet<Tile>` directly, beside a new
  `MarkMovementTilesAsClean()`. Jiangyu binds neither.
  `docs/research/verified/tactical-game-api-verbs.md` now names the new method and records
  it as not yet exercised in a live mission.
- `docs/research/verified/array-element-contracts.md` replaces the removed walker sample
  with two construct enemies, beside `player_vehicle.modular_ifv`, and takes its
  observations from all three.

## Surface baselines

Both surface baselines are regenerated in the working tree. Their committed versions date
from 2026-10-02, so their drift spans the same builds as the structural drift.
`HookCatalog.g.cs` is unchanged at 48 hooks. No hook manifest names a member the hook
baseline lost. Hooks bind nine owner types, and eight of them changed (all but
`OperationsManager`). Every member a hook names on them is unchanged.

Recorded drift beyond the rebinds above:

- `StrategyState` (53 to 68 members): `CreateNewGame` gains two trailing bools,
  `ProcessSaveState` gains a bool, and `SetLastMissionResult` is removed. New members include
  `GetCampaignVersion()`, `GetInitialGameVersion()`, `IsLongWar()`, `IsGateDestroyed()`,
  `IsMenacePresenceActive()`, `IsConstructIntroFinished()`, `IsBeyondBalancing()`,
  `UseHardcoreEnemies()`, `HasCheatBeenUsed()`, `GetEntityToSpawn(EntityTemplate)` and
  `GetCurrentOrPreviousOperation()`. `TemplateCloneEarlyInjectionPatch` and
  `ModStatePersistencePatch` resolve `CreateNewGame` by name with a parameterless prefix and
  postfix, so the added parameters do not reach them.
- `BaseUnitLeader`: `OnMissionFinished(int, int)` becomes `OnMissionFinished(int)`, with new
  `ResetAllPromotions()` and `RemoveAllSquaddies()`.
- `Operation`: `EndMission` gains a trailing bool, with new `GetMission(int)`,
  `CalculateFactionTrustChange(int)` and `GetAuthorityChangeOnAbort()`. Three
  compiler-generated lambdas are renumbered.
- `OwnedItems`: `OnOperationFinished()` is removed, with new `ForEachEffect`,
  `HealAllVehiclesAndClearDamageEffects()` and `RemoveInstance`.
- `PlanetManager`: `UpdateMenaceAfterOperation(Operation, OperationStatus)` is removed, with
  new `OnOperationFinished(Operation)` and `GetRandomPlanet(StoryFactionStatus)`.
- `Roster`: `AddHirableLeader` gains a bool, with new `PurgeLeader(UnitLeaderTemplate)`.
- `Squaddies`: `RemoveRandomAlive` gains a bool, `GetAliveUnused()` becomes
  `GetAliveUnusedCount()` beside `GetFirstAliveUnused()`, and
  `OnMissionEnd(Mission, List<BaseUnitLeader>)` is new.
- `Actor`: `GetMovementMode()` and `SetMovementMode(MovementMode)` are removed. They went
  in v0.7.16, when 1.4.9 moved `Units.MovementMode` and `Units.SetMovementMode` to
  `actor.MovementOverrides.MovementMode`.
- `Tile`: `GetActorOnTile()` is removed (`GetActor()` remains), with new `GetHudForTile()`
  and `add_OnHoverStartEvent` and `add_OnHoverEndEvent` taking `Action`.
- `Map`: new `GetGpuInstanceManager()` and `UpdateElevationInArea(RectInt)`.
- `TacticalManager` (161 to 167 members): a mission abort family (`ScheduleMissionAbort()`,
  `ResetAbortMission()`, `GetMissionAbortProgress()`, `add_OnMissionAbortScheduled(Action)`)
  and a skill execution event (`InvokeOnSkillExecution(Actor, Skill, Tile, float)`,
  `add_OnSkillExecution(OnSkillExecutionEvent)`). One display class is renumbered.

The handler reference was last regenerated on 2026-11-15, so its diff spans that build to
v0.8.0. It goes from 176 to 178 handlers:

- `VisualForceField` is renamed `ForceField`, with the same single `Prefab` (`GameObject`)
  field. Its three instances keep the asset name `VisualForceField` under the class
  `Menace.Tactical.Skills.Effects.ForceField`, on `racial.guncrawler_t2_forcefield` and
  `racial.scarecrow_forcefield` (`shield_large`) and `passive.personal_forcefield`
  (`shield`).
- `PreventItemWithTag` is new, with one `Tag` (`TagType`) field. Its one instance, on
  `perk.unique_kubra_anabolic_perfection`, holds `DRUG`. Its full name repeats its namespace:
  `templates query` reports
  `Il2CppMenace.Tactical.Skills.Effects.Menace.Tactical.Skills.Effects.PreventItemWithTag`
  and the inspector `Menace.Tactical.Skills.Effects.Menace.Tactical.Skills.Effects.PreventItemWithTag`.
  `templates query PreventItemWithTag` resolves it by short name.
- `Stacks` is new, with `MaxStacks` (`int`). Its one instance, on
  `passive.enemy_activity_aliens_scenting_heightened`, holds 6. `StacksValueProvider` is a
  new value provider with no settable fields.
- `LimitedPassiveUses` gains `RestoreUsesPerRound` (`bool`). It is true on the two racial
  forcefields (`MaxUses` 12) and false on `passive.personal_forcefield` (6) and
  `passive.vehicle_era_armor` (3).
- The overridable handler events gain `OnAfterSkillUsed(Skill skill)`.
- `TagType` gains `INFANTRY_ACCESSORY`, `THROWN` and `VEHICLE_ACCESSORY`.

Against the 2026-11-04 cache, the index gains the types `ChangeRangesOfSkillsConditional`
(first instance, on `effect.steady_gun`, `MaxRangeChange` 1), `ForceField`,
`JetpackTemplate` (`cam_jetpack`), `MovementTemplate` (`cam_movement`), `PreventItemWithTag`
and `Stacks`, and loses `VisualForceField`. `JetpackTemplate` and `MovementTemplate` are
action camera templates, each with a read-only `ActionCamType Type`, `FoV`, `TimeDilation`,
`DurationRange` and `Weight`. None of these is a baseline type.

## Not checked in this pass

- The generated verb files and both surface baselines come from the verb and hook generators
  run with `--update-surface`, and the reference pages from the docs generator on a fresh SDK
  build. The game ran on v0.8.0 with the loader built from these changes, which patched all
  eight strategy postfix targets and attached its tactical hooks (34 events) on each of three
  tactical loads, with no Jiangyu errors. No hooked event was exercised one by one.
- `MissionPrepUIScreen` and `TooltipStats` are in neither surface baseline. Their changes
  were checked against the interop assembly only.
- Runtime behaviour of every new field and handler, including what `FutureContent`, `Dev` and
  `ReqCampaignVersion` gate.
- KDL edits on the `ID[]` fields beyond indexed `set` (append, insert, remove), and
  `type="PreventItemWithTag"` through the KDL compiler.
- The game version of the 2026-11-04 build.
- Each hook's delegate types at runtime beyond the attach above. The hook check resolves
  event accessors by name only.

## Conclusion

The working-tree baseline matches the current game build. `templates baseline audit` against
it reports no drift. The structural baseline diff contains only the field changes above, the
five field counts (`EntityProperties` 104 to 103, `EntityTemplate` 111 to 114,
`SkillTemplate` 125 to 129, `UnitLeaderTemplate` 43 to 44, `WeaponTemplate` 50 to 55), the
`SlotFactionBackground` position, the `PrefabAttachment` sample names, the timestamp and the
game assembly hash.

## Next Step

The structural, verb and hook baselines missed v0.7.16 and the 2026-11 build, which is why
this pass spans at least three builds. Running the audit whenever the handler reference is
regenerated keeps each pass to one build.

`ContentVisibility` and `ReqCampaignVersion` are the strongest semantic follow-up. Two
current leaders, `squad_leader.kubra` and `pilot.fleetwood`, are `FutureContent`, so whether
a clone of a `FutureContent` or `ReqCampaignVersion` 1 template is hidden from a campaign is
the practical question for mods. `StrategyState.GetCampaignVersion()` and
`GetInitialGameVersion()` are the likely readers.

Candidate new hooks: `TacticalManager.OnSkillExecution` and `OnMissionAbortScheduled`.
Candidate new verbs: `Actor.GetTilesInMovementRange()`, now a direct `HashSet<Tile>`, and the
`StrategyState` campaign queries (`GetCampaignVersion`, `IsGateDestroyed`, `IsLongWar`).
