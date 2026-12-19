# Character parameters

The parameters module reads and sets every appearance value of the live Chara Maker character that is not an asset-slot item (hair, clothes, accessories), an ABMX bone or a texture edit. It covers the 52 face shape sliders, the 44 body shape sliders and 99 other card values: eyes, brows, nose, mouth, skin, makeup, mole, tattoos, tan lines, nipples, underhair, nails, bust physics and head type.

## Files

- `data/params.json`: the parameter catalogue, 195 rows in 24 groups. It is generated; do not edit it by hand.
- `tools/gen_params.py` and `tools/params_overrides.json`: the generator. It parses the face and body shape tables of [Maker character parameters](../reference/maker-parameters.md) (index, enum name, default, mask markers, scale-safe slider ranges) and merges the hand-edited overrides (keys, wording and every non-shape row). It fails when a parameter id in section 5 of that reference has no row. `python -I tools/gen_params.py --check` fails if the checked-in JSON is stale. `--verify <dir>` checks enum names, defaults, card property names, `ChaControl` method names and list categories against a decompiled `Assembly-CSharp` you produce from your own game copy.
- `tools/calibration.json` and `tools/calib_notes.py`: measured slider effects appended to row descriptions (see [Calibration](#calibration)).
- Plugin: `Maker/Params/ParamRegistry.Pure.cs` (load and validate the data), `ParamValues.Pure.cs` (colours, coercion, ranges, planning), `FieldPath.Pure.cs` (reflection by path), `ParamApply.cs` (the only file that calls `ChaControl`), `ParamCommands.cs` (commands) and `ParamSweep.cs` (diagnostic). The JSON is an embedded resource named `params.json` in both the plugin and the server.
- Server: `Tools/ParamTools.cs` (four tools) and `Tools/ParamCatalog.cs` (read-only catalogue for `param_list`).
- Tests: `tests/KoikatuMakerMCP.Tests/Params/`. Runtime plan: `tools/plans/params.json`.

## Row format

Every row has `key`, `group`, `label`, `desc`, `type` (`float`, `int`, `bool`, `enum`, `color`, `asset_id`), `default`, `target`, `apply`, `order`, `tags`, and optionally `masks`, `note`, `sweep_view` and `direction_verified`. Floats also have `min`, `max`, `step`, `unlockable` and, when unlockable, `ext_min` and `ext_max`. Asset ids have `category` (the `ChaListDefine.CategoryNo` number) and `zero_ok`. Keys are lower snake case with dots: `face.eye.width`, `body.tattoo1.color`, `face.iris_l.grad_blend`. Left and right irises are separate keys.

`target` says where the value lives. `shape.face[i]` and `shape.body[i]` go through `SetShapeFaceValue` and `SetShapeBodyValue`, never the raw array, so ABMX and the bone update see the change. `F.<path>`, `B.<path>` and `M.<path>` are paths on `fileFace`, `fileBody` and the base makeup (`fileFace.baseMakeup`). `apply` lists the refresh steps the Maker runs after writing that field: a `ChaControl` method such as `ChangeSettingEyebrow`, a batched composite-texture flag such as `fcol:lipline` or `eye:0:1:0:0`, `layout_preset:1` or `head`. The step list is a closed whitelist parsed at load; an unknown token makes the registry invalid.

## Commands

`chara.get {keys?, groups?}` returns `{count, values, slider_unlocker, stable_ids?}`. No arguments means every row. A group may be a dotted prefix (`face` selects all `face.*` groups). Floats are rounded to four places, ids and enums are integers, and colours are `#RRGGBBAA`. Asset ids at or above 100000000 are Sideloader runtime ids that change on every game start; `stable_ids` carries the durable form.

`chara.set {values, dry_run?}` validates every value first and collects all problems into one `BAD_ARGS` error naming each key and its valid range, enum options or colour formats. If anything is invalid, nothing changes. Unknown keys get suggestions. Out-of-range values are errors, never silent clamps. Valid values are applied in dependency order (head type, placement presets, everything else). Heavy refreshes are batched once per call (face and body composite textures, each eye material, the white of the eye), and every stored value is read back. The result is `{changes:{key:{old,new,clamped?}}, changed, warnings, side_effects?}`. `clamped:true` appears only when the value read back differs from the requested one. A successful change pushes one undo entry. `dry_run:true` validates and reports `old` and the requested `new` without touching the character or the undo stack.

`chara.reset {keys?, groups?}` needs keys or groups, resets only rows that differ from the catalogue default and is undoable the same way.

`param.sweep {keys?, groups?, size?, limit?, offset?}` is a diagnostic. It sets the low and then the high test value of each row, renders a small character-only image from the row's fixed view and reports `{key, view, diff_low, diff_high, visible, error?}`. `diff` is the mean absolute pixel change in percent against a baseline; `visible` means the larger diff exceeds three times the measured render noise plus 0.02. Every value is restored afterwards and the camera is put back. The sweep stops starting new rows after 60 percent of the command timeout and returns `next_offset`. Rows whose pattern id is 0 (paint, tattoo and mole colours and placement) show no change by design.

Errors use the standard codes: `BAD_ARGS` for validation, `INTERNAL` if the embedded registry is invalid or does not fit the game classes, and `NOT_IN_MAKER` when Maker is not ready.

## Server tools

`param_list {group?, query?, limit?, offset?}` is served from the embedded JSON without a plugin round trip. With no group and no query it returns a group summary; otherwise it returns paged rows `key | type | range | default | description`. `chara_get`, `chara_set` and `chara_reset` wrap the plugin commands.

## Rules the data encodes

- Sliders accept 0..1. With SliderUnlocker installed (GUID `com.bepis.bepinex.sliderunlocker`, detected through `Chainloader.PluginInfos`), unlockable rows accept the intersection of -1..2 and the range in which the bone scale stays positive; for example, the breast size slider stops at -0.17 and 1.6. Body shape index 24 (lower hip width) and non-shape floats other than the two eye highlight heights stay 0..1 because the Maker blacklists or clamps them. The plugin assumes -1..2 and does not read the SliderUnlocker configuration.
- Paint and tattoo colours default to `#00000000` (transparent). Paint layout defaults are 0.5 and the face paint size default is 0.7.
- Face shape defaults come from `cf_faceInitValue` (0 at indices 1, 7, 13, 41, 42, 44, 45, 50 and 51, otherwise 0.5). Body shape defaults are all 0.5.
- `face.head.type` is applied with `ChangeHead(id, false)` and must be set before shape tweaks, because the head changes what face sliders do. It is a heavy operation.
- Setting a tattoo placement preset (`body.tattooN.layout_id`) writes the id, copies `GetLayoutInfo(id)` into the stored layout and then applies any layout numbers in the same call. The four layout numbers are part of the undo snapshot and appear in `side_effects` when they change.
- Makeup rows write the base makeup. If the current outfit has its own makeup (`enableMakeup`), the render shows that instead and a warning says so.
- Other warnings come from runtime status values: the mouth shape mask, hidden eye highlights, skin shine, nipple erection and blush rates.
- Face and body skin colour are one setting: `body.skin.color` and `body.skin.color2` recolour both textures.

## Maker UI and collaboration

After a write the plugin refreshes the Maker's own widgets so a slider never holds a stale value that a later manual drag could write back. Writes compare the affected keys with the values observed by the current MCP connection and return `CONFLICT` if someone changed them in the meantime. Undo skips values that were changed by hand after the MCP edit and reports them in `notes`.

## Calibration

All 96 face and body shape sliders were measured in the game by baking the skin mesh and reading the driven bones at slider values -1, 0, 0.5, 1 and 2. The measurements are stored in `tools/calibration.json` and appended to row descriptions by `gen_params.py`. To repeat the measurement, run `tools/plans/calibrate.json` on a fresh default character (results depend on the starting state), convert the output with `tools/calib_notes.py` and regenerate `data/params.json`.

## Known limits

- The meaning of `body.overall.bone_type` and the alpha channel of tint-only colours are not confirmed.
- Breast shape directions are derived from bone and vertex data, not from close-up renders.
- Values outside the Maker's own slider range exist only on the character and card; a Maker UI refresh can clamp them.
- Outfit (coordinate) makeup is never written; only the base makeup is.
- Male characters react weakly or not at all to some female-oriented sliders; a no-op shows up as `clamped`.
