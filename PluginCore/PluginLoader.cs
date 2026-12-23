using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using MirDB;

namespace PluginCore
{
    /// <summary>A loaded plugin with its actions.</summary>
    public sealed class LoadedPlugin
    {
        public IServerPlugin Plugin { get; init; }
        public string File { get; init; }
        public IReadOnlyList<PluginAction> Actions { get; init; }
        public IPluginHost Host { get; init; }
        public string Name => Plugin.Name;
    }

    /// <summary>Finds and loads <c>Plugin.*.dll</c> files; runs actions with their parameters checked.</summary>
    public sealed class PluginLoader
    {
        private static readonly Regex NamePattern = new(@"^[A-Za-z0-9._-]{1,64}$");

        public List<LoadedPlugin> Plugins { get; } = new();
        /// <summary>Files that could not be loaded, with why.</summary>
        public List<(string File, string Error)> Errors { get; } = new();

        private readonly Action<string, string> _log;
        private readonly string _hostName;
        private readonly string _dataFolder;

        /// <param name="log">(plugin name, message) → the host's log.</param>
        /// <param name="dataFolder">Where plugin folders are made (one per plugin).</param>
        public PluginLoader(Action<string, string> log, string hostName, string dataFolder)
        {
            _log = log;
            _hostName = hostName;
            _dataFolder = dataFolder;
        }

        /// <summary>Plugin files in these folders (top level only), in name order, each once.</summary>
        public static List<string> FindFiles(params string[] folders) =>
            folders.Where(Directory.Exists)
                .SelectMany(f => Directory.GetFiles(f, "Plugin.*.dll", SearchOption.TopDirectoryOnly))
                .Select(Path.GetFullPath)
                .GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                .ToList();

        public void LoadAll(IEnumerable<string> files)
        {
            foreach (string file in files) Load(file);
        }

        public void Load(string file)
        {
            try
            {
                Assembly assembly = Assembly.LoadFrom(file);
                var types = assembly.GetExportedTypes()
                    .Where(t => typeof(IServerPlugin).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
                    .ToList();
                if (types.Count == 0) { Errors.Add((file, "no public IServerPlugin class with a parameterless constructor")); return; }
                foreach (Type type in types)
                {
                    var plugin = (IServerPlugin)Activator.CreateInstance(type);
                    if (plugin.Name == null || !NamePattern.IsMatch(plugin.Name)) { Errors.Add((file, $"{type.FullName}: the name must be 1–64 letters, digits, '.', '-' or '_'")); continue; }
                    if (Plugins.Any(p => string.Equals(p.Name, plugin.Name, StringComparison.OrdinalIgnoreCase))) { Errors.Add((file, $"another plugin is already named {plugin.Name}")); continue; }

                    var host = new Host(plugin.Name, _log, _hostName, _dataFolder);
                    plugin.Initialize(host);
                    var actions = new List<PluginAction>();
                    foreach (PluginAction a in plugin.GetActions() ?? Enumerable.Empty<PluginAction>())
                    {
                        if (a?.Execute == null || a.Key == null || !NamePattern.IsMatch(a.Key) || actions.Any(x => x.Key == a.Key))
                        {
                            _log(plugin.Name, $"Action {a?.Key ?? "(none)"} left out: it needs a unique key (letters, digits, '.', '-', '_') and Execute.");
                            continue;
                        }
                        actions.Add(a);
                    }
                    Plugins.Add(new LoadedPlugin { Plugin = plugin, File = file, Actions = actions, Host = host });
                    _log(plugin.Name, $"Loaded from {Path.GetFileName(file)}: {actions.Count} action(s).");
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Errors.Add((file, (ex is TargetInvocationException t && t.InnerException != null ? t.InnerException : ex).Message));
            }
        }

        public LoadedPlugin Find(string name) => Plugins.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Checks the values against the parameters: returns an error message, or null with the values to pass.</summary>
        public static string CheckValues(PluginAction action, IReadOnlyDictionary<string, string> given, out Dictionary<string, string> values)
        {
            values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PluginParameter p in action.Parameters ?? Array.Empty<PluginParameter>())
            {
                // Text is passed as typed; numbers and true/false are read without surrounding spaces.
                string v = given != null && given.TryGetValue(p.Name, out string g) ? g ?? "" : p.Default ?? "";
                if (p.Kind != PluginParameterKind.Text) v = v.Trim();
                if (v.Trim().Length == 0 && p.Required) return $"{p.Caption ?? p.Name} is required";
                if (v.Length > 0 && p.Kind == PluginParameterKind.Integer && !long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return $"{p.Caption ?? p.Name} must be a whole number";
                if (v.Length > 0 && p.Kind == PluginParameterKind.Boolean && !bool.TryParse(v, out _)) return $"{p.Caption ?? p.Name} must be true or false";
                if (v.Length > 1000) return $"{p.Caption ?? p.Name} is too long";
                values[p.Name] = v;
            }
            return null;
        }

        /// <summary>Runs an action. Returns (ok, message); a plugin's exception becomes a failure message.</summary>
        public static (bool Ok, string Message) Run(LoadedPlugin plugin, PluginAction action, Session session, DBObject row, Dictionary<string, string> values)
        {
            try
            {
                string message = action.Execute(new PluginActionContext { Session = session, Row = row, Values = values, Host = plugin.Host });
                return (true, message ?? "");
            }
            catch (PluginException ex) { return (false, ex.Message); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                plugin.Host.Log($"Action {action.Key} failed: {ex}");
                return (false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        private sealed class Host : IPluginHost
        {
            private readonly string _name, _dataFolder;
            private readonly Action<string, string> _log;
            public string HostName { get; }

            public Host(string name, Action<string, string> log, string hostName, string dataFolder) { _name = name; _log = log; HostName = hostName; _dataFolder = dataFolder; }

            public void Log(string message) => _log(_name, message);

            public string PluginFolder
            {
                get
                {
                    string folder = Path.Combine(_dataFolder, _name);
                    Directory.CreateDirectory(folder);
                    return folder;
                }
            }
        }
    }
}
