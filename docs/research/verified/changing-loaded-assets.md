# Verified — Changing Loaded Assets

How mod code changes a vanilla `Texture2D`, `Sprite` or `AudioClip` that no template references. An asset a template does reference is changed by a patch that points the template at an addition, and needs none of this.

See [Evidence](#evidence) for how each claim was observed.

## Textures

- Unity texture references are identity-based, so writing new pixels into the game's own `Texture2D` reaches every consumer: material slots, UGUI, UI Toolkit, template references and caches.
- `Graphics.CopyTexture` is a memory copy. Source and destination must match in size, format and mip count.
- `Texture2D.Compress(highQuality: true)` on a readable staging texture gives a matching source: `RGB24` for a `DXT1` destination, `RGBA32` for `DXT5`, built with the destination's mip count. `Compress` cannot produce BC7, ASTC or BC4/5/6H, where `Graphics.ConvertTexture` is the fallback. Its GPU encoder is unreliable across consumer GPUs and Proton.
- Set `HideFlags.DontUnloadUnusedAsset` on the destination. A texture whose pixels stream from a `.resS` file can otherwise be unloaded and read again, which silently restores the vanilla image.
- A screen's textures enter the object graph when the screen is built, which is later than the scene load.
- Cloning an HDRP material with `Object.Instantiate` captures its keyword state at that moment, which can mismatch in another scene and render pink. Writing into the texture the material already references leaves the material alone.

## Sprites

- A sprite draws from a region of its backing `Texture2D`, so the texture rules above apply.
- Most interface sprites share an atlas. `sactx-0-8192x16384-DXT5|BC3-ui_sprite_atlas-614d9c5f` alone backs about 2,090, and writing the whole texture changes all of them. The asset index records each sprite's `textureRect`. No MENACE sprite is stored rotated or flipped in its atlas.

## Audio

- MENACE plays everything through Unity's `AudioSource`, and every clip observed (music, interface, ambience, narration, footsteps, combat) went through `AudioSource.PlayDelayed(float)`. A prefix there that swaps the clip reaches every sound.
- The other entry points are `Play`, `PlayOneShot` (two overloads), `PlayScheduled` and the static `PlayClipAtPoint`.
- `AudioClip.GetData` and `SetData` throw `ObjectCollectedException` on Il2CppInterop 1.5.1, for bundled and game clips alike. Samples cannot be read or written, so a clip is swapped whole.

## Evidence

Experiment notes are in [`../investigations/2026-04-18-sprite-audio-runtime-routing.md`](../investigations/2026-04-18-sprite-audio-runtime-routing.md), called "the investigation" below. It ran in game on 2026-04-18 with a test mod, `RedSoldierTest`, that carried three soldier `_BaseMap` textures and a `button_click_01` clip.

| Claim | Observed |
| --- | --- |
| Writing into a texture reaches every consumer | The investigation. Every soldier variant in the Tactical scene showed the new `_BaseColorMap`, with `_MaskMap`, `_NormalMap` and `_EffectMap` still active. Commit `ca8219a` records changed textures showing on interface screens. The other consumers follow from the shared reference and were not each tested. |
| `CopyTexture` needs matching size, format and mip count | The investigation. An intermediate built to match copied into 1024×1024 and 2048×2048 `DXT1` textures with full mip chains. |
| `Compress` recipe, `ConvertTexture` unreliable | The investigation converted `ARGB32` to `DXT1` with `ConvertTexture` on one Linux and Proton machine. Commit `908af4d` (2026-04-19) moved the loader to `Compress` because `ConvertTexture` depends on the GPU's own encoder. No per-GPU results are recorded. |
| `.resS` textures revert without the `HideFlags` pin | Commit `ca8219a` (2026-08-31), which fixed changed textures reverting on a scene change. |
| Screen textures appear when the screen is built | Commit `ca8219a`. A repeated search after scene load found them only several frames after the screen had painted the original. |
| Cloned HDRP material renders pink | Commit `908af4d`. Vehicles rendered pink in a mission entered after opening the squad screen, with materials cloned in the first scene and used in the second. |
| Interface sprites share an atlas | The investigation, from the backing texture of `icon_hitpoints` in the asset index. |
| No sprite is rotated | `SpritePackingRotation` is 0 on all 2,574 sprites in the asset index built on 2026-12-17. |
| Every clip goes through `PlayDelayed` | Commit `117b63d` (2026-04-18), from a probe on all six entry points. With the clip swapped at playback, `RedSoldierTest`'s sine wave played on main menu clicks. |
| `GetData` and `SetData` throw | The investigation for `GetData`, on a bundled clip and a game clip in the Splash, Title and Tactical scenes. Commit `117b63d` records the same exception for `SetData`. |
