using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;
using CheckState = SEBlueprintOrganizer.Core.CheckState;

namespace SEBlueprintOrganizer
{
    static class Dlg
    {
        public static DataGridView Grid()
        {
            var g = new DataGridView();
            Theme.StyleGrid(g);
            g.Dock = DockStyle.Fill;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            GridSort.Enable(g);
            return g;
        }

        public static Label Title(string t) { return new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 12f), ForeColor = Theme.Txt, Margin = new Padding(0, 0, 0, 4) }; }
        public static Label Note(string t, Color? c = null, int max = 900) { return new Label { Text = t, AutoSize = true, MaximumSize = new Size(max, 0), ForeColor = c ?? Theme.Dim, Margin = new Padding(0, 2, 0, 6) }; }

        public static void Sizable(Form f, int w, int h)
        {
            Theme.Dialog(f);
            f.FormBorderStyle = FormBorderStyle.Sizable; f.MaximizeBox = true;
            f.Size = new Size(w, h); f.MinimumSize = new Size(Math.Min(w, 640), Math.Min(h, 420));
            f.Padding = new Padding(14, 10, 14, 10);
        }

        public static Color StateColor(CheckState s)
        {
            return s == CheckState.Ok ? Theme.Ok : s == CheckState.Fail ? Theme.Bad : s == CheckState.Warn ? Theme.Warn : Theme.Dim;
        }
    }

    /// <summary>Update scripts: what will be pushed, the Custom Data merge preview (single blueprint), reset / wipe toggles.</summary>
    class UpdateDialog : Form
    {
        readonly OrganizerForm F;
        readonly List<BpEntry> T;
        readonly List<string> Codes;   // the ticked scripts (null = every script on each grid)
        string Code { get { return Codes != null && Codes.Count == 1 ? Codes[0] : null; } }
        public UpdateOptions Options;
        CheckBox _reset, _wipe, _force;
        DataGridView _codes, _merge;
        Label _mergeNote;
        int _previewGen;

        public UpdateDialog(OrganizerForm f, List<BpEntry> targets, string code) : this(f, targets, code == null ? null : new List<string> { code }) { }

        public UpdateDialog(OrganizerForm f, List<BpEntry> targets, List<string> codeList)
        {
            F = f; T = targets; Codes = codeList != null && codeList.Count == 0 ? null : codeList;
            var code = Code;
            var single = targets.Count == 1;
            var plan = UpdatePlan.Build(targets, Codes);
            Text = "Update scripts";
            Dlg.Sizable(this, 1060, single ? 700 : 560);

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(single ? "Update scripts · " + targets[0].Name : "Update scripts · " + UpdatePlan.Summary(plan) + (Codes != null ? "  (" + string.Join(", ", Codes) + ")" : "")));
            var codes = Codes != null ? string.Join(" + ", Codes) : "every project code found on the grid";
            top.Controls.Add(Dlg.Note("Pushes the local build of " + codes + " into the tagged PBs (projected copies too). Custom Data: only missing keys of the script's own sections are filled from recipe.json; player values and key order stay. " +
                "Each blueprint: one snapshot to .history before its first write → write all its scripts → read back and check → restore from the snapshot if the check fails."));
            if (!single) top.Controls.Add(Dlg.Note(UpdatePlan.Summary(plan) + ". One snapshot per blueprint, one results window at the end.", Theme.Txt));

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = single ? 4 : 2, BackColor = Theme.Bg };
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, single ? 40 : 100));
            _codes = Dlg.Grid();
            if (single)
            {
                body.Controls.Add(Theme.Label("Scripts to push", Theme.Txt, Theme.UiBold), 0, 0);
                OrganizerForm.AddCol(_codes, "code", "Script", 70);
                OrganizerForm.AddCol(_codes, "blocks", "Blocks", 260);
                OrganizerForm.AddCol(_codes, "stamp", "New stamp", 120);
                OrganizerForm.AddCol(_codes, "status", "Plan", 260, fill: true);
                OrganizerForm.AddCol(_codes, "cd", "Custom Data", 230);
                _codes.Rows.Add("", "Reading the blueprint…", "", "", "");
                body.Controls.Add(_codes, 0, 1);
                body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                body.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
                var mh = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 10, 0, 0) };
                mh.Controls.Add(Theme.Label("Custom Data merge preview", Theme.Txt, Theme.UiBold));
                _mergeNote = Theme.Label("", Theme.Dim);
                mh.Controls.Add(_mergeNote);
                body.Controls.Add(mh, 0, 2);
                _merge = Dlg.Grid();
                OrganizerForm.AddCol(_merge, "sec", "Section", 110);
                OrganizerForm.AddCol(_merge, "block", "Block", 200);
                OrganizerForm.AddCol(_merge, "key", "Key", 160);
                OrganizerForm.AddCol(_merge, "cur", "Current", 160);
                OrganizerForm.AddCol(_merge, "def", "Recipe default", 160);
                OrganizerForm.AddCol(_merge, "res", "Result", 160, fill: true);
                _merge.CellFormatting += (o, e) =>
                {
                    if (e.RowIndex < 0) return;
                    var row = _merge.Rows[e.RowIndex].Tag as CdMergeRow;
                    if (row == null) { e.CellStyle.ForeColor = Theme.Dim; return; }
                    var col = _merge.Columns[e.ColumnIndex].Name;
                    if (col == "res") e.CellStyle.ForeColor = row.Fill ? Theme.Acc : Theme.Txt;
                    else if (col == "cur" && row.Current == null) e.CellStyle.ForeColor = Theme.Dim;
                    else if (col != "key") e.CellStyle.ForeColor = Theme.Dim;
                };
                body.Controls.Add(_merge, 0, 3);
            }
            else
            {
                body.Controls.Add(Theme.Label("Blueprints (each one independent: own snapshot, merge and result)", Theme.Txt, Theme.UiBold), 0, 0);
                OrganizerForm.AddCol(_codes, "bp", "Blueprint", 300);
                OrganizerForm.AddCol(_codes, "folder", "Folder", 200);
                OrganizerForm.AddCol(_codes, "codes", "Scripts to update", 160);
                OrganizerForm.AddCol(_codes, "pb", "Stamp now", 260, fill: true);
                foreach (var row in plan)
                {
                    var e = row.E;
                    var stamps = row.Codes.Select(c => { var pb = e.Pbs == null ? null : e.Pbs.FirstOrDefault(x => string.Equals(x.Code, c, StringComparison.OrdinalIgnoreCase)); return pb == null || string.IsNullOrEmpty(pb.Stamp) ? null : pb.Stamp.StartsWith(c + " ", StringComparison.OrdinalIgnoreCase) ? pb.Stamp : c + " " + pb.Stamp; }).Where(x => x != null);
                    _codes.Rows.Add(e.Name, LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath), string.Join(", ", row.Codes), string.Join(" · ", stamps));
                }
                body.Controls.Add(_codes, 0, 1);
            }

            var opts = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg };
            _reset = new CheckBox { Text = "Reset the script's own sections to recipe defaults", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 4, 6, 0) };
            r1.Controls.Add(_reset);
            r1.Controls.Add(new Label { Text = " OPEN DECISION ", AutoSize = true, BackColor = Theme.Warn, ForeColor = Theme.Bg, Font = new Font("Segoe UI Semibold", 7.5f), Margin = new Padding(0, 6, 8, 0) });
            r1.Controls.Add(Theme.Label("off = keep player values (default)", Theme.Dim));
            opts.Controls.Add(r1);
            _wipe = new CheckBox { Text = "Wipe ALL Custom Data on the script PBs (every script's sections), then fill defaults", AutoSize = true, ForeColor = Theme.Bad, Margin = new Padding(0, 4, 0, 0) };
            opts.Controls.Add(_wipe);
            _force = new CheckBox { Text = "Also overwrite PBs whose program is stamped by another project", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 4, 0, 0) };
            opts.Controls.Add(_force);
            _reset.CheckedChanged += (o, e) => Preview();
            _wipe.CheckedChanged += (o, e) => { if (_wipe.Checked && MessageBox.Show(this, "Wipe ALL Custom Data on the script PBs? Other scripts' settings on those PBs are lost (the snapshot keeps them).", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) _wipe.Checked = false; Preview(); };
            _force.CheckedChanged += (o, e) => Preview();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var ok = Theme.Button(single ? "Snapshot and update" : "Snapshot and update " + UpdatePlan.Short(plan), true);
            ok.Click += (o, e) => { Options = MakeOptions(false); DialogResult = DialogResult.OK; };
            var cancel = Theme.Button("Cancel");
            cancel.Click += (o, e) => { DialogResult = DialogResult.Cancel; };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;

            Controls.Add(body);
            Controls.Add(top);
            Controls.Add(opts);
            Controls.Add(buttons);
            if (single) Shown += (o, e) => Preview();
        }

        UpdateOptions MakeOptions(bool dry)
        {
            return new UpdateOptions
            {
                Codes = Codes == null ? null : T.Count == 1 ? (UpdatePlan.CodesFor(T[0], Codes) ?? Codes) : Codes,
                ResetOwnSections = _reset.Checked, WipeAll = _wipe.Checked, Force = _force.Checked, DryRun = dry,
            };
        }

        void Preview()
        {
            if (T.Count != 1 || _merge == null) return;
            var gen = ++_previewGen;
            var o = MakeOptions(true);
            var dir = T[0].Path;
            UseWaitCursor = true;
            Task.Run(() =>
            {
                GridUpdateResult r = null; Exception err = null;
                try { r = F.Up.Preview(dir, o); } catch (Exception ex) { err = ex; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || gen != _previewGen) return;
                        UseWaitCursor = false;
                        _codes.Rows.Clear(); _merge.Rows.Clear();
                        if (err != null) { _codes.Rows.Add("", "Preview failed: " + err.Message, "", "", ""); return; }
                        if (r.Codes.Count == 0) _codes.Rows.Add("", r.Message ?? "No tagged PB on this grid.", "", r.Status, "");
                        foreach (var c in r.Codes)
                            _codes.Rows.Add(c.Code, string.Join(", ", c.Blocks), c.Stamp ?? "", c.Status + (string.IsNullOrEmpty(c.Message) ? "" : ": " + c.Message), c.CdSummary);
                        foreach (var m in r.Merge)
                        {
                            var i = _merge.Rows.Add("[" + m.Section + "]", m.Block, m.Key, m.Current ?? "(missing)", m.Default ?? "", m.Result ?? "");
                            _merge.Rows[i].Tag = m;
                        }
                        var skipped = r.Codes.Where(c => c.RecipeSkipped).Select(c => c.Code).ToList();
                        if (r.Merge.Count == 0) _merge.Rows.Add("", skipped.Count > 0 ? "Skipped: " + string.Join(", ", skipped) + " has no recipe.json (not an error)." : "No owned keys to merge.", "", "", "", "");
                        _mergeNote.Text = r.Merge.Count(m => m.Fill) + " key(s) will be filled, " + r.Merge.Count(m => !m.Fill) + " kept" + (skipped.Count > 0 ? " · no recipe.json: " + string.Join(", ", skipped) : "");
                    }));
                }
                catch { }
            });
        }
    }

    /// <summary>Per-grid results of Update scripts.</summary>
    class ResultsDialog : Form
    {
        public ResultsDialog(List<GridUpdateResult> results)
        {
            Text = "Update scripts · results";
            Dlg.Sizable(this, 1060, 520);
            var ok = results.Count(r => r.Ok);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(ok + " of " + results.Count + " blueprint(s) updated"));
            if (results.Any(r => r.Restored)) top.Controls.Add(Dlg.Note("Failed checks were restored from their snapshot.", Theme.Warn));
            var g = Dlg.Grid();
            OrganizerForm.AddCol(g, "bp", "Blueprint", 260);
            OrganizerForm.AddCol(g, "status", "Result", 110);
            OrganizerForm.AddCol(g, "codes", "Scripts", 300, fill: true);
            OrganizerForm.AddCol(g, "cd", "Custom Data", 230);
            OrganizerForm.AddCol(g, "snap", "Snapshot", 210);
            foreach (var r in results)
            {
                var codes = string.Join("; ", r.Codes.Select(c => c.Code + " " + c.Status + (string.IsNullOrEmpty(c.Message) ? "" : " (" + c.Message + ")")));
                var i = g.Rows.Add(r.RelPath ?? r.Name, r.Status + (r.Restored ? " (restored)" : ""), codes.Length > 0 ? codes : r.Message ?? "",
                    string.Join("; ", r.Codes.Select(c => c.CdSummary)), r.Snapshot == null ? "" : r.Snapshot.ArchiveName);
                g.Rows[i].Tag = r;
                if (!string.IsNullOrEmpty(r.Message) && codes.Length > 0) g.Rows[i].Cells["codes"].ToolTipText = r.Message;
            }
            g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0 || g.Columns[e.ColumnIndex].Name != "status") return;
                var r = g.Rows[e.RowIndex].Tag as GridUpdateResult;
                e.CellStyle.ForeColor = r != null && r.Ok ? Theme.Ok : Theme.Bad;
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var close = Theme.Button("Close", true);
            close.Click += (o, e) => Close();
            buttons.Controls.Add(close);
            AcceptButton = close; CancelButton = close;
            Controls.Add(g); Controls.Add(top); Controls.Add(buttons);
        }
    }

    /// <summary>Static test (read-only) and the runtime checklist (stub: records "tested" in the sidecar).</summary>
    class TestsDialog : Form
    {
        readonly OrganizerForm F;
        readonly BpEntry E;
        ComboBox _setup, _code;
        DataGridView _checks;
        ListBox _foreign;
        Label _when;
        CheckedListBox _runtime;
        Button _done;

        public TestsDialog(OrganizerForm f, BpEntry e, string code)
        {
            F = f; E = e;
            Text = "Tests · " + e.Name;
            Dlg.Sizable(this, 1180, 640);
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Bg };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, BackColor = Theme.Bg, Margin = new Padding(0, 0, 12, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            var head = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            head.Controls.Add(Dlg.Title("Static test"));
            head.Controls.Add(Dlg.Note("Reads the file only: it never writes, fixes or restores.", Theme.Dim, 640));
            left.Controls.Add(head, 0, 0);
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg };
            _code = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0) };
            _code.Items.Add("All codes");
            foreach (var c in e.Codes) _code.Items.Add(c);
            _code.SelectedIndex = code != null && e.Codes.Contains(code) ? _code.Items.IndexOf(code) : 0;
            _setup = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 120, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0), Text = "Full" };
            foreach (var c in e.Codes)
            {
                var p = f.S.Find(c);
                if (p == null) continue;
                foreach (var s in RecipeDefaults.For(p).SetupNames) if (!_setup.Items.Contains(s)) _setup.Items.Add(s);
            }
            var run = Theme.Button("Run static test", true);
            run.Click += (o, ev) => Run();
            _when = Theme.Label("", Theme.Dim);
            bar.Controls.AddRange(new Control[] { Theme.Label("Script"), _code, Theme.Label("Recipe setup"), _setup, run, _when });
            left.Controls.Add(bar, 0, 1);
            _checks = Dlg.Grid();
            OrganizerForm.AddCol(_checks, "mark", "", 30, DataGridViewContentAlignment.MiddleCenter);
            OrganizerForm.AddCol(_checks, "code", "Script", 60);
            OrganizerForm.AddCol(_checks, "check", "Check", 200);
            OrganizerForm.AddCol(_checks, "result", "Result", 300, fill: true).DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _checks.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            _checks.CellFormatting += (o, ev) =>
            {
                if (ev.RowIndex < 0) return;
                var c = _checks.Rows[ev.RowIndex].Tag as StaticCheck;
                if (c == null) return;
                var col = _checks.Columns[ev.ColumnIndex].Name;
                if (col == "mark") ev.CellStyle.ForeColor = Dlg.StateColor(c.State);
                else if (col == "result" && c.State == CheckState.Skipped) ev.CellStyle.ForeColor = Theme.Dim;
            };
            left.Controls.Add(_checks, 0, 2);
            left.Controls.Add(Theme.Label("Flagged for manual review: other scripts' sections in a script PB (never removed automatically)", Theme.Warn), 0, 3);
            _foreign = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, IntegralHeight = false };
            left.Controls.Add(_foreign, 0, 4);

            var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(12) };
            right.Controls.Add(Dlg.Title("Runtime test"));
            right.Controls.Add(new Label { Text = " CHECKLIST · RECORDING COMES LATER ", AutoSize = true, BackColor = Theme.Warn, ForeColor = Theme.Bg, Font = new Font("Segoe UI Semibold", 7.5f), Margin = new Padding(0, 0, 0, 8) });
            right.Controls.Add(Dlg.Note("Done by hand in a test world. Ticking all and pressing the button marks the scripts on this grid as tested in its sidecar.", Theme.Dim, 360));
            _runtime = new CheckedListBox { Width = 370, Height = 200, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, CheckOnClick = true };
            _runtime.Items.AddRange(new object[] {
                "Paste the blueprint in a test world (creative)",
                "The PB compiles without errors",
                "Script echo shows the new stamp",
                "Custom Data looks right (own sections, player values kept)",
                "The script finds its groups and blocks",
                "Main function works in flight / in use",
                "No exceptions after a few minutes",
            });
            _runtime.ItemCheck += (o, ev) => BeginInvoke((Action)(() => _done.Enabled = _runtime.CheckedItems.Count == _runtime.Items.Count && E.Codes.Count > 0));
            right.Controls.Add(_runtime);
            _done = Theme.Button("Mark runtime test done", true);
            _done.Enabled = false;
            _done.Click += (o, ev) => MarkTested();
            right.Controls.Add(_done);

            split.Controls.Add(left, 0, 0);
            split.Controls.Add(right, 1, 0);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var close = Theme.Button("Close");
            close.Click += (o, ev) => Close();
            buttons.Controls.Add(close);
            CancelButton = close;
            Controls.Add(split); Controls.Add(buttons);
            Shown += (o, ev) => Run();
        }

        void Run()
        {
            var setup = string.IsNullOrWhiteSpace(_setup.Text) ? null : _setup.Text.Trim();
            var codes = _code.SelectedIndex > 0 ? new[] { (string)_code.SelectedItem } : null;
            var dir = E.Path;
            var s = F.S;
            UseWaitCursor = true;
            _checks.Rows.Clear();
            _checks.Rows.Add("", "", "Reading…", "");
            Task.Run(() =>
            {
                StaticReport r = null; Exception err = null;
                try { r = StaticTest.Run(s, dir, setup, codes); } catch (Exception ex) { err = ex; }
                try { BeginInvoke((Action)(() => Show(r, err))); } catch { }
            });
        }

        void Show(StaticReport r, Exception err)
        {
            if (IsDisposed) return;
            UseWaitCursor = false;
            _checks.Rows.Clear(); _foreign.Items.Clear();
            if (err != null || r.Error != null) { _checks.Rows.Add("✗", "", "Static test", err != null ? err.Message : r.Error); _when.Text = ""; return; }
            foreach (var c in r.Checks) { var i = _checks.Rows.Add(c.Mark, c.Code ?? "", c.Name, c.Result); _checks.Rows[i].Tag = c; }
            foreach (var x in r.Foreign) _foreign.Items.Add(x.ToString());
            if (r.Foreign.Count == 0) _foreign.Items.Add("Nothing flagged.");
            _when.Text = r.Summary + " · " + r.When.ToString("HH:mm:ss");
            _when.ForeColor = r.Ok ? Theme.Ok : Theme.Bad;
        }

        void MarkTested()
        {
            try
            {
                string err;
                var sc = Sidecar.TryLoad(E.Path, out err);
                if (err != null) throw new InvalidOperationException(err);
                if (sc == null) sc = Sidecar.New(E.Name, E.Family, E.Codes, null);
                var codes = _code.SelectedIndex > 0 ? new List<string> { (string)_code.SelectedItem } : E.Codes;
                foreach (var c in codes)
                {
                    LastPush lp;
                    if (!sc.LastPushed.TryGetValue(c, out lp) || lp == null) { lp = new LastPush { PushedAt = null }; sc.LastPushed[c] = lp; }
                    lp.Tested = true;
                }
                F.P.SaveSidecar(E.Path, sc);
                F.SetStatus("Runtime test recorded for " + string.Join(", ", codes) + " on " + E.Name);
                F.RefreshIndex();
                _done.Enabled = false;
                _done.Text = "Recorded";
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }

    /// <summary>Static test across the ticked grids of a script view.</summary>
    class StaticSummaryDialog : Form
    {
        public StaticSummaryDialog(List<StaticReport> reports)
        {
            Text = "Static test · " + reports.Count + " blueprint(s)";
            Dlg.Sizable(this, 1060, 560);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(reports.Count(r => r.Ok) + " of " + reports.Count + " passed"));
            top.Controls.Add(Dlg.Note("Read-only. Open a blueprint's details for the full report and the runtime checklist."));
            var g = Dlg.Grid();
            OrganizerForm.AddCol(g, "bp", "Blueprint", 280);
            OrganizerForm.AddCol(g, "sum", "Summary", 260);
            OrganizerForm.AddCol(g, "fails", "Failed / flagged checks", 400, fill: true);
            foreach (var r in reports)
            {
                var bad = r.Checks.Where(c => c.State == CheckState.Fail || c.State == CheckState.Warn).Select(c => c.ToString()).Concat(r.Foreign.Select(x => "flag: " + x)).ToList();
                var i = g.Rows.Add(r.RelPath ?? r.Name, r.Summary, bad.Count == 0 ? "" : string.Join(" | ", bad));
                g.Rows[i].Tag = r;
            }
            g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0 || g.Columns[e.ColumnIndex].Name != "sum") return;
                var r = g.Rows[e.RowIndex].Tag as StaticReport;
                e.CellStyle.ForeColor = r != null && r.Ok ? (r.Warns > 0 || r.Foreign.Count > 0 ? Theme.Warn : Theme.Ok) : Theme.Bad;
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var close = Theme.Button("Close", true);
            close.Click += (o, e) => Close();
            buttons.Controls.Add(close);
            AcceptButton = close; CancelButton = close;
            Controls.Add(g); Controls.Add(top); Controls.Add(buttons);
        }
    }

    /// <summary>Pick a folder under local (existing or new).</summary>
    class MoveDialog : Form
    {
        ComboBox _folder;
        public string Folder { get { return (_folder.Text ?? "").Trim().Replace('\\', '/').Trim('/') == "(local)" ? "" : (_folder.Text ?? "").Trim().Replace('\\', '/').Trim('/'); } }

        public MoveDialog(BpEntry e, List<string> folders)
        {
            Theme.Dialog(this);
            Text = "Move " + e.Name;
            Size = new Size(560, 230);
            Padding = new Padding(14);
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            flow.Controls.Add(Dlg.Note("Now: " + e.RelPath, Theme.Txt, 500));
            flow.Controls.Add(Dlg.Note("Folder under local (pick one or type a new one, e.g. Ships/Miners). Sidecar source paths that point here are updated.", Theme.Dim, 500));
            _folder = new ComboBox { Width = 500, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
            _folder.Items.Add("(local)");
            foreach (var f in folders) _folder.Items.Add(f);
            _folder.Text = LibraryScan.FolderOf(e.RelPath) == "" ? "(local)" : LibraryScan.FolderOf(e.RelPath);
            flow.Controls.Add(_folder);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg };
            var ok = Theme.Button("Move", true);
            ok.Click += (o, ev) => { if (Folder.Contains("..")) { MessageBox.Show(this, "Stay inside local."); return; } DialogResult = DialogResult.OK; };
            var cancel = Theme.Button("Cancel");
            cancel.Click += (o, ev) => DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(flow); Controls.Add(buttons);
        }
    }
}
