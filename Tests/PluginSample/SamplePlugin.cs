using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.SystemModels;
using PluginCore;

namespace Plugin.Sample
{
    /// <summary>An example plugin: one action for the whole data, one for an item row, and two that fail.</summary>
    public sealed class SamplePlugin : IServerPlugin
    {
        private IPluginHost _host;

        public string Name => "Sample";
        public string Description => "Example plugin: counts items, adds a suffix to an item's name.";

        public void Initialize(IPluginHost host)
        {
            _host = host;
            host.Log($"Hello from {host.HostName}.");
        }

        public IEnumerable<PluginAction> GetActions()
        {
            yield return new PluginAction
            {
                Key = "count-items",
                Caption = "Count items",
                Description = "Counts the item rows, of one item type if given.",
                Parameters = new[] { new PluginParameter { Name = "type", Caption = "Item type (empty: all)" } },
                Execute = ctx =>
                {
                    var items = ctx.Session.GetCollection<ItemInfo>().Binding;
                    string type = ctx.Text("type");
                    if (type.Length == 0) return $"{items.Count} items";
                    if (!Enum.TryParse(type, true, out ItemType it)) throw new PluginException($"No item type {type}.");
                    return $"{items.Count(i => i.ItemType == it)} items of type {it}";
                },
            };
            yield return new PluginAction
            {
                Key = "add-suffix",
                Caption = "Add a suffix to the name",
                Table = nameof(ItemInfo),
                ChangesData = true,
                Parameters = new[] { new PluginParameter { Name = "suffix", Caption = "Suffix", Required = true } },
                Execute = ctx =>
                {
                    var item = (ItemInfo)ctx.Row;
                    item.ItemName += ctx.Text("suffix");
                    _host.Log($"Renamed item #{item.Index}.");
                    return $"Item #{item.Index} is now {item.ItemName}";
                },
            };
            yield return new PluginAction
            {
                Key = "repeat",
                Caption = "Repeat a word",
                Parameters = new[]
                {
                    new PluginParameter { Name = "word", Caption = "Word", Default = "hi" },
                    new PluginParameter { Name = "times", Caption = "Times", Kind = PluginParameterKind.Integer, Default = "2" },
                    new PluginParameter { Name = "shout", Caption = "Shout", Kind = PluginParameterKind.Boolean, Default = "false" },
                },
                Execute = ctx =>
                {
                    string w = ctx.Boolean("shout") ? ctx.Text("word").ToUpperInvariant() : ctx.Text("word");
                    return string.Join(" ", Enumerable.Repeat(w, (int)Math.Clamp(ctx.Integer("times"), 0, 20)));
                },
            };
            yield return new PluginAction { Key = "fail", Caption = "Fail politely", Execute = _ => throw new PluginException("The sample says no.") };
            yield return new PluginAction { Key = "crash", Caption = "Crash", Execute = _ => throw new InvalidOperationException("boom") };
        }
    }
}
