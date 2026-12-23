# Content, editors and distribution

## Game data editing is in the web admin

The old DevExpress `Server` project was removed (ROADMAP P1-21). Game data is edited in the **web admin** of the headless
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

`PatchManager/PMain.cs` produces `PList.Bin`, gzipped payloads and uploads. `PatchManager/PatchInformation.cs` computes MD5 checksums and writes file metadata. `Launcher/LMain.cs` consumes the list, compares/downloads payloads, maintains Version.bin and launches Zircon.exe. Both use path flattening (`\\` replaced by `-`) for compressed web filenames.

`Launcher/PatchInformation.cs` reads the binary metadata in the writer's order; change these paired definitions together. Check gzip, filename handling and hash/length semantics at both ends before altering the manifest. Project/source references are listed in [PROJECT_MAP](PROJECT_MAP.md).

`Patcher/Program.cs` stores two command-line arguments. `Patcher/PMain.cs` waits for the launcher to exit, replaces the destination with the supplied temporary file, then starts it. It is a launcher-update helper, not the game-data patch generator.

Needs verification: deployment endpoints, external content/database files and operational publication procedures depend on installation configuration; no live publication was performed.
