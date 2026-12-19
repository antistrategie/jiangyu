# Cloned Conversations in Saves

Date: 2026-12-13

Status: **unverified in game.** The findings come from disassembly, Il2CppInterop metadata, one
log and two saves. Promote the section on the game's list into
`docs/research/verified/conversation-cloning.md` once the in-game check below passes.

## Goal

Establish why a save loses a cloned `Event` conversation when it is loaded, and which parts of a
save depend on resolving a conversation by path.

## Symptom

Seen on MENACE v0.8.1+23859 with the Jiangyu 1.4.14 dev loader and WOMENACE.

1. A cloned event plays after an operation (WOMENACE's `event_wmgfl_team_fabric`) and its message
   stays in the messages panel.
2. The player saves, then loads that save.
3. The operations screen shows its placeholder text ("PLANET NAME", "NEUTRAL", a message from
   "FRANKIE SALLUSTIO") and no operation can be selected. Saving and loading again does not help.

`Latest.log`, each time the operations screen opened after such a load:

```
System.NullReferenceException: Object reference not set to an instance of an object.
  at Menace.UI.Strategy.EventMessageElement.Init (ConversationInstance _event)
  at Menace.UI.Strategy.EventMessagesPanel.OnEventsGenerated (ConversationTriggerType _triggerType)
  at Menace.UI.Strategy.SystemMapUIScreen.OnOpened (IOpenScreenParams _openScreenParams)
```

The two saves, read as raw bytes:

| Save | Made | `Story/event_wmgfl_team_fabric` |
| --- | --- | --- |
| `bugtest_15.save` | after the event, before any reload | 3 times: the effect's source, the play count, the pending event |
| `bugtest15_2.save` | after loading `bugtest_15` | absent |

The first save is correct. The load loses the conversation, and the next save drops it for good.

## Method

Cpp2IL metadata and a disassembly of `GameAssembly.dll` from MENACE v0.8.1, plus the
`[CallerCount]` attributes on the Il2CppInterop wrappers:

| Method | RVA | Callers |
| --- | --- | --- |
| `ConversationTemplate::GetAll()` | `0x5AF440` | 5 |
| `ConversationTemplate::LoadAllUncached()` | | 1 |
| `ConversationTemplate::GetByPath(String, ConversationTemplate[])` | `0x5AF570` | 3 |
| `ConversationTemplate::TryGetByPath(String, out ConversationTemplate, ConversationTemplate[])` | `0x5B0DD0` | 1 |
| `BaseConversationManager::.ctor(ConversationType)` | `0x5A1E30` | |
| `BaseConversationManager::GetAvailableConversationTemplates(ConversationTriggerType)` | `0x5A0EC0` | |
| `BaseConversationManager::IncrementConversationRepetition(ConversationTemplate)` | `0x5A1050` | |
| `BaseConversationManager::RemoveRepeatedConversations(ConversationTemplate, Int32)` | `0x5A1320` | |
| `BaseConversationManager::ProcessSaveState(SaveState)` | `0x5A1130` | |
| `EventManager::ProcessSaveState(SaveState)` | `0x5DFC20` | |

## Findings

### The game's list of conversations

`GetAll()` returns the static `s_AllConversationTemplates` (`ConversationTemplate[]`) and fills it
when it is null from `Resources.LoadAll("Data/Conversations")`, which returns assets only. A
runtime clone is never in it, and setting the field to null only loads the same assets again.
`LoadAllUncached` has one caller. Each manager's constructor builds its indexes from `GetAll()`.

A save stores a conversation as its `Path`. Loading resolves the path through `GetByPath` or
`TryGetByPath`, which search the array passed in or `GetAll()` when none is. These read a
conversation by path:

| Read by | When the path is not found |
| --- | --- |
| `ConversationInstance.ProcessSaveState` | the pending event has no template and throws in `EventMessageElement.Init`, which stops `SystemMapUIScreen.OnOpened` part way |
| `BaseConversationManager.ProcessSaveState` | the play count is dropped, so a one-time event can play again |
| `ConversationEffects.ProcessSaveState` | the effect stays, without its source conversation |
| `BaseUnitLeader.ProcessSaveState` | |
| `EventManager.m_ScheduledMenaceDetectedEvents` (`List<ConversationTemplate>`) | |

### Play counts after a load

`RemoveRepeatedConversations(conv, reps)` returns when `conv.Repetitions` is 0 or `reps` is below
it. Otherwise it calls `GetAvailableConversationTemplates(trigger)` for each entry of
`conv.Triggers` and removes `conv` from the returned list. `ProcessSaveState` and
`IncrementConversationRepetition` both call it.

`ConversationManagerRegistry` registers a manager from a prefix on
`GetAvailableConversationTemplates`, and replays every known clone into it once, at
registration. The removal goes through that method, so the replay always runs before the first
removal and cannot put a removed clone back. The one later replay into a registered manager is
the re-typing of a manager first seen without a `ConversationType`, which does not apply to the
four mapped manager classes.

## Fix

- `ConversationManagerRegistry.AddClonesToGameList` appends every registered clone to
  `s_AllConversationTemplates`, compared by native pointer. It runs after each clone pass that
  registers a conversation, and before a save is read (the save-load prefixes of
  `TemplateCloneEarlyInjectionPatch`). A manager constructed afterwards holds its clones from its
  constructor, which also files them into its trigger buckets. The constructor reaches those
  buckets through `GetAvailableConversationTemplates`, so the registry's replay runs part way
  through that loop, and it leaves out every clone `m_ConversationTemplates` already holds. An
  append there would come before the constructor's own unchecked `List.Add` and leave a second
  copy, which `RemoveRepeatedConversations` does not remove, so a one-time event would play twice
  and every cloned bark would be drawn twice as often.
- `SavedEventGuardPatch`, a postfix on `EventManager.ProcessSaveState`, drops the events whose
  template is null from `m_SystemMapEvents`, `m_MissionSelectEvents` and
  `m_CatastrophicAuthorityEvents`, and null entries from `m_ScheduledMenaceDetectedEvents`, when a
  save is loaded. It covers a save whose mod is gone and a save already written without the path.

A clone now sorts with the vanilla conversations in a manager built after it, by the
constructor's priority comparison, instead of after them.

## In-game check

With `debug` in `UserData/jiangyu-flags` and no mod-side workaround deployed:

1. Start the game. Expect `Conversation list: N clone(s) added to the game's list.` and no
   `Conversation list` warning.
2. Load a save made after a cloned event and before any reload (`bugtest_15`). Expect the message
   to be there and to open, operations to be selectable, and no `EventMessageElement.Init`
   exception.
3. Save, load that save and repeat the check.
4. Finish an operation. Expect the event not to play a second time.
5. Load a save already written without the path (`bugtest15_2`). Expect
   `Saved event guard: dropped 1 event(s)...`, no blank message, and operations to be selectable.
6. Play a mission with cloned barks. Expect each to play at about vanilla frequency, and
   `0 bucket append(s), N already filed by the manager, masterArrayAdded=0` on the injection
   lines for `EventManager` and `TacticalBarksManager`.
7. Save after a one-time cloned event has played, load that save and finish another operation.
   Expect the event not to play again.
