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
                !ChoiceDialog.YesCancel(this, "Discard the unsaved notes file changes on " + _detailEntry.Name + "?", AppTitle, true, "Discard")) return;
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
                if (!ChoiceDialog.YesCancel(this, "Apply recipe " + code + "/" + setup + " to " + e.Name + "?\n\n" + string.Join("\n", lines.Take(25)) + (lines.Count > 25 ? "\n…" : "") + "\n\nA snapshot is taken first.",
                    AppTitle, false, "Apply")) return;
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
                if (err != null && !ChoiceDialog.YesCancel(this, "The current notes file cannot be read (" + err + "). Overwrite it?", AppTitle, true, "Overwrite")) return;
                if (sc == null) sc = Sidecar.New(e.Name, null, null, null);
                sc.Family = _dFamily.Text.Trim().Length == 0 ? null : _dFamily.Text.Trim();
                sc.Version = _dVersion.Text.Trim().Length == 0 ? null : _dVersion.Text.Trim();
                var src = _dSource.Text.Trim().Replace('\\', '/');
                if (src.Length > 0 && !Directory.Exists(LibraryScan.FullPath(P.BlueprintsDir, src)) &&
                    !ChoiceDialog.YesCancel(this, "Source '" + src + "' is not a folder under local. Save anyway?", AppTitle, false, "Save anyway")) return;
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
                !ChoiceDialog.YesCancel(this, "Discard the unsaved notes file changes on " + _detailEntry.Name + "?", AppTitle, true, "Discard")) return;
            _detailEntry = null;
            _detailDirty = false;
            if (_tab == "lib") { _content.Controls.Clear(); _content.Controls.Add(_libPanel); }
        }

        // ---------- duplicates ----------
        // v10: the same family grouping and rows as the library table, limited to the families that hold an exact or near duplicate.
        // A near match with another name is listed under its baseline's family, and the Why column says so.

        DataGridView _dupGrid;
        Label _dupTitle;
        Button _dupDelete, _dupFamilyBtn, _dupOlderBtn;
        string _dupTitleBase = "Duplicates";
        readonly HashSet<string> _dupTicked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _dupCollapsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<DupFamily> _dupFams = new List<DupFamily>();

        void BuildDuplicates()
        {
            _dupPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 10, 14, 8) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            _dupTitle = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Txt, Text = "Duplicates" };
            head.Controls.Add(_dupTitle);
            head.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(1100, 0), ForeColor = Theme.Dim, Margin = new Padding(0, 2, 0, 0), Text = "Grouped by family like the Library; only families with a duplicate are listed. Exact: same blocks, positions, orientation and paint (any name). Near: the blueprints share a grid EntityId, or at least 30 % of the smaller one's block EntityIds (a copy or an edited save of the same build), whatever they are called, and only when the smaller blueprint has at least half the larger one's blocks; a near match with another name is listed under its baseline's family. Baseline (◆): canonical, else the newest of its duplicates; it is never selected. Older versions (grey) are plain versions of the family that are not kept: select them with \"Also select older versions\"; the family's newest version and a canonical one are never offered. A blueprint whose grid matches another family's baseline is listed in that family (the same as in the Library), with its own name and a note." });
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 6, 0, 0) };
            _dupDelete = Theme.Button("Snapshot and delete selected (0)");
            _dupDelete.ForeColor = Theme.Bad;
            _dupDelete.Click += (o, e) =>
            {
                var list = DupDeletable(_dupTicked);
                DeleteBlueprints(list);
                _dupTicked.Clear();
            };
            var selAll = Theme.Button("Select all duplicates"); selAll.AccessibleName = "Select all duplicates";
            new ToolTip().SetToolTip(selAll, "Select every exact and near duplicate in every family listed. The baseline of each group stays unselected.");
            selAll.Click += (o, e) => { DupFamilies.SelectAll(_dupFams, _dupTicked); RefreshDupTicks(); };
            _dupFamilyBtn = Theme.Button("Select duplicates in this family"); _dupFamilyBtn.AccessibleName = "Select duplicates in this family";
            new ToolTip().SetToolTip(_dupFamilyBtn, "Select the duplicates of the family the highlighted row belongs to (the baseline stays unselected).");
            _dupFamilyBtn.Click += (o, e) => { var f = DupCurrentFamily(); if (f != null) { DupFamilies.SelectInFamily(f, _dupTicked); RefreshDupTicks(); } };
            _dupOlderBtn = Theme.Button("Also select older versions"); _dupOlderBtn.AccessibleName = "Also select older versions";
            new ToolTip().SetToolTip(_dupOlderBtn, "Also select every plain older version in the families listed (the grey ones): every version that is not a duplicate, not the baseline, not the family's newest version and not canonical. Nothing is deleted before you press Snapshot and delete, and every blueprint is snapshotted first.");
            _dupOlderBtn.Click += (o, e) => { DupFamilies.SelectOlder(_dupFams, _dupTicked); RefreshDupTicks(); };
            var tickExact = Theme.Button("Select all exact copies");
            tickExact.Click += (o, e) => { foreach (var p in DupFamilies.ExactCandidates(_dupFams)) _dupTicked.Add(p); RefreshDupTicks(); };
            var keepAll = Theme.Button("Select none");
            keepAll.Click += (o, e) => { _dupTicked.Clear(); RefreshDupTicks(); };
            var dupCmp = Theme.Button("Compare with baseline…");
            dupCmp.Click += (o, e) =>
            {
                var r = _dupGrid.CurrentRow == null ? null : _dupGrid.CurrentRow.Tag as DupRow;
                var fam = DupCurrentFamily();
                if (r == null && fam != null) r = fam.Duplicates.FirstOrDefault();
                if (r == null) return;
                if (r.Kind == DupKind.Baseline) { var other = fam == null ? null : fam.Duplicates.FirstOrDefault(x => x.Group == r.Group); if (other == null) return; r = other; }
                var bl = r.BaselineMember;
                if (bl != null && r.IsDuplicate) OpenCompare(bl.E, r.E);
            };
            _dupSearch = new SearchBox("Search name, family, folder, why", "Search duplicates") { Width = 240, Margin = new Padding(0, 3, 12, 0) };
            var dupTimer = new Timer { Interval = 200 };
            dupTimer.Tick += (o, e) => { dupTimer.Stop(); _dupQuery = _dupSearch.Text.Trim(); RebuildDups(); };
            _dupSearch.TextChanged += (o, e) => { dupTimer.Stop(); dupTimer.Start(); };
            bar.Controls.AddRange(new Control[] { _dupSearch, _dupDelete, selAll, _dupFamilyBtn, _dupOlderBtn, tickExact, keepAll, dupCmp });
            bar.WrapContents = true;   // v12b: the filter labels may wrap to a second line; the head grows and the 12 px gap stays
            _dupFilters = new DupFilters();
            _dupFilterBar = new FilterBar(bar, () => RebuildDups(), () => _dupFilters.Clear(), flagLabel: "Selected only", getFlag: () => _dupFilters.SelectedOnly, setFlag: v => _dupFilters.SelectedOnly = v);
            _dupFilterBar.Add(_dupFilters.Type); _dupFilterBar.Add(_dupFilters.Matched); _dupFilterBar.Add(_dupFilters.Folder);
            bar.Controls.Add(_dupFilterBar.Button);
            bar.Controls.SetChildIndex(_dupFilterBar.Button, bar.Controls.IndexOf(_dupSearch) + 1);
            head.Controls.Add(Theme.Label("Nothing is deleted without a snapshot in .history. The highlighted rows (Ctrl-click, Shift-click, Ctrl+A) can be selected, cleared or deleted from the right-click menu; Space toggles them.", Theme.Dim));
            head.Controls.Add(bar);
            HeadLayout.Head(head);   // v10: sized to its content + the shared button gap, so the table never starts at the buttons

            _dupGrid = new DataGridView();
            Theme.StyleGrid(_dupGrid);
            _dupGrid.Dock = DockStyle.Fill;
            _dupGrid.AccessibleName = "Duplicates grid";
            _dupGrid.MultiSelect = true;   // v11: Ctrl-click, Shift-range and Ctrl+A highlight several rows, like the Library table
            _dupGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _dupGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "Delete", Width = 54, ThreeState = true, TrueValue = CheckState.Checked, FalseValue = CheckState.Unchecked, IndeterminateValue = CheckState.Indeterminate });
            AddCol(_dupGrid, "name", "Blueprint", 300);
            AddCol(_dupGrid, "folder", "Folder", 140);
            AddCol(_dupGrid, "blocks", "Blocks", 70, DataGridViewContentAlignment.MiddleRight);
            AddCol(_dupGrid, "delta", "vs baseline", 90, DataGridViewContentAlignment.MiddleRight);
            AddCol(_dupGrid, "changed", "Changed", 120);
            AddCol(_dupGrid, "dup", "Duplicate", 130);
            AddCol(_dupGrid, "why", "Why", 260, fill: true);
            _dupGrid.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var row = _dupGrid.Rows[e.RowIndex];
                var col = _dupGrid.Columns[e.ColumnIndex].Name;
                if (row.Tag is DupFamily)
                {
                    e.CellStyle.BackColor = Theme.Panel;
                    e.CellStyle.Font = col == "name" ? new Font("Segoe UI Semibold", 9.5f) : Theme.Ui;
                    e.CellStyle.ForeColor = col == "dup" ? Theme.Warn : col == "name" ? Theme.Txt : Theme.Dim;
                    return;
                }
                var r = row.Tag as DupRow;
                if (r == null) return;
                if (col == "name") e.CellStyle.ForeColor = r.Kind == DupKind.Exact ? Theme.Bad : r.Kind == DupKind.Near ? Theme.Warn : r.Kind == DupKind.Baseline ? Theme.Ok : r.Kind == DupKind.Older ? Theme.Dim : r.Kind == DupKind.Part ? Theme.Part : r.Kind == DupKind.Docked ? Theme.Docked : Theme.Txt;
                else if (col == "dup") e.CellStyle.ForeColor = r.Kind == DupKind.Exact ? Theme.Bad : r.Kind == DupKind.Near ? Theme.Warn : r.Kind == DupKind.Baseline ? Theme.Ok : r.Kind == DupKind.Part ? Theme.Part : r.Kind == DupKind.Docked ? Theme.Docked : Theme.Dim;
                else e.CellStyle.ForeColor = Theme.Dim;
            };
            // the baseline, the family's newest version and a canonical one have nothing to select: no box (duplicates and older versions have one)
            _dupGrid.CellPainting += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _dupGrid.Columns[e.ColumnIndex].Name != "tick") return;
                var r = _dupGrid.Rows[e.RowIndex].Tag as DupRow;
                if (r == null || r.CanSelect) return;
                e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border | DataGridViewPaintParts.SelectionBackground);
                e.Handled = true;
            };
            _dupGrid.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Button != MouseButtons.Left) return;
                var tag = _dupGrid.Rows[e.RowIndex].Tag;
                var f = tag as DupFamily;
                var col = _dupGrid.Columns[e.ColumnIndex].Name;
                if (col == "tick")
                {
                    if (f != null) DupFamilies.Toggle(f, _dupTicked);   // family box: every duplicate of the family, or clear
                    else
                    {
                        var r = tag as DupRow;
                        if (r == null || !r.CanSelect) return;      // the baseline, the newest version and a canonical one are never selected
                        if (!_dupTicked.Remove(r.E.Path)) _dupTicked.Add(r.E.Path);
                    }
                    _dupGrid.EndEdit();
                    RefreshDupTicks();
                    return;
                }
                // collapse / expand only from the arrow at the left of a family title
                if (f != null && col == "name" && e.X < ArrowHitWidth)
                {
                    if (!_dupCollapsed.Remove(f.Name)) _dupCollapsed.Add(f.Name);
                    RebuildDups();
                }
            };
            _dupGrid.CellDoubleClick += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var r = _dupGrid.Rows[e.RowIndex].Tag as DupRow;
                if (r == null) return;
                ShowTab("lib"); ShowDetail(r.E);
            };
            _dupGrid.CurrentCellChanged += (o, e) => UpdateDupButton();
            _dupGrid.SelectionChanged += (o, e) => UpdateDupSelectionInfo();
            _dupGrid.ContextMenuStrip = BuildDupMenu();
            // right-click: a row outside the highlight becomes the highlight; a row inside it keeps it (the menu acts on all of it)
            _dupGrid.CellMouseDown += (o, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0 && !_dupGrid.Rows[e.RowIndex].Selected) _dupGrid.CurrentCell = _dupGrid.Rows[e.RowIndex].Cells[e.ColumnIndex]; };
            _dupGrid.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space) return;
                var paths = DupHighlighted(true);
                if (paths.Count == 0) return;
                var allOn = paths.All(_dupTicked.Contains);
                foreach (var p in paths) { if (allOn) _dupTicked.Remove(p); else _dupTicked.Add(p); }
                RefreshDupTicks(); e.Handled = true;
            };
            GridSort.Enable(_dupGrid, r => r.Tag is DupFamily);
            _dupPanel.Controls.Add(_dupGrid);
            _dupPanel.Controls.Add(head);
        }

        /// <summary>The highlighted rows' blueprints that have a check box (duplicates and older versions); a highlighted family row stands for its duplicates.</summary>
        List<string> DupHighlighted(bool selectableOnly)
        {
            var res = new List<string>();
            if (_dupGrid == null) return res;
            foreach (var row in _dupGrid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index))
            {
                var f = row.Tag as DupFamily;
                if (f != null) { foreach (var x in f.Duplicates) if (!res.Contains(x.E.Path)) res.Add(x.E.Path); continue; }
                var r = row.Tag as DupRow;
                if (r != null && (!selectableOnly || r.CanSelect) && !res.Contains(r.E.Path)) res.Add(r.E.Path);
            }
            return res;
        }

        /// <summary>What "Snapshot and delete" may delete out of a set of paths: only duplicates and older versions, never a baseline.</summary>
        List<BpEntry> DupDeletable(ICollection<string> paths)
        {
            var ok = new HashSet<string>(DupFamilies.AllSelectable(_dupFams), StringComparer.OrdinalIgnoreCase);
            return Entries.Where(x => paths.Contains(x.Path) && ok.Contains(x.Path)).ToList();
        }

        ContextMenuStrip BuildDupMenu()
        {
            var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), BackColor = Theme.Panel, ForeColor = Theme.Txt };
            var sel = new ToolStripMenuItem("Select the highlighted"); var clr = new ToolStripMenuItem("Clear the highlighted");
            var del = new ToolStripMenuItem("Snapshot and delete the highlighted…"); var cmp = new ToolStripMenuItem("Compare with baseline…"); var open = new ToolStripMenuItem("Open details");
            sel.Click += (o, e) => { foreach (var p in DupHighlighted(true)) _dupTicked.Add(p); RefreshDupTicks(); };
            clr.Click += (o, e) => { foreach (var p in DupHighlighted(true)) _dupTicked.Remove(p); RefreshDupTicks(); };
            del.Click += (o, e) => { var l = DupDeletable(DupHighlighted(true)); DeleteBlueprints(l); foreach (var x in l) _dupTicked.Remove(x.Path); };
            cmp.Click += (o, e) =>
            {
                var r = _dupGrid.CurrentRow == null ? null : _dupGrid.CurrentRow.Tag as DupRow;
                if (r == null) return;
                var fam = DupFamilies.FamilyOf(_dupFams, r.E.Path);
                if (r.Kind == DupKind.Baseline) { var other = fam == null ? null : fam.Duplicates.FirstOrDefault(x => x.Group == r.Group); if (other == null) return; r = other; }
                var bl = r.BaselineMember;
                if (bl != null && r.CanSelect) OpenCompare(bl.E, r.E);
            };
            open.Click += (o, e) => { var r = _dupGrid.CurrentRow == null ? null : _dupGrid.CurrentRow.Tag as DupRow; if (r != null) { ShowTab("lib"); ShowDetail(r.E); } };
            m.Items.AddRange(new ToolStripItem[] { sel, clr, del, new ToolStripSeparator(), cmp, open });
            m.Opening += (o, e) =>
            {
                var n = DupHighlighted(true).Count; var rows = _dupGrid.SelectedRows.Count;
                if (rows == 0) { e.Cancel = true; return; }
                sel.Text = "Select the highlighted (" + n + ")"; clr.Text = "Clear the highlighted (" + n + ")"; del.Text = "Snapshot and delete the highlighted (" + n + ")…";
                sel.Enabled = clr.Enabled = del.Enabled = n > 0;
                var one = rows == 1 && _dupGrid.CurrentRow != null && _dupGrid.CurrentRow.Tag is DupRow;
                cmp.Visible = open.Visible = one;
            };
            return m;
        }

        void UpdateDupSelectionInfo()
        {
            if (_dupTitle == null || _dupGrid == null) return;
            var n = _dupGrid.SelectedRows.Count;
            var t = _dupTitleBase + (n > 1 ? "  ·  " + n + " highlighted" : "");
            if (_dupTitle.Text != t) _dupTitle.Text = t;
        }

        static CheckState ToCheck(TickState t) { return t == TickState.All ? CheckState.Checked : t == TickState.Some ? CheckState.Indeterminate : CheckState.Unchecked; }

        /// <summary>The family of the highlighted row (a family row or one of its blueprints).</summary>
        DupFamily DupCurrentFamily()
        {
            var row = _dupGrid == null ? null : _dupGrid.CurrentRow;
            if (row == null) return null;
            var f = row.Tag as DupFamily;
            if (f != null) return f;
            var r = row.Tag as DupRow;
            return r == null ? null : DupFamilies.FamilyOf(_dupFams, r.E.Path);
        }

        /// <summary>Re-reads every check box from _dupTicked: blueprints on/off, family boxes on / mixed / off.</summary>
        void RefreshDupTicks()
        {
            foreach (DataGridViewRow r in _dupGrid.Rows)
            {
                var f = r.Tag as DupFamily; var m = r.Tag as DupRow;
                if (f != null) r.Cells["tick"].Value = ToCheck(DupFamilies.HeaderState(f, _dupTicked));
                else if (m != null) r.Cells["tick"].Value = _dupTicked.Contains(m.E.Path) ? CheckState.Checked : CheckState.Unchecked;
            }
            _dupGrid.Invalidate();
            UpdateDupButton();
        }

        void UpdateDupButton()
        {
            if (_dupDelete == null) return;
            _dupDelete.Text = "Snapshot and delete selected (" + _dupTicked.Count + ")"; _dupDelete.Enabled = _dupTicked.Count > 0;
            if (_dupFamilyBtn != null) _dupFamilyBtn.Enabled = DupCurrentFamily() != null;
            if (_dupOlderBtn != null) _dupOlderBtn.Enabled = _dupFams.Any(f => f.OlderCount > 0);
        }

        void RebuildDups()
        {
            if (_dupGrid == null) return;
            _dupTicked.RemoveWhere(p => !Entries.Any(e => string.Equals(e.Path, p, StringComparison.OrdinalIgnoreCase)));
            _dupFams = DupFamilies.Build(Entries, Dups, FamPlace, Parts);
            var valid = new HashSet<string>(DupFamilies.AllSelectable(_dupFams), StringComparer.OrdinalIgnoreCase);
            _dupTicked.RemoveWhere(p => !valid.Contains(p));   // only duplicates and older versions can be selected (a baseline, the newest version and a canonical one never)
            var exact = _dupFams.Sum(f => f.ExactCount); var near = _dupFams.Sum(f => f.NearCount);
            var older = _dupFams.Sum(f => f.OlderCount);
            var parts = _dupFams.Sum(f => f.PartCount);
            var docked = _dupFams.Sum(f => f.DockedCount);   // v12b
            _dupTitleBase = "Duplicates  ·  " + Plural.N(_dupFams.Count, "family", "families") + ", " + Plural.N(exact, "exact copy", "exact copies") + ", " + Plural.N(near, "near copy", "near copies") + (older > 0 ? ", " + Plural.N(older, "older version") : "") + (parts > 0 ? ", " + Plural.N(parts, "part") : "") + (docked > 0 ? ", " + Plural.N(docked, "docked") : "");
            _dupTitle.Text = _dupTitleBase;
            var firstRow = _dupGrid.FirstDisplayedScrollingRowIndex;
            _dupGrid.SuspendLayout();
            _dupGrid.Rows.Clear();
            var rows = new List<DataGridViewRow>();
            var dq = _dupQuery ?? "";
            var dupShown = 0;
            foreach (var f in _dupFams)
            {
                // v12: search (name, family, folder, status / why). A family is listed when its name matches (all its rows) or when a row matches (only those rows).
                var famHit = dq.Length == 0 || TabSearch.Matches(dq, f.Name);
                var visRows = famHit ? f.Rows : f.Rows.Where(r => DupRowMatches(dq, f, r)).ToList();
                if (_dupFilters.Active)
                {
                    // v12b: filters combine with the search. A row passes when it passes the filters; the full-blueprint companion of a shown part / docked row stays next to it.
                    var hits = visRows.Where(r => !r.Companion && _dupFilters.Passes(r, _dupTicked.Contains(r.E.Path))).ToList();
                    visRows = visRows.Where(r => hits.Contains(r) || (r.Companion && hits.Any(h => (h.IsPart || h.IsDocked) && h.PartOf != null && h.PartOf.Whole != null
                        && string.Equals(h.PartOf.Whole.Path, r.E.Path, StringComparison.OrdinalIgnoreCase)))).ToList();
                }
                if (visRows.Count == 0) continue;
                dupShown++;
                var collapsed = dq.Length == 0 && _dupCollapsed.Contains(f.Name);
                var badges = new List<string>();
                if (f.ExactCount > 0) badges.Add(f.ExactCount + " exact");
                if (f.NearCount > 0) badges.Add(f.NearCount + " near");
                if (f.OlderCount > 0) badges.Add(f.OlderCount + " older");
                if (f.PartCount > 0) badges.Add(f.PartCount + " part" + (f.PartCount == 1 ? "" : "s"));
                if (f.DockedCount > 0) badges.Add(f.DockedCount + " docked");
                var hr = new DataGridViewRow();
                hr.CreateCells(_dupGrid, ToCheck(DupFamilies.HeaderState(f, _dupTicked)),
                    (collapsed ? "▸ " : "▾ ") + f.Name + "   " + f.Rows.Count + (f.Rows.Count == 1 ? " version" : " versions") + (collapsed ? "  · collapsed" : ""),
                    "", f.Rows.Sum(x => x.E.Blocks).ToString("N0"), "", "", string.Join(" · ", badges), "box: select the duplicates of this family");
                hr.Tag = f;
                rows.Add(hr);
                if (collapsed) continue;
                foreach (var r in visRows)
                {
                    var e = r.E;
                    var row = new DataGridViewRow();
                    row.CreateCells(_dupGrid, _dupTicked.Contains(e.Path) ? CheckState.Checked : CheckState.Unchecked,
                        "     " + (e.Canonical ? "★ " : "") + (r.Kind == DupKind.Baseline ? "◆ " : "") + e.Name + (e.Error != null ? "  (unreadable)" : ""),
                        LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath),
                        e.Blocks.ToString("N0"),
                        r.Kind == DupKind.Baseline ? "baseline" : r.IsDuplicate && r.Member != null ? r.Member.DeltaPct.ToString("+0.0;-0.0;0") + " %" : "",
                        e.Changed.ToString("yyyy-MM-dd HH:mm"),
                        r.Kind == DupKind.Baseline ? "Baseline" : r.Kind == DupKind.Exact ? "Exact duplicate" : r.Kind == DupKind.Near ? "Near duplicate" : r.Kind == DupKind.Older ? "Older version" : r.Kind == DupKind.Part || r.Kind == DupKind.Docked ? SubgridParts.StatusText(r.PartOf) : r.Companion ? "Full blueprint (kept)" : "",
                        r.Why ?? "");
                    if (r.Placement != null && r.Placement.ByGrid) row.Cells[1].ToolTipText = r.Placement.Note;
                    row.Tag = r;
                    rows.Add(row);
                }
            }
            if (_dupFams.Count == 0 || dupShown == 0)
            {
                var none = new DataGridViewRow();
                none.CreateCells(_dupGrid, CheckState.Unchecked, _dupFams.Count == 0 ? "No duplicates found." : "Nothing matches \"" + dq + "\".", "", "", "", "", "", "");
                rows.Add(none);
            }
            _dupGrid.Rows.AddRange(rows.ToArray());
            GridSort.Apply(_dupGrid);
            _dupGrid.ResumeLayout();
            if (firstRow >= 0 && firstRow < _dupGrid.Rows.Count) try { _dupGrid.FirstDisplayedScrollingRowIndex = firstRow; } catch { }
            UpdateDupButton();
        }

        /// <summary>v12: does a Duplicates row match the search text (name, family, folder, status and why)?</summary>
        static bool DupRowMatches(string q, DupFamily f, DupRow r)
        {
            var e = r.E;
            var status = r.Kind == DupKind.Baseline ? "Baseline" : r.Kind == DupKind.Exact ? "Exact duplicate" : r.Kind == DupKind.Near ? "Near duplicate" : r.Kind == DupKind.Older ? "Older version" : r.Kind == DupKind.Part || r.Kind == DupKind.Docked ? SubgridParts.StatusText(r.PartOf) : r.Companion ? "Full blueprint (kept)" : "";
            var folder = LibraryScan.FolderOf(e.RelPath);
            return TabSearch.Matches(q, e.Name, e.RelPath, f.Name, r.Family, folder.Length == 0 ? "local" : folder, status, r.Why);
        }

        // ---------- history ----------

        DataGridView _histGrid;
        ComboBox _histFamily;
        SearchBox _histSearch, _dupSearch;
        string _histQuery = "", _dupQuery = "";
        DupFilters _dupFilters = new DupFilters();
        FilterBar _dupFilterBar;
        HistoryFilters _histFilters = new HistoryFilters();
        FilterBar _histFilterBar;
        List<SnapshotInfo> _histAll = new List<SnapshotInfo>();
        Label _histInfo;
        bool _histLoading;

        void BuildHistory()
        {
            _histPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 10, 14, 8) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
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
            _histSearch = new SearchBox("Search blueprint, family, folder, action", "Search snapshots") { Width = 260, Margin = new Padding(0, 3, 12, 0) };
            var histTimer = new Timer { Interval = 200 };
            histTimer.Tick += (o, e) => { histTimer.Stop(); _histQuery = _histSearch.Text.Trim(); FillHistory(); };
            _histSearch.TextChanged += (o, e) => { histTimer.Stop(); histTimer.Start(); };
            bar.Controls.AddRange(new Control[] { _histSearch, _histFamily, restore, restoreTo, cmp, open, refresh });
            bar.WrapContents = true;
            _histFilters = new HistoryFilters();
            _histFilterBar = new FilterBar(bar, () => FillHistoryRows(), () => _histFilters.Clear(),
                () => _histFilters.From, () => _histFilters.To, (f, t) => { _histFilters.From = f; _histFilters.To = t; },
                "Blueprint no longer exists", () => _histFilters.GoneOnly, v => _histFilters.GoneOnly = v);
            _histFilterBar.Add(_histFilters.Action);
            bar.Controls.Add(_histFilterBar.Button);
            bar.Controls.SetChildIndex(_histFilterBar.Button, bar.Controls.IndexOf(_histSearch) + 1);
            head.Controls.Add(bar);
            HeadLayout.Head(head);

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
                _histAll = all;
                FillHistoryRows();
            });
        }

        /// <summary>v12: the History rows for the family chosen and the search text (blueprint, family, folder, action/trigger).</summary>
        void FillHistory() { if (_histGrid != null) FillHistoryRows(); }

        /// <summary>v12b: does the blueprint of a snapshot still exist in the library?</summary>
        bool SnapshotBlueprintExists(SnapshotInfo s)
        {
            if (s == null) return false;
            if (!string.IsNullOrEmpty(s.RelPath))
            {
                try { if (Directory.Exists(LibraryScan.FullPath(P.BlueprintsDir, s.RelPath))) return true; } catch { }
            }
            return Entries.Any(e => string.Equals(e.Name, s.Blueprint, StringComparison.OrdinalIgnoreCase));
        }

        void FillHistoryRows()
        {
            var all = _histAll ?? new List<SnapshotInfo>();
            var shown = _histFamily.SelectedIndex > 0 ? all.Where(s => string.Equals(s.Family, (string)_histFamily.SelectedItem, StringComparison.OrdinalIgnoreCase)).ToList() : all;
            var q = _histQuery ?? "";
            if (q.Length > 0) shown = shown.Where(s => TabSearch.Matches(q, s.Blueprint, s.Family, s.RelPath, s.Trigger)).ToList();
            if (_histFilters.Active) shown = shown.Where(s => _histFilters.Passes(s, SnapshotBlueprintExists(s))).ToList();   // v12b: filters combine with the search
            _histGrid.Rows.Clear();
            foreach (var s in shown)
            {
                var i = _histGrid.Rows.Add(s.CreatedLocal.ToString("yyyy-MM-dd HH:mm:ss"), s.Family, s.RelPath ?? s.Blueprint, s.Trigger, s.Format,
                    FmtSize(s.PackedBytes) + " / " + FmtSize(s.OriginalBytes), s.OwnedCustomData == null || s.OwnedCustomData.Count == 0 ? "" : Plural.N(s.OwnedCustomData.Count, "section"));
                _histGrid.Rows[i].Tag = s;
            }
            GridSort.Apply(_histGrid);
            SetStatus(Plural.N(shown.Count, "snapshot") + (q.Length > 0 ? " (search: " + shown.Count + " of " + all.Count + ")" : ""));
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
                if (!ChoiceDialog.YesCancel(this, "Restore " + s.ArchiveName + " as a new blueprint?\n\n" + target, AppTitle, false, "Restore as a copy")) return;
            }
            else if (!ChoiceDialog.YesCancel(this, "Restore " + (s.RelPath ?? s.Blueprint) + " from " + s.CreatedLocal.ToString("yyyy-MM-dd HH:mm:ss") + " (" + s.Trigger + ")?\n\nThe current folder is snapshotted first, then its contents are replaced.",
                AppTitle, true, "Restore")) return;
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
