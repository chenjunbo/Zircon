using System;
using System.Linq;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// Consignment market (P5-4): listings with search; take a listing down (the item goes back to the seller by mail,
    /// as when the seller cancels and cannot carry it).
    /// </summary>
    public static class MarketEndpoints
    {
        public record CancelRequest(string Reason);

        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/market").RequireAuthorization();
            g.MapGet("", (string q, int? page, int? pageSize) => GameThread.Run(() => List(q, page, pageSize)));
            // P5-18: the sale prices the market shows buyers (AuctionHistoryInfo): one row per item (and item part).
            g.MapGet("/history", (string q, int? page, int? pageSize) => GameThread.Run(() => History(q, page, pageSize)));
            g.MapPost("/history/{index:int}/reset", (int index, HttpContext c) => GameThread.Run(() => ResetHistory(index, c)));
            g.MapPost("/{index:int}/cancel", (int index, CancelRequest body, HttpContext c) => GameThread.Run(() => Cancel(index, body, c)));
        }

        private static string ItemName(UserItem item)
        {
            if (item?.Info == null) return "?";
            if (item.Info.ItemEffect == ItemEffect.ItemPart)
                return (SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x.Index == item.Stats[Stat.ItemIndex])?.ItemName ?? "?") + " - [Part]";
            return item.Info.ItemName;
        }

        private static IResult List(string q, int? page, int? pageSize)
        {
            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            int pageNo = Math.Max(page ?? 1, 1);
            string term = q?.Trim();
            var query = SEnvir.AuctionInfoList.Binding.Where(a => a.Item != null);
            if (!string.IsNullOrEmpty(term))
                query = query.Where(a => ItemName(a.Item).Contains(term, StringComparison.OrdinalIgnoreCase) || WebNames.Matches("item", a.Item?.Info?.ItemName, term)
                                         || (a.Character?.CharacterName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                                         || (a.Account?.EMailAddress?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            var matched = query.OrderByDescending(a => a.ConsignDate).ToList();
            var items = matched.Skip((pageNo - 1) * size).Take(size).Select(a => new
            {
                index = a.Index,
                item = ItemName(a.Item),
                itemIndex = a.Item.Info?.Index,
                count = a.Item.Count,
                price = a.Price,
                total = (long)a.Price * a.Item.Count,
                seller = a.Character == null ? null : new { index = a.Character.Index, name = a.Character.CharacterName },
                account = a.Account?.EMailAddress,
                date = DateTime.SpecifyKind(a.ConsignDate, DateTimeKind.Utc),
                message = a.Message,
                online = a.Account?.Connection?.Player != null,
            }).ToList();
            return Results.Ok(new
            {
                total = SEnvir.AuctionInfoList.Binding.Count(a => a.Item != null),
                matched = matched.Count,
                value = matched.Sum(a => (long)a.Price * a.Item.Count),
                page = pageNo, pageSize = size, items,
            });
        }

        private static string HistoryName(AuctionHistoryInfo h)
        {
            string name = SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x.Index == h.Info)?.ItemName ?? "#" + h.Info;
            return h.PartIndex > 0 ? (SEnvir.ItemInfoList.Binding.FirstOrDefault(x => x.Index == h.PartIndex)?.ItemName ?? "#" + h.PartIndex) + " - [Part]" : name;
        }

        /// <summary>The average the market shows: of the last sale prices kept (0 = no sale yet).</summary>
        private static long HistoryAverage(AuctionHistoryInfo h)
        {
            var prices = (h.Average ?? Array.Empty<int>()).TakeWhile(v => v != 0).ToList();
            return prices.Count == 0 ? 0 : prices.Sum(v => (long)v) / prices.Count;
        }

        private static IResult History(string q, int? page, int? pageSize)
        {
            int size = Math.Clamp(pageSize ?? 50, 1, 200);
            int pageNo = Math.Max(page ?? 1, 1);
            string term = q?.Trim();
            var rows = SEnvir.AuctionHistoryInfoList.Binding.Where(h => h.SaleCount > 0 || h.LastPrice > 0).Select(h => (h, name: HistoryName(h))).ToList();
            if (!string.IsNullOrEmpty(term))
                rows = rows.Where(r => r.name.Contains(term, StringComparison.OrdinalIgnoreCase) || WebNames.Matches("item", r.name.Replace(" - [Part]", ""), term)).ToList();
            var items = rows.OrderByDescending(r => r.h.SaleCount).Skip((pageNo - 1) * size).Take(size).Select(r => new
            {
                index = r.h.Index,
                item = r.name.Replace(" - [Part]", ""),
                part = r.h.PartIndex > 0,
                sales = r.h.SaleCount,
                lastPrice = r.h.LastPrice,
                average = HistoryAverage(r.h),
                recent = (r.h.Average ?? Array.Empty<int>()).TakeWhile(v => v != 0).ToList(),
            }).ToList();
            return Results.Ok(new { total = SEnvir.AuctionHistoryInfoList.Binding.Count, matched = rows.Count, page = pageNo, pageSize = size, items });
        }

        /// <summary>Clears an item's sale prices (e.g. after a price was pushed up by trading with oneself).</summary>
        private static IResult ResetHistory(int index, HttpContext context)
        {
            AuctionHistoryInfo h = SEnvir.AuctionHistoryInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (h == null) return GameThread.NotFound("Price history");
            string name = HistoryName(h);
            long sales = h.SaleCount; int last = h.LastPrice;
            h.SaleCount = 0;
            h.LastPrice = 0;
            if (h.Average != null) for (int i = 0; i < h.Average.Length; i++) h.Average[i] = 0;
            SEnvir.Log($"[Web Admin] Market price history of {name} cleared (was {sales} sale(s), last price {last}); by {GameThread.Who(context)}");
            return Results.Ok(new { index, cleared = true });
        }

        private static IResult Cancel(int index, CancelRequest body, HttpContext context)
        {
            AuctionInfo info = SEnvir.AuctionInfoList.Binding.FirstOrDefault(a => a.Index == index);
            if (info == null || info.Item == null) return GameThread.NotFound("Listing");
            if (info.Account == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_seller", "The listing has no seller account.");
            string reason = body?.Reason?.Trim();
            if (reason != null && reason.Length > 200) return GameThread.Invalid("The reason is longer than 200 characters.");

            UserItem item = info.Item;
            string name = ItemName(item);
            long count = item.Count;
            info.Item = null;

            MailInfo mail = SEnvir.MailInfoList.CreateNewObject();
            mail.Account = info.Account;
            mail.Subject = "Listing Cancelled";
            mail.Sender = "Market Place";
            mail.Message = $"Your sale of '{name}{(count == 1 ? "" : " x" + count)}' was taken down by a game master." + (string.IsNullOrEmpty(reason) ? "" : "\n\nReason: " + reason);
            item.Mail = mail;
            item.Slot = 0;
            mail.HasItem = true;

            var connection = info.Account.Connection;
            // Only a client in the game has a mail box to add it to (at character select it would crash), as in the game.
            if (connection?.Player != null) connection.Enqueue(new S.MailNew { Mail = mail.ToClientInfo(), ObserverPacket = false });
            if (connection?.Player != null)
                connection.Player.Enqueue(new S.MarketPlaceConsignChanged { Index = info.Index, Count = 0, ObserverPacket = false });
            string seller = info.Character?.CharacterName;
            info.Delete();
            SEnvir.Log($"[Web Admin] Market listing taken down: {name} x{count} of {seller}{(string.IsNullOrEmpty(reason) ? "" : " (" + GameThread.OneLine(reason) + ")")}; by {GameThread.Who(context)}");
            return Results.Ok(new { cancelled = index, item = name, count, returnedTo = seller });
        }
    }
}
