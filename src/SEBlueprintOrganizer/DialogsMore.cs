using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    // ---------------- family view in the blueprint picker ----------------

    partial class BlueprintChooser
    {
        List<Row> FamilyRows(List<Row> filtered)
        {
            var byPath = filtered.ToDictionary(r => r.E.Path, r => r, StringComparer.OrdinalIgnoreCase);
            var all = _index.Entries;
            // column sort: families in the order of their first member in the sorted list, members in the sorted order
            var pos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < filtered.Count; k++) pos[filtered[k].E.Path] = k;
            Func<BpEntry, int> rank = m => { int k; return pos.TryGetValue(m.Path, out k) ? k : int.MaxValue; };
            var fams = Families.Build(filtered.Select(r => r.E)).Select(f => { f.Members = f.Members.OrderBy(rank).ToList(); return f; })
                .OrderBy(f => f.Members.Count == 0 ? int.MaxValue : f.Members.Min(rank)).ToList();
            var outRows = new List<Row>();
            foreach (var f in fams)
            {
                // the family as a whole (also members hidden by the filters), for counts and "kept"
                var full = Families.Find(all, f.Name) ?? f;
                if (_multiOnly.Checked && full.Members.Count < 2) continue;
                var members = f.Members;
                if (_onlyKept.Checked)
                {
                    var newest = full.Newest;
                    members = members.Where(m => m == newest || m.Canonical || Families.ProtectReason(m, all) != null).ToList();
                }
                var withSc = full.Members.Where(m => m.HasSidecar).Select(m => m.Name).ToList();
                var head = f.Name + "  —  " + full.Members.Count + " version" + (full.Members.Count == 1 ? "" : "s") + " · " + BlueprintIndex.FormatBytes(full.Bytes) + " on disk · "
                           + (withSc.Count == 0 ? "grouped by name (no sidecar)" : withSc.Count == full.Members.Count ? "from sidecar family" : "sidecar on " + string.Join(", ", withSc.Take(2)) + (withSc.Count > 2 ? "…" : "") + " · others by name");
                outRows.Add(new Row { Fam = full, HeaderText = head, Scripts = "" });
                foreach (var m in members) { Row r; if (byPath.TryGetValue(m.Path, out r)) outRows.Add(r); }
            }
            return outRows;
        }

        FamilyInfo CurrentFamily()
        {
            var r = Current();
            if (r == null) { MessageBox.Show(this, "Select a family (or one of its blueprints) first.", "Families", MessageBoxButtons.OK, MessageBoxIcon.Information); return null; }
            if (r.Fam != null) return r.Fam;
            return Families.Find(_index.Entries, r.E.Family);
        }

        void FamKeepNewest()
        {
            var f = CurrentFamily();
            if (f == null || _pusher == null) return;
            ConfirmAndDelete(Families.KeepNewest(f, _index.Entries, _pusher.DeletedDays));
        }

        void FamCanonical()
        {
            var r = Current();
            if (r == null || r.IsHeader || _pusher == null) { MessageBox.Show(this, "Select the blueprint to keep.", "Keep selected", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try
            {
                var changes = _pusher.SetCanonical(_index, r.E.Path);
                _index.UpdateSidecars();
                Log.Info(string.Join("; ", changes.DefaultIfEmpty(r.E.Name + " was already canonical")));
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Keep selected", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var e2 = _index.Find(r.E.Path);
            var f = e2 == null ? null : Families.Find(_index.Entries, e2.Family);
            Fill();
            if (f == null || f.Members.Count < 2) return;
            if (MessageBox.Show(this, r.E.Name + " is now ★ canonical in family " + f.Name + ".\n\nAlso delete the other " + (f.Members.Count - 1) + " version(s)? You will see the list and sizes first.", "Keep selected", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            ConfirmAndDelete(Families.KeepSelected(f, _index.Entries, new[] { r.E.Name }, _pusher.DeletedDays));
        }

        void FamDeleteOlder()
        {
            var f = CurrentFamily();
            if (f == null || _pusher == null) return;
            var r = Current();
            var def = r != null && !r.IsHeader ? r.E.Changed : DateTime.Today.AddDays(-30);
            using (var d = new Form())
            {
                Theme.Dialog(d);
                d.Text = "Delete older versions of " + f.Name; d.ClientSize = new Size(440, 140);
                d.Controls.Add(new Label { Text = "Delete versions last changed before:", Left = 14, Top = 16, Width = 300 });
                var dt = new DateTimePicker { Left = 14, Top = 40, Width = 220, Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm", Value = def };
                d.Controls.Add(dt);
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
                var ok = Theme.Button("Show plan", true); ok.DialogResult = DialogResult.OK;
                var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
                bar.Controls.Add(cancel); bar.Controls.Add(ok); d.Controls.Add(bar);
                d.AcceptButton = ok; d.CancelButton = cancel;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                ConfirmAndDelete(Families.OlderThan(f, _index.Entries, dt.Value, _pusher.DeletedDays));
            }
        }

        void FamEditSidecar()
        {
            var r = Current();
            if (r == null || r.IsHeader || _pusher == null) { MessageBox.Show(this, "Select a blueprint.", "Edit sidecar", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var f = new SidecarForm(_pusher, _index, r.E.Path, _projects, null))
                if (f.ShowDialog(this) == DialogResult.OK) { _index.UpdateSidecars(); Fill(); }
        }

        void FamRestoreSidecar()
        {
            var r = Current();
            if (r == null || r.IsHeader || _pusher == null) return;
            if (!r.E.SidecarMissing) { MessageBox.Show(this, r.E.Name + " has no missing sidecar.", "Restore sidecar", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try
            {
                string from;
                var path = _pusher.RestoreSidecar(_index, r.E.Path, out from);
                _index.UpdateSidecars(); Fill();
                MessageBox.Show(this, "Restored " + path + "\nfrom " + from, "Restore sidecar", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Restore sidecar", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        async void ConfirmAndDelete(DeletePlan plan)
        {
            var kept = string.Join("\n", plan.Keep.Select(k => "  keep  " + k.Name + (k.Canonical ? " ★" : "")));
            var prot = string.Join("\n", plan.Protected.Select(pk => "  " + pk.Key.Name + " is kept: " + pk.Value));
            if (plan.Delete.Count == 0)
            {
                MessageBox.Show(this, "Nothing to delete in family " + plan.Family + ".\n\n" + kept + (prot.Length > 0 ? "\n\n" + prot : ""), "Families", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var folder = _pusher.History.Root;
            var msg = "Delete " + plan.Delete.Count + " blueprint(s) of family " + plan.Family + "?\n\n"
                      + string.Join("\n", plan.Delete.Select(d => "  delete  " + d.Name + "   " + d.Changed.ToString("yyyy-MM-dd HH:mm") + "   " + BlueprintIndex.FormatBytes(d.FolderBytes)))
                      + "\n\n" + kept + (prot.Length > 0 ? "\n" + prot : "")
                      + "\n\nFrees " + BlueprintIndex.FormatBytes(plan.Bytes) + " on disk. Each folder is snapshotted first to\n" + folder + "\n(about " + BlueprintIndex.FormatBytes(plan.EstimatedZipBytes) + "); the snapshots follow the family's retention (newest " + _pusher.History.KeepPerFamily + ").\nUndo with: bpo deleted restore <name>";
            if (MessageBox.Show(this, msg, "Delete older versions?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Enabled = false; Cursor = Cursors.WaitCursor;
            try
            {
                var list = plan.Delete.ToList();
                var done = await Task.Run(() => _pusher.DeleteBlueprints(list));
                MessageBox.Show(this, "Deleted " + done.Count + " blueprint(s). Snapshots: " + string.Join(", ", done.Select(d => d.SnapshotId)) + " in " + folder + ".", "Families", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message + "\n\nNothing was deleted without a checked snapshot.", "Delete failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { Enabled = true; Cursor = Cursors.Default; var _r = _index.RefreshAsync(); }
        }
    }

    // ---------------- group add / edit ----------------

    class GroupForm : Form
    {
        readonly AppSettings S;
        readonly GroupDef _edit;
        readonly TextBox _code, _name, _notes, _recipe;
        readonly CheckedListBox _members;
        readonly Label _err;
        public GroupDef Result;

        public GroupForm(AppSettings s, GroupDef edit)
        {
            S = s; _edit = edit;
            Theme.Dialog(this);
            Text = edit == null ? "Add group" : "Edit group " + edit.CodeU; ClientSize = new Size(540, 430);
            Func<string, int, Label> lab = (t, y) => { var l = new Label { Text = t, Left = 14, Top = y + 3, Width = 96, ForeColor = Theme.Dim }; Controls.Add(l); return l; };
            Func<int, int, TextBox> box = (y, h) => { var t = new TextBox { Left = 116, Top = y, Width = 406, Height = h, Multiline = h > 24, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle }; Controls.Add(t); return t; };
            Controls.Add(new Label { Text = "Scripts tested together. A group push writes every member into the PBs carrying its own tag; blueprints are named " + s.TestPrefix + "<group>-<setup>. Saved in settings.json.", Left = 14, Top = 10, Width = 510, Height = 34, ForeColor = Theme.Dim });
            lab("Code", 52); _code = box(50, 22); _code.Width = 120; _code.CharacterCasing = CharacterCasing.Upper; _code.MaxLength = 6;
            lab("Name", 84); _name = box(82, 22);
            lab("Members", 116);
            _members = new CheckedListBox { Left = 116, Top = 114, Width = 406, Height = 130, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, CheckOnClick = true };
            foreach (var p in s.Projects) _members.Items.Add(p.Code + "  ·  " + p.Name, edit != null && edit.Members.Contains(p.Code, StringComparer.OrdinalIgnoreCase));
            if (edit != null) foreach (var m in edit.Members.Where(m => s.Find(m) == null)) _members.Items.Add(m + "  ·  (not open)", true);
            Controls.Add(_members);
            lab("Notes", 254); _notes = box(252, 60);
            lab("Recipe file", 324); _recipe = box(322, 22); _recipe.Width = 320;
            var browse = Theme.Button("Browse…"); browse.Left = 444; browse.Top = 320; Controls.Add(browse);
            browse.Click += (o, e) => { using (var od = new OpenFileDialog { Filter = "recipe.json|*.json", Title = "Group recipe (optional)" }) if (od.ShowDialog(this) == DialogResult.OK) _recipe.Text = od.FileName; };
            Controls.Add(new Label { Text = "Optional. Empty = use the members' recipe.json setups with the same name.", Left = 116, Top = 348, Width = 406, ForeColor = Theme.Dim });
            _err = new Label { Left = 14, Top = 372, Width = 510, Height = 18, ForeColor = Theme.Bad };
            Controls.Add(_err);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button(edit == null ? "Add group" : "Save", true);
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(ok); Controls.Add(bar);
            AcceptButton = ok; CancelButton = cancel;
            if (edit != null) { _code.Text = edit.CodeU; _code.ReadOnly = true; _name.Text = edit.Name; _notes.Text = edit.Notes; _recipe.Text = edit.Recipe; }
            ok.Click += (o, e) => Save();
        }

        void Save()
        {
            var members = _members.CheckedItems.Cast<string>().Select(x => x.Split(' ')[0].Trim()).ToList();
            var g = new GroupDef
            {
                Code = _code.Text.Trim(), Name = _name.Text.Trim(), Members = members,
                Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim(),
                Recipe = string.IsNullOrWhiteSpace(_recipe.Text) ? null : _recipe.Text.Trim(),
            };
            var err = S.AddGroup(g, _edit != null);
            if (err != null) { _err.Text = err; return; }
            Result = S.FindGroup(g.CodeU);
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // ---------------- sidecar editor ----------------

    class SidecarForm : Form
    {
        readonly Pusher P;
        readonly BlueprintIndex _index;
        readonly string _dir;
        readonly Sidecar _sc;
        readonly bool _wasCanonical, _existed;
        readonly TextBox _family, _version, _notes, _newTag;
        readonly CheckedListBox _scripts;
        readonly CheckBox _canonical;
        readonly FlowLayoutPanel _chips;
        readonly DataGridView _pushes;

        public SidecarForm(Pusher p, BlueprintIndex index, string dir, IList<Project> projects, string code)
        {
            P = p; _index = index; _dir = dir.TrimEnd('\\', '/');
            var name = Path.GetFileName(_dir);
            string err;
            _sc = Sidecar.TryLoad(_dir, out err);
            if (err != null) MessageBox.Show(err + "\n\nSaving replaces it (the old file is backed up first).", "Sidecar unreadable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _existed = _sc != null;
            if (_sc == null)
            {
                var e = index == null ? null : index.Find(_dir);
                _sc = Sidecar.New(name, e != null ? e.Family : null, null, null);
                string c2, s2;
                if (Recipes.SplitTestName(p.S.TestPrefix, name, out c2, out s2))
                {
                    var g = p.S.FindGroup(c2);
                    if (g != null) foreach (var m in g.Members) _sc.AddScript(m); else if (p.S.Find(c2) != null) _sc.AddScript(c2);
                }
            }
            _wasCanonical = _sc.Canonical;
            Theme.Dialog(this);
            Text = "Edit sidecar  ·  " + name + "\\" + Sidecar.FileName + (_existed ? "" : "  (new)"); ClientSize = new Size(760, 640);
            Func<string, int, Label> lab = (t, y) => { var l = new Label { Text = t, Left = 14, Top = y + 3, Width = 96, ForeColor = Theme.Dim }; Controls.Add(l); return l; };
            Func<int, int, int, TextBox> box = (y, w, h) => { var t = new TextBox { Left = 116, Top = y, Width = w, Height = h, Multiline = h > 24, ScrollBars = h > 24 ? ScrollBars.Vertical : ScrollBars.None, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle }; Controls.Add(t); return t; };
            lab("Family", 14); _family = box(12, 300, 22); _family.Text = _sc.Family;
            Controls.Add(new Label { Text = "Version", Left = 430, Top = 17, Width = 60, ForeColor = Theme.Dim });
            _version = new TextBox { Left = 494, Top = 12, Width = 250, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, Text = _sc.Version };
            Controls.Add(_version);
            lab("Scripts", 46);
            _scripts = new CheckedListBox { Left = 116, Top = 44, Width = 628, Height = 76, MultiColumn = true, ColumnWidth = 150, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, CheckOnClick = true };
            foreach (var pr in projects) _scripts.Items.Add(pr.Code, _sc.Scripts.Contains(pr.Code, StringComparer.OrdinalIgnoreCase));
            foreach (var c in _sc.Scripts.Where(c => !projects.Any(x => string.Equals(x.Code, c, StringComparison.OrdinalIgnoreCase)))) _scripts.Items.Add(c, true);
            Controls.Add(_scripts);
            lab("Canonical", 128);
            _canonical = new CheckBox { Left = 116, Top = 126, Width = 600, Text = "★ Keep this version as the one to retain in the family (clears the star on the others)", Checked = _sc.Canonical, ForeColor = Theme.Txt };
            Controls.Add(_canonical);
            lab("Tags", 158);
            _chips = new FlowLayoutPanel { Left = 116, Top = 154, Width = 628, Height = 34, WrapContents = true, AutoScroll = true };
            Controls.Add(_chips);
            _newTag = box(192, 200, 22);
            var add = Theme.Button("+ add tag"); add.Left = 324; add.Top = 190; Controls.Add(add);
            add.Click += (o, e) => { foreach (var t in _newTag.Text.Split(',')) _sc.AddTag(t); _newTag.Text = ""; DrawChips(); };
            _newTag.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; add.PerformClick(); } };
            DrawChips();
            lab("Notes", 226); _notes = box(224, 628, 70); _notes.Text = (_sc.Notes ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            lab("Created", 304); Controls.Add(new Label { Left = 116, Top = 307, Width = 250, Text = _sc.Created ?? "-", ForeColor = Theme.Txt });
            Controls.Add(new Label { Text = "Source", Left = 430, Top = 307, Width = 60, ForeColor = Theme.Dim });
            Controls.Add(new Label { Left = 494, Top = 307, Width = 250, Text = _sc.Source ?? "-", ForeColor = Theme.Txt });
            lab("lastPushed", 332);
            _pushes = new DataGridView { Left = 116, Top = 332, Width = 628, Height = 140 };
            Theme.StyleGrid(_pushes);
            GridSort.Enable(_pushes);
            _pushes.ReadOnly = false;
            foreach (var c in new[] { "Code", "SHA", "Branch", "Dirty", "Pushed at" }) { var col = new DataGridViewTextBoxColumn { Name = c, HeaderText = c, ReadOnly = true }; _pushes.Columns.Add(col); }
            var tested = new DataGridViewComboBoxColumn { Name = "Tested", HeaderText = "Tested", FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton };
            tested.Items.AddRange("null", "true", "false");
            tested.DefaultCellStyle.BackColor = Theme.Panel; tested.DefaultCellStyle.ForeColor = Theme.Txt;
            _pushes.Columns.Add(tested);
            foreach (var kv in _sc.LastPushed.OrderBy(k => k.Key))
            {
                var t = kv.Value.PushedAtLocal;
                _pushes.Rows.Add(kv.Key, kv.Value.Sha, kv.Value.Branch, kv.Value.Dirty ? "dirty" : "clean", t.HasValue ? t.Value.ToString("yyyy-MM-dd HH:mm") : kv.Value.PushedAt, kv.Value.TestedText);
            }
            _pushes.EditMode = DataGridViewEditMode.EditOnEnter;
            Controls.Add(_pushes);
            Controls.Add(new Label
            {
                Left = 14, Top = 480, Width = 730, Height = 96, ForeColor = Theme.Dim,
                Text = "SHA, branch and time are filled in on every push; set Tested to true / false after you ran the test in game (null = not run yet).\n\n" +
                       "Open check: the game ignores this file, but whether an in-game Ctrl+B re-save keeps setest-bp.json in the blueprint folder is not yet known. SE Blueprint Organizer notices if it disappears and offers to restore it.\n\n" +
                       "Save rewrites only the sidecar (the snapshots in Blueprints\\.history keep earlier versions of it). bp.sbc is not touched.",
            });
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button("Save sidecar", true);
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel;
            bar.Controls.Add(cancel); bar.Controls.Add(ok); Controls.Add(bar);
            CancelButton = cancel;
            ok.Click += (o, e) => Save();
        }

        void DrawChips()
        {
            _chips.Controls.Clear();
            foreach (var t in _sc.Tags.ToList())
            {
                var tag = t;
                var chip = new Button { Text = tag + "  ×", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Sel, ForeColor = Theme.Txt, Margin = new Padding(0, 2, 6, 2), Cursor = Cursors.Hand };
                chip.FlatAppearance.BorderColor = Theme.BtnLine;
                chip.Click += (o, e) => { _sc.RemoveTag(tag); DrawChips(); };
                _chips.Controls.Add(chip);
            }
            if (_sc.Tags.Count == 0) _chips.Controls.Add(new Label { Text = "no tags", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 8, 0, 0) });
        }

        void Save()
        {
            _pushes.EndEdit();
            if (string.IsNullOrWhiteSpace(_family.Text)) { MessageBox.Show(this, "Family cannot be empty.", "Sidecar", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            _sc.Family = _family.Text.Trim();
            _sc.Version = _version.Text.Trim();
            _sc.Notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Replace("\r\n", "\n").TrimEnd();
            _sc.Scripts = _scripts.CheckedItems.Cast<string>().Select(x => x.Trim().ToUpperInvariant()).ToList();
            foreach (DataGridViewRow r in _pushes.Rows)
            {
                LastPush lp;
                if (_sc.LastPushed.TryGetValue((string)r.Cells["Code"].Value, out lp))
                {
                    var v = (r.Cells["Tested"].Value as string) ?? "null";
                    lp.Tested = v == "true" ? true : v == "false" ? (bool?)false : null;
                }
            }
            if (!_canonical.Checked) _sc.Canonical = false;
            try
            {
                var bk = P.SaveSidecar(_dir, _sc);
                if (bk != null) Log.Info(Path.GetFileName(_dir) + ": old sidecar backed up to " + bk);
                if (_canonical.Checked && _index != null)
                {
                    foreach (var c in P.SetCanonical(_index, _dir)) Log.Info(c);
                }
                else if (_canonical.Checked) { _sc.Canonical = true; P.SaveSidecar(_dir, _sc); }
                Log.Info("Saved " + Sidecar.PathIn(_dir));
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Save sidecar", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }

    // ---------------- Check / Apply setup ----------------

    class SetupForm : Form
    {
        readonly Pusher P;
        readonly string _dir;
        readonly ComboBox _target, _setup;
        readonly Label _head, _desc, _summary;
        readonly ListView _items;
        readonly TextBox _writes;
        readonly CheckBox _replace;
        readonly Button _apply, _pick;
        readonly SetupOptions _opts = new SetupOptions();
        SetupReport _rep;
        bool _loading;

        public SetupForm(Pusher p, string dir, string code)
        {
            P = p; _dir = dir.TrimEnd('\\', '/');
            Theme.Dialog(this);
            FormBorderStyle = FormBorderStyle.Sizable; MinimumSize = new Size(760, 520);
            Text = "Check / apply setup  ·  " + Path.GetFileName(_dir); ClientSize = new Size(940, 700);
            var top = new Panel { Dock = DockStyle.Top, Height = 92, Padding = new Padding(12, 8, 12, 0) };
            _head = new Label { Left = 12, Top = 8, Width = 900, Height = 22, Font = Theme.UiBold, ForeColor = Theme.Txt };
            top.Controls.Add(_head);
            top.Controls.Add(new Label { Text = "For", Left = 12, Top = 38, Width = 30, ForeColor = Theme.Dim });
            _target = new ComboBox { Left = 46, Top = 34, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat };
            foreach (var pr in p.S.Projects) _target.Items.Add(pr.Code);
            foreach (var g in p.S.Groups) _target.Items.Add(g.CodeU);
            top.Controls.Add(_target);
            top.Controls.Add(new Label { Text = "Setup", Left = 280, Top = 38, Width = 44, ForeColor = Theme.Dim });
            _setup = new ComboBox { Left = 328, Top = 34, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat };
            top.Controls.Add(_setup);
            _replace = new CheckBox { Text = "Replace whole sections (default: add only missing keys)", Left = 566, Top = 36, Width = 360, ForeColor = Theme.Txt };
            top.Controls.Add(_replace);
            _desc = new Label { Left = 12, Top = 64, Width = 900, Height = 24, ForeColor = Theme.Dim };
            top.Controls.Add(_desc);

            _items = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Clickable, Font = Theme.Ui };
            _items.Columns.Add("", 28); _items.Columns.Add("Item", 330); _items.Columns.Add("Found / will do", 420); _items.Columns.Add("", 90); _items.Columns.Add("Script", 60);
            ListSort.Enable(_items);
            var writesHead = new Label { Dock = DockStyle.Bottom, Height = 22, Text = "Will write if you apply  (only each script's own Custom Data sections; other keys left alone; never creates blocks)", ForeColor = Theme.Dim, Padding = new Padding(12, 4, 0, 0) };
            _writes = new TextBox { Dock = DockStyle.Bottom, Height = 150, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.LogBg, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, Font = Theme.Mono };
            _summary = new Label { Dock = DockStyle.Bottom, Height = 44, ForeColor = Theme.Txt, Padding = new Padding(12, 6, 12, 0) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            _apply = Theme.Button("Apply", true);
            var close = Theme.Button("Close"); close.DialogResult = DialogResult.Cancel;
            var recheck = Theme.Button("Re-check");
            _pick = Theme.Button("Pick PB to tag…");
            bar.Controls.Add(close); bar.Controls.Add(_apply); bar.Controls.Add(recheck); bar.Controls.Add(_pick);
            CancelButton = close;
            Controls.Add(_items); Controls.Add(top); Controls.Add(writesHead); Controls.Add(_writes); Controls.Add(_summary); Controls.Add(bar);
            _items.BringToFront();

            string c2, s2;
            Recipes.SplitTestName(p.S.TestPrefix, Path.GetFileName(_dir), out c2, out s2);
            var want = code ?? c2;
            _loading = true;
            if (want != null) { var i = _target.Items.IndexOf(want.ToUpperInvariant()); if (i >= 0) _target.SelectedIndex = i; }
            if (_target.SelectedIndex < 0 && _target.Items.Count > 0) _target.SelectedIndex = 0;
            _opts.Setup = s2;
            _loading = false;
            _target.SelectedIndexChanged += (o, e) => { if (_loading) return; _opts.Setup = null; _opts.TagPicks.Clear(); Check(); };
            _setup.SelectedIndexChanged += (o, e) => { if (_loading) return; _opts.Setup = _setup.SelectedItem as string; Check(); };
            _replace.CheckedChanged += (o, e) => Check();
            recheck.Click += (o, e) => Check();
            _apply.Click += (o, e) => Apply();
            _pick.Click += (o, e) => PickTags();
            Shown += (o, e) => Check();
        }

        void Check()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                _opts.Code = _target.SelectedItem as string;
                _opts.ReplaceCustomData = _replace.Checked;
                _rep = SetupChecker.Check(P.S, _dir, _opts);
                Mem.Release();
                Show(_rep, null);
            }
            catch (Exception ex) { _summary.Text = ex.Message; _summary.ForeColor = Theme.Bad; }
            finally { Cursor = Cursors.Default; }
        }

        void Show(SetupReport r, ApplyResult applied)
        {
            _loading = true;
            var rr = r.Target != null ? Recipes.Resolve(P.S, r.Target, r.SetupName) : null;
            _setup.Items.Clear();
            if (rr != null) foreach (var n in rr.SetupNames) _setup.Items.Add(n);
            if (r.SetupName != null) { var i = _setup.Items.IndexOf(r.SetupName); if (i < 0) i = _setup.Items.Add(r.SetupName); _setup.SelectedIndex = i; }
            _loading = false;
            _head.Text = r.Blueprint + (r.Target != null ? "  ·  " + (r.IsGroup ? "group " : "") + r.Target + "  ·  setup " + (r.SetupName ?? "?") : "");
            _desc.Text = (string.IsNullOrEmpty(r.Description) ? "" : r.Description + "   ") + (r.Sources.Count > 0 ? "recipe: " + string.Join("; ", r.Sources) : "");
            _items.BeginUpdate();
            _items.Items.Clear();
            foreach (var pr in r.Problems) { var it = new ListViewItem(new[] { "!", "Recipe problem", pr, "", "" }) { ForeColor = Theme.Warn }; _items.Items.Add(it); }
            if (r.Error != null) _items.Items.Add(new ListViewItem(new[] { "✗", "Cannot check", r.Error, "", "" }) { ForeColor = Theme.Bad });
            foreach (var i in r.Items)
            {
                var mark = i.Ok && !i.Fixable ? "✓" : i.Fixable ? "→" : i.Required ? "✗" : "○";
                var it = new ListViewItem(new[] { mark, (i.Ok || i.Fixable ? "" : "Missing: ") + i.What, i.Found + (string.IsNullOrEmpty(i.Note) ? "" : "   (" + i.Note + ")"), i.Required ? "required" : "optional", i.Code ?? "" });
                it.ForeColor = i.Ok && !i.Fixable ? Theme.Ok : i.Fixable ? Theme.Acc : i.Required ? Theme.Bad : Theme.Dim;
                _items.Items.Add(it);
            }
            _items.EndUpdate();
            var w = new List<string>();
            if (applied != null)
            {
                w.Add(applied.Error == null ? "Applied:" : "Apply FAILED: " + applied.Error);
                foreach (var x in applied.Wrote) w.Add("  " + x);
                if (applied.SnapshotId != null) w.Add("  snapshot: " + applied.SnapshotId);
                w.Add("");
                w.Add("Still to write now:");
            }
            foreach (var t in r.Tags) w.Add("PB tag   #" + t.PbIndex + " '" + t.PbName + "'  +  " + t.Tag);
            foreach (var t in r.BlockTags) w.Add("Block tag  " + t.Tag + "  →  " + t.Label + "  (" + t.Where + ")");
            foreach (var c in r.CustomData) w.Add("Custom Data [" + c.Section + "] → " + c.Label + ": " + (c.Result == IniSections.MergeResult.Added ? "add section" : c.Result == IniSections.MergeResult.KeysAdded ? "add keys " + string.Join(", ", c.Keys) : "replace section"));
            if (r.SidecarChanges && r.SidecarAfter != null) w.Add("Sidecar  " + Sidecar.FileName + (r.SidecarBefore == null ? " (new)" : " (update)") + ": family " + r.SidecarAfter.Family + ", scripts [" + string.Join(", ", r.SidecarAfter.Scripts) + "]" + (r.SidecarAfter.Tags.Count > 0 ? ", tags [" + string.Join(", ", r.SidecarAfter.Tags) + "]" : "") + (r.SidecarAfter.Canonical ? ", canonical kept" : ""));
            if (!r.HasWrites) w.Add("(nothing to write)");
            _writes.Text = string.Join("\r\n", w);
            var unfixedTags = r.Items.Where(i => i.Kind == CheckKind.PbTag && !i.Ok && !i.Fixable).ToList();
            _pick.Visible = unfixedTags.Count > 0;
            if (r.Error != null) { _summary.Text = r.Error; _summary.ForeColor = Theme.Bad; _apply.Enabled = false; return; }
            _apply.Enabled = r.HasWrites;
            _apply.Text = r.RequiredMissing > 0 && r.HasWrites ? "Apply anyway" : "Apply";
            _summary.ForeColor = r.RequiredMissing > 0 ? Theme.Warn : Theme.Ok;
            _summary.Text = (r.RequiredMissing == 0 ? "Ready: every required item is there" + (r.HasWrites ? " once applied." : ".") : r.RequiredMissing + " required item(s) missing. Apply still writes tags, Custom Data and the sidecar; build the rest in game, then Re-check. Apply never creates blocks.")
                            + (r.OptionalMissing > 0 ? "  " + r.OptionalMissing + " optional missing." : "")
                            + (r.HasWrites ? "\nAfter Apply: re-save with Ctrl+B in game once and check setest-bp.json is still in the folder." : "");
        }

        void PickTags()
        {
            if (_rep == null) return;
            var info = BlueprintFile.ReadInfo(_dir);
            if (info.Error != null) { MessageBox.Show(this, info.Error, "Pick PB", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            foreach (var it in _rep.Items.Where(i => i.Kind == CheckKind.PbTag && !i.Ok && !i.Fixable).ToList())
            {
                var proj = P.S.Find(it.Code);
                if (proj == null) continue;
                using (var f = new PickerForm("Tag " + proj.PbTag + " in " + info.Name, "No programmable block carries " + proj.PbTag + ". Pick the one(s) that should run " + proj.Code + ": Apply adds ' " + proj.PbTag + "' to their names (nothing is written until you press Apply).", info.Pbs, "Use for " + proj.Code, "Skip"))
                {
                    if (f.ShowDialog(this) != DialogResult.OK || f.Selected.Count == 0) continue;
                    _opts.TagPicks[proj.Code] = f.Selected.Select(b => b.Index).ToList();
                }
            }
            Check();
        }

        void Apply()
        {
            if (_rep == null || !_rep.HasWrites) return;
            if (_rep.RequiredMissing > 0 && MessageBox.Show(this, _rep.RequiredMissing + " required item(s) are still missing (they need building in game).\n\nWrite the tags, Custom Data and sidecar anyway?", "Apply anyway?", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                var ar = P.ApplySetup(_dir, _opts, false);
                if (ar.Error != null) MessageBox.Show(this, ar.Error, "Apply setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _rep = ar.After ?? ar.Before;
                Show(_rep, ar);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Apply setup", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { Cursor = Cursors.Default; Mem.Release(); }
        }
    }

    // ---------------- missing sidecars ----------------

    class MissingSidecarsForm : Form
    {
        readonly Pusher P;
        readonly BlueprintIndex _index;
        readonly ListView _list;

        public MissingSidecarsForm(Pusher p, BlueprintIndex index)
        {
            P = p; _index = index;
            Theme.Dialog(this);
            Text = "Missing blueprint sidecars"; ClientSize = new Size(720, 380);
            Controls.Add(new Label
            {
                Dock = DockStyle.Top, Height = 58, Padding = new Padding(12, 10, 12, 0), ForeColor = Theme.Dim,
                Text = "These blueprints had a setest-bp.json before and do not now (for example the game re-saved them with Ctrl+B and dropped it). Restore writes back the last content SE Blueprint Organizer saw (from the index, else the newest snapshot, else a legacy _setest-backup copy).",
            });
            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, HideSelection = false };
            _list.Columns.Add("Blueprint", 380); _list.Columns.Add("Sidecar last seen", 160); _list.Columns.Add("bp.sbc changed", 150);
            ListSort.Enable(_list);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var close = Theme.Button("Close"); close.DialogResult = DialogResult.Cancel;
            var restore = Theme.Button("Restore selected", true);
            var forget = Theme.Button("Forget selected");
            bar.Controls.Add(close); bar.Controls.Add(restore); bar.Controls.Add(forget);
            CancelButton = close;
            Controls.Add(_list); Controls.Add(bar);
            _list.BringToFront();
            restore.Click += (o, e) => Act(true);
            forget.Click += (o, e) => Act(false);
            Fill();
        }

        void Fill()
        {
            _list.Items.Clear();
            foreach (var e in _index.Entries.Where(x => x.SidecarMissing))
                _list.Items.Add(new ListViewItem(new[] { e.Name, new DateTime(e.SidecarTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"), e.Changed.ToString("yyyy-MM-dd HH:mm") }) { Tag = e.Path, Selected = true });
        }

        void Act(bool restore)
        {
            var errs = new List<string>();
            foreach (ListViewItem it in _list.SelectedItems)
            {
                try
                {
                    if (restore) { string from; P.RestoreSidecar(_index, (string)it.Tag, out from); }
                    else _index.ForgetSidecar((string)it.Tag);
                }
                catch (Exception ex) { errs.Add(it.Text + ": " + ex.Message); }
            }
            _index.UpdateSidecars();
            Fill();
            if (errs.Count > 0) MessageBox.Show(this, string.Join("\n", errs), "Sidecars", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
