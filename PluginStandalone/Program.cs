using Library.SystemModels;
using MirDB;
using PluginCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PluginStandalone
{
    /// <summary>
    /// P3-5: the editor plugins without a server.
    /// <code>
    /// PluginStandalone &lt;database folder&gt; list
    /// PluginStandalone &lt;database folder&gt; run &lt;plugin&gt; &lt;action&gt; [--row Table:Index] [name=value ...] [--save]
    /// </code>
    /// The database folder holds System.db (for example the server's Database folder). Plugins are the Plugin.*.dll files
    /// next to this program, in its Plugins folder and in the current folder. Without --save nothing is written.
    /// Exit codes: 0 done, 1 the action failed, 2 wrong use.
    /// </summary>
    static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length < 2 || (args[1] != "list" && args[1] != "run") || (args[1] == "run" && args.Length < 4))
            {
                Console.Error.WriteLine("Usage: PluginStandalone <database folder> list");
                Console.Error.WriteLine("       PluginStandalone <database folder> run <plugin> <action> [--row Table:Index] [name=value ...] [--save]");
                return 2;
            }

            string folder = Path.GetFullPath(args[0]);
            if (File.Exists(folder)) folder = Path.GetDirectoryName(folder);
            if (!File.Exists(Path.Combine(folder, "System.db")))
            {
                Console.Error.WriteLine($"No System.db in {folder}.");
                return 2;
            }

            var loader = new PluginLoader((name, message) => Console.WriteLine($"[{name}] {message}"), "PluginStandalone", Path.Combine(folder, "PluginData"));
            string here = AppContext.BaseDirectory, cwd = Directory.GetCurrentDirectory();
            loader.LoadAll(PluginLoader.FindFiles(here, Path.Combine(here, "Plugins"), cwd, Path.Combine(cwd, "Plugins")));
            foreach (var (file, why) in loader.Errors) Console.Error.WriteLine($"{Path.GetFileName(file)} not loaded: {why}");

            if (args[1] == "list")
            {
                if (loader.Plugins.Count == 0) Console.WriteLine("No plugins found.");
                foreach (LoadedPlugin p in loader.Plugins)
                {
                    Console.WriteLine($"{p.Name} ({Path.GetFileName(p.File)}): {p.Plugin.Description}");
                    foreach (PluginAction a in p.Actions)
                        Console.WriteLine($"  {a.Key}{(a.Table != null ? $" [row of {a.Table}]" : "")}{(a.ChangesData ? " [changes data]" : "")}: {a.Caption}" +
                                          string.Concat((a.Parameters ?? Array.Empty<PluginParameter>()).Select(x => $" {x.Name}={(x.Default ?? "")}")));
                }
                return 0;
            }

            LoadedPlugin plugin = loader.Find(args[2]);
            if (plugin == null) { Console.Error.WriteLine($"No plugin named {args[2]}."); return 2; }
            PluginAction action = plugin.Actions.FirstOrDefault(a => a.Key == args[3]);
            if (action == null) { Console.Error.WriteLine($"{plugin.Name} has no action {args[3]}."); return 2; }

            bool save = false;
            string rowArg = null;
            var given = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 4; i < args.Length; i++)
            {
                if (args[i] == "--save") save = true;
                else if (args[i] == "--row" && i + 1 < args.Length) rowArg = args[++i];
                else if (args[i].Contains('=')) given[args[i][..args[i].IndexOf('=')]] = args[i][(args[i].IndexOf('=') + 1)..];
                else { Console.Error.WriteLine($"Unknown argument: {args[i]}"); return 2; }
            }
            string error = PluginLoader.CheckValues(action, given, out var values);
            if (error != null) { Console.Error.WriteLine(error); return 2; }

            var session = new Session(SessionMode.System, folder + Path.DirectorySeparatorChar, Path.Combine(folder, "Backup") + Path.DirectorySeparatorChar) { BackUp = save };
            session.Initialize(typeof(ItemInfo).Assembly);

            DBObject row = null;
            if (action.Table != null)
            {
                string[] parts = rowArg?.Split(':') ?? Array.Empty<string>();
                if (parts.Length != 2 || parts[0] != action.Table || !int.TryParse(parts[1], out int index))
                { Console.Error.WriteLine($"This action is for a row of {action.Table}: give --row {action.Table}:<index>."); return 2; }
                Type type = typeof(ItemInfo).Assembly.GetTypes().FirstOrDefault(t => t.Name == action.Table && t.IsSubclassOf(typeof(DBObject)));
                if (type == null) { Console.Error.WriteLine($"No table {action.Table}."); return 2; }
                object collection = session.GetCollection(type);
                var binding = (System.Collections.IEnumerable)collection.GetType().GetField("Binding").GetValue(collection);
                row = binding.Cast<DBObject>().FirstOrDefault(o => o.Index == index);
                if (row == null) { Console.Error.WriteLine($"No {action.Table} #{index}."); return 2; }
            }

            var (ok, message) = PluginLoader.Run(plugin, action, session, row, values);
            Console.WriteLine(message);
            if (!ok) return 1;
            if (action.ChangesData)
            {
                if (save) { session.Save(true); Console.WriteLine($"Saved {Path.Combine(folder, "System.db")}."); }
                else Console.WriteLine("Not saved (add --save to write System.db).");
            }
            return 0;
        }
    }
}
