using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// Decision 18 ①: the character's pickup filter. The server keeps it and decides what is picked up;
    /// this window only shows the settings the server sent (S.ZPickupFilter) and sends changes (C.ZPickupFilterSet).
    /// </summary>
    public sealed class PickupFilterDialog : DXWindow
    {
        public override WindowType Type => WindowType.PickupFilterBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        private static readonly Dictionary<ItemType, string> ChineseTypes = new()
        {
            [ItemType.Consumable] = "药品/消耗品", [ItemType.Weapon] = "武器", [ItemType.Armour] = "衣服", [ItemType.Torch] = "火把",
            [ItemType.Helmet] = "头盔", [ItemType.Necklace] = "项链", [ItemType.Bracelet] = "手镯", [ItemType.Ring] = "戒指",
            [ItemType.Shoes] = "鞋子", [ItemType.Poison] = "毒药", [ItemType.Amulet] = "护身符", [ItemType.Meat] = "肉",
            [ItemType.Ore] = "矿石", [ItemType.Book] = "技能书", [ItemType.Scroll] = "卷轴", [ItemType.DarkStone] = "黑石",
            [ItemType.RefineSpecial] = "精炼材料", [ItemType.HorseArmour] = "马铠", [ItemType.Flower] = "花",
            [ItemType.CompanionFood] = "宠物食物", [ItemType.CompanionBag] = "宠物背包", [ItemType.CompanionHead] = "宠物头饰",
            [ItemType.CompanionBack] = "宠物背饰", [ItemType.ItemPart] = "物品碎片", [ItemType.Emblem] = "徽章",
            [ItemType.Shield] = "盾牌", [ItemType.Costume] = "时装", [ItemType.Hook] = "鱼钩", [ItemType.Float] = "鱼漂",
            [ItemType.Bait] = "鱼饵", [ItemType.Finder] = "探鱼器", [ItemType.Reel] = "渔线轮", [ItemType.Bundle] = "礼包",
            [ItemType.LootBox] = "宝箱", [ItemType.SocketGem] = "宝石",
        };
        private static readonly Dictionary<Rarity, string> ChineseRarities = new() { [Rarity.Common] = "普通", [Rarity.Superior] = "高级", [Rarity.Elite] = "稀世" };

        private readonly DXCheckBox AutoBox;
        private readonly DXLabel AutoOffLabel;
        private readonly Dictionary<Rarity, DXCheckBox> RarityBoxes = new();
        private readonly Dictionary<ItemType, DXCheckBox> TypeBoxes = new();
        private readonly DXTextBox ItemsBox;
        private bool AutoAllowed;

        private static string Describe(ItemType type) =>
            typeof(ItemType).GetMember(type.ToString()).FirstOrDefault()?.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
                .OfType<System.ComponentModel.DescriptionAttribute>().FirstOrDefault()?.Description ?? type.ToString();

        private static bool Chinese => CEnvir.Language is Client.Envir.Translations.ChineseMessages;

        /// <summary>An item type's name in the game's language (also the game store's category names).</summary>
        public static string TypeName(ItemType type) => Chinese && ChineseTypes.TryGetValue(type, out string name) ? name : Describe(type);

        private DXLabel Text(string text, int x, int y, Color? colour = null) => new DXLabel
        {
            Parent = this, Outline = true, OutlineColour = Color.Black, IsControl = false,
            ForeColour = colour ?? Color.AntiqueWhite, Text = text, Location = new Point(x, y),
        };

        public PickupFilterDialog()
        {
            HasTitle = true;
            TitleLabel.Text = CEnvir.Language.PickupFilterTitle;
            SetClientSize(new Size(440, 420));

            int y = 45;
            AutoBox = new DXCheckBox { Parent = this, Location = new Point(15, y) };
            Text(CEnvir.Language.PickupFilterAuto, 32, y);
            y += 18;
            AutoOffLabel = Text(CEnvir.Language.PickupFilterAutoOff, 32, y, Color.Orange);
            y += 26;

            Text(CEnvir.Language.PickupFilterRarities, 15, y);
            y += 20;
            int x = 15;
            foreach (Rarity rarity in Enum.GetValues(typeof(Rarity)))
            {
                RarityBoxes[rarity] = new DXCheckBox { Parent = this, Location = new Point(x, y) };
                Color colour = rarity == Rarity.Elite ? Color.MediumPurple : rarity == Rarity.Superior ? Color.PaleGreen : Color.AntiqueWhite;
                Text(Chinese ? ChineseRarities[rarity] : rarity.ToString(), x + 17, y, colour);
                x += 105;
            }
            y += 28;

            Text(CEnvir.Language.PickupFilterTypes, 15, y);
            y += 20;
            int column = 0;
            foreach (ItemType type in Enum.GetValues(typeof(ItemType)))
            {
                if (type is ItemType.Nothing or ItemType.Currency or ItemType.System) continue;
                var box = new DXCheckBox { Parent = this, Location = new Point(15 + column * 105, y) };
                TypeBoxes[type] = box;
                Text(TypeName(type), 32 + column * 105, y);
                if (++column == 4) { column = 0; y += 18; }
            }
            if (column != 0) y += 18;
            y += 10;

            Text(CEnvir.Language.PickupFilterItems, 15, y);
            y += 20;
            ItemsBox = new DXTextBox
            {
                Parent = this, Border = true, BorderColour = Constants.PrimaryColour,
                Location = new Point(15, y), Size = new Size(410, 18),
            };
            ItemsBox.TextBox.MaxLength = 2000;
            y += 26;
            Text(CEnvir.Language.PickupFilterHint, 15, y, Color.Gray);

            DXButton save = new DXButton
            {
                Parent = this,
                Label = { Text = CEnvir.Language.FilterDialogSaveButtonLabel },
                ButtonType = ButtonType.SmallButton,
                Size = new Size(80, SmallButtonHeight),
            };
            save.Location = new Point((Size.Width - save.Size.Width) / 2, Size.Height - 30);
            save.MouseClick += (o, e) => Save();

            Update(new S.ZPickupFilter());
        }

        /// <summary>The filter as the server last sent it (the 大补帖 拾取 table changes it from here).</summary>
        public static S.ZPickupFilter Last { get; private set; } = new S.ZPickupFilter();
        /// <summary>The server keeps a companion list (an older one sends none).</summary>
        public static bool ServerKeepsCompanionList { get; private set; }

        /// <summary>Shows what the server keeps (on entering the game and after every change).</summary>
        public void Update(S.ZPickupFilter p)
        {
            Last = p ?? new S.ZPickupFilter();
            ServerKeepsCompanionList = Last.CompanionSkipItems != null;
            GameScene.Game?.AssistBox?.PickupChanged();
            AutoAllowed = p.AutoPickupAllowed;
            AutoBox.Checked = p.AutoPickup;
            AutoOffLabel.Visible = !p.AutoPickupAllowed;
            foreach (var pair in RarityBoxes) pair.Value.Checked = p.SkipRarities?.Contains(pair.Key) == true;
            foreach (var pair in TypeBoxes) pair.Value.Checked = p.SkipTypes?.Contains(pair.Key) == true;
            ItemsBox.TextBox.Text = string.Join(",", (p.SkipItems ?? new List<int>())
                .Select(i => Globals.ItemInfoList?.Binding.FirstOrDefault(x => x.Index == i)?.ItemName).Where(n => n != null));
        }

        private void Save()
        {
            List<int> items = new();
            List<string> unknown = new();
            foreach (string raw in ItemsBox.TextBox.Text.Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                if (name.Length == 0) continue;
                var info = Globals.ItemInfoList.Binding.FirstOrDefault(x => string.Equals(x.ItemName, name, StringComparison.OrdinalIgnoreCase));
                if (info == null) unknown.Add(name);
                else if (!items.Contains(info.Index)) items.Add(info.Index);
            }
            if (unknown.Count > 0)
                GameScene.Game.ReceiveChat(string.Format(CEnvir.Language.PickupFilterUnknown, string.Join(", ", unknown)), MessageType.System);

            CEnvir.Enqueue(new C.ZPickupFilterSet
            {
                AutoPickup = AutoBox.Checked,
                SkipRarities = RarityBoxes.Where(p => p.Value.Checked).Select(p => p.Key).ToList(),
                SkipTypes = TypeBoxes.Where(p => p.Value.Checked).Select(p => p.Key).ToList(),
                SkipItems = items.Take(PickupFilter.MaxItems).ToList(),
                CompanionSkipItems = Last.CompanionSkipItems ?? new List<int>(),
            });
        }
    }
}
