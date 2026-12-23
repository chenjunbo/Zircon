# Editor plugins

ROADMAP P3-5 replaced the old WinForms plugin interface (ribbon menus, WinForms forms, grid buttons) with one that has no
user interface, so plugins work with the headless server on any OS. **Old plugins (`AbstractStart<T>`, `IPluginForm`,
`SetupMenu`, `IPluginGridActionProvider`) no longer load and must be ported** to the interface below.

Authority: `PluginCore/IServerPlugin.cs`, `PluginCore/PluginLoader.cs`; hosts `ServerCore/WebAdmin/PluginEndpoints.cs`
(web admin) and `PluginStandalone/Program.cs` (command line). Example: `Tests/PluginSample/SamplePlugin.cs`.
Checks: T-PLUGIN (`Tests/PluginChecks`) and the plugin part of T-WEB.

This is an **editor** extension mechanism: plugins work on game data (System.db). There are no gameplay hooks.

## Writing a plugin

* A class library targeting `net10.0`, assembly named `Plugin.<Something>.dll`, referencing `PluginCore` and `LibraryCore`
  (mark them `Private="false"`: the host already has them).
* Every public class implementing `IServerPlugin` with a parameterless constructor is loaded.
* `Name` (letters, digits, `.`, `-`, `_`), `Description`, `Initialize(IPluginHost host)` (called once; `host.Log`,
  `host.PluginFolder` for the plugin's own files, `host.HostName`), `GetActions()`.
* A `PluginAction` has `Key`, `Caption`, `Description`, `Parameters` (`PluginParameter`: name, caption, kind Text /
  Integer / Boolean, default, required), `ChangesData`, and `Execute(PluginActionContext) → message`.
  * `Table = null`: a global action, shown on the web admin plugins page.
  * `Table = "ItemInfo"` (any table name): a row action, shown on that row in the content editor; `ctx.Row` is the row.
* `ctx.Session` is the content editor's System-mode session. Change rows through it; with `ChangesData` the editor is
  marked as having unsaved changes, and the admin saves as usual (the save is then applied to the running game).
* Throw `PluginException(message)` to stop with a message; any other exception is reported and logged, the server keeps
  running.

```csharp
public sealed class MyPlugin : IServerPlugin
{
    public string Name => "My";
    public string Description => "Example";
    public void Initialize(IPluginHost host) { }
    public IEnumerable<PluginAction> GetActions()
    {
        yield return new PluginAction
        {
            Key = "add-suffix", Caption = "Add a suffix", Table = nameof(ItemInfo), ChangesData = true,
            Parameters = new[] { new PluginParameter { Name = "suffix", Caption = "Suffix", Required = true } },
            Execute = ctx => { var item = (ItemInfo)ctx.Row; item.ItemName += ctx.Text("suffix"); return "Renamed"; },
        };
    }
}
```

## Hosts

**ServerCore** loads `Plugin.*.dll` from its program folder, its `Plugins` folder, the working folder and its `Plugins`
folder (each file name once) at start. Load errors are logged and listed. Web admin: `GET /api/plugins`,
`POST /api/plugins/{plugin}/{action}` with `{ table, index, values }`; the **Plugins** page runs global actions, the
content editor shows row actions. Each run is logged with who ran it. Plugin data folders: `Plugins/Data/<name>`.
There is no unloading or reloading without a restart.

**PluginStandalone** runs actions without a server:

```text
PluginStandalone <database folder> list
PluginStandalone <database folder> run <plugin> <action> [--row Table:Index] [name=value ...] [--save]
```

It loads plugins from its own folder, its `Plugins` folder and the working folder. Without `--save` nothing is written;
exit codes 0 done, 1 the action failed, 2 wrong use. Encrypted databases are not supported by the command line tool.
