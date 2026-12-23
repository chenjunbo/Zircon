using System;
using System.Collections.Generic;
using System.Globalization;
using MirDB;

namespace PluginCore
{
    /// <summary>
    /// P3-5: an editor plugin. Put it in a <c>Plugin.*.dll</c> next to ServerCore (or in its <c>Plugins</c> folder); every
    /// public class implementing this interface with a parameterless constructor is loaded when the server starts.
    /// A plugin offers <see cref="PluginAction"/>s: actions for the whole game data, or for one row of a table. They run on
    /// the content editor's System.db session (the same one the web admin editor uses); changes are saved with the editor's
    /// "Save" like any other edit.
    /// </summary>
    public interface IServerPlugin
    {
        /// <summary>Shown in the web admin and used in its addresses; letters, digits, '.', '-' and '_'.</summary>
        string Name { get; }
        string Description { get; }

        /// <summary>Called once after loading.</summary>
        void Initialize(IPluginHost host);

        /// <summary>The actions, asked for once after <see cref="Initialize"/>.</summary>
        IEnumerable<PluginAction> GetActions();
    }

    /// <summary>What the server gives a plugin.</summary>
    public interface IPluginHost
    {
        /// <summary>Writes a line to the server's system log, marked with the plugin's name.</summary>
        void Log(string message);

        /// <summary>A folder of the plugin's own for its files (made when first asked for).</summary>
        string PluginFolder { get; }

        /// <summary>"ServerCore" in the server, "PluginStandalone" in the command line tool.</summary>
        string HostName { get; }
    }

    /// <summary>One thing a plugin can do.</summary>
    public sealed class PluginAction
    {
        /// <summary>Unique within the plugin; letters, digits, '.', '-' and '_'.</summary>
        public string Key { get; init; }
        public string Caption { get; init; }
        public string Description { get; init; }

        /// <summary>
        /// A table name (for example "ItemInfo"): the action belongs to one row of that table and is shown on the row in the
        /// content editor. Null: the action is for the whole game data and is shown on the plugins page.
        /// </summary>
        public string Table { get; init; }

        public IReadOnlyList<PluginParameter> Parameters { get; init; } = Array.Empty<PluginParameter>();

        /// <summary>The action changes game data: the editor is marked as having unsaved changes afterwards.</summary>
        public bool ChangesData { get; init; }

        /// <summary>Does the work and returns the message shown to the admin. Throw to report a failure.</summary>
        public Func<PluginActionContext, string> Execute { get; init; }
    }

    public enum PluginParameterKind { Text, Integer, Boolean }

    public sealed class PluginParameter
    {
        public string Name { get; init; }
        public string Caption { get; init; }
        public PluginParameterKind Kind { get; init; } = PluginParameterKind.Text;
        public string Default { get; init; } = "";
        public bool Required { get; init; }
    }

    /// <summary>What an action works on.</summary>
    public sealed class PluginActionContext
    {
        /// <summary>The content editor's System.db session.</summary>
        public Session Session { get; init; }

        /// <summary>The row for a table action; null for a global action.</summary>
        public DBObject Row { get; init; }

        /// <summary>Parameter values as typed (checked against the parameter kinds before the action runs).</summary>
        public IReadOnlyDictionary<string, string> Values { get; init; }

        public IPluginHost Host { get; init; }

        public string Text(string name) => Values != null && Values.TryGetValue(name, out string v) ? v : "";
        public long Integer(string name) => long.TryParse(Text(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
        public bool Boolean(string name) => bool.TryParse(Text(name), out bool v) && v;
    }

    /// <summary>The action stopped with a message for the admin (not a crash).</summary>
    public sealed class PluginException : Exception
    {
        public PluginException(string message) : base(message) { }
    }
}
