using Library;
using System.Diagnostics;

// GamePlayChecks <System.db> <map folder> --part <name>[,<name>...]
// Plays the game: the real server on a copy of a game database, with players that come in over the network.
if (args.Length < 2) { Console.Error.WriteLine("Usage: GamePlayChecks <System.db> <map folder> [--part maps,npcs,...]"); return 2; }
string wanted = args.SkipWhile(a => a != "--part").Skip(1).FirstOrDefault() ?? string.Join(",", Parts.All.Keys);
var watch = Stopwatch.StartNew();
await World.StartAsync(args[0], args[1]);
foreach (string part in wanted.Split(','))
    try { await Parts.All[part](); }
    catch (Exception ex) { World.Check(part + " (stopped)", false, ex + "\n" + string.Join("\n", World.LastLog())); }
await World.StopAsync();
foreach (string note in World.Notes) Console.WriteLine("  note  " + note);
Console.WriteLine($"{World.Passed} passed, {World.Failed.Count} failed ({watch.Elapsed.TotalSeconds:0}s)");
foreach (string f in World.Failed) Console.WriteLine("FAILED: " + f);
return World.Failed.Count == 0 ? 0 : 1;

static class Parts
{
    public static readonly Dictionary<string, Func<Task>> All = new()
    {
        ["maps"] = MapPart.RunAsync,
        ["npcs"] = NpcPart.DialogsAsync,
        ["shops"] = NpcPart.ShopsAsync,
        ["quests"] = NpcPart.QuestsAsync,
        ["monsters"] = FightPart.MonstersAsync,
        ["magic-warrior"] = () => FightPart.MagicAsync(MirClass.Warrior),
        ["magic-wizard"] = () => FightPart.MagicAsync(MirClass.Wizard),
        ["magic-taoist"] = () => FightPart.MagicAsync(MirClass.Taoist),
        ["magic-assassin"] = () => FightPart.MagicAsync(MirClass.Assassin),
        ["loot"] = FightPart.LootAsync,
        ["players"] = PlayersPart.RunAsync,
        ["wear"] = ItemsPart.WearAsync,
        ["use"] = ItemsPart.UseAsync,
        ["bag"] = ItemsPart.BagAsync,
        ["work"] = ItemsPart.WorkAsync,
        ["craft"] = CraftPart.RunAsync,
    };
}
