# Third-party notices and attribution

KoikatuMakerMCP's own code is released under the MIT License (see `LICENSE`). It is a new implementation; **no source code from the
projects below has been copied**. They were studied for design and API facts, and some are referenced at build/run time.

| Project | License | How we relate to it |
|---|---|---|
| [great-majority/KoikatuMCP](https://github.com/great-majority/KoikatuMCP) | MIT | Inspiration for the "external .NET MCP server + game-side socket plugin" split and stdio/logging conventions. No code copied. |
| [great-majority/KKStudioSocket](https://github.com/great-majority/KKStudioSocket) | GPL-3.0 | Studied only (Studio-oriented WebSocket plugin). Nothing copied; our transport (raw loopback TCP + token) and dispatcher are written from scratch. |
| [IllusionMods/IllusionModdingAPI](https://github.com/IllusionMods/IllusionModdingAPI) (KKAPI) | LGPL-3.0 | Compile-time reference to the **installed** `KKAPI.dll` (not redistributed). |
| [ManlyMarco/ABMX](https://github.com/ManlyMarco/ABMX) (KKABMX) | LGPL-3.0 | Integrated through the installed `KKABMX.dll` (not redistributed). |
| [ManlyMarco/Illusion-Overlay-Mods](https://github.com/ManlyMarco/Illusion-Overlay-Mods) (KSOX/KCOX) | LGPL-3.0 | Integrated through the installed `KK_OverlayMods.dll` (not redistributed). |
| [IllusionMods/BepisPlugins](https://github.com/IllusionMods/BepisPlugins) (ExtensibleSaveFormat, Sideloader, Screencap, SliderUnlocker) | LGPL-3.0 | Referenced/queried at runtime from the installed DLLs (not redistributed). |
| [IllusionMods/KK_Plugins](https://github.com/IllusionMods/KK_Plugins) (MaterialEditor etc.) | GPL-3.0 | Accessed **only via reflection at runtime** from the installed plugin; no compile-time reference and no code copied, to keep our MIT licensing sound. |
| [BepInEx](https://github.com/BepInEx/BepInEx) / HarmonyX | LGPL-2.1 / MIT | Plugin framework (installed in the game; referenced at build time, not redistributed). |
| [ModelContextProtocol C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) | see package | NuGet dependency of the MCP server. |

Koikatsu / Illusion game assemblies and assets are proprietary and are **never** included in this repository; builds reference the user's own installation.
