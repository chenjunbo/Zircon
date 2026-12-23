using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MirDB;
using PluginCore;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// P3-5: editor plugins in the web admin. <c>Plugin.*.dll</c> files next to ServerCore and in its <c>Plugins</c> folder
    /// are loaded at start; their actions run on the content editor's session (<see cref="DbEditor"/>), so changes are saved
    /// (and applied to the running game) with the editor's Save. See docs/PLUGINS.md.
    /// </summary>
    public static class PluginEndpoints
    {
        public static PluginLoader Loader { get; private set; }

        public record RunRequest(string Table, int? Index, Dictionary<string, string> Values);

        /// <summary>Loads the plugins once (ServerCore start).</summary>
        public static void LoadPlugins()
        {
            if (Loader != null) return;
            string baseDir = AppContext.BaseDirectory;
            var loader = new PluginLoader((name, message) => SEnvir.Log($"[Plugin {name}] {message}"), "ServerCore",
                Path.Combine(Directory.GetCurrentDirectory(), "Plugins", "Data"));
            var files = PluginLoader.FindFiles(baseDir, Path.Combine(baseDir, "Plugins"), Directory.GetCurrentDirectory(), Path.Combine(Directory.GetCurrentDirectory(), "Plugins"));
            loader.LoadAll(files);
            foreach (var (file, error) in loader.Errors) SEnvir.Log($"[Plugin] {Path.GetFileName(file)} not loaded: {error}");
            Loader = loader;
        }

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/plugins").RequireAuthorization();
            g.MapGet("", () => Results.Ok(Describe()));
            g.MapPost("/{plugin}/{action}", (string plugin, string action, RunRequest body, HttpContext context) => Run(plugin, action, body, context));
        }

        private static object Describe()
        {
            var loader = Loader;
            return new
            {
                plugins = (loader?.Plugins ?? new List<LoadedPlugin>()).Select(p => new
                {
                    name = p.Name,
                    description = p.Plugin.Description ?? "",
                    file = Path.GetFileName(p.File),
                    actions = p.Actions.Select(a => new
                    {
                        key = a.Key,
                        caption = a.Caption ?? a.Key,
                        description = a.Description ?? "",
                        table = a.Table,
                        changesData = a.ChangesData,
                        parameters = (a.Parameters ?? Array.Empty<PluginParameter>()).Select(x => new
                        {
                            name = x.Name, caption = x.Caption ?? x.Name, kind = x.Kind.ToString().ToLowerInvariant(), @default = x.Default ?? "", required = x.Required,
                        }),
                    }),
                }),
                errors = (loader?.Errors ?? new List<(string, string)>()).Select(e => new { file = Path.GetFileName(e.File), error = e.Error }),
            };
        }

        private static async Task<IResult> Run(string pluginName, string actionKey, RunRequest body, HttpContext context)
        {
            LoadedPlugin plugin = Loader?.Find(pluginName);
            if (plugin == null) return GameThread.NotFound("Plugin");
            PluginAction action = plugin.Actions.FirstOrDefault(a => a.Key == actionKey);
            if (action == null) return GameThread.NotFound("Plugin action");
            string error = PluginLoader.CheckValues(action, body?.Values, out var values);
            if (error != null) return GameThread.Invalid(error);
            if (action.Table != null && (body?.Index == null || !string.Equals(body.Table, action.Table, StringComparison.Ordinal)))
                return GameThread.Invalid($"This action is for a row of {action.Table}: give table and index.");

            return await Task.Run(() => DbEditor.Run(session =>
            {
                DBObject row = null;
                if (action.Table != null)
                {
                    if (!DbEditor.Types.TryGetValue(action.Table, out Type type)) return GameThread.NotFound("Table");
                    row = DbEditor.Find(session, type, body.Index.Value);
                    if (row == null) return GameThread.NotFound("Row");
                }
                var (ok, message) = PluginLoader.Run(plugin, action, session, row, values);
                if (ok && action.ChangesData) DbEditor.MarkDirty();
                SEnvir.Log($"[Web Admin] Plugin {plugin.Name}.{action.Key}{(row != null ? $" on {action.Table} #{row.Index}" : "")}: {(ok ? "done" : "failed")}; by {GameThread.Who(context)}");
                return ok
                    ? Results.Ok(new { message, changed = action.ChangesData, status = DbEditorStatus() })
                    : GameThread.Error(StatusCodes.Status422UnprocessableEntity, "plugin_failed", message);
            }));
        }

        private static object DbEditorStatus() => new { dirty = DbEditor.Dirty };
    }
}
