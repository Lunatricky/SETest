using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// Click-to-sort for every table in the window. A header click sorts by that column (again: toggles ascending / descending) and the
    /// header shows the arrow. Numbers, sizes ("1.2 MB", "350 KB / 438 KB"), percentages and dates ("2026-12-07 22:41") sort by value.
    /// Tables with group header rows (Library families, Duplicate groups, family headers in the blueprint chooser) keep each group
    /// together: the groups are ordered by their header row and the rows inside a group by the column.
    /// The chosen sort is kept when the table is refilled (refresh, incremental loading): call Apply() after filling.
    /// </summary>
    sealed class GridSort
    {
        static readonly ConditionalWeakTable<DataGridView, GridSort> Map = new ConditionalWeakTable<DataGridView, GridSort>();

        readonly DataGridView G;
        readonly Func<DataGridViewRow, bool> IsGroupHeader;
        string _col;
        bool _asc = true;
        bool _applying, _pending;

        GridSort(DataGridView g, Func<DataGridViewRow, bool> isGroupHeader)
        {
            G = g;
            IsGroupHeader = isGroupHeader;
            foreach (DataGridViewColumn c in g.Columns)
                if (Sortable(c)) c.SortMode = DataGridViewColumnSortMode.Programmatic;
            g.ColumnAdded += (o, e) => { if (Sortable(e.Column)) e.Column.SortMode = DataGridViewColumnSortMode.Programmatic; };
            g.ColumnHeaderMouseClick += OnHeaderClick;
            g.CellPainting += PaintArrow;
            // rows added one by one after the grid is shown: re-sort once the UI thread is idle again
            g.RowsAdded += (o, e) =>
            {
                if (_applying || _col == null || _pending || !g.IsHandleCreated) return;
                _pending = true;
                try { g.BeginInvoke((Action)(() => { _pending = false; if (!g.IsDisposed) ApplyNow(); })); } catch { _pending = false; }
            };
        }

        static bool Sortable(DataGridViewColumn c)
        {
            if (c is DataGridViewImageColumn || c is DataGridViewButtonColumn) return false;
            if (c is DataGridViewCheckBoxColumn && string.IsNullOrEmpty(c.HeaderText)) return false;
            return !string.IsNullOrEmpty(c.HeaderText);
        }

        /// <summary>Makes a grid sortable by its column headers. Safe to call twice.</summary>
        public static GridSort Enable(DataGridView g, Func<DataGridViewRow, bool> isGroupHeader = null)
        {
            GridSort s;
            if (Map.TryGetValue(g, out s)) return s;
            s = new GridSort(g, isGroupHeader);
            Map.Add(g, s);
            return s;
        }

        /// <summary>Re-applies the current sort after the rows were rebuilt (no-op when nothing is sorted).</summary>
        public static void Apply(DataGridView g)
        {
            GridSort s;
            if (g != null && Map.TryGetValue(g, out s)) s.ApplyNow();
        }

        public string Column { get { return _col; } }
        public bool Ascending { get { return _asc; } }

        /// <summary>Sorts by a column as a header click would.</summary>
        public void SortBy(string col, bool asc)
        {
            _col = col; _asc = asc;
            ApplyNow();
        }

        void OnHeaderClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.ColumnIndex < 0) return;
            var c = G.Columns[e.ColumnIndex];
            if (!Sortable(c)) return;
            if (_col == c.Name) _asc = !_asc;
            else { _col = c.Name; _asc = true; }
            ApplyNow();
        }

        void ApplyNow()
        {
            if (_col == null || !G.Columns.Contains(_col) || G.DataSource != null) { UpdateGlyphs(); return; }
            var rows = G.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow).ToList();
            if (rows.Count < 2) { UpdateGlyphs(); return; }
            // keep the selection / current cell by row object
            var current = G.CurrentCell == null ? null : G.CurrentCell.OwningRow;
            int currentCol = G.CurrentCell == null ? 0 : G.CurrentCell.ColumnIndex;
            var selected = rows.Where(r => r.Selected).ToList();

            // split into groups: a group header row starts a group; rows before the first header form their own group
            var groups = new List<Tuple<DataGridViewRow, List<DataGridViewRow>>>();
            Tuple<DataGridViewRow, List<DataGridViewRow>> cur = null;
            foreach (var r in rows)
            {
                bool header = IsGroupHeader != null && IsGroupHeader(r);
                if (header || cur == null) { cur = Tuple.Create(header ? r : null, new List<DataGridViewRow>()); groups.Add(cur); }
                if (!header) cur.Item2.Add(r);
            }
            Comparison<DataGridViewRow> cmp = (a, b) => CompareRows(a, b, _col);
            foreach (var g in groups) StableSort(g.Item2, cmp);
            if (groups.Count > 1 && groups.Any(g => g.Item1 != null))
                StableSort(groups, (a, b) =>
                {
                    var ka = a.Item1 ?? a.Item2.FirstOrDefault();
                    var kb = b.Item1 ?? b.Item2.FirstOrDefault();
                    if (ka == null || kb == null) return 0;
                    // a header row with nothing in this column: order groups by their first member instead
                    if (a.Item1 != null && b.Item1 != null && IsBlank(a.Item1, _col) && IsBlank(b.Item1, _col) && a.Item2.Count > 0 && b.Item2.Count > 0) { ka = a.Item2[0]; kb = b.Item2[0]; }
                    return CompareRows(ka, kb, _col);
                });
            var ordered = new List<DataGridViewRow>();
            foreach (var g in groups) { if (g.Item1 != null) ordered.Add(g.Item1); ordered.AddRange(g.Item2); }

            _applying = true;
            try
            {
                G.SuspendLayout();
                G.Rows.Clear();
                G.Rows.AddRange(ordered.ToArray());
                G.ResumeLayout();
                if (current != null && current.DataGridView == G && currentCol < G.Columns.Count && G.Columns[currentCol].Visible)
                    try { G.CurrentCell = current.Cells[currentCol]; } catch { }
                foreach (var r in selected) if (r.DataGridView == G) r.Selected = true;
            }
            finally { _applying = false; }
            UpdateGlyphs();
        }

        static void StableSort<T>(List<T> list, Comparison<T> cmp)
        {
            var idx = Enumerable.Range(0, list.Count).OrderBy(i => i).ToList();
            idx.Sort((i, j) => { int c = cmp(list[i], list[j]); return c != 0 ? c : i.CompareTo(j); });
            var copy = idx.Select(i => list[i]).ToList();
            list.Clear();
            list.AddRange(copy);
        }

        bool IsBlank(DataGridViewRow r, string col)
        {
            var v = r.Cells[col].Value;
            return v == null || (v is string && ((string)v).Trim().Length == 0);
        }

        int CompareRows(DataGridViewRow a, DataGridViewRow b, string col)
        {
            var ca = a.Cells[col]; var cb = b.Cells[col];
            object va = ca.Tag ?? ca.Value, vb = cb.Tag ?? cb.Value;
            var ka = KeyOf(va); var kb = KeyOf(vb);
            if (ka == null || kb == null) return ka == null && kb == null ? 0 : ka == null ? 1 : -1;   // blanks last either way
            int c = CompareValues(va, vb);
            return _asc ? c : -c;
        }

        static readonly Regex NumRx = new Regex(@"^[#\s]*(-?\d+(?:[.,]\d+)?)\s*(%|B|KB|MB|GB)?\b", RegexOptions.IgnoreCase);
        static readonly Regex DateRx = new Regex(@"^\d{4}-\d{2}-\d{2}([ T]\d{2}:\d{2}(:\d{2})?)?$");

        /// <summary>Sort key of a cell text: a number (with size unit, % or #n), a date, or the text itself.</summary>
        public static object KeyOf(object v)
        {
            if (v == null || v == DBNull.Value) return null;
            if (v is DateTime || v is bool || v is IComparable && !(v is string)) return v;
            var s = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
            if (s.Length == 0) return null;
            DateTime d;
            if (DateRx.IsMatch(s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            var m = NumRx.Match(s);
            if (m.Success)
            {
                double n;
                if (double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n))
                {
                    switch (m.Groups[2].Value.ToUpperInvariant())
                    {
                        case "KB": n *= 1024; break;
                        case "MB": n *= 1048576; break;
                        case "GB": n *= 1073741824; break;
                    }
                    return n;
                }
            }
            // leading symbols (★ ▸ ▾ ◆) and indentation don't count for text order
            return s.TrimStart(' ', '★', '▸', '▾', '◆', '·');
        }

        public static int CompareValues(object a, object b)
        {
            var ka = KeyOf(a); var kb = KeyOf(b);
            if (ka == null && kb == null) return 0;
            if (ka == null) return 1;   // blanks last
            if (kb == null) return -1;
            if (ka is double || kb is double)
            {
                double da, db;
                if (TryNum(ka, out da) && TryNum(kb, out db)) return da.CompareTo(db);
            }
            if (ka is DateTime && kb is DateTime) return ((DateTime)ka).CompareTo((DateTime)kb);
            if (ka is bool && kb is bool) return ((bool)ka).CompareTo((bool)kb);
            return string.Compare(Convert.ToString(ka), Convert.ToString(kb), StringComparison.OrdinalIgnoreCase);
        }

        static bool TryNum(object k, out double d)
        {
            if (k is double) { d = (double)k; return true; }
            if (k is int) { d = (int)k; return true; }
            if (k is long) { d = (long)k; return true; }
            d = 0; return false;
        }

        void UpdateGlyphs()
        {
            G.Invalidate();
        }

        /// <summary>Draws the sort arrow ourselves: with the dark header style (visual styles off) the built-in glyph is not shown.</summary>
        void PaintArrow(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex != -1 || e.ColumnIndex < 0 || _col == null) return;
            var c = G.Columns[e.ColumnIndex];
            if (c.Name != _col) return;
            e.Paint(e.ClipBounds, DataGridViewPaintParts.All);
            int size = 5;
            int x = e.CellBounds.Right - 14, y = e.CellBounds.Top + e.CellBounds.Height / 2;
            var pts = _asc
                ? new[] { new System.Drawing.Point(x - size, y + size / 2), new System.Drawing.Point(x + size, y + size / 2), new System.Drawing.Point(x, y - size / 2 - 1) }
                : new[] { new System.Drawing.Point(x - size, y - size / 2), new System.Drawing.Point(x + size, y - size / 2), new System.Drawing.Point(x, y + size / 2 + 1) };
            using (var b = new System.Drawing.SolidBrush(Theme.Acc)) e.Graphics.FillPolygon(b, pts);
            e.Handled = true;
        }
    }

    /// <summary>Click-to-sort for ListView tables (legacy dialogs): header click toggles, arrow in the header text.</summary>
    sealed class ListSort : System.Collections.IComparer
    {
        static readonly ConditionalWeakTable<ListView, ListSort> Map = new ConditionalWeakTable<ListView, ListSort>();
        readonly ListView L;
        readonly string[] Heads;
        int _col = -1;
        bool _asc = true;

        ListSort(ListView l)
        {
            L = l;
            Heads = l.Columns.Cast<ColumnHeader>().Select(c => c.Text).ToArray();
            l.HeaderStyle = ColumnHeaderStyle.Clickable;
            l.ColumnClick += (o, e) =>
            {
                if (_col == e.Column) _asc = !_asc; else { _col = e.Column; _asc = true; }
                Apply();
            };
        }

        public static void Enable(ListView l)
        {
            ListSort s;
            if (!Map.TryGetValue(l, out s)) Map.Add(l, new ListSort(l));
        }

        public static void Apply(ListView l)
        {
            ListSort s;
            if (l != null && Map.TryGetValue(l, out s)) s.Apply();
        }

        void Apply()
        {
            if (_col < 0) return;
            L.ListViewItemSorter = this;
            L.Sort();
            for (int i = 0; i < L.Columns.Count && i < Heads.Length; i++)
                L.Columns[i].Text = Heads[i] + (i == _col ? (_asc ? "  ▲" : "  ▼") : "");
        }

        public int Compare(object x, object y)
        {
            var a = (ListViewItem)x; var b = (ListViewItem)y;
            string ta = _col < a.SubItems.Count ? a.SubItems[_col].Text : "", tb = _col < b.SubItems.Count ? b.SubItems[_col].Text : "";
            int c = GridSort.CompareValues(ta, tb);
            return _asc ? c : -c;
        }
    }
}
