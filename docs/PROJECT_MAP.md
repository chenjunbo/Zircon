# Project map

Authority: `Zircon Server.sln`, each named project's `.csproj`, and its `Program.cs` where executable. Main projects target .NET 10; Windows applications/rendering/plugin contracts use `net10.0-windows8.0`, while LibraryCore, ServerLibrary and ServerCore use `net10.0`.

## Direct project dependencies

Arrow means **references**, not data flow. These are the actual `ProjectReference` edges:

```text
Client ----------> LibraryCore, RenderingCore
Server ----------> LibraryCore, ServerLibrary, PluginCore, RenderingCore
ServerCore ------> LibraryCore, ServerLibrary
ServerLibrary ---> LibraryCore
PluginCore ------> LibraryCore
PluginStandalone -> PluginCore
LibraryEditor ---> RenderingCore
PatchManager ----> LibraryCore
RenderingCacheChecks -> RenderingCore
LabelRenderingChecks -> Client
ItemPacketChecks -> ServerLibrary
Launcher -> LibraryCore (PatchUpdater, ConfigReader)
LibraryCore, RenderingCore, ImageManager: no ProjectReference
```

GroundLootChecks similarly links selected client source files. Package/binary references remain separate from this graph.

## Projects and entry points

| Project / output | Responsibilities and first files | Direct consumers |
| --- | --- | --- |
| LibraryCore / library | `LibraryCore/Globals.cs` transfer structures and registries; `SystemModels` definitions; `Network`; `MirDB`; `Enum.cs`, `Stat.cs`, `FrameSet.cs`, `ConfigReader.cs` | Client, ServerCore, ServerLibrary, PluginCore, PluginStandalone, PatchManager |
| ServerLibrary / library | `Envir/SEnvir.cs`, `SConnection.cs`; `Models` simulation, `Models/Magics`, `Models/Monsters`; `DBModels`; configuration/commands/events | ServerCore |
| ServerCore / Exe | `Program.Main` loads configuration/encryption, starts SEnvir and the web admin (`WebAdmin/`, `wwwroot/`: dashboard, accounts, content editor, map view, settings, patches, plugins), handles console cancellation; replaced the removed WinForms `Server` project (ROADMAP P1-21) | Console host, any OS |
| Client / WinExe (`Zircon`) | `Program.Main → TargetForm`, graphics initialization/message loop; `Envir`, `Models`, `Scenes`, `Controls`, `UserModels`; `Platform/` (P4-1): platform-independent input types (`MirKeys`… aliased as `Keys`, `MouseEventArgs`…), `IGameWindow` / `PlatformServices`, `MirText`, `UiTimer`; WinForms is converted only in `TargetForm`, `DXTextBox` and `Platform/WinFormsInput.cs` | Player application |
| RenderingCore / library | `Rendering/IRenderingPipeline.cs`, `RenderingPipelineManager.cs`, backend directories; `Library/MirLibrary.cs`, `LibraryFormat` | Client, LibraryEditor, RenderingCacheChecks |
| LibraryEditor / WinExe | `Program.Main → LMain`; `Mir3Library.cs`, legacy readers, conversion/save option dialogs | Asset editor |
| ImageManager / WinExe | `Program.Main → IMain`; batch WTL conversion and image-folder packing | Independent conversion application |
| PluginCore / library | `IServerPlugin`, `PluginLoader` (no UI, net10.0; P3-5) | ServerCore, PluginStandalone |
| PluginStandalone / Exe | `Program.Main`: `list` / `run` plugin actions on a System.db from the command line | Plugin host |
| Launcher / Avalonia app (net10.0, any OS) | `Program.Main → App → MainWindow`, or `--update` without a window; update by `LibraryCore/PatchUpdater.cs`, then start the game | Distribution application; replaces its own files by renaming (no Patcher) |
| PatchManager / WinExe | `Program.Main → PMain`; patch manifest/checksum generation and upload | Creates files consumed by Launcher |

`ServerLibrary` source uses `Server.*` namespaces, not `ServerLibrary.*`. RenderingCore's public source uses `Shared.Rendering` / `Shared.Envir`.

## Supporting folders and checks

* `Components`: ManagedSquish/native Squish/SlimDX binaries; no project file. Inspect actual assembly references before changing an asset codec dependency.
* `Tools/RenderingCacheChecks/RenderingCacheChecks.csproj`: standalone graphics/cache check executable, outside the main solution's project list.
* `Tools/LabelRenderingChecks/LabelRenderingChecks.csproj`: Windows executable referencing Client; `Program.Main` initializes client controls and a rendering session for label checks. It is outside the main solution.
* `Tests/GroundLootChecks/GroundLootChecks.csproj`: standalone linked-source checks for ground loot/render helpers; its README describes execution/scope.
* `Tests/ItemPacketChecks/ItemPacketChecks.csproj`: standalone item transaction checks using ServerLibrary and disposable MirDB data; its README describes execution/scope.
* `Tools/convert_audio_to_ogg.cmd`: audio conversion utility.
* `SharedRendering` is not a project in the current solution/reference graph. Start graphics work in RenderingCore; do not select a similarly named output directory as authority.
* `ServerLibrary.Tests`, `BuildChecks`, `.build`, `tmp`, `artifacts` are not additional projects in the main solution. Temporary/generated content is not a canonical runtime extension point.

Needs verification: a full clean build and external native dependency availability were not tested for this documentation-only change. Inspect project-specific output paths before building: several configurations write outside the source tree.
