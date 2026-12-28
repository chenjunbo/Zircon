using Client.Controls;
using Client.Envir;
using Client.Models;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;

namespace Client.Scenes.Views
{
    /// <summary>大补帖 third round: the 拾取 page's item table. 极品提示 and 不显名 are kept on this computer; 不拾取 and 宠物不拾取
    /// are the server's pickup filter (the same as the pickup window's item list), sent at each tick.</summary>
    public sealed partial class AssistDialog
    {
        private AssistTable<ItemInfo> ItemTable;
        private DXComboBox ItemTypeBox;
        private DXTextBox ItemSearchBox;
        private DXCheckBox ItemSetOnlyBox, AutoPickupBox;
        private DXLabel AutoPickupOffLabel;
        private int ItemListCount = -1;
        private string ItemFilter = "";

        public AssistTable<ItemInfo> ItemsTable => ItemTable;

        private static List<int> SkipList => PickupFilterDialog.Last.SkipItems ??= new List<int>();
        private static List<int> CompanionList => PickupFilterDialog.Last.CompanionSkipItems ??= new List<int>();

        private static Color RarityColour(ItemInfo info) => info.Rarity switch
        {
            Rarity.Elite => Color.MediumPurple,
            Rarity.Superior => Color.PaleGreen,
            _ => Color.AntiqueWhite,
        };

        private void BuildItemTable(DXTab tab, int width)
        {
            AutoPickupBox = new DXCheckBox { Parent = tab, Location = new Point(ColumnLeft, 9), Hint = Assist.Text("服务器替你捡身边想要的东西（不拾取的不捡）", "The server picks up wanted items around you") };
            DXLabel auto = Text(tab, Assist.Text("自动拾取", "Auto pickup"), ColumnLeft + 17, 9, Color.White);
            auto.IsControl = true;
            auto.MouseClick += (o, e) => AutoPickupBox.Checked = !AutoPickupBox.Checked;
            AutoPickupBox.CheckedChanged += (o, e) => { if (!Updating) SendPickup(null, null, false, AutoPickupBox.Checked); };
            AutoPickupOffLabel = Text(tab, Assist.Text("（服务器没开放）", "(off on this server)"), ColumnLeft + 90, 9, Color.Orange);
            Button(tab, Assist.Text("按类别、品质设置", "By type and quality"), ColumnLeft + width - 130, 6, 130,
                Assist.Text("打开拾取设置：整类、整个品质都不捡", "Opens the pickup window: whole types or qualities"))
                .MouseClick += (o, e) => { if (GameScene.Game?.PickupFilterBox != null) GameScene.Game.PickupFilterBox.Visible = true; };

            int y = 32;
            ItemTypeBox = new DXComboBox { Parent = tab, Location = new Point(ColumnLeft, y), Size = new Size(110, DXComboBox.DefaultNormalHeight) };
            new DXListBoxItem { Parent = ItemTypeBox.ListBox, Label = { Text = Assist.Text("全部类别", "All types") }, Item = -1 };
            foreach (ItemType type in Enum.GetValues(typeof(ItemType)))
                if (type is not (ItemType.Nothing or ItemType.System))
                    new DXListBoxItem { Parent = ItemTypeBox.ListBox, Label = { Text = PickupFilterDialog.TypeName(type) }, Item = (int)type };
            ItemTypeBox.ListBox.SelectItem(-1);
            ItemTypeBox.SelectedItemChanged += (o, e) => FillItems();
            Text(tab, Assist.Text("搜索", "Search"), ColumnLeft + 122, y + 1);
            ItemSearchBox = new DXTextBox { Parent = tab, Border = true, BorderColour = Constants.PrimaryColour, Location = new Point(ColumnLeft + 158, y), Size = new Size(140, 18) };
            ItemSearchBox.TextBox.MaxLength = 30;
            ItemSearchBox.InputTextChanged += (o, e) => { ItemFilter = ItemSearchBox.TextBox.Text.Trim(); FillItems(); };
            ItemSetOnlyBox = new DXCheckBox { Parent = tab, Location = new Point(ColumnLeft + 312, y + 1) };
            DXLabel setOnly = Text(tab, Assist.Text("只看设过的", "Set ones only"), ColumnLeft + 329, y + 1, Color.White);
            setOnly.IsControl = true;
            setOnly.MouseClick += (o, e) => ItemSetOnlyBox.Checked = !ItemSetOnlyBox.Checked;
            ItemSetOnlyBox.CheckedChanged += (o, e) => FillItems();
            Button(tab, Assist.Text("重置", "Reset"), ColumnLeft + width - 70, y - 1, 70,
                Assist.Text("所有物品的四个勾都去掉（3 秒内连点两下）；按类别、品质的设置不动", "Clears the four ticks of every item (click twice within 3 seconds); types and qualities stay"))
                .MouseClick += (o, e) => ResetItems();

            ItemTable = new AssistTable<ItemInfo>(tab, new Rectangle(ColumnLeft, 56, width, 22 + 15 * 18),
                new AssistTable<ItemInfo>.Column { Title = Assist.Text("物品名称", "Item"), Width = 160, Text = i => i.ItemName, Colour = RarityColour },
                new AssistTable<ItemInfo>.Column { Title = Assist.Text("类别", "Type"), Width = 84, Text = i => PickupFilterDialog.TypeName(i.ItemType), Colour = i => Color.Gray },
                new AssistTable<ItemInfo>.Column
                {
                    Title = Assist.Text("极品提示", "Alert"), Width = 64, Applies = i => Assist.Rules.Display,
                    Hint = Assist.Text("附近地上出现它时在聊天框提示（高级、稀世的本来就提示）", "Tells you when it lies nearby (superior and elite always do)"),
                    Get = i => Assist.Settings.AlertItems.Contains(i.Index),
                    Set = (i, v) => Assist.Set(s => { if (v) s.AlertItems.Add(i.Index); else s.AlertItems.Remove(i.Index); }),
                },
                new AssistTable<ItemInfo>.Column
                {
                    Title = Assist.Text("不拾取", "Leave"), Width = 58,
                    Hint = Assist.Text("自动拾取和挂机都不捡它（存在服务器上，和拾取设置里的物品名单是同一个）", "Automatic pickup and auto-hunt leave it (kept on the server)"),
                    Get = i => SkipList.Contains(i.Index), Set = (i, v) => SendPickup(SkipList, i.Index, v, null),
                },
                new AssistTable<ItemInfo>.Column
                {
                    Title = Assist.Text("不显名", "No name"), Width = 58, Applies = i => Assist.Rules.Display,
                    Hint = Assist.Text("地上不显示它的名字", "Its name is not shown on the ground"),
                    Get = i => Assist.Settings.HideItemNames.Contains(i.Index),
                    Set = (i, v) => { Assist.Set(s => { if (v) s.HideItemNames.Add(i.Index); else s.HideItemNames.Remove(i.Index); }); Assist.HiddenNamesChanged(); },
                },
                new AssistTable<ItemInfo>.Column
                {
                    Title = Assist.Text("宠物不拾取", "Pet leaves"), Width = 76, Applies = i => PickupFilterDialog.ServerKeepsCompanionList,
                    Hint = Assist.Text("伙伴不捡它（存在服务器上）", "The companion leaves it (kept on the server)"),
                    Get = i => CompanionList.Contains(i.Index), Set = (i, v) => SendPickup(CompanionList, i.Index, v, null),
                });
        }

        /// <summary>Sends the pickup filter with one item added or taken out of a list (or automatic pickup switched), quietly.
        /// The table shows the change at once; the server's answer replaces it.</summary>
        private void SendPickup(List<int> list, int? index, bool add, bool? auto)
        {
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return;
            var last = PickupFilterDialog.Last;
            if (list != null && index.HasValue)
            {
                if (add && !list.Contains(index.Value))
                {
                    if (list.Count >= PickupFilter.MaxItems)
                    {
                        GameScene.Game.ReceiveChat(Assist.Text($"[大补帖] 最多设 {PickupFilter.MaxItems} 种物品。", $"[Assist] At most {PickupFilter.MaxItems} items."), MessageType.System);
                        ItemTable.Refresh();
                        return;
                    }
                    list.Add(index.Value);
                }
                if (!add) list.Remove(index.Value);
            }
            if (auto.HasValue) last.AutoPickup = auto.Value;
            CEnvir.Enqueue(new C.ZPickupFilterSet
            {
                AutoPickup = last.AutoPickup,
                SkipTypes = last.SkipTypes ?? new List<ItemType>(),
                SkipRarities = last.SkipRarities ?? new List<Rarity>(),
                SkipItems = SkipList.ToList(),
                CompanionSkipItems = CompanionList.ToList(),
                Quiet = true,
            });
            ItemTable.Refresh();
        }

        private DateTime ItemResetArmed;

        /// <summary>重置: every item's ticks off (the alert and hidden names here, the two lists on the server); a second click
        /// within 3 seconds does it.</summary>
        public void ResetItems(bool confirmed = false)
        {
            if (GameScene.Game == null || GameScene.Game.Observer || MapObject.User == null) return; // watching: not one's own lists
            if (!confirmed && CEnvir.Now > ItemResetArmed)
            {
                ItemResetArmed = CEnvir.Now.AddSeconds(3);
                GameScene.Game?.ReceiveChat(Assist.Text("再点一下「重置」，所有物品的勾都去掉。", "Click \"Reset\" again to clear every item's ticks."), MessageType.Hint);
                return;
            }
            ItemResetArmed = DateTime.MinValue;
            if (Assist.Rules.Display)
            {
                Assist.Set(s => { s.AlertItems.Clear(); s.HideItemNames.Clear(); });
                Assist.HiddenNamesChanged();
            }
            if (SkipList.Count > 0 || (PickupFilterDialog.ServerKeepsCompanionList && CompanionList.Count > 0))
            {
                SkipList.Clear();
                if (PickupFilterDialog.ServerKeepsCompanionList) CompanionList.Clear();
                SendPickup(null, null, false, null);
            }
            if (ItemSetOnlyBox.Checked) FillItems(); else ItemTable.Refresh();
        }

        /// <summary>The server sent its filter (entering the game, a change from here or from the pickup window).</summary>
        public void PickupChanged()
        {
            if (ItemTable == null) return;
            bool was = Updating;
            Updating = true;
            try
            {
                AutoPickupBox.Checked = PickupFilterDialog.Last.AutoPickup;
                AutoPickupOffLabel.Visible = !PickupFilterDialog.Last.AutoPickupAllowed;
            }
            finally { Updating = was; }
            if (ItemSetOnlyBox.Checked) FillItems(); else ItemTable.Refresh();
        }

        private bool ItemIsSet(ItemInfo info) => Assist.Settings.AlertItems.Contains(info.Index) || Assist.Settings.HideItemNames.Contains(info.Index)
                                                 || SkipList.Contains(info.Index) || CompanionList.Contains(info.Index);

        /// <summary>Shows the items of the chosen type matching the search (by type, then the game's order).</summary>
        private void FillItems()
        {
            if (ItemTable == null) return;
            var all = Globals.ItemInfoList?.Binding;
            ItemListCount = all?.Count ?? 0;
            IEnumerable<ItemInfo> list = all?.Where(x => !string.IsNullOrEmpty(x.ItemName) && x.ItemType is not (ItemType.Nothing or ItemType.System)) ?? Enumerable.Empty<ItemInfo>();
            if (ItemTypeBox.SelectedItem is int type && type >= 0) list = list.Where(x => (int)x.ItemType == type);
            if (ItemFilter.Length > 0) list = list.Where(x => x.ItemName.Contains(ItemFilter, StringComparison.OrdinalIgnoreCase));
            if (ItemSetOnlyBox.Checked) list = list.Where(ItemIsSet);
            ItemTable.SetItems(list.OrderBy(x => x.ItemType).ThenBy(x => x.Index));
        }

        private void RefreshItems()
        {
            if (ItemTable == null) return;
            if ((Globals.ItemInfoList?.Binding?.Count ?? 0) != ItemListCount) FillItems();
            else ItemTable.Refresh();
            AutoPickupBox.Checked = PickupFilterDialog.Last.AutoPickup;
            AutoPickupOffLabel.Visible = !PickupFilterDialog.Last.AutoPickupAllowed;
        }
    }
}
