using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// System mail (P5-3): mail with gold and items to some characters, every online player or every account.
    /// Mail belongs to an account (as in game); online players get the new-mail notice at once.
    /// </summary>
    public static class MailEndpoints
    {
        public record Attachment(string Item, long Count);
        /// <param name="To">"characters" (with Characters), "online" or "all".</param>
        public record CurrencyAttachment(string Currency, long Amount);
        /// <param name="Currencies">Any currency (元宝, 赏金 ...): attached as its drop item, which the game adds to the wallet when taken.</param>
        public record SendRequest(string To, string[] Characters, string Sender, string Subject, string Message, long Gold, Attachment[] Items, CurrencyAttachment[] Currencies = null);

        /// <summary>The client's read-mail grid has 7 slots; gold takes one.</summary>
        public const int MaxAttachments = 7;
        public const int MaxSubject = 50, MaxMessage = 1000;
        public const long MaxGold = 2_000_000_000;

        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapPost("/api/mail", (SendRequest body, HttpContext c) => GameThread.Run(() => Send(body, c))).RequireAuthorization();
            // Currencies straight into wallets, for many accounts at once (元宝 has no item to go in a mail).
            app.MapPost("/api/currency/bulk", (CurrencyOps.BulkRequest body, HttpContext c) => GameThread.Run(() => CurrencyOps.Bulk(body, c))).RequireAuthorization();
        }

        private static ItemInfo FindItem(string key) => int.TryParse(key, out int index)
            ? SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == index)
            : SEnvir.ItemInfoList.Binding.FirstOrDefault(i => string.Equals(i.ItemName?.Trim(), key?.Trim(), StringComparison.OrdinalIgnoreCase));

        private static IResult Send(SendRequest body, HttpContext context)
        {
            if (body == null) return GameThread.Invalid("Nothing to send.");
            string subject = body.Subject?.Trim() ?? "";
            string message = body.Message ?? "";
            string sender = string.IsNullOrWhiteSpace(body.Sender) ? "System" : body.Sender.Trim();
            if (subject.Length == 0 || subject.Length > MaxSubject) return GameThread.Invalid($"The subject must be 1–{MaxSubject} characters.");
            if (message.Length > MaxMessage) return GameThread.Invalid($"The message is longer than {MaxMessage} characters.");
            if (sender.Length > Globals.MaxCharacterNameLength * 2) return GameThread.Invalid("The sender name is too long.");
            if (body.Gold < 0 || body.Gold > MaxGold) return GameThread.Invalid($"Gold must be 0–{MaxGold:#,##0}.");

            // Attachments: each row splits into stacks; gold is one more slot.
            var stacks = new List<(ItemInfo Info, long Count)>();
            foreach (Attachment a in body.Items ?? Array.Empty<Attachment>())
            {
                ItemInfo info = FindItem(a?.Item);
                if (info == null) return GameThread.Error(StatusCodes.Status404NotFound, "not_found", $"Item '{a?.Item}' was not found.");
                if (a.Count < 1) return GameThread.Invalid($"The count of {info.ItemName} must be at least 1.");
                int stack = Math.Max(1, info.StackSize);
                for (long left = a.Count; left > 0; left -= stack)
                {
                    stacks.Add((info, Math.Min(stack, left)));
                    if (stacks.Count > MaxAttachments) break;
                }
            }
            // Currencies: one attachment each, as its drop item (gold given here joins body.Gold).
            var money = new List<(CurrencyInfo Info, long Amount)>();
            long gold = body.Gold;
            foreach (CurrencyAttachment c in body.Currencies ?? Array.Empty<CurrencyAttachment>())
            {
                if (c == null || c.Amount == 0) continue;
                CurrencyInfo cinfo = CurrencyOps.Find(c.Currency);
                if (cinfo == null) return GameThread.NotFound("Currency");
                if (c.Amount < 0 || c.Amount > MaxGold) return GameThread.Invalid($"{cinfo.Name} must be 1–{MaxGold:#,##0}.");
                if (cinfo.Type == CurrencyType.Gold) { gold += c.Amount; continue; }
                if (cinfo.DropItem == null) return GameThread.Error(StatusCodes.Status409Conflict, "no_drop_item", $"{cinfo.Name} has no item to carry it (set its DropItem in the currency data).");
                int at = money.FindIndex(m => m.Info == cinfo);
                if (at >= 0) money[at] = (cinfo, money[at].Amount + c.Amount); else money.Add((cinfo, c.Amount));
            }
            if (gold > MaxGold) return GameThread.Invalid($"Gold must be 0–{MaxGold:#,##0}.");
            int slots = stacks.Count + (gold > 0 ? 1 : 0) + money.Count;
            if (slots > MaxAttachments) return GameThread.Invalid($"A mail holds at most {MaxAttachments} attachments (gold counts as one; big counts split into stacks).");

            // Recipients: accounts.
            var accounts = new List<AccountInfo>();
            switch (body.To)
            {
                case "characters":
                    if (body.Characters == null || body.Characters.Length == 0) return GameThread.Invalid("Name at least one character.");
                    foreach (string name in body.Characters.Select(n => n?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        CharacterInfo c = SEnvir.GetCharacter(name);
                        if (c == null || c.Deleted) return GameThread.Error(StatusCodes.Status404NotFound, "not_found", $"Character '{name}' was not found.");
                        if (!accounts.Contains(c.Account)) accounts.Add(c.Account);
                    }
                    break;
                case "online":
                    accounts.AddRange(SEnvir.Players.Select(p => p.Character.Account).Distinct());
                    break;
                case "all":
                    accounts.AddRange(SEnvir.AccountInfoList.Binding.Where(a => a.Characters.Any(c => !c.Deleted)));
                    break;
                default:
                    return GameThread.Invalid("Send to 'characters', 'online' or 'all'.");
            }
            if (accounts.Count == 0) return GameThread.Error(StatusCodes.Status409Conflict, "no_recipients", "Nobody to send to.");

            // Decision 12: an online client must know the attached items.
            var lacking = accounts.Select(a => a.Connection?.Player).Where(p => p != null && stacks.Any(s => !ClientDataVisibility.Knows(p, s.Info))).ToList();
            if (lacking.Count > 0)
                return GameThread.Error(StatusCodes.Status409Conflict, "client_lacks_data", $"{lacking.Count} online player(s) have game data without an attached item; they get it after logging in again.");

            foreach (AccountInfo account in accounts)
            {
                MailInfo mail = SEnvir.MailInfoList.CreateNewObject();
                mail.Account = account;
                mail.Sender = sender;
                mail.Subject = subject;
                mail.Message = message;
                int slot = 0;
                if (gold > 0)
                {
                    UserItem goldItem = SEnvir.CreateFreshItem(SEnvir.GoldInfo);
                    goldItem.Count = gold;
                    goldItem.Mail = mail;
                    goldItem.Slot = slot++;
                }
                foreach (var (cinfo, amount) in money)
                {
                    UserItem carrier = SEnvir.CreateFreshItem(cinfo.DropItem);
                    carrier.Count = amount;
                    carrier.Mail = mail;
                    carrier.Slot = slot++;
                }
                foreach (var (info, count) in stacks)
                {
                    UserItem item = SEnvir.CreateFreshItem(info);
                    item.Count = count;
                    item.Mail = mail;
                    item.Slot = slot++;
                }
                mail.HasItem = slot > 0;
                // Only a client in the game has a mail box to add it to (at character select it would crash), as in the game.
                if (account.Connection?.Player != null) account.Connection.Enqueue(new S.MailNew { Mail = mail.ToClientInfo(), ObserverPacket = false });
            }

            string what = string.Join(", ", (gold > 0 ? new[] { $"{gold:#,##0} gold" } : Array.Empty<string>())
                .Concat(money.Select(m => $"{m.Amount:#,##0} {m.Info.Name}"))
                .Concat(stacks.GroupBy(s => s.Info).Select(g => $"{g.Sum(x => x.Count)} x {g.Key.ItemName}")));
            SEnvir.Log($"[Web Admin] Mail '{GameThread.OneLine(subject)}' to {accounts.Count} account(s) ({body.To}){(what.Length > 0 ? " with " + what : "")}; by {GameThread.Who(context)}");
            return Results.Ok(new { sent = accounts.Count, attachments = slots });
        }
    }
}
