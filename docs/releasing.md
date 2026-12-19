# Releasing

The plugin compiles against assemblies from an installed copy of the game, which cannot be redistributed or downloaded in CI. Release packages are therefore built locally, attached to a draft release, and verified and published by the `Publish release` workflow when the version tag is pushed.

The `CI` workflow runs on every push to `main`, on pull requests and on demand. It builds the server, client, CLI and test project, runs the offline tests (including the Unity-free plugin sources), checks version consistency and the generated parameter registry, and publishes the server with the release settings to check it for debug files and local paths. It does not build the plugin DLL.

1. Update `<Version>` in `Directory.Build.props`, the server version in `src/KoikatuMakerMCP.Server/Program.cs` and the client name in `src/KoikatuMakerMCP.Server/PluginSession.cs`, the plugin version constant in `src/KoikatuMakerMCP.Plugin/Plugin.cs`, and add a heading for the version at the top of `CHANGELOG.md`. `python -I tools\check_version.py` confirms they agree. Commit to `main`, push, and wait for `CI` to pass.
2. Build and test from a clean checkout of that commit:

   ```powershell
   $env:KOIKATU_DIR = 'C:\path\to\Koikatsu'
   dotnet test tests\KoikatuMakerMCP.Tests -c Release
   python -I tools\check_version.py --tag v<version>
   python -I tools\gen_params.py --check
   powershell -File tools\package.ps1
   ```

   `artifacts\` now contains `KoikatuMakerMCP-<version>.zip` and `KoikatuMakerMCP-<version>.zip.sha256`.
3. Create a **draft** release for tag `v<version>` that targets the full commit SHA from step 1, and attach exactly those two files.
4. Create and push the annotated tag:

   ```powershell
   git tag -a v<version> -m "KoikatuMakerMCP v<version>"
   git push origin v<version>
   ```

5. The workflow checks that the tag matches the version in the source, that the draft targets the tag's commit, that the checksum matches, that the ZIP contains the required files and only the expected ones, that the packaged server and plugin carry the tag's version, and that nothing in it is a debug symbol, game data or contains a local user path. It then publishes the release as latest. If a check fails, the log names the problem; fix the draft and re-run the workflow.

Version tags must be stable semantic versions (`vMAJOR.MINOR.PATCH`). The workflow runs only when a tag is created, not when one is moved.
