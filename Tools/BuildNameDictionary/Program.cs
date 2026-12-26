// Tools/BuildNameDictionary: the Chinese names the web admin shows for game data (item, map, monster, NPC, skill and quest
// names), which the official database has in English.
//
//   dotnet run --project Tools/BuildNameDictionary -- <official db folder> <out names-zh.json> <fork db folder>...
//
// 1. Each official row is matched with the fork's (zircon-legend) Chinese databases, converted by Tools/ConvertForkDatabase:
//    items by type, look, shape and requirement; maps by map file; monsters by look and level; NPCs by map and position;
//    skills by skill type; quests by number. Where several rows match, the one with the same number wins; a match with two
//    different Chinese names is not used.
// 2. What is left comes from translations.json next to this file (our own translations, kept by hand); a skill book takes its
//    skill's name, and "Advanced X" / "Empowered X" become 强化 + the name of X.
// The output lists which names are our own translations ("translated"), and the program prints what is still English.
// The web admin reads ServerCore/wwwroot/data/names-zh.json (js/i18n-db.js, Names).
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Library;
using Library.SystemModels;
using MirDB;
using Server.DBModels;

if (args.Length < 3) { Console.Error.WriteLine("usage: BuildNameDictionary <official db folder> <out names-zh.json> <fork db folder>..."); return 2; }

var official = Open(args[0]);
var forks = args.Skip(2).Select(Open).ToList();
var curated = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "translations.json")))!.AsObject();

bool Chinese(string s) => !string.IsNullOrEmpty(s) && Regex.IsMatch(s, @"[\u4e00-\u9fff]");

Dictionary<string, string> Match<T>(Func<Session, IEnumerable<T>> rows, Func<T, string> name, Func<T, object> key, Func<T, int> index)
{
    var result = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (T row in rows(official))
    {
        string english = name(row);
        if (string.IsNullOrWhiteSpace(english) || Chinese(english) || result.ContainsKey(english)) continue;
        foreach (var fork in forks)
        {
            var candidates = rows(fork).Where(f => Chinese(name(f)) && Equals(key(f), key(row))).ToList();
            var same = candidates.Where(f => index(f) == index(row)).ToList();
            var names = (same.Count > 0 ? same : candidates).Select(name).Distinct().ToList();
            if (names.Count != 1) continue;
            result[english] = names[0].Trim();
            break;
        }
    }
    return result;
}

var dictionary = new SortedDictionary<string, Dictionary<string, string>>
{
    ["magic"] = Match(s => s.GetCollection<MagicInfo>().Binding, m => m.Name, m => m.Magic, m => m.Index),
    ["map"] = Match(s => s.GetCollection<MapInfo>().Binding, m => m.Description, m => m.FileName?.ToLowerInvariant(), m => m.Index),
    ["monster"] = Match(s => s.GetCollection<MonsterInfo>().Binding, m => m.MonsterName, m => (m.Image, m.Level), m => m.Index),
    ["npc"] = Match(s => s.GetCollection<NPCInfo>().Binding, n => n.NPCName,
                    n => (n.Region?.Map?.FileName?.ToLowerInvariant(), n.Region?.PointList?.FirstOrDefault()), n => n.Index),
    ["quest"] = Match(s => s.GetCollection<QuestInfo>().Binding, q => q.QuestName, q => q.Index, q => q.Index),
    ["castle"] = Match(s => s.GetCollection<CastleInfo>().Binding, c => c.Name, c => c.Index, c => c.Index),
    ["instance"] = Match(s => s.GetCollection<InstanceInfo>().Binding, x => x.Name, x => x.Index, x => x.Index),
    // Map regions ("Player Spawns", "Floor 3 Door W") are not matched: the fork reuses its Chinese region names for unrelated
    // regions. They are built from words instead (RegionName below).
    ["region"] = new Dictionary<string, string>(StringComparer.Ordinal),
    ["item"] = Match(s => s.GetCollection<ItemInfo>().Binding, i => i.ItemName, i => (i.ItemType, i.Image, i.Shape, i.RequiredType, i.RequiredAmount), i => i.Index),
};
var translated = dictionary.Keys.ToDictionary(k => k, _ => new SortedSet<string>(StringComparer.Ordinal));
var prefixes = curated["_prefixes"]!.AsObject().Select(p => (p.Key, (string)p.Value!)).ToList();

string Resolve(string kind, string english, int depth = 0)
{
    // our own translations come first, so they can also correct a name taken from the fork
    if (curated[kind]?[english] is JsonNode own) { translated[kind].Add(english); return dictionary[kind][english] = (string)own!; }
    if (dictionary[kind].TryGetValue(english, out string zh)) return zh;
    if (kind == "region" && RegionName(english) is string built) { translated[kind].Add(english); return dictionary[kind][english] = built; }
    if (depth == 0)
        foreach (var (prefix, zhPrefix) in prefixes)
            if (english.StartsWith(prefix) && Resolve(kind, english[prefix.Length..], 1) is string rest)
            {
                translated[kind].Add(english);
                return dictionary[kind][english] = zhPrefix + rest;
            }
    return null;
}

// A region name from its words (translations.json: _region_words, _region_directions, _region_typos):
// "Floor 3 Door W" -> 3层西入口, "Banya South Landing" -> 潘夜南到达点, "Bottom Landing Top Area" -> 上区域下到达点.
// Words marked * are what the region is (入口, 到达点, 区域 ...): a direction goes before them, as Chinese says it.
// A name with a word not in the tables stays English (and is listed at the end).
var regionWords = curated["_region_words"]!.AsObject().ToDictionary(p => p.Key, p => (string)p.Value!, StringComparer.Ordinal);
var regionDirections = curated["_region_directions"]!.AsObject().ToDictionary(p => p.Key, p => (string)p.Value!, StringComparer.Ordinal);
var regionTypos = curated["_region_typos"]!.AsObject().ToDictionary(p => p.Key, p => (string)p.Value!, StringComparer.Ordinal);
string RegionName(string english)
{
    var words = Regex.Matches(english, @"[A-Za-z']+|\d+(?:th)?").Select(m => regionTypos.GetValueOrDefault(m.Value, m.Value)).ToList();
    if (words.Count == 0) return null;
    var parts = new List<(string Text, bool Noun, bool Direction, bool Floor)>();
    for (int i = 0; i < words.Count;)
    {
        if (Regex.Match(words[i], @"^(\d+)th$") is { Success: true } nth) { parts.Add((nth.Groups[1].Value + "层", false, false, true)); i++; continue; } // "Dragon Abyss 4th"
        if (words[i] == "Row" && i + 1 < words.Count && char.IsDigit(words[i + 1][0])) { parts.Add(("第" + words[i + 1] + "排", false, false, false)); i += 2; continue; }
        if (char.IsDigit(words[i][0])) { parts.Add((words[i], false, false, false)); i++; continue; }
        if (words[i] is "Floor" or "Lv" or "Level" && i + 1 < words.Count && char.IsDigit(words[i + 1][0])) { parts.Add((words[i + 1] + "层", false, false, true)); i += 2; continue; }
        bool found = false;
        for (int n = Math.Min(4, words.Count - i); n > 0 && !found; n--)
        {
            string phrase = string.Join(" ", words.Skip(i).Take(n));
            if (regionDirections.TryGetValue(phrase, out string dir)) { parts.Add((dir, false, true, false)); i += n; found = true; }
            else if (regionWords.TryGetValue(phrase, out string word)) { parts.Add((word.TrimStart('*'), word.StartsWith('*'), false, false)); i += n; found = true; }
        }
        if (!found) return null;
    }
    // Directions wait for the next noun ("Floor 3 Door W" -> 3层 西入口), past a floor ("Left Floor 4 Door" -> 4层左入口).
    var segments = new List<(string Text, bool Noun, bool HasDirection)>();
    string pending = "";
    foreach (var part in parts)
    {
        if (part.Direction) { pending += part.Text; continue; }
        if (part.Noun) { segments.Add((pending + part.Text, true, pending != "")); pending = ""; continue; }
        if (pending != "" && !part.Floor) { segments.Add((pending, false, true)); pending = ""; }
        segments.Add((part.Text, false, false));
    }
    if (pending != "")
    {
        int last = segments.Count - 1;
        if (last >= 0 && segments[last].Noun && !segments[last].HasDirection) segments[last] = (pending + segments[last].Text, true, true); // "Spawn Area Left" -> 左刷怪区域
        else segments.Add((pending, false, true)); // "Dragon Abyss NE" -> 龙渊东北
    }
    // "Bottom Landing Top Area": the area with its direction is where the rest is -> 上区域下到达点.
    int nouns = segments.Count(s => s.Noun);
    if (nouns >= 2 && segments[^1].Noun && segments[^1].HasDirection && segments[^1].Text.EndsWith("区域"))
        segments = segments.Skip(segments.Count - 1).Concat(segments.Take(segments.Count - 1)).ToList();
    return string.Concat(segments.Select(s => s.Text));
}

var left = new List<string>();
foreach (var m in official.GetCollection<MagicInfo>().Binding) if (Resolve("magic", m.Name) == null) left.Add("magic: " + m.Name);
foreach (var i in official.GetCollection<ItemInfo>().Binding)
{
    if (string.IsNullOrWhiteSpace(i.ItemName)) continue;
    // A skill book is called as its skill, so the two never read differently.
    if (i.ItemType == ItemType.Book && Resolve("magic", i.ItemName) is string skill) { dictionary["item"][i.ItemName] = skill; translated["item"].Remove(i.ItemName); continue; }
    if (Resolve("item", i.ItemName) != null) continue;
    left.Add("item: " + i.ItemName);
}
foreach (var m in official.GetCollection<MonsterInfo>().Binding) if (!string.IsNullOrWhiteSpace(m.MonsterName) && Resolve("monster", m.MonsterName) == null) left.Add("monster: " + m.MonsterName);
foreach (var n in official.GetCollection<NPCInfo>().Binding) if (!string.IsNullOrWhiteSpace(n.NPCName) && Resolve("npc", n.NPCName) == null) left.Add("npc: " + n.NPCName);
foreach (var m in official.GetCollection<MapInfo>().Binding) if (!string.IsNullOrWhiteSpace(m.Description) && Resolve("map", m.Description) == null) left.Add("map: " + m.Description);
foreach (var r in official.GetCollection<MapRegion>().Binding) if (!string.IsNullOrWhiteSpace(r.Description) && Resolve("region", r.Description) == null) left.Add("region: " + r.Description);
foreach (var q in official.GetCollection<QuestInfo>().Binding) if (!string.IsNullOrWhiteSpace(q.QuestName) && Resolve("quest", q.QuestName) == null) left.Add("quest: " + q.QuestName);
foreach (var c in official.GetCollection<CastleInfo>().Binding) if (!string.IsNullOrWhiteSpace(c.Name) && Resolve("castle", c.Name) == null) left.Add("castle: " + c.Name);
foreach (var x in official.GetCollection<InstanceInfo>().Binding) if (!string.IsNullOrWhiteSpace(x.Name) && Resolve("instance", x.Name) == null) left.Add("instance: " + x.Name);
// Our own names that are not in the official data (content packs such as 万事通, P5-19) are kept too.
foreach (var kind in dictionary.Keys.ToList())
    if (curated[kind] is JsonObject own)
        foreach (var name in own.Select(p => p.Key).ToList()) Resolve(kind, name);

var output = new JsonObject
{
    ["_comment"] = "Generated by Tools/BuildNameDictionary from the official database and the fork's Chinese databases; 'translated' lists our own translations (Tools/BuildNameDictionary/translations.json). Edit translations.json and run the tool again rather than this file.",
};
foreach (var (kind, names) in dictionary)
    output[kind] = new JsonObject(names.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode)JsonValue.Create(p.Value))));
output["translated"] = new JsonObject(translated.Select(t => KeyValuePair.Create(t.Key, (JsonNode)new JsonArray(t.Value.Select(v => (JsonNode)JsonValue.Create(v)).ToArray()))));
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
File.WriteAllText(args[1], output.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

Console.WriteLine(string.Join(", ", dictionary.Select(d => $"{d.Key} {d.Value.Count} ({translated[d.Key].Count} our own)")));
Console.WriteLine(left.Count == 0 ? "Every name has a Chinese name." : $"Still English ({left.Count}): " + string.Join("; ", left.Distinct()));
return 0;

static Session Open(string folder)
{
    string copy = Path.Combine(Path.GetTempPath(), "names-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(copy);
    File.Copy(Path.Combine(folder, "System.db"), Path.Combine(copy, "System.db"));
    var session = new Session(SessionMode.System, copy + Path.DirectorySeparatorChar, Path.Combine(copy, "Backup") + Path.DirectorySeparatorChar) { BackUp = false };
    session.Initialize(typeof(ItemInfo).Assembly, typeof(AccountInfo).Assembly);
    return session;
}
