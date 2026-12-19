# Testing

KoikatuMakerMCP has three layers of tests. Only the first runs without the game.

| Layer | What it covers | Needs the game |
| --- | --- | --- |
| Offline tests | JSON, path policy, dispatcher, loopback transport, MCP tools over stdio against a fake plugin, parameter registry, bones, history, assets, textures | No |
| Live tests | The real MCP server against a running game with a disposable character | Yes |
| Runtime plans | Step-by-step command plans driven through the diagnostic CLI | Yes |

## Offline tests

```powershell
dotnet test tests\KoikatuMakerMCP.Tests -c Release
```

The test project compiles the Unity-free plugin sources (`*.Pure.cs`, JSON, wire protocol, commands, path policy, sandbox, dispatcher and line server) directly, so it does not need game assemblies. The two live tests are reported as skipped unless their environment flags are set.

`python -I tools/gen_params.py --check` verifies that `data/params.json` matches its sources.

## Live tests

Live tests drive a real game. Run them only against a game process you started for testing, in a Maker session whose character you can discard. They can replace the live character, and the restart test kills and relaunches the game.

| Variable | Purpose |
| --- | --- |
| `KOIKATU_DIR` | Game folder containing `Koikatu.exe` |
| `KKMCP_LIVE=1` | Enables `Real_server_drives_the_real_game`: tool list, status, capture, edit, undo, save, overwrite and path refusals |
| `KKMCP_LIVE_RESTART=1` | Enables `Session_survives_a_game_restart_and_drives_maker_open_close`: kills the game, checks the error, relaunches and reconnects in the same MCP session |
| `KKMCP_GAME_PID` | PID of the disposable game process the tests may act on |
| `KKMCP_PID_FILE` | Path where the restart test writes the PID of the relaunched game |
| `KKMCP_HAIR_CARD` | Optional workspace-relative card with saved hair offsets, checked after the restart |

Run one live test at a time against a prebuilt test assembly:

```powershell
dotnet vstest tests\KoikatuMakerMCP.Tests\bin\Release\net8.0\KoikatuMakerMCP.Tests.dll --Tests:Real_server_drives_the_real_game
```

`tests/live_maker.py` is a longer regression for textures, preview, hair placement, grouped asset changes and all seven outfit slots. It needs Python 3 with Pillow, the published server and a disposable female Maker:

```powershell
$env:KOIKATU_DIR = 'C:\path\to\Koikatsu'
$env:KKMCP_GAME_PID = '<PID of the disposable game>'
$env:KKMCP_TEST_CARD = 'fixtures/outfit-test.png'   # workspace-relative; provide your own card
$env:KKMCP_DIRECT_TOP_ID = '<guid>:<slot>'          # a top whose main texture is a direct Texture2D
python -X utf8 tests/live_maker.py artifacts\stage\server\KoikatuMakerMCP.Server.dll --disposable-maker
```

## Runtime plans

`tools/plans/*.json` are ordered command lists with an `expect` note per step. `tools/rt_run.ps1` deploys the plugin, starts the game, enters Maker, runs the plans in one launch, writes each reply under `artifacts\runtime` with a `summary.md`, and stops the game process it started. The game must be closed before you start it.

```powershell
pwsh -NoProfile -Command "& ./tools/rt_run.ps1 -Plans tools/plans/core.json,tools/plans/params.json -Sex female"
```

- `-SimulateMissing abmx,ksox,kcox,materialeditor,sliderunlocker,sideloader,moreaccessories` makes the plugin behave as if those mods were absent. The mods stay loaded.
- `-KeepGame` leaves the game running so you can run the live tests against it afterwards.
- Some steps use example zipmod item ids. If a mod is not installed, the step reports `NOT_FOUND`; substitute an item from an `asset.search` result.
- `tools/plans/calibrate.json` measures slider effects. Run it on a fresh default character; see [Character parameters](modules/params.md#calibration).

`rt_run.ps1` and `deploy.ps1` copy the plugin into `BepInEx\plugins\KoikatuMakerMCP\` and back up the small configuration files the game rewrites into `artifacts\backups`. They never touch `UserData\chara` or other mods. Use a separate test installation if you want to keep your main game untouched.

## Coverage and known gaps

Runtime checks have covered both female and male characters in Chara Maker: every tool area, card save and load round trips (parameters, ABMX, assets, overlays and texture replacements), undo and checkpoints, Maker UI synchronisation, collaborative editing with manual changes between MCP edits, simulated missing mods, and restart recovery of the MCP session.

Not covered:

- Mod assemblies physically absent (only simulated).
- Mod setups and game builds other than the reference configuration listed in the README.
- Maker lifecycle edge cases such as leaving Maker while a card is loading, or two MCP clients editing at once.
- Widget-level checks of panels other than the shape sliders and ABMX panels.
- Third-party overlay dialogs, concurrent camera manipulation and in-place texture edits by other tools.
- CharaStudio and third-party character loaders.
