using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// The one check box the whole app uses. Grids with check box columns (library, Find blueprints, project finder,
    /// Assign script, Projections, duplicate families) and the scripts panel all draw the same glyph from here, so a
    /// selected row is always visible on the dark theme (the stock glyph of a read-only grid is drawn disabled and
    /// nearly invisible there) and a programmatic change repaints at once.
    /// </summary>
    public static class Checks
    {
        public const int Size = 16;

        /// <summary>The glyph, centred in a cell or list row.</summary>
        public static Rectangle BoxIn(Rectangle cell)
        {
            return new Rectangle(cell.X + (cell.Width - Size) / 2, cell.Y + (cell.Height - Size) / 2, Size, Size);
        }

        /// <summary>Draws one check box: blue with a dark check when selected, a dash when mixed, an empty outline when not.</summary>
        public static void Draw(Graphics g, Rectangle box, CheckState state)
        {
            var old = g.SmoothingMode;
            var on = state != CheckState.Unchecked;
            using (var b = new SolidBrush(on ? Theme.Acc : Theme.Bg)) g.FillRectangle(b, box);
            using (var pen = new Pen(on ? Theme.Acc : Theme.Dim, 1.5f)) g.DrawRectangle(pen, new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (state == CheckState.Checked)
                using (var pen = new Pen(Theme.Bg, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new Point(box.X + 3, box.Y + 8), new Point(box.X + 6, box.Y + 11), new Point(box.X + 12, box.Y + 4) });
            else if (state == CheckState.Indeterminate)
                using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, box.X + 4, box.Y + 7, box.Width - 8, 3);
            g.SmoothingMode = old;
        }

        /// <summary>The state a cell value stands for: a bool, a CheckState, or anything else (unchecked).</summary>
        public static CheckState StateOf(object v)
        {
            if (v is bool) return (bool)v ? CheckState.Checked : CheckState.Unchecked;
            if (v is CheckState) return (CheckState)v;
            return CheckState.Unchecked;
        }

        /// <summary>
        /// Makes every check box column of the grid draw with <see cref="Draw"/> and repaint when a value is set from code.
        /// Called once from <see cref="Theme.StyleGrid"/>, so every grid gets it; the grids keep their own click handlers.
        /// </summary>
        public static void Attach(DataGridView grid)
        {
            grid.CellPainting += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || !(grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn)) return;
                e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border | DataGridViewPaintParts.SelectionBackground);
                Draw(e.Graphics, BoxIn(e.CellBounds), StateOf(e.Value));
                e.Handled = true;
            };
            grid.CellValueChanged += (o, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0) grid.InvalidateCell(e.ColumnIndex, e.RowIndex);
            };
            // a value set from code (select all, select none) repaints the whole column, not just what the grid thinks changed
            grid.RowsAdded += (o, e) => grid.Invalidate();
        }

        /// <summary>Sets one row's check cell and repaints it.</summary>
        public static void Set(DataGridView grid, int row, object value)
        {
            if (row < 0 || row >= grid.Rows.Count) return;
            grid.Rows[row].Cells["tick"].Value = value;
            grid.InvalidateRow(row);
        }
    }
}
