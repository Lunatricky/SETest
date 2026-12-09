using System.Drawing;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>Colours from the HTML mock.</summary>
    static class Theme
    {
        public static readonly Color Bg = ColorTranslator.FromHtml("#14171c");
        public static readonly Color Panel = ColorTranslator.FromHtml("#1c2027");
        public static readonly Color Side = ColorTranslator.FromHtml("#171a20");
        public static readonly Color Line = ColorTranslator.FromHtml("#2b313b");
        public static readonly Color Txt = ColorTranslator.FromHtml("#d7dce3");
        public static readonly Color Dim = ColorTranslator.FromHtml("#8a93a0");
        public static readonly Color Acc = ColorTranslator.FromHtml("#4da3ff");
        public static readonly Color Ok = ColorTranslator.FromHtml("#3ecf8e");
        public static readonly Color Bad = ColorTranslator.FromHtml("#ff5c6c");
        public static readonly Color Warn = ColorTranslator.FromHtml("#f5b84a");
        /// <summary>v12: a blueprint that is only a subgrid / part of another (Duplicates tab).</summary>
        public static readonly Color Part = ColorTranslator.FromHtml("#c792ea");
        /// <summary>v12b: a blueprint docked in a much bigger build of another family (Duplicates tab).</summary>
        public static readonly Color Docked = ColorTranslator.FromHtml("#5ec8d8");
        public static readonly Color Sel = ColorTranslator.FromHtml("#222a35");
        public static readonly Color Btn = ColorTranslator.FromHtml("#2a3442");
        public static readonly Color BtnLine = ColorTranslator.FromHtml("#3a4658");
        public static readonly Color LogBg = ColorTranslator.FromHtml("#0e1014");
        public static readonly Font Ui = new Font("Segoe UI", 9f);
        public static readonly Font UiBold = new Font("Segoe UI Semibold", 10.5f);
        public static readonly Font Mono = new Font("Consolas", 9f);

        public static Button Button(string text, bool primary = false)
        {
            var b = new Button
            {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = primary ? Acc : Btn, ForeColor = primary ? ColorTranslator.FromHtml("#05121f") : Txt,
                Font = primary ? new Font("Segoe UI Semibold", 9f) : Ui, Padding = new Padding(6, 2, 6, 2), Margin = new Padding(0, 0, 8, 0),
            };
            b.FlatAppearance.BorderColor = primary ? Acc : BtnLine;
            return b;
        }

        public static Label Label(string text, Color? c = null, Font f = null)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = c ?? Txt, Font = f ?? Ui, Margin = new Padding(0, 6, 12, 0) };
        }

        public static void StyleGrid(DataGridView g)
        {
            g.BackgroundColor = Bg; g.BorderStyle = BorderStyle.None; g.GridColor = Line;
            g.EnableHeadersVisualStyles = false; g.RowHeadersVisible = false;
            g.ColumnHeadersDefaultCellStyle.BackColor = Bg; g.ColumnHeadersDefaultCellStyle.ForeColor = Dim;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Bg;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.DefaultCellStyle.BackColor = Bg; g.DefaultCellStyle.ForeColor = Txt;
            g.DefaultCellStyle.SelectionBackColor = Sel; g.DefaultCellStyle.SelectionForeColor = Txt;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.AllowUserToAddRows = false; g.AllowUserToDeleteRows = false; g.AllowUserToResizeRows = false;
            g.ReadOnly = true; g.SelectionMode = DataGridViewSelectionMode.FullRowSelect; g.MultiSelect = false;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            g.RowTemplate.Height = 30; g.ColumnHeadersHeight = 30;
            Checks.Attach(g);
        }

        public static void Dialog(Form f)
        {
            f.BackColor = Bg; f.ForeColor = Txt; f.Font = Ui;
            f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false;
            f.StartPosition = FormStartPosition.CenterParent; f.ShowInTaskbar = false;
        }
    }
}
