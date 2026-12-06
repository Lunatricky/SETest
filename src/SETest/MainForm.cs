using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SETest.Core;

namespace SETest
{
    /// <summary>The window from the HTML mock: scripts on the left, Push / Check / Unit / History tabs, log at the bottom.</summary>
    class MainForm : Form
    {
        readonly AppSettings S;
        readonly Pusher P;
        BlueprintIndex _index;
        DeployWatcher _watcher;
        readonly Dictionary<string, GitState> _git = new Dictionary<string, GitState>(StringComparer.OrdinalIgnoreCase);

        ListBox _scripts;
        CheckBox _watch;
        Label _lblTitle, _lblChars, _lblStamp, _lblTree, _note;
        Button _btnPushAll, _btnOther, _btnRefresh;
        CheckBox _chkCd, _chkWipe;
        Button _btnAdd, _btnClose;
        DataGridView _grid;
        TextBox _log;
        readonly List<Button> _tabs = new List<Button>();
        readonly List<Control> _pages = new List<Control>();
        Action<string, string> _logHandler;

        Project Current { get { return _scripts.SelectedItem as Project; } }

        public MainForm(AppSettings s)
        {
            S = s; P = new Pusher(s);
            Text = "SETest - Space Engineers script test runner";
            ClientSize = new Size(1180, 760);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg; ForeColor = Theme.Txt; Font = Theme.Ui;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var main = BuildMain();
            var side = BuildSide();
            var top = BuildTop();
            Controls.Add(main); Controls.Add(side); Controls.Add(top); // dock order: top, side, then main fills

            _logHandler = (lvl, line) =>
            {
                if (!IsHandleCreated || IsDisposed) return;
                try { BeginInvoke((Action)(() => AppendLog(lvl, line))); } catch { }
            };
            Log.Line += _logHandler;
            Load += (o, e) => { _index = BlueprintIndex.LoadCache(Path.Combine(Program.ExeDir, "bpindex.json"), P.BlueprintsDir); _index.RefreshAsync(); Log.Info("SETest window opened. settings: " + Program.SettingsPath + "  log: " + Log.FilePath); RefreshAll(); if (S.WatcherOnWithWindow) _watch.Checked = true; };
            FormClosing += (o, e) => { if (_index != null) _index.Cancel(); Log.Line -= _logHandler; if (_watcher != null) _watcher.Stop(); };
        }

        // ---------------- layout ----------------

        Control BuildTop()
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Panel, Padding = new Padding(12, 8, 12, 0), WrapContents = false };
            _watch = new CheckBox
            {
                Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, AutoSize = false, Size = new Size(130, 28), TextAlign = ContentAlignment.MiddleCenter, Text = "●  Watcher off", ForeColor = Theme.Dim,
                BackColor = Theme.Btn, Margin = new Padding(0, 0, 14, 0), Cursor = Cursors.Hand, Padding = new Padding(6, 1, 6, 1),
            };
            _watch.FlatAppearance.BorderColor = Theme.BtnLine;
            _watch.FlatAppearance.CheckedBackColor = Theme.Sel;
            _watch.CheckedChanged += (o, e) => ToggleWatcher();
            bar.Controls.Add(_watch);
            bar.Controls.Add(Theme.Label("MDK deploys → auto push to tagged " + S.TestPrefix + "<code>-* blueprints (while this window is open)", Theme.Dim));
            bar.Controls.Add(Theme.Label("World save → auto check (next stage)", Theme.Dim));
            bar.Controls.Add(Theme.Label("Blueprints: " + P.BlueprintsDir, Theme.Dim, Theme.Mono));
            return bar;
        }

        Control BuildSide()
        {
            var side = new Panel { Dock = DockStyle.Left, Width = 250, BackColor = Theme.Side, Padding = new Padding(0, 8, 0, 8) };
            var head = new Label { Text = "SCRIPTS", Dock = DockStyle.Top, Height = 26, ForeColor = Theme.Dim, Padding = new Padding(14, 6, 0, 0), Font = new Font("Segoe UI", 8f) };
            _scripts = new ListBox
            {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Side, ForeColor = Theme.Txt,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 48, IntegralHeight = false,
            };
            ReloadList();
            _scripts.DrawItem += DrawScript;
            _scripts.SelectedIndexChanged += (o, e) => RefreshPush();
            var legend = new Label
            {
                Dock = DockStyle.Bottom, Height = 54, ForeColor = Theme.Dim, Padding = new Padding(14, 4, 8, 0), Font = new Font("Segoe UI", 8f),
                Text = "Dot: grey = deployed script.cs found\namber = no deploy yet. Test results\nreplace this in the next stage.",
            };
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(10, 6, 0, 0), WrapContents = false };
            _btnAdd = Theme.Button("Add project…");
            _btnClose = Theme.Button("Close project");
            var tip0 = new ToolTip();
            tip0.SetToolTip(_btnAdd, "Open an MDK project folder. If it has no setest.json you can create one.");
            tip0.SetToolTip(_btnClose, "Remove the selected project from this list. Nothing is deleted.");
            _btnAdd.Click += (o, e) => AddProject();
            _btnClose.Click += (o, e) => CloseProject();
            btns.Controls.Add(_btnAdd); btns.Controls.Add(_btnClose);
            side.Controls.Add(_scripts); side.Controls.Add(head); side.Controls.Add(btns); side.Controls.Add(legend);
            return side;
        }

        void DrawScript(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var d = (Project)_scripts.Items[e.Index];
            var sel = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            using (var bg = new SolidBrush(sel ? Theme.Sel : Theme.Side)) g.FillRectangle(bg, e.Bounds);
            if (sel) using (var acc = new SolidBrush(Theme.Acc)) g.FillRectangle(acc, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
            TextRenderer.DrawText(g, d.Code + " · " + d.Name, Theme.Ui, new Point(e.Bounds.X + 14, e.Bounds.Y + 7), Theme.Txt);
            using (var dot = new SolidBrush(d.DeployExists ? Theme.Dim : Theme.Warn)) g.FillEllipse(dot, e.Bounds.Right - 22, e.Bounds.Y + 11, 8, 8);
            GitState gs;
            string line2;
            Color c2 = Theme.Dim;
            if (_git.TryGetValue(d.Code, out gs)) { line2 = gs.Ok ? gs.Sha + " " + gs.Branch : gs.Error; if (!gs.Ok) c2 = Theme.Bad; }
            else line2 = "…";
            var pt = new Point(e.Bounds.X + 14, e.Bounds.Y + 26);
            TextRenderer.DrawText(g, line2, Theme.Mono, pt, c2);
            if (gs != null && gs.Ok && gs.Dirty)
            {
                var w = TextRenderer.MeasureText(g, line2 + " ", Theme.Mono, Size.Empty, TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(g, "+dirty", Theme.Mono, new Point(pt.X + w, pt.Y), Theme.Warn);
            }
        }

        Control BuildMain()
        {
            var main = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };
            var strip = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 4, 0, 0), BackColor = Theme.Bg, WrapContents = false };
            _log = new TextBox
            {
                Dock = DockStyle.Bottom, Height = 150, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = false,
                BackColor = Theme.LogBg, ForeColor = ColorTranslator.FromHtml("#aeb6c2"), BorderStyle = BorderStyle.None, Font = Theme.Mono,
            };
            var logLine = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.Line };
            var stripLine = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.Line };

            AddPage(strip, content, "Push", BuildPushPage());
            AddPage(strip, content, "Check", Placeholder("Check", "Reads the latest test world save and compares tags, Custom Data and GPS entries with what each test expects, then writes the result as a git note on the commit."));
            AddPage(strip, content, "Unit", Placeholder("Unit", "Runs offline tests against the script code, using the game DLLs from your Space Engineers install folder."));
            AddPage(strip, content, "History", Placeholder("History", "Results per commit, read from the git notes under refs/notes/tests."));
            SelectTab(0);

            main.Controls.Add(content); main.Controls.Add(stripLine); main.Controls.Add(strip); main.Controls.Add(logLine); main.Controls.Add(_log);
            return main;
        }

        void AddPage(FlowLayoutPanel strip, Panel content, string name, Control page)
        {
            int idx = _tabs.Count;
            var b = new Button { Text = name, FlatStyle = FlatStyle.Flat, AutoSize = true, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 0, 4, 0), Cursor = Cursors.Hand, BackColor = Theme.Bg };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (o, e) => SelectTab(idx);
            strip.Controls.Add(b);
            _tabs.Add(b);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            content.Controls.Add(page);
            _pages.Add(page);
        }

        void SelectTab(int idx)
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                _tabs[i].ForeColor = i == idx ? Theme.Txt : Theme.Dim;
                _tabs[i].BackColor = i == idx ? Theme.Sel : Theme.Bg;
                _pages[i].Visible = i == idx;
            }
        }

        static Control Placeholder(string name, string what)
        {
            var p = new Panel();
            var l = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Dim, Font = new Font("Segoe UI", 10.5f),
                Text = name + " is coming in the next stage.\n\n" + what,
            };
            p.Controls.Add(l);
            return p;
        }

        Control BuildPushPage()
        {
            var page = new Panel();
            var card = new Panel { Dock = DockStyle.Top, Height = 124, BackColor = Theme.Panel, Padding = new Padding(12, 10, 12, 8) };
            var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
            _lblTitle = Theme.Label("", Theme.Txt, Theme.UiBold); _lblTitle.Margin = new Padding(0, 4, 14, 0);
            _lblChars = Theme.Label("", Theme.Txt, Theme.Mono);
            _lblStamp = Theme.Label("", Theme.Txt, Theme.Mono);
            _lblTree = Theme.Label("");
            row1.Controls.AddRange(new Control[] { _lblTitle, _lblChars, _lblStamp, _lblTree });

            var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
            _btnPushAll = Theme.Button("Push to all blueprints", true);
            _btnPushAll.Click += (o, e) => PushInteractive(null);
            _chkCd = new CheckBox { Text = "Clear this script's Custom Data (from setest.json)", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 6, 18, 0) };
            _chkCd.CheckedChanged += (o, e) => SyncWatcherCd();
            _chkWipe = new CheckBox { Text = "Wipe ALL Custom Data (every block, every script)", AutoSize = true, ForeColor = Theme.Warn, Margin = new Padding(0, 6, 10, 0) };
            _chkWipe.CheckedChanged += (o, e) => { if (_chkWipe.Checked) _chkCd.Checked = true; };
            // always on, shown so it's clear what a push does
            var chkBackup = Theme.Label("✓ Back up first", Theme.Dim);
            var chkB5 = Theme.Label("✓ Delete bp.sbcB5", Theme.Dim);
            var tip = new ToolTip();
            tip.SetToolTip(chkBackup, "Always on: every push copies bp.sbc and bp.sbcB5 to the backup folder first.");
            tip.SetToolTip(chkB5, "Always on: the game rebuilds bp.sbcB5 from bp.sbc. A stale one would load the old script.");
            _btnOther = Theme.Button("Other blueprint…");
            tip.SetToolTip(_btnOther, "Push to any blueprint, not only TEST-<code>-* ones. A backup is made first.");
            _btnOther.Click += (o, e) => PushOther();
            _btnRefresh = Theme.Button("Refresh");
            _btnRefresh.Click += (o, e) => RefreshAll();
            row2.Controls.AddRange(new Control[] { _btnPushAll, _btnOther, _btnRefresh, chkBackup, chkB5 });
            var row3 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, WrapContents = false };
            row3.Controls.AddRange(new Control[] { _chkCd, _chkWipe });
            tip.SetToolTip(_chkCd, "Removes only the INI sections listed in this script's setest.json, from every block. Other scripts' sections stay untouched.\nIf the manifest says the script owns its whole PB Custom Data, the target block is emptied instead.");
            tip.SetToolTip(_chkWipe, "Empties the Custom Data of EVERY block in the blueprint, including other scripts' settings. Applies to the next push only; the watcher never does this.");
            card.Controls.Add(row3); card.Controls.Add(row2); card.Controls.Add(row1);

            _grid = new DataGridView { Dock = DockStyle.Fill };
            Theme.StyleGrid(_grid);
            _grid.Columns.Add("bp", "Blueprint");
            _grid.Columns.Add("block", "Block");
            _grid.Columns.Add("grid", "Grid");
            _grid.Columns.Add("script", "Script in block");
            _grid.Columns.Add("cd", "Custom Data");
            _grid.Columns.Add("time", "Last saved");
            var btnCol = new DataGridViewButtonColumn { Name = "act", HeaderText = "", FlatStyle = FlatStyle.Flat };
            btnCol.DefaultCellStyle.BackColor = Theme.Btn; btnCol.DefaultCellStyle.ForeColor = Theme.Txt;
            btnCol.DefaultCellStyle.SelectionBackColor = Theme.Acc; btnCol.DefaultCellStyle.SelectionForeColor = Theme.Bg;
            _grid.Columns.Add(btnCol);
            _grid.Columns["bp"].FillWeight = 140; _grid.Columns["block"].FillWeight = 130; _grid.Columns["grid"].FillWeight = 100;
            _grid.Columns["script"].FillWeight = 170; _grid.Columns["cd"].FillWeight = 70; _grid.Columns["time"].FillWeight = 70; btnCol.FillWeight = 60;
            foreach (var c in new[] { "bp", "block", "script" }) _grid.Columns[c].DefaultCellStyle.Font = Theme.Mono;
            _grid.CellContentClick += (o, e) =>
            {
                if (e.RowIndex < 0 || _grid.Columns[e.ColumnIndex].Name != "act") return;
                PushInteractive((string)_grid.Rows[e.RowIndex].Tag);
            };

            _note = new Label { Dock = DockStyle.Bottom, Height = 40, ForeColor = Theme.Dim, Padding = new Padding(0, 8, 0, 0) };
            var gap = new Panel { Dock = DockStyle.Top, Height = 12 };
            page.Controls.Add(_grid); page.Controls.Add(gap); page.Controls.Add(card); page.Controls.Add(_note);
            return page;
        }

        // ---------------- behaviour ----------------

        void AppendLog(string lvl, string line)
        {
            if (_log.TextLength > 200000) _log.Text = _log.Text.Substring(100000);
            var shortLine = line.Length > 11 ? line.Substring(11) : line; // drop the date, keep the time
            _log.AppendText(shortLine + Environment.NewLine);
        }

        void RefreshAll()
        {
            if (_scripts.SelectedIndex < 0 && _scripts.Items.Count > 0) _scripts.SelectedIndex = 0;
            Task.Run(() =>
            {
                foreach (var d in S.Projects)
                {
                    var g = Git.Get(d.RepoPath, S.GitExe);
                    lock (_git) _git[d.Code] = g;
                }
            }).ContinueWith(t => { if (!IsDisposed) { _scripts.Invalidate(); RefreshPush(); } }, TaskScheduler.FromCurrentSynchronizationContext());
            RefreshPush();
        }

        void RefreshPush()
        {
            var d = Current;
            if (d == null) return;
            GitState gs;
            lock (_git) _git.TryGetValue(d.Code, out gs);
            _lblTitle.Text = d.Name;
            _btnPushAll.Text = "Push to all " + d.Code + " blueprints";
            if (d.DeployExists)
            {
                try
                {
                    var chars = Pusher.Normalize(File.ReadAllText(d.DeployPath)).Length;
                    _lblChars.Text = "script.cs " + chars.ToString("N0") + " chars";
                    _lblChars.ForeColor = chars > S.MaxScriptChars ? Theme.Bad : Theme.Txt;
                }
                catch (Exception ex) { _lblChars.Text = ex.Message; _lblChars.ForeColor = Theme.Bad; }
            }
            else { _lblChars.Text = "no deploy yet"; _lblChars.ForeColor = Theme.Warn; }
            _lblStamp.Text = gs == null ? "stamp …" : "stamp " + gs.Stamp(d.Code);
            _lblTree.Text = gs == null ? "" : !gs.Ok ? gs.Error : gs.Dirty ? "uncommitted changes" : "clean tree";
            _lblTree.ForeColor = gs == null || !gs.Ok ? Theme.Bad : gs.Dirty ? Theme.Warn : Theme.Ok;
            _note.Text = "Lists blueprints named " + S.TestPrefix + d.Code + "-*. Backups go to " + P.BackupRoot + "\\<name>\\<time>\\.\nA blueprint with no " + d.PbTag + " block shows a picker on first push; each chosen block is tagged. Shift/Ctrl select several.";

            _grid.Rows.Clear();
            var dirs = P.TestBlueprintDirs(d.Code);
            if (dirs.Count == 0)
            {
                int i = _grid.Rows.Add("(none yet)", "", "", "Save a test ship in game as " + S.TestPrefix + d.Code + "-<name>, or use Other blueprint…", "", "", "");
                _grid.Rows[i].DefaultCellStyle.ForeColor = Theme.Dim;
                _grid.Rows[i].Cells["act"] = new DataGridViewTextBoxCell();
                return;
            }
            foreach (var dir in dirs)
            {
                BlueprintFile bp;
                try { bp = BlueprintFile.Load(dir); }
                catch (Exception ex)
                {
                    int i = _grid.Rows.Add(Path.GetFileName(dir), "unreadable", "", ex.Message, "", "", "");
                    _grid.Rows[i].DefaultCellStyle.ForeColor = Theme.Bad;
                    continue;
                }
                var time = File.GetLastWriteTime(bp.SbcPath);
                var timeText = time.Date == DateTime.Today ? time.ToString("HH:mm") : time.ToString("dd MMM HH:mm");
                var tagged = bp.Pbs.Where(b => b.HasTag(d.PbTag)).ToList();
                if (tagged.Count == 0)
                {
                    int i = _grid.Rows.Add(bp.Name, "no " + d.PbTag + " block", bp.Pbs.Count + " PB(s)", "", "", timeText, "Pick & push");
                    _grid.Rows[i].Tag = dir;
                    _grid.Rows[i].Cells["block"].Style.ForeColor = Theme.Warn;
                    continue;
                }
                foreach (var b in tagged)
                {
                    string state; Color c;
                    if (b.StampCode == null) { state = b.ScriptSummary; c = Theme.Dim; }
                    else if (b.StampCode != d.Code.ToUpperInvariant()) { state = b.StampText + "  ⚠ other script"; c = Theme.Bad; }
                    else if (gs != null && gs.Ok && b.StampSha == gs.Sha) { state = b.StampSha + " ✓ current" + (b.StampText.EndsWith("+dirty") ? " (+dirty)" : ""); c = Theme.Ok; }
                    else { state = b.StampSha + " ⚠ behind"; c = Theme.Warn; }
                    var secs = IniSections.SectionNames(b.CustomData);
                    int mine = secs.Count(x => d.Owns(x)), other = secs.Count - mine;
                    var cdText = b.CustomData.Length == 0 ? "empty" : secs.Count == 0 ? b.CustomData.Length.ToString("N0") + " chars (no INI)" : mine + " yours, " + other + " other";
                    int i = _grid.Rows.Add(bp.Name, b.DisplayName, b.Grid, state, cdText, timeText, "Push");
                    _grid.Rows[i].Tag = dir;
                    _grid.Rows[i].Cells["script"].Style.ForeColor = c;
                }
            }
        }

        CustomDataMode CdMode { get { return _chkWipe.Checked ? CustomDataMode.WipeAll : _chkCd.Checked ? CustomDataMode.Manifest : CustomDataMode.None; } }
        /// <summary>The watcher only ever clears the script's own sections, never everything.</summary>
        CustomDataMode WatcherCd { get { return _chkCd.Checked ? CustomDataMode.Manifest : CustomDataMode.None; } }

        void SyncWatcherCd() { if (_watcher != null) { _watcher.CustomData = WatcherCd; Log.Info("Watcher Custom Data: " + WatcherCd.ToString().ToLowerInvariant()); } }

        void ReloadList(Project select = null)
        {
            var sel = select ?? (_scripts.SelectedItem as Project);
            var code = sel == null ? null : sel.Code;
            _scripts.Items.Clear();
            foreach (var d in S.Projects) _scripts.Items.Add(d);
            if (_scripts.Items.Count > 0)
            {
                int idx = code == null ? 0 : S.Projects.FindIndex(x => x.Code == code);
                _scripts.SelectedIndex = idx < 0 ? 0 : idx;
            }
        }

        void AddProject()
        {
            using (var fb = new FolderBrowserDialog { Description = "Pick the MDK project folder (the one with the .csproj)", ShowNewFolderButton = false })
            {
                var repos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos");
                if (Directory.Exists(repos)) fb.SelectedPath = repos;
                if (fb.ShowDialog(this) != DialogResult.OK) return;
                var folder = fb.SelectedPath;
                var mp = Path.Combine(folder, "setest.json");
                if (!File.Exists(mp))
                {
                    if (Manifest.FindCsproj(folder) == null &&
                        MessageBox.Show(this, "There is no .csproj in this folder. MDK projects keep setest.json next to the .csproj.\n\nUse this folder anyway?", "No .csproj here", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return;
                    using (var f = new NewProjectForm(folder, S))
                    {
                        if (f.ShowDialog(this) != DialogResult.OK) return;
                        try { f.Result.Save(mp); Log.Info("Wrote " + mp + " (not committed)"); }
                        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not write setest.json", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                    }
                }
                string err;
                var p = S.AddProject(folder, out err);
                if (p == null) { MessageBox.Show(this, err, "Add project", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                ReloadList(p);
                RestartWatcherIfOn();
                RefreshAll();
            }
        }

        void CloseProject()
        {
            var d = Current;
            if (d == null) return;
            if (MessageBox.Show(this, "Close " + d.Code + " · " + d.Name + "?\n\nIt is only removed from this list. No files, blueprints or backups are deleted, and its setest.json stays in the project folder.", "Close project", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            S.RemoveProject(d.Code);
            ReloadList();
            RestartWatcherIfOn();
            RefreshAll();
        }

        void RestartWatcherIfOn() { if (_watch.Checked) { _watch.Checked = false; _watch.Checked = true; } }

        void PushInteractive(string dir)
        {
            var d = Current;
            if (d == null) return;
            if (dir == null && P.TestBlueprintDirs(d.Code).Count == 0)
            {
                MessageBox.Show(this, "No blueprints named " + S.TestPrefix + d.Code + "-* in\n" + P.BlueprintsDir + "\n\nSave a test ship in game with a name like " + S.TestPrefix + d.Code + "-Dock, or use \"Other blueprint…\".", "Nothing to push to", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (CdMode == CustomDataMode.WipeAll &&
                MessageBox.Show(this, "This empties the Custom Data of EVERY block in the blueprint(s), including other scripts' settings and GPS libraries.\n\nTo remove only " + d.Code + "'s own sections, untick \"Wipe ALL\" and keep \"Clear this script's Custom Data\".\n\nWipe everything?", "Wipe ALL Custom Data?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            var mode = CdMode;
            Cursor = Cursors.WaitCursor;
            try
            {
                var res = P.Push(new PushOptions { Code = d.Code, Blueprint = dir, CustomData = mode }, new GuiDecider(this));
                var failed = res.Where(r => r.Status == PushStatus.Failed).ToList();
                if (failed.Count > 0) MessageBox.Show(this, string.Join("\n\n", failed.Select(r => r.Blueprint + ": " + r.Message)), "Push failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                Log.Error(ex.Message);
                MessageBox.Show(this, ex.Message, "Push", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { Cursor = Cursors.Default; if (mode == CustomDataMode.WipeAll) _chkWipe.Checked = false; RefreshPush(); }
        }

        void PushOther()
        {
            var d = Current;
            if (d == null) return;
            using (var f = new BlueprintChooser(_index, S.Projects, P, d.Code, S.TestPrefix))
            {
                var dr = f.ShowDialog(this);
                if (dr == DialogResult.Yes && f.CopiedDir != null)
                {
                    OfferTagAndPush(f.CopiedDir, f.CopiedProject ?? d);
                    if (_index != null) _index.RefreshAsync();
                    RefreshAll();
                    return;
                }
                if (dr != DialogResult.OK || f.Selected == null) return;
                var name = f.Selected;
                if (!name.StartsWith(S.TestPrefix, StringComparison.OrdinalIgnoreCase) &&
                    MessageBox.Show(this, "\"" + name + "\" is not a " + S.TestPrefix + " blueprint.\nPush " + d.Code + " into it anyway? A backup is made first.", "Push to a regular blueprint?", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                PushInteractive(Path.Combine(P.BlueprintsDir, name));
            }
        }

        /// <summary>After a TEST- copy is made, let Daniel pick the programmable blocks to tag and push into, or skip.</summary>
        void OfferTagAndPush(string dir, Project proj)
        {
            if (proj == null) return;
            BlueprintFile bp;
            try { bp = BlueprintFile.Load(dir); }
            catch (Exception ex) { MessageBox.Show(this, "The copy was created (" + dir + ") but could not be opened:\n" + ex.Message, "Make test copy", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (bp.Pbs.Count == 0)
            {
                MessageBox.Show(this, "Created " + bp.Name + ".\nThis blueprint has no programmable blocks, so there is nothing to tag or push.", "Make test copy", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<PbBlock> picked;
            using (var f = new PickerForm("Tag and push " + proj.PbTag + " in " + bp.Name,
                "A test copy was created as " + bp.Name + ". Pick the programmable blocks that should run " + proj.Code + ": each gets ' " + proj.PbTag + "' added to its name, then the script is pushed.\nShift-click a range, Ctrl-click to add or remove, Ctrl+A for all. Skip leaves the copy as it is.",
                bp.Pbs, "Tag and push", "Skip"))
            {
                if (f.ShowDialog(this) != DialogResult.OK || f.Selected.Count == 0) { Log.Info(bp.Name + ": copy ready, push skipped"); return; }
                picked = f.Selected;
            }
            var indices = picked.Select(b => b.Index).ToList();
            Cursor = Cursors.WaitCursor;
            try
            {
                var res = P.Push(new PushOptions { Code = proj.Code, Blueprint = dir, CustomData = CdMode, PickIndices = indices }, new GuiDecider(this));
                var failed = res.Where(r => r.Status == PushStatus.Failed).ToList();
                if (failed.Count > 0) MessageBox.Show(this, string.Join("\n\n", failed.Select(r => r.Blueprint + ": " + r.Message)), "Push failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                Log.Error(ex.Message);
                MessageBox.Show(this, ex.Message, "Push", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { Cursor = Cursors.Default; }
        }

        void ToggleWatcher()
        {
            if (_watch.Checked)
            {
                try
                {
                    _watcher = new DeployWatcher(S, P) { CustomData = WatcherCd };
                    _watcher.Pushed += (code, res) => { try { BeginInvoke((Action)RefreshPush); } catch { } };
                    _watcher.Start();
                    _watch.Text = "●  Watcher on"; _watch.ForeColor = Theme.Ok;
                }
                catch (Exception ex)
                {
                    Log.Error(ex.Message);
                    _watcher = null;
                    _watch.Checked = false;
                }
            }
            else
            {
                if (_watcher != null) { _watcher.Stop(); _watcher = null; }
                _watch.Text = "●  Watcher off"; _watch.ForeColor = Theme.Dim;
            }
        }
    }
}
