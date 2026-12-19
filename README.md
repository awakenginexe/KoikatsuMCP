# KoikatuMakerMCP

KoikatuMakerMCP connects an AI assistant to **Koikatsu Chara Maker** through the [Model Context Protocol](https://modelcontextprotocol.io/) (MCP). The assistant can look at the character, adjust sliders, change hairstyles, outfits and accessories, edit textures and save a character card when you ask. You watch the edits happen in your own Maker window and can take over at any time.

It has two parts:

- a **BepInEx plugin** that runs inside the game and executes commands on the live Maker character, and
- an **MCP server** (a .NET 8 console program) that your AI app starts and talks to over stdio.

The two talk over a loopback-only TCP connection protected by a per-launch token.

## Features

- **Live collaboration.** Work in an open Maker with unsaved changes. Every MCP write checks for newer manual edits and reports a conflict instead of overwriting them.
- **Screenshots.** Native captures with fixed metric framing, views, grids and transparent backgrounds, returned to the assistant as images.
- **Character parameters.** A catalogue of 195 face, body, skin, eye and makeup parameters with descriptions and measured slider effects. Batched, validated edits, each one undo step.
- **Bones.** Advanced Bonemod (ABMX) scale, length, position and rotation edits, per outfit or for all outfits.
- **Hair, clothes and accessories.** Search vanilla and zipmod items, browse numbered contact sheets, apply items with colours, move accessories, place hair and manage all seven outfit slots.
- **Textures.** Skin and clothing overlays, MaterialEditor texture replacement and material properties, plus a painting workspace that exports originals and UV maps for you to paint on.
- **History.** Undo that preserves later manual edits, and named checkpoints.
- **Mod dependencies.** Lists the mods a character or card uses and which are missing.
- **Graceful degradation.** Optional mods that are missing produce clear messages instead of crashes.

## Requirements

- Windows with the main Koikatsu game (`Koikatu.exe`) and Chara Maker. CharaStudio and Koikatsu Sunshine are not supported.
- [BepInEx 5](https://github.com/BepInEx/BepInEx), [KKAPI / ModdingAPI](https://github.com/IllusionMods/IllusionModdingAPI) and ExtensibleSaveFormat from [BepisPlugins](https://github.com/IllusionMods/BepisPlugins). The easiest way to get these is [HF Patch for Koikatsu](https://github.com/ManlyMarco/KK-HF_Patch).
- The [Microsoft .NET 8 Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64) for the MCP server.
- An AI app that can launch a **local MCP server** on the same PC, for example Claude Desktop, Claude Code or Codex. Use a vision-capable model if you want the assistant to look at screenshots.

Optional mods unlock more tools: Advanced Bonemod (bones), SliderUnlocker (extended slider range), Sideloader (zipmod items), MoreAccessories (more than 20 accessory slots), Skin and Clothes Overlay Mods (overlays) and MaterialEditor (texture replacement and material properties).

### Supported environment

The plugin is built against and tested with:

| Component | Version |
| --- | --- |
| Koikatu (HF Patch 3.36) | Unity 5.6.2 |
| BepInEx | 5.4.23 |
| KKAPI | 1.45 |
| BepisPlugins (ExtensibleSaveFormat, Sideloader, SliderUnlocker) | 21.1 |
| KKABMX | 5.4 |
| MaterialEditor | 3.13 |
| Overlay Mods (KSOX/KCOX) | 7.0 |
| MoreAccessories | 2.0 |

Other versions may work but have not been tested. See [Testing](docs/testing.md) for coverage limits.

## Installation

### Download a release

1. Open the [Releases](https://github.com/awakenginexe/KoikatsuMCP/releases) page and download `KoikatuMakerMCP-<version>.zip` and its `.sha256` file from **Assets**.
2. Optionally verify the download in PowerShell; the hash must match the first word of the `.sha256` file:

   ```powershell
   (Get-FileHash .\KoikatuMakerMCP-0.3.0.zip -Algorithm SHA256).Hash
   ```

3. Extract the ZIP to a folder you plan to keep, for example `C:\Tools\KoikatuMakerMCP`. It contains a `plugin` folder and a `server` folder.

### Install the plugin

1. Save your work and close the game.
2. In the game folder (the one containing `Koikatu.exe`), create `BepInEx\plugins\KoikatuMakerMCP\`.
3. Copy `plugin\KoikatuMakerMCP.dll` from the extracted ZIP into that folder. Back up an older copy first if you are upgrading.

Always use the plugin and server from the same release.

### Configure your MCP client

Add a local MCP server named `koikatu-maker`:

| Setting | Value |
| --- | --- |
| Command | `dotnet` |
| Argument | Full path to `server\KoikatuMakerMCP.Server.dll` in the extracted folder |
| Environment variable | `KOIKATU_DIR` = the game folder containing `Koikatu.exe` |

Keep the whole `server` folder together. Restart your AI app after changing its settings.

**JSON configuration** (Claude Desktop `claude_desktop_config.json`, Claude Code `.mcp.json` and similar). Merge this entry into your existing `mcpServers`; see also [.mcp.json.example](.mcp.json.example):

```json
{
  "mcpServers": {
    "koikatu-maker": {
      "command": "dotnet",
      "args": ["C:/Tools/KoikatuMakerMCP/server/KoikatuMakerMCP.Server.dll"],
      "env": { "KOIKATU_DIR": "C:/Games/Koikatsu" }
    }
  }
}
```

**Codex** (`~/.codex/config.toml`):

```toml
[mcp_servers.koikatu-maker]
command = "dotnet"
args = ["C:/Tools/KoikatuMakerMCP/server/KoikatuMakerMCP.Server.dll"]

[mcp_servers.koikatu-maker.env]
KOIKATU_DIR = "C:/Games/Koikatsu"
```

Replace both example paths with your own.

### Let an AI agent install it

If you use a coding agent that can run commands and edit files on your PC, you can paste this prompt instead of following the steps above:

```text
Install KoikatuMakerMCP for my existing Koikatsu installation on this Windows PC.
Use the README and releases at https://github.com/awakenginexe/KoikatsuMCP.

1. Find the game folder that contains Koikatu.exe and BepInEx. If there is more than one, ask me which one to use. Check for BepInEx 5, KKAPI, ExtensibleSaveFormat, Sideloader and the .NET 8 runtime (Microsoft.NETCore.App 8.0). If something is missing, tell me what and link its official download.
2. Download the versioned release ZIP, or use the ZIP I give you, and check its SHA-256 against the release checksum.
3. Extract it to a stable folder. With the game closed, copy plugin/KoikatuMakerMCP.dll into BepInEx/plugins/KoikatuMakerMCP/ in the game folder. If the game is running, let me close it. Back up an existing plugin DLL before replacing it. Do not touch my cards, mods or saves.
4. Add a local MCP server entry named koikatu-maker to my AI client: command dotnet, the absolute path to server/KoikatuMakerMCP.Server.dll as the only argument, and KOIKATU_DIR set to the absolute game folder. Keep the server folder intact and preserve my other MCP entries. Ask which client to configure if you cannot tell.
5. Tell me what you installed and changed. Then have me restart the AI app, start Koikatsu and enter Chara Maker, and call maker_status as a read-only check.
```

## Usage

Start the game, open Chara Maker from the main menu and wait for the character to appear. Then ask your assistant:

> Use KoikatuMakerMCP to check whether Chara Maker is ready. If it is, take a screenshot of my current character and describe what you see. Leave the character and game as they are.

Once that works, try a small edit:

> Change just the tie colour to match the hair. Show me the result and wait before saving.

More examples:

> Make the eyes slightly larger and the face a little narrower, then show me a front and a side view.

> Find a few short twin-tail hairstyles, show them as a contact sheet and apply the one I pick.

> Copy the casual outfit into the club slot and change its shoes to sneakers.

> Save this character as `cards/my-character.png` in the workspace.

### Editing together in an open Maker

You can edit by hand and through the assistant in the same session without saving and reloading.

1. Start the game, enter Chara Maker and load or create a character. No save is needed before the assistant joins.
2. At the start of each request the assistant calls `maker_status`, which reports the game process, whether Maker is ready, and the active character, outfit slot and context revision.
3. The assistant reads current values (`chara_get`, `asset_worn`, `bone_get`, `capture` and others) before editing and makes small edits it can check.
4. If you changed a value after the assistant last read it, its write fails with `CONFLICT` and nothing changes. The assistant should read again and ask you how to proceed rather than retry blindly.

For example, after you adjust the head width by hand, a request to change only the eye height (`{"values":{"face.eye.height":0.55}}`) keeps your new width. If you had changed the eye height yourself, that write is blocked.

Undo keeps newer manual edits where it can and reports anything it skipped in `notes`. Undoing an item or outfit change may skip the whole step if you edited that group afterwards. Loading another character or switching outfits by hand clears the undo history.

`maker_close`, `card_load` and checkpoint restore replace or discard the live session, so they require `discard_unsaved=true`; an assistant should only pass it with your explicit permission. `card_save` writes only when asked. The tools never close or restart the game.

### Working with outfits, hair and textures

- `outfit` lists, switches, copies, exports and loads the seven native outfit slots: School01 (0), School02 (1), Gym (2), Swim (3), Club (4), Plain (5, casual) and Pajamas (6). Copy and load replace the destination; switching slots clears undo, so create a checkpoint first.
- `asset_batch` applies up to 32 item and colour changes in order as one undo step, for example `{"items":[{"target":"socks","id":"vanilla:3","colors":["#CAD9F0"]},{"target":"shoes_outdoor","id":"vanilla:1"}]}`.
- `hair_transform` moves, rotates and scales supported hair roots. The offsets are stored in the card; keep the plugin enabled so they are applied in Maker and in the main game.
- `preview` sets expressions, gaze, poses and paused animation for screenshots. These settings are not saved.
- `texture_import` with `dry_run=true` checks a PNG against the target's size rule and required mod without changing the character.

Workspace-relative paths such as `outfits/example.png` are resolved inside the workspace folder.

## Tool reference

| Area | Tools |
| --- | --- |
| Lifecycle and cards | `maker_status`, `maker_open`, `maker_close`, `card_load`, `card_save`, `plugin_log` |
| Visual loop | `capture`, `camera`, `preview` |
| Parameters | `param_list`, `chara_get`, `chara_set`, `chara_reset`, `shape_raw` |
| Bones and history | `bone_list`, `bone_get`, `bone_set`, `undo`, `checkpoint` |
| Assets | `asset_search`, `asset_sheet`, `asset_worn`, `asset_apply`, `asset_batch`, `outfit`, `hair_transform`, `accessory_set`, `deps`, `catalog_refresh` |
| Textures | `workspace_info`, `paint_task`, `texture_targets`, `texture_export`, `texture_import`, `material` |

Each tool's description, as reported to the MCP client, documents its arguments. Contributor-level contracts are in [docs/modules](docs/modules/).

## Configuration

**MCP server** (environment variables in the MCP client entry):

| Variable | Default | Purpose |
| --- | --- | --- |
| `KOIKATU_DIR` | none (required) | Game folder; the server finds the running plugin through `BepInEx\KoikatuMakerMCP\endpoint.json` |
| `KKMCP_LOG_DIR` | `logs` next to the server DLL | Server log folder. The server never writes logs to stdout |
| `KKMCP_ENDPOINT_FILE` | none | Explicit path to `endpoint.json`, overriding `KOIKATU_DIR` for discovery |

**Plugin** (`BepInEx\config\koikatu.makermcp.cfg`, created on first launch, also editable in the BepInEx configuration manager):

| Setting | Default | Purpose |
| --- | --- | --- |
| `Server.Enabled` | `true` | Start the local endpoint |
| `Server.Port` | `17760` | Preferred loopback port; the next free port is used if it is taken |
| `Server.RunInBackground` | `true` | Keep processing commands while the game window is not focused |
| `Files.WorkspaceDir` | empty | Folder for screenshots, exports, painting tasks and saved cards. Empty means `KoikatuMakerMCP_Workspace` on your Desktop |

## Security

- The plugin listens on `127.0.0.1` only. Each game launch generates a new random token, written with the port to `BepInEx\KoikatuMakerMCP\endpoint.json`; a client must present it on its first line.
- There is no shell access, no code execution and no arbitrary file access. All paths go through the plugin's path policy: writes only inside the workspace folder, reads only from the workspace and the game's `UserData`. Path traversal, device paths and unexpected file types are rejected, and existing files are not overwritten unless a tool call explicitly asks for it.
- The plugin never modifies game or mod assets. Textures reach a character only through the mods that store them in the card.
- Item, mod and material names come from installed mods and are passed to the assistant as untrusted data.
- The diagnostic CLI (`kkmcp`) talks to the plugin directly and bypasses the MCP conflict checks. Use it only with disposable sessions.

Anyone who can run programs as your user can read the token and drive the game, so treat the endpoint like any other local automation interface.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| The AI app does not show the tools | Run `dotnet --list-runtimes` and look for `Microsoft.NETCore.App 8.0.x`. Check the DLL path in the MCP entry and restart the AI app. |
| "No running Koikatsu with the KoikatuMakerMCP plugin was found" | Start the game after copying the DLL. Check that `KOIKATU_DIR` is the folder containing `Koikatu.exe` and the DLL is in `BepInEx\plugins\KoikatuMakerMCP\`. |
| Connected but Maker is not ready | Enter Chara Maker from the main menu and wait for the character to appear, then ask the assistant to check again. |
| A tool reports a missing mod | Install the mod named in the message. Bones need ABMX; overlays and some texture edits need the overlay mods or MaterialEditor. |
| New zipmods do not appear | Sideloader loads mods only at startup. Restart the game, then run `catalog_refresh`. |
| `CONFLICT` | Something changed since the assistant last read it. Let it read again before editing. |
| Anything else | Ask the assistant to call `plugin_log`, or read the server log in `server\logs`. |

## Building from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and an installed copy of Koikatsu. The plugin build references the game's own assemblies and the installed BepInEx, KKAPI, ExtensibleSaveFormat and KKABMX DLLs. Nothing from the game is copied into the build output or the repository.

```powershell
$env:KOIKATU_DIR = 'C:\path\to\Koikatsu'
dotnet test tests\KoikatuMakerMCP.Tests -c Release
powershell -File tools\package.ps1
```

Instead of the environment variable you can create a git-ignored `local.props` next to `Directory.Build.props`:

```xml
<Project><PropertyGroup><KoikatuDir>C:\path\to\Koikatsu</KoikatuDir></PropertyGroup></Project>
```

`tools\package.ps1` writes `artifacts\KoikatuMakerMCP-<version>.zip` and its `.sha256` file. The offline tests do not need the game. With the game closed, `powershell -File tools\deploy.ps1` builds the plugin and copies it into the game.

See [ARCHITECTURE.md](ARCHITECTURE.md) for the design and [docs/testing.md](docs/testing.md) for live tests. Release steps are in [docs/releasing.md](docs/releasing.md).

## License and attribution

KoikatuMakerMCP is released under the [MIT License](LICENSE). It is an independent implementation; [NOTICE.md](NOTICE.md) lists the projects it builds on or interoperates with and their licenses. Koikatsu, its assemblies and its assets are proprietary to their owners and are not included in this repository or its releases. Mods are used only from your own installation.

See [CHANGELOG.md](CHANGELOG.md) for release history.
