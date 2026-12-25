using System;
using System.Collections.Generic;
using System.Linq;
using Library;
using Library.SystemModels;
using Microsoft.AspNetCore.Http;
using Server.DBModels;
using Server.Envir;
using Server.Models;

namespace Server.WebAdmin
{
    /// <summary>
    /// Changing an account's currencies (gold, game gold, hunt gold, and any the server adds) from the web admin: the online
    /// players page, a character's page and an account's page all use this. Currencies belong to the account, so every
    /// character on it shares them. Works with the player online (the client is told at once) or offline (read when the
    /// player next enters the game).
    /// </summary>
    public static class CurrencyOps
    {
        public record CurrencyRequest(string Currency, long? Add, long? Set, string Note);

        /// <summary>A currency by its number, name or abbreviation.</summary>
        public static CurrencyInfo Find(string currency) =>
            int.TryParse(currency, out int ci)
                ? SEnvir.CurrencyInfoList.Binding.FirstOrDefault(x => x.Index == ci)
                : SEnvir.CurrencyInfoList.Binding.FirstOrDefault(x => string.Equals(x.Name, currency?.Trim(), StringComparison.OrdinalIgnoreCase)
                                                                     || string.Equals(x.Abbreviation, currency?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>A currency's name in the player's language (金币/元宝/赏金 in Chinese; the database name otherwise).</summary>
        public static string NameFor(StringMessages language, CurrencyInfo info)
        {
            string name = info.Type switch
            {
                CurrencyType.Gold => language.CurrencyNameGold,
                CurrencyType.GameGold => language.CurrencyNameGameGold,
                CurrencyType.HuntGold => language.CurrencyNameHuntGold,
                _ => null,
            };
            return string.IsNullOrEmpty(name) ? info.Name : name;
        }

        /// <summary>Every currency the server has, with this account's amount (0 where it has no wallet yet).</summary>
        public static object Wallet(AccountInfo account) =>
            SEnvir.CurrencyInfoList.Binding.Select(info => new
            {
                index = info.Index, name = info.Name, type = info.Type.ToString(),
                amount = account?.Currencies.FirstOrDefault(c => c.Info == info)?.Amount ?? 0,
            }).ToList();

        /// <param name="To">"characters" (with Characters), "online" or "all".</param>
        public record BulkRequest(string To, string[] Characters, string Currency, long Amount, string Note);

        /// <summary>
        /// Gives a currency straight into many wallets (every account online, every account, or named characters' accounts):
        /// for currencies that have no item to carry them in a mail (元宝 in the official data). Online players are told.
        /// </summary>
        public static IResult Bulk(BulkRequest body, HttpContext context)
        {
            if (body == null || body.Amount <= 0) return GameThread.Invalid("Give an amount above 0.");
            CurrencyInfo info = Find(body.Currency);
            if (info == null) return GameThread.NotFound("Currency");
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
                case "online": accounts.AddRange(SEnvir.Players.Select(p => p.Character.Account).Distinct()); break;
                case "all": accounts.AddRange(SEnvir.AccountInfoList.Binding.Where(a => a.Characters.Any(c => !c.Deleted))); break;
                default: return GameThread.Invalid("Send to 'characters', 'online' or 'all'.");
            }
            if (accounts.Count == 0) return GameThread.Error(StatusCodes.Status409Conflict, "no_recipients", "Nobody to send to.");

            int online = 0;
            foreach (AccountInfo account in accounts)
            {
                UserCurrency currency = account.Currencies.FirstOrDefault(c => c.Info == info);
                if (currency == null)
                {
                    currency = SEnvir.UserCurrencyList.CreateNewObject();
                    currency.Account = account;
                    currency.Info = info;
                }
                currency.Amount = currency.Amount > long.MaxValue - body.Amount ? long.MaxValue : currency.Amount + body.Amount;
                if (account.Connection?.Player is PlayerObject player)
                {
                    online++;
                    player.CurrencyChanged(currency);
                    string note = body.Note?.Trim();
                    player.Connection?.ReceiveChat(con => string.Format(con.Language.AdminCurrencyGiven, body.Amount, NameFor(con.Language, info), string.IsNullOrEmpty(note) ? "" : " " + note), MessageType.System);
                }
            }
            SEnvir.Log($"[Web Admin] {body.Amount:#,##0} {info.Name} given to {accounts.Count} account(s) ({body.To}, {online} online){(string.IsNullOrWhiteSpace(body.Note) ? "" : " — " + body.Note.Trim())}; by {GameThread.Who(context)}");
            return Results.Ok(new { currency = info.Name, amount = body.Amount, accounts = accounts.Count, online });
        }

        public static IResult Change(AccountInfo account, CurrencyRequest body, string whose, HttpContext context)
        {
            if (account == null) return GameThread.NotFound("Account");
            if (body == null || (body.Add == null) == (body.Set == null)) return GameThread.Invalid("Give either Add (a change, may be negative) or Set (the new amount).");
            if (body.Add == 0) return GameThread.Invalid("Give an amount other than 0.");
            CurrencyInfo info = Find(body.Currency);
            if (info == null) return GameThread.NotFound("Currency");

            UserCurrency currency = account.Currencies.FirstOrDefault(c => c.Info == info);
            long before = currency?.Amount ?? 0;
            long after = body.Set ?? (body.Add > 0 && before > long.MaxValue - body.Add.Value ? long.MaxValue : before + body.Add.Value);
            if (after < 0) return GameThread.Invalid($"That would leave {after:#,##0}; the account has {before:#,##0}.");
            if (currency == null)
            {
                // A currency added after the account was made: the game gives it a wallet at the next login; give it now.
                currency = SEnvir.UserCurrencyList.CreateNewObject();
                currency.Account = account;
                currency.Info = info;
            }
            currency.Amount = after;

            PlayerObject player = account.Connection?.Player;
            player?.CurrencyChanged(currency);
            string note = body.Note?.Trim();
            if (player != null && after != before)
            {
                // The player sees why the amount changed (an administrator's gift or correction), with the note if any.
                long diff = after - before;
                player.Connection?.ReceiveChat(con => string.Format(diff > 0 ? con.Language.AdminCurrencyGiven : con.Language.AdminCurrencyTaken,
                    Math.Abs(diff), NameFor(con.Language, info), string.IsNullOrEmpty(note) ? "" : " " + note), MessageType.System);
            }
            SEnvir.Log($"[Web Admin] {info.Name} of {whose}: {before:#,##0} -> {after:#,##0}{(player != null ? " (online)" : "")}{(string.IsNullOrEmpty(note) ? "" : " — " + note)}; by {GameThread.Who(context)}");
            return Results.Ok(new { currency = info.Name, before, amount = after, online = player != null, wallet = Wallet(account) });
        }
    }
}
