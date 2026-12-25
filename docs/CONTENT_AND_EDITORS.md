# Content, editors and distribution

## Game data editing is in the web admin

The old WinForms `Server` project was removed (ROADMAP P1-21). Game data is edited in the **web admin** of the headless
server (`ServerCore`). `ServerCore/WebAdmin/DbEditor.cs` opens its own **System-mode editor Session**, independent of the
Users-mode Session that `ServerLibrary/Envir/SEnvir.cs` creates for the simulation. Do not confuse the two.

| Change | Where | Shared roots |
| --- | --- | --- |
| Any SystemModel table (items, monsters, maps, NPCs, quests, crafting, events...) | content editor: `ServerCore/WebAdmin/DbEditor.cs`, `DbEditorEndpoints.cs`, `wwwroot/js/pages/db.js` (tables grouped into pages by `GROUPS`) | `LibraryCore/SystemModels` |
| Item editing with stats and user items | `ItemEndpoints.cs`, `js/pages/itemeditor.js` | ItemInfo, ItemInfoStat, UserItem |
| Map regions (cells) and the map picture | `MapViewEndpoints.cs`, `MapArt.cs`, `js/pages/mapview.js` | MapInfo, MapRegion |
| Accounts / characters / online players | `AccountEndpoints.cs`, `CharacterEndpoints.cs`, `PlayerEndpoints.cs` | ServerLibrary DBModels (Users.db) |
| Plugin actions | `PluginEndpoints.cs`, `js/pages/plugins.js`; see [PLUGINS](PLUGINS.md) | any |

Every field the editor knows (`DbEditor.Fields`) is editable; a new model property appears without extra UI work.
Reference fields use pickers (`/api/db/{table}/lookup`, with `unusedBy=Table.Field` to hide rows already used by that
field, as the old MovementInfo window's "Hide Used Sources / Destinations"). Rows can be added, inserted after a row
(user data references are shifted, as the old `SMain.InsertRowAfterFocusedObject` did), deleted with reference checks,
and exported / imported as JSON (`DbEditor.ExportJson` / `ImportJson`). Insertion shifts indices: do not assume
definition indices are stable after restructuring.

## How definitions reach runtime

Editor save → MirDB System.db (`POST /api/db/save`). With the world running, the save is applied to the running game
(`ServerCore/WebAdmin/HotReload.cs`, ROADMAP P1-24 and decision 12): changed fields, new rows (held back from clients that
do not have that data version yet), rebuilt spawns, NPCs, movements. Clients get the new data through the client data
package (`ClientDataEndpoints.cs`, P1-23): connected clients are told the new version and download only changed tables.
`api/sync/local` still copies System.db into a client folder; `GeneralPackets.GoodVersion` carries the system-database
version the client compares.

For remote **server** content upload use `api/sync/remote` (`SyncEndpoints.cs`, replaces SyncForm);
[NETWORKING](NETWORKING.md#separate-http-paths) owns the receiving endpoint. Uploading System.db there does not reload
live collections on the receiving server.

## Image tools and supporting binaries

* `LibraryEditor/Program.cs → LMain.cs`: opens a file argument, displays/edits libraries, converts legacy formats and writes through Mir3Library/save options. References RenderingCore, not LibraryCore's SystemModels.
* `ImageManager/Program.cs → IMain.cs`: batch converts WTL files and packs image folders into ZL, with independent format code. No project reference to RenderingCore; verify writer compatibility for modern containers.
* `Components`: bundled binary dependencies used by asset tooling; no source-level gameplay ownership.
* `Tools/convert_audio_to_ogg.cmd`: audio conversion. `Tools/RenderingCacheChecks` and `Tests/GroundLootChecks`: narrow verification programs, not content editors.

Use [RENDERING_AND_ASSETS](RENDERING_AND_ASSETS.md) for format and cache authority.

## Patching boundary

The patch is built by [LibraryCore/PatchBuilder.cs](../LibraryCore/PatchBuilder.cs) (used by `ServerCore --build-patch`, the web admin's client patch page and `PatchManager --build`): `PList.Bin` plus one gzipped copy per file, named with `\\` replaced by `-`. Files players must not get are left out (`PatchIgnore` in the same file; the build lists them, the web admin shows them under the last build): by default `Users.db`, database copies and backups (`*.db.*`, `*.bak`, `*.backup`, `*-backup`, `*.old`, `*.part`, `*.tmp`), logs (`*.log`, `Logs\\`, `Chat Logs.txt`), `Screenshots\\`, `*.ini` (each player's own settings), the launcher's `Version.bin` / `PList.Bin` / `Patch\\`, `Thumbs.db`, `.DS_Store`; more in a `PatchIgnore.txt` in the client folder, one rule a line as in .gitignore (`*.psd`, `Tools/`, `Data/Old/*.Zl`, `!Zircon.ini` to send one after all). It is read by [LibraryCore/PatchUpdater.cs](../LibraryCore/PatchUpdater.cs), the update used by the launcher.

The launcher ([Launcher/](../Launcher/), Avalonia, Windows / macOS / Linux, P3-1) only updates the client and starts the game (decisions 16 ① and 19 ①); the account signs in inside the client. `PatchUpdater` downloads `PList.Bin` (no cache), compares it with `Version.bin` and, for files not listed as current, their MD5; downloads changed `.gz` files into `Patch/`, unpacks each to `.part`, checks its MD5, then moves it in place; a file in use (the launcher's own files) is renamed to `.old` first and removed at the next start (`Version.bin.old` lists them), so no Patcher helper is needed. List entries outside the client folder are refused. Repair re-reads every file. A file an earlier update installed (it is in `Version.bin`) that the new `PList.Bin` no longer has is deleted (moved to `.old` when in use); files the patch never had (the player's own) are never touched, nor files of the kinds `PatchIgnore` leaves out by default (an older patch may have sent a `Zircon.ini`: it is the player's settings now), and when the new list drops more than half of the installed files (a patch built from the wrong folder) nothing is deleted.

Launcher command line: `Launcher --update [--repair] [--folder <client>] [--host <url>]` updates without a window (exit 0 ok, 1 failed, 2 arguments, 3 restart needed). Settings: `Launcher.ini` `[Patcher] Host / UseLogin / Username / Password`, `MacHost` / `LinuxHost` (the patch site for that system's client, empty uses Host), `[Launcher] ClientFileName` (empty: Zircon.exe on Windows, Zircon.app on macOS when present, else Zircon), `ClientFolder` (empty: the launcher's folder, or the folder holding the .app when the launcher runs inside a macOS app bundle), `PatchNotesUrl`, `CheckOnStart`. The patch list carries no file permissions: on Linux / macOS a replaced file keeps its mode and a new file that looks like a program (`PatchUpdater.LooksExecutable`: apphost without extension in the top folder, `.app/Contents/MacOS/*`, `.dylib`, `.so`, `.sh`) is made 755. Publish: `dotnet publish Launcher/Launcher.csproj -c Release -r osx-arm64|osx-x64|linux-x64|win-x64`. The list format is shared by `PatchBuilder.ReadList/WriteList`; `Launcher/PatchInformation.cs` is the old reader kept as a reference for T-PATCH.

Needs verification: deployment endpoints, external content/database files and operational publication procedures depend on installation configuration; no live publication was performed.
