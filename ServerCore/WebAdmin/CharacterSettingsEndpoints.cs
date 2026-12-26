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
using Server.Models;
using S = Library.Network.ServerPackets;

namespace Server.WebAdmin
{
    /// <summary>
    /// P5-20: what a player sets up for themselves. Per character: the belt links (F-key slots), the auto-potion slots,
    /// the companion's pickup filter and the auto-pickup filter (decision 18 ①). Per account: the game store favourites.
    /// The client is told about filter and favourite changes at once; the belt and auto-potion links reach it only at
    /// login, so those change only while the character is out of the game.
    /// </summary>
    public static class CharacterSettingsEndpoints
    {
        public record AutoPotionRequest(int Item, int Health, int Mana, bool Enabled);
        public record CompanionFilterRequest(List<string> Classes, List<string> Rarities, List<string> ItemTypes);
        public record PickupFilterRequest(bool AutoPickup, List<string> Types, List<string> Rarities, List<int> Items);

        public static void Map(IEndpointRouteBuilder app)
        {
            var c = app.MapGroup("/api/characters/{index:int}").RequireAuthorization();
            c.MapGet("/settings", (int index) => GameThread.Run(() => Find(index) is CharacterInfo ch ? Results.Ok(View(ch)) : GameThread.NotFound("Character")));
            c.MapPost("/belt/{slot:int}/clear", (int index, int slot, HttpContext ctx) => GameThread.Run(() => ClearBelt(index, slot, ctx)));
            c.MapPut("/auto-potions/{slot:int}", (int index, int slot, AutoPotionRequest body, HttpContext ctx) => GameThread.Run(() => SetAutoPotion(index, slot, body, ctx)));
            c.MapPut("/companion-filter", (int index, CompanionFilterRequest body, HttpContext ctx) => GameThread.Run(() => SetCompanionFilter(index, body, ctx)));
            c.MapPut("/pickup-filter", (int index, PickupFilterRequest body, HttpContext ctx) => GameThread.Run(() => SetPickupFilter(index, body, ctx)));

            var a = app.MapGroup("/api/accounts/{index:int}").RequireAuthorization();
            a.MapGet("/favourites", (int index) => GameThread.Run(() => FindAccount(index) is AccountInfo acc ? Results.Ok(Favourites(acc)) : GameThread.NotFound("Account")));
            a.MapPost("/favourites/{store:int}/remove", (int index, int store, HttpContext ctx) => GameThread.Run(() => RemoveFavourite(index, store, ctx)));
        }

        private static CharacterInfo Find(int index) => SEnvir.CharacterInfoList?.Binding.FirstOrDefault(c => c.Index == index);
        private static AccountInfo FindAccount(int index) => SEnvir.AccountInfoList?.Binding.FirstOrDefault(a => a.Index == index);
        private static ItemInfo Item(int index) => index > 0 ? SEnvir.ItemInfoList.Binding.FirstOrDefault(i => i.Index == index) : null;
        private static object Named(ItemInfo i) => i == null ? null : new { index = i.Index, name = i.ItemName };
        private static List<string> Split(string text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        public const int MaxPotionThreshold = 50000; // the client's auto-potion boxes go up to this

        // The item types each of the player's windows shows (CompanionDialog.DrawItemTypeFilter, PickupFilterDialog):
        // offering others would save a filter the player can neither see nor untick.
        public static bool CompanionType(ItemType t)
        {
            string n = t.ToString();
            return !(n is "Nothing" or "Consumable" or "Torch" or "Poison" or "Amulet" or "Meat" or "Ore" or "Currency" or "DarkStone" or "RefineSpecial"
                     or "HorseArmour" or "CompanionFood" or "System" or "ItemPart" or "Hook" or "Float" or "Bait" or "Finder" or "Reel" || n.Contains("Companion"));
        }
        public static bool PickupType(ItemType t) => t is not (ItemType.Nothing or ItemType.Currency or ItemType.System);

        private static IResult InGame() => GameThread.Error(StatusCodes.Status409Conflict, "online", "The character is in the game; the client keeps these until it logs out.");

        public static object View(CharacterInfo ch)
        {
            // A belt link to one item holds while it is in the inventory (login drops it otherwise).
            var own = ch.Items.Where(i => i != null && i.Slot >= 0 && i.Slot < Globals.EquipmentOffSet).ToDictionary(i => i.Index);
            return new
            {
                online = ch.Player != null,
                beltSlots = Globals.MaxBeltCount,
                belt = ch.BeltLinks.Where(l => l.Slot >= 0 && l.Slot < Globals.MaxBeltCount && (l.LinkInfoIndex > 0 || l.LinkItemIndex > 0)).OrderBy(l => l.Slot).Select(l => new
                {
                    slot = l.Slot,
                    item = Named(Item(l.LinkInfoIndex)),
                    // A link to one particular item (gear swap), while the character still has it.
                    own = l.LinkItemIndex > 0 && own.TryGetValue(l.LinkItemIndex, out UserItem u) ? new { index = u.Index, name = u.Info?.ItemName } : null,
                }).ToList(),
                autoSlots = Globals.MaxAutoPotionCount,
                autoPotions = ch.AutoPotionLinks.Where(l => l.Slot >= 0 && l.Slot < Globals.MaxAutoPotionCount).OrderBy(l => l.Slot)
                    .Select(l => new { slot = l.Slot, item = Named(Item(l.LinkInfoIndex)), health = l.Health, mana = l.Mana, enabled = l.Enabled }).ToList(),
                companionFilter = new { classes = Split(ch.FiltersClass), rarities = Split(ch.FiltersRarity), itemTypes = Split(ch.FiltersItemType) },
                pickupFilter = new
                {
                    autoPickup = ch.AutoPickup,
                    allowed = Config.AllowAutoPickup,
                    types = PickupFilter.ParseTypes(ch.PickupSkipTypes).Select(t => t.ToString()).ToList(),
                    rarities = PickupFilter.ParseRarities(ch.PickupSkipRarities).Select(r => r.ToString()).ToList(),
                    items = PickupFilter.ParseItems(ch.PickupSkipItems).Select(i => Named(Item(i)) ?? new { index = i, name = (string)null }).ToList(),
                    maxItems = PickupFilter.MaxItems,
                },
                choices = new
                {
                    classes = new[] { MirClass.Warrior, MirClass.Wizard, MirClass.Taoist, MirClass.Assassin }.Select(x => x.ToString()),
                    rarities = Enum.GetValues<Rarity>().Select(x => x.ToString()),
                    companionTypes = Enum.GetValues<ItemType>().Where(CompanionType).Select(x => x.ToString()),
                    pickupTypes = Enum.GetValues<ItemType>().Where(PickupType).Select(x => x.ToString()),
                },
                maxPotion = MaxPotionThreshold,
            };
        }

        private static IResult ClearBelt(int index, int slot, HttpContext ctx)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (ch.Player != null) return InGame();
            var links = ch.BeltLinks.Where(l => l.Slot == slot && (l.LinkInfoIndex > 0 || l.LinkItemIndex > 0)).ToList();
            if (links.Count == 0) return GameThread.NotFound("Belt link");
            foreach (var l in links) { l.LinkInfoIndex = -1; l.LinkItemIndex = -1; }
            SEnvir.Log($"[Web Admin] Belt slot {slot + 1} of {ch.CharacterName} cleared; by {GameThread.Who(ctx)}");
            return Results.Ok(View(ch));
        }

        private static IResult SetAutoPotion(int index, int slot, AutoPotionRequest body, HttpContext ctx)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null) return GameThread.Invalid("No auto-potion.");
            if (slot < 0 || slot >= Globals.MaxAutoPotionCount) return GameThread.Invalid($"The slot must be 0 to {Globals.MaxAutoPotionCount - 1}.");
            if (ch.Player != null) return InGame();
            ItemInfo info = body.Item > 0 ? Item(body.Item) : null;
            if (body.Item > 0 && info == null) return GameThread.Invalid($"Item #{body.Item} does not exist.");
            // As the client allows (DXItemCell: only items the data marks CanAutoPot go into an auto-potion slot).
            if (info != null && !info.CanAutoPot) return GameThread.Invalid($"{info.ItemName} cannot be used for auto-potion (CanAutoPot is off).");
            if (body.Health < 0 || body.Mana < 0 || body.Health > MaxPotionThreshold || body.Mana > MaxPotionThreshold)
                return GameThread.Invalid($"HP and MP must be 0 to {MaxPotionThreshold}.");

            AutoPotionLink link = ch.AutoPotionLinks.FirstOrDefault(l => l.Slot == slot);
            if (link == null)
            {
                if (info == null) return Results.Ok(View(ch));
                link = SEnvir.AutoPotionLinkList.CreateNewObject();
                link.Character = ch;
                link.Slot = slot;
            }
            link.LinkInfoIndex = info?.Index ?? -1;
            link.Health = info == null ? 0 : body.Health;
            link.Mana = info == null ? 0 : body.Mana;
            link.Enabled = info != null && body.Enabled;
            SEnvir.Log($"[Web Admin] Auto-potion slot {slot + 1} of {ch.CharacterName}: {(info == null ? "cleared" : $"{info.ItemName}, HP {body.Health}, MP {body.Mana}, {(body.Enabled ? "on" : "off")}")}; by {GameThread.Who(ctx)}");
            return Results.Ok(View(ch));
        }

        private static List<T> Parse<T>(List<string> names, string what, List<string> errors) where T : struct, Enum
        {
            var list = new List<T>();
            foreach (string n in names ?? new List<string>())
                if (Enum.TryParse(n, out T v) && Enum.IsDefined(v)) { if (!list.Contains(v)) list.Add(v); }
                else errors.Add($"{what} {n}");
            return list;
        }

        private static IResult SetCompanionFilter(int index, CompanionFilterRequest body, HttpContext ctx)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null) return GameThread.Invalid("No filter.");
            var errors = new List<string>();
            var classes = Parse<MirClass>(body.Classes, "class", errors);
            var rarities = Parse<Rarity>(body.Rarities, "rarity", errors);
            var types = Parse<ItemType>(body.ItemTypes, "item type", errors);
            errors.AddRange(types.Where(t => !CompanionType(t)).Select(t => $"item type {t} (not in the companion's filter)"));
            if (errors.Count > 0) return GameThread.Invalid("Unknown: " + string.Join(", ", errors));

            ch.FiltersClass = string.Join(",", classes);
            ch.FiltersRarity = string.Join(",", rarities);
            ch.FiltersItemType = string.Join(",", types);
            if (ch.Player is PlayerObject p)
            {
                // As PlayerObject.SetFilters: what the companion picks up, and the client's filter window.
                p.FiltersClass = ch.FiltersClass; p.FiltersRarity = ch.FiltersRarity; p.FiltersItemType = ch.FiltersItemType;
                p.Enqueue(new S.SendCompanionFilters { FilterClass = classes, FilterRarity = rarities, FilterItemType = types });
            }
            SEnvir.Log($"[Web Admin] Companion filter of {ch.CharacterName}: class [{ch.FiltersClass}], rarity [{ch.FiltersRarity}], type [{ch.FiltersItemType}]; by {GameThread.Who(ctx)}");
            return Results.Ok(View(ch));
        }

        private static IResult SetPickupFilter(int index, PickupFilterRequest body, HttpContext ctx)
        {
            CharacterInfo ch = Find(index);
            if (ch == null) return GameThread.NotFound("Character");
            if (body == null) return GameThread.Invalid("No filter.");
            var errors = new List<string>();
            var types = Parse<ItemType>(body.Types, "item type", errors).OrderBy(t => t).ToList();
            errors.AddRange(types.Where(t => !PickupType(t)).Select(t => $"item type {t} (not in the pickup filter)"));
            var rarities = Parse<Rarity>(body.Rarities, "rarity", errors).OrderBy(r => r).ToList();
            var items = (body.Items ?? new List<int>()).Distinct().ToList();
            errors.AddRange(items.Where(i => Item(i) == null).Select(i => $"item #{i}"));
            if (errors.Count > 0) return GameThread.Invalid("Unknown: " + string.Join(", ", errors));
            if (items.Count > PickupFilter.MaxItems) return GameThread.Invalid($"At most {PickupFilter.MaxItems} items.");

            // As PlayerObject.SetPickupFilter.
            ch.PickupSkipTypes = PickupFilter.Join(types);
            ch.PickupSkipRarities = PickupFilter.Join(rarities);
            ch.PickupSkipItems = PickupFilter.Join(items.OrderBy(i => i));
            ch.AutoPickup = body.AutoPickup;
            if (ch.Player is PlayerObject p)
            {
                p.LoadPickupFilter();
                p.Enqueue(p.PickupFilterPacket());
            }
            SEnvir.Log($"[Web Admin] Pickup filter of {ch.CharacterName}: auto {(body.AutoPickup ? "on" : "off")}, skip {types.Count} types, {rarities.Count} rarities, {items.Count} items; by {GameThread.Who(ctx)}");
            return Results.Ok(View(ch));
        }

        private static object Favourites(AccountInfo a) => new
        {
            favourites = a.StoreFavourites.Where(f => f.StoreInfo != null).OrderBy(f => f.StoreInfo.Item?.ItemName)
                .Select(f => new { store = f.StoreInfo.Index, item = Named(f.StoreInfo.Item), price = f.StoreInfo.Price, filter = f.StoreInfo.Filter }).ToList(),
        };

        private static IResult RemoveFavourite(int index, int store, HttpContext ctx)
        {
            AccountInfo a = FindAccount(index);
            if (a == null) return GameThread.NotFound("Account");
            GameStoreFavourite fav = a.StoreFavourites.FirstOrDefault(f => f.StoreInfo?.Index == store);
            if (fav == null) return GameThread.NotFound("Favourite");
            string name = fav.StoreInfo.Item?.ItemName;
            fav.Delete();
            a.Connection?.Player?.Enqueue(new S.GameStoreFavouriteChanged { Index = store, Favourited = false, ObserverPacket = false });
            SEnvir.Log($"[Web Admin] Store favourite {name} (#{store}) of {a.EMailAddress} removed; by {GameThread.Who(ctx)}");
            return Results.Ok(Favourites(a));
        }
    }
}
