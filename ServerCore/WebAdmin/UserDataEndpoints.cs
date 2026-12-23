using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Reflection;
using System.Text.Json;
using MirDB;
using Server.Models;
using S = Library.Network.ServerPackets;
using Server.DBModels;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Player records (replaces UserMailView, UserDropView, UserConquestStatsView, GameGoldPaymentView,
    /// GameStoreSaleView): one paged, searchable, sortable list per kind, plus details for mail and payments.
    /// </summary>
    public static class UserDataEndpoints
    {
        public record Column(string Key, string Type);

        private sealed class Kind
        {
            public Column[] Columns;
            public Func<IEnumerable<object>> Source;
            public Func<object, Dictionary<string, object>> Row;
            public string DefaultSort;
            public bool DefaultDescending = true;
            /// <summary>Editable fields: key shown to the page -> property of the record.</summary>
            public Dictionary<string, string> Edit = new();
        }

        private static object Account(AccountInfo a) => a == null ? null : new { index = a.Index, name = a.EMailAddress };
        private static object Character(CharacterInfo c) => c == null ? null : new { index = c.Index, name = c.CharacterName };

        private static readonly Dictionary<string, Kind> Kinds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["mail"] = new Kind
            {
                Columns = new[] { new Column("date", "date"), new Column("account", "account"), new Column("sender", "text"), new Column("subject", "text"),
                                  new Column("opened", "bool"), new Column("items", "number") },
                Source = () => SEnvir.MailInfoList.Binding,
                Row = o => { var m = (MailInfo)o; return new() { ["index"] = m.Index, ["date"] = m.Date, ["account"] = Account(m.Account), ["sender"] = m.Sender,
                    ["subject"] = m.Subject, ["opened"] = m.Opened, ["items"] = m.Items.Count }; },
                Edit = new() { ["sender"] = "Sender", ["subject"] = "Subject", ["message"] = "Message", ["opened"] = "Opened" },
                DefaultSort = "date",
            },
            ["drops"] = new Kind
            {
                Columns = new[] { new Column("account", "account"), new Column("item", "text"), new Column("progress", "decimal"), new Column("dropCount", "number") },
                Source = () => SEnvir.UserDropList.Binding,
                Row = o => { var d = (UserDrop)o; return new() { ["index"] = d.Index, ["account"] = Account(d.Account), ["item"] = d.Item?.ItemName,
                    ["progress"] = d.Progress, ["dropCount"] = d.DropCount }; },
                Edit = new() { ["progress"] = "Progress", ["dropCount"] = "DropCount" },
                DefaultSort = "dropCount",
            },
            ["conquest"] = new Kind
            {
                Columns = new[] { new Column("warStart", "date"), new Column("castle", "text"), new Column("character", "character"), new Column("guild", "text"),
                                  new Column("level", "number"), new Column("class", "class"),
                                  new Column("bossDealt", "number"), new Column("bossTaken", "number"), new Column("bossKills", "number"), new Column("bossDeaths", "number"),
                                  new Column("pvpDealt", "number"), new Column("pvpTaken", "number"), new Column("pvpKills", "number"), new Column("pvpDeaths", "number") },
                Source = () => SEnvir.UserConquestStatsList.Binding,
                Row = o => { var c = (UserConquestStats)o; return new() { ["index"] = c.Index, ["warStart"] = c.WarStartDate, ["castle"] = c.CastleName,
                    ["character"] = c.Character != null ? Character(c.Character) : new { index = 0, name = c.CharacterName }, ["guild"] = c.GuildName, ["level"] = c.Level, ["class"] = c.Class.ToString(),
                    ["bossDealt"] = c.BossDamageDealt, ["bossTaken"] = c.BossDamageTaken, ["bossKills"] = c.BossKillCount, ["bossDeaths"] = c.BossDeathCount,
                    ["pvpDealt"] = c.PvPDamageDealt, ["pvpTaken"] = c.PvPDamageTaken, ["pvpKills"] = c.PvPKillCount, ["pvpDeaths"] = c.PvPDeathCount }; },
                Edit = new() { ["castle"] = "CastleName", ["guild"] = "GuildName", ["level"] = "Level", ["bossDealt"] = "BossDamageDealt", ["bossTaken"] = "BossDamageTaken", ["bossKills"] = "BossKillCount", ["bossDeaths"] = "BossDeathCount", ["pvpDealt"] = "PvPDamageDealt", ["pvpTaken"] = "PvPDamageTaken", ["pvpKills"] = "PvPKillCount", ["pvpDeaths"] = "PvPDeathCount" },
                DefaultSort = "warStart",
            },
            ["payments"] = new Kind
            {
                Columns = new[] { new Column("paymentDate", "text"), new Column("account", "account"), new Column("character", "text"), new Column("gameGold", "number"),
                                  new Column("price", "decimal"), new Column("currency", "text"), new Column("fee", "decimal"), new Column("status", "text"),
                                  new Column("type", "text"), new Column("transaction", "text"), new Column("payer", "text"), new Column("error", "bool") },
                Source = () => SEnvir.GameGoldPaymentList.Binding,
                Row = o => { var p = (GameGoldPayment)o; return new() { ["index"] = p.Index, ["paymentDate"] = p.PaymentDate, ["account"] = Account(p.Account),
                    ["character"] = p.CharacterName, ["gameGold"] = p.GameGoldAmount, ["price"] = p.Price, ["currency"] = p.Currency, ["fee"] = p.Fee,
                    ["status"] = p.Status, ["type"] = p.TransactionType, ["transaction"] = p.TransactionID, ["payer"] = p.Payer_EMail, ["error"] = p.Error }; },
                Edit = new() { ["gameGold"] = "GameGoldAmount", ["price"] = "Price", ["currency"] = "Currency", ["fee"] = "Fee", ["status"] = "Status", ["error"] = "Error" },
                DefaultSort = "index",
            },
            ["sales"] = new Kind
            {
                Columns = new[] { new Column("date", "date"), new Column("account", "account"), new Column("item", "text"), new Column("count", "number"),
                                  new Column("price", "number"), new Column("huntGold", "bool") },
                Source = () => SEnvir.GameStoreSaleList.Binding,
                Row = o => { var s = (GameStoreSale)o; return new() { ["index"] = s.Index, ["date"] = s.Date, ["account"] = Account(s.Account),
                    ["item"] = s.Item?.ItemName, ["count"] = s.Count, ["price"] = s.Price, ["huntGold"] = s.HuntGold }; },
                Edit = new() { ["count"] = "Count", ["price"] = "Price", ["huntGold"] = "HuntGold" },
                DefaultSort = "date",
            },
            // NPC script variables (was NPCListView): values NPC scripts store and read back.
            ["npcvalues"] = new Kind
            {
                Columns = new[] { new Column("category", "text"), new Column("typeValue", "text"), new Column("intValue1", "number") },
                Source = () => SEnvir.GameNPCList.Binding,
                Row = o => { var n = (GameNPCList)o; return new() { ["index"] = n.Index, ["category"] = n.Category, ["typeValue"] = n.TypeValue, ["intValue1"] = n.IntValue1 }; },
                Edit = new() { ["category"] = "Category", ["typeValue"] = "TypeValue", ["intValue1"] = "IntValue1" },
                DefaultSort = "category",
                DefaultDescending = false,
            },
        };

        public static void Map(IEndpointRouteBuilder app)
        {
            var group = app.MapGroup("/api/userdata").RequireAuthorization();
            group.MapGet("/{kind}", (string kind, string q, string sort, bool? desc, int? page, int? pageSize) =>
                GameThread.Run(() => List(kind, q, sort, desc, page, pageSize)));
            group.MapGet("/mail/{index:int}", (int index) => GameThread.Run(() => Mail(index)));
            group.MapGet("/payments/{index:int}", (int index) => GameThread.Run(() => Payment(index)));
            // P1-25: records are editable (fields listed per kind) and deletable.
            group.MapGet("/{kind}/{index:int}/fields", (string kind, int index) => GameThread.Run(() => Fields(kind, index)));
            group.MapPut("/{kind}/{index:int}", (string kind, int index, Dictionary<string, JsonElement> values, HttpContext c) => GameThread.Run(() => Update(kind, index, values, c)));
            group.MapDelete("/{kind}/{index:int}", (string kind, int index, HttpContext c) => GameThread.Run(() => Delete(kind, index, c)));
        }

        private static IResult WithRecord(string kindName, int index, Func<Kind, DBObject, IResult> work)
        {
            if (!Kinds.TryGetValue(kindName ?? "", out Kind kind)) return GameThread.NotFound("Record kind");
            DBObject ob = kind.Source().Cast<DBObject>().FirstOrDefault(o => o.Index == index);
            return ob == null ? GameThread.NotFound("Record") : work(kind, ob);
        }

        private static string TypeName(Type t) =>
            t == typeof(bool) ? "bool" : t == typeof(int) || t == typeof(long) ? "number" : t == typeof(decimal) ? "decimal" : "text";

        private static IResult Fields(string kindName, int index) => WithRecord(kindName, index, (kind, ob) => Results.Ok(new
        {
            index = ob.Index,
            fields = kind.Edit.Select(e => { var p = ob.GetType().GetProperty(e.Value); return new { key = e.Key, type = TypeName(p.PropertyType), value = p.GetValue(ob) }; }).ToList(),
        }));

        /// <summary>Mail is shown by the client of an online account: edits would not reach it, so they wait until it is offline.</summary>
        private static bool MailOnline(DBObject ob) => ob is MailInfo m && m.Account?.Connection?.Player != null;

        private static IResult Update(string kindName, int index, Dictionary<string, JsonElement> values, HttpContext c) => WithRecord(kindName, index, (kind, ob) =>
        {
            if (values == null || values.Count == 0) return GameThread.Invalid("Nothing to change.");
            if (MailOnline(ob)) return GameThread.Error(StatusCodes.Status409Conflict, "owner_online", "The account is online; its mail list cannot be updated. Edit it after they log out.");
            var parsed = new Dictionary<PropertyInfo, object>();
            var errors = new Dictionary<string, string>();
            foreach (var (key, v) in values)
            {
                if (!kind.Edit.TryGetValue(key, out string prop)) { errors[key] = "Unknown or read-only field."; continue; }
                PropertyInfo p = ob.GetType().GetProperty(prop);
                try
                {
                    // Each branch boxed separately: a ?: chain would otherwise turn every number into a decimal.
                    object value = p.PropertyType == typeof(string) ? (v.ValueKind == JsonValueKind.Null ? null : v.GetString())
                        : p.PropertyType == typeof(bool) ? (object)v.GetBoolean()
                        : p.PropertyType == typeof(int) ? (object)v.GetInt32()
                        : p.PropertyType == typeof(long) ? (object)v.GetInt64()
                        : p.PropertyType == typeof(decimal) ? (object)v.GetDecimal()
                        : throw new FormatException();
                    if (value is int i && i < 0 || value is long l && l < 0 || value is decimal d && d < 0) errors[key] = "Must be 0 or more.";
                    else parsed[p] = value;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException) { errors[key] = "Wrong type."; }
            }
            if (errors.Count > 0) return Results.Json(new { error = "invalid", message = "Some values are not valid.", fields = errors }, statusCode: StatusCodes.Status400BadRequest);

            var changes = new List<string>();
            foreach (var (p, value) in parsed)
            {
                object old = p.GetValue(ob);
                if (Equals(old, value)) continue;
                p.SetValue(ob, value);
                changes.Add($"{p.Name} {Short(old)} -> {Short(value)}");
            }
            SEnvir.Log($"[Web Admin] {kindName} #{ob.Index}: {(changes.Count == 0 ? "no change" : string.Join(", ", changes))}; by {GameThread.Who(c)}");
            return Fields(kindName, index);
        });

        private static string Short(object v) { string s = GameThread.OneLine(v?.ToString()) ?? "null"; return s.Length > 40 ? s[..40] + "…" : s; }

        private static IResult Delete(string kindName, int index, HttpContext c) => WithRecord(kindName, index, (kind, ob) =>
        {
            string label = GameThread.OneLine(SearchText(kind.Row(ob)).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "");
            if (ob is MailInfo mail)
            {
                // Attached items go with the mail (the game only lets players delete mail without items).
                int items = mail.Items.Count;
                foreach (UserItem item in mail.Items.ToList()) ItemEndpoints.DeleteWithGems(item);
                PlayerObject player = mail.Account?.Connection?.Player;
                mail.Delete();
                player?.Enqueue(new S.MailDelete { Index = index, ObserverPacket = true });
                label += $" ({items} attached items deleted{(player != null ? ", online client told" : "")})";
            }
            else
            {
                // A running siege keeps writing to its stats rows; deleting one then would lose the rest of that war's stats.
                if (ob is UserConquestStats && SEnvir.ConquestWars.Count > 0)
                    return GameThread.Error(StatusCodes.Status409Conflict, "at_war", "A siege is running; delete siege stats after it ends.");
                ob.Delete();
            }
            SEnvir.Log($"[Web Admin] Deleted {kindName} #{index} {label}; by {GameThread.Who(c)}");
            return Results.NoContent();
        });

        /// <summary>Text a row is searched by: its strings, and the names inside account / character links.</summary>
        private static IEnumerable<string> SearchText(Dictionary<string, object> row)
        {
            foreach (object v in row.Values)
            {
                if (v is string s) yield return s;
                else if (v != null && v.GetType().GetProperty("name") is { } p) yield return p.GetValue(v) as string;
            }
        }

        private static IComparable SortValue(object v) =>
            v == null ? null : v is IComparable c && v is not bool ? c : v is bool b ? (b ? 1 : 0) :
            v.GetType().GetProperty("name")?.GetValue(v) as string;

        private static IResult List(string kindName, string q, string sort, bool? desc, int? page, int? pageSize)
        {
            if (!Kinds.TryGetValue(kindName ?? "", out Kind kind)) return GameThread.NotFound("Record kind");

            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            var rows = kind.Source().Select(kind.Row).ToList();
            int total = rows.Count;

            string needle = q?.Trim();
            if (!string.IsNullOrEmpty(needle))
                rows = rows.Where(r => SearchText(r).Any(s => s != null && s.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToList();

            string key = sort != null && (sort == "index" || kind.Columns.Any(c => c.Key == sort)) ? sort : kind.DefaultSort;
            bool descending = sort != null && key == sort ? desc ?? false : kind.DefaultDescending;
            var comparer = Comparer<IComparable>.Create((a, b) => a == null ? (b == null ? 0 : -1) : b == null ? 1 : a.CompareTo(b));
            rows = (descending ? rows.OrderByDescending(r => SortValue(r[key]), comparer) : rows.OrderBy(r => SortValue(r[key]), comparer))
                .ThenByDescending(r => (int)r["index"]).ToList();

            int pages = Math.Max(1, (rows.Count + size - 1) / size);
            int pageNo = Math.Clamp(page ?? 1, 1, pages);
            var items = rows.Skip((pageNo - 1) * size).Take(size).ToList();

            return Results.Ok(new
            {
                columns = kind.Columns.Select(c => new { key = c.Key, type = c.Type }).ToList(),
                total, matched = rows.Count, page = pageNo, pageSize = size, sort = key, desc = descending, items,
            });
        }

        private static IResult Mail(int index)
        {
            MailInfo m = SEnvir.MailInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (m == null) return GameThread.NotFound("Mail");
            return Results.Ok(new
            {
                index = m.Index, date = m.Date, account = Account(m.Account), sender = m.Sender, subject = m.Subject, message = m.Message, opened = m.Opened,
                items = m.Items.Select(i => new { name = i.Info?.ItemName, count = i.Count, slot = i.Slot }).OrderBy(i => i.slot).ToList(),
            });
        }

        private static IResult Payment(int index)
        {
            GameGoldPayment p = SEnvir.GameGoldPaymentList.Binding.FirstOrDefault(x => x.Index == index);
            if (p == null) return GameThread.NotFound("Payment");
            return Results.Ok(new
            {
                index = p.Index, paymentDate = p.PaymentDate, account = Account(p.Account), character = p.CharacterName, name = p.Name,
                gameGold = p.GameGoldAmount, price = p.Price, currency = p.Currency, fee = p.Fee, status = p.Status, type = p.TransactionType,
                transaction = p.TransactionID, receiver = p.Receiver_EMail, payer = p.Payer_EMail, payerId = p.Payer_ID, error = p.Error,
                raw = p.RawMessage,
            });
        }
    }
}
