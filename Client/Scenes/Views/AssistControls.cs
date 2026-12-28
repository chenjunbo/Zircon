using Client.Controls;
using Client.Envir;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 大补帖 third round: a titled frame that groups the options of one subject (like the group boxes of the old
    /// assistants). Children are placed relative to the frame; the title sits on its top line.
    /// </summary>
    public sealed class AssistGroup : DXControl
    {
        public static readonly Color FrameColour = Color.FromArgb(110, 92, 58);
        public readonly DXLabel Title;
        /// <summary>Where the first row of options goes inside the frame.</summary>
        public const int Top = 14, Left = 10;

        public AssistGroup(DXControl parent, string title, Rectangle bounds)
        {
            Parent = parent;
            Location = bounds.Location;
            Size = bounds.Size;
            Border = true;
            BorderColour = FrameColour;
            PassThrough = true;
            Title = new DXLabel
            {
                Parent = parent, Outline = true, OutlineColour = Color.Black, IsControl = false, BackColour = Color.FromArgb(16, 12, 8),
                ForeColour = Color.Goldenrod, Text = " " + title + " ", Location = new Point(bounds.X + 10, bounds.Y - 7),
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Title != null && !Title.IsDisposed) Title.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 大补帖 third round: a scrolling table (header row, fixed rows that show the items from <see cref="Start"/>, a scroll
    /// bar). Columns are text, or tick boxes that change the item at once. Clicking a row selects it.
    /// </summary>
    public sealed class AssistTable<T> : DXControl where T : class
    {
        public sealed class Column
        {
            public string Title;
            public int Width;
            /// <summary>Text cells: what the cell shows.</summary>
            public Func<T, string> Text;
            public Func<T, Color> Colour;
            /// <summary>Tick cells: whether it is ticked, and what a click changes.</summary>
            public Func<T, bool> Get;
            public Action<T, bool> Set;
            public string Hint;
            /// <summary>Rows where the cell means nothing show it empty.</summary>
            public Func<T, bool> Applies;
            public bool IsCheck => Get != null;
        }

        public const int RowHeight = 18, HeaderHeight = 20, ScrollWidth = 14;
        public static readonly Color HeaderColour = Color.FromArgb(48, 38, 24), SelectedColour = Color.FromArgb(70, 56, 30), RowColour = Color.FromArgb(10, 8, 6);

        public readonly IReadOnlyList<Column> Columns;
        public IReadOnlyList<T> Items => ItemList;
        private List<T> ItemList = new();
        public int Start { get; private set; }
        public int VisibleRows => Rows.Length;
        public T Selected { get; private set; }
        public event Action<T> SelectedChanged;
        /// <summary>Called after a tick box changed an item (to save).</summary>
        public event Action<T> Changed;
        /// <summary>False: tick boxes cannot be changed (the server has the feature off).</summary>
        public bool Editable { get; set; } = true;

        private readonly RowControl[] Rows;
        public readonly DXVScrollBar Scroll;
        private bool Updating;

        private sealed class RowControl : DXControl
        {
            public T Item;
            public readonly List<DXControl> Cells = new();
        }

        public AssistTable(DXControl parent, Rectangle bounds, params Column[] columns)
        {
            Parent = parent;
            Location = bounds.Location;
            Size = bounds.Size;
            Border = true;
            BorderColour = AssistGroup.FrameColour;
            BackColour = RowColour;
            DrawTexture = true;
            Columns = columns;

            int x = 0;
            DXControl header = new DXControl { Parent = this, Location = new Point(0, 0), Size = new Size(Size.Width, HeaderHeight), BackColour = HeaderColour, DrawTexture = true, PassThrough = true };
            foreach (Column column in columns)
            {
                new DXLabel
                {
                    Parent = header, AutoSize = false, Location = new Point(x + 3, 2), Size = new Size(column.Width - 4, HeaderHeight - 2),
                    ForeColour = Color.Goldenrod, Outline = true, OutlineColour = Color.Black, Text = column.Title, Hint = column.Hint,
                };
                x += column.Width;
            }

            int count = Math.Max(1, (Size.Height - HeaderHeight - 2) / RowHeight);
            Rows = new RowControl[count];
            int rowWidth = Size.Width - ScrollWidth - 2;
            for (int i = 0; i < count; i++)
            {
                RowControl row = new RowControl { Parent = this, Location = new Point(1, HeaderHeight + 1 + i * RowHeight), Size = new Size(rowWidth, RowHeight), BackColour = RowColour, DrawTexture = true };
                RowControl captured = row;
                row.MouseClick += (o, e) => Select(captured.Item);
                x = 0;
                foreach (Column column in columns)
                {
                    if (column.IsCheck)
                    {
                        DXCheckBox box = new DXCheckBox { Parent = row, Hint = column.Hint };
                        box.Location = new Point(x + (column.Width - box.Size.Width) / 2, (RowHeight - box.Size.Height) / 2);
                        Column col = column;
                        box.CheckedChanged += (o, e) =>
                        {
                            if (Updating || captured.Item == null) return;
                            if (!Editable) { Refresh(); return; }
                            col.Set(captured.Item, box.Checked);
                            Changed?.Invoke(captured.Item);
                            Refresh();
                        };
                        row.Cells.Add(box);
                    }
                    else
                    {
                        DXLabel label = new DXLabel
                        {
                            Parent = row, AutoSize = false, Location = new Point(x + 3, 1), Size = new Size(column.Width - 4, RowHeight - 2),
                            ForeColour = Color.AntiqueWhite, Outline = true, OutlineColour = Color.Black, IsControl = false,
                        };
                        row.Cells.Add(label);
                    }
                    x += column.Width;
                }
                Rows[i] = row;
            }

            Scroll = new DXVScrollBar
            {
                Parent = this, Location = new Point(Size.Width - ScrollWidth - 1, HeaderHeight + 1),
                Size = new Size(ScrollWidth, Size.Height - HeaderHeight - 2), VisibleSize = count, Change = 3,
                BackColour = Color.Empty, Border = false,
                UpButton = { Index = 61, LibraryFile = LibraryFile.Interface },
                DownButton = { Index = 62, LibraryFile = LibraryFile.Interface },
                PositionBar = { Index = 60, LibraryFile = LibraryFile.Interface },
            };
            Scroll.ValueChanged += (o, e) => { Start = Scroll.Value; Refresh(); };
            MouseWheel += Scroll.DoMouseWheel;
            header.MouseWheel += Scroll.DoMouseWheel;
            foreach (RowControl row in Rows)
            {
                row.MouseWheel += Scroll.DoMouseWheel;
                foreach (DXControl cell in row.Cells) cell.MouseWheel += Scroll.DoMouseWheel;
            }
        }

        public void SetItems(IEnumerable<T> items)
        {
            ItemList = items.ToList();
            Scroll.MaxValue = ItemList.Count;
            Start = Math.Clamp(Start, 0, Math.Max(0, ItemList.Count - Rows.Length));
            Scroll.Value = Start;
            if (Selected != null && !ItemList.Contains(Selected)) Select(null);
            Refresh();
        }

        public void Select(T item)
        {
            if (ReferenceEquals(Selected, item)) return;
            Selected = item;
            Refresh();
            SelectedChanged?.Invoke(item);
        }

        /// <summary>Shows the items again (their values may have changed).</summary>
        public void Refresh()
        {
            Updating = true;
            try
            {
                for (int i = 0; i < Rows.Length; i++)
                {
                    RowControl row = Rows[i];
                    int index = Start + i;
                    T item = index < ItemList.Count ? ItemList[index] : null;
                    row.Item = item;
                    row.BackColour = item != null && ReferenceEquals(item, Selected) ? SelectedColour : RowColour;
                    for (int c = 0; c < Columns.Count; c++)
                    {
                        Column column = Columns[c];
                        DXControl cell = row.Cells[c];
                        cell.Visible = item != null && (column.Applies == null || column.Applies(item));
                        if (!cell.Visible) continue;
                        if (cell is DXCheckBox box)
                        {
                            box.Checked = column.Get(item);
                            box.ReadOnly = !Editable;
                        }
                        else if (cell is DXLabel label)
                        {
                            label.Text = column.Text?.Invoke(item) ?? "";
                            label.ForeColour = column.Colour?.Invoke(item) ?? Color.AntiqueWhite;
                        }
                    }
                }
            }
            finally { Updating = false; }
        }

        /// <summary>The row control showing this item (for tests).</summary>
        public int RowOf(T item)
        {
            for (int i = 0; i < Rows.Length; i++) if (Rows[i].Item != null && Equals(Rows[i].Item, item)) return i;
            return -1;
        }

        /// <summary>Clicks the tick box of a column on the row that shows this item (as a click would; for tests).</summary>
        public void Tick(T item, int column, bool value)
        {
            int row = RowOf(item);
            if (row < 0 || Rows[row].Cells[column] is not DXCheckBox box) return;
            box.Checked = value;
        }
    }
}
