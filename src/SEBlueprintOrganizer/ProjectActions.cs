using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Add project / Close project, shared by the organizer's Scripts panel and the legacy window.
    /// Only settings.json changes (and, for a folder without a manifest, the blueprint-organizer.json the small form writes); nothing is committed or deleted.</summary>
    static class ProjectActions
    {
        /// <summary>Opens the project finder (tick MDK projects found under a root folder, or Browse… with the modern multi-folder picker).
        /// Returns the projects that were added (empty when cancelled).</summary>
        public static List<Project> Add(IWin32Window owner, AppSettings s)
        {
            using (var d = new ProjectFinderDialog(s))
            {
                if (d.ShowDialog(owner) != DialogResult.OK) return new List<Project>();
                return AddFolders(owner, s, d.Folders);
            }
        }

        /// <summary>Adds each folder: a folder without a manifest gets the small New project form first (one at a time; Cancel skips it).</summary>
        public static List<Project> AddFolders(IWin32Window owner, AppSettings s, IEnumerable<string> folders)
        {
            var added = new List<Project>();
            var problems = new List<string>();
            foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var mp = Manifest.PathIn(folder);
                if (!File.Exists(mp))
                {
                    if (Manifest.FindCsproj(folder) == null &&
                        MessageBox.Show(owner, "There is no .csproj in " + folder + ". MDK projects keep their manifest next to the .csproj.\n\nUse this folder anyway?", "No .csproj here", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        continue;
                    using (var f = new NewProjectForm(folder, s))
                    {
                        f.Text = "New script project · " + Path.GetFileName(folder.TrimEnd('\\'));
                        if (f.ShowDialog(owner) != DialogResult.OK) continue;
                        try { f.Result.Save(mp); Log.Info("Wrote " + mp + " (not committed)"); }
                        catch (Exception ex) { problems.Add(folder + ": could not write the manifest: " + ex.Message); continue; }
                    }
                }
                string err;
                var p = s.AddProject(folder, out err);
                if (p == null) { problems.Add(err); continue; }
                added.Add(p);
            }
            if (problems.Count > 0) MessageBox.Show(owner, string.Join("\n\n", problems), "Add project", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return added;
        }

        /// <summary>Asks, then removes the project from settings.json. Returns true when it was closed.</summary>
        public static bool Close(IWin32Window owner, AppSettings s, Project p)
        {
            if (p == null) return false;
            if (MessageBox.Show(owner, "Close " + p.Code + " · " + p.Name + "?\n\nIt is only removed from this list. No files, blueprints or snapshots are deleted, and its manifest stays in the project folder.", "Close project", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;
            return s.RemoveProject(p.Code);
        }
    }

    /// <summary>Add project: MDK script projects found under a root folder as a checklist (already open ones greyed out), plus Browse…
    /// for any folder (modern picker, several at once).</summary>
    class ProjectFinderDialog : Form
    {
        readonly AppSettings S;
        readonly TextBox _root;
        readonly DataGridView _g;
        readonly Label _note;
        readonly Button _ok;
        List<FoundProject> _found = new List<FoundProject>();
        /// <summary>The folders to add (ticked rows, or what Browse… returned).</summary>
        public List<string> Folders = new List<string>();

        public ProjectFinderDialog(AppSettings s)
        {
            S = s;
            Dlg.Sizable(this, 1000, 620);
            Text = "Add project";
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Add script projects"));
            top.Controls.Add(Dlg.Note("MDK projects found under the folder below. Tick the ones to open and press Add. Projects already open are greyed out. " +
                                      "A project without blueprint-organizer.json gets the small New project form when you add it (code, tag, deploy folder). Nothing is committed.", Theme.Dim, 940));
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 6) };
            bar.Controls.Add(Theme.Label("Look in", Theme.Txt));
            _root = new TextBox { Width = 560, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(6, 0, 6, 0), Text = ProjectFinder.RootFor(s), AccessibleName = "Folder to search" };
            var change = Theme.Button("Change…");
            change.Click += (o, e) => { var f = FolderPicker.Pick(this, "Folder to search for MDK projects", _root.Text, false); if (f.Count > 0) { _root.Text = f[0]; Scan(); } };
            var rescan = Theme.Button("Scan");
            rescan.Click += (o, e) => Scan();
            _root.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { Scan(); e.SuppressKeyPress = true; } };
            bar.Controls.Add(_root); bar.Controls.Add(change); bar.Controls.Add(rescan);
            top.Controls.Add(bar);

            _g = Dlg.Grid();
            _g.AccessibleName = "Projects found";
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 34 });
            OrganizerForm.AddCol(_g, "folder", "Project folder", 330);
            OrganizerForm.AddCol(_g, "code", "Code", 60);
            OrganizerForm.AddCol(_g, "name", "Name", 170);
            OrganizerForm.AddCol(_g, "manifest", "Manifest", 130);
            OrganizerForm.AddCol(_g, "deploy", "MDK deploy", 90);
            OrganizerForm.AddCol(_g, "state", "State", 160, fill: true);
            _g.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || IsOpen(_g.Rows[e.RowIndex])) return;
                var c = _g.Rows[e.RowIndex].Cells["tick"];
                c.Value = !(c.Value is bool && (bool)c.Value);
                Sync();
            };
            _g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var r = _g.Rows[e.RowIndex];
                var fp = r.Tag as FoundProject;
                if (fp == null) return;
                if (fp.Added) { e.CellStyle.ForeColor = Theme.Dim; e.CellStyle.SelectionForeColor = Theme.Dim; return; }
                var col = _g.Columns[e.ColumnIndex].Name;
                if (col == "manifest") e.CellStyle.ForeColor = fp.HasManifest ? Theme.Ok : Theme.Warn;
                if (col == "deploy") e.CellStyle.ForeColor = fp.DeployFound ? Theme.Ok : Theme.Warn;
                if (col == "state" && (fp.CodeTaken || fp.ManifestError != null)) e.CellStyle.ForeColor = Theme.Warn;
            };

            _note = Dlg.Note("", Theme.Dim, 600);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            _ok = Theme.Button("Add ticked", true);
            _ok.Click += (o, e) => { Folders = Ticked(); if (Folders.Count > 0) { Remember(); DialogResult = DialogResult.OK; } };
            var cancel = Theme.Button("Cancel"); cancel.Click += (o, e) => DialogResult = DialogResult.Cancel;
            var browse = Theme.Button("Browse…");
            new ToolTip().SetToolTip(browse, "Pick one or more project folders anywhere (Ctrl-click or Shift-click to pick several).");
            browse.Click += (o, e) =>
            {
                var f = FolderPicker.Pick(this, "Pick MDK project folders (the ones with the .csproj); Ctrl-click to pick several", _root.Text, true);
                if (f.Count == 0) return;
                Folders = f; Remember(); DialogResult = DialogResult.OK;
            };
            bottom.Controls.Add(_ok); bottom.Controls.Add(cancel); bottom.Controls.Add(browse); bottom.Controls.Add(_note);
            CancelButton = cancel;
            Controls.Add(_g); Controls.Add(bottom); Controls.Add(top);
            Shown += (o, e) => Scan();
        }

        void Remember()
        {
            try
            {
                var r = _root.Text.Trim();
                if (Directory.Exists(r) && !string.Equals(r, ProjectFinder.DefaultRoot(), StringComparison.OrdinalIgnoreCase)) S.ProjectFinderRoot = r;
                else if (string.Equals(r, ProjectFinder.DefaultRoot(), StringComparison.OrdinalIgnoreCase)) S.ProjectFinderRoot = null;
                S.Save();
            }
            catch (Exception ex) { Log.Warn("Could not save settings.json: " + ex.Message); }
        }

        static bool IsOpen(DataGridViewRow r) { var f = r.Tag as FoundProject; return f == null || f.Added; }

        List<string> Ticked()
        {
            return _g.Rows.Cast<DataGridViewRow>().Where(r => !IsOpen(r) && r.Cells["tick"].Value is bool && (bool)r.Cells["tick"].Value).Select(r => ((FoundProject)r.Tag).Folder).ToList();
        }

        void Sync()
        {
            var n = Ticked().Count;
            _ok.Text = n == 0 ? "Add ticked" : "Add " + n + " project" + (n == 1 ? "" : "s");
            _ok.Enabled = n > 0;
        }

        void Scan()
        {
            var root = _root.Text.Trim();
            _g.Rows.Clear();
            if (!Directory.Exists(root)) { _note.Text = "Folder not found: " + root; Sync(); return; }
            UseWaitCursor = true;
            try { _found = ProjectFinder.Scan(root, S); }
            finally { UseWaitCursor = false; }
            foreach (var f in _found)
            {
                var state = f.Added ? "already open" : f.CodeTaken ? "code " + f.Code + " is already used" : f.ManifestError != null ? f.ManifestError : f.Mdk == "plain" ? "no MDK (plain project)" : "";
                var i = _g.Rows.Add(false, f.Rel, f.Code ?? "?", f.Manifest != null ? f.Manifest.Name : f.Name,
                    f.HasManifest ? "yes" : "new (form)", f.DeployFound ? "found" : "not yet", state);
                var row = _g.Rows[i];
                row.Tag = f;
                if (f.Added) row.Cells["tick"].Value = true;   // shown ticked and greyed; clicks ignored (the grid itself is read-only)
            }
            _g.ClearSelection();
            _note.Text = _found.Count + " project(s) found, " + _found.Count(f => f.Added) + " already open, " + _found.Count(f => f.HasManifest && !f.Added) + " more with a manifest.";
            Sync();
        }
    }
}
