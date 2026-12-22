using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// Read-only player records (replaces UserMailView, UserDropView, UserConquestStatsView, GameGoldPaymentView,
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
                DefaultSort = "date",
            },
            ["drops"] = new Kind
            {
                Columns = new[] { new Column("account", "account"), new Column("item", "text"), new Column("progress", "decimal"), new Column("dropCount", "number") },
                Source = () => SEnvir.UserDropList.Binding,
                Row = o => { var d = (UserDrop)o; return new() { ["index"] = d.Index, ["account"] = Account(d.Account), ["item"] = d.Item?.ItemName,
                    ["progress"] = d.Progress, ["dropCount"] = d.DropCount }; },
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
                DefaultSort = "index",
            },
            ["sales"] = new Kind
            {
                Columns = new[] { new Column("date", "date"), new Column("account", "account"), new Column("item", "text"), new Column("count", "number"),
                                  new Column("price", "number"), new Column("huntGold", "bool") },
                Source = () => SEnvir.GameStoreSaleList.Binding,
                Row = o => { var s = (GameStoreSale)o; return new() { ["index"] = s.Index, ["date"] = s.Date, ["account"] = Account(s.Account),
                    ["item"] = s.Item?.ItemName, ["count"] = s.Count, ["price"] = s.Price, ["huntGold"] = s.HuntGold }; },
                DefaultSort = "date",
            },
            // NPC script variables (was NPCListView): values NPC scripts store and read back.
            ["npcvalues"] = new Kind
            {
                Columns = new[] { new Column("category", "text"), new Column("typeValue", "text"), new Column("intValue1", "number") },
                Source = () => SEnvir.GameNPCList.Binding,
                Row = o => { var n = (GameNPCList)o; return new() { ["index"] = n.Index, ["category"] = n.Category, ["typeValue"] = n.TypeValue, ["intValue1"] = n.IntValue1 }; },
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
        }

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
