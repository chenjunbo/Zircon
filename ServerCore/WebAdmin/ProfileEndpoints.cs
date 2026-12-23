using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.DBModels;
using Server.Envir;

namespace Server.WebAdmin
{
    /// <summary>
    /// The fields the old server manager's character and account grids let you edit (P1-21 gap found by the audit):
    /// character class, gender, hair, caption, experience and owner account; account e-mail, real name, birth date, referral.
    /// What the client caches (appearance, class, login e-mail) can only change while nobody uses it.
    /// </summary>
    public static class ProfileEndpoints
    {
        public record CharacterProfile(string Class, string Gender, int? HairType, string HairColour, string Caption, decimal? Experience, string Account);
        public record AccountProfile(string EMail, string RealName, DateTime? BirthDate, string Referral);

        public static void Map(IEndpointRouteBuilder app)
        {
            app.MapPut("/api/characters/{index:int}/profile", (int index, CharacterProfile body, HttpContext c) => GameThread.Run(() => EditCharacter(index, body, c))).RequireAuthorization();
            app.MapPut("/api/accounts/{index:int}/profile", (int index, AccountProfile body, HttpContext c) => GameThread.Run(() => EditAccount(index, body, c))).RequireAuthorization();
        }

        private static AccountInfo FindAccount(string email) =>
            SEnvir.AccountInfoList.Binding.FirstOrDefault(a => string.Equals(a.EMailAddress, email?.Trim(), StringComparison.OrdinalIgnoreCase));

        private static int MaxHair(MirClass c, MirGender g) => c == MirClass.Assassin ? 5 : g == MirGender.Male ? 10 : 11;

        private static IResult EditCharacter(int index, CharacterProfile body, HttpContext context)
        {
            CharacterInfo ch = SEnvir.CharacterInfoList.Binding.FirstOrDefault(c => c.Index == index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null) return GameThread.Invalid("No request body.");
            // At character select the client holds the character list too, so the whole account must be offline.
            if (ch.Player != null || ch.Account.Connection != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");

            MirClass cls = ch.Class; MirGender gender = ch.Gender; int hair = ch.HairType; Color colour = ch.HairColour;
            if (body.Class != null && (!Enum.TryParse(body.Class, true, out cls) || !Enum.IsDefined(cls))) return GameThread.Invalid("Unknown class.");
            if (body.Gender != null && (!Enum.TryParse(body.Gender, true, out gender) || !Enum.IsDefined(gender))) return GameThread.Invalid("Unknown gender.");
            if (body.HairType != null) hair = body.HairType.Value;
            if (body.HairColour != null)
            {
                string hex = body.HairColour.Trim().TrimStart('#');
                if (hex.Length == 6) hex = "FF" + hex;
                if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb)) return GameThread.Invalid("Hair colour must be like #RRGGBB.");
                colour = Color.FromArgb((int)argb);
            }
            if (hair < 0 || hair > MaxHair(cls, gender)) return GameThread.Invalid($"Hair type must be 0–{MaxHair(cls, gender)} for this class and gender.");
            if (hair == 0) colour = Color.Empty;
            else if (colour.A != 255) colour = Color.FromArgb(255, colour);
            if (body.Caption != null && body.Caption.Length > 0 && !Globals.CaptionReg.IsMatch(body.Caption)) return GameThread.Invalid($"The caption must be letters and digits, at most {Globals.MaxCaptionLength}.");
            if (body.Experience != null && body.Experience < 0) return GameThread.Invalid("Experience cannot be negative.");

            // Worn gear must still fit the new class and gender; skills of the old class are removed below.
            if (cls != ch.Class || gender != ch.Gender)
            {
                RequiredClass need = (RequiredClass)(1 << (int)cls);
                RequiredGender needGender = gender == MirGender.Male ? RequiredGender.Male : RequiredGender.Female;
                UserItem misfit = ch.Items.FirstOrDefault(i => i.Slot >= Globals.EquipmentOffSet && i.Info != null
                    && ((i.Info.RequiredClass != RequiredClass.None && (i.Info.RequiredClass & need) != need) || (i.Info.RequiredGender & needGender) != needGender));
                if (misfit != null)
                    return GameThread.Error(StatusCodes.Status409Conflict, "gear_misfit", $"{misfit.Info.ItemName} is worn and does not fit that class or gender; take it off first.");
            }

            AccountInfo target = null;
            if (body.Account != null)
            {
                target = FindAccount(body.Account);
                if (target == null) return GameThread.NotFound("Account");
                if (target != ch.Account)
                {
                    if (target.Connection != null || ch.Account.Connection != null)
                        return GameThread.Error(StatusCodes.Status409Conflict, "online", "Both accounts must be offline to move a character.");
                    if (target.Characters.Count(c => !c.Deleted) >= Globals.MaxCharacterCount)
                        return GameThread.Error(StatusCodes.Status409Conflict, "max_characters", "The target account has the most characters it can have.");
                    // Guild packets name a member by its account's LastCharacter, so a guild account keeps one character.
                    if (ch.Account.GuildMember != null && !ch.Account.Characters.Any(c => c != ch && !c.Deleted))
                        return GameThread.Error(StatusCodes.Status409Conflict, "guild_last_character", "It is the only character of an account in a guild; remove the account from its guild first.");
                }
                else target = null;
            }

            var changes = new System.Collections.Generic.List<string>();
            if (cls != ch.Class)
            {
                changes.Add($"class {ch.Class}->{cls}");
                ch.Class = cls;
                RequiredClass need = (RequiredClass)(1 << (int)cls);
                var wrong = ch.Magics.Where(m => m.Info != null && m.Info.RequiredClass != RequiredClass.None && (m.Info.RequiredClass & need) != need).ToList();
                foreach (UserMagic m in wrong) m.Delete();
                if (wrong.Count > 0) changes.Add($"{wrong.Count} skills of the old class removed");
            }
            if (gender != ch.Gender) { changes.Add($"gender {ch.Gender}->{gender}"); ch.Gender = gender; }
            if (hair != ch.HairType || colour != ch.HairColour) { changes.Add($"hair {ch.HairType}->{hair}"); ch.HairType = hair; ch.HairColour = colour; }
            if (body.Caption != null && body.Caption != (ch.Caption ?? "")) { changes.Add($"caption '{ch.Caption}'->'{body.Caption}'"); ch.Caption = body.Caption; }
            if (body.Experience != null && body.Experience != ch.Experience) { changes.Add($"exp {ch.Experience}->{body.Experience}"); ch.Experience = body.Experience.Value; }
            if (target != null)
            {
                changes.Add($"account {ch.Account.EMailAddress}->{target.EMailAddress}");
                AccountInfo from = ch.Account;
                // Companions belong to the account: the one this character had out stays with the old account.
                if (ch.Companion != null) { changes.Add($"companion {ch.Companion.Name} left with the old account"); ch.Companion = null; }
                ch.Account = target;
                if (from.LastCharacter == ch) from.LastCharacter = from.Characters.FirstOrDefault(c => !c.Deleted);
                target.LastCharacter ??= ch;
            }
            if (changes.Count == 0) return GameThread.Invalid("Nothing to change.");
            SEnvir.Log($"[Web Admin] Character {ch.CharacterName}: {string.Join(", ", changes)}; by {GameThread.Who(context)}");
            return Results.Ok(new { index, @class = ch.Class.ToString(), gender = ch.Gender.ToString(), hairType = ch.HairType, caption = ch.Caption, experience = ch.Experience, account = ch.Account.EMailAddress });
        }

        private static IResult EditAccount(int index, AccountProfile body, HttpContext context)
        {
            AccountInfo a = SEnvir.AccountInfoList.Binding.FirstOrDefault(x => x.Index == index);
            if (a == null) return GameThread.NotFound("Account");
            if (body == null) return GameThread.Invalid("No request body.");
            var changes = new System.Collections.Generic.List<string>();

            if (body.EMail != null && !string.Equals(body.EMail.Trim(), a.EMailAddress, StringComparison.Ordinal))
            {
                string email = body.EMail.Trim();
                if (!Globals.EMailRegex.IsMatch(email) || email.Length > Globals.MaxEMailLength) return GameThread.Invalid("The e-mail address is not valid.");
                AccountInfo other = FindAccount(email);
                if (other != null && other != a) return GameThread.Error(StatusCodes.Status409Conflict, "email_taken", "Another account uses that e-mail.");
                if (a.Connection != null) return GameThread.Error(StatusCodes.Status409Conflict, "online", "The account is logged in; kick it first.");
                changes.Add($"e-mail {a.EMailAddress}->{email}");
                a.EMailAddress = email;
            }
            if (body.RealName != null && body.RealName != (a.RealName ?? ""))
            {
                if (body.RealName.Length > Globals.MaxRealNameLength) return GameThread.Invalid($"The real name is longer than {Globals.MaxRealNameLength} characters.");
                changes.Add("real name"); a.RealName = body.RealName;
            }
            if (body.BirthDate != null && body.BirthDate.Value.Date != a.BirthDate.Date)
            {
                if (body.BirthDate.Value.Year < 1900 || body.BirthDate.Value > DateTime.UtcNow) return GameThread.Invalid("The birth date is not valid.");
                changes.Add("birth date"); a.BirthDate = body.BirthDate.Value.Date;
            }
            if (body.Referral != null)
            {
                AccountInfo referral = body.Referral.Trim().Length == 0 ? null : FindAccount(body.Referral);
                if (body.Referral.Trim().Length > 0 && referral == null) return GameThread.NotFound("Referral account");
                if (referral == a) return GameThread.Invalid("An account cannot refer itself.");
                if (referral != a.Referral) { changes.Add($"referral {a.Referral?.EMailAddress ?? "-"}->{referral?.EMailAddress ?? "-"}"); a.Referral = referral; }
            }
            if (changes.Count == 0) return GameThread.Invalid("Nothing to change.");
            SEnvir.Log($"[Web Admin] Account #{a.Index}: {string.Join(", ", changes)}; by {GameThread.Who(context)}");
            return Results.Ok(new { index, email = a.EMailAddress, realName = a.RealName, birthDate = a.BirthDate, referral = a.Referral?.EMailAddress });
        }
    }
}
