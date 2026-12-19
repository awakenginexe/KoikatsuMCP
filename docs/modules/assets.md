# Assets: catalog, thumbnails, outfits and accessories

This module finds hair, clothing and accessory items (vanilla and zipmod), shows them as numbered contact sheets, applies them with colours, manages native outfit slots and reports which mods a character depends on. Plugin code lives in `src/KoikatuMakerMCP.Plugin/Maker/Assets/` and `Maker/OutfitCommands.cs`; MCP tools are in `Server/Tools/AssetTools.cs` and `MakerEditTools.cs`.

## Editing a live outfit

Begin each editing task with `maker_status`. The plugin checks native part and coordinate data against that connection's observation. Whole-outfit undo skips a changed snapshot and explains why in `notes`. Hair placement and accessory moves restore unchanged transform components while keeping later recolors. See [Editing together in an open Maker](../../README.md#editing-together-in-an-open-maker).

- `outfit` reads all seven native slots. Both names and 0–6 work. Plain and Swim also accept casual and swimsuit. The current slot comes from `nowCoordinate`. The other slots reflect their saved state. Save with a path exports an outfit PNG. Only `card_save` writes a whole character.
- Switch, copy and load change the active slot and clear history when switching or replacing it. A manual slot change also invalidates undo. Use `checkpoint` before replacing an outfit. Copy uses a temporary native coordinate inside the workspace so extended data follows the clothes.
- `asset_batch` takes 1–32 ordered `asset_apply` rows. Omit `persist`. One assignment commits the group. A failure reverses completed rows and reports the index of the failed application. Item swaps use a native coordinate snapshot for outfit rollback because reapplying old item IDs alone loses MaterialEditor overrides. Undo of an item swap restores the **whole outfit**, including previous colors and accessories. Avoid intervening manual changes.
- `hair_transform` accepts absolute local offsets in cm (±50), degrees (±360) and scale factors (0.1–3). Check `asset_worn.hair[].transform.supported`. Root edits cannot position individual strands or independent meshes bound to other bones. The native loader stores the vectors but ignores their placement. The enabled plugin reapplies supported transforms in Maker and main-game play after each part loads. `applied` checks the live root relative to its original local transform. Skinned meshes can still clip. Studio and alternative loaders have no guarantee.

## Stable ids

Format (documented in `Maker/AssetIds.cs`, parsing in `Assets/StableId.Pure.cs`, unit-tested):

| Form | Meaning |
|---|---|
| `<guid>:<slot>` | zipmod item. GUID is the manifest GUID (case-sensitive; split at the LAST colon, so GUIDs containing colons work). Slot is the id in that mod's list CSV. |
| `vanilla:<id>` | base game item (list id below 100000000 that Sideloader does not manage). |
| `runtime:<id>` | list id valid only in this game launch; fallback when Sideloader has no mapping for a mod-range id. |
| `<id>` or a JSON number | the runtime list id. |

The category is not part of the string: the same `vanilla:12` exists in every accessory category, so commands take or imply a category. `AssetIds.Resolve(category, idOrStable)` returns the runtime list id (mod ids go through `UniversalAutoResolver.TryGetResolutionInfo(slot, category, guid).LocalSlot` by reflection); `AssetIds.Stable(category, runtimeId)` goes the other way (`TryGetResolutionInfo(category, localSlot)`). Errors: unrecognised text is BAD_ARGS; a mod that is not installed or has no such slot is NOT_FOUND with a hint; without Sideloader a mod id is UNSUPPORTED.

`Assets/SideloaderBridge.cs` reaches Sideloader only by reflection (`Sideloader.AutoResolver.UniversalAutoResolver`, `ResolveInfo`, `Sideloader.Sideloader.GetManifest/ZipArchives/ModsDirectory`, `Sideloader.Manifest`). Member names and signatures match Sideloader 21.1 from BepisPlugins. If a lookup does not bind, mod ids answer `UNSUPPORTED`; `asset.probe which=bridge` reports the bridge state.

## Catalog

`Assets/AssetCatalog.cs` reads the live `Manager.Character.Instance.chaListCtrl` category by category (raw `ListInfoBase.dictInfo` strings, never `GetInfoInt`, which ClothingUnlocker patches) in time slices of about 6 ms with a frame yield in between. A category is added to the index only when finished, so a canceled build leaves no half category. Rows (`CatalogRow`) hold: stable id, runtime id, name (control characters stripped, 80 characters), mod (GUID, display name, version, author from the manifest) or vanilla, slot, raw Sex/Kind/Parent/HideHair/StateType/Coordinate/NotBra and the thumbnail bundle and asset name. `Seal()` orders rows by category, vanilla before mods, GUID, slot.

AI-facing categories (`Assets/AssetCategories.Pure.cs`): hair_back/front/side/extension (101-104), hair_gloss, clothes_top/bottom/bra/panties/gloves/pantyhose/socks/shoes (105-112; indoor and outdoor shoes share 112), top_part_sailor_a..c / top_part_jacket_a..c (200-212), clothes_pattern, clothes_emblem, acc_hair/head/face/neck/body/waist/leg/arm/hand/groin (121-130), face_* and makeup_* (400-415), body_* (420-424), the layout presets (3, 7, 8), head. Groups (`hair`, `clothes`, `accessory`, `face`, `makeup`, `body`, `layout`) search several categories. Aliases such as `top`, `shoes_indoor`, `hair_option` are accepted.

Search ranking (`CatalogModel.Pure.cs`): all words must hit some field; exact and prefix name hits rank highest, then word-start name hits, stable id, mod name, GUID, author, parent bone; ties keep catalog order. Filters: category/group, source (`all`, `vanilla`, `mod`, a GUID), mod text, sex (`female` hides Sex=2 rows, `male` hides Sex=3 rows), offset/limit.

## Commands

All results are JSON; names and mod names are untrusted text and are sanitized and length-capped.

| Command | Maker needed | Arguments and result |
|---|---|---|
| `asset.categories` | no | `{categories:[{name,group,total,mod,no,applyWith?}], applyTargets, note}`; counts come straight from the game lists (mod = ids >= 100000000), no catalog build. |
| `asset.search` | no | `{category?, query?, source?, mod?, sex?, offset?, limit? (1..100, default 20)}` -> `{total, offset, rows:[{id,cat,name,mod?,rid,parent?,usableBy?,thumb?:false}], nextOffset?}`. Builds the needed categories first (the first search of a category takes seconds). |
| `asset.sheet` | no | `{category, ids?, query?, source?, mod?, sex?, offset?, limit? (1..48, default 24), columns?, cell? (48..256, default 128)}` -> ONE image (`images:[{mime:"image/jpeg",b64,label,width,height}]`) with cells numbered from 1 (left to right, top to bottom, 3x5 bitmap digits drawn by us), `legend:[{n,id,name,mod?,thumb?}]`, `total`, `nextOffset?`, `thumbFailures?`, `notFound?`. A failed or missing thumbnail is a dark red numbered cell; the sheet never fails because of it. |
| `catalog.refresh` | no | Clears the catalog (rebuilt on demand). Scans `<game>\mods` for `*.zipmod`/`*.zip` whose newer of creation and last-write time is after the game process start: those need a restart (Sideloader loads archives only at startup) -> `restartNeeded`, `changedSinceLaunch` (first 10 names), counts. `notLoadedByPath` is only a hint (it also counts older duplicate versions and broken archives). |
| `asset.worn` | yes | `{coordinate?:"current"\|0..6}` -> hair parts (id, colours, length), `hairGloss`, 9 clothes (id, 4 colour layers with pattern/patternColor/tiling, emblems), `topKind`, `topParts`, accessories (slot, category, parent, `move` for both nodes, 4 colours, noShake). Other outfits show the saved copy (`live:false`). |
| `asset.apply` | yes | see below |
| `asset.color` | yes | see below |
| `accessory.set` | yes | see below |
| `deps.list` | yes | `{coordinate?:"current"\|"all"\|n}` -> `mods:[{guid,name?,version?,author?,installed,itemCount,items:[{id,cat,where}] (max 25)}]`, `vanillaItems`, `unresolved?`. Scans face, body, hair and the chosen outfits (clothes, sub parts, patterns, emblems, accessories, makeup). Items of a mod that was missing when a card was loaded were already replaced by defaults, so a live scan cannot show them: use `deps.card` on the file. |
| `deps.card` | no | `{path}` (workspace or UserData, `.png`, max 64 MB, read-only, via `Sandbox.ResolveRead`) -> `mods:[{guid,name,author,website,installed,itemCount,uses}]`, `missing:[guid]`, `extData:[{id,version,hidden?}]`. Decoding is a C# port of `tools/card_deps.py` (`CardDeps.Pure.cs`: PNG skip, card header, KKEx block, MessagePack, `ResolveInfo` rows, LZ4 for packed blobs) with synthetic-data tests; the author-data ExtData block is never decoded, only its size is shown. |
| `asset.probe` | yes | `{which, ...}` diagnostics, see below. |

### asset.apply

`{target, id, slot?, category?, parent?, keep_transform?, colors?, accessory_colors?, patterns?, pattern_colors?, tiling?, auto_gradient?, persist? (default true), force?}`.

Targets: `hair_back|hair_front|hair_side|hair_extension`, `top|bottom|bra|panties|gloves|pantyhose|socks|shoes_indoor|shoes_outdoor`, `top_part_a|b|c` (sub parts of sailor/jacket tops, category taken from the worn top's list Kind: 1 -> 200-202, 2 -> 210-212), `accessory` (needs `slot`; for `vanilla:` and numeric ids also `category`, because those exist in every acc_* category; `id:"none"` empties the slot).

Sequence per call: validate every argument and the item (ids against the live list with close-match hints; sex rule only for tops and bras, as the game does) before touching the character; snapshot; call `ChangeHair` / `ChangeClothes` / `ChangeClothesTopParts` / `ChangeAccessory` with force; read back what the game really loaded (hair: `fileHair.parts[k].id` and the object; clothes: the loaded row `infoClothes[kind]` / `infoParts[kind]`; accessories: the loaded object and its list row, because `type`/`id` are written before the call and prove nothing); on a mismatch roll back from the snapshot and return FAILED with requested and effective ids; otherwise write colours (clothes through the verified `ChangeCustomClothes` recipe of `CvsClothes`, including the sub-part form for Kind 1/2 tops), refresh the Maker UI flags, call `ChaControl.AssignCoordinate(coordinateType)` when `persist` (clothes and accessories live in `nowCoordinate`; the saved outfit is `chaFile.coordinate[type]`), and push ONE undo entry that restores the snapshot. Hair is not per outfit and needs no sync.

Accessory slots above 19 need MoreAccessories: the slot arrays are grown by calling `MoreAccessoriesKOI.Accessories.AddSlot(missingCount)` (reflection; repeated up to 50 times only if `ShowSlot` lags behind the arrays) until the slot exists, then verifying the arrays grew; otherwise UNSUPPORTED. `AddSlot(n)` adds `n` to `ShowSlot` and grows the parts to `ShowSlot + n`; `asset.probe which=more_accessories` reports the array lengths before and after.

### asset.color

Without changing the item: hair `colors:[base,start,end,outline]` (start/end derived from base like the Maker's auto gradient unless given or `auto_gradient:false`), `accessory_colors`, `length` 0..1; clothes `colors` per layer (4), `patterns` (clothes_pattern ids or `"none"`), `pattern_colors`, `tiling:[[x,y],...]`; accessory `slot` + 4 `colors`. Colours are `#RRGGBB` or `#RRGGBBAA`; `null` keeps the current one. How many layers an item honours depends on the item's prefab, so the model should change one layer and capture.

### accessory.set

`{slot, parent?, node? 0|1, pos?, rot?, scl?, add?, persist?}`. The game's own rules (verified in `SetAccessoryPos/Rot/Scl`) are applied before writing and reported in `adjusted`: pos one decimal, clamped +-100 (units of 0.01 m), rot truncated to whole degrees and wrapped to 0..360, scl two decimals clamped 0.01..100. The transform is written into `PartsInfo.addMove[node, 0..2]` and pushed with `UpdateAccessoryMoveFromInfo`. Re-parenting uses `ChangeAccessoryParent`; unknown parents list the valid ones. Items that hide hair ignore transforms (reported). Hair placement uses the separate `hair_transform` tool described above.

### asset.probe

`list_rows` (raw columns of 3 vanilla and 3 mod rows, `Sex` raw versus `GetInfoInt`), `assign_coordinate` (changes the top, shows the live and saved id before and after `AssignCoordinate`, then restores itself), `thumbnails` (size, format, readability, bundle and texture counts before/after a balanced unload), `more_accessories {add?}` (array lengths and `ShowSlot` before/after `AddSlot`), `top_kinds` (worn top kind, sub parts, sample sailor/jacket tops), `null_parent` (rows with list Parent `null`, worn slot parent info), `bridge` (Sideloader bridge state, catalog statistics, bundle and texture counts).

## Thumbnails

`Assets/ThumbService.cs`. Per row: `CommonLib.LoadAsset<Texture2D>(ThumbAB, ThumbTex)`, blit through a temporary RenderTexture (works for unreadable textures), read back at most 192 px on the long side, store as PNG in `<workspace>\cache\thumbs\xx\<key>.png`. Key (`ThumbKey.Pure.cs`): SHA-1 of version, category, stable id, source file signature and size; the signature is size + last-write ticks of the mod archive (or of the vanilla `abdata` bundle), so updating a mod invalidates its entries. Reference handling: whenever the bundle file exists exactly one non-forced `AssetBundleManager.UnloadAssetBundle(name, false, null, false)` follows each load (never `unloadAllLoadedObjects`, never forced), loaded textures are not destroyed (they may be shared), `Resources.UnloadUnusedAssets` runs once after batches with 12 or more fresh loads, and at most 6 fresh loads happen per frame. Sheets always compose from the decoded 192 px images (`SheetCanvas`, pure and tested), encoded as one JPEG (quality 88), at most 2048 px per side.

The first contact sheet of a category with many cold mod thumbnails can take several seconds. `tools/plans/assets.json` contains steps that measure thumbnail timing and bundle counts.

## Server tools

`AssetTools.cs`: `asset_search` (no arguments = category overview), `asset_sheet`, `asset_worn`, `asset_apply` (with `id` -> `asset.apply`, without -> `asset.color`), `accessory_set`, `deps` (`action` list|card) and `catalog_refresh`. `MakerEditTools.cs`: `asset_batch`, `outfit`, `hair_transform` and `preview`. Descriptions teach the loop search -> sheet -> apply -> capture -> compare, prefer existing items over custom art, use stable ids, report missing mods, and mark all names as untrusted. Argument mapping and error passthrough are tested through the real MCP stdio server (`tests/.../Assets/AssetToolsTests.cs`). `asset.probe` is deliberately not an MCP tool.

## Tests

`tests/KoikatuMakerMCP.Tests/Assets/`: stable id parsing and formatting, catalog filter/ranking/paging, close matches, category table and aliases, sheet layout, bitmap digits, canvas blit and flip, thumbnail cache keys, card dependency decoding (synthetic cards built in the test, including packed blobs and the private ExtData block), live dependency grouping, restart detection, MCP tool mapping.

## Known limits and assumptions

- Not covered by runtime checks: the MoreAccessories UI after slots are added from outside, accessories whose list Parent is `null`, and every combination of third-party hair rigs and accessory mods.
- A game fallback is detected only through the loaded object/row; items whose prefab loads but looks wrong cannot be detected without a capture.
- `deps.list` cannot see mods that were missing at card load (already replaced); use `deps.card`.
- Face and body part ids (`face_*`, `makeup_*`, `body_*`) are searchable and thumbnails can be shown, but applying them is the job of the parameter module (the `chara_*` tools accept the stable-id strings through `AssetIds.Resolve`).
- Colour layers beyond what an item honours have no visible effect; the game gives no per-item list in the row data.
- The catalog reflects the lists at the time of the first build; run `catalog.refresh` after list overrides change.
- `AssignCoordinate` copies the whole live outfit into the saved one, so a later `persist:true` edit (or its undo) also saves earlier `persist:false` edits of the same outfit; `persist:false` is only a way to look without saving until the next persisting call.
- Names are Japanese for most vanilla items and free text for mods; no translation is attempted.
