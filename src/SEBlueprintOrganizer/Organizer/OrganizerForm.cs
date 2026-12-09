using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>SE Blueprint Organizer main window: Library (scripts, folders, families, script view with bulk update),
    /// blueprint details, Duplicates, History and Publish. The push and watch window is under Tools.</summary>
    partial class OrganizerForm : QuietForm
    {
        public const string AppTitle = "SE Blueprint Organizer";

        internal readonly AppSettings S;
        internal readonly Pusher P;
        internal BlueprintIndex Idx;
        internal HistoryStore H;
        internal ScriptUpdater Up;

        internal List<BpEntry> Entries = new List<BpEntry>();
        internal List<DupGroup> Dups = new List<DupGroup>();
        readonly Dictionary<string, string> _dupStatus = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, bool> _hasRecipe = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _latestStamp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // view state
        // one script filter or one folder (picking a folder clears the script, picking a script shows all folders)
        readonly LibraryView _view = new LibraryView();
        string _code { get { return _view.Code; } }       // first selected script, null = no script filter
        /// <summary>The ticked scripts, or null when none are ticked.</summary>
        List<string> CodeFilter() { return _view.Codes.Count == 0 ? null : _view.Codes.ToList(); }
        string _folder { get { return _view.Folder; } }   // null = everything, "" = only directly in local
        bool _syncing;             // true while the panels are refilled, so their events do not change the view
        string _search = "";
        readonly HashSet<string> _collapsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _unticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int _busy;

        // chrome
        Panel _content, _libPanel, _detailPanel, _dupPanel, _projPanel, _histPanel, _workPanel;
        FlowLayoutPanel _tabs;
        readonly Dictionary<string, Button> _tabButtons = new Dictionary<string, Button>();
        string _tab = "lib";
        SearchBox _searchBox;
        ToolStripStatusLabel _status, _statusRight;
        ToolStripButton _abortBtn;
        /// <summary>v12: the stop request of the batch that is running (delete, clear nested projections), null when none.</summary>
        internal BatchStop _batchStop;

        // library
        ListBox _scripts;
        TreeView _folders;
        Button _btnAddProject, _btnCloseProject, _btnClearScripts;
        CheckBox _b5Only;
        bool _b5Filter;
        RadioButton _matchAll, _matchAny;
        Label _scriptsHint;
        FlowLayoutPanel _wsButtons;
        DataGridView _grid;
        Label _libTitle, _libSub;
        FlowLayoutPanel _scriptBar;
        Button _btnUpdateAll;
        Panel _libHead;

        public OrganizerForm(AppSettings s)
        {
            S = s;
            P = new Pusher(s);
            Text = AppTitle;
            BackColor = Theme.Bg; ForeColor = Theme.Txt; Font = Theme.Ui;
            Size = new Size(1360, 840); MinimumSize = new Size(1000, 600);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildChrome();
            BuildLibrary();
            BuildDetail();
            BuildDuplicates();
            BuildProjections();
            BuildHistory();
            BuildPublish();
            ShowTab("lib");

            Load += (o, e) => Start();
            FormClosing += (o, e) =>
            {
                _loadTimer.Stop();
                if (Idx == null) return;
                Idx.Cancel();
                // let the index write what it has read so far (cache), but never hang the window
                var w = System.Diagnostics.Stopwatch.StartNew();
                while (Idx.IsRefreshing && w.ElapsedMilliseconds < 5000) System.Threading.Thread.Sleep(50);
            };
        }

        void Start()
        {
            H = P.History;
            H.FamilyOf = d => { var e = Idx == null ? null : Idx.Find(d); return e == null ? null : e.Family; };
            Up = new ScriptUpdater(S, H) { FamilyOf = H.FamilyOf };
            RefreshProjectInfo();
            LoadWorkshop();
            try
            {
                Idx = BlueprintIndex.LoadCache(AppPaths.IndexPath, P.BlueprintsDir);
                Idx.Done += st => { try { BeginInvoke((Action)(() => { if (!IsDisposed) LoadDone(st); })); } catch { } };
                Idx.Failed += ex => { try { BeginInvoke((Action)(() => { if (!IsDisposed) LoadFailed(ex); })); } catch { } };
                Reload();
                RefreshIndex();
            }
            catch (Exception ex) { LoadFailed(ex); }
        }

        /// <summary>recipe.json presence and the local build stamp per project (Start, Add project).</summary>
        void RefreshProjectInfo()
        {
            foreach (var p in S.Projects)
            {
                if (_hasRecipe.ContainsKey(p.Code) && _latestStamp.ContainsKey(p.Code)) continue;
                _hasRecipe[p.Code] = File.Exists(Recipes.PathFor(p));
                try
                {
                    var ps = P.Prepare(p.Code);
                    var m = ps == null || ps.Stamp == null ? null : PbBlock.StampRx.Match(ps.Stamp.Split('\n')[0]);
                    if (m != null && m.Success) _latestStamp[p.Code] = m.Groups["code"].Value.ToUpperInvariant() + " " + m.Groups["sha"].Value;
                } catch (Exception ex) { Log.Info("No local build for " + p.Code + ": " + ex.Message); }
            }
        }

        // ---------- loading the library (background, with progress) ----------

        Panel _banner, _bannerBar;
        Label _bannerText;
        LinkLabel _bannerRetry;
        readonly Timer _loadTimer = new Timer { Interval = 400 };
        int _shownCount = -1;
        DateTime _lastPartial = DateTime.MinValue;

        void BuildBanner()
        {
            _banner = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Theme.Panel, Visible = false };
            _bannerBar = new Panel { Dock = DockStyle.Bottom, Height = 3, BackColor = Theme.Acc, Width = 0 };
            var barHost = new Panel { Dock = DockStyle.Bottom, Height = 3, BackColor = Theme.Line };
            barHost.Controls.Add(_bannerBar);
            _bannerBar.Dock = DockStyle.Left;
            _bannerText = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(14, 0, 0, 0), ForeColor = Theme.Txt };
            _bannerRetry = new LinkLabel { Dock = DockStyle.Right, Width = 90, TextAlign = ContentAlignment.MiddleCenter, Text = "Retry", LinkColor = Theme.Acc, ActiveLinkColor = Theme.Acc, Visible = false };
            _bannerRetry.LinkClicked += (o, e) => RefreshIndex();
            _banner.Controls.Add(_bannerText);
            _banner.Controls.Add(_bannerRetry);
            _banner.Controls.Add(barHost);
            _loadTimer.Tick += (o, e) => LoadTick();
        }

        void ShowBanner(string text, Color color, double fraction = -1, bool retry = false)
        {
            _banner.Visible = true;
            _bannerText.Text = text; _bannerText.ForeColor = color;
            _bannerRetry.Visible = retry;
            _bannerBar.BackColor = color == Theme.Bad ? Theme.Bad : Theme.Acc;
            _bannerBar.Width = fraction < 0 ? 0 : (int)(_banner.Width * Math.Max(0, Math.Min(1, fraction)));
        }

        static string Clock(TimeSpan t) { return (int)t.TotalMinutes + ":" + t.Seconds.ToString("00"); }

        void LoadTick()
        {
            if (Idx == null || !Idx.IsRefreshing) { _loadTimer.Stop(); return; }
            var tot = Idx.ProgressTotal; var done = Idx.ProgressDone;
            var el = DateTime.Now - Idx.ProgressStarted;
            string text;
            if (tot == 0) text = "Scanning folders under " + P.BlueprintsDir + "…  " + Clock(el);
            else if (Idx.ProgressPhase == "Reading notes files") text = "Reading notes files of " + tot + " blueprints…  " + Clock(el);
            else
            {
                text = "Loading library: " + done.ToString("N0") + " of " + tot.ToString("N0") + " blueprints" + (Idx.ProgressReused > 0 ? " (" + Idx.ProgressReused.ToString("N0") + " from cache)" : "") + "  ·  " + Clock(el) +
                       (Entries.Count == 0 && done < tot ? "  ·  the list fills in as blueprints are read" : "");
            }
            ShowBanner(text, Theme.Txt, tot == 0 ? 0 : done / (double)tot);
            SetStatus(text);
            // fill the list in while it loads, at most every 2.5 s and only when something new arrived
            if (Idx.Entries.Count != _shownCount && (DateTime.Now - _lastPartial).TotalMilliseconds > 2500)
            {
                _lastPartial = DateTime.Now;
                try { Reload(); } catch (Exception ex) { Log.Error("Partial reload: " + ex); }
            }
        }

        void LoadDone(IndexStats st)
        {
            _loadTimer.Stop();
            Reload();
            var msg = "Library indexed: " + st;
            SetStatus(msg);
            if (st.Total == 0) ShowBanner("No blueprints found under " + P.BlueprintsDir + " (a blueprint is a folder with a bp.sbc).", Theme.Warn, -1, true);
            else if (st.Errors > 0) ShowBanner(Plural.N(st.Errors, "blueprint") + " could not be read; they are listed with ERROR in the Status column.  " + st, Theme.Warn, -1, false);
            else _banner.Visible = false;
        }

        void LoadFailed(Exception ex)
        {
            _loadTimer.Stop();
            Log.Error("Library load failed: " + ex);
            SetStatus("Could not load the library: " + ex.Message);
            ShowBanner("Could not load the library from " + P.BlueprintsDir + ": " + ex.Message, Theme.Bad, 0, true);
            if (Entries.Count == 0) Reload();
        }

        internal void RefreshIndex()
        {
            if (Idx == null) return;
            if (Idx.IsRefreshing) return;
            SetStatus("Indexing " + P.BlueprintsDir + "…");
            if (Entries.Count == 0) ShowBanner("Scanning folders under " + P.BlueprintsDir + "…", Theme.Txt, 0);
            _lastPartial = DateTime.Now;
            _loadTimer.Start();
            Idx.RefreshAsync();
        }

        // ---------- chrome ----------

        class DarkColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected { get { return Theme.Sel; } }
            public override Color MenuItemBorder { get { return Theme.BtnLine; } }
            public override Color MenuBorder { get { return Theme.Line; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Sel; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Sel; } }
            public override Color MenuItemPressedGradientBegin { get { return Theme.Panel; } }
            public override Color MenuItemPressedGradientEnd { get { return Theme.Panel; } }
            public override Color MenuStripGradientBegin { get { return Theme.Side; } }
            public override Color MenuStripGradientEnd { get { return Theme.Side; } }
            public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
            public override Color SeparatorDark { get { return Theme.Line; } }
            public override Color SeparatorLight { get { return Theme.Line; } }
            public override Color StatusStripGradientBegin { get { return Theme.Side; } }
            public override Color StatusStripGradientEnd { get { return Theme.Side; } }
        }

        ToolStripMenuItem Item(string text, Action a, Keys keys = Keys.None)
        {
            var i = new ToolStripMenuItem(text) { ForeColor = Theme.Txt, ShortcutKeys = keys };
            i.Click += (o, e) => a();
            return i;
        }

        void BuildChrome()
        {
            var menu = new MenuStrip { BackColor = Theme.Side, ForeColor = Theme.Txt, Renderer = new ToolStripProfessionalRenderer(new DarkColors()) };
            var file = new ToolStripMenuItem("File") { ForeColor = Theme.Txt };
            file.DropDownItems.Add(Item("Refresh library", RefreshIndex, Keys.F5));
            file.DropDownItems.Add(Item("Open local blueprints folder", () => OpenFolder(P.BlueprintsDir)));
            file.DropDownItems.Add(Item("Open .history folder", () => OpenFolder(H == null ? null : H.Root)));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("Exit", Close));
            var tools = new ToolStripMenuItem("Tools") { ForeColor = Theme.Txt };
            tools.DropDownItems.Add(Item("Push and watch window…", () => new MainForm(S).Show()));
            var showHidden = Item("Show hidden Workshop scripts", ShowHiddenWorkshop);
            tools.DropDownOpening += (o, e) =>
            {
                var n = S.HiddenWorkshop == null ? 0 : S.HiddenWorkshop.Count;
                showHidden.Text = n == 0 ? "Show hidden Workshop scripts" : "Show hidden Workshop scripts (" + n + ")";
                showHidden.Enabled = n > 0;
            };
            tools.DropDownItems.Add(showHidden);
            tools.DropDownItems.Add(Item("Open settings.json", () => { try { Process.Start("notepad.exe", "\"" + Program.SettingsPath + "\""); } catch (Exception ex) { Error(ex); } }));
            tools.DropDownItems.Add(Item("Open log (bpo.log)", () => { try { Process.Start("notepad.exe", "\"" + AppPaths.LogPath + "\""); } catch (Exception ex) { Error(ex); } }));
            var help = new ToolStripMenuItem("Help") { ForeColor = Theme.Txt };
            help.DropDownItems.Add(Item("About", () => MessageBox.Show(this,
                AppTitle + "\nBuild " + GitInfo() + "\n\nLibrary: " + P.BlueprintsDir + "\nSnapshots: " + (H == null ? "" : H.Root + " (" + H.FormatText + ", keep " + H.KeepPerFamily + " per family)") +
                "\n\nCommand line: bpo help", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information)));
            menu.Items.Add(file); menu.Items.Add(tools); menu.Items.Add(help);

            var top = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Theme.Side, Padding = new Padding(10, 8, 10, 6) };
            _tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Side };
            foreach (var t in new[] { "lib|Library", "dup|Duplicates", "proj|Projections", "hist|History", "work|Publish" })
            {
                var parts = t.Split('|');
                var key = parts[0];
                var b = new Button { Text = parts[1], FlatStyle = FlatStyle.Flat, AutoSize = true, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 0, 4, 0), Cursor = Cursors.Hand, BackColor = Theme.Side, ForeColor = Theme.Dim };
                b.FlatAppearance.BorderSize = 0;
                b.Click += (o, e) => ShowTab(key);
                _tabButtons[key] = b;
                _tabs.Controls.Add(b);
            }
            top.Controls.Add(_tabs);

            var ss = new StatusStrip { BackColor = Theme.Side, ForeColor = Theme.Dim, Renderer = new ToolStripProfessionalRenderer(new DarkColors()), SizingGrip = false };
            _status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Dim };
            _statusRight = new ToolStripStatusLabel { ForeColor = Theme.Dim };
            _abortBtn = new ToolStripButton("Abort") { Visible = false, ForeColor = Theme.Bad, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Stop after the blueprint that is being worked on now. It finishes (snapshot first), the others are not started." };
            _abortBtn.Click += (o, e) => { if (_batchStop != null) { _batchStop.Request(); _abortBtn.Enabled = false; _abortBtn.Text = "Stopping…"; } };
            ss.Items.Add(_status); ss.Items.Add(_abortBtn); ss.Items.Add(_statusRight);

            _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            BuildBanner();
            Controls.Add(_content);
            Controls.Add(_banner);
            Controls.Add(top);
            Controls.Add(menu);
            Controls.Add(ss);
            MainMenuStrip = menu;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        /// <summary>Grey hint text for an ordinary text box (search boxes use SearchBox, which has its own).</summary>
        internal static void SetCue(TextBox t, string cue)
        {
            t.HandleCreated += (o, e) => { try { SendMessage(t.Handle, 0x1501, (IntPtr)1, cue); } catch { } };
        }

        static string GitInfo()
        {
            try { var v = typeof(OrganizerForm).Assembly.GetName().Version; return v.ToString(); } catch { return "?"; }
        }

        internal void ShowTab(string key)
        {
            _tab = key;
            foreach (var kv in _tabButtons)
            {
                var on = kv.Key == key;
                kv.Value.BackColor = on ? Theme.Sel : Theme.Side;
                kv.Value.ForeColor = on ? Theme.Acc : Theme.Dim;
            }
            _content.SuspendLayout();
            _content.Controls.Clear();
            var p = key == "lib" ? (_detailEntry != null ? _detailPanel : _libPanel) : key == "dup" ? _dupPanel : key == "proj" ? _projPanel : key == "hist" ? _histPanel : _workPanel;
            _content.Controls.Add(p);
            _content.ResumeLayout();
            if (key == "hist") LoadHistory();
            if (key == "dup") RebuildDups();
            if (key == "proj") RebuildProjections();
        }

        internal void SetStatus(string text) { if (_status != null) _status.Text = text; }

        internal void Error(Exception ex)
        {
            Log.Error(ex.ToString());
            SetStatus("Error: " + ex.Message);
            MessageBox.Show(this, ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        internal static void OpenFolder(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); } catch { }
        }

        /// <summary>Run work off the UI thread; done runs back on it.</summary>
        internal void Bg<T>(string what, Func<T> work, Action<T> done)
        {
            _busy++;
            UseWaitCursor = true;
            SetStatus(what + "…");
            Task.Run(() =>
            {
                T r = default(T); Exception err = null;
                try { r = work(); } catch (Exception ex) { err = ex; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _busy--; if (_busy <= 0) { _busy = 0; UseWaitCursor = false; }
                        if (IsDisposed) return;
                        if (err != null) { Error(err); return; }
                        try { done(r); } catch (Exception ex) { Error(ex); }
                    }));
                }
                catch { }
            });
        }

        internal void Progress(string text)
        {
            try { BeginInvoke((Action)(() => SetStatus(text))); } catch { }
        }

        // ---------- data ----------

        internal bool HasRecipe(string code) { bool b; return code != null && _hasRecipe.TryGetValue(code, out b) && b; }
        internal string LatestStamp(string code) { string s; return code != null && _latestStamp.TryGetValue(code, out s) ? s : null; }

        void Reload()
        {
            if (Idx == null) return;
            var snapshot = Idx.Entries;
            _shownCount = snapshot.Count;
            Entries = snapshot.Where(e => e != null).ToList();
            Library.AssignCodes(Entries, S.Projects);
            Dups = Duplicates.Find(Entries);
            FamPlace = FamilyResolver.Resolve(Entries, Dups);   // v11: one family resolution for the library table and the Duplicates tab
            Parts = SubgridParts.BestLinks(SubgridParts.Find(Entries));   // v12: blueprints that are only a subgrid / part of a fuller one
            SubgridParts.MarkDocked(Parts.Values, FamPlace);   // v12b: a part in a different family is "Docked in X"
            _dupStatus.Clear();
            foreach (var g in Dups)
                foreach (var m in g.Members)
                {
                    if (m.Baseline && !Parts.ContainsKey(m.E.Path ?? "")) { if (!_dupStatus.ContainsKey(m.E.Path)) _dupStatus[m.E.Path] = DupTicks.BaselineStatus(g); continue; }
                    PartLink pl;
                    if (Parts.TryGetValue(m.E.Path ?? "", out pl)) { _dupStatus[m.E.Path] = SubgridParts.StatusText(pl); continue; }
                    _dupStatus[m.E.Path] = g.Exact ? "Exact duplicate" : "Near duplicate";
                }
            foreach (var pl in Parts.Values) if (!_dupStatus.ContainsKey(pl.Part.Path)) _dupStatus[pl.Part.Path] = SubgridParts.StatusText(pl);
            _tabButtons["dup"].Text = Dups.Count == 0 ? "Duplicates" : "Duplicates (" + Dups.Sum(g => g.Members.Count(m => !m.Baseline && !Parts.ContainsKey(m.E.Path ?? ""))) + ")";
            var nested = ProjectionsLibrary.WithNested(Entries).Count;
            _tabButtons["proj"].Text = nested == 0 ? "Projections" : "Projections (" + nested + ")";
            if (_tab == "proj") RebuildProjections();
            _statusRight.Text = Entries.Count + " blueprints · " + Entries.Sum(e => e.Blocks).ToString("N0") + " blocks · " + (H == null ? "" : ".history " + H.FormatText);
            UpdateB5Count();
            RebuildSidebar();
            RebuildFolders();
            RebuildGrid();
            if (_detailEntry != null)
            {
                var again = Entries.FirstOrDefault(e => string.Equals(e.Path, _detailEntry.Path, StringComparison.OrdinalIgnoreCase));
                if (again == null) CloseDetail(); else if (!_detailDirty) ShowDetail(again);
            }
            if (_tab == "dup") RebuildDups();
        }

        /// <summary>v11: where each blueprint sits in the family grouping (its own family, or the family of the grid it matches).</summary>
        /// <summary>v12: part path -> the fuller blueprint it is only a subgrid / part of.</summary>
        internal Dictionary<string, PartLink> Parts = new Dictionary<string, PartLink>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, FamilyPlacement> FamPlace = new Dictionary<string, FamilyPlacement>(StringComparer.OrdinalIgnoreCase);
        internal string FamilyOf(BpEntry e) { return FamilyResolver.FamilyOf(FamPlace, e); }
        internal FamilyPlacement PlacementOf(BpEntry e) { FamilyPlacement p; return e != null && e.Path != null && FamPlace.TryGetValue(e.Path, out p) ? p : null; }
        internal string DupStatus(BpEntry e) { string s; return _dupStatus.TryGetValue(e.Path, out s) ? s : ""; }

        // ---------- library ----------

        class SideItem
        {
            public string Code, Title, Sub;
            /// <summary>A workshop script (no tick box: Find grids instead).</summary>
            public WorkshopScript Ws;
            public int Count;
            public bool Header = false;
            public override string ToString() { return Title; }
        }

        void BuildLibrary()
        {
            _libPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };

            // left: the Blueprints folder tree only
            var side = new Panel { Dock = DockStyle.Left, Width = 250, BackColor = Theme.Side, Padding = new Padding(8, 8, 8, 8) };
            var folderLabel = new Label { Text = "BLUEPRINTS", Dock = DockStyle.Top, Height = 24, ForeColor = Theme.Dim, Font = new Font("Segoe UI Semibold", 8f), TextAlign = ContentAlignment.BottomLeft };
            var folderHint = new Label { Text = "Click a folder to list it (clears the script filter).", Dock = DockStyle.Top, Height = 34, ForeColor = Theme.Dim, Font = new Font("Segoe UI", 8f) };
            _folders = new TreeView { Dock = DockStyle.Fill, BackColor = Theme.Side, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, HideSelection = false, FullRowSelect = true, ShowLines = false, ItemHeight = 22 };
            _folders.AccessibleName = "Blueprint folders";
            // v10: the blueprint search sits right above the folder tree, under the explanation text
            _searchBox = new SearchBox("Search name, family, tag, code, folder", "Search blueprints") { Dock = DockStyle.Fill };
            var searchTimer = new Timer { Interval = 250 };
            searchTimer.Tick += (o, e) => { searchTimer.Stop(); _search = _searchBox.Text.Trim(); if (_tab != "lib") ShowTab("lib"); RebuildGrid(); };
            _searchBox.TextChanged += (o, e) => { searchTimer.Stop(); searchTimer.Start(); };
            var searchHost = new Panel { Dock = DockStyle.Top, Height = 23 + 10, BackColor = Theme.Side, Padding = new Padding(0, 0, 0, 10) };
            searchHost.Controls.Add(_searchBox);
            _folders.AfterSelect += (o, e) => { if (!_syncing) SelectFolderNode(e.Node); };
            // a click on the node that is already selected does not raise AfterSelect: still navigate (it may be hidden behind a script filter)
            _folders.NodeMouseClick += (o, e) => { if (!_syncing && e.Button == MouseButtons.Left && e.Node == _folders.SelectedNode && e.X >= e.Node.Bounds.Left) SelectFolderNode(e.Node); };
            side.Controls.Add(_folders);
            side.Controls.Add(searchHost);
            side.Controls.Add(folderHint);
            side.Controls.Add(folderLabel);

            // right: scripts (projects) - tick one or more to filter, bulk update, add and close project
            var right = new Panel { Dock = DockStyle.Right, Width = 300, BackColor = Theme.Side, Padding = new Padding(8, 8, 8, 8) };
            var scriptsLabel = new Label { Text = "Select scripts to filter blueprints", Dock = DockStyle.Top, Height = 24, ForeColor = Theme.Dim, Font = new Font("Segoe UI Semibold", 8f), TextAlign = ContentAlignment.BottomLeft };
            var matchBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false, BackColor = Theme.Side, Padding = new Padding(0, 2, 0, 0) };
            _matchAll = new RadioButton { Text = "All of them", AutoSize = true, Checked = true, ForeColor = Theme.Txt, Margin = new Padding(0, 5, 6, 0), AccessibleName = "Match all selected scripts" };
            _matchAny = new RadioButton { Text = "Any", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 5, 8, 0), AccessibleName = "Match any selected script" };
            _btnClearScripts = Theme.Button("Clear");
            _btnClearScripts.Margin = new Padding(0); _btnClearScripts.AutoSize = false; _btnClearScripts.Size = new Size(60, 28);
            _btnClearScripts.AccessibleName = "Clear script filter";
            _matchAll.CheckedChanged += (o, e) => { if (_matchAll.Checked) SetMatchAll(true); };
            _matchAny.CheckedChanged += (o, e) => { if (_matchAny.Checked) SetMatchAll(false); };
            _btnClearScripts.Click += (o, e) => ClearScripts();
            matchBar.Controls.AddRange(new Control[] { _matchAll, _matchAny, _btnClearScripts });
            _scripts = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Side, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawVariable, IntegralHeight = false };
            _scripts.AccessibleName = "Scripts";
            _scripts.MeasureItem += (o, e) => { e.ItemHeight = ((SideItem)_scripts.Items[e.Index]).Header ? 26 : 42; };
            _scripts.DrawItem += DrawSideItem;
            // a click on a row only highlights it (the row is also the one Remove from list and Find blueprints act on);
            // only the check box itself switches the script on or off as a filter
            int boxDown = -1;
            _scripts.MouseDown += (o, e) =>
            {
                boxDown = -1;
                if (e.Button != MouseButtons.Left) return;
                var i = _scripts.IndexFromPoint(e.Location);
                if (i < 0) return;
                var it = _scripts.Items[i] as SideItem;
                if (it == null || it.Header) return;
                _scripts.SelectedIndex = i;
                if (e.Clicks == 1 && SideBoxHit(_scripts.GetItemRectangle(i)).Contains(e.Location)) boxDown = i;
            };
            _scripts.MouseUp += (o, e) =>
            {
                var i = boxDown; boxDown = -1;
                if (e.Button != MouseButtons.Left || i < 0 || i >= _scripts.Items.Count) return;
                if (_scripts.IndexFromPoint(e.Location) != i || !SideBoxHit(_scripts.GetItemRectangle(i)).Contains(e.Location)) return;
                var it = _scripts.Items[i] as SideItem;
                if (it == null || it.Header) return;
                // the list is rebuilt by the change, so it runs after this mouse event has finished
                BeginInvoke((Action)(() =>
                {
                    if (it.Code != null) ToggleScript(it.Code);
                    else if (it.Ws != null) ToggleWorkshopScript(it.Ws.Id);   // a workshop script filters by the links in the notes files
                }));
            };
            _scripts.MouseUp += (o, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                var i = _scripts.IndexFromPoint(e.Location);
                if (i < 0) return;
                var it = _scripts.Items[i] as SideItem;
                if (it == null || it.Header) return;
                _scripts.SelectedIndex = i;
                ScriptMenu(it, e.Location);
            };
            _scripts.MouseDoubleClick += (o, e) =>
            {
                var i = _scripts.IndexFromPoint(e.Location);
                var it = i < 0 ? null : _scripts.Items[i] as SideItem;
                if (it != null && it.Ws != null) FindGrids(it);
            };
            _scripts.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space) return;
                var it = _scripts.SelectedItem as SideItem;
                if (it != null && it.Code != null) { ToggleScript(it.Code); e.Handled = true; }
                else if (it != null && it.Ws != null) { ToggleWorkshopScript(it.Ws.Id); e.Handled = true; }
            };
            _scripts.SelectedIndexChanged += (o, e) => { if (!_syncing) UpdateCloseEnabled(); };
            var pbtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 6, 0, 0), WrapContents = false, BackColor = Theme.Side };
            _btnAddProject = Theme.Button("Add project…");
            _btnCloseProject = Theme.Button("Remove from list");
            _btnAddProject.Margin = _btnCloseProject.Margin = new Padding(0, 0, 6, 0);
            _btnAddProject.AccessibleName = "Add project"; _btnCloseProject.AccessibleName = "Remove from list";
            var ptip = new ToolTip();
            ptip.SetToolTip(_btnAddProject, "Open an MDK project folder (the one with the .csproj). Saved in settings.json.");
            ptip.SetToolTip(_btnCloseProject, "Remove the highlighted script (a project or a Workshop script) from this list. Nothing is deleted.");
            ptip.SetToolTip(_btnClearScripts, "Unselect every script and go back to browsing by folder.");
            ptip.SetToolTip(_matchAll, "Show only blueprints that carry every selected script.");
            ptip.SetToolTip(_matchAny, "Show blueprints that carry at least one selected script.");
            _btnAddProject.Click += (o, e) => AddProject();
            _btnCloseProject.Click += (o, e) => CloseProject();
            pbtns.Controls.Add(_btnAddProject); pbtns.Controls.Add(_btnCloseProject);
            var fbtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(0, 2, 0, 0), WrapContents = false, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Side };
            _btnFindGrids = Theme.Button("Find blueprints using it…");
            _btnFindGrids.Margin = new Padding(0, 0, 0, 4);
            _btnFindGrids.AccessibleName = "Find blueprints using the highlighted script";
            ptip.SetToolTip(_btnFindGrids, "Every PB in the library that runs the highlighted script, also untagged copies and older versions (matched by code), with the confidence. Then update all or some.");
            _btnFindGrids.Click += (o, e) => FindGrids(HighlightedScript());
            _btnFindAll = Theme.Button("Find blueprints for all Workshop scripts…");
            _btnFindAll.Margin = new Padding(0);
            _btnFindAll.AccessibleName = "Find blueprints for all Workshop scripts";
            ptip.SetToolTip(_btnFindAll, "One pass over every blueprint and every subscribed Workshop script (cached fingerprints). The results open in one window grouped by script, exact and likely matches selected, to record the links or update the scripts. Suggests cleaning up copies and nested projections first when there are any.");
            _btnFindAll.Click += (o, e) => FindAllWorkshop();
            fbtns.Controls.Add(_btnFindGrids); fbtns.Controls.Add(_btnFindAll);
            // list-level Workshop actions live here (under Add project), not in a script's right-click menu
            _wsButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(0, 6, 0, 0), WrapContents = false, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Side };
            _btnWsTitles = Theme.Button("Update titles from Workshop");
            _btnWsTitles.Margin = new Padding(0, 0, 0, 4); _btnWsTitles.AccessibleName = "Update titles from Workshop";
            ptip.SetToolTip(_btnWsTitles, "Ask the public Steam web API for the titles of all your Workshop scripts (only the item ids are sent). Saved in workshop-titles.json.");
            _btnWsTitles.Click += (o, e) => FetchWorkshopTitles();
            _btnWsRescan = Theme.Button("Rescan Workshop folder");
            _btnWsRescan.Margin = new Padding(0); _btnWsRescan.AccessibleName = "Rescan Workshop folder";
            ptip.SetToolTip(_btnWsRescan, "Read the Steam workshop folders again (read-only).");
            _btnWsRescan.Click += (o, e) => RescanWorkshop();
            _wsButtons.Controls.Add(_btnWsTitles); _wsButtons.Controls.Add(_btnWsRescan);
            _scriptsHint = new Label { Dock = DockStyle.Bottom, Height = 58, ForeColor = Theme.Dim, Font = new Font("Segoe UI", 8f), Text = "Select a script's check box to filter blueprints. A click on the row only highlights it. Right-click or double-click a script to find the blueprints that use it." };
            var filters = BuildScriptFilters();
            right.Controls.Add(_scripts);
            right.Controls.Add(matchBar);
            right.Controls.Add(filters[2]);
            right.Controls.Add(filters[1]);
            right.Controls.Add(filters[0]);
            right.Controls.Add(scriptsLabel);
            right.Controls.Add(_scriptsHint);   // v11: the hint sits ABOVE the find / Workshop buttons (docked later = further down)
            right.Controls.Add(fbtns);
            right.Controls.Add(_wsButtons);
            right.Controls.Add(pbtns);   // v10: added last = docked outermost = the bottom of the panel, under Rescan Workshop folder

            var main = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 10, 14, 6) };
            _libHead = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Theme.Bg };
            var head = _libHead;
            _libTitle = new Label { Text = "All blueprints", AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Txt, Location = new Point(0, 0) };
            _libSub = new Label { Text = "", AutoSize = true, ForeColor = Theme.Dim, Location = new Point(2, 28) };
            _scriptBar = new FlowLayoutPanel { Location = new Point(0, 50), AutoSize = true, WrapContents = false, BackColor = Theme.Bg };
            _btnUpdateAll = Theme.Button("Update all selected", true);
            _btnUpdateAll.Click += (o, e) => UpdateTicked();
            var bTick = Theme.Button("Select all"); bTick.Click += (o, e) => { _unticked.Clear(); RebuildGrid(); };
            var bUntick = Theme.Button("Select none"); bUntick.Click += (o, e) => { foreach (var x in VisibleEntries()) _unticked.Add(x.Path); RebuildGrid(); };
            var bStatic = Theme.Button("Static test selected"); bStatic.Click += (o, e) => StaticTicked();
            _scriptBar.Controls.AddRange(new Control[] { _btnUpdateAll, bTick, bUntick, bStatic, Theme.Label("Each selected blueprint gets its own snapshot, Custom Data merge and result.", Theme.Dim) });
            head.Controls.Add(_libTitle); head.Controls.Add(_libSub); head.Controls.Add(_scriptBar);
            var thumbs = new CheckBox { Text = "Thumbnails", AutoSize = true, ForeColor = Theme.Dim, Anchor = AnchorStyles.Top | AnchorStyles.Right, AccessibleName = "Thumbnails" };
            thumbs.Location = new Point(head.Width - 110, 4);
            thumbs.CheckedChanged += (o, e) => ToggleThumbs(thumbs.Checked);
            head.Controls.Add(thumbs);
            _thumbToggle = thumbs;
            _b5Only = new CheckBox { Text = "Missing or outdated .sbcB5", AutoSize = true, ForeColor = Theme.Dim, Anchor = AnchorStyles.Top | AnchorStyles.Right, AccessibleName = "Missing or outdated .sbcB5 only" };
            _b5Only.Location = new Point(head.Width - 260, 4);
            new ToolTip().SetToolTip(_b5Only, "bp.sbcB5 is the copy of bp.sbc that Space Engineers reads first for local blueprints. Shows only blueprints where it is missing (harmless: the game writes it the next time it loads the blueprint) or outdated, meaning older than bp.sbc (the game can then load the old content; delete it, with a snapshot first, and the game rebuilds it).");
            _b5Only.CheckedChanged += (o, e) => { _b5Filter = _b5Only.Checked; RebuildGrid(); };
            head.Controls.Add(_b5Only);

            _grid = new DataGridView();
            Theme.StyleGrid(_grid);
            _grid.Dock = DockStyle.Fill;
            _grid.MultiSelect = true;   // v10: Ctrl-click, Shift-range and Ctrl+A select several rows (the check box column is separate)
            _grid.AccessibleName = "Library grid";
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 30 });
            var nameCol = AddCol(_grid, "name", "Blueprint", 280, fill: true);
            nameCol.FillWeight = 160; nameCol.MinimumWidth = 230;   // family titles stay readable next to the Scripts panel
            AddCol(_grid, "folder", "Folder", 150);
            AddCol(_grid, "blocks", "Blocks", 70, DataGridViewContentAlignment.MiddleRight);
            AddCol(_grid, "scripts", "Scripts", 150);
            AddCol(_grid, "changed", "Changed", 120);
            AddCol(_grid, "status", "Status", 190);
            AddCol(_grid, "tags", "Tags", 160, fill: true);
            // thumbnails: last column (CreateCells fills columns by index) shown second; filled lazily in GridFormatting
            var thumbCol = new DataGridViewImageColumn { Name = "thumb", HeaderText = "", Width = 88, ImageLayout = DataGridViewImageCellLayout.Zoom, Visible = false, SortMode = DataGridViewColumnSortMode.NotSortable };
            thumbCol.DefaultCellStyle.NullValue = null;
            _grid.Columns.Add(thumbCol);
            thumbCol.DisplayIndex = 1;
            _grid.CellFormatting += GridFormatting;
            _grid.CellMouseClick += GridClick;
            _grid.CellDoubleClick += (o, e) => { var x = RowEntry(_grid, e.RowIndex); if (x != null) ShowDetail(x); };
            _grid.KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Enter) { var x = RowEntry(_grid, _grid.CurrentCell == null ? -1 : _grid.CurrentCell.RowIndex); if (x != null) { ShowDetail(x); e.Handled = true; } }
                if (e.KeyCode == Keys.Space && _code != null) { ToggleRow(_grid.CurrentCell == null ? -1 : _grid.CurrentCell.RowIndex); e.Handled = true; }
            };
            _grid.ContextMenuStrip = BuildRowMenu(PickedEntries);
            _grid.SelectionChanged += (o, e) => UpdateSelectionInfo();
            GridSort.Enable(_grid, r => r.Tag is FamRow);
            // right-click: a row that is not selected becomes the selection; a row inside the selection keeps it (the menu then acts on all of it)
            _grid.CellMouseDown += (o, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0 && !_grid.Rows[e.RowIndex].Selected) _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex]; };

            main.Controls.Add(_grid);
            main.Controls.Add(head);
            _libPanel.Controls.Add(main);
            _libPanel.Controls.Add(side);
            _libPanel.Controls.Add(right);
        }

        void SelectFolderNode(TreeNode node)
        {
            var f = node == null ? null : node.Tag as string;
            if (f == "*") f = null;
            if (_folder == f && _view.TickedCount == 0) return;
            _view.SelectFolder(f);   // a folder click always clears the script filter
            _unticked.Clear();
            _scripts.Invalidate();
            UpdateCloseEnabled();
            if (_detailEntry != null) CloseDetail();
            RebuildGrid();
        }

        void ToggleScript(string code) { _view.ToggleScript(code); ScriptFilterChanged(); }

        string WorkshopTitle(string id)
        {
            var w = _ws == null ? null : _ws.Scripts.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            return w != null && !string.IsNullOrWhiteSpace(w.Title) ? w.Title : "workshop " + id;
        }

        void ToggleWorkshopScript(string id) { _view.ToggleWorkshop(id); ScriptFilterChanged(); }

        void ClearScripts() { if (_view.TickedCount == 0) return; _view.ClearScript(); ScriptFilterChanged(); }

        void SetMatchAll(bool all)
        {
            if (_view.MatchAll == all) return;
            _view.MatchAll = all;
            if (_view.TickedCount > 1) ScriptFilterChanged(); else RebuildGrid();
        }

        /// <summary>The ticked scripts changed: refresh the list, the folder tree (a script filter lists all folders) and the grid.</summary>
        void ScriptFilterChanged()
        {
            _unticked.Clear();
            _scripts.Invalidate();
            SyncFolderTree();
            UpdateCloseEnabled();
            if (_detailEntry != null) CloseDetail();
            RebuildGrid();
        }

        void UpdateCloseEnabled()
        {
            var it = _scripts == null ? null : _scripts.SelectedItem as SideItem;
            if (_btnCloseProject != null) _btnCloseProject.Enabled = it != null && ((it.Code != null && S.Find(it.Code) != null) || it.Ws != null);   // v10: a Workshop script too
            if (_btnClearScripts != null) _btnClearScripts.Enabled = _view.TickedCount > 0;
            if (_btnFindGrids != null) _btnFindGrids.Enabled = it != null && !it.Header && (it.Code != null || it.Ws != null);
            UpdateWorkshopButtons();
        }

        /// <summary>The list-level Workshop buttons: shown unless the list is on Local only; enabled once the workshop scripts are loaded.</summary>
        void UpdateWorkshopButtons()
        {
            if (_btnFindAll == null || _wsButtons == null) return;
            var ws = ScriptsShow != "local";
            var loaded = _ws != null && _ws.Scripts.Count > 0;
            _wsButtons.Visible = ws;
            _btnFindAll.Visible = ws;
            _btnFindAll.Enabled = loaded;
            _btnWsTitles.Enabled = loaded;
            _btnWsRescan.Enabled = !_wsLoading;
            _btnFindAll.Parent.Height = ws ? 74 : 36;
        }

        void SyncFolderTree()
        {
            _syncing = true;
            try { var n = AllNodes(_folders.Nodes).FirstOrDefault(x => (string)x.Tag == (_folder ?? "*")); if (n != null) _folders.SelectedNode = n; }
            finally { _syncing = false; }
        }

        void HighlightScript(string code)
        {
            for (int i = 0; i < _scripts.Items.Count; i++) { var it = (SideItem)_scripts.Items[i]; if (!it.Header && it.Code == code) { _scripts.SelectedIndex = i; break; } }
        }

        void AddProject()
        {
            var added = ProjectActions.Add(this, S);
            if (added.Count == 0) return;
            foreach (var p in added) Log.Info("Added project " + p.Code + " (" + p.Folder + ")");
            RefreshProjectInfo();
            Reload();
            foreach (var p in added) _view.SetScript(p.Code, true);
            HighlightScript(added[0].Code);
            ScriptFilterChanged();
            SetStatus("Added " + string.Join(", ", added.Select(p => p.Code)));
        }

        void HighlightWorkshop(string id)
        {
            for (int i = 0; i < _scripts.Items.Count; i++) { var it = (SideItem)_scripts.Items[i]; if (!it.Header && it.Ws != null && it.Ws.Id == id) { _scripts.SelectedIndex = i; break; } }
        }

        /// <summary>v10: Remove from list for a Workshop script hides it in the Scripts panel (settings.json). Nothing is deleted or unlinked.</summary>
        void RemoveWorkshopScript(WorkshopScript w)
        {
            if (w == null) return;
            if (!ChoiceDialog.OkCancel(this, "Remove \"" + w.Title + "\" (workshop " + w.Id + ") from the list?\n\nIt is only hidden in this list. The Steam workshop folder, your blueprints and the links recorded in their notes files are not touched. Tools > Show hidden Workshop scripts brings it back.",
                "Remove from list", false, "Remove from list")) return;
            var wasFilter = _view.WorkshopIds.Contains(w.Id);
            if (wasFilter) _view.ToggleWorkshop(w.Id);
            S.HideWorkshop(w.Id);
            S.Save();
            Log.Info("Removed Workshop script " + w.Id + " from the list");
            RebuildSidebar();
            if (wasFilter) ScriptFilterChanged(); else UpdateCloseEnabled();
            SetStatus("Removed " + w.Title + " from the list (Tools > Show hidden Workshop scripts brings it back)");
        }

        void ShowHiddenWorkshop()
        {
            var n = S.ShowAllWorkshop();
            if (n == 0) return;
            S.Save();
            RebuildSidebar();
            SetStatus(Plural.N(n, "Workshop script") + " back in the list");
        }

        void CloseProject()
        {
            var it = _scripts.SelectedItem as SideItem;
            if (it != null && it.Ws != null) { RemoveWorkshopScript(it.Ws); return; }
            var p = it == null || it.Code == null ? null : S.Find(it.Code);
            if (p == null) { MessageBox.Show(this, "Click a script in the list on the right first (the highlighted one is the one removed).", "Remove from list", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (!ProjectActions.Close(this, S, p)) return;
            Log.Info("Removed project " + p.Code);
            _hasRecipe.Remove(p.Code); _latestStamp.Remove(p.Code);
            _view.SetScript(p.Code, false);
            Reload();
        }

        internal static DataGridViewTextBoxColumn AddCol(DataGridView g, string name, string header, int width, DataGridViewContentAlignment align = DataGridViewContentAlignment.MiddleLeft, bool fill = false)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            c.DefaultCellStyle.Alignment = align;
            if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 80; }
            g.Columns.Add(c);
            return c;
        }

        /// <summary>The check box of a scripts-panel row; only a click inside <see cref="SideBoxHit"/> toggles the filter.</summary>
        static Rectangle SideBox(Rectangle row) { return new Rectangle(row.X + 8, row.Y + 12, Checks.Size, Checks.Size); }
        static Rectangle SideBoxHit(Rectangle row) { var b = SideBox(row); b.Inflate(5, 5); return b; }

        void DrawSideItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var it = (SideItem)_scripts.Items[e.Index];
            var sel = (e.State & DrawItemState.Selected) != 0 && !it.Header && _scripts.Focused;
            using (var b = new SolidBrush(sel ? Theme.Sel : Theme.Side)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = e.Bounds;
            if (it.Header)
            {
                TextRenderer.DrawText(e.Graphics, it.Title, new Font("Segoe UI Semibold", 8f), new Point(r.X + 2, r.Y + 8), Theme.Dim);
                return;
            }
            var on = it.Code != null ? _view.IsSelected(it.Code) : it.Ws != null && _view.IsWorkshopSelected(it.Ws.Id);
            var hlOn = (e.State & DrawItemState.Selected) != 0;
            if (sel || (it.Ws != null && hlOn)) using (var b = new SolidBrush(Theme.Acc)) e.Graphics.FillRectangle(b, r.X, r.Y + 4, 3, r.Height - 8);
            if (it.Ws != null)
            {
                if (hlOn && !sel) using (var b = new SolidBrush(Theme.Sel)) e.Graphics.FillRectangle(b, r.X + 3, r.Y, r.Width - 3, r.Height);
                Checks.Draw(e.Graphics, SideBox(r), on ? System.Windows.Forms.CheckState.Checked : System.Windows.Forms.CheckState.Unchecked);
                var cw = it.Count > 0 ? TextRenderer.MeasureText(it.Count.ToString(), Theme.Ui).Width + 8 : 0;
                TextRenderer.DrawText(e.Graphics, it.Title, Theme.Ui, new Rectangle(r.X + 32, r.Y + 4, r.Width - 38 - cw, 18), on || hlOn ? Theme.Acc : Theme.Txt, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(e.Graphics, it.Sub ?? "", new Font("Segoe UI", 8f), new Rectangle(r.X + 32, r.Y + 22, r.Width - 38, 16), Theme.Dim, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (it.Count > 0) TextRenderer.DrawText(e.Graphics, it.Count.ToString(), Theme.Ui, new Point(r.Right - cw + 2, r.Y + 12), Theme.Dim);
                return;
            }
            Checks.Draw(e.Graphics, SideBox(r), on ? System.Windows.Forms.CheckState.Checked : System.Windows.Forms.CheckState.Unchecked);
            TextRenderer.DrawText(e.Graphics, it.Title, Theme.Ui, new Point(r.X + 32, r.Y + 4), on ? Theme.Acc : Theme.Txt);
            TextRenderer.DrawText(e.Graphics, it.Sub ?? "", new Font("Segoe UI", 8f), new Point(r.X + 32, r.Y + 22), it.Sub != null && it.Sub.StartsWith("no recipe") ? Theme.Warn : Theme.Dim);
            var count = it.Count.ToString();
            var sz = TextRenderer.MeasureText(count, Theme.Ui);
            TextRenderer.DrawText(e.Graphics, count, Theme.Ui, new Point(r.Right - sz.Width - 6, r.Y + 12), Theme.Dim);
        }

        void RebuildSidebar()
        {
            var hl = _scripts.SelectedItem as SideItem;
            var hlCode = hl == null ? null : hl.Code;
            var hlWs = hl == null || hl.Ws == null ? null : hl.Ws.Id;
            _syncing = true;
            try
            {
                _scripts.BeginUpdate();
                _scripts.Items.Clear();
                FillScriptItems();
                _scripts.EndUpdate();
                foreach (var c in _view.Codes.ToList()) if (S.Find(c) == null) _view.SetScript(c, false);   // a closed project cannot filter
                if (hlCode != null) HighlightScript(hlCode);
                else if (hlWs != null)
                    for (int i = 0; i < _scripts.Items.Count; i++) { var x = (SideItem)_scripts.Items[i]; if (x.Ws != null && x.Ws.Id == hlWs) { _scripts.SelectedIndex = i; break; } }
            }
            finally { _syncing = false; }
            UpdateCloseEnabled();
        }

        void RebuildFolders()
        {
            var keep = _folder;
            var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TreeNode n in AllNodes(_folders.Nodes)) if (n.IsExpanded) expanded.Add((string)n.Tag);
            List<string> folders;
            try { folders = LibraryScan.Folders(P.BlueprintsDir); } catch { folders = new List<string>(); }
            _folders.BeginUpdate();
            _folders.Nodes.Clear();
            var all = new TreeNode("All blueprints  (" + Entries.Count + ")") { Tag = "*" };
            var root = new TreeNode("local  (" + Entries.Count(e => LibraryScan.FolderOf(e.RelPath) == "") + " here)") { Tag = "" };
            _folders.Nodes.Add(all);
            _folders.Nodes.Add(root);
            var map = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase) { { "", root } };
            foreach (var f in folders)
            {
                if (f.Contains("/")) continue;   // top-level folders only; each lists everything inside it ("All blueprints" lists the lot)
                var parent = LibraryScan.FolderOf(f);
                TreeNode pn;
                if (!map.TryGetValue(parent, out pn)) pn = root;
                var count = Entries.Count(e => e.RelPath != null && e.RelPath.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase));
                var n = new TreeNode(f.Substring(f.LastIndexOf('/') + 1) + "  (" + count + ")") { Tag = f };
                pn.Nodes.Add(n);
                map[f] = n;
            }
            root.Expand();
            foreach (TreeNode n in AllNodes(_folders.Nodes)) if (expanded.Contains((string)n.Tag)) n.Expand();
            var sel = AllNodes(_folders.Nodes).FirstOrDefault(n => (string)n.Tag == (keep ?? "*"));
            // a selected subfolder (not shown in the tree): highlight its top-level folder, keep listing the subfolder
            var hl = sel;
            if (hl == null && keep != null) { var top = keep.Contains("/") ? keep.Substring(0, keep.IndexOf('/')) : keep; hl = AllNodes(_folders.Nodes).FirstOrDefault(n => (string)n.Tag == top); }
            _syncing = true;
            try { _folders.SelectedNode = hl ?? all; } finally { _syncing = false; }
            _folders.EndUpdate();
        }

        static IEnumerable<TreeNode> AllNodes(TreeNodeCollection nodes)
        {
            foreach (TreeNode n in nodes)
            {
                yield return n;
                foreach (var c in AllNodes(n.Nodes)) yield return c;
            }
        }

        internal IEnumerable<BpEntry> VisibleEntries()
        {
            var q = _view.Filter(Entries, _search);
            if (_b5Filter) q = q.Where(e => e.B5 == B5State.Missing || e.B5 == B5State.Stale);
            return q;
        }

        void UpdateB5Count()
        {
            if (_b5Only == null) return;
            int miss = Entries.Count(e => e.B5 == B5State.Missing), stale = Entries.Count(e => e.B5 == B5State.Stale);
            _b5Only.Text = "Missing or outdated .sbcB5 (" + miss + (stale > 0 ? " + " + stale + " outdated" : "") + ")";
            _b5Only.ForeColor = stale > 0 ? Theme.Warn : Theme.Dim;
        }

        static bool Has(string s, string t) { return s != null && s.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0; }

        class FamRow
        {
            public string Family;
            public List<BpEntry> Members;
        }

        void RebuildGrid()
        {
            if (_grid == null) return;
            var visible = VisibleEntries().ToList();
            var scriptView = _code != null;                     // local scripts selected: the Update column and bar show
            var wsView = _view.WorkshopIds.Count > 0;
            _grid.Columns["tick"].Visible = scriptView;
            _scriptBar.Visible = scriptView;
            HeadLayout.FitHead(_libHead);   // v10: one head rule for every tab (ButtonGap below the lowest control)

            if (wsView)
            {
                // ticked workshop scripts filter by the links in each blueprint's notes file, with the same all / any rule as local scripts
                var names = _view.Codes.ToList();
                names.AddRange(_view.WorkshopIds.Select(WorkshopTitle));
                _libTitle.Text = string.Join(_view.MatchAll ? "  +  " : "  or  ", names) + "  ·  " + Plural.N(visible.Count, "blueprint") + (names.Count == 1 ? " linked to it" : _view.MatchAll ? (visible.Count == 1 ? " carries all of them" : " carry all of them") : (visible.Count == 1 ? " carries any of them" : " carry any of them"));
                _libSub.Text = "Workshop scripts match the links recorded in each blueprint's notes file (bpo-notes.json)" + (_view.Codes.Count > 0 ? "  ·  local scripts match their PB tag or stamp" : "");
            }
            else if (scriptView)
            {
                var sel = _view.Codes.ToList();
                if (sel.Count == 1)
                {
                    var p = S.Find(_code);
                    _libTitle.Text = _code + (p != null ? "  " + p.Name : "") + "  ·  " + Plural.N(visible.Count, "blueprint") + (visible.Count == 1 ? " carries " : " carry ") + (p != null ? p.PbTag : _code);
                }
                else
                {
                    var tags = string.Join(", ", sel.Select(c => { var pr = S.Find(c); return pr != null ? pr.PbTag : c; }));
                    _libTitle.Text = string.Join(_view.MatchAll ? "  +  " : "  or  ", sel) + "  ·  " + Plural.N(visible.Count, "blueprint") + (visible.Count == 1 ? " carries " : " carry ") + (_view.MatchAll ? "all of " : "any of ") + tags;
                }
                var stamps = sel.Select(c => LatestStamp(c)).Where(x => x != null).ToList();
                var noRec = sel.Where(c => !HasRecipe(c)).ToList();
                _libSub.Text = (stamps.Count > 0 ? "Local build " + string.Join(" · ", stamps) : "No local build found") + "  ·  " +
                    (noRec.Count == 0 ? (sel.Count == 1 ? "recipe.json found" : "recipe.json found for all") : "no recipe.json" + (sel.Count > 1 ? " for " + string.Join(", ", noRec) : "") + ": recipe steps and INI defaults are skipped, not errors");
            }
            else
            {
                _libTitle.Text = _folder == null ? "All blueprints" : _folder == "" ? "local" : _folder;
                _libSub.Text = Plural.N(visible.Count, "blueprint") + " in " + Plural.N(visible.Select(FamilyOf).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "family", "families") + (_search.Length > 0 ? "  ·  search: " + _search : "") + "  ·  double-click for details";
            }

            _libSubBase = _libSub.Text;
            var first = _grid.FirstDisplayedScrollingRowIndex;
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            var fams = visible.GroupBy(FamilyOf, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
            var rows = new List<DataGridViewRow>();
            foreach (var f in fams)
            {
                var members = f.OrderByDescending(e => e.Canonical).ThenByDescending(e => e.SbcTicks).ToList();
                var fr = new FamRow { Family = f.Key, Members = members };
                var exact = members.Count(m => DupStatus(m) == "Exact duplicate");
                var near = members.Count(m => DupStatus(m).StartsWith("Near"));
                var noRecipe = members.SelectMany(m => m.Codes).Distinct(StringComparer.OrdinalIgnoreCase).Where(c => S.Find(c) != null && !HasRecipe(c)).ToList();
                var badges = new List<string>();
                if (exact > 0) badges.Add(exact + " exact");
                if (near > 0) badges.Add(near + " near");
                if (noRecipe.Count > 0) badges.Add("no recipe.json: " + string.Join(",", noRecipe));
                var noB5 = members.Count(m => m.B5 == B5State.Missing);
                var oldB5 = members.Count(m => m.B5 == B5State.Stale);
                if (noB5 > 0) badges.Add(noB5 + " missing .sbcB5");
                if (oldB5 > 0) badges.Add(oldB5 + " outdated .sbcB5");
                var collapsed = _collapsed.Contains(f.Key);
                var hr = new DataGridViewRow();
                hr.CreateCells(_grid, members.All(m => !_unticked.Contains(m.Path)),
                    (collapsed ? "▸ " : "▾ ") + f.Key + "   " + members.Count + (members.Count == 1 ? " version" : " versions") + (collapsed ? "  · collapsed" : ""),
                    "", members.Sum(m => m.Blocks).ToString("N0"), string.Join(", ", members.SelectMany(m => m.Codes).Distinct(StringComparer.OrdinalIgnoreCase)), "", string.Join(" · ", badges), "");
                hr.Tag = fr;
                rows.Add(hr);
                if (collapsed) continue;
                foreach (var e in members)
                {
                    var r = new DataGridViewRow();
                    r.CreateCells(_grid, !_unticked.Contains(e.Path),
                        "     " + (e.Canonical ? "★ " : "") + e.Name + (e.Error != null ? "  (unreadable)" : ""),
                        LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath),
                        e.Blocks.ToString("N0"),
                        ScriptsCell(e),
                        e.Changed.ToString("yyyy-MM-dd HH:mm"),
                        StatusCell(e),
                        e.TagsText);
                    r.Tag = e;
                    var pl = PlacementOf(e);
                    if (pl != null && pl.ByGrid) r.Cells[1].ToolTipText = pl.Note;   // v11: the name stays the original one; the note says why it is in this family
                    if (_showThumbs) r.Height = 50;
                    rows.Add(r);
                }
            }
            _grid.Rows.AddRange(rows.ToArray());
            GridSort.Apply(_grid);
            _grid.ResumeLayout();
            if (first >= 0 && first < _grid.Rows.Count) try { _grid.FirstDisplayedScrollingRowIndex = first; } catch { }
            UpdateTickCount();
        }

        string ScriptsCell(BpEntry e)
        {
            if (e.Codes.Count == 0) return e.HasPb ? "untagged PB" : "";
            return string.Join(", ", e.Codes.Select(c =>
            {
                var latest = LatestStamp(c);
                var pb = e.Pbs == null ? null : e.Pbs.FirstOrDefault(x => string.Equals(x.Code, c, StringComparison.OrdinalIgnoreCase));
                if (pb == null || latest == null) return c;
                return c + (pb.Stamp == latest ? " ✓" : " ↑");
            }));
        }

        string StatusCell(BpEntry e)
        {
            if (e.Error != null) return "Error: " + e.Error;
            var parts = new List<string>();
            var d = DupStatus(e);
            if (d.Length > 0) parts.Add(d);
            var pl = PlacementOf(e);
            if (pl != null && pl.ByGrid) parts.Add("by grid (own: " + pl.Own + ")");
            if (e.Canonical) parts.Add("Canonical");
            if (e.SidecarError != null) parts.Add("Notes file unreadable");
            var b5 = B5.ShortText(e.B5);
            if (b5.Length > 0) parts.Add(b5);
            return string.Join(" · ", parts);
        }

        void GridFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = _grid.Rows[e.RowIndex];
            var col = _grid.Columns[e.ColumnIndex].Name;
            if (row.Tag is FamRow)
            {
                e.CellStyle.BackColor = Theme.Panel;
                e.CellStyle.Font = col == "name" ? new Font("Segoe UI Semibold", 9.5f) : Theme.Ui;
                e.CellStyle.ForeColor = col == "status" ? Theme.Warn : col == "name" ? Theme.Txt : Theme.Dim;
                return;
            }
            if (col == "thumb") { e.Value = SmallThumb(row.Tag as BpEntry); e.FormattingApplied = true; return; }
            var s = e.Value as string ?? "";
            if (col == "status")
                e.CellStyle.ForeColor = s.StartsWith("Error") || s.Contains("Exact") || s.Contains("unreadable") || s.Contains("Outdated") ? Theme.Bad : s.Contains("Near") || s.Contains("Missing .sbcB5") ? Theme.Warn : s.Contains("Canonical") ? Theme.Ok : Theme.Dim;
            else if (col == "scripts")
                e.CellStyle.ForeColor = s.Contains("↑") ? Theme.Warn : s.Contains("✓") ? Theme.Ok : Theme.Txt;
            else if (col == "folder" || col == "changed" || col == "tags" || col == "blocks")
                e.CellStyle.ForeColor = Theme.Dim;
        }

        internal static BpEntry RowEntry(DataGridView g, int row)
        {
            if (row < 0 || row >= g.Rows.Count) return null;
            return g.Rows[row].Tag as BpEntry;
        }

        void GridClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.RowIndex < 0 || e.Button != MouseButtons.Left) return;
            var col = _grid.Columns[e.ColumnIndex].Name;
            var tag = _grid.Rows[e.RowIndex].Tag;
            if (col == "tick") { ToggleRow(e.RowIndex); return; }
            var fr = tag as FamRow;
            // collapse/expand only from the ▸/▾ arrow itself; a click anywhere else on a family title just selects it
            if (fr != null && col == "name" && e.X < ArrowHitWidth)
            {
                if (!_collapsed.Remove(fr.Family)) _collapsed.Add(fr.Family);
                RebuildGrid();
            }
        }

        /// <summary>Width in pixels of the ▸/▾ hit area at the left of a family title cell.</summary>
        internal const int ArrowHitWidth = 22;

        void ToggleRow(int row)
        {
            if (row < 0 || _code == null) return;
            var tag = _grid.Rows[row].Tag;
            var fr = tag as FamRow;
            if (fr != null)
            {
                var allOn = fr.Members.All(m => !_unticked.Contains(m.Path));
                foreach (var m in fr.Members) { if (allOn) _unticked.Add(m.Path); else _unticked.Remove(m.Path); }
                RebuildGrid();
                return;
            }
            var en = tag as BpEntry;
            if (en == null) return;
            if (!_unticked.Remove(en.Path)) _unticked.Add(en.Path);
            _grid.Rows[row].Cells["tick"].Value = !_unticked.Contains(en.Path);
            for (int i = row - 1; i >= 0; i--)
            {
                var f = _grid.Rows[i].Tag as FamRow;
                if (f == null) continue;
                _grid.Rows[i].Cells["tick"].Value = f.Members.All(m => !_unticked.Contains(m.Path));
                break;
            }
            UpdateTickCount();
        }

        string _libSubBase = "";

        /// <summary>The blueprints the table selection stands for: selected blueprint rows plus every blueprint under a selected family row, in table order.</summary>
        internal List<BpEntry> SelectedEntries()
        {
            if (_grid == null) return new List<BpEntry>();
            var rows = _grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag);
            return LibrarySelection.Entries(rows, t => { var fr = t as FamRow; return fr == null ? null : fr.Members; });
        }

        /// <summary>The selection, or the current row when nothing is selected (a right-click on a row).</summary>
        List<BpEntry> PickedEntries()
        {
            var l = SelectedEntries();
            if (l.Count > 0) return l;
            var cur = RowEntry(_grid, _grid.CurrentCell == null ? -1 : _grid.CurrentCell.RowIndex);
            return cur == null ? l : new List<BpEntry> { cur };
        }

        void UpdateSelectionInfo()
        {
            if (_libSub == null || _grid == null || _detailEntry != null) return;
            var n = SelectedEntries().Count;
            var t = _libSubBase + (n > 1 ? "  ·  " + n + " selected" : "");
            if (_libSub.Text != t) _libSub.Text = t;
        }

        List<BpEntry> Ticked() { return _code == null ? new List<BpEntry>() : VisibleEntries().Where(e => !_unticked.Contains(e.Path)).ToList(); }

        void UpdateTickCount()
        {
            if (_code == null) return;
            var all = VisibleEntries().Count();
            var t = Ticked().Count;
            _btnUpdateAll.Text = "Update all selected (" + t + " of " + all + ")" + (_view.Codes.Count > 1 ? " × " + _view.Codes.Count + " scripts" : "");
            _btnUpdateAll.Enabled = t > 0;
        }

        /// <summary>
        /// The row menu. With one blueprint selected every action is there; with several, only the ones that make sense for a set
        /// (update scripts, static test, snapshot, delete, and compare when exactly two are selected).
        /// </summary>
        ContextMenuStrip BuildRowMenu(Func<List<BpEntry>> picked)
        {
            Func<BpEntry> pick = () => { var l = picked(); return l.Count == 1 ? l[0] : null; };
            var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), BackColor = Theme.Panel, ForeColor = Theme.Txt };
            var singles = new List<ToolStripItem>();
            Func<string, Action<BpEntry>, ToolStripItem> one = (text, act) => { var it = Item(text, () => { var e = pick(); if (e != null) act(e); }); singles.Add(it); m.Items.Add(it); return it; };
            one("Open details", ShowDetail);
            var update = Item("Update scripts…", () => { var l = picked(); if (l.Count > 0) UpdateScripts(l, CodeFilter()); });
            m.Items.Add(update);
            var stat = Item("Static test…", () => { var l = picked(); if (l.Count == 1) OpenTests(l[0]); else StaticMany(l); });
            m.Items.Add(stat);
            one("Assign script to PBs…", AssignScript);
            var cmp = Item("Compare with…", () => { var l = picked(); if (l.Count == 1) OpenCompare(l[0]); else if (l.Count == 2) OpenCompare(l[0], l[1]); });
            m.Items.Add(cmp);
            one("Projections…", OpenProjections);
            one("Export preview JPG…", ExportWorkshopJpg);
            var sep1 = new ToolStripSeparator(); m.Items.Add(sep1);
            one("Move to folder…", MoveBlueprint);
            var snap = Item("Snapshot now", () => { var l = picked(); if (l.Count == 1) SnapshotNow(l[0]); else SnapshotMany(l); });
            m.Items.Add(snap);
            var b5Item = one("Delete stale bp.sbcB5…", DeleteStaleB5);
            var del = Item("Delete (snapshot first)…", () => DeleteBlueprints(picked()));
            m.Items.Add(del);
            var sep2 = new ToolStripSeparator(); m.Items.Add(sep2);
            one("Open folder in Explorer", e => OpenFolder(e.Path));
            m.Opening += (o, e) =>
            {
                var l = picked();
                if (l.Count == 0) { e.Cancel = true; return; }
                var many = l.Count > 1;
                var suffix = many ? " (" + l.Count + " selected)" : "";
                foreach (var it in singles) it.Visible = !many;
                b5Item.Visible = !many && l[0].B5 == B5State.Stale;
                update.Text = "Update scripts…" + suffix;
                stat.Text = "Static test…" + suffix;
                snap.Text = "Snapshot now" + suffix;
                del.Text = "Delete (snapshot first)…" + suffix;
                cmp.Visible = !many || l.Count == 2;
                cmp.Text = l.Count == 2 ? "Compare the two selected…" : "Compare with…";
                sep1.Visible = !many; sep2.Visible = !many;
            };
            return m;
        }

        void SnapshotMany(List<BpEntry> list)
        {
            if (list.Count == 0) return;
            Bg("Snapshot of " + Plural.N(list.Count, "blueprint"), () =>
            {
                var done = 0;
                foreach (var e in list) { H.Snapshot(e.Path, "Manual snapshot", e.Family); done++; Progress("Snapshot " + done + " of " + list.Count); }
                return done;
            }, n => SetStatus("Snapshot of " + Plural.N(n, "blueprint") + " in " + H.Root));
        }

        // ---------- actions shared by views ----------

        internal void UpdateScripts(List<BpEntry> targets, string code) { UpdateScripts(targets, code == null ? null : new List<string> { code }); }

        /// <summary>Update scripts on every target for every selected script it carries (codes null = every script on each grid).
        /// One confirmation, one snapshot per blueprint, one results dialog.</summary>
        internal void UpdateScripts(List<BpEntry> targets, List<string> codes)
        {
            targets = targets.Where(t => t != null).ToList();
            if (targets.Count == 0) return;
            using (var d = new UpdateDialog(this, targets, codes))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var o = d.Options;
                var dirs = targets.Select(t => t.Path).ToList();
                var byDir = targets.GroupBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                Func<string, List<string>> codesFor = codes == null ? (Func<string, List<string>>)null : dir => UpdatePlan.CodesFor(byDir[dir], codes);
                var n = 0;
                Bg("Updating scripts in " + Plural.N(dirs.Count, "blueprint"),
                    () => Up.UpdateAll(dirs, o, r => Progress("Updated " + (++n) + " of " + dirs.Count + ": " + r), codesFor),
                    results =>
                    {
                        var ok = results.Count(r => r.Ok);
                        SetStatus("Update scripts: " + ok + " of " + results.Count + " ok");
                        using (var rd = new ResultsDialog(results)) rd.ShowDialog(this);
                        RefreshIndex();
                    });
            }
        }

        void UpdateTicked() { UpdateScripts(Ticked(), CodeFilter()); }

        void StaticTicked() { StaticMany(Ticked()); }

        void StaticMany(List<BpEntry> t)
        {
            if (t.Count == 0) return;
            var sel = CodeFilter();
            Bg("Static test on " + Plural.N(t.Count, "blueprint"),
                () => t.Select(e => StaticTest.Run(S, e.Path, null, UpdatePlan.CodesFor(e, sel))).ToList(),
                reports =>
                {
                    SetStatus("Static test: " + reports.Count(r => r.Ok) + " of " + reports.Count + " passed");
                    using (var f = new StaticSummaryDialog(reports)) f.ShowDialog(this);
                });
        }

        internal void OpenTests(BpEntry e)
        {
            using (var d = new TestsDialog(this, e, _code)) d.ShowDialog(this);
        }

        internal void MoveBlueprint(BpEntry e)
        {
            List<string> folders;
            try { folders = LibraryScan.Folders(P.BlueprintsDir); } catch { folders = new List<string>(); }
            using (var d = new MoveDialog(e, folders))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var dest = d.Folder;
                Bg("Moving " + e.Name, () => { int n; var to = LibraryOps.Move(P.BlueprintsDir, e.Path, dest, out n, H); return Tuple.Create(to, n); },
                    r => { SetStatus("Moved to " + LibraryScan.RelPath(P.BlueprintsDir, r.Item1) + (r.Item2 > 0 ? ", " + Plural.N(r.Item2, "source path") + " updated" : "")); if (_detailEntry != null) CloseDetail(); RefreshIndex(); });
            }
        }

        /// <summary>Deletes a stale bp.sbcB5 (older than bp.sbc) after a snapshot and a confirm, so the game rebuilds it from bp.sbc.</summary>
        internal void DeleteStaleB5(BpEntry e)
        {
            if (e == null) return;
            DateTime sbcT, b5T;
            var st = B5.Check(e.Path, out sbcT, out b5T);
            if (st != B5State.Stale)
            {
                MessageBox.Show(this, e.Name + ": " + B5.Describe(st, sbcT, b5T), "bp.sbcB5", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var msg = e.RelPath + "\n\n" + B5.Describe(st, sbcT, b5T) +
                      "\n\nThe app cannot write a valid bp.sbcB5 itself (it is the game's protobuf format), so it only removes the stale one.\n\n" +
                      "The whole folder is snapshotted to .history first; Restore in the History tab puts the old B5 back. bp.sbc is not changed.\n\nDelete the stale bp.sbcB5?";
            if (!ChoiceDialog.OkCancel(this, msg, "Delete stale bp.sbcB5", true, "Snapshot and delete")) return;
            Bg("Deleting stale bp.sbcB5 of " + e.Name, () => B5.DeleteStale(H, e.Path, e.Family), r =>
            {
                SetStatus(e.Name + ": " + r.Message);
                if (!r.Ok) MessageBox.Show(this, r.Message, "bp.sbcB5", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                RefreshIndex();
            });
        }

        internal void SnapshotNow(BpEntry e)
        {
            Bg("Snapshot of " + e.Name, () => H.Snapshot(e.Path, "Manual snapshot", e.Family),
                s => SetStatus("Snapshot " + s.ArchiveName + " (" + FmtSize(s.PackedBytes) + ")"));
        }

        internal void DeleteBlueprints(List<BpEntry> list)
        {
            if (list.Count == 0) return;
            var names = string.Join("\n", list.Take(12).Select(e => "  " + e.RelPath)) + (list.Count > 12 ? "\n  … and " + (list.Count - 12) + " more" : "");
            if (Environment.GetEnvironmentVariable("BPO_NO_PROMPT") != "1" &&   // test only (the GUI-shot checks): no confirmation dialog
                !ChoiceDialog.YesCancel(this, "Snapshot and delete " + Plural.N(list.Count, "blueprint") + "?\n\n" + names + "\n\nEach one is snapshotted to .history first (restore from the History tab). There are no other guards.",
                AppTitle, true, "Snapshot and delete")) return;
            var stop = BeginBatch();
            Bg("Deleting " + Plural.N(list.Count, "blueprint"), () =>
            {
                return BatchRun.Run(list, e =>
                {
                    LibraryOps.Delete(H, e.Path, e.Family);   // snapshot, then delete: one blueprint is all or nothing
                    return new KeyValuePair<BatchItemState, string>(BatchItemState.Done, "deleted");
                }, stop, (i, n, e) => Progress("Deleting " + i + " of " + n + ": " + e.RelPath));
            }, r =>
            {
                EndBatch();
                var text = "Delete: " + r.Summary("deleted") + "; snapshots in " + H.Root;
                SetStatus(text);
                if (_detailEntry != null && r.Items.Any(x => x.State == BatchItemState.Done && x.Item.Path == _detailEntry.Path)) CloseDetail();
                RefreshIndex();
                ShowBatchSummary("Snapshot and delete", text, r.Items.Where(x => x.State != BatchItemState.Done).Select(x => KindWord(x.State) + "  " + x.Item.RelPath + (string.IsNullOrEmpty(x.Message) ? "" : "  (" + x.Message + ")")));
            });
        }

        // ---------- v12: abortable batches ----------

        internal BatchStop BeginBatch()
        {
            _batchStop = new BatchStop();
            if (_abortBtn != null) { _abortBtn.Text = "Abort"; _abortBtn.Enabled = true; _abortBtn.Visible = true; }
            return _batchStop;
        }

        internal void EndBatch()
        {
            _batchStop = null;
            if (_abortBtn != null) _abortBtn.Visible = false;
        }

        internal static string KindWord(BatchItemState s)
        {
            return s == BatchItemState.Done ? "done       " : s == BatchItemState.NotStarted ? "not started" : s == BatchItemState.Failed ? "failed     " : "skipped    ";
        }

        /// <summary>v12: the end summary of a batch (done, skipped, not started, with the blueprints that were not done). Test only: BPO_NO_PROMPT=1 shows it without waiting.</summary>
        internal Form ShowBatchSummary(string title, string text, IEnumerable<string> lines)
        {
            var l = lines.ToList();
            var d = new BatchSummaryDialog(title, text, l);
            if (Environment.GetEnvironmentVariable("BPO_NO_PROMPT") == "1") { d.StartPosition = FormStartPosition.CenterParent; d.Show(this); }
            else { using (d) d.ShowDialog(this); }
            return d;
        }

        internal static string FmtSize(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
            if (b >= 1L << 10) return (b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }
    }

    /// <summary>v12: end-of-batch summary: "Stopped after k of n: d done, s skipped, u not started" and the blueprints that were not done. One OK button (nothing to cancel).</summary>
    internal sealed class BatchSummaryDialog : QuietForm
    {
        public BatchSummaryDialog(string title, string text, List<string> lines)
        {
            Text = title;
            Theme.Dialog(this);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            var body = text + (lines.Count > 0 ? "\n\n" + string.Join("\n", lines.Take(20)) + (lines.Count > 20 ? "\n… and " + (lines.Count - 20) + " more" : "") : "");
            var lbl = new Label { AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = Theme.Txt, Font = new Font("Segoe UI", 9.5f), Text = body, Location = new Point(18, 16) };
            Controls.Add(lbl);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 0), BackColor = Theme.Bg };
            var ok = Theme.Button("OK", true); ok.DialogResult = DialogResult.OK;
            bar.Controls.Add(ok);
            Controls.Add(bar);
            AcceptButton = ok; CancelButton = ok;
            var w = Math.Max(420, Math.Min(680, lbl.PreferredWidth + 40));
            ClientSize = new Size(w, lbl.PreferredHeight + 16 + 48 + 14);
        }
    }
}