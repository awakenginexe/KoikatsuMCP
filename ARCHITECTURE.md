# Architecture

```
MCP client (vision LLM) --stdio--> KoikatuMakerMCP.Server (net8) --NDJSON/loopback TCP--> KoikatuMakerMCP.Plugin (net35, inside Koikatu.exe)
```

## Why this shape
- The game runs Unity 5.6 / Mono 2.0 (net35). The MCP SDK needs modern .NET, so the MCP server is a separate process and the plugin is a thin,
  dependency-free command host. Model-facing text (tool descriptions, parameter metadata) lives in the server, where it can change without a game restart.
- Raw TCP + NDJSON instead of WebSocket/HTTP: nothing for a browser or another local process to speak by accident; the first line must be `hello{token}`.
  The token and port are written to `BepInEx\KoikatuMakerMCP\endpoint.json` and regenerated every launch.

## Plugin
- `Net/LineServer`: accepts loopback clients, authenticates, reads lines on a network thread, never touches Unity APIs.
- `Core/Dispatcher`: all commands run one at a time on the Unity main thread (a handler returns a result object or an `IEnumerator` coroutine).
  Watchdog timeout, queue cap, cancel, precondition gate (`requiresMaker`). Error codes in `Core/ErrorCodes`.
- `Core/PathPolicy` + `Core/Sandbox`: the only way client paths reach the disk (trust boundary).
- `Core/UndoStack`: bounded LIFO of inverse actions; modules push one entry per call.
- `Maker/*`: command modules. `Modules.RegisterAll` wires them. Unity-free logic is in `*.Pure.cs` files so the xUnit project can compile and test it.
  - Lifecycle/Capture/CameraRig/CardIO (core), `Params/` (data-driven from `data/params.json`), `Bones/` (ABMX, history, checkpoints),
    `Assets/` (catalog from `Manager.Character.chaListCtrl`, stable ids, thumbnails, apply, dependencies), `Textures/` + `Workspace/` (overlays, materials, painting tasks).
- Third-party plugins are reached by compile-time reference only when LGPL (KKAPI, ABMX, ExtensibleSaveFormat); GPL ones (MaterialEditor) by reflection.

## Server
- `PluginSession`: endpoint discovery, auth, request/response, reconnect, timeouts; converts `images:[{mime,b64,label}]` to native MCP image blocks.
- `Tools/*`: `[McpServerTool]` methods, one per model-facing capability, batching where it saves round trips; `param_list` is served locally from the embedded catalogue.

## Key design decisions
- **Collaborative editing.** Each MCP connection attaches its own `LiveEdits` observer to requests. On the Unity thread, `sys.info` or entering Maker records preconditions. Reads always use live game objects. Writes compare the relevant keys or module state immediately before mutation. A new connection must observe again. Only write preconditions are retained. No background scan of properties runs.
- **Context lifetime.** `MakerGate` tracks object and coordinate changes. KKAPI's limited-load event catches same-object card loads, including partial loads. The native coordinate file callback invalidates same-slot imports. These events invalidate history. MaterialEditor originals are keyed by asset, target, slot, material and property. Applied custom PNGs expire on replacement.
- **Limits.** Asset scopes can reject unrelated changes in the same group. Stored MaterialEditor values and overlay identities are checked without decoding pixels. In-place pixel writes, private mod state, concurrent edits during loading, and camera gestures have no general conflict guarantee. One-shot diagnostic CLI commands bypass MCP observation. Keep them in disposable sessions.
- **Framing is metric, not bounds-based.** Skinned mesh bounds are a fixed 2 m cube in this game; the camera is placed from baked-mesh landmarks with fixed visible heights per focus, so height/size edits stay visible.
- **Stable asset ids.** Zipmod runtime ids (>= 100000000) change per launch; the durable id is guid + category + slot, resolved via Sideloader's UniversalAutoResolver.
- **Validate whole call, then apply.** `chara_set`/`bone_set` fail atomically with a message naming the bad key and range; each call is one undo step.
- **Native outfits.** `OutfitCommands` changes Maker's coordinate dropdown, reads the live slot from `nowCoordinate`, and commits with `AssignCoordinate`. File operations use `ChaFileCoordinate.SaveFile/LoadFile` so KKAPI and Sideloader can handle plugin data. A final Harmony prefix restores the sandboxed temporary path if BrowserFolders redirects it. Only the thread and instance inside the MCP save qualify. Export validates the native file before a non-overwriting move.
- **Preview.** `PreviewCommands` drives the live Maker menus and sliders. `HairTransforms` applies native part fields relative to the loaded Unity root. The stock loader ignores these fields. A Harmony postfix on `ChaControl.ChangeShakeHair` runs after each native part load, including low-poly gameplay. The unmodified basis lives on the affected Unity object so characters do not share state and repeated calls do not accumulate offsets. Default parts are left alone. The plugin does not run in Studio.
- **Read back after write.** Game `Change*` wrappers fall back silently on bad ids; the plugin re-reads the value and reports it.
- **Human-assisted painting.** The AI exports original texture + UV map into a task folder with instructions; the user paints; the AI imports, previews, reports. Originals are never overwritten.
- **The Maker UI follows MCP edits.** After a write the plugin sets `CustomBase.updateCustomUI` and raises ABMX `NewDataLoaded` (`Maker/MakerUi.cs`), so the sliders never hold a stale value that a later manual drag could write back. Undo records what it wrote and skips any value the user changed afterwards, reporting it in `notes` (`Core/UndoStack.cs`). `probe.ui` reads the widgets to verify this.
- **The server speaks tool names, the plugin speaks commands.** Plugin hints name dotted commands (`chara.set`); the server rewrites sentences in results and errors to the real tool names (`ToolNames.cs`) and sends a short primer as MCP server instructions (`Instructions.cs`). Model-facing descriptions live in the server.
- **Missing mods degrade, they do not crash.** Every optional mod (ABMX, KSOX/KCOX, MaterialEditor, SliderUnlocker, Sideloader, MoreAccessories) is checked before use and answers with a clear UNSUPPORTED/BAD_ARGS message and hint. `KKMCP_SIMULATE_MISSING=abmx,ksox,...` (`Core/SimulatedMissing.cs`, `rt_run.ps1 -SimulateMissing`) lets the plugin act as if a mod were absent for tests; the mod stays loaded.

## Further reading

- [Module reference](docs/modules/): command contracts and limits for parameters, bones and history, assets and textures.
- [Maker character parameters](docs/reference/maker-parameters.md): the game's parameter model, used to generate `data/params.json`.
- [Technical notes](docs/technical-notes.md): game and runtime behaviour that shaped the implementation.
- [Testing](docs/testing.md): automated tests, runtime plans and coverage limits.
