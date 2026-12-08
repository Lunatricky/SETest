using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Lists programmable blocks (name, grid, current script stamp) and returns the chosen ones.
    /// Extended multi-select: Shift for a range, Ctrl to toggle, Ctrl+A for all.</summary>
    class PickerForm : Form
    {
        readonly ListView _list;
        readonly List<PbInfo> _blocks;
        readonly Button _ok;
        readonly string _okBase;
        public List<PbInfo> Selected
        {
            get
            {
                var list = new List<PbInfo>();
                foreach (int i in _list.SelectedIndices) list.Add(_blocks[i]);
                return list;
            }
        }

        public PickerForm(string title, string info, IEnumerable<PbInfo> blocks, string okText, string cancelText = "Cancel")
        {
            _blocks = blocks.ToList();
            _okBase = okText;
            Theme.Dialog(this);
            Text = title; ClientSize = new System.Drawing.Size(820, 400);
            var lbl = new Label { Text = info, Dock = DockStyle.Top, Height = 62, Padding = new Padding(12, 10, 12, 0), ForeColor = Theme.Txt };
            _list = new ListView
            {
                View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false, Dock = DockStyle.Fill,
                BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Clickable,
            };
            _list.Columns.Add("Block", 250); _list.Columns.Add("Grid / location (projections: Projector \"X\" > grid Y)", 300); _list.Columns.Add("Script in it now (first line stamp)", 340);
            ListSort.Enable(_list);
            foreach (var b in _blocks)
            {
                var it = new ListViewItem(new[] { b.Name + (b.HasCustomName ? "" : "  (default name)"), b.Grid, b.ScriptSummary });
                if (b.StampCode != null) it.ForeColor = Theme.Warn;
                _list.Items.Add(it);
            }
            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            _ok = Theme.Button(okText, true); _ok.DialogResult = DialogResult.OK;
            var cancel = Theme.Button(string.IsNullOrEmpty(cancelText) ? "Cancel" : cancelText); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(_ok);
            AcceptButton = _ok; CancelButton = cancel;
            _list.SelectedIndexChanged += (s, e) => UpdateOk();
            _list.KeyDown += (s, e) =>
            {
                if (!(e.Control && e.KeyCode == Keys.A)) return;
                e.Handled = true; e.SuppressKeyPress = true;
                _list.BeginUpdate();
                foreach (ListViewItem it in _list.Items) it.Selected = true;
                _list.EndUpdate();
            };
            _list.DoubleClick += (s, e) => { if (Selected.Count > 0) { DialogResult = DialogResult.OK; Close(); } };
            Controls.Add(_list); Controls.Add(lbl); Controls.Add(bar);
            UpdateOk();
        }

        void UpdateOk()
        {
            int n = _list.SelectedIndices.Count;
            _ok.Enabled = n > 0;
            _ok.Text = n > 1 ? _okBase + " (" + n + ")" : _okBase;
        }
    }

    /// <summary>"Push to all N tagged blocks" / "Choose one" / Cancel.</summary>
    class AllOrOneForm : Form
    {
        public bool All;
        public AllOrOneForm(string bpName, string tag, int n)
        {
            Theme.Dialog(this);
            Text = "Several " + tag + " blocks"; ClientSize = new System.Drawing.Size(460, 130);
            var lbl = new Label { Text = n + " programmable blocks in " + bpName + " are tagged " + tag + ".\nPush to all of them, or choose which ones?", Dock = DockStyle.Top, Height = 64, Padding = new Padding(14, 14, 14, 0) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var all = Theme.Button("Push to all " + n, true);
            var one = Theme.Button("Choose…");
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            all.Click += (s, e) => { All = true; DialogResult = DialogResult.OK; };
            one.Click += (s, e) => { All = false; DialogResult = DialogResult.OK; };
            bar.Controls.Add(cancel); bar.Controls.Add(one); bar.Controls.Add(all);
            CancelButton = cancel;
            Controls.Add(lbl); Controls.Add(bar);
        }
    }

    /// <summary>Any blueprint: sortable, filterable grid over the cached index (see BlueprintIndex).</summary>
    partial class BlueprintChooser : Form
    {
        class Row
        {
            public BpEntry E;
            /// <summary>Family header row (E is null).</summary>
            public FamilyInfo Fam;
            public string HeaderText;
            public bool IsHeader { get { return E == null; } }
            public string Star { get { return E == null ? "" : E.Canonical ? "★" : ""; } }
            public string Name { get { return E == null ? HeaderText : E.Name; } }
            public DateTime? Created { get { return E == null ? (DateTime?)null : E.Created; } }
            public DateTime? Changed { get { return E == null ? (DateTime?)null : E.Changed; } }
            public long? Size { get { return E == null ? (long?)(Fam != null ? Fam.Bytes : 0) : E.FolderBytes; } }
            public string GridSize { get { return E == null ? "" : E.GridSize; } }
            public int? Grids { get { return E == null ? (int?)null : E.Grids; } }
            public int? Blocks { get { return E == null ? (int?)null : E.Blocks; } }
            public string Scripts { get; set; }
            public string Notes
            {
                get
                {
                    if (E == null) return "";
                    var parts = new List<string>();
                    if (E.SidecarMissing) parts.Add("SIDECAR MISSING");
                    if (E.Tags.Count > 0) parts.Add(string.Join(", ", E.Tags));
                    if (!string.IsNullOrEmpty(E.Notes)) parts.Add(E.Notes.Replace("\r", " ").Replace("\n", " "));
                    if (!string.IsNullOrEmpty(E.Source)) parts.Add("from " + E.Source);
                    return string.Join(" · ", parts);
                }
            }
            public bool HasTagged;
        }

        readonly BlueprintIndex _index;
        readonly IList<Project> _projects;
        readonly Pusher _pusher;
        readonly string _preferredCode, _prefix;
        /// <summary>Set after a successful Make test copy (destination folder). The owner then offers to tag and push.</summary>
        public string CopiedDir { get; private set; }
        public Project CopiedProject { get; private set; }
        readonly TextBox _name;
        readonly DateTimePicker _cFrom, _cTo, _mFrom, _mTo;
        readonly NumericUpDown _sMin, _sMax;
        readonly CheckBox _hasPb, _hasTagged, _families, _multiOnly, _onlyKept;
        readonly FlowLayoutPanel _famBar;
        readonly Label _status;
        readonly DataGridView _grid;
        readonly Button _refresh;
        string _sortCol = "Changed";
        bool _sortAsc;
        string _keep;
        bool _closed;
        readonly Action _onUpdated;
        readonly Action<IndexStats> _onDone;
        List<Row> _shown = new List<Row>();
        public string Selected { get { var r = Current(); return r == null || r.IsHeader ? null : r.Name; } }

        Row Current() { return _grid.CurrentRow == null ? null : _grid.CurrentRow.DataBoundItem as Row; }

        public BlueprintChooser(BlueprintIndex index, IList<Project> projects, Pusher pusher = null, string preferredCode = null, string prefix = null, bool families = false)
        {
            _index = index; _projects = projects; _pusher = pusher; _preferredCode = preferredCode; _prefix = prefix ?? "TEST-";
            Theme.Dialog(this);
            Text = "Push to another blueprint"; ClientSize = new System.Drawing.Size(1180, 660); MinimumSize = new System.Drawing.Size(900, 400);
            var tip = new ToolTip();
            Func<Control, Control> pad = c => { c.Margin = new Padding(0, 4, 10, 0); return c; };
            Func<string, Label> lab = t => new Label { Text = t, AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 9, 4, 0) };
            Func<DateTimePicker> dtp = () => new DateTimePicker { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 112, Margin = new Padding(0, 4, 6, 0) };
            Func<NumericUpDown> num = () => new NumericUpDown { Width = 66, Minimum = 0, Maximum = 100000, DecimalPlaces = 1, Increment = 1, Margin = new Padding(0, 4, 6, 0), BackColor = Theme.Panel, ForeColor = Theme.Txt, Value = 0 };

            _name = new TextBox { Width = 220, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 5, 14, 0) };
            _hasPb = new CheckBox { Text = "Has PB", AutoSize = true, Margin = new Padding(0, 6, 12, 0) };
            _hasTagged = new CheckBox { Text = "Has tagged PB", AutoSize = true, Margin = new Padding(0, 6, 12, 0) };
            tip.SetToolTip(_hasTagged, "A programmable block whose name contains the tag of one of your open projects, such as [FS].");
            var reset = Theme.Button("Reset filters"); reset.Margin = new Padding(0, 2, 8, 0);
            _refresh = Theme.Button("Refresh index"); _refresh.Margin = new Padding(0, 2, 8, 0);
            tip.SetToolTip(_refresh, "Re-reads blueprints that changed since last time. Unchanged ones come from the cache (bpindex.json).");
            var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false, Padding = new Padding(8, 0, 0, 0) };
            var copyBtn = Theme.Button("Make test copy"); copyBtn.Margin = new Padding(8, 2, 8, 0);
            tip.SetToolTip(copyBtn, "Copy the selected blueprint to TEST-<code>-<setup>. The original is not changed. You can then tag programmable blocks and push.");
            copyBtn.Click += (s, e) => MakeTestCopy();
            _families = new CheckBox { Text = "Families", AutoSize = true, Margin = new Padding(0, 6, 12, 0), Checked = families };
            tip.SetToolTip(_families, "Group versions of the same blueprint: by the family in setest-bp.json, else by name (Ship, Ship_2, Ship (3), Ship - Copy, Ship v2).");
            row1.Controls.AddRange(new Control[] { lab("Name"), _name, _hasPb, _hasTagged, _families, reset, _refresh, copyBtn });

            _famBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false, Padding = new Padding(8, 0, 0, 0), Visible = families };
            _multiOnly = new CheckBox { Text = "2+ versions only", AutoSize = true, Margin = new Padding(0, 6, 12, 0), Checked = true };
            _onlyKept = new CheckBox { Text = "Show only kept", AutoSize = true, Margin = new Padding(0, 6, 16, 0) };
            tip.SetToolTip(_onlyKept, "Hide the versions Keep newest would delete (shows canonical, newest, and ones another sidecar names as its source).");
            var bNewest = Theme.Button("Keep newest"); var bCanon = Theme.Button("Keep selected as canonical"); var bOlder = Theme.Button("Delete older…");
            var bSide = Theme.Button("Edit sidecar…"); var bRestore = Theme.Button("Restore sidecar");
            foreach (var b in new[] { bNewest, bCanon, bOlder, bSide, bRestore }) b.Margin = new Padding(0, 2, 8, 0);
            tip.SetToolTip(bNewest, "Delete every version of the selected family except the newest and the canonical one. Asks first; each folder is snapshotted to Blueprints\\.history first (bpo deleted restore <name> puts it back).");
            tip.SetToolTip(bCanon, "Mark the selected blueprint ★ canonical (written to its setest-bp.json; the others in the family lose the star). Then offers to delete the rest.");
            tip.SetToolTip(bOlder, "Delete versions of the selected family last changed before a date. Asks first; each folder is snapshotted to Blueprints\\.history first.");
            bNewest.Click += (s, e) => FamKeepNewest();
            bCanon.Click += (s, e) => FamCanonical();
            bOlder.Click += (s, e) => FamDeleteOlder();
            bSide.Click += (s, e) => FamEditSidecar();
            bRestore.Click += (s, e) => FamRestoreSidecar();
            _famBar.Controls.AddRange(new Control[] { _multiOnly, _onlyKept, bNewest, bCanon, bOlder, bSide, bRestore });
            _families.CheckedChanged += (s, e) => { _famBar.Visible = _families.Checked; Fill(); };
            _multiOnly.CheckedChanged += (s, e) => Fill();
            _onlyKept.CheckedChanged += (s, e) => Fill();

            _cFrom = dtp(); _cTo = dtp(); _mFrom = dtp(); _mTo = dtp(); _sMin = num(); _sMax = num();
            var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false, Padding = new Padding(8, 0, 0, 0) };
            row2.Controls.AddRange(new Control[] { lab("Created"), _cFrom, lab("to"), _cTo, new Label { Width = 14 }, lab("Changed"), _mFrom, lab("to"), _mTo, new Label { Width = 14 }, lab("Size MB"), _sMin, lab("to"), _sMax });
            tip.SetToolTip(_sMax, "0 = no upper limit");

            _status = new Label { Dock = DockStyle.Bottom, Height = 24, Padding = new Padding(8, 4, 0, 0), ForeColor = Theme.Dim };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button("Select", true); ok.DialogResult = DialogResult.OK;
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;

            _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, ReadOnly = true, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
            Theme.StyleGrid(_grid);
            Action<string, string, int, string, DataGridViewContentAlignment> col = (prop, head, w, fmt, al) =>
            {
                var c = new DataGridViewTextBoxColumn { Name = prop, DataPropertyName = prop, HeaderText = head, Width = w, SortMode = DataGridViewColumnSortMode.Programmatic };
                if (fmt != null) c.DefaultCellStyle.Format = fmt;
                c.DefaultCellStyle.Alignment = al;
                c.HeaderCell.Style.Alignment = al;
                _grid.Columns.Add(c);
            };
            col("Star", "★", 26, null, DataGridViewContentAlignment.MiddleCenter);
            col("Name", "Name", 270, null, DataGridViewContentAlignment.MiddleLeft);
            col("Created", "Created", 112, "yyyy-MM-dd HH:mm", DataGridViewContentAlignment.MiddleLeft);
            col("Changed", "Last changed", 112, "yyyy-MM-dd HH:mm", DataGridViewContentAlignment.MiddleLeft);
            col("Size", "Size on disk", 84, null, DataGridViewContentAlignment.MiddleRight);
            col("GridSize", "Grid size", 62, null, DataGridViewContentAlignment.MiddleLeft);
            col("Grids", "Grids", 50, null, DataGridViewContentAlignment.MiddleRight);
            col("Blocks", "Blocks", 62, null, DataGridViewContentAlignment.MiddleRight);
            col("Scripts", "Scripts", 260, null, DataGridViewContentAlignment.MiddleLeft);
            col("Notes", "Notes", 200, null, DataGridViewContentAlignment.MiddleLeft);
            _grid.Columns["Scripts"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.Columns["Notes"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.Columns["Star"].DefaultCellStyle.ForeColor = Theme.Warn;
            var headFont = new System.Drawing.Font("Segoe UI Semibold", 9f);
            _grid.RowPrePaint += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
                var r = _grid.Rows[e.RowIndex].DataBoundItem as Row;
                if (r != null && r.IsHeader) { _grid.Rows[e.RowIndex].DefaultCellStyle.BackColor = Theme.Panel; _grid.Rows[e.RowIndex].DefaultCellStyle.Font = headFont; _grid.Rows[e.RowIndex].DefaultCellStyle.ForeColor = Theme.Dim; }
                else if (r != null && r.E.SidecarMissing) _grid.Rows[e.RowIndex].Cells["Notes"].Style.ForeColor = Theme.Bad;
            };
            _grid.CellFormatting += (s, e) =>
            {
                if (_grid.Columns[e.ColumnIndex].Name == "Size" && e.Value is long) { e.Value = BlueprintIndex.FormatBytes((long)e.Value); e.FormattingApplied = true; }
            };
            _grid.CellPainting += (s, e) =>
            {
                // sort arrow (the dark header style hides the built-in glyph)
                if (e.RowIndex != -1 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex].Name != _sortCol) return;
                e.Paint(e.ClipBounds, DataGridViewPaintParts.All);
                int size = 5, x = e.CellBounds.Right - 14, y = e.CellBounds.Top + e.CellBounds.Height / 2;
                var pts = _sortAsc
                    ? new[] { new Point(x - size, y + size / 2), new Point(x + size, y + size / 2), new Point(x, y - size / 2 - 1) }
                    : new[] { new Point(x - size, y - size / 2), new Point(x + size, y - size / 2), new Point(x, y + size / 2 + 1) };
                using (var b = new SolidBrush(Theme.Acc)) e.Graphics.FillPolygon(b, pts);
                e.Handled = true;
            };
            _grid.ColumnHeaderMouseClick += (s, e) =>
            {
                var n = _grid.Columns[e.ColumnIndex].Name;
                if (n == _sortCol) _sortAsc = !_sortAsc; else { _sortCol = n; _sortAsc = true; }
                Fill();
            };
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && Selected != null) { DialogResult = DialogResult.OK; Close(); } };
            _grid.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0)
                    _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            };
            var menu = new ContextMenuStrip { BackColor = Theme.Panel, ForeColor = Theme.Txt, ShowImageMargin = false };
            menu.Items.Add("Make test copy…").Click += (s, e) => MakeTestCopy();
            menu.Items.Add("Edit sidecar…").Click += (s, e) => FamEditSidecar();
            menu.Items.Add("Restore missing sidecar").Click += (s, e) => FamRestoreSidecar();
            menu.Items.Add("Select / push").Click += (s, e) => { if (Selected != null) { DialogResult = DialogResult.OK; Close(); } };
            _grid.ContextMenuStrip = menu;

            EventHandler changed = (s, e) => Fill();
            _name.TextChanged += changed; _hasPb.CheckedChanged += changed; _hasTagged.CheckedChanged += changed;
            foreach (var d in new[] { _cFrom, _cTo, _mFrom, _mTo }) d.ValueChanged += changed;
            foreach (var n in new[] { _sMin, _sMax }) n.ValueChanged += changed;
            reset.Click += (s, e) =>
            {
                _name.Text = ""; _hasPb.Checked = _hasTagged.Checked = false;
                foreach (var d in new[] { _cFrom, _cTo, _mFrom, _mTo }) d.Checked = false;
                _sMin.Value = 0; _sMax.Value = 0; Fill();
            };
            _refresh.Click += (s, e) => { _index.RefreshAsync(); UpdateStatus(); };

            Controls.Add(_grid); Controls.Add(_famBar); Controls.Add(row2); Controls.Add(row1); Controls.Add(_status); Controls.Add(bar);
            _grid.BringToFront();

            // the cache is shown instantly; the refresh runs in the background and updates the grid as blueprints are re-read
            _onUpdated = () => { if (!_closed && IsHandleCreated) try { BeginInvoke((Action)(() => { if (!_closed) Fill(); })); } catch { } };
            _onDone = st => { if (!_closed && IsHandleCreated) try { BeginInvoke((Action)(() => { if (!_closed) { Fill(); UpdateStatus(); } })); } catch { } };
            _index.Updated += _onUpdated; _index.Done += _onDone;
            FormClosed += (s, e) => { _closed = true; _index.Updated -= _onUpdated; _index.Done -= _onDone; };
            Shown += (s, e) => { _name.Focus(); if (!_index.IsRefreshing) _index.RefreshAsync(); Fill(); };
            Fill();
        }

        void MakeTestCopy()
        {
            var src = Selected;
            if (src == null) { MessageBox.Show(this, "Select a blueprint in the list first.", "Make test copy", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (_pusher == null || _projects == null || _projects.Count == 0)
            { MessageBox.Show(this, "Open a script project first.", "Make test copy", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var d = new CopyTestForm(_projects, _pusher.S.Groups, _preferredCode, src, _prefix))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    CopyResult r;
                    try { r = _pusher.CopyToTest(src, d.Code, d.Setup, false); }
                    catch (CopyExistsException ex)
                    {
                        var name = Path.GetFileName(ex.DestDir);
                        if (MessageBox.Show(this, "\"" + name + "\" already exists.\nReplace it? A backup of the existing copy is made first. The original blueprint is not changed.",
                            "Replace existing test copy?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                            return;
                        r = _pusher.CopyToTest(src, d.Code, d.Setup, true);
                    }
                    CopiedDir = r.DestDir;
                    CopiedProject = _projects.FirstOrDefault(p => string.Equals(p.Code, d.Code, StringComparison.OrdinalIgnoreCase));
                    DialogResult = DialogResult.Yes; // signals the owner: copy is done, offer tag-and-push
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Make test copy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        void UpdateStatus()
        {
            var total = _index.Entries.Count;
            var t = _families.Checked
                ? total.ToString("N0") + " local blueprints · " + _shown.Count(r => r.IsHeader) + " families shown (" + _shown.Count(r => !r.IsHeader) + " blueprints)."
                : "Showing " + _shown.Count + " of " + total + " blueprints.";
            if (_index.IsRefreshing) t += "  Updating the index in the background…";
            else if (_index.LastStats != null) t += "  Index: " + _index.LastStats;
            _status.Text = t;
            _refresh.Enabled = !_index.IsRefreshing;
        }

        void Fill()
        {
            var prev = Current(); var keep = prev != null ? prev.Name : _keep;
            DateTime? cf = _cFrom.Checked ? (DateTime?)_cFrom.Value.Date : null, ct = _cTo.Checked ? (DateTime?)_cTo.Value.Date.AddDays(1) : null;
            DateTime? mf = _mFrom.Checked ? (DateTime?)_mFrom.Value.Date : null, mt = _mTo.Checked ? (DateTime?)_mTo.Value.Date.AddDays(1) : null;
            long smin = (long)(_sMin.Value * 1048576m), smax = _sMax.Value > 0 ? (long)(_sMax.Value * 1048576m) : long.MaxValue;
            var q = _name.Text.Trim();
            var rows = new List<Row>();
            foreach (var e in _index.Entries)
            {
                if (q.Length > 0 && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (cf.HasValue && e.Created < cf.Value) continue;
                if (ct.HasValue && e.Created >= ct.Value) continue;
                if (mf.HasValue && e.Changed < mf.Value) continue;
                if (mt.HasValue && e.Changed >= mt.Value) continue;
                if (e.FolderBytes < smin || e.FolderBytes > smax) continue;
                if (_hasPb.Checked && !e.HasPb) continue;
                int t, u;
                var sc = e.ScriptsText(_projects, out t, out u);
                if (_hasTagged.Checked && t == 0) continue;
                rows.Add(new Row { E = e, Scripts = sc, HasTagged = t > 0 });
            }
            Comparison<Row> cmp;
            switch (_sortCol)
            {
                case "Created": cmp = (a, b) => a.E.CreatedTicks.CompareTo(b.E.CreatedTicks); break;
                case "Changed": cmp = (a, b) => a.E.SbcTicks.CompareTo(b.E.SbcTicks); break;
                case "Size": cmp = (a, b) => a.E.FolderBytes.CompareTo(b.E.FolderBytes); break;
                case "GridSize": cmp = (a, b) => string.Compare(a.GridSize, b.GridSize, StringComparison.OrdinalIgnoreCase); break;
                case "Grids": cmp = (a, b) => a.E.Grids.CompareTo(b.E.Grids); break;
                case "Blocks": cmp = (a, b) => a.E.Blocks.CompareTo(b.E.Blocks); break;
                case "Scripts": cmp = (a, b) => string.Compare(a.Scripts, b.Scripts, StringComparison.OrdinalIgnoreCase); break;
                default: cmp = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
            }
            // stable sort, then name as the tie-breaker
            rows = rows.OrderBy(r => r, Comparer<Row>.Create((a, b) => { int c = cmp(a, b); if (!_sortAsc) c = -c; return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); })).ToList();
            if (_families.Checked) rows = FamilyRows(rows);
            _shown = rows;
            _grid.DataSource = null;
            _grid.DataSource = rows;
            foreach (DataGridViewColumn c in _grid.Columns) c.HeaderCell.SortGlyphDirection = c.Name == _sortCol ? (_sortAsc ? SortOrder.Ascending : SortOrder.Descending) : SortOrder.None;
            if (keep != null)
            {
                var i = rows.FindIndex(r => string.Equals(r.Name, keep, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) { _grid.CurrentCell = _grid.Rows[i].Cells[0]; _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, i - 3); }
            }
            _keep = keep;
            UpdateStatus();
        }
    }

    /// <summary>Creates a setest.json for a folder that has none, pre-filled from the csproj name and the detected deploy folder.</summary>
    class NewProjectForm : Form
    {
        readonly TextBox _code, _name, _tag, _deploy, _sections;
        readonly CheckBox _own;
        readonly Label _hint;
        readonly AppSettings _s;
        bool _tagEdited;
        public Manifest Result;

        public NewProjectForm(string folder, AppSettings s)
        {
            _s = s;
            bool found;
            var g = Manifest.Guess(folder, s, out found);
            Theme.Dialog(this);
            Text = "New script project"; ClientSize = new System.Drawing.Size(560, 470);
            var tip = new ToolTip();
            int y = 12;
            Func<string, string, TextBox> row = (label, val) =>
            {
                Controls.Add(new Label { Text = label, Left = 14, Top = y + 4, Width = 130, ForeColor = Theme.Dim });
                var t = new TextBox { Left = 150, Top = y, Width = 390, Text = val, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle };
                Controls.Add(t); y += 32; return t;
            };
            Controls.Add(new Label { Text = "No setest.json in " + folder + ". Fill this in and SE Blueprint Organizer writes it there (it does not commit anything).", Left = 14, Top = y, Width = 530, Height = 34, ForeColor = Theme.Txt });
            y += 40;
            _name = row("Name", g.Name);
            _code = row("Code (TEST-<code>-*)", g.Code);
            _tag = row("PB tag", g.PbTag);
            _deploy = row("Deploy folder", g.Deploy);
            _hint = new Label { Left = 150, Top = y - 6, Width = 390, Height = 20, ForeColor = Theme.Dim, Font = new System.Drawing.Font("Segoe UI", 8f) };
            Controls.Add(_hint); y += 22;
            Controls.Add(new Label { Text = "Custom Data sections\nthe script owns\n(one per line, * allowed)", Left = 14, Top = y + 2, Width = 130, Height = 54, ForeColor = Theme.Dim });
            _sections = new TextBox { Left = 150, Top = y, Width = 390, Height = 130, Multiline = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Mono, AcceptsReturn = true };
            Controls.Add(_sections); y += 138;
            _own = new CheckBox { Text = "The script's PB Custom Data is entirely its own (not INI)", Left = 150, Top = y, Width = 390, ForeColor = Theme.Txt };
            tip.SetToolTip(_own, "Clearing then empties the target programmable block's Custom Data completely. Leave off if the script keeps INI sections.");
            Controls.Add(_own); y += 30;
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button("Create and open", true);
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(ok);
            Controls.Add(bar);
            CancelButton = cancel;
            _tag.TextChanged += (o, e) => { if (_tag.Focused) _tagEdited = true; };
            _code.TextChanged += (o, e) => { if (!_tagEdited) _tag.Text = "[" + _code.Text.Trim().ToUpperInvariant() + "]"; };
            _deploy.TextChanged += (o, e) => UpdateHint();
            ok.Click += (o, e) =>
            {
                var m = new Manifest
                {
                    Code = _code.Text.Trim().ToUpperInvariant(), Name = _name.Text.Trim(), PbTag = _tag.Text.Trim(), Deploy = _deploy.Text.Trim(),
                    OwnsWholePbCustomData = _own.Checked,
                    CustomData = _sections.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList(),
                };
                var err = m.Validate();
                if (err == null && _s.Find(m.Code) != null) err = "code " + m.Code + " is already used by " + _s.Find(m.Code).Folder;
                if (err != null) { MessageBox.Show(this, err, "Check the fields", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                Result = m; DialogResult = DialogResult.OK;
            };
            UpdateHint();
        }

        void UpdateHint()
        {
            var d = _deploy.Text.Trim();
            if (d.Length == 0) { _hint.Text = ""; return; }
            string path = Path.IsPathRooted(d) ? (d.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? d : Path.Combine(d, "script.cs")) : Path.Combine(AppSettings.Expand(_s.IngameScriptsDir), d, "script.cs");
            bool ok = File.Exists(path);
            _hint.Text = ok ? "✓ found " + path : "not deployed yet: " + path;
            _hint.ForeColor = ok ? Theme.Ok : Theme.Warn;
        }
    }


    /// <summary>Asks for the script code and the setup name; the copy is named TEST-&lt;code&gt;-&lt;setup&gt;.</summary>
    class CopyTestForm : Form
    {
        readonly ComboBox _code;
        readonly TextBox _setup;
        readonly Label _preview, _hint;
        readonly Button _ok;
        readonly string _prefix;
        public string Code { get { return _code.SelectedItem is Project p ? p.Code : _code.SelectedItem is GroupDef g ? g.CodeU : null; } }
        public string Setup { get { return _setup.Text.Trim(); } }

        public CopyTestForm(IList<Project> projects, IList<GroupDef> groups, string preferredCode, string sourceName, string prefix)
        {
            _prefix = prefix ?? "TEST-";
            Theme.Dialog(this);
            Text = "Make test copy"; ClientSize = new System.Drawing.Size(520, 250);
            var tip = new Label
            {
                Text = "Copy of \"" + sourceName + "\". The original is not changed. The game will see the copy under the new name.",
                Left = 14, Top = 12, Width = 490, Height = 36, ForeColor = Theme.Dim,
            };
            Controls.Add(tip);
            Controls.Add(new Label { Text = "Script / group", Left = 14, Top = 58, Width = 86, ForeColor = Theme.Dim });
            _code = new ComboBox { Left = 100, Top = 54, Width = 400, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, FormattingEnabled = true };
            foreach (var p in projects) _code.Items.Add(p);
            foreach (var g in groups ?? new List<GroupDef>()) _code.Items.Add(g);
            _code.Format += (s, e) =>
            {
                var p = e.ListItem as Project; if (p != null) e.Value = p.Code + "  ·  " + p.Name;
                var g = e.ListItem as GroupDef; if (g != null) e.Value = g.CodeU + "  ·  " + g.DisplayName + "  (group: " + string.Join(" + ", g.Members) + ")";
            };
            int pref = 0;
            for (int i = 0; i < _code.Items.Count; i++)
            {
                var it = _code.Items[i];
                var c = it is Project ? ((Project)it).Code : ((GroupDef)it).CodeU;
                if (string.Equals(c, preferredCode, StringComparison.OrdinalIgnoreCase)) pref = i;
            }
            if (_code.Items.Count > 0) _code.SelectedIndex = pref;
            Controls.Add(_code);
            Controls.Add(new Label { Text = "Setup name", Left = 14, Top = 96, Width = 80, ForeColor = Theme.Dim });
            _setup = new TextBox { Left = 100, Top = 92, Width = 400, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle };
            Controls.Add(_setup);
            _preview = new Label { Left = 100, Top = 126, Width = 400, Height = 20, ForeColor = Theme.Txt };
            _hint = new Label { Left = 100, Top = 148, Width = 400, Height = 20, ForeColor = Theme.Dim, Text = "Letters, digits and dashes only, for example DockShip or Hangar-Bay-2." };
            Controls.Add(_preview); Controls.Add(_hint);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            _ok = Theme.Button("Copy", true); _ok.DialogResult = DialogResult.OK;
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(_ok);
            AcceptButton = _ok; CancelButton = cancel;
            Controls.Add(bar);
            EventHandler ev = (s, e) => UpdatePreview();
            _code.SelectedIndexChanged += ev; _setup.TextChanged += ev;
            Shown += (s, e) => _setup.Focus();
            UpdatePreview();
        }

        void UpdatePreview()
        {
            var ok = _code.SelectedItem != null && BlueprintCopy.ValidSetupName(Setup);
            _ok.Enabled = ok;
            _preview.Text = _code.SelectedItem == null ? "" : "Will create  " + BlueprintCopy.DestName(_prefix, Code, string.IsNullOrEmpty(Setup) ? "…" : Setup);
            if (Setup.Length == 0) { _hint.Text = "Letters, digits and dashes only, for example DockShip or Hangar-Bay-2."; _hint.ForeColor = Theme.Dim; }
            else if (!ok) { _hint.Text = "Use only letters, digits and dashes (no spaces, underscores or dots)."; _hint.ForeColor = Theme.Bad; }
            else { _hint.Text = "OK."; _hint.ForeColor = Theme.Ok; }
        }
    }

    /// <summary>Asks Daniel through dialogs. Runs on the UI thread.</summary>
    class GuiDecider : IPushDecider
    {
        readonly IWin32Window _owner;
        public GuiDecider(IWin32Window owner) { _owner = owner; }

        public List<PbBlock> PickUntagged(BlueprintFile bp, string tag)
        {
            using (var f = new PickerForm("Pick programmable blocks for " + tag + " in " + bp.Name,
                "No block in " + bp.Name + " is tagged " + tag + ". Pick one or more: each gets ' " + tag + "' added to its name and is found automatically from then on.\nShift-click a range, Ctrl-click to add or remove, Ctrl+A for all.",
                bp.Pbs.Select(PbInfo.From), "Tag and push"))
            {
                if (f.ShowDialog(_owner) != DialogResult.OK || f.Selected.Count == 0) return null;
                return f.Selected.Select(p => bp.Pbs[p.Index]).ToList();
            }
        }

        public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string tag, List<PbBlock> tagged)
        {
            using (var f = new AllOrOneForm(bp.Name, tag, tagged.Count))
            {
                if (f.ShowDialog(_owner) != DialogResult.OK) return null;
                if (f.All) return tagged;
            }
            using (var p = new PickerForm("Choose " + tag + " blocks in " + bp.Name,
                "Push to the selected blocks. Shift-click a range, Ctrl-click to add or remove, Ctrl+A for all.",
                tagged.Select(PbInfo.From), "Push"))
            {
                if (p.ShowDialog(_owner) != DialogResult.OK || p.Selected.Count == 0) return null;
                var want = new HashSet<int>(p.Selected.Select(x => x.Index));
                return tagged.Where(b => want.Contains(b.Index)).ToList();
            }
        }

        public bool ConfirmOverwrite(BlueprintFile bp, IList<PbBlock> others, string code)
        {
            string body;
            if (others.Count == 1)
                body = "'" + others[0].DisplayName + "' in " + bp.Name + " holds a " + others[0].StampCode + " script:\n\n    " + others[0].StampText + "\n\nOverwrite it with " + code + "?";
            else
                body = others.Count + " programmable blocks in " + bp.Name + " hold another script:\n\n"
                    + string.Join("\n", others.Select(p => "    " + p.DisplayName + "  —  " + p.StampText))
                    + "\n\nOverwrite all of them with " + code + "?";
            return MessageBox.Show(_owner, body,
                others.Count == 1 ? "Overwrite another script?" : "Overwrite other scripts?",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
    }
}
