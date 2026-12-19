# Save Called Without a Campaign (per-save mod state sidecars)

Date: 2026-12-11

## Goal

Establish when `SaveSystem.Save` returns without writing a file, so the mod state postfix on
`Save` writes sidecars only for a save that landed.

## Symptom

The newest save loses its mod state at every boot to the title. Quitting to the title mid-game
overwrites the sidecars of `latest.save` and the newest save with the state left in memory. Older
saves are unaffected.

With the `debug` flag, MENACE v0.8.0 logged `mod state: save -> ...latest.save` and
`mod state: save -> ...auto_20261210_025644.save` just before `OpenScreen 'TitleUIScreen(Clone)'`,
both at boot and on a quit to the title. The two `.save` files kept their 02:56:44 write time
across both calls, while their `.jiangyu.WOMENACE.json` sidecars changed. v0.7.14 logs show no save
call before the title.

## Method

Cpp2IL metadata and a disassembly of `GameAssembly.dll` from MENACE v0.8.1:

| Method | RVA |
| --- | --- |
| `Menace.UI.Menu.TitleUIScreen::OnOpened(IOpenScreenParams)` | `0x52E3A0` |
| `Menace.Strategy.SaveSystem::Save(SaveStateType, String, String)` | `0x619DA0` |
| `Menace.Strategy.SaveSystem::GetSaveFileName(SaveStateType, String, DateTime)` | `0x618E90` |
| `Menace.Strategy.SaveSystem::GetLatestSaveFilePath()` | `0x618E30` |

## Findings

### Callers

| Caller | Arguments |
| --- | --- |
| `TitleUIScreen.OnOpened`, when there is no `TacticalState` | `(Ironman, null, "")` |
| `MissionSelectUIScreen.OnUpdate` (`0x590030`), on its third frame when `AutoSaveIfNeeded` returns false | `(Ironman, null, "")` |
| `SceneStateSettings.OnApplicationQuit` (`0x62CA30`), when `SaveSystem.NeedsIronmanSaving()` and a `TacticalManager` is running that has not finished, after finishing it | `(Ironman, null, "")` |
| `MissionPrepUIScreen.StartMission`, `Operation.AutoSaveIfNeeded`, `StrategyState.EndOperation`, `TacticalManager.Finish` | `(Auto, null, "")` |
| `StrategyUIScreen.OnUpdate`, the quicksave | `(Quick, null, "")` |
| A new manual save in the save window | `(Manual, null, name)` |
| An overwrite in the save window | `(slot's type, slot's path, slot's name)` |

The title call runs at every boot to the title and every quit to it, and the mission select call
at every visit to mission select that makes no autosave. `MissionSelectUIScreen.OnUpdate` and
`SceneStateSettings.OnApplicationQuit` reach `Save` by tail jumps. No other direct call or jump
to `Save` is in the binary, which leaves only a call through a delegate or reflection unchecked.

### Calls that write nothing

`Save` returns before it touches a file in these cases:

- An Ironman call returns at once, with no log line, when no campaign is loaded, when the loaded
  campaign is not Ironman, or when a `TacticalState` exists that has logged errors since its
  mission started. The title call therefore writes only for a loaded Ironman campaign.
- Any other call with no campaign loaded logs `Failed to save, because StrategyState is null.`
- An Ironman campaign refuses manual saves and quicksaves.

### Calls that write

In an Ironman campaign `Save` turns an autosave into an Ironman save, so the autosave callers
write `ironman_` slots there. A save that writes runs in this order:

1. Write `Saves/temporary.save`.
2. Copy it over `latest.save`.
3. For an autosave outside an Ironman campaign, delete old autosaves through
   `SaveSystem.Delete`, the method the loader's Delete postfix patches.
4. Remove the target slot with `File.Delete`, copy the temporary file onto it, and delete the
   temporary file. The slot's own removal never reaches the Delete postfix.

One handler covers every step from just after the temporary path is built to the end, logs
`Failed to write save state of type '{0}' to path '{1}'`, shows the game's can-not-write warning
and returns normally. A failure while the temporary file is written returns before the alias copy
and leaves the partial `temporary.save` behind. A failure after step 2 returns with the alias
already replaced.

The alias and the slot are byte identical after a save. The 2026-08-04 note read a move into the
slot in its build, and v0.8.1 copies. `GetSaveFileName` names the slot:

| Save type | File name |
| --- | --- |
| Manual | the folded name, or `manual_<time>` when the fold leaves nothing |
| Quicksave | `quicksave` |
| Autosave | `auto_<time>` |
| Ironman | `ironman_<folded name>`, or `ironman_<name hash>` when the fold leaves nothing |

An Ironman save always takes the campaign's own Ironman save name, whatever name the caller
passes. Every Ironman call either passes an empty name or an explicit path, so the postfix reaches
`SaveNameFold` only for named manual saves that wrote. A named manual save in an Ironman campaign
is refused before anything is written, and the guard described below stops it before
`SaveNameFold`.

## Consequence for the loader

The postfix on `Save` reads the write time and length of `latest.save` in a prefix and again in
the postfix, and writes no sidecar when they match. Every call that writes nothing returns before
the alias copy, whichever caller made it, and a write of the temporary file that throws returns
before either copy, so the partial temporary file it leaves does not count as a save. A missing
alias has a stamp of its own, so the first save into an empty folder counts. An alias that
cannot be read on either side leaves the sidecars alone and logs a warning. `FileInfo.Exists`
reports a failed read as a missing file, so the stamp reads the write time and length directly,
which throw on a failed read. The runtime still reports a drive that is not ready as a missing
file, which cannot arise for the save folder under `AppData`.

A save rewrites the alias from a freshly written file, so its write time moves on every save at
the resolution of NTFS, ext4 and btrfs. Only a filesystem that stores whole seconds or coarser,
such as FAT32, could hide a second save of the same length within that span.

## Open follow-ups

- A save that fails after the alias copy counts as a save. With an explicit path the sidecars go
  to a slot whose `.save` was not replaced, and without one the content recovery can pick the
  `temporary.save` left behind.
