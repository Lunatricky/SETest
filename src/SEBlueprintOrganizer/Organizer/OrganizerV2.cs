using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>v2: Assign script to untagged PBs, projection cleaner, compare, thumbnails, legacy backup import.</summary>
    partial class OrganizerForm
    {
        // ---------- thumbnails ----------

        readonly Dictionary<string, Image> _thumbCache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        bool _showThumbs;
        CheckBox _thumbToggle;

        /// <summary>A picture from bytes without keeping the file open (thumb.png can then be replaced while it is shown).</summary>
        internal static Image ImageFrom(byte[] bytes)
        {
            if (bytes == null) return null;
            try { using (var ms = new MemoryStream(bytes)) using (var img = Image.FromStream(ms)) return new Bitmap(img); }
            catch { return null; }
        }

        internal static Image Scaled(Image src, int w, int h)
        {
            if (src == null) return null;
            double k = Math.Min(w / (double)src.Width, h / (double)src.Height);
            int tw = Math.Max(1, (int)(src.Width * k)), th = Math.Max(1, (int)(src.Height * k));
            var b = new Bitmap(tw, th);
            using (var g = Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(src, 0, 0, tw, th); }
            return b;
        }

        internal Image SmallThumb(BpEntry e)
        {
            if (e == null || !e.HasThumb) return null;
            var p = Thumbs.PathIn(e.Path);
            string key;
            try { key = p + "|" + File.GetLastWriteTimeUtc(p).Ticks; } catch { return null; }
            Image img;
            if (_thumbCache.TryGetValue(key, out img)) return img;
            if (_thumbCache.Count > 400) { foreach (var v in _thumbCache.Values) if (v != null) v.Dispose(); _thumbCache.Clear(); }
            using (var full = ImageFrom(Thumbs.Read(e.Path))) img = Scaled(full, 80, 46);
            _thumbCache[key] = img;
            return img;
        }

        internal void ToggleThumbs(bool on)
        {
            _showThumbs = on;
            if (_thumbToggle != null && _thumbToggle.Checked != on) _thumbToggle.Checked = on;
            if (_grid != null && _grid.Columns.Contains("thumb")) _grid.Columns["thumb"].Visible = on;
            RebuildGrid();
        }

        PictureBox _dThumb;
        Label _dThumbNote;

        void ShowDetailThumb(BpEntry e)
        {
            if (_dThumb == null) return;
            var old = _dThumb.Image;
            e.ResetThumb();
            _dThumb.Image = ImageFrom(Thumbs.Read(e.Path));
            if (old != null) old.Dispose();
            _dThumbNote.Text = _dThumb.Image == null ? "no thumb.png" : Thumbs.FileName + "  " + _dThumb.Image.Width + "×" + _dThumb.Image.Height;
            _dThumbNote.ForeColor = _dThumb.Image == null ? Theme.Warn : Theme.Dim;
        }

        internal void SetThumbnail(BpEntry e)
        {
            using (var d = new OpenFileDialog { Title = "Thumbnail for " + e.Name, Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All files|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var file = d.FileName;
                if (MessageBox.Show(this, "Replace thumb.png of " + e.Name + " with\n" + file + "?\n\nThe folder is snapshotted first." + (Thumbs.IsPng(file) ? "" : "\nThe picture is converted to PNG."), AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Bg("Setting thumbnail of " + e.Name, () =>
                {
                    var png = file;
                    string tmp = null;
                    if (!Thumbs.IsPng(file))
                    {
                        tmp = Path.Combine(Path.GetTempPath(), "bpo-thumb-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
                        using (var img = Image.FromFile(file)) img.Save(tmp, ImageFormat.Png);
                        png = tmp;
                    }
                    try { return Thumbs.Set(H, e.Path, png, false, e.Family); }
                    finally { if (tmp != null) try { File.Delete(tmp); } catch { } }
                }, r =>
                {
                    SetStatus(r.ToString());
                    if (!r.Ok) MessageBox.Show(this, r.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    if (_detailEntry == e) ShowDetailThumb(e);
                    RefreshIndex();
                });
            }
        }

        /// <summary>Workshop preview JPG (under 2 MB) from thumb.png; asks where to save it (default thumb-workshop.jpg in the blueprint folder).</summary>
        internal void ExportWorkshopJpg(BpEntry e)
        {
            if (e == null) return;
            if (!Thumbs.Has(e.Path)) { MessageBox.Show(this, e.Name + " has no thumb.png. Set a thumbnail first.", AppTitle); return; }
            string outFile;
            using (var d = new SaveFileDialog { Title = "Workshop JPG for " + e.Name, Filter = "JPEG (*.jpg)|*.jpg", FileName = WorkshopThumb.DefaultFileName, InitialDirectory = e.Path, OverwritePrompt = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                outFile = d.FileName;
            }
            Bg("Making the Workshop JPG of " + e.Name, () => WorkshopThumb.Export(e.Path, null, outFile), r =>
            {
                SetStatus(r.Message);
                if (!r.Written) MessageBox.Show(this, r.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else if (MessageBox.Show(this, r.Message + "\n\nOpen the folder?", AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + r.Output + "\""); } catch { }
            });
        }

        // ---------- Assign script / projections / compare / legacy ----------

        internal void AssignScript(BpEntry e)
        {
            using (var d = new AssignScriptDialog(this, e, _code))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var proj = d.Project; var picks = d.Picks; var push = d.PushAfter;
                bool replace = false;
                var conflicts = PbTagging.Conflicts(e.Path, proj, picks, S.Projects);
                if (conflicts.Count > 0)
                {
                    using (var cd = new TagReplaceDialog(e.Name, proj, conflicts)) if (cd.ShowDialog(this) != DialogResult.Yes) return;
                    replace = true;
                }
                Bg("Tagging " + picks.Count + " PB(s) in " + e.Name, () => PbTagging.Tag(H, e.Path, proj, picks, S.Projects, false, e.Family, replace), r =>
                {
                    SetStatus(r.ToString());
                    if (!r.Ok) { MessageBox.Show(this, r.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    RefreshIndex();
                    if (push) UpdateScripts(new List<BpEntry> { e }, proj.Code);
                });
            }
        }

        internal void OpenProjections(BpEntry e)
        {
            using (var d = new ProjectionsDialog(this, e)) d.ShowDialog(this);
        }

        internal void OpenCompare(BpEntry a, BpEntry b = null, SnapshotInfo snap = null)
        {
            using (var d = new CompareDialog(this, a, b, snap)) d.ShowDialog(this);
        }

        internal void CompareSnapshotWithCurrent(SnapshotInfo s)
        {
            if (s == null) return;
            var cur = Entries.FirstOrDefault(x => LibraryScan.SameRel(x.RelPath, s.RelPath ?? "")) ?? Entries.FirstOrDefault(x => string.Equals(x.Name, s.Blueprint, StringComparison.OrdinalIgnoreCase));
            if (cur == null) { MessageBox.Show(this, (s.RelPath ?? s.Blueprint) + " is not in the library now (deleted or moved). Restore it as a copy to compare.", AppTitle); return; }
            OpenCompare(cur, null, s);
        }

        internal void ImportLegacy()
        {
            using (var d = new LegacyImportDialog(this)) d.ShowDialog(this);
            LoadHistory();
        }
    }

    // ---------------- Assign script ----------------

    /// <summary>Lists every PB of the blueprint; the ticked ones get the chosen project's tag in their name.</summary>
    class AssignScriptDialog : Form
    {
        readonly OrganizerForm F;
        readonly BpEntry E;
        readonly DataGridView _g;
        readonly ComboBox _code;
        readonly CheckBox _push;
        readonly Label _note;
        readonly Button _ok;
        List<PbRow> _rows = new List<PbRow>();

        public Project Project { get { return F.S.Find(_code.SelectedItem as string); } }
        public List<int> Picks { get { return _g.Rows.Cast<DataGridViewRow>().Where(r => r.Tag is PbRow && Equals(r.Cells["tick"].Value, true)).Select(r => ((PbRow)r.Tag).Index).ToList(); } }
        public bool PushAfter { get { return _push.Checked; } }

        public AssignScriptDialog(OrganizerForm f, BpEntry e, string code)
        {
            F = f; E = e;
            Dlg.Sizable(this, 900, 560);
            Text = "Assign script · " + e.Name;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Assign a script to programmable blocks"));
            top.Controls.Add(Dlg.Note("Tick the PBs that should run the script. Each PB's name is reset to its default block name and the project's tag is added (\"Programmable Block [FS]\"), which is what Update scripts looks for. " +
                                      "A custom name is not kept. If a PB carries another project's tag you are asked before it is replaced (one script per PB). The blueprint is snapshotted first, checked after the write and restored if the check fails.", Theme.Dim, 840));
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 6) };
            bar.Controls.Add(Theme.Label("Project", Theme.Txt));
            _code = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(6, 0, 14, 0), AccessibleName = "Project" };
            foreach (var p in f.S.Projects) _code.Items.Add(p.Code);
            var pre = code ?? e.Codes.FirstOrDefault(c => f.S.Find(c) != null);
            if (pre != null && _code.Items.Contains(pre)) _code.SelectedItem = pre; else if (_code.Items.Count > 0) _code.SelectedIndex = 0;
            _code.SelectedIndexChanged += (o, ev) => Fill();
            _push = new CheckBox { Text = "Open Update scripts for this project afterwards", AutoSize = true, ForeColor = Theme.Txt, Checked = true, Margin = new Padding(0, 3, 0, 0) };
            bar.Controls.Add(_code); bar.Controls.Add(_push);
            top.Controls.Add(bar);

            _g = Dlg.Grid();
            _g.AccessibleName = "PB list";
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 34 });
            OrganizerForm.AddCol(_g, "num", "#", 44, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "name", "Programmable block", 230);
            OrganizerForm.AddCol(_g, "tags", "Project tags", 100);
            OrganizerForm.AddCol(_g, "new", "Name after tagging", 190);
            OrganizerForm.AddCol(_g, "stamp", "Script stamp", 130);
            OrganizerForm.AddCol(_g, "where", "Where", 240, fill: true);
            _g.CellMouseClick += (o, ev) =>
            {
                if (ev.RowIndex < 0 || _g.Columns[ev.ColumnIndex].Name != "tick") return;
                var row = _g.Rows[ev.RowIndex];
                if (row.ReadOnly) return;
                row.Cells["tick"].Value = !Equals(row.Cells["tick"].Value, true);
                Sync();
            };
            _g.CellFormatting += (o, ev) =>
            {
                if (ev.RowIndex < 0) return;
                var r = _g.Rows[ev.RowIndex].Tag as PbRow;
                if (r == null) return;
                if (_g.Rows[ev.RowIndex].ReadOnly) { ev.CellStyle.ForeColor = Theme.Dim; return; }
                if (_g.Columns[ev.ColumnIndex].Name == "tags") ev.CellStyle.ForeColor = r.Untagged ? Theme.Warn : Theme.Ok;
            };

            _note = Dlg.Note("Reading the blueprint…", Theme.Dim, 840);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            _ok = Theme.Button("Tag ticked PBs", true);
            _ok.Click += (o, ev) => { if (Project != null && Picks.Count > 0) DialogResult = DialogResult.OK; };
            var cancel = Theme.Button("Cancel"); cancel.Click += (o, ev) => DialogResult = DialogResult.Cancel;
            var untagged = Theme.Button("Tick all untagged"); untagged.Click += (o, ev) => { foreach (DataGridViewRow r in _g.Rows) { var p = r.Tag as PbRow; if (p != null && !r.ReadOnly && p.Untagged) r.Cells["tick"].Value = true; } Sync(); };
            bottom.Controls.Add(_ok); bottom.Controls.Add(cancel); bottom.Controls.Add(untagged); bottom.Controls.Add(_note);
            CancelButton = cancel;
            Controls.Add(_g); Controls.Add(bottom); Controls.Add(top);
            _ok.Enabled = false;
            Shown += (o, ev) => f.Bg("Reading PBs of " + e.Name, () => PbTagging.List(e.Path, f.S.Projects), rows => { _rows = rows; Fill(); });
        }

        void Fill()
        {
            var p = Project;
            var keep = new HashSet<int>(Picks);
            _g.Rows.Clear();
            foreach (var r in _rows)
            {
                bool other = p != null && r.Codes.Any(c => !string.Equals(c, p.Code, StringComparison.OrdinalIgnoreCase));
                var newName = p == null ? "" : r.DefaultName + " " + p.PbTag;
                bool already = p != null && r.Name == newName;
                var i = _g.Rows.Add(!already && keep.Contains(r.Index), "#" + r.Index, r.Name, r.Untagged ? "untagged" : r.CodesText, already ? "(already)" : newName,
                    r.Stamp ?? (r.HasProgram ? "(script, no stamp)" : "(empty)"), r.Projected ? "projection: " + r.Grid : "grid: " + r.Grid);
                _g.Rows[i].Tag = r;
                if (already) _g.Rows[i].ReadOnly = true;
                else if (other) _g.Rows[i].Cells["tags"].ToolTipText = "Carries another project's tag; you are asked before it is replaced";
            }
            if (_rows.Count == 0) _g.Rows.Add(false, "", "(no programmable blocks)", "", "", "");
            GridSort.Apply(_g);
            Sync();
        }

        void Sync()
        {
            var p = Project;
            var n = _g.Rows.Cast<DataGridViewRow>().Count(r => r.Tag is PbRow && !r.ReadOnly && Equals(r.Cells["tick"].Value, true));
            _ok.Enabled = p != null && n > 0;
            _ok.Text = "Tag " + n + " PB" + (n == 1 ? "" : "s") + (p != null ? " with " + p.PbTag : "");
            _note.Text = _rows.Count + " PB(s): " + _rows.Count(r => r.Untagged) + " untagged" + (p == null ? "  ·  no open project" : "");
        }
    }

    // ---------------- projections ----------------

    class ProjectionsDialog : Form
    {
        readonly OrganizerForm F;
        readonly BpEntry E;
        readonly DataGridView _g;
        readonly Label _sum;
        readonly Button _nested, _checked;
        List<ProjectorRow> _rows = new List<ProjectorRow>();

        public ProjectionsDialog(OrganizerForm f, BpEntry e)
        {
            F = f; E = e;
            Dlg.Sizable(this, 1000, 560);
            Text = "Projections · " + e.Name;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Projectors and their projections"));
            top.Controls.Add(Dlg.Note("A projector stores a whole blueprint inside this one. Projections inside projected grids (a printed ship's own printers) nest and can make the file very large. " +
                                      "Clearing removes only the stored projection; the projector block and its settings stay. Snapshot first, checked after the write, restored on failure.", Theme.Dim, 940));
            _sum = Dlg.Note("Reading the blueprint…", Theme.Txt, 940);
            top.Controls.Add(_sum);
            _g = Dlg.Grid();
            _g.AccessibleName = "Projector list";
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 34 });
            OrganizerForm.AddCol(_g, "num", "#", 44, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "name", "Projector", 190);
            OrganizerForm.AddCol(_g, "depth", "Depth", 56, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "grids", "Projected grids", 210);
            OrganizerForm.AddCol(_g, "blocks", "Blocks", 80, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "size", "Size", 80, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "where", "On grid", 220, fill: true);
            _g.CellMouseClick += (o, ev) =>
            {
                if (ev.RowIndex < 0 || _g.Columns[ev.ColumnIndex].Name != "tick") return;
                var row = _g.Rows[ev.RowIndex];
                if (row.ReadOnly) return;
                row.Cells["tick"].Value = !Equals(row.Cells["tick"].Value, true);
                Sync();
            };
            _g.CellFormatting += (o, ev) =>
            {
                if (ev.RowIndex < 0) return;
                var r = _g.Rows[ev.RowIndex].Tag as ProjectorRow;
                if (r == null) return;
                if (!r.HasProjection) ev.CellStyle.ForeColor = Theme.Dim;
                else if (_g.Columns[ev.ColumnIndex].Name == "depth" && r.Nested) ev.CellStyle.ForeColor = Theme.Warn;
            };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var close = Theme.Button("Close"); close.Click += (o, ev) => Close();
            _nested = Theme.Button("Clear nested projections", true);
            _nested.Click += (o, ev) => Run(ProjectionClean.Nested, null);
            _checked = Theme.Button("Clear ticked projections");
            _checked.ForeColor = Theme.Warn;
            _checked.Click += (o, ev) => Run(ProjectionClean.Selected, _g.Rows.Cast<DataGridViewRow>().Where(r => r.Tag is ProjectorRow && Equals(r.Cells["tick"].Value, true)).Select(r => ((ProjectorRow)r.Tag).Index).ToList());
            bottom.Controls.Add(close); bottom.Controls.Add(_nested); bottom.Controls.Add(_checked);
            CancelButton = close;
            Controls.Add(_g); Controls.Add(bottom); Controls.Add(top);
            _nested.Enabled = _checked.Enabled = false;
            Shown += (o, ev) => Reload();
        }

        void Reload()
        {
            F.Bg("Reading projectors of " + E.Name, () => Projections.List(E.Path), rows =>
            {
                _rows = rows;
                _g.Rows.Clear();
                foreach (var r in rows)
                {
                    var i = _g.Rows.Add(false, "#" + r.Index, r.Name, r.Depth, r.HasProjection ? r.ProjectedGrids + ": " + string.Join(", ", r.GridNames.Take(3)) + (r.GridNames.Count > 3 ? ", …" : "") : "(empty)",
                        r.HasProjection ? r.ProjectedBlocks.ToString("N0") : "", r.HasProjection ? OrganizerForm.FmtSize(r.Bytes) : "", r.Grid);
                    _g.Rows[i].Tag = r;
                    if (!r.HasProjection) _g.Rows[i].ReadOnly = true;
                }
                if (rows.Count == 0) _g.Rows.Add(false, "", "(no projectors)", "", "", "", "", "");
                GridSort.Apply(_g);
                Sync();
            });
        }

        void Sync()
        {
            var with = _rows.Where(r => r.HasProjection).ToList();
            var nested = Projections.Plan(_rows, ProjectionClean.Nested);
            var ticked = _g.Rows.Cast<DataGridViewRow>().Count(r => r.Tag is ProjectorRow && Equals(r.Cells["tick"].Value, true));
            _sum.Text = _rows.Count + " projector(s), " + with.Count + " holding a projection (" + OrganizerForm.FmtSize(with.Where(r => !r.Nested).Sum(r => r.Bytes)) + "), " + _rows.Count(r => r.Nested && r.HasProjection) + " nested" +
                        (nested.Count > 0 ? "  ·  clearing the nested ones frees about " + OrganizerForm.FmtSize(nested.Sum(r => r.Bytes)) + " and " + nested.Sum(r => r.ProjectedBlocks).ToString("N0") + " projected blocks" : "");
            _nested.Enabled = nested.Count > 0;
            _nested.Text = "Clear nested projections (" + nested.Count + ")";
            _checked.Enabled = ticked > 0;
            _checked.Text = "Clear ticked projections (" + ticked + ")";
        }

        void Run(ProjectionClean mode, List<int> sel)
        {
            var plan = Projections.Plan(_rows, mode, sel);
            if (plan.Count == 0) return;
            var msg = "Clear " + plan.Count + " projection(s) in " + E.Name + "?\n\n" + string.Join("\n", plan.Take(12).Select(r => "  #" + r.Index + " " + r.Name + (r.Nested ? "  (in " + r.Grid + ")" : "") + "  " + r.ProjectedBlocks.ToString("N0") + " blocks"))
                      + (plan.Count > 12 ? "\n  …" : "") + "\n\nThe blueprint is snapshotted to .history first. PBs inside those projections go with them.";
            if (MessageBox.Show(this, msg, OrganizerForm.AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            F.Bg("Clearing projections in " + E.Name, () => Projections.Clean(F.H, E.Path, mode, sel, false, E.Family), r =>
            {
                F.SetStatus(r.ToString());
                MessageBox.Show(this, r.Message, OrganizerForm.AppTitle, MessageBoxButtons.OK, r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                F.RefreshIndex();
                Reload();
            });
        }
    }

    // ---------------- compare ----------------

    class CompareDialog : Form
    {
        class Choice
        {
            public BpEntry E; public SnapshotInfo S; public string Text;
            public override string ToString() { return Text; }
        }

        readonly OrganizerForm F;
        readonly BpEntry A;
        readonly ComboBox _with;
        readonly PictureBox _pa, _pb;
        readonly Label _la, _lb, _sum;
        readonly DataGridView _g;
        readonly TextBox _report;

        public CompareDialog(OrganizerForm f, BpEntry a, BpEntry b, SnapshotInfo snap)
        {
            F = f; A = a;
            Dlg.Sizable(this, 1100, 720);
            Text = "Compare · " + a.Name;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Compare blueprints"));
            top.Controls.Add(Dlg.Note("Read only. Blocks are matched by position inside each grid (type, subtype, orientation, colour and skin, the same fields as the duplicate hash). Names, ownership, ids and world position are ignored. Comparing with a snapshot shows the snapshot as A and the blueprint as it is now as B.", Theme.Dim, 1040));
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 6) };
            bar.Controls.Add(Theme.Label(a.Name + "  with", Theme.Txt));
            _with = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 620, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(8, 0, 8, 0), AccessibleName = "Compare with", MaxDropDownItems = 24 };
            var go = Theme.Button("Compare", true);
            go.Click += (o, ev) => Run();
            bar.Controls.Add(_with); bar.Controls.Add(go);
            top.Controls.Add(bar);

            var pics = new TableLayoutPanel { Dock = DockStyle.Top, Height = 170, ColumnCount = 3, BackColor = Theme.Bg };
            pics.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300)); pics.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300)); pics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Func<PictureBox> pic = () => new PictureBox { Size = new Size(280, 140), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Panel, Margin = new Padding(0, 0, 12, 2) };
            _pa = pic(); _pb = pic();
            _la = Dlg.Note("A", Theme.Txt, 290); _lb = Dlg.Note("B", Theme.Txt, 290);
            var ca = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg }; ca.Controls.Add(_pa); ca.Controls.Add(_la);
            var cb = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg }; cb.Controls.Add(_pb); cb.Controls.Add(_lb);
            _sum = new Label { AutoSize = true, MaximumSize = new Size(440, 0), Font = Theme.UiBold, ForeColor = Theme.Dim, Text = "Pick what to compare with and press Compare.", Margin = new Padding(0, 6, 0, 0) };
            pics.Controls.Add(ca, 0, 0); pics.Controls.Add(cb, 1, 0); pics.Controls.Add(_sum, 2, 0);

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Bg, SplitterDistance = 200 };
            _g = Dlg.Grid();
            _g.AccessibleName = "Grid differences";
            OrganizerForm.AddCol(_g, "grid", "Grid", 300, fill: true);
            OrganizerForm.AddCol(_g, "a", "Blocks A", 80, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "b", "Blocks B", 80, DataGridViewContentAlignment.MiddleRight);
            foreach (var c in new[] { "added", "removed", "replaced", "turned", "repainted" }) OrganizerForm.AddCol(_g, c, char.ToUpper(c[0]) + c.Substring(1), 80, DataGridViewContentAlignment.MiddleRight);
            _g.CellFormatting += (o, ev) =>
            {
                if (ev.RowIndex < 0) return;
                var d = _g.Rows[ev.RowIndex].Tag as GridDiff;
                if (d == null) return;
                ev.CellStyle.ForeColor = d.Identical ? Theme.Ok : d.OnlyInA || d.OnlyInB ? Theme.Bad : Theme.Warn;
            };
            _report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, BackColor = Theme.LogBg, ForeColor = Theme.Txt, Font = Theme.Mono, BorderStyle = BorderStyle.None };
            split.Panel1.Controls.Add(_g); split.Panel2.Controls.Add(_report);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var close = Theme.Button("Close"); close.Click += (o, ev) => Close();
            var copy = Theme.Button("Copy report"); copy.Click += (o, ev) => { if (_report.Text.Length > 0) Clipboard.SetText(_report.Text); };
            bottom.Controls.Add(close); bottom.Controls.Add(copy);
            CancelButton = close;
            Controls.Add(split); Controls.Add(bottom); Controls.Add(pics); Controls.Add(top);

            // choices: this family's snapshots, the other versions of the family, near duplicates, then everything else
            var items = new List<Choice>();
            List<SnapshotInfo> snaps;
            try { snaps = f.H == null ? new List<SnapshotInfo>() : f.H.List().Where(s => string.Equals(s.Family, a.Family, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Blueprint, a.Name, StringComparison.OrdinalIgnoreCase)).ToList(); }
            catch { snaps = new List<SnapshotInfo>(); }
            foreach (var s in snaps) items.Add(new Choice { S = s, Text = "Snapshot  " + s.CreatedLocal.ToString("yyyy-MM-dd HH:mm") + "  " + (s.RelPath ?? s.Blueprint) + "  ·  " + s.Trigger });
            var fam = f.Entries.Where(x => x != a && string.Equals(x.Family, a.Family, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.SbcTicks).ToList();
            foreach (var x in fam) items.Add(new Choice { E = x, Text = "Same family  " + x.RelPath + "  (" + x.Blocks.ToString("N0") + " blocks, " + x.Changed.ToString("yyyy-MM-dd") + ")" });
            var near = f.Dups.Where(g => g.Members.Any(m => m.E == a)).SelectMany(g => g.Members.Select(m => m.E)).Where(x => x != a && !fam.Contains(x)).Distinct().ToList();
            foreach (var x in near) items.Add(new Choice { E = x, Text = "Duplicate  " + x.RelPath + "  (" + x.Blocks.ToString("N0") + " blocks)" });
            foreach (var x in f.Entries.Where(x => x != a && !fam.Contains(x) && !near.Contains(x)).OrderBy(x => x.RelPath, StringComparer.OrdinalIgnoreCase)) items.Add(new Choice { E = x, Text = x.RelPath });
            _with.Items.AddRange(items.ToArray());
            var pre = items.FirstOrDefault(c => (snap != null && c.S != null && c.S.Id == snap.Id) || (b != null && c.E == b)) ?? items.FirstOrDefault(c => c.E != null && fam.Contains(c.E)) ?? items.FirstOrDefault();
            if (pre != null) _with.SelectedItem = pre;
            ShowPic(_pa, OrganizerForm.ImageFrom(Thumbs.Read(a.Path)));
            if (snap != null || b != null) Shown += (o, ev) => Run();
        }

        static void ShowPic(PictureBox p, Image img) { var old = p.Image; p.Image = img; if (old != null) old.Dispose(); }

        void Run()
        {
            var c = _with.SelectedItem as Choice;
            if (c == null) return;
            var h = F.H;
            F.Bg("Comparing", () =>
            {
                if (c.S != null)
                {
                    var r = BlueprintCompare.CompareWithSnapshot(h, c.S, A.Path);
                    byte[] ta = null; try { ta = h.ReadBytes(c.S, Thumbs.FileName); } catch { }
                    return Tuple.Create(r, ta, Thumbs.Read(A.Path));
                }
                return Tuple.Create(BlueprintCompare.Compare(A.Path, c.E.Path, A.RelPath, c.E.RelPath), Thumbs.Read(A.Path), Thumbs.Read(c.E.Path));
            }, t =>
            {
                var r = t.Item1;
                ShowPic(_pa, OrganizerForm.ImageFrom(t.Item2)); ShowPic(_pb, OrganizerForm.ImageFrom(t.Item3));
                if (_pa.Image == null) _pa.BackColor = Theme.Panel;
                _la.Text = "A  " + r.LabelA + "\n" + r.BlocksA.ToString("N0") + " blocks · " + r.GridsA + " grid(s) · " + OrganizerForm.FmtSize(r.BytesA) + (_pa.Image == null ? " · no thumb" : "");
                _lb.Text = "B  " + r.LabelB + "\n" + r.BlocksB.ToString("N0") + " blocks · " + r.GridsB + " grid(s) · " + OrganizerForm.FmtSize(r.BytesB) + (_pb.Image == null ? " · no thumb" : "");
                _sum.Text = (r.SameHash ? "Same build" : "Different") + "\n" + r.Summary;
                _sum.ForeColor = r.SameHash ? Theme.Ok : r.ErrorA != null || r.ErrorB != null ? Theme.Bad : Theme.Warn;
                _g.Rows.Clear();
                foreach (var d in r.Grids)
                {
                    var i = _g.Rows.Add(d.Label + (d.Projected ? "  [projection]" : "") + (d.OnlyInA ? "  (only in A)" : d.OnlyInB ? "  (only in B)" : ""), d.BlocksA.ToString("N0"), d.BlocksB.ToString("N0"), d.Added, d.Removed, d.Replaced, d.Reoriented, d.Repainted);
                    _g.Rows[i].Tag = d;
                }
                GridSort.Apply(_g);
                _report.Text = string.Join("\r\n", r.Lines(40));
                F.SetStatus("Compare: " + r.Summary);
            });
        }
    }

    // ---------------- legacy import ----------------

    class LegacyImportDialog : Form
    {
        readonly OrganizerForm F;
        readonly DataGridView _g;
        readonly Label _sum;
        readonly Button _import;

        public LegacyImportDialog(OrganizerForm f)
        {
            F = f;
            Dlg.Sizable(this, 1000, 560);
            Text = "Legacy backups · " + f.P.BackupRoot;
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Import legacy _setest-backup into .history"));
            top.Controls.Add(Dlg.Note("The legacy window used to copy blueprints to " + f.P.BackupRoot + " before a push or a replace, and zipped deleted ones into _deleted. Every write now snapshots to " + (f.H == null ? ".history" : f.H.Root) +
                                      " instead. Import adds the old backups as snapshots with their original name and date, only into free retention slots (it never pushes out a real snapshot). " +
                                      "Nothing in _setest-backup is changed or deleted; Restore sidecar and 'bpo deleted restore' still read it.", Theme.Dim, 940));
            _sum = Dlg.Note("Reading…", Theme.Txt, 940);
            top.Controls.Add(_sum);
            _g = Dlg.Grid();
            _g.AccessibleName = "Legacy backups";
            OrganizerForm.AddCol(_g, "when", "When", 130);
            OrganizerForm.AddCol(_g, "kind", "Kind", 80);
            OrganizerForm.AddCol(_g, "bp", "Blueprint", 220);
            OrganizerForm.AddCol(_g, "family", "Family", 150);
            OrganizerForm.AddCol(_g, "size", "Size", 80, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "plan", "Plan", 260, fill: true);
            _g.CellFormatting += (o, ev) =>
            {
                if (ev.RowIndex < 0 || _g.Columns[ev.ColumnIndex].Name != "plan") return;
                var s = ev.Value as string ?? "";
                ev.CellStyle.ForeColor = s == "import" || s == "imported" ? Theme.Ok : s.StartsWith("failed") ? Theme.Bad : Theme.Dim;
            };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var close = Theme.Button("Close"); close.Click += (o, ev) => Close();
            _import = Theme.Button("Import", true);
            _import.Click += (o, ev) => Run(false);
            var open = Theme.Button("Open _setest-backup"); open.Click += (o, ev) => OrganizerForm.OpenFolder(f.P.BackupRoot);
            bottom.Controls.Add(close); bottom.Controls.Add(_import); bottom.Controls.Add(open);
            CancelButton = close;
            Controls.Add(_g); Controls.Add(bottom); Controls.Add(top);
            _import.Enabled = false;
            Shown += (o, ev) => Run(true);
        }

        Func<string, string> FamilyOf()
        {
            var map = F.Entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Family, StringComparer.OrdinalIgnoreCase);
            return n => { string v; return map.TryGetValue(n ?? "", out v) ? v : null; };
        }

        void Run(bool dry)
        {
            var root = F.P.BackupRoot; var h = F.H; var fam = FamilyOf();
            if (!dry && MessageBox.Show(this, "Import the planned backups into " + h.Root + "?\n\n" + root + " is not changed.", OrganizerForm.AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            F.Bg(dry ? "Reading legacy backups" : "Importing legacy backups", () => Tuple.Create(LegacyBackups.Import(h, root, dry, fam), LegacyBackups.Scan(root).Count(i => i.Kind == "sidecar")), t =>
            {
                var res = t.Item1;
                _g.Rows.Clear();
                foreach (var i in res)
                    _g.Rows.Add(i.WhenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), i.Kind, i.Blueprint, i.Family, OrganizerForm.FmtSize(i.Bytes), i.Status + (i.SnapshotId != null ? " -> " + i.SnapshotId : ""));
                if (res.Count == 0) _g.Rows.Add("", "", "(nothing to import" + (Directory.Exists(root) ? "" : ": " + root + " does not exist") + ")", "", "", "");
                GridSort.Apply(_g);
                int n = res.Count(i => i.Status == "import"), done = res.Count(i => i.Status == "imported");
                _sum.Text = res.Count + " blueprint backup(s), " + t.Item2 + " sidecar copies (kept for Restore sidecar)  ·  " + (dry ? n + " would be imported, " + (res.Count - n) + " skipped" : done + " imported");
                _import.Enabled = dry && n > 0;
                _import.Text = dry ? "Import " + n : "Imported";
                if (!dry) F.SetStatus("Legacy import: " + done + " snapshot(s) added; " + root + " left unchanged");
            });
        }
    }
}
