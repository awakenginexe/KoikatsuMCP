# Changelog

## 0.3.0

- `maker_status` identifies the running game, the active character and outfit, and a context revision. MCP writes compare current values and return `CONFLICT` instead of overwriting newer manual edits. Loading a character or changing the outfit by hand invalidates stale undo history.
- Undo preserves later manual edits where possible and reports skipped changes in `notes`.
- `maker_close`, `card_load` and checkpoint restore require `discard_unsaved=true`.
- Fixed restoring a direct clothing texture after the same asset was reloaded.
- Fixed false MaterialEditor conflicts after a grouped asset change was rolled back.

## 0.2.0

- Native outfit slots: list, switch, copy, export and load all seven coordinates (`outfit`).
- Grouped asset changes with a single undo step (`asset_batch`).
- Hair placement for supported hair roots, reapplied in Maker and main-game play (`hair_transform`).
- Expression, gaze, pose and animation preview controls (`preview`).
- Texture compatibility checks with `dry_run`, and direct clothing textures through MaterialEditor.

## 0.1.0-alpha

- First release: Maker lifecycle and status, card load and save, metric-framed captures, the parameter catalogue, ABMX bones, undo and checkpoints, asset search, contact sheets and application, mod dependency reports, overlays, MaterialEditor textures and materials, and the painting workspace.
