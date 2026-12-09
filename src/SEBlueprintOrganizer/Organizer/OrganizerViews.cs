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
    /// <summary>Detail page, Duplicates, History and Publish.</summary>
    partial class OrganizerForm
    {
        // ---------- detail ----------

        BpEntry _detailEntry;
        bool _detailDirty, _filling;
        Label _dName, _dInfo, _dRecipeNote, _dB5;
        Button _dB5Button;
        TextBox _dFamily, _dVersion, _dSource, _dScripts, _dTags, _dNotes, _dPath;
        CheckBox _dCanonical;
        Button _dSave, _dApply, _dAssign;
        ComboBox _dSetup, _dApplyCode;
        DataGridView _dPbs;

        void BuildDetail()
        {
            _detailPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };

            var side = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 250, BackColor = Theme.Side, Padding = new Padding(12, 10, 10, 10), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            var back = Theme.Button("← Back to library", true);
            back.Margin = new Padding(0, 0, 0, 14); back.AccessibleName = "Back to library";
            new ToolTip().SetToolTip(back, "Back to the library (Esc or Backspace).");
            back.Click += (o, e) => CloseDetail();
            side.Controls.Add(back);
            side.Controls.Add(new Label { Text = "THIS BLUEPRINT", AutoSize = true, ForeColor = Theme.Dim, Font = new Font("Segoe UI Semibold", 8f) });
            _dName = new Label { AutoSize = true, MaximumSize = new Size(220, 0), Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Txt, Margin = new Padding(0, 4, 0, 2) };
            _dInfo = new Label { AutoSize = true, MaximumSize = new Size(220, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 0, 0, 14) };
            side.Controls.Add(_dName); side.Controls.Add(_dInfo);
            _dB5 = new Label { AutoSize = true, MaximumSize = new Size(220, 0), ForeColor = Theme.Warn, Margin = new Padding(0, -8, 0, 10), Visible = false };
            side.Controls.Add(_dB5);
            _dThumb = new PictureBox { Size = new Size(220, 124), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Panel, Margin = new Padding(0, 0, 0, 2), AccessibleName = "Thumbnail" };
            _dThumbNote = new Label { AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 0, 0, 12) };
            side.Controls.Add(_dThumb); side.Controls.Add(_dThumbNote);
            side.Controls.Add(new Label { Text = "ACTIONS", AutoSize = true, ForeColor = Theme.Dim, Font = new Font("Segoe UI Semibold", 8f), Margin = new Padding(0, 0, 0, 6) });
            Func<string, bool, Action, Button> act = (text, primary, a) =>
            {
                var b = Theme.Button(text, primary);
                b.AutoSize = false; b.Size = new Size(220, 30); b.TextAlign = ContentAlignment.MiddleLeft; b.Margin = new Padding(0, 0, 0, 6);
                b.Click += (o, e) => { if (_detailEntry != null) a(); };
                side.Controls.Add(b);
                return b;
            };
            act("Update scripts…", true, () => UpdateScripts(new List<BpEntry> { _detailEntry }, CodeFilter()));
            _dApply = act("Apply recipe…", false, () => ApplyRecipe());
            _dAssign = act("Assign script to PBs…", false, () => AssignScript(_detailEntry));
            act("Static test / Runtime test…", false, () => OpenTests(_detailEntry));
            act("Compare with…", false, () => OpenCompare(_detailEntry));
            act("Projections…", false, () => OpenProjections(_detailEntry));
            act("Set thumbnail…", false, () => SetThumbnail(_detailEntry));
            act("Export preview JPG…", false, () => ExportWorkshopJpg(_detailEntry));
            act("Snapshot now", false, () => SnapshotNow(_detailEntry));
            _dB5Button = act("Delete stale bp.sbcB5…", false, () => DeleteStaleB5(_detailEntry));
            _dB5Button.Visible = false;
            act("Move to folder…", false, () => MoveBlueprint(_detailEntry));
            act("Open folder in Explorer", false, () => OpenFolder(_detailEntry.Path));
            var del = act("Delete (snapshot first)…", false, () => DeleteBlueprints(new List<BpEntry> { _detailEntry }));
            del.ForeColor = Theme.Bad;
            side.Controls.Add(new Label { Text = "Every change to bp.sbc snapshots the folder to .history first. Notes file edits do not.", AutoSize = true, MaximumSize = new Size(220, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 10, 0, 0) });

            var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(14, 10, 14, 10), BackColor = Theme.Bg };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));

            // sidecar editor
            var sc = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Panel, Padding = new Padding(12), Margin = new Padding(0, 0, 10, 0), AutoScroll = true };
            sc.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            sc.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var scTitle = new Label { Text = "Blueprint notes (bpo-notes.json)", AutoSize = true, Font = Theme.UiBold, ForeColor = Theme.Txt, Margin = new Padding(0, 0, 0, 10) };
            sc.Controls.Add(scTitle, 0, 0); sc.SetColumnSpan(scTitle, 2);
            Func<string, bool, TextBox> field = (label, multi) =>
            {
                var t = new TextBox { Dock = DockStyle.Fill, BackColor = Theme.Bg, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, Multiline = multi, Height = multi ? 90 : 24, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, Margin = new Padding(0, 2, 0, 6) };
                t.TextChanged += (o, e) => MarkDirty();
                var r = sc.RowCount++;
                sc.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 6, 6, 0) }, 0, r);
                sc.Controls.Add(t, 1, r);
                return t;
            };
            sc.RowCount = 1;
            _dPath = field("Path", false); _dPath.ReadOnly = true; _dPath.ForeColor = Theme.Dim;
            _dFamily = field("Family", false);
            _dVersion = field("Version", false);
            _dSource = field("Source", false);
            SetCue(_dSource, "blueprint this was copied from (path relative to local)");
            _dScripts = field("Scripts", false);
            SetCue(_dScripts, "project codes, comma separated (FS, GM)");
            _dTags = field("Tags", false);
            SetCue(_dTags, "free text, comma separated (display and search only)");
            _dNotes = field("Notes", true);
            _dCanonical = new CheckBox { Text = "Canonical version of the family (★)", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 4, 0, 8) };
            _dCanonical.CheckedChanged += (o, e) => MarkDirty();
            var rr = sc.RowCount++;
            sc.Controls.Add(_dCanonical, 1, rr);
            _dSave = Theme.Button("Save notes", true);
            _dSave.Click += (o, e) => SaveSidecar();
            var rs = sc.RowCount++;
            sc.Controls.Add(_dSave, 1, rs);

            // right side
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, BackColor = Theme.Bg, Margin = new Padding(0) };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.Controls.Add(new Label { Text = "Scripts on this blueprint", AutoSize = true, Font = Theme.UiBold, ForeColor = Theme.Txt, Margin = new Padding(0, 0, 0, 6) }, 0, 0);
            _dPbs = new DataGridView();
            Theme.StyleGrid(_dPbs);
            _dPbs.Dock = DockStyle.Fill;
            AddCol(_dPbs, "block", "Programmable block", 220, fill: true);
            AddCol(_dPbs, "code", "Script", 70);
            AddCol(_dPbs, "stamp", "Stamp", 110);
            AddCol(_dPbs, "state", "vs local build", 120);
            AddCol(_dPbs, "proj", "Where", 110);
            GridSort.Enable(_dPbs);
            _dPbs.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0 || _dPbs.Columns[e.ColumnIndex].Name != "state") return;
                var s = e.Value as string ?? "";
                e.CellStyle.ForeColor = s == "current" ? Theme.Ok : s == "behind" ? Theme.Warn : Theme.Dim;
            };
            right.Controls.Add(_dPbs, 0, 1);
            var recipe = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, BackColor = Theme.Panel, Padding = new Padding(10), Margin = new Padding(0, 10, 0, 0), WrapContents = true };
            recipe.Controls.Add(Theme.Label("Recipe setup", Theme.Txt, Theme.UiBold));
            _dApplyCode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80, BackColor = Theme.Bg, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0) };
            _dSetup = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, BackColor = Theme.Bg, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0) };
            _dApplyCode.SelectedIndexChanged += (o, e) => FillSetups();
            var bApply = Theme.Button("Apply recipe");
            bApply.Click += (o, e) => ApplyRecipe();
            _dRecipeNote = new Label { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 8, 0, 0) };
            recipe.Controls.AddRange(new Control[] { _dApplyCode, _dSetup, bApply });
            recipe.SetFlowBreak(bApply, true);
            recipe.Controls.Add(_dRecipeNote);
            right.Controls.Add(recipe, 0, 2);

            main.Controls.Add(sc, 0, 0);
            main.Controls.Add(right, 1, 0);
            _detailPanel.Controls.Add(main);
            _detailPanel.Controls.Add(side);
        }

        void MarkDirty() { if (!_filling) { _detailDirty = true; if (_dSave != null) _dSave.Text = "Save notes *"; } }

        internal void ShowDetail(BpEntry e)
        {
            if (_detailEntry != null && _detailDirty && !string.Equals(_detailEntry.Path, e.Path, StringComparison.OrdinalIgnoreCase) &&
                MessageBox.Show(this, "Discard the unsaved notes file changes on " + _detailEntry.Name + "?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _detailEntry = e;
            _filling = true;
            _dName.Text = (e.Canonical ? "★ " : "") + e.Name;
            _dInfo.Text = e.RelPath + "\n" + e.Blocks.ToString("N0") + " blocks · " + Plural.N(e.Grids, "grid") + " · " + e.GridSize + "\n" + FmtSize(e.FolderBytes) + " · changed " + e.Changed.ToString("yyyy-MM-dd HH:mm") +
                (DupStatus(e).Length > 0 ? "\n" + DupStatus(e) : "") + (e.Error != null ? "\nError: " + e.Error : "") + (e.SidecarError != null ? "\nNotes file: " + e.SidecarError : "");
            DateTime sbcT, b5T;
            var b5State = B5.Check(e.Path, out sbcT, out b5T);
            _dB5.Text = B5.Describe(b5State, sbcT, b5T);
            _dB5.ForeColor = b5State == B5State.Stale ? Theme.Bad : Theme.Warn;
            _dB5.Visible = b5State == B5State.Missing || b5State == B5State.Stale;
            _dB5Button.Visible = b5State == B5State.Stale;
            _dPath.Text = e.RelPath;
            ShowDetailThumb(e);
            var untaggedPbs = (e.Pbs ?? new List<BpPb>()).Count(pb => !S.Projects.Any(p => (pb.Name ?? "").IndexOf(p.PbTag, StringComparison.OrdinalIgnoreCase) >= 0));
            _dAssign.Text = "Assign script to PBs…" + (untaggedPbs > 0 ? "  (" + untaggedPbs + " untagged)" : "");
            _dAssign.Enabled = e.HasPb;
            _dFamily.Text = e.Family ?? "";
            _dVersion.Text = e.Version ?? "";
            _dSource.Text = e.Source ?? "";
            _dScripts.Text = string.Join(", ", e.SidecarScripts ?? new List<string>());
            _dTags.Text = e.TagsText;
            _dNotes.Text = (e.Notes ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            _dCanonical.Checked = e.Canonical;
            _dSave.Text = e.HasSidecar ? "Save notes" : "Create notes";
            _detailDirty = false;
            _filling = false;

            _dPbs.Rows.Clear();
            foreach (var pb in e.Pbs ?? new List<BpPb>())
            {
                var latest = LatestStamp(pb.Code);
                var state = pb.Code == null ? (pb.HasProgram ? "untagged" : "empty") : latest == null ? "no local build" : pb.Stamp == latest ? "current" : !pb.HasProgram ? "empty" : "behind";
                _dPbs.Rows.Add(pb.Name, pb.Code ?? "", pb.Sha ?? "", state, pb.Projected ? "projection " + pb.Projection : "grid");
            }
            if (_dPbs.Rows.Count == 0) _dPbs.Rows.Add("(no programmable blocks)", "", "", "", "");
            GridSort.Apply(_dPbs);

            var codes = e.Codes.Where(c => S.Find(c) != null).ToList();
            _dApplyCode.Items.Clear();
            foreach (var c in codes) _dApplyCode.Items.Add(c);
            if (_dApplyCode.Items.Count > 0) _dApplyCode.SelectedIndex = codes.FindIndex(c => c == _code) >= 0 ? codes.FindIndex(c => c == _code) : 0;
            else FillSetups();
            _dApply.Enabled = codes.Any(HasRecipe);

            if (_tab == "lib")
            {
                _content.Controls.Clear();
                _content.Controls.Add(_detailPanel);
            }
            SetStatus(e.Path);
        }

        void FillSetups()
        {
            _dSetup.Items.Clear();
            var code = _dApplyCode.SelectedItem as string;
            var p = S.Find(code);
            if (p == null)
            {
                _dRecipeNote.Text = "No project code on this blueprint. Tag a PB or add the code to Scripts.";
                _dSetup.Enabled = false;
                return;
            }
            var rd = RecipeDefaults.For(p);
            if (!rd.HasRecipe)
            {
                _dRecipeNote.Text = "Skipped: " + p.Code + " has no recipe.json (not an error). Update scripts still pushes the script; the script fills its own defaults in game.";
                _dRecipeNote.ForeColor = Theme.Warn;
                _dSetup.Enabled = false;
                return;
            }
            _dSetup.Enabled = true;
            foreach (var s in rd.SetupNames) _dSetup.Items.Add(s);
            var full = rd.SetupNames.FindIndex(s => string.Equals(s, "Full", StringComparison.OrdinalIgnoreCase));
            if (_dSetup.Items.Count > 0) _dSetup.SelectedIndex = full >= 0 ? full : 0;
            _dRecipeNote.ForeColor = Theme.Dim;
            _dRecipeNote.Text = rd.Error != null ? "recipe.json: " + rd.Error : "Apply adds the recipe's groups, tags and missing Custom Data keys (snapshot first). " + Plural.N(rd.Items.Count, "Custom Data item") + " in the recipe.";
        }

        void ApplyRecipe()
        {
            var e = _detailEntry;
            var code = _dApplyCode.SelectedItem as string;
            var setup = _dSetup.SelectedItem as string;
            if (e == null || code == null || !HasRecipe(code)) { MessageBox.Show(this, "This blueprint has no project with a recipe.json.", AppTitle); return; }
            Bg("Checking recipe " + code + "/" + setup + " on " + e.Name, () => P.ApplySetup(e.Path, new SetupOptions { Code = code, Setup = setup }, true), plan =>
            {
                var b = plan.Before;
                if (plan.Error != null) { MessageBox.Show(this, plan.Error, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                var lines = new List<string>();
                foreach (var t in b.Tags) lines.Add("tag " + t.Tag + " on " + t.PbName);
                foreach (var c in b.CustomData) lines.Add("Custom Data [" + c.Section + "] on " + c.BlockName);
                foreach (var t in b.BlockTags) lines.Add("block tag " + t.Tag + " on " + t.BlockName + " (" + t.Where + ")");
                if (b.SidecarChanges) lines.Add("notes file");
                foreach (var i in b.Items.Where(x => !x.Ok && !x.Fixable)) lines.Add((i.Required ? "MISSING " : "missing (optional) ") + i.What + (string.IsNullOrEmpty(i.Note) ? "" : ": " + i.Note));
                if (!b.HasWrites) { MessageBox.Show(this, "Nothing to write for " + code + "/" + setup + ".\n\n" + string.Join("\n", lines.Take(25)), AppTitle); return; }
                if (MessageBox.Show(this, "Apply recipe " + code + "/" + setup + " to " + e.Name + "?\n\n" + string.Join("\n", lines.Take(25)) + (lines.Count > 25 ? "\n…" : "") + "\n\nA snapshot is taken first.",
                    AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Bg("Applying recipe", () => P.ApplySetup(e.Path, new SetupOptions { Code = code, Setup = setup }, false), r =>
                {
                    SetStatus(r.Ok ? "Recipe applied" + (P.LastSnapshot != null ? "; snapshot " + P.LastSnapshot.ArchiveName : "") : "Recipe applied with problems: " + (r.Error ?? (r.After == null ? "" : Plural.N(r.After.RequiredMissing, "required item") + " missing")));
                    if (!r.Ok) MessageBox.Show(this, r.Error ?? "Required items still missing after apply. Check the Static test.", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    RefreshIndex();
                });
            });
        }

        static List<string> SplitList(string s)
        {
            return (s ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        void SaveSidecar()
        {
            var e = _detailEntry;
            if (e == null) return;
            try
            {
                string err;
                var sc = Sidecar.TryLoad(e.Path, out err);
                if (err != null && MessageBox.Show(this, "The current notes file cannot be read (" + err + "). Overwrite it?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                if (sc == null) sc = Sidecar.New(e.Name, null, null, null);
                sc.Family = _dFamily.Text.Trim().Length == 0 ? null : _dFamily.Text.Trim();
                sc.Version = _dVersion.Text.Trim().Length == 0 ? null : _dVersion.Text.Trim();
                var src = _dSource.Text.Trim().Replace('\\', '/');
                if (src.Length > 0 && !Directory.Exists(LibraryScan.FullPath(P.BlueprintsDir, src)) &&
                    MessageBox.Show(this, "Source '" + src + "' is not a folder under local. Save anyway?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                sc.Source = src.Length == 0 ? null : src;
                sc.Scripts = SplitList(_dScripts.Text).Select(x => x.ToUpperInvariant()).ToList();
                sc.Tags = SplitList(_dTags.Text);
                sc.Notes = _dNotes.Text.Replace("\r\n", "\n").Trim();
                if (sc.Notes.Length == 0) sc.Notes = null;
                var makeCanonical = _dCanonical.Checked && !sc.Canonical;
                if (!_dCanonical.Checked) sc.Canonical = false;
                P.SaveSidecar(e.Path, sc);
                if (makeCanonical && Idx != null) P.SetCanonical(Idx, e.Path);
                _detailDirty = false;
                _dSave.Text = "Save notes";
                SetStatus("Saved " + Sidecar.PathIn(e.Path));
                RefreshIndex();
            }
            catch (Exception ex) { Error(ex); }
        }

        /// <summary>The control that has the keyboard focus, however deep it sits in nested panels.</summary>
        internal static Control FocusedControl(ContainerControl root)
        {
            Control c = root;
            while (c is ContainerControl && ((ContainerControl)c).ActiveControl != null) c = ((ContainerControl)c).ActiveControl;
            return c;
        }

        /// <summary>True when Esc / Backspace should leave a sub-view: not while a text box has the focus and holds text.</summary>
        internal static bool BackKeyApplies(Keys key, Control focused)
        {
            if (key != Keys.Escape && key != Keys.Back) return false;
            var tb = focused as TextBoxBase;
            return tb == null || tb.TextLength == 0;
        }

        /// <summary>Esc and Backspace go back from the blueprint details to the library (asking first when the notes are unsaved).</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_detailEntry != null && _tab == "lib" && _detailPanel.Parent != null && BackKeyApplies(keyData, FocusedControl(this)))
            {
                CloseDetail();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void CloseDetail()
        {
            if (_detailEntry != null && _detailDirty &&
                MessageBox.Show(this, "Discard the unsaved notes file changes on " + _detailEntry.Name + "?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _detailEntry = null;
            _detailDirty = false;
            if (_tab == "lib") { _content.Controls.Clear(); _content.Controls.Add(_libPanel); }
        }

        // ---------- duplicates ----------

        DataGridView _dupGrid;
        Label _dupTitle;
        Button _dupDelete;
        readonly HashSet<string> _dupTicked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void BuildDuplicates()
        {
            _dupPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 10, 14, 8) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            _dupTitle = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Txt, Text = "Duplicates" };
            head.Controls.Add(_dupTitle);
            head.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Dim, Text = "Exact: same blocks, positions, orientation and paint (any name). Near: the blueprints share a grid EntityId, or at least 30 % of the smaller one's block EntityIds (a copy or an edited save of the same build), whatever they are called, and only when the smaller blueprint has at least half the larger one's blocks. Baseline: canonical, else newest." });
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 6, 0, 0) };
            _dupDelete = Theme.Button("Snapshot and delete selected (0)");
            _dupDelete.ForeColor = Theme.Bad;
            _dupDelete.Click += (o, e) =>
            {
                var list = Entries.Where(x => _dupTicked.Contains(x.Path)).ToList();
                DeleteBlueprints(list);
                _dupTicked.Clear();
            };
            var tickExact = Theme.Button("Select all exact copies");
            tickExact.Click += (o, e) => { foreach (var g in Dups.Where(x => x.Exact)) foreach (var m in g.Members.Where(m => !m.Baseline)) _dupTicked.Add(m.E.Path); RebuildDups(); };
            var keepAll = Theme.Button("Keep all (clear selects)");
            keepAll.Click += (o, e) => { _dupTicked.Clear(); RebuildDups(); };
            var dupCmp = Theme.Button("Compare selected with baseline…");
            dupCmp.Click += (o, e) =>
            {
                var m = _dupGrid.CurrentRow == null ? null : _dupGrid.CurrentRow.Tag as DupMember;
                var g = m == null ? (_dupGrid.CurrentRow == null ? null : _dupGrid.CurrentRow.Tag as DupGroup) : Dups.FirstOrDefault(x => x.Members.Contains(m));
                if (g == null) return;
                var bl = g.Members.FirstOrDefault(x => x.Baseline) ?? g.Members[0];
                var other = m != null && m != bl ? m : g.Members.FirstOrDefault(x => x != bl);
                if (other != null) OpenCompare(bl.E, other.E);
            };
            bar.Controls.AddRange(new Control[] { _dupDelete, tickExact, keepAll, dupCmp, Theme.Label("Nothing is deleted without a snapshot in .history. No other guards.", Theme.Dim) });
            head.Controls.Add(bar);

            _dupGrid = new DataGridView();
            Theme.StyleGrid(_dupGrid);
            _dupGrid.Dock = DockStyle.Fill;
            _dupGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _dupGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "Delete", Width = 54, ThreeState = true, TrueValue = CheckState.Checked, FalseValue = CheckState.Unchecked, IndeterminateValue = CheckState.Indeterminate });
            AddCol(_dupGrid, "name", "Blueprint", 300);
            AddCol(_dupGrid, "folder", "Folder", 170);
            AddCol(_dupGrid, "blocks", "Blocks", 80, DataGridViewContentAlignment.MiddleRight);
            AddCol(_dupGrid, "delta", "vs baseline", 90, DataGridViewContentAlignment.MiddleRight);
            AddCol(_dupGrid, "changed", "Changed", 120);
            AddCol(_dupGrid, "why", "Why", 260, fill: true);
            _dupGrid.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var row = _dupGrid.Rows[e.RowIndex];
                if (row.Tag is DupGroup) { e.CellStyle.BackColor = Theme.Panel; e.CellStyle.ForeColor = ((DupGroup)row.Tag).Exact ? Theme.Bad : Theme.Warn; e.CellStyle.Font = new Font("Segoe UI Semibold", 9.5f); return; }
                var col = _dupGrid.Columns[e.ColumnIndex].Name;
                if (col != "name") e.CellStyle.ForeColor = Theme.Dim;
            };
            _dupGrid.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _dupGrid.Columns[e.ColumnIndex].Name != "tick") return;
                var tag = _dupGrid.Rows[e.RowIndex].Tag;
                var g = tag as DupGroup;
                if (g != null) DupTicks.Toggle(g, _dupTicked);   // family box: every grid except the newest (and a canonical one), or clear
                else
                {
                    var m = tag as DupMember;
                    if (m == null) return;
                    if (!_dupTicked.Remove(m.E.Path)) _dupTicked.Add(m.E.Path);
                }
                _dupGrid.EndEdit();
                RefreshDupTicks();
            };
            _dupGrid.CellDoubleClick += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var m = _dupGrid.Rows[e.RowIndex].Tag as DupMember;
                if (m == null) return;
                ShowTab("lib"); ShowDetail(m.E);
            };
            GridSort.Enable(_dupGrid, r => r.Tag is DupGroup);
            _dupPanel.Controls.Add(_dupGrid);
            _dupPanel.Controls.Add(head);
        }

        static CheckState ToCheck(TickState t) { return t == TickState.All ? CheckState.Checked : t == TickState.Some ? CheckState.Indeterminate : CheckState.Unchecked; }

        /// <summary>Re-reads every tick box from _dupTicked: members on/off, family boxes on / mixed / off.</summary>
        void RefreshDupTicks()
        {
            foreach (DataGridViewRow r in _dupGrid.Rows)
            {
                var g = r.Tag as DupGroup; var m = r.Tag as DupMember;
                if (g != null) r.Cells["tick"].Value = ToCheck(DupTicks.HeaderState(g, _dupTicked));
                else if (m != null) r.Cells["tick"].Value = _dupTicked.Contains(m.E.Path) ? CheckState.Checked : CheckState.Unchecked;
            }
            UpdateDupButton();
        }

        void UpdateDupButton() { _dupDelete.Text = "Snapshot and delete selected (" + _dupTicked.Count + ")"; _dupDelete.Enabled = _dupTicked.Count > 0; }

        void RebuildDups()
        {
            if (_dupGrid == null) return;
            _dupTicked.RemoveWhere(p => !Entries.Any(e => string.Equals(e.Path, p, StringComparison.OrdinalIgnoreCase)));
            var ex = Dups.Count(g => g.Exact);
            _dupTitle.Text = "Duplicates  ·  " + Plural.N(ex, "exact group") + ", " + Plural.N((Dups.Count - ex), "near group");
            _dupGrid.Rows.Clear();
            foreach (var g in Dups.OrderByDescending(x => x.Exact).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase))
            {
                var i = _dupGrid.Rows.Add(ToCheck(DupTicks.HeaderState(g, _dupTicked)), (g.Exact ? "Exact  " : "Near  ") + g.Title, "", "", "", "", g.Members.Count + " blueprints  ·  select to select all but the newest");
                _dupGrid.Rows[i].Tag = g;
                foreach (var m in g.Members.OrderByDescending(x => x.Baseline).ThenByDescending(x => x.E.Blocks).ThenByDescending(x => x.E.SbcTicks))
                {
                    var r = _dupGrid.Rows.Add(_dupTicked.Contains(m.E.Path) ? CheckState.Checked : CheckState.Unchecked, "     " + (m.Baseline ? "◆ " : "") + m.E.Name,
                        LibraryScan.FolderOf(m.E.RelPath) == "" ? "local" : LibraryScan.FolderOf(m.E.RelPath),
                        m.E.Blocks.ToString("N0"), m.Baseline ? "baseline" : m.DeltaPct.ToString("+0.0;-0.0;0") + " %",
                        m.E.Changed.ToString("yyyy-MM-dd HH:mm"), m.Baseline ? (m.E.Canonical ? "canonical (keep)" : "newest (baseline)") : m.Why);
                    _dupGrid.Rows[r].Tag = m;
                }
            }
            if (Dups.Count == 0) _dupGrid.Rows.Add(CheckState.Unchecked, "No duplicates found.", "", "", "", "", "");
            GridSort.Apply(_dupGrid);
            UpdateDupButton();
        }

        // ---------- history ----------

        DataGridView _histGrid;
        ComboBox _histFamily;
        Label _histInfo;
        bool _histLoading;

        void BuildHistory()
        {
            _histPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 10, 14, 8) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 90, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            head.Controls.Add(new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Txt, Text = "History  ·  snapshots" });
            _histInfo = new Label { AutoSize = true, ForeColor = Theme.Dim };
            head.Controls.Add(_histInfo);
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 6, 0, 0) };
            _histFamily = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0) };
            _histFamily.SelectedIndexChanged += (o, e) => { if (!_histLoading) LoadHistory(); };
            var restore = Theme.Button("Restore selected…", true);
            restore.Click += (o, e) => RestoreSelected(false);
            var restoreTo = Theme.Button("Restore as a copy…");
            restoreTo.Click += (o, e) => RestoreSelected(true);
            var open = Theme.Button("Open .history folder");
            open.Click += (o, e) => OpenFolder(H == null ? null : H.Root);
            var refresh = Theme.Button("Refresh");
            refresh.Click += (o, e) => LoadHistory();
            var cmp = Theme.Button("Compare with current…");
            cmp.Click += (o, e) => CompareSnapshotWithCurrent(_histGrid.CurrentRow == null ? null : _histGrid.CurrentRow.Tag as SnapshotInfo);
            bar.Controls.AddRange(new Control[] { _histFamily, restore, restoreTo, cmp, open, refresh });
            head.Controls.Add(bar);

            _histGrid = new DataGridView();
            Theme.StyleGrid(_histGrid);
            _histGrid.Dock = DockStyle.Fill;
            _histGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            AddCol(_histGrid, "when", "When", 140);
            AddCol(_histGrid, "family", "Family", 170);
            AddCol(_histGrid, "bp", "Blueprint (path when taken)", 260);
            AddCol(_histGrid, "trigger", "Trigger", 240, fill: true);
            AddCol(_histGrid, "fmt", "Format", 60);
            AddCol(_histGrid, "size", "Packed / original", 140, DataGridViewContentAlignment.MiddleRight);
            AddCol(_histGrid, "cd", "Saved Custom Data", 120);
            _histGrid.CellFormatting += (o, e) => { if (e.RowIndex >= 0 && _histGrid.Columns[e.ColumnIndex].Name != "bp" && _histGrid.Columns[e.ColumnIndex].Name != "trigger") e.CellStyle.ForeColor = Theme.Dim; };
            _histGrid.CellDoubleClick += (o, e) => { if (e.RowIndex >= 0) RestoreSelected(false); };
            GridSort.Enable(_histGrid);
            _histPanel.Controls.Add(_histGrid);
            _histPanel.Controls.Add(head);
        }

        void LoadHistory()
        {
            if (H == null || _histGrid == null) return;
            _histInfo.Text = H.Root + "  ·  " + H.FormatText + "  ·  per family: newest blueprint's latest snapshot + the edited one's (at most " + H.KeepPerFamily + ")  ·  restore snapshots the current folder first";
            var fam = _histFamily.SelectedIndex > 0 ? _histFamily.SelectedItem as string : null;
            Bg("Reading snapshots", () => H.List(), all =>
            {
                _histLoading = true;
                var fams = all.Select(s => s.Family).Where(f => f != null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                _histFamily.Items.Clear();
                _histFamily.Items.Add("All families (" + all.Count + ")");
                foreach (var f in fams) _histFamily.Items.Add(f);
                var keep = fam == null ? 0 : _histFamily.Items.IndexOf(fam);
                _histFamily.SelectedIndex = keep < 0 ? 0 : keep;
                _histLoading = false;
                var shown = _histFamily.SelectedIndex > 0 ? all.Where(s => string.Equals(s.Family, (string)_histFamily.SelectedItem, StringComparison.OrdinalIgnoreCase)).ToList() : all;
                _histGrid.Rows.Clear();
                foreach (var s in shown)
                {
                    var i = _histGrid.Rows.Add(s.CreatedLocal.ToString("yyyy-MM-dd HH:mm:ss"), s.Family, s.RelPath ?? s.Blueprint, s.Trigger, s.Format,
                        FmtSize(s.PackedBytes) + " / " + FmtSize(s.OriginalBytes), s.OwnedCustomData == null || s.OwnedCustomData.Count == 0 ? "" : Plural.N(s.OwnedCustomData.Count, "section"));
                    _histGrid.Rows[i].Tag = s;
                }
                GridSort.Apply(_histGrid);
                SetStatus(Plural.N(shown.Count, "snapshot"));
            });
        }

        void RestoreSelected(bool asCopy)
        {
            var s = _histGrid.CurrentRow == null ? null : _histGrid.CurrentRow.Tag as SnapshotInfo;
            if (s == null) return;
            string target = null;
            if (asCopy)
            {
                var name = (s.Blueprint ?? "restored") + " (restored " + s.CreatedLocal.ToString("yyyy-MM-dd HHmm") + ")";
                var rel = LibraryScan.FolderOf(s.RelPath ?? "");
                target = LibraryScan.FullPath(P.BlueprintsDir, rel.Length == 0 ? name : rel + "/" + name);
                if (Directory.Exists(target)) { MessageBox.Show(this, target + " already exists.", AppTitle); return; }
                if (MessageBox.Show(this, "Restore " + s.ArchiveName + " as a new blueprint?\n\n" + target, AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            else if (MessageBox.Show(this, "Restore " + (s.RelPath ?? s.Blueprint) + " from " + s.CreatedLocal.ToString("yyyy-MM-dd HH:mm:ss") + " (" + s.Trigger + ")?\n\nThe current folder is snapshotted first, then its contents are replaced.",
                AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Bg("Restoring " + s.ArchiveName, () => H.Restore(s, target, !asCopy), dir => { SetStatus("Restored to " + dir); RefreshIndex(); LoadHistory(); });
        }

        // ---------- workshop ----------

        void BuildPublish()
        {
            _workPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(24, 18, 24, 18) };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            flow.Controls.Add(new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Txt, Text = "Publish" });
            flow.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(760, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 6, 0, 14),
                Text = "Coming in a later version. The plan: pick the canonical blueprint of a family, check it passed Update scripts, Static test and the runtime checklist, " +
                       "strip test-only Custom Data, set the thumbnail and description, and copy it to a ready folder. Nothing is uploaded from here; publishing stays in the game." });
            foreach (var step in new[] { "1. Choose the canonical version", "2. Confirm scripts are current and tested", "3. Clean test Custom Data (snapshot first)", "4. Thumbnail and description", "5. Copy to a ready folder" })
                flow.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Dim, Text = step, Margin = new Padding(0, 2, 0, 2) });
            flow.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(760, 0), ForeColor = Theme.Txt, Margin = new Padding(0, 14, 0, 6),
                Text = "Available now: step 4, the thumbnail. thumb.png stays PNG in the blueprint folder. For publishing, Export preview JPG makes a JPG under 2 MB " +
                       "(the Steam preview limit) at the highest resolution that fits: quality starts at 90 and steps down to 60, then the picture is scaled down. " +
                       "It is on the details page and in the library row menu, or bpo thumb <blueprint> --workshop-jpg." });
            var wjpg = Theme.Button("Export preview JPG for the selected library blueprint…");
            wjpg.AutoSize = true;
            wjpg.Click += (o, e) =>
            {
                var sel = _grid != null && _grid.CurrentRow != null ? RowEntry(_grid, _grid.CurrentRow.Index) : null;
                if (sel == null) { MessageBox.Show(this, "Select a blueprint in the Library first, or use Export preview JPG… on its details page.", AppTitle); return; }
                ExportWorkshopJpg(sel);
            };
            flow.Controls.Add(wjpg);
            _workPanel.Controls.Add(flow);
        }
    }
}
