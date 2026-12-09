using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;
using CheckState = System.Windows.Forms.CheckState;

namespace SEBlueprintOrganizer
{
    /// <summary>v9: "Find blueprints for all Workshop scripts" (with the clean-up advice first) and the Projections tab.</summary>
    partial class OrganizerForm
    {
        // ---------- all workshop scripts ----------

        /// <summary>One pass over every blueprint and every subscribed workshop script; the results open in one window grouped by script.</summary>
        void FindAllWorkshop()
        {
            if (_ws == null || _ws.Scripts.Count == 0)
            {
                MessageBox.Show(this, "No workshop scripts are loaded yet. Wait for the Workshop list on the right (or press Rescan Workshop folder).", "Find blueprints for all Workshop scripts", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            // recommended, never forced: only when there is something to clean up, and the choice is one click either way
            var advice = CleanupAdvice.For(Entries, Dups);
            if (advice.Any)
            {
                using (var d = new CleanupAdviceDialog(advice))
                {
                    var r = d.ShowDialog(this);
                    if (r == DialogResult.Yes) { ShowTab(advice.FirstTab); return; }
                    if (r != DialogResult.OK) return;   // Esc / close: back out, nothing started
                }
            }
            if (Idx != null && Idx.IsRefreshing && Entries.Any(e => !e.SigsCurrent))
                SetStatus("The library is still being read: blueprints not fingerprinted yet are left out (run it again when it is done)");
            var scripts = _ws.Scripts.Where(w => !S.IsWorkshopHidden(w.Id)).ToList();
            Bg("Finding blueprints for " + Plural.N(scripts.Count, "workshop script"), () =>
                BulkWorkshop.FindAll(Entries, scripts, S.Projects, (i, n, t) => Progress("Finding blueprints for workshop scripts: " + i + " of " + n + " · " + t)),
                res =>
                {
                    SetStatus(res.Summary);
                    if (res.Results.Count == 0)
                    {
                        MessageBox.Show(this, "No blueprint uses any of your " + Plural.N(scripts.Count, "workshop script") + ".\n\n" + res.Summary, "Find blueprints for all Workshop scripts", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    using (var d = new FindAllDialog(this, res))
                    {
                        var dr = d.ShowDialog(this);
                        if (dr == DialogResult.OK) RunBulkUpdate(d.Picks);
                        else if (dr == DialogResult.Yes) RunBulkLink(d.Picks);
                    }
                });
        }

        void RunBulkLink(List<BulkPick> picks)
        {
            Bg("Recording links for " + Plural.N(picks.Select(p => p.M.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "blueprint"),
                () => BulkWorkshop.Link(H, picks, false, (i, n, t) => Progress("Recording links " + i + " of " + n + ": " + t)),
                results =>
                {
                    SetStatus("Workshop links: " + results.Count(r => r.Ok) + " of " + Plural.N(results.Count, "blueprint") + " ok");
                    using (var rd = new ResultsDialog(results)) { rd.Text = "Find blueprints for all Workshop scripts · record link only · results"; rd.ShowDialog(this); }
                    RefreshIndex();
                });
        }

        void RunBulkUpdate(List<BulkPick> picks)
        {
            Bg("Updating " + Plural.N(picks.Count, "PB"),
                () => BulkWorkshop.Update(H, picks, false, (i, n, t) => Progress("Updating " + i + " of " + n + ": " + t)),
                results =>
                {
                    SetStatus("Workshop scripts: " + results.Count(r => r.Ok) + " of " + Plural.N(results.Count, "write") + " ok");
                    using (var rd = new ResultsDialog(results)) { rd.Text = "Find blueprints for all Workshop scripts · update · results"; rd.ShowDialog(this); }
                    RefreshIndex();
                });
        }

        // ---------- projections tab ----------

        DataGridView _projGrid;
        Label _projTitle, _projSummary;
        Button _projClean;
        ProgressBar _projBar;
        SearchBox _projSearch;
        string _projQuery = "";
        ProjectionFilters _projFilters = new ProjectionFilters();
        FilterBar _projFilterBar;
        readonly Dictionary<string, KeyValuePair<long, ProjectionStats>> _projStats = new Dictionary<string, KeyValuePair<long, ProjectionStats>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _projTicked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void BuildProjections()
        {
            _projPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 10, 14, 8) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            _projTitle = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Txt, Text = "Projections" };
            head.Controls.Add(_projTitle);
            head.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(1100, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 2, 0, 4),
                Text = "Blueprints with nested projections: a projector inside a projected grid that holds a projection of its own. They make the file much bigger, slow the game down and are rarely wanted. " +
                       "Clearing removes only those (projections held by the blueprint's own projectors stay; the projector blocks and their settings stay too). The size is an estimate from the block counts."
            });
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 0) };
            _projSearch = new SearchBox("Search name, family or folder", "Search blueprints with nested projections") { Width = 260, Margin = new Padding(0, 4, 12, 0) };
            var projTimer = new Timer { Interval = 200 };
            projTimer.Tick += (o, e) => { projTimer.Stop(); _projQuery = _projSearch.Text.Trim(); RebuildProjections(); };
            _projSearch.TextChanged += (o, e) => { projTimer.Stop(); projTimer.Start(); };
            var all = Theme.Button("Select all"); all.AccessibleName = "Select all shown";
            all.Click += (o, e) => { foreach (var x in ProjectionRows()) _projTicked.Add(x.Path); RebuildProjections(); };
            var none = Theme.Button("Select none"); none.AccessibleName = "Select none";
            none.Click += (o, e) => { _projTicked.Clear(); RebuildProjections(); };
            _projClean = Theme.Button("Clear nested projections (0)", true);
            _projClean.AccessibleName = "Clear nested projections";
            _projClean.Click += (o, e) => CleanSelectedProjections();
            new ToolTip().SetToolTip(_projClean, "Clears the nested projections of each selected blueprint. Each blueprint gets its own snapshot in .history first, is checked afterwards and restored if the check fails.");
            bar.Controls.AddRange(new Control[] { _projSearch, all, none, _projClean });
            bar.WrapContents = true;
            _projFilters = new ProjectionFilters();
            _projFilterBar = new FilterBar(bar, () => RebuildProjections(), () => _projFilters.Clear());
            _projFilterBar.Add(_projFilters.Depth); _projFilterBar.Add(_projFilters.Projectors); _projFilterBar.Add(_projFilters.Size); _projFilterBar.Add(_projFilters.Folder);
            bar.Controls.Add(_projFilterBar.Button);
            bar.Controls.SetChildIndex(_projFilterBar.Button, bar.Controls.IndexOf(_projSearch) + 1);
            head.Controls.Add(bar);
            _projBar = new ProgressBar { Width = 520, Height = 10, Style = ProgressBarStyle.Continuous, Visible = false, Margin = new Padding(0, 6, 0, 0) };
            head.Controls.Add(_projBar);
            _projSummary = new Label { AutoSize = true, MaximumSize = new Size(1100, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 4, 0, 0), Text = "", Visible = false };   // shown only while it has text, so an empty line does not widen the gap
            head.Controls.Add(_projSummary);
            HeadLayout.Head(head);   // v10: sized to its content + the shared button gap (was a fixed 150 px)

            _projGrid = new DataGridView();
            Theme.StyleGrid(_projGrid);
            _projGrid.Dock = DockStyle.Fill;
            _projGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _projGrid.AccessibleName = "Blueprints with nested projections";
            _projGrid.MultiSelect = true;   // v11: Ctrl-click, Shift-range and Ctrl+A highlight several rows, like the Library table
            _projGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 40 });
            AddCol(_projGrid, "name", "Blueprint", 320);
            AddCol(_projGrid, "folder", "Folder", 190);
            AddCol(_projGrid, "count", "Nested projections", 130, DataGridViewContentAlignment.MiddleRight);
            AddCol(_projGrid, "blocks", "Nested blocks", 110, DataGridViewContentAlignment.MiddleRight);
            AddCol(_projGrid, "size", "Size (estimate)", 110, DataGridViewContentAlignment.MiddleRight);
            AddCol(_projGrid, "file", "File size", 100, DataGridViewContentAlignment.MiddleRight);
            AddCol(_projGrid, "changed", "Changed", 130, fill: true);
            _projGrid.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var col = _projGrid.Columns[e.ColumnIndex].Name;
                if (col != "name" && col != "tick") e.CellStyle.ForeColor = Theme.Dim;
            };
            _projGrid.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _projGrid.Columns[e.ColumnIndex].Name != "tick") return;
                var be = _projGrid.Rows[e.RowIndex].Tag as BpEntry;
                if (be == null) return;
                if (!_projTicked.Remove(be.Path)) _projTicked.Add(be.Path);
                _projGrid.Rows[e.RowIndex].Cells["tick"].Value = _projTicked.Contains(be.Path) ? CheckState.Checked : CheckState.Unchecked;
                _projGrid.EndEdit();
                UpdateProjButton();
            };
            _projGrid.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space) return;
                foreach (DataGridViewRow row in _projGrid.SelectedRows)
                {
                    var be = row.Tag as BpEntry; if (be == null) continue;
                    if (!_projTicked.Remove(be.Path)) _projTicked.Add(be.Path);
                    row.Cells["tick"].Value = _projTicked.Contains(be.Path) ? CheckState.Checked : CheckState.Unchecked;
                }
                UpdateProjButton(); e.Handled = true;
            };
            _projGrid.CellDoubleClick += (o, e) =>
            {
                var be = e.RowIndex < 0 ? null : _projGrid.Rows[e.RowIndex].Tag as BpEntry;
                if (be == null) return;
                ShowTab("lib"); ShowDetail(be);
            };
            GridSort.Enable(_projGrid);
            _projGrid.SelectionChanged += (o, e) =>
            {
                var n = _projGrid.SelectedRows.Count;
                if (_projTitle != null && _projTitleBase != null) { var t = _projTitleBase + (n > 1 ? "  ·  " + n + " highlighted" : ""); if (_projTitle.Text != t) _projTitle.Text = t; }
            };
            _projGrid.ContextMenuStrip = BuildProjMenu();
            _projGrid.CellMouseDown += (o, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0 && !_projGrid.Rows[e.RowIndex].Selected) _projGrid.CurrentCell = _projGrid.Rows[e.RowIndex].Cells[e.ColumnIndex]; };
            _projPanel.Controls.Add(_projGrid);
            _projPanel.Controls.Add(head);
        }

        string _projTitleBase;

        /// <summary>The highlighted rows' blueprints (Ctrl-click, Shift-range, Ctrl+A), in table order.</summary>
        List<BpEntry> ProjHighlighted()
        {
            return _projGrid == null ? new List<BpEntry>() : _projGrid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag as BpEntry).Where(b => b != null).ToList();
        }

        /// <summary>Sets the check box of every highlighted row (the highlight stays).</summary>
        void ProjSetHighlighted(bool on)
        {
            foreach (DataGridViewRow row in _projGrid.SelectedRows)
            {
                var b = row.Tag as BpEntry; if (b == null) continue;
                if (on) _projTicked.Add(b.Path); else _projTicked.Remove(b.Path);
                row.Cells["tick"].Value = on ? CheckState.Checked : CheckState.Unchecked;
            }
            _projGrid.Invalidate(); UpdateProjButton();
        }

        ContextMenuStrip BuildProjMenu()
        {
            var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), BackColor = Theme.Panel, ForeColor = Theme.Txt };
            var sel = new ToolStripMenuItem("Select the highlighted"); var clr = new ToolStripMenuItem("Clear the highlighted selection");
            var clean = new ToolStripMenuItem("Clear nested projections in the highlighted…"); var open = new ToolStripMenuItem("Open details");
            sel.Click += (o, e) => ProjSetHighlighted(true);
            clr.Click += (o, e) => ProjSetHighlighted(false);
            clean.Click += (o, e) => { _projTicked.Clear(); ProjSetHighlighted(true); CleanSelectedProjections(); };
            open.Click += (o, e) => { var b = ProjHighlighted().FirstOrDefault(); if (b != null) { ShowTab("lib"); ShowDetail(b); } };
            m.Items.AddRange(new ToolStripItem[] { sel, clr, clean, new ToolStripSeparator(), open });
            m.Opening += (o, e) =>
            {
                var n = ProjHighlighted().Count;
                if (n == 0) { e.Cancel = true; return; }
                sel.Text = "Select the highlighted (" + n + ")"; clr.Text = "Clear the highlighted selection (" + n + ")"; clean.Text = "Clear nested projections in the highlighted (" + n + ")…";
                clean.Enabled = _projBusy == 0; open.Visible = n == 1;
            };
            return m;
        }

        List<BpEntry> ProjectionRows()
        {
            var q = _projQuery ?? "";
            return ProjectionsLibrary.WithNested(Entries)
                .Where(e => TabSearch.Matches(q, e.Name, e.RelPath, FamilyOf(e), LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath)))   // v12: name, family, folder
                .Where(e => !_projFilters.Active || _projFilters.Passes(e, ProjStatsOf(e)))   // v12b: filters combine with the search
                .OrderByDescending(e => e.NestedProjBytesEstimate).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>v12b: projection stats (nesting depth, projectors, projected grid size), read once per blueprint version.</summary>
        ProjectionStats ProjStatsOf(BpEntry e)
        {
            KeyValuePair<long, ProjectionStats> c;
            if (_projStats.TryGetValue(e.Path, out c) && c.Key == e.SbcTicks) return c.Value;
            var st = ProjectionStatsReader.Read(e.Path);
            _projStats[e.Path] = new KeyValuePair<long, ProjectionStats>(e.SbcTicks, st);
            return st;
        }

        void UpdateProjButton()
        {
            if (_projClean == null) return;
            _projClean.Text = "Clear nested projections (" + _projTicked.Count + ")";
            _projClean.Enabled = _projTicked.Count > 0 && _projBusy == 0;
        }

        int _projBusy;

        void RebuildProjections()
        {
            if (_projGrid == null) return;
            var allRows = ProjectionsLibrary.WithNested(Entries);
            _projTicked.RemoveWhere(p => !allRows.Any(e => string.Equals(e.Path, p, StringComparison.OrdinalIgnoreCase)));
            var rows = ProjectionRows();
            var est = allRows.Sum(e => e.NestedProjBytesEstimate);
            _projTitleBase = "Projections  ·  " + Plural.N(allRows.Count, "blueprint") + " with nested projections" + (allRows.Count > 0 ? ", about " + BlueprintIndex.FormatBytes(est) + " in them" : "");
            _projTitle.Text = _projTitleBase;
            _projGrid.Rows.Clear();
            foreach (var e in rows)
            {
                var i = _projGrid.Rows.Add(_projTicked.Contains(e.Path) ? CheckState.Checked : CheckState.Unchecked, e.Name, LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath),
                    e.NestedProj, e.NestedProjBlocks.ToString("N0"), "~" + BlueprintIndex.FormatBytes(e.NestedProjBytesEstimate), BlueprintIndex.FormatBytes(e.SbcSize), e.Changed.ToString("yyyy-MM-dd HH:mm"));
                _projGrid.Rows[i].Tag = e;
            }
            if (allRows.Count == 0) _projGrid.Rows.Add(CheckState.Unchecked, "No blueprint has nested projections.", "", "", "", "", "", "");
            else if (rows.Count == 0) _projGrid.Rows.Add(CheckState.Unchecked, "Nothing matches the search.", "", "", "", "", "", "");
            GridSort.Apply(_projGrid);
            UpdateProjButton();
        }

        void CleanSelectedProjections()
        {
            var list = ProjectionsLibrary.WithNested(Entries).Where(e => _projTicked.Contains(e.Path)).ToList();
            if (list.Count == 0 || _projBusy > 0) return;
            var est = list.Sum(e => e.NestedProjBytesEstimate);
            var names = string.Join("\n", list.Take(12).Select(e => "• " + (e.RelPath ?? e.Name) + "  (" + Plural.N(e.NestedProj, "nested projection") + ")"));
            if (!ChoiceDialog.OkCancel(this, "Clear the nested projections of " + Plural.N(list.Count, "blueprint") + " (about " + BlueprintIndex.FormatBytes(est) + ")?\n\n" + names + (list.Count > 12 ? "\n… +" + (list.Count - 12) + " more" : "") +
                "\n\nOnly projections inside projected grids go; the projectors stay. Each blueprint gets one snapshot in .history first, is checked afterwards and restored if the check fails.",
                "Clear nested projections", true, "Clear nested projections")) return;
            _projBusy++;
            var stop = BeginBatch();
            UpdateProjButton();
            _projBar.Minimum = 0; _projBar.Maximum = list.Count; _projBar.Value = 0; _projBar.Visible = true;
            _projSummary.Text = "Clearing 0 of " + list.Count + "…"; _projSummary.Visible = true;
            Bg("Clearing nested projections in " + Plural.N(list.Count, "blueprint"), () =>
            {
                long before = 0, after = 0;
                foreach (var e in list) before += SizeOf(e.Path);
                var res = ProjectionsLibrary.CleanNestedBatch(H, list, false, (i, n, t) =>
                {
                    try { BeginInvoke((Action)(() => { _projBar.Value = Math.Min(_projBar.Maximum, i); _projSummary.Text = "Clearing " + i + " of " + n + ": " + t; })); } catch { }
                }, stop);
                foreach (var e in list) after += SizeOf(e.Path);
                return new KeyValuePair<BatchResult<BpEntry>, long>(res, before - after);
            }, done =>
            {
                _projBusy--;
                EndBatch();
                _projBar.Visible = false;
                var batch = done.Key;
                var res = batch.Items.Where(i => i.Outcome != null).Select(i => new KeyValuePair<BpEntry, WriteOutcome>(i.Item, i.Outcome)).ToList();
                int ok = res.Count(r => r.Value.Ok && r.Value.Status != "Unchanged"), same = res.Count(r => r.Value.Status == "Unchanged"), bad = res.Count(r => !r.Value.Ok);
                _projSummary.Text = "Cleared nested projections in " + Plural.N(ok, "blueprint") + (done.Value > 0 ? ", " + BlueprintIndex.FormatBytes(done.Value) + " smaller" : "") + (same > 0 ? "; " + same + " had none left" : "") + (bad > 0 ? "; " + bad + " failed (restored from the snapshot)" : "") + ". Snapshots are in .history.";
                _projSummary.ForeColor = bad > 0 ? Theme.Warn : Theme.Ok; _projSummary.Visible = _projSummary.Text.Length > 0;
                SetStatus(_projSummary.Text);
                foreach (var r in res.Where(r => r.Value.Ok)) _projTicked.Remove(r.Key.Path);
                if (bad > 0)
                {
                    var rr = res.Select(r => new GridUpdateResult { Dir = r.Key.Path, Name = r.Key.Name, RelPath = r.Key.RelPath, Status = r.Value.Status == "Written" ? "Updated" : r.Value.Status, Message = r.Value.Message, Snapshot = r.Value.Snapshot, Restored = r.Value.Restored }).ToList();
                    using (var rd = new ResultsDialog(rr)) { rd.Text = "Clear nested projections · results"; rd.ShowDialog(this); }
                }
                RefreshIndex();
                UpdateProjButton();
                var sum = "Clear nested projections: " + batch.Summary("cleared");
                _projSummary.Text = sum + "  ·  " + _projSummary.Text; _projSummary.Visible = true;
                ShowBatchSummary("Clear nested projections", sum, batch.Items.Where(x => x.State != BatchItemState.Done).Select(x => KindWord(x.State) + "  " + (x.Item.RelPath ?? x.Item.Name) + (string.IsNullOrEmpty(x.Message) ? "" : "  (" + x.Message + ")")));
            });
        }

        static long SizeOf(string dir) { try { return new FileInfo(Path.Combine(dir, "bp.sbc")).Length; } catch { return 0; } }
    }

    /// <summary>
    /// The advice before "Find blueprints for all Workshop scripts": shown only when there are copies or nested projections. Two clear choices;
    /// Esc / close backs out without starting anything.
    /// </summary>
    class CleanupAdviceDialog : QuietForm
    {
        public CleanupAdviceDialog(CleanupAdvice a)
        {
            Text = "Clean up first?";
            Theme.Dialog(this);
            ClientSize = new Size(560, 190);
            Padding = new Padding(16, 14, 16, 12);
            var msg = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 84, ForeColor = Theme.Txt, Font = new Font("Segoe UI", 10f), Text = a.Message };
            var sub = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 40, ForeColor = Theme.Dim,
                Text = "Clean up first opens the " + (a.DuplicateCount > 0 ? "Duplicates" : "Projections") + " tab. Continue anyway scans the whole library now; nothing is changed by the scan."
            };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg };
            var go = Theme.Button("Continue anyway"); go.Margin = new Padding(8, 0, 0, 0); go.AccessibleName = "Continue anyway";
            go.Click += (o, e) => DialogResult = DialogResult.OK;
            var clean = Theme.Button("Clean up first", true); clean.Margin = new Padding(8, 0, 0, 0); clean.AccessibleName = "Clean up first";
            clean.Click += (o, e) => DialogResult = DialogResult.Yes;
            var cancel = Theme.Button("Cancel"); cancel.Margin = new Padding(8, 0, 0, 0); cancel.AccessibleName = "Cancel";
            new ToolTip().SetToolTip(cancel, "Do nothing and go back (Esc)");
            cancel.Click += (o, e) => DialogResult = DialogResult.Cancel;
            // the app's existing order (right-to-left flow, first added = rightmost): Cancel at the right, then the actions
            bar.Controls.Add(cancel); bar.Controls.Add(clean); bar.Controls.Add(go);
            Controls.Add(sub); Controls.Add(msg); Controls.Add(bar);
            AcceptButton = clean; CancelButton = cancel;
            KeyPreview = true;
            KeyDown += (o, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        }
    }

    /// <summary>Find blueprints for all Workshop scripts: the results of every script in one window, grouped by script.</summary>
    class FindAllDialog : QuietForm
    {
        readonly OrganizerForm F;
        readonly BulkFindResult R;
        readonly DataGridView _g;
        readonly CheckBox _possible;
        readonly Button _update, _link;
        readonly Label _count;
        readonly HashSet<GridMatch> _sel = new HashSet<GridMatch>();
        readonly Dictionary<GridMatch, ScriptSource> _script = new Dictionary<GridMatch, ScriptSource>();
        public List<BulkPick> Picks = new List<BulkPick>();

        public FindAllDialog(OrganizerForm f, BulkFindResult r)
        {
            F = f; R = r;
            Dlg.Sizable(this, 1280, 740);
            Text = "Find blueprints for all Workshop scripts";
            foreach (var fr in r.Results) foreach (var m in fr.Matches) { _script[m] = fr.Script; if (GridFinder.DefaultTick(m, true)) _sel.Add(m); }
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            var back = Theme.Button("← Back to library", true);
            back.Margin = new Padding(0, 0, 0, 8); back.AccessibleName = "Back to library";
            new ToolTip().SetToolTip(back, "Close this list and go back to the library (Esc or Backspace).");
            back.Click += (o, e) => DialogResult = DialogResult.Cancel;
            top.Controls.Add(back);
            top.Controls.Add(Dlg.Title("Blueprints using your Workshop scripts"));
            top.Controls.Add(Dlg.Note("Every blueprint was compared with every subscribed workshop script in one pass (cached fingerprints, nothing read from disk). Exact and likely matches are selected; possible ones are listed but not selected. " +
                                      "A PB that several scripts match is selected under the best one only. The check box on a script's row selects or clears everything shown under it. " +
                                      "Record links only writes bpo-notes.json (bp.sbc stays as it is); Update scripts also writes each Script.cs into the selected PBs. One snapshot per blueprint first.", Theme.Dim, 1220));
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 2, 0, 4) };
            _possible = new CheckBox { Text = "Show possible matches", AutoSize = true, ForeColor = Theme.Txt, Checked = true, Margin = new Padding(0, 6, 14, 0), AccessibleName = "Show possible matches" };
            _possible.CheckedChanged += (o, e) => Fill();
            var tLikely = Theme.Button("Select all likely"); tLikely.AccessibleName = "Select all likely";
            tLikely.Click += (o, e) => { _sel.Clear(); foreach (var m in _script.Keys) if (GridFinder.DefaultTick(m, true)) _sel.Add(m); Fill(); };
            var tAll = Theme.Button("Select all"); tAll.AccessibleName = "Select all shown";
            tAll.Click += (o, e) => { foreach (DataGridViewRow row in _g.Rows) { var m = row.Tag as GridMatch; if (m != null && Selectable(m)) _sel.Add(m); } Fill(); };
            var tNone = Theme.Button("Select none"); tNone.AccessibleName = "Select none";
            tNone.Click += (o, e) => { _sel.Clear(); Fill(); };
            bar.Controls.AddRange(new Control[] { _possible, tLikely, tAll, tNone });
            top.Controls.Add(bar);
            HeadLayout.Head(top);

            _g = Dlg.Grid();
            _g.AccessibleName = "Blueprints per workshop script";
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 40 });
            OrganizerForm.AddCol(_g, "bp", "Script / blueprint", 340);
            OrganizerForm.AddCol(_g, "pb", "Programmable block", 230);
            OrganizerForm.AddCol(_g, "conf", "Confidence", 80, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "match", "Match", 230);
            OrganizerForm.AddCol(_g, "state", "State", 250);
            OrganizerForm.AddCol(_g, "where", "Where", 180, fill: true);
            GridSort.Enable(_g, row => row.Tag is FindResult);
            _g.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
                var tag = _g.Rows[e.RowIndex].Tag;
                var fr = tag as FindResult;
                if (fr != null) { ToggleGroup(fr); return; }
                var m = tag as GridMatch;
                if (m == null) return;
                if (!_sel.Remove(m)) _sel.Add(m);
                RefreshTicks();
            };
            _g.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space) return;
                foreach (DataGridViewRow row in _g.SelectedRows)
                {
                    var fr = row.Tag as FindResult; var m = row.Tag as GridMatch;
                    if (fr != null) ToggleGroup(fr);
                    else if (m != null) { if (!_sel.Remove(m)) _sel.Add(m); }
                }
                RefreshTicks(); e.Handled = true;
            };
            _g.CellDoubleClick += (o, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0) { var m = _g.Rows[e.RowIndex].Tag as GridMatch; if (m != null) { DialogResult = DialogResult.Cancel; F.BeginInvoke((Action)(() => F.ShowDetail(m.E))); } } };
            _g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var row = _g.Rows[e.RowIndex];
                if (row.Tag is FindResult) { e.CellStyle.BackColor = Theme.Panel; e.CellStyle.ForeColor = Theme.Acc; e.CellStyle.Font = new Font("Segoe UI Semibold", 9.5f); return; }
                var m = row.Tag as GridMatch;
                if (m == null) return;
                var col = _g.Columns[e.ColumnIndex].Name;
                if (col == "conf" || col == "match")
                    e.CellStyle.ForeColor = m.Match.Kind == ScriptMatch.Kind.Exact || m.Match.Kind == ScriptMatch.Kind.Stamp ? Theme.Ok : m.Match.IsLikely ? Theme.Acc : m.Match.Kind == ScriptMatch.Kind.None ? Theme.Dim : Theme.Warn;
                if (col == "state" && (m.OtherTags.Count > 0 || !m.BestForPb)) e.CellStyle.ForeColor = Theme.Warn;
            };

            _count = Dlg.Note("", Theme.Txt, 700);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            _update = Theme.Button("Update scripts in selected", true); _update.AccessibleName = "Update scripts in selected";
            new ToolTip().SetToolTip(_update, "Write each workshop script's Script.cs into the selected PBs and record the links. Each blueprint is snapshotted first, checked afterwards and restored if the check fails.");
            _update.Click += (o, e) => Confirm(false);
            _link = Theme.Button("Record links only"); _link.AccessibleName = "Record links only";
            new ToolTip().SetToolTip(_link, "Record in each blueprint's notes file (bpo-notes.json) which workshop script the selected PBs run. Nothing in bp.sbc changes.");
            _link.Click += (o, e) => Confirm(true);
            var close = Theme.Button("Cancel"); close.Click += (o, e) => DialogResult = DialogResult.Cancel; close.AccessibleName = "Cancel";
            bottom.Controls.Add(close); bottom.Controls.Add(_update); bottom.Controls.Add(_link); bottom.Controls.Add(_count);
            CancelButton = close;
            Controls.Add(_g); Controls.Add(bottom); Controls.Add(top);
            Fill();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Back && OrganizerForm.BackKeyApplies(keyData, OrganizerForm.FocusedControl(this)) && !_g.IsCurrentCellInEditMode)
            {
                DialogResult = DialogResult.Cancel;
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>A recorded link whose PB is gone can only be unlinked, never selected here.</summary>
        static bool Selectable(GridMatch m) { return !(m.Linked != null && m.Linked.State == WsLinkState.PbMissing); }

        bool IsShown(GridMatch m) { return _possible.Checked || !(m.Match.Kind == ScriptMatch.Kind.Similar && !m.Match.IsLikely) || _sel.Contains(m); }

        void ToggleGroup(FindResult fr)
        {
            var shown = fr.Matches.Where(m => IsShown(m) && Selectable(m)).ToList();
            if (shown.Count == 0) return;
            if (shown.All(_sel.Contains)) foreach (var m in shown) _sel.Remove(m);
            else foreach (var m in shown) _sel.Add(m);
            RefreshTicks();
        }

        CheckState GroupState(FindResult fr)
        {
            var shown = fr.Matches.Where(m => IsShown(m) && Selectable(m)).ToList();
            var on = shown.Count(_sel.Contains);
            return on == 0 ? CheckState.Unchecked : on == shown.Count ? CheckState.Checked : CheckState.Indeterminate;
        }

        void RefreshTicks()
        {
            foreach (DataGridViewRow row in _g.Rows)
            {
                var fr = row.Tag as FindResult; var m = row.Tag as GridMatch;
                if (fr != null) row.Cells["tick"].Value = GroupState(fr);
                else if (m != null) row.Cells["tick"].Value = _sel.Contains(m) ? CheckState.Checked : CheckState.Unchecked;
            }
            Sync();
        }

        string State(GridMatch m, ScriptSource s)
        {
            var parts = new List<string>();
            if (m.Linked != null) parts.Add(m.Linked.StateText);
            else if (m.Current) parts.Add("same code, not linked yet");
            if (!m.BestForPb) parts.Add("better match: " + m.BetterScript);
            if (m.OtherLinks.Count > 0) parts.Add("linked to " + string.Join(", ", m.OtherLinks));
            if (m.OtherTags.Count > 0) parts.Add("tag of " + string.Join(", ", m.OtherTags));
            return string.Join(" · ", parts);
        }

        void Fill()
        {
            _g.Rows.Clear();
            foreach (var fr in R.Results)
            {
                var shown = fr.Matches.Where(IsShown).ToList();
                int ex = fr.Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Exact), li = fr.Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Similar && m.Match.IsLikely),
                    po = fr.Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Similar && !m.Match.IsLikely), lk = fr.Matches.Count(m => m.Linked != null);
                var h = _g.Rows.Add(GroupState(fr), fr.Script.Title + "  ·  workshop " + fr.Script.Workshop.Id, "", "", "",
                    Plural.N(fr.Matches.Count, "PB") + " in " + Plural.N(fr.Blueprints, "blueprint"), lk + " linked · " + ex + " exact · " + li + " likely · " + po + " possible");
                _g.Rows[h].Tag = fr;
                foreach (var m in shown)
                {
                    var conf = m.Match.Kind == ScriptMatch.Kind.None ? "-" : Math.Round(m.Match.Score * 100) + " %";
                    var matchText = m.Match.Kind == ScriptMatch.Kind.None ? (m.Linked != null ? "recorded link" : "no program") : m.Match.Text;
                    var i = _g.Rows.Add(_sel.Contains(m) ? CheckState.Checked : CheckState.Unchecked, "     " + (m.E.RelPath ?? m.E.Name), "#" + m.Pb + " " + m.PbName, conf, matchText, State(m, fr.Script), m.Projection ?? "");
                    _g.Rows[i].Tag = m;
                }
            }
            GridSort.Apply(_g);
            Sync();
        }

        List<BulkPick> Chosen()
        {
            return R.Results.SelectMany(fr => fr.Matches.Where(m => _sel.Contains(m) && Selectable(m)).Select(m => new BulkPick { Script = fr.Script, M = m })).ToList();
        }

        void Sync()
        {
            var c = Chosen();
            var bps = c.Select(p => p.M.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var scripts = c.Select(p => p.Script.Workshop.Id).Distinct().Count();
            var conflicts = BulkWorkshop.Conflicts(c).Count;
            _count.Text = R.Summary + "\n" + Plural.N(c.Count, "PB") + " selected in " + Plural.N(bps, "blueprint") + " for " + Plural.N(scripts, "script") + (conflicts > 0 ? "  ·  " + Plural.N(conflicts, "PB") + " selected under more than one script: keep one" : "");
            _count.ForeColor = conflicts > 0 ? Theme.Warn : Theme.Txt;
            _update.Enabled = _link.Enabled = c.Count > 0 && conflicts == 0;
            _update.Text = c.Count == 0 ? "Update scripts in selected" : "Update " + Plural.N(c.Count, "PB") + " in " + Plural.N(bps, "blueprint") + "…";
            _link.Text = c.Count == 0 ? "Record links only" : "Record links for " + Plural.N(c.Count, "PB") + "…";
        }

        void Confirm(bool linkOnly)
        {
            var c = Chosen();
            if (c.Count == 0 || BulkWorkshop.Conflicts(c).Count > 0) return;
            var bps = c.GroupBy(p => p.M.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var scripts = c.Select(p => p.Script.Workshop.Id).Distinct().Count();
            var list = string.Join("\n", bps.Take(14).Select(g => "• " + (g.First().M.E.RelPath ?? g.First().M.E.Name) + ": " + string.Join(", ", g.Select(p => "#" + p.M.Pb + " → " + p.Script.Title).Take(3)) + (g.Count() > 3 ? " …" : "")));
            var text = (linkOnly ? "Record in the notes files that " + Plural.N(c.Count, "PB") + " in " + Plural.N(bps.Count, "blueprint") + " run " + Plural.N(scripts, "workshop script") + "." : "Write " + Plural.N(scripts, "workshop script") + " into " + Plural.N(c.Count, "PB") + " in " + Plural.N(bps.Count, "blueprint") + " and record the links.") +
                       "\n\n" + list + (bps.Count > 14 ? "\n… +" + (bps.Count - 14) + " more" : "") +
                       (linkOnly ? "\n\nOnly bpo-notes.json changes; bp.sbc, PB names and Custom Data stay as they are (a snapshot of the blueprint is taken first)."
                                 : "\n\nEach blueprint gets one snapshot in .history before it is written, is checked afterwards and restored if the check fails.");
            if (!ChoiceDialog.OkCancel(this, text, linkOnly ? "Record links only" : "Update scripts in selected", false, linkOnly ? "Record links only" : "Update")) return;
            Picks = c;
            DialogResult = linkOnly ? DialogResult.Yes : DialogResult.OK;
        }
    }
}
