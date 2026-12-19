# Technical notes

Game, mod and runtime behaviour that shaped KoikatuMakerMCP. These notes are for contributors; users do not need them. Member names refer to the game's `Assembly-CSharp` and to the public source of the mods named.

## Runtime environment

- Koikatu runs Unity 5.6.2 on Mono with the .NET 3.5 profile. The plugin targets `net35`: no `Task`, `async`/`await`, `Tuple`, `ValueTuple`, `System.Collections.Concurrent` or `string.IsNullOrWhiteSpace`. C# language features that compile to plain IL are fine. `RNGCryptoServiceProvider` is not `IDisposable` on this profile.
- Unity APIs may only be called on the main thread. Network threads hand work to the dispatcher, which runs one command at a time from `Update()`.
- A destroyed Unity object compares equal to `null` but is not a real null. Test with `== null`, never with `?.` or `??`.
- Write a literal U+2028 in C# source as `(char)0x2028`; some editors turn an escaped ` ` into the raw character, which breaks string literals.

## Entering and leaving Maker

- From the title scene, `TitleScene.OnCustomFemale()` and `OnCustomMale()` load `CustomScene`. Leaving uses the same `Scene.UnLoad()` call as the Maker's own exit button.
- Never send keystrokes to the game. Escape quits from Maker, and many plugins bind function keys and letter keys.
- Treat Maker as ready only when `MakerAPI.InsideAndLoaded` is true. It becomes true after all `MakerFinishedLoading` handlers have run, so do not poll it from inside such a handler.

## Cards and extended data

- Save with `chaCtrl.chaFile.SaveCharaFile(path, 255, false)` once the card and face thumbnails exist. Do not invoke the Maker's Save button: KKAPI patches it and renames new saves.
- KKAPI character controllers (ABMX, MaterialEditor, overlay mods and others) reload their extended data in Maker only through the postfix on `ChaFileControl.LoadFileLimited`. Loading through `LoadCharaFile` or `LoadFromBytes` plus `Reload()` does not restore their data. `CardIO.LoadFile` uses the `LoadFileLimited` path.
- The Maker load window's body, face and clothes toggles also apply to mod data. A checkpoint restore therefore verifies the result instead of assuming it.
- Clothes and accessories are edited in `nowCoordinate`, a copy of `chaFile.coordinate[type]`. Nothing on the character-save path copies one into the other, so the plugin calls `ChaControl.AssignCoordinate(type)` after a persistent change. Face, body and hair live in `chaFile.custom` and are written directly.

## Parameters and shapes

- Write shape values through `SetShapeFaceValue` and `SetShapeBodyValue`, never into the arrays directly. SliderUnlocker and ABMX hook these setters.
- Bone transforms change in `ChaControl.LateUpdateForce`, so wait at least one frame before a capture, and two frames when ABMX modifiers sit on bones that the native sliders also drive.
- Vanilla code throws for shape values outside 0..1 after it has already stored them. Without SliderUnlocker, clamp to 0..1. With SliderUnlocker the working range is -1..2, and out-of-range values persist in a card only while SliderUnlocker is installed at load time.
- A Maker UI refresh clamps values to the live slider range and writes them back. The plugin refreshes the widgets after each write so a stale slider never overwrites a newer value.
- Details: [Maker character parameters](reference/maker-parameters.md).

## Assets and zipmods

- All selectable items live in `Manager.Character.Instance.chaListCtrl`, a map from category to id to `ListInfoBase`. `GetCategoryInfo` returns the live row objects, so treat them as read-only. `GetListInfo` returns a clone.
- Read raw `dictInfo` strings instead of `GetInfoInt`; some plugins patch the latter.
- Sideloader gives zipmod items runtime ids of 100000000 and above that change on every launch. The durable identity is mod GUID, category and the slot from the mod's list CSV. `UniversalAutoResolver.TryGetResolutionInfo` maps between them. A category and slot alone are not unique across mods.
- Sideloader keeps one archive per GUID and loads archives only at startup. New or updated zipmods need a game restart; `catalog_refresh` reports when one is needed.
- The `ChaControl.Change*` wrappers run synchronously, write the effective id back and silently fall back to a default on a bad id. Always read the result back.
- Load thumbnails with `CommonLib.LoadAsset<Texture2D>(ThumbAB, ThumbTex)` and treat them as unreadable: blit through a RenderTexture to get pixels. Pair every load with exactly one non-forced `AssetBundleManager.UnloadAssetBundle`.
- Card dependencies are stored in the `KKEx` extended save block as Sideloader `ResolveInfo` rows. `tools/card_deps.py` decodes them offline; `CardDeps.Pure.cs` is the plugin's port.

## Textures and overlays

- Skin overlays (KSOX), clothes overlays (KCOX) and MaterialEditor are GPL-3.0. The plugin reaches them only by reflection and copies no code.
- Mod data reaches the card only through each mod's KKAPI controller when the card is saved. A change made directly on a Unity material is not saved, so `material.set` requires MaterialEditor.
- The body composite texture is 2048 px and the face 1024 px on high-poly characters. KSOX and KCOX accept the base size or twice it.

## Rendering and capture

- `SkinnedMeshRenderer.bounds` is a fixed 2 m cube in this game and useless for framing. The camera rig bakes the mesh and frames it from transformed landmarks (`CameraRig.BakedBounds`), with fixed visible heights per focus so size edits stay visible.
- `look:"game"` keeps the game's AmplifyColor grading, which tints the background. `look:"neutral"` renders ungraded. Transparent captures keep the game look by default with a two-pass matte calibrated from a border pixel, falling back to an ungraded render when no empty border pixel exists.
- Unity 5.6 has no `ScreenCapture` class; captures render to a RenderTexture.

## Tooling

- Use PowerShell 7 (`pwsh`) for `tools/rt_run.ps1`; Windows PowerShell 5.1 lacks `ConvertFrom-Json -Depth`.
- Run the Python tools with `python -I -X utf8`; the default Windows console code page cannot print Japanese item names.
