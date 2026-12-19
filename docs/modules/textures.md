# Textures, overlays, materials and the painting workspace

This module inspects the textures of the live character, prepares painting tasks, imports painted PNGs and keeps the result in the character card. Plugin code lives in `src/KoikatuMakerMCP.Plugin/Maker/Textures/` and `Maker/Workspace/`; MCP tools are in `Server/Tools/TextureTools.cs` and `WorkspaceTools.cs`.

## Compatibility checks

`texture_targets` reports `available`, `requiredPlugin`, `sizeRule`, the supported modes and, for direct clothing textures, the reason a mode was chosen. `texture_import` with `dry_run=true` runs the same mode, plugin, material, file, aspect, resize and decoder checks as an import and returns a fingerprint without writing an override or adding history. Capture after applying, because a shader may ignore a valid property.

For direct clothing textures, the active MaterialEditor override is checked even when the current texture has become a RenderTexture. Restore also visits matching child renderers outside the registered clothing component. Originals are cached per asset and survive a reload of the same asset; custom PNGs applied earlier are discarded on replacement. If an original was never cached, the preview may need a later manual reload. Never reload over unsaved work.

## What it does

The assistant can look at the textures of the live character, give a human painter exact files to paint on, import the painted PNG back, and keep the result in the character card. It never edits a game or mod asset. Artwork reaches the character only through the mods that already know how to store it in a card.

Flow: `asset_search` first (an existing asset or mod usually beats custom art) -> `paint_task create` -> the human paints -> `paint_task status` -> `texture_import` -> `capture` before and after -> `card_save`.

## Plugin commands

| Command | Needs Maker | Purpose |
|---|---|---|
| `workspace.info` | no | Creates the workspace folders and README once; lists folders, free space, open tasks, next steps. |
| `task.create {title, goal?, targets}` | yes | Makes `tasks/<id>/` with originals, UV maps, blank canvases, `TASK.md`, `task.json`. Max 6 targets. |
| `task.status {task}` | no | Which painted files arrived (newest version per target), PNG header and size checks. |
| `texture.targets {target?, detail?, include_absent?}` | yes | Targets with stable ids, mechanism, base size, materials; with `target` also renderers and every texture. |
| `texture.export {target, kind, texture?, preview?}` | yes | PNG of the original or current texture under `exports/`. |
| `uv.export {target, size?, channel?, split?, preview?}` | yes | Own CPU wireframe rasterizer, transparent PNG under `uv/`. |
| `texture.import {target, file or task, mode?, resize?, dry_run?, texture?, material?}` | yes | Applies a PNG, previews live, pushes one undo entry. |
| `texture.restore {target, mode?, texture?, material?}` | yes | Removes our overlay or replacement. |
| `texture.undo {}` | yes | Reverts the newest entry of the shared undo stack, whatever module pushed it. |
| `overlay.list {}` | yes | Overlays and replacements now on the character, with pixel fingerprints. |
| `material.list/get/set` | yes | Materials, shader properties, MaterialEditor edits of float and colour properties. |
| `texture.sample {file, target? or width+height, pattern?, color?, alpha?, overwrite?}` | yes | Writes a bold test PNG into `imports/` at the target's base size (plugin only, not an MCP tool). Refuses to replace a file unless `overwrite=true`. |
| `texture.probe {which}` | yes | Read-only diagnostics: `overlays`, `me`, `readable`, `colorspace`. |

MCP tools (six): `texture_targets` (also `overlays=true`), `texture_export` (kind original, current, uv), `texture_import` (action import, restore, undo), `material` (action list, get, set), `workspace_info`, `paint_task` (action create, status).

## Target ids

`body | face | eye_l | eye_r | eyebrow | eyeline | clothes:<top|bot|bra|shorts|gloves|panst|socks|shoes_inner|shoes_outer> | clothes_sub:<a|b|c> | hair:<back|front|side|option> | acc:<slot>`. Numbers are accepted in place of the names. Names that come from mods (material names, accessory names) are untrusted data and are never executed or used as paths.

Who edits what, and the modes:

| Targets | Mechanism | Modes | Notes |
|---|---|---|---|
| body, face, eye_l, eye_r | KoiSkinOverlayX (KSOX) | `over` (default), `under` | Per-outfit flag is read first; if KSOX was global the overlay is copied to the other outfits so the edit does not vanish on an outfit change. |
| eyebrow, eyeline | KSOX | `under` only | The picture replaces the whole texture. |
| clothes, clothes_sub with a game-rendered main texture | KoiClothesOverlayX (KCOX) | `overlay` (default), `replace` | `replace` hides the base texture (KCOX Override flag), blend mode LinearAlpha. |
| hair, acc, clothing with a direct Texture2D or existing MaterialEditor MainTex replacement | MaterialEditor (reflection) | `replace` | The default property is `MainTex`. Supply `material` when several materials carry it. Check `texture_targets` for the active mechanism. |

All three mods are reached by reflection only (they are GPL and must not be referenced at build time). Their absence gives `UNSUPPORTED` with a hint.

## Size rule for imports

The picture must have the same aspect ratio as the target. KSOX and KCOX accept the base size or exactly twice it. MaterialEditor accepts a quarter up to twice the base size. Any other size is rejected with a message that names both sizes. `resize=true` scales a same-aspect picture to the base size (bilinear) and says so in a warning. Maximum side 8192 px, maximum file 96 MiB. The file is decoded and re-encoded by the game, so only valid PNGs get through.

## Trust boundary for imported files

`file` is resolved by `Sandbox.ResolveRead` and must additionally lie under `<workspace>\imports\` or `<workspace>\tasks\` (prefix check including the separator, so `imports2` does not match). `task` must be a lower-case id made of letters, digits and dashes, and resolves to `tasks/<id>/paint/<name>.png` or the highest `<name>_vN.png`. Exports, cards and the game's `UserData` cannot feed an import. Export and UV files are written only through `Sandbox.ResolveWrite`.

## Workspace layout

`cards/ checkpoints/ exports/ uv/ imports/ overlays/ tasks/ cache/` plus `README.md` (written once, UTF-8 without BOM).

A task folder `tasks/<yyyyMMdd-HHmmss>-<slug>/` holds `originals/` (guides), `uv/` (wireframes), `canvas/` (blank transparent canvas for overlays; for replacement targets the original texture is the canvas), `paint/` (where the human saves files), `reference/` (free for the human), `TASK.md` and `task.json` (schema 1). Painted file name: `<safe-target-id>.png` for the default mode, `<safe-target-id>-<mode>.png` otherwise, versions `_v2`, `_v3`; the highest number wins and nothing older is overwritten.

## Persistence (the card must carry the change)

The module writes nothing into the card itself. The mods do, through their KKAPI character controllers, when `card.save` runs:

| Extended data id | Owner | Holds |
|---|---|---|
| `KSOX` | KoiSkinOverlayX | skin and eye overlays (per outfit or global) |
| `KCOX` | KoiClothesOverlayX | clothes overlays and the Override flag |
| `com.deathweasel.bepinex.materialeditor` | MaterialEditor | texture replacements and float/colour edits |

An edit that was never saved is lost on the next `card.load` or maker reload (the controllers rebuild from the card). Direct changes to a Unity material are not saved by anything, which is why `material.set` refuses to run without MaterialEditor.

Round trip check: import, `card.save`, `texture.restore`, `card.load` the same card, `overlay.list`. The overlay must be back and its `pixelHash` and `coveragePercent` must match the values the import returned. `tools/plans/textures.json` runs this sequence.

## Undo

`texture.import`, `texture.restore` and `material.set` each push exactly one entry on the shared undo stack after success. KSOX undo reads the previous overlay back before replacing it, KCOX undo reapplies the previous state, MaterialEditor undo puts the remembered original texture back (MaterialEditor itself does not restore live) and removes its record. The stack is cleared by a card load.

## Implementation notes

- The export blit goes through a temporary RenderTexture so unreadable textures can be exported; `texture.probe colorspace` prints a grey ramp through both colour paths for diagnosis.
- Many hair and accessory meshes are not `isReadable`; `uv.export` reports unreadable renderers instead of guessing.
- MaterialEditor does not restore textures live, so the plugin keeps the original texture and puts it back itself before removing the MaterialEditor record.
- Third-party overlay dialogs, concurrent camera manipulation and arbitrary in-place texture edits by other tools are outside the conflict checks.

## Known limits

No GL-based UV drawing, no guide compositing into canvases, no KSOX template files, no texture size override, no MaterialEditor AdditionalTextures, no material shader switch, no texture import through the material tool, no raw property enumeration of shaders (only the property names the game's shaders are known to use). One painting task at a time per target mode is assumed; task creation blocks the main thread for the duration of the exports (seconds).

## Registration

`TextureCommands.Register` also registers the workspace commands. Do not call `WorkspaceCommands.Register` as well: the registry rejects duplicate command names and the plugin would not start. `texture.undo` reverts the newest entry of the shared undo stack.
