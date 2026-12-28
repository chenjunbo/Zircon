using Client.Controls;
using Client.Envir;
using Client.Models;
using Client.UserModels;
using Library;
using Library.SystemModels;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using C = Library.Network.ClientPackets;
using S = Library.Network.ServerPackets;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 技能导师: the learnt skills with their level and the price of the next one (gold and two materials, or 元宝; skills
    /// on the server's advanced list only take 元宝). Opened by an NPC page with the SkillUpgrade dialog; the server checks
    /// everything again and answers with the new level (S.MagicLeveled) or a line in the chat box.
    /// </summary>
    public sealed class NPCSkillUpgradeDialog : DXWindow
    {
        public override WindowType Type => WindowType.None;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        /// <summary>The prices as the server last sent them (with the NPC page).</summary>
        public static S.ZZZZZZZSkillUpgradeInfo Info { get; private set; } = new S.ZZZZZZZSkillUpgradeInfo();

        private readonly AssistTable<ClientUserMagic> Table;
        private readonly DXLabel SelectedLabel, PriceLabel, OffLabel;
        public readonly DXButton GoldButton, GameGoldButton;
        public AssistTable<ClientUserMagic> SkillTable => Table;
        public IEnumerable<DXLabel> TextLabels => new[] { SelectedLabel, PriceLabel, OffLabel };
        private string ListKey;

        public NPCSkillUpgradeDialog()
        {
            TitleLabel.Text = Assist.Text("技能导师", "Skill Tutor");
            Movable = false;
            SetClientSize(new Size(430, 330));

            Table = new AssistTable<ClientUserMagic>(this, new Rectangle(ClientArea.X, ClientArea.Y, ClientArea.Width, 22 + 11 * 18),
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("技能", "Skill"), Width = 130, Text = m => m.Info.Name,
                    Colour = m => IsAdvanced(m) ? Color.Orange : Color.AntiqueWhite },
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("等级", "Level"), Width = 46, Text = m => m.Level.ToString() },
                new AssistTable<ClientUserMagic>.Column { Title = Assist.Text("下一级要", "Next level"), Width = ClientArea.Width - 130 - 46 - AssistTable<ClientUserMagic>.ScrollWidth - 4, Text = m => ShortPrice(m),
                    Colour = m => Color.Gray });
            Table.SelectedChanged += m => RefreshSelected();

            int y = Table.Location.Y + Table.Size.Height + 8;
            SelectedLabel = Label(ClientArea.X, y, Color.White);
            y += 20;
            PriceLabel = Label(ClientArea.X, y, Color.AntiqueWhite);
            y += 38;
            GoldButton = new DXButton { Parent = this, Label = { Text = Assist.Text("金币升级", "Gold") }, ButtonType = ButtonType.Default, Size = new Size(100, DefaultHeight), Location = new Point(ClientArea.X, y) };
            GoldButton.MouseClick += (o, e) => Upgrade(false);
            GameGoldButton = new DXButton { Parent = this, Label = { Text = Assist.Text("元宝升级", "Game gold") }, ButtonType = ButtonType.Default, Size = new Size(100, DefaultHeight), Location = new Point(ClientArea.X + 110, y) };
            GameGoldButton.MouseClick += (o, e) => Upgrade(true);
            OffLabel = Label(ClientArea.X + 220, y + 3, Color.Orange);
        }

        private DXLabel Label(int x, int y, Color colour) => new DXLabel
        {
            Parent = this, Outline = true, OutlineColour = Color.Black, IsControl = false, ForeColour = colour, Location = new Point(x, y), Text = "",
        };

        private static bool IsAdvanced(ClientUserMagic m) => Info.Advanced != null && Info.Advanced.Contains(m.Info.Magic);

        /// <summary>The price of the next level, or why there is none (null price: the top or not set).</summary>
        private static (long Gold, int First, int Second, int GameGold)? Price(ClientUserMagic m)
        {
            int next = m.Level + 1;
            if (Info.Gold == null || next > Info.Gold.Count || next > CEnvir.MagicMaxLevel) return null;
            int At(List<int> list) => list != null && next <= list.Count ? list[next - 1] : 0;
            return (Info.Gold[next - 1], At(Info.Item1Count), At(Info.Item2Count), At(Info.GameGold));
        }

        private static string GoldText((long Gold, int First, int Second, int GameGold) p)
        {
            var parts = new List<string>();
            if (p.Gold > 0) parts.Add(Assist.Text($"金币 {p.Gold:#,##0}", $"{p.Gold:#,##0} gold"));
            if (p.First > 0 && !string.IsNullOrEmpty(Info.Item1)) parts.Add($"{GameText.Show(GameText.Items, Info.Item1)} ×{p.First}");
            if (p.Second > 0 && !string.IsNullOrEmpty(Info.Item2)) parts.Add($"{GameText.Show(GameText.Items, Info.Item2)} ×{p.Second}");
            return parts.Count == 0 ? Assist.Text("免费", "free") : string.Join(" + ", parts);
        }

        private static string ShortPrice(ClientUserMagic m)
        {
            var p = Price(m);
            if (p == null) return m.Level >= CEnvir.MagicMaxLevel ? Assist.Text("已满级", "Top level") : Assist.Text("没有价格", "No price");
            if (IsAdvanced(m)) return p.Value.GameGold > 0 ? Assist.Text($"元宝 {p.Value.GameGold}", $"{p.Value.GameGold} game gold") : Assist.Text("不能升", "Not offered");
            return GoldText(p.Value) + (p.Value.GameGold > 0 ? Assist.Text($" 或 元宝 {p.Value.GameGold}", $" or {p.Value.GameGold} game gold") : "");
        }

        public void Update(S.ZZZZZZZSkillUpgradeInfo info)
        {
            Info = info ?? new S.ZZZZZZZSkillUpgradeInfo();
            RefreshList();
        }

        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            base.OnIsVisibleChanged(oValue, nValue);
            if (IsVisible) RefreshList();
        }

        /// <summary>The learnt skills (by school, then the game's order); after a level up the row changes in place.</summary>
        public void RefreshList()
        {
            var magics = GameScene.Game?.User?.Magics?.Values.Where(m => m?.Info != null)
                             .OrderBy(m => m.Info.School).ThenBy(m => m.Info.Index).ToList() ?? new List<ClientUserMagic>();
            string key = string.Join(",", magics.Select(m => m.Info.Index));
            if (key != ListKey)
            {
                ListKey = key;
                Table.SetItems(magics);
            }
            else Table.Refresh();
            RefreshSelected();
        }

        private void RefreshSelected()
        {
            ClientUserMagic m = Table.Selected;
            bool on = Info.Enabled;
            OffLabel.Text = on ? "" : Assist.Text("技能导师现在不开放", "The tutor is closed");
            if (m == null)
            {
                SelectedLabel.Text = Assist.Text("先点一个技能。", "Click a skill.");
                PriceLabel.Text = IsAdvancedNote();
                GoldButton.Enabled = GameGoldButton.Enabled = false;
                return;
            }
            var p = Price(m);
            SelectedLabel.Text = Assist.Text($"{m.Info.Name}：{m.Level} 级 → {m.Level + 1} 级", $"{m.Info.Name}: level {m.Level} → {m.Level + 1}");
            if (p == null)
            {
                SelectedLabel.Text = Assist.Text($"{m.Info.Name}：{m.Level} 级", $"{m.Info.Name}: level {m.Level}");
                PriceLabel.Text = m.Level >= CEnvir.MagicMaxLevel ? Assist.Text("已经是最高等级。", "It is at the top level.") : Assist.Text("这一级还没有价格。", "No price for this level.");
                GoldButton.Enabled = GameGoldButton.Enabled = false;
                return;
            }
            bool advanced = IsAdvanced(m);
            PriceLabel.Text = advanced
                ? Assist.Text($"高级技能，只能用元宝：{p.Value.GameGold}", $"Advanced: game gold only, {p.Value.GameGold}")
                : Assist.Text($"金币升级：{GoldText(p.Value)}\n元宝升级：{(p.Value.GameGold > 0 ? p.Value.GameGold.ToString() : "不能用元宝")}",
                              $"Gold: {GoldText(p.Value)}\nGame gold: {(p.Value.GameGold > 0 ? p.Value.GameGold.ToString() : "not offered")}");
            GoldButton.Enabled = on && !advanced;
            GameGoldButton.Enabled = on && p.Value.GameGold > 0;
        }

        private static string IsAdvancedNote() => Info.Advanced != null && Info.Advanced.Count > 0
            ? Assist.Text("橙色的是高级技能，只能用元宝升。", "Orange ones are advanced: game gold only.") : "";

        private void Upgrade(bool gameGold)
        {
            ClientUserMagic m = Table.Selected;
            if (m == null || GameScene.Game == null || GameScene.Game.Observer) return;
            CEnvir.Enqueue(new C.ZZZZZZZSkillUpgrade { MagicIndex = m.Info.Index, GameGold = gameGold });
        }
    }
}
