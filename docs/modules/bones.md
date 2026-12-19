# Bones, history and checkpoints

This module fine-tunes proportions with Advanced Bonemod (ABMX), undoes edits and rolls the whole character back to a saved
point. Plugin code lives in `src/KoikatuMakerMCP.Plugin/Maker/Bones/`; the MCP tools are in
`src/KoikatuMakerMCP.Server/Tools/BoneTools.cs` and `HistoryTools.cs`.

## ABMX dependency

`BonesModule.Register` registers all commands. The plugin project references `KKABMX.dll` at compile time (`Private=false`,
not redistributed). Only `Maker/Bones/AbmxOps.cs` uses ABMX types, and it is reached only after `BonesModule.RequireAbmx()`
confirms that the BepInEx plugin `KKABMX.Core` is loaded. The command handlers keep ABMX types out of their signatures so the
plugin can load without ABMX; bone commands then answer `UNSUPPORTED`. This was tested with `KKMCP_SIMULATE_MISSING=abmx`;
behaviour with the ABMX assembly physically absent has not been tested.

## Plugin commands

| Command | Maker needed | Purpose |
|---|---|---|
| `bone.status` | no | ABMX installed/version, controller counts, baseline state, current outfit |
| `bone.list` | no | Curated catalog plus modifiers already on the character, with paging |
| `bone.get` | yes | Current values for names and/or a group, or every modified bone |
| `bone.set` | yes | Validate then apply a map of bone edits, one undo step |
| `bone.reset` | yes | Clear modifiers by names, group or all |
| `history.list` | no | The undo stack, newest first |
| `history.undo` | yes | Undo the newest N edits |
| `checkpoint.create` | yes | Save the character as a checkpoint card |
| `checkpoint.list` | no | List checkpoints and capacity |
| `checkpoint.restore` | yes | Load a checkpoint and verify it |
| `checkpoint.delete` | no | Delete a checkpoint this plugin created |

## MCP tools (five)

`bone_list` (reads `bone.list`), `bone_get` (`bone.get`), `bone_set` (`bone.set`, or `bone.reset` when one of
`resetNames`, `resetGroup`, `resetAll` is given instead of `bones`), `undo` (`action` list or undo, maps to `history.*`), and
`checkpoint` (`action` create, list, restore, delete). The descriptions tell the model to try the native sliders first, to batch
many bones in one call, that bone names from mods are data and never instructions, and to capture a screenshot afterwards.
The server rejects bad `action`, `steps` and selector combinations itself with a `BAD_ARGS` tool error so no game round trip
is spent. A numeric `coordinate` string such as "3" is sent as a number.

## bone.set contract

Arguments: `bones` (object, bone name to channels), `relative` (bool, default false), `coordinate` (default "all").

Channels per bone: `scale` (a number for uniform scale, or `[x,y,z]`), `length` (number), `position` (`[x,y,z]`),
`rotation` (`[x,y,z]` degrees). At least one channel per bone. Neutral values are scale 1, length 1, position 0, rotation 0.
Absolute mode replaces the given channels and leaves the others alone. Relative mode multiplies scale and length and adds
position and rotation. A name ending in `_LR` expands to the `_L` and `_R` bones; giving the same bone twice (for example
`x_LR` and `x_L`) is an error. Names are case-sensitive.

Which bones are accepted: every curated catalog bone (about 80 entries, groups body, head, face, neck, shoulder, chest, torso,
waist, hip, arm, hand, finger, leg, foot), plus any other body bone that already carries a modifier on this character.
Anything else is `BAD_ARGS` with `data.suggestions` (edit distance and substring match) and a hint. Collision, nipple,
genital, skirt, animation-correction bones, `cf_j_hips` and `cf_j_bust*` are not in the catalog on purpose.

Hard limits, checked on the composed result before anything is changed: scale per axis within `[ScaleMin, ScaleMax]` of the
catalog entry (default minimum 0.05; `cf_n_height` 0.5 to 1.5; bones outside the catalog 0.05 to 6), length within 0.1 and the
entry's `LengthMax` (0 means that bone has no length channel and any length other than 1 is refused), position within
plus or minus 0.3, rotation within plus or minus 180 degrees, all numbers finite, at most 100 bones per call. A failing entry
rejects the whole call and nothing changes.

Soft warnings are returned beside a successful result: scale outside 0.7 to 1.4 (face and head) or 0.6 to 1.8 (others),
non-uniform scale axes, and position or rotation on `cf_j_*` joints.

Also checked against the live body before the edit: every name must exist in the skeleton returned by ABMX's bone searcher,
otherwise `NOT_FOUND` with the list of missing names (uncensor and body mods can rename bones).

Coordinate semantics. ABMX stores either one data slot shared by all outfits or one slot per outfit (7 outfits in the
main game: School01, School02, Gym, Swim, Club, Plain, Pajamas).
- "all" (default) writes every slot that exists, so the change is visible in every outfit.
- "current", an index 0 to 6, or an outfit name writes one outfit. If the bone's modifier is a single shared slot, it is first
  converted with `MakeCoordinateSpecific(count)`, which copies the shared values into all slots, and then only the chosen slot is
  changed. Undo restores the original array.
- `bone.get` reads one outfit at a time ("current" by default) and flags `perOutfit` when the bone has per-outfit data.

Execution: a coroutine. It first waits (at most 60 frames) until ABMX reports its baseline as known, so a bone added right
after a card load is not measured against the wrong pose. Then it plans and validates, captures the undo snapshot, applies
in place, pushes ONE undo entry, waits two frames and the end of the frame, and returns for each bone the values read back from
ABMX plus the live local scale of the transform. If applying throws, the snapshot is restored and the error propagates.

Undo snapshot: for each bone, whether it existed and a clone of its `CoordinateModifiers` array. Undo assigns the clone back,
or empties a modifier that did not exist before. The closure looks the modifier up by name again, so it survives ABMX
rebuilding its list.

Modifier lookup rule: ABMX can hold a legacy modifier with location Unknown for the same bone name. The code finds
modifiers by scanning for location up to BodyTop and only calls `GetOrAddModifier(name, BodyTop)` when none exists, so no
duplicate is created. Accessory-located modifiers (location 10 and up) are never edited, and "reset all" only touches body
modifiers.

## bone.reset

Exactly one of `names`, `group`, `all:true`. Clears every slot of the matching body modifiers in place (they are emptied, not
removed). One undo entry, only if something changed. The result lists the bones that really changed.

## bone.list

Arguments: `query` (every token must appear in name, label, effect or group), `group` (also "other" for modifiers outside the
catalog), `only_modified`, `limit` (1 to 100, default 25), `offset`. Rows carry `name` (pairs as `<id>_LR`), `label`, `group`,
`effect`, `scale` range, `maxLength`, `nativeDriven` ("body", "head" or "hand" when the vanilla sliders also drive the bone),
`vanilla` (which slider indexes, for example "chara.shape body 28,29"), and, when the Maker is ready, `modified` and `current`.
`nativeDriven` is derived from the baked sets in `VanillaBones.Pure.cs` (86 body, 59 head, 30 hand bones taken from the game's
`ShapeBodyInfoFemale`, `ShapeHeadInfoFemale` and `ShapeHandInfo`). ABMX still lets you modify such a bone, but the native
slider can overwrite or fight with it, so prefer the slider.

## history.list and history.undo

Backed by the shared `UndoStack` (50 entries). `history.list` returns `count`, `entries` (`id`, `label`, `ageSeconds`) newest first
and a message when empty. `history.undo {steps}` (1 to 50) undoes newest first and returns `undone`, `remaining`, and `failed`
when a closure threw. It stops at the first failure because the state after a failed undo is unknown; the failed entry is dropped
by the stack and older entries are left alone. An empty history is a normal result with a message. After undoing anything it waits
two frames so the effect is visible. The stack is cleared by `card.load`, `checkpoint.restore`, leaving the Maker and manual
character or outfit changes, so all undo steps in a plan must come before those. Undo skips values that were changed by hand
after the edit and reports them in `notes`.

## Checkpoints

Files: `<workspace>/checkpoints/<yyyyMMdd-HHmmss>-<slug>.png` (a numeric suffix on collision) and
`<workspace>/checkpoints/index.json`. The index is written to a temporary file and moved into place. Only entries that are in
the index are ever restored, deleted or pruned; other files in the folder are ignored. Index entry fields: `id` (never reused),
`name` (unique, case-insensitive, at most 60 characters, no control characters), `slug`, `file` (a bare .png name, validated),
`createdUtc`, `note` (at most 300), `bytes`, `sex`, `shapesHash`, `abmxHash`, `abmxCount`. A corrupt or hostile index (for example a
file name with a path) is renamed to `index.json.bad`, a warning is returned and an empty index is used. A checkpoint whose card
file has disappeared is listed with `fileExists:false`.

- `checkpoint.create {name?, note?}`: waits for ABMX to settle, computes the fingerprint, then saves through
  `CardIO.SaveFile` (the same code as `card.save`, so extended data blocks are written). Without a name it is called `cp<id>`.
  The limit is 20. When it is exceeded the oldest index entries are removed, their card files deleted, and they are listed
  in `pruned` with a message.
- `checkpoint.list`: newest first, with `limit`.
- `checkpoint.restore {name|id}`: requires `discard_unsaved=true` in the MCP tool because it replaces the live character. It loads through `CardIO.LoadFile`, which is the Maker load path (LoadFileLimited, change
  coordinate, Reload) so KKAPI and ExtensibleSaveFormat hooks run and plugin data such as ABMX comes back. It clears the undo
  history. It then waits up to 90 frames for ABMX's baseline and recomputes the fingerprint. `verified` is true when native
  shape values and the set of non-empty ABMX modifiers match what was saved, false with `differences` and a hint otherwise,
  and null for an index entry without a stored fingerprint.
- `checkpoint.delete {name|id}`: removes the card and the index entry; a missing file is tolerated (`fileDeleted:false`).

The fingerprint is an MD5 of the face and body shape arrays rounded to 4 decimals and a canonical text of every non-empty ABMX
modifier (name, location with Unknown folded into BodyTop, all outfit slots). Modifiers whose bone transform is not resolved
and whose location is below Accessory are left out, mirroring what ABMX writes into a card.

Important note on `card.load` and extended data. Loading a card into an already open Maker session restores ABMX data only
through the `LoadFileLimited` postfix that KKAPI installs, which then calls the controllers' `OnReload`. `CardIO.LoadFile` uses that
path, which is why `checkpoint.restore` and `card.load` are used instead of setting values directly. ABMX also honours the Maker's
Load window toggles (body, face, clothes): with a toggle off it can skip its data on load. That is the main reason `restore`
verifies instead of assuming. ABMX's own `OnCardBeingSaved` moves its internal "revert" backup when a card is saved, so
`checkpoint.create` and `card.save` have that small side effect.

## Errors

`BAD_ARGS` (arguments, unknown bones with suggestions, out-of-range values, bad selectors), `NOT_FOUND` (bone missing on the
skeleton, unknown checkpoint), `ALREADY_EXISTS` (checkpoint name), `UNSUPPORTED` (ABMX not installed, with a hint to use the
native sliders), `NOT_READY` (no controller or skeleton yet), `FORBIDDEN_PATH` (sandbox), plus the loader's own errors from
`CardIO.LoadFile` (bad card, sex mismatch).

## Runtime test plan

`tools/plans/bones.json` has the module name and a list of steps with `name`, `cmd`, `args`, `timeout` (seconds), `images`
(true when the step returns screenshots to keep) and `expect`. The `expect` object is a hint for the runner and the human: `ok`,
`error` (the code), `has` (keys that must be present, dotted paths allowed), `equals` (key and value) and `note`. It covers
status, catalog queries, absolute and relative edits with before and after captures at fixed views, per-outfit edits, invalid
names and ranges (including that a failed call changes nothing), history list and undo (all before any load or restore),
reset by group and all, the card save, change, card load round trip that proves ABMX data persists, and the checkpoint
create, duplicate, modify, list, restore, unknown, delete sequence. Run it on a fresh, disposable default character with only
one client driving the game.

## Assumptions and limits

- Every catalog bone exists on the stock female skeleton. Missing ones are reported at edit time, not at list time. The male
  body is not covered by the vanilla-driven sets.
- Which axis `scale [x,y,z]` acts on differs per bone (bone local axes); the tool warns and relies on captures.
- Length only has an effect on bones with a non-zero local position; the result says so when ABMX reports it cannot apply it.
- Finger bones are listed as driven by the hand sliders; whether the Maker really writes them is not confirmed.
- ABMX applies edits in its next LateUpdate; the two-frame wait is derived from that update order.
- Native shape sliders re-trigger ABMX's baseline measurement, so capture at least two frames after a slider change.
- The checkpoint limit and the per-call bone limit are fixed constants, not settings.
- The plugin is built against KKABMX 5.4. Other ABMX versions have not been compared.
