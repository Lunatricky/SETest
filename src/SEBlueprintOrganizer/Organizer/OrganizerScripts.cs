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
    /// <summary>v6: workshop scripts group, All / Local / Workshop filter and search in the Scripts panel, Find grids using this script.</summary>
    partial class OrganizerForm
    {
        WorkshopScan _ws;
        bool _wsLoading;
        /// <summary>Workshop id -> exact hash of its Script.cs (for the "N grids" count).</summary>
        readonly Dictionary<string, string> _wsHash = new Dictionary<string, string>();
        /// <summary>Exact program hash -> blueprints holding it (rebuilt with the sidebar).</summary>
        Dictionary<string, int> _hashBps = new Dictionary<string, int>();
        SearchBox _scriptSearch;
        RadioButton _showAll, _showLocal, _showWs;
        Button _btnFindGrids, _btnFindAll, _btnWsTitles, _btnWsRescan;
        ComboBox _scriptSort;
        string _scriptQuery = "";

        string ScriptsShow { get { var v = (S.ScriptsShow ?? "all").ToLowerInvariant(); return v == "local" || v == "workshop" ? v : "all"; } }

        /// <summary>The All / Local / Workshop toggle and the search box above the scripts list.</summary>
        Control[] BuildScriptFilters()
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, WrapContents = false, BackColor = Theme.Side, Padding = new Padding(0, 2, 0, 0) };
            _showAll = new RadioButton { Text = "All", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 3, 4, 0), AccessibleName = "Show all scripts" };
            _showLocal = new RadioButton { Text = "Local", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 3, 4, 0), AccessibleName = "Show local projects" };
            _showWs = new RadioButton { Text = "Workshop", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 3, 0, 0), AccessibleName = "Show workshop scripts" };
            var cur = ScriptsShow;
            (cur == "local" ? _showLocal : cur == "workshop" ? _showWs : _showAll).Checked = true;
            EventHandler changed = (o, e) =>
            {
                var rb = (RadioButton)o;
                if (!rb.Checked || _syncing) return;
                S.ScriptsShow = rb == _showLocal ? "local" : rb == _showWs ? "workshop" : null;
                try { S.Save(); } catch (Exception ex) { Log.Warn("Could not save settings.json: " + ex.Message); }
                RebuildSidebar();
            };
            _showAll.CheckedChanged += changed; _showLocal.CheckedChanged += changed; _showWs.CheckedChanged += changed;
            var tip = new ToolTip();
            tip.SetToolTip(_showLocal, "Your script projects (MDK): select to filter the library, update with recipe defaults and tests.");
            tip.SetToolTip(_showWs, "Steam Workshop scripts you are subscribed to: no tag, recipe or tests; Find blueprints then update the script only.");
            bar.Controls.AddRange(new Control[] { _showAll, _showLocal, _showWs });

            var sp = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Theme.Side, Padding = new Padding(0, 3, 0, 3) };
            _scriptSearch = new SearchBox("Search scripts (name, code, workshop id)", "Search scripts") { Dock = DockStyle.Fill };
            var t = new Timer { Interval = 200 };
            t.Tick += (o, e) => { t.Stop(); _scriptQuery = _scriptSearch.Text.Trim(); RebuildSidebar(); };
            _scriptSearch.TextChanged += (o, e) => { t.Stop(); t.Start(); };
            sp.Controls.Add(_scriptSearch);

            // v9: sort the list by name, by the number of blueprints using the script, or by date; remembered in settings.json
            var sortRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, WrapContents = false, BackColor = Theme.Side, Padding = new Padding(0, 2, 0, 0) };
            _scriptSort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Txt, Width = 150, Margin = new Padding(4, 1, 0, 0), AccessibleName = "Sort scripts by" };
            _scriptSort.Items.AddRange(new object[] { "Name", "Blueprints using it", "Date" });
            _syncing = true;
            _scriptSort.SelectedIndex = ScriptSort.Normalize(S.ScriptsSort) == ScriptSort.Count ? 1 : ScriptSort.Normalize(S.ScriptsSort) == ScriptSort.Date ? 2 : 0;
            _syncing = false;
            _scriptSort.SelectedIndexChanged += (o, e) =>
            {
                if (_syncing) return;
                S.ScriptsSort = _scriptSort.SelectedIndex == 1 ? ScriptSort.Count : _scriptSort.SelectedIndex == 2 ? ScriptSort.Date : null;
                try { S.Save(); } catch (Exception ex) { Log.Warn("Could not save settings.json: " + ex.Message); }
                RebuildSidebar();
            };
            new ToolTip().SetToolTip(_scriptSort, "Name: A to Z. Blueprints using it: most first (local: carrying the tag; workshop: with a recorded link). Date: newest first (local: last edited source file; workshop: last update).");
            sortRow.Controls.Add(new Label { Text = "Sort", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 6, 0, 0) });
            sortRow.Controls.Add(_scriptSort);
            return new Control[] { bar, sp, sortRow };
        }

        static bool ScriptHas(string s, string q) { return s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }

        /// <summary>Fills the scripts list: local projects (tick boxes) and workshop scripts, filtered by the toggle and the search box.</summary>
        void FillScriptItems()
        {
            var show = ScriptsShow;
            var q = _scriptQuery ?? "";
            _hashBps = new Dictionary<string, int>();
            foreach (var e in Entries)
                foreach (var h in (e.Pbs ?? new List<BpPb>()).Where(p => p.ProgHash != null).Select(p => p.ProgHash).Distinct())
                {
                    int n; _hashBps.TryGetValue(h, out n); _hashBps[h] = n + 1;
                }
            if (show != "workshop")
            {
                var sort = ScriptSort.Normalize(S.ScriptsSort);
                var ps0 = S.Projects.Where(p => q.Length == 0 || ScriptHas(p.Code, q) || ScriptHas(p.Name, q)).ToList();
                var rows = ps0.Select(p => new
                {
                    P = p,
                    N = Entries.Count(e => e.Codes.Contains(p.Code, StringComparer.OrdinalIgnoreCase)),
                    D = sort == ScriptSort.Date ? ScriptSort.ProjectModified(p.Folder) : DateTime.MinValue,
                }).ToList();
                var ps = ScriptSort.Order(rows, sort, x => x.P.Code, x => x.N, x => x.D);
                if (show == "all") _scripts.Items.Add(new SideItem { Header = true, Title = "LOCAL PROJECTS  (" + ps.Count + (q.Length > 0 ? " of " + S.Projects.Count : "") + ")" });
                foreach (var row in ps)
                {
                    var p = row.P;
                    var stamp = LatestStamp(p.Code);
                    _scripts.Items.Add(new SideItem
                    {
                        Code = p.Code, Title = p.Code + "  " + p.Name, Count = row.N,
                        Sub = (HasRecipe(p.Code) ? "recipe.json" : "no recipe.json") + (stamp != null ? " · build " + stamp.Substring(stamp.IndexOf(' ') + 1) : "") + (sort == ScriptSort.Date && row.D > DateTime.MinValue ? " · edited " + row.D.ToString("yyyy-MM-dd") : ""),
                    });
                }
            }
            if (show != "local")
            {
                var all = _ws == null ? new List<WorkshopScript>() : _ws.Scripts.Where(w => !S.IsWorkshopHidden(w.Id)).ToList();   // v10: Remove from list hides one
                var list = all.Where(w => q.Length == 0 || ScriptHas(w.Title, q) || ScriptHas(w.Id, q)).ToList();
                var head = _ws == null ? (_wsLoading ? "WORKSHOP  (looking…)" : "WORKSHOP") : "WORKSHOP  (" + list.Count + (q.Length > 0 ? " of " + all.Count : "") + ")";
                _scripts.Items.Add(new SideItem { Header = true, Title = head });
                var linked = WorkshopLinks.Counts(Entries);
                var wsort = ScriptSort.Normalize(S.ScriptsSort);
                var wrows = list.Select(w =>
                {
                    string h; int n = 0, nl = 0;
                    if (_wsHash.TryGetValue(w.Id, out h) && h != null) _hashBps.TryGetValue(h, out n);
                    linked.TryGetValue(w.Id, out nl);
                    return new { W = w, N = n, L = nl };
                }).ToList();
                foreach (var row in ScriptSort.Order(wrows, wsort, x => x.W.Title, x => x.L, x => x.W.Updated))
                {
                    var w = row.W; int n = row.N, nl = row.L;
                    // v7: recorded links are the index; exact copies are only a hint while nothing is linked
                    var sub = "workshop " + w.Id + (nl > 0 ? " · " + nl + " linked" : n > 0 ? " · " + n + " with this exact copy" : "") + (wsort == ScriptSort.Date && w.Updated > DateTime.MinValue ? " · updated " + w.Updated.ToString("yyyy-MM-dd") : "");
                    _scripts.Items.Add(new SideItem { Ws = w, Title = w.Title, Sub = sub, Count = nl > 0 ? nl : n });
                }
                if (_ws != null && all.Count == 0 && _ws.Scripts.Count > 0) _scripts.Items.Add(new SideItem { Header = true, Title = "  all " + _ws.Scripts.Count + " hidden (Tools > Show hidden Workshop scripts)" });
                else if (_ws != null && all.Count == 0) _scripts.Items.Add(new SideItem { Header = true, Title = "  none found (" + (_ws.Note ?? "no Script.cs in the workshop folders") + ")" });
            }
        }

        /// <summary>Scans the Steam workshop folders in the background (read-only), then refreshes the panel.</summary>
        void LoadWorkshop()
        {
            if (_wsLoading) return;
            _wsLoading = true;
            Task.Run(() =>
            {
                WorkshopScan scan = null; var hashes = new Dictionary<string, string>();
                try
                {
                    scan = Cli.ScanWorkshop(S);
                    foreach (var w in scan.Scripts) { try { hashes[w.Id] = ScriptMatch.ExactHash(w.ReadText()); } catch { } }
                    Log.Info("Workshop scripts: " + scan.Summary);
                }
                catch (Exception ex) { Log.Warn("Workshop scripts not read: " + ex.Message); scan = new WorkshopScan { Note = ex.Message }; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _wsLoading = false;
                        if (IsDisposed) return;
                        _ws = scan;
                        foreach (var kv in hashes) _wsHash[kv.Key] = kv.Value;
                        RebuildSidebar();
                    }));
                }
                catch { }
            });
        }

        /// <summary>Right-click menu on a script (local or workshop).</summary>
        void ScriptMenu(SideItem it, Point at)
        {
            var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), BackColor = Theme.Panel, ForeColor = Theme.Txt };
            m.Items.Add(Item("Find blueprints using this script…", () => FindGrids(it)));
            if (it.Code != null)
            {
                m.Items.Add(Item(_view.IsSelected(it.Code) ? "Unselect (stop filtering)" : "Select (filter blueprints by it)", () => ToggleScript(it.Code)));
                var p = S.Find(it.Code);
                if (p != null) m.Items.Add(Item("Open project folder", () => OpenFolder(p.Folder)));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(Item("Remove from list…", () => { HighlightScript(it.Code); CloseProject(); }));
            }
            else if (it.Ws != null)
            {
                m.Items.Add(Item("Update linked blueprints…", () => UpdateLinked(it.Ws)));
                m.Items.Add(Item("Open workshop folder", () => OpenFolder(it.Ws.Folder)));
                m.Items.Add(Item("Open the Steam Workshop page", () => { try { System.Diagnostics.Process.Start("https://steamcommunity.com/sharedfiles/filedetails/?id=" + it.Ws.Id); } catch { } }));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(Item("Remove from list…", () => { HighlightWorkshop(it.Ws.Id); CloseProject(); }));
            }
            m.Show(_scripts, at);
        }

        /// <summary>The list-level Workshop button: rescans the Steam workshop folders.</summary>
        void RescanWorkshop() { _ws = null; RebuildSidebar(); LoadWorkshop(); }

        void FetchWorkshopTitles()
        {
            if (_ws == null || _ws.Scripts.Count == 0) return;
            if (MessageBox.Show(this, "Ask the public Steam web API for the titles of " + _ws.Scripts.Count + " workshop scripts?\n\nOnly the workshop item ids are sent (no account, no key). The titles are saved in workshop-titles.json next to the app.",
                "Get titles from Steam", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var ids = _ws.Scripts.Select(w => w.Id).ToList();
            Bg("Getting workshop titles from Steam", () => WorkshopScripts.FetchTitles(ids, Cli.TitlesPath), n =>
            {
                SetStatus("Steam titles: " + n + " of " + ids.Count);
                _ws = null; LoadWorkshop();
            });
        }

        /// <summary>v7: update every PB linked to a workshop script (from the sidecars, no rescan) with the current Script.cs.</summary>
        void UpdateLinked(WorkshopScript w)
        {
            ScriptSource src;
            List<LinkedPb> links;
            try { src = GridFinder.ForWorkshop(w); links = WorkshopLinks.Linked(Entries, w.Id, ScriptMatch.ExactHash(src.Text)); }
            catch (Exception ex) { Error(ex); return; }
            if (links.Count == 0)
            {
                MessageBox.Show(this, "No blueprint is linked to " + w.Title + " yet.\n\nUse Find blueprints using this script… to find the blueprints and press Update or Record link only.", "Update linked blueprints", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var todo = links.Where(l => l.State == WsLinkState.ScriptUpdated).ToList();
            var same = links.Count(l => l.State == WsLinkState.Current);
            var changed = links.Where(l => l.State == WsLinkState.CodeChanged).ToList();
            var missing = links.Count(l => l.State == WsLinkState.PbMissing);
            var sum = Plural.N(links.Count, "linked PB") + " in " + Plural.N(links.Select(l => l.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "blueprint") + ": " + todo.Count + " to update, " + same + " up to date, " +
                      changed.Count + " with changed code (left alone), " + missing + " PB missing";
            if (todo.Count == 0) { MessageBox.Show(this, sum + ".", "Update linked blueprints", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var list = string.Join("\n", todo.Take(14).Select(l => "• " + (l.E.RelPath ?? l.E.Name) + "  #" + l.Pb + " " + (l.PbInfo != null ? l.PbInfo.Name : l.Link.Name)));
            var text = sum + ".\n\nWrite the current Script.cs of " + w.Title + " into:\n" + list + (todo.Count > 14 ? "\n… +" + (todo.Count - 14) + " more" : "") +
                       "\n\nEach blueprint gets one snapshot in .history first, is checked afterwards and restored if the check fails.";
            if (MessageBox.Show(this, text, "Update linked blueprints", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var picks = todo.Select(l => new GridMatch { E = l.E, Pb = l.Pb }).ToList();
            RunFindUpdate(src, picks, false);
        }

        SideItem HighlightedScript() { return _scripts == null ? null : _scripts.SelectedItem as SideItem; }

        /// <summary>Find grids using this script: the cached PB fingerprints of every blueprint are compared with the script (local build or Script.cs).</summary>
        void FindGrids(SideItem it)
        {
            if (it == null || (it.Code == null && it.Ws == null))
            {
                MessageBox.Show(this, "Click a script in the list on the right first.", "Find blueprints", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (Idx != null && Idx.IsRefreshing && Entries.Any(e => !e.SigsCurrent))
                SetStatus("The library is still being read: blueprints not fingerprinted yet are left out (run Find blueprints again when it is done)");
            Bg("Finding blueprints using " + it.Title, () =>
            {
                var src = it.Ws != null ? GridFinder.ForWorkshop(it.Ws) : GridFinder.ForProject(P, S.Find(it.Code));
                var res = GridFinder.Find(Entries, src, S.Projects);
                var x = src.Sig; // computed off the UI thread
                return res;
            }, res =>
            {
                SetStatus(res.Summary);
                using (var d = new FindGridsDialog(this, res))
                {
                    var dr = d.ShowDialog(this);
                    if (dr == DialogResult.OK) RunFindUpdate(res.Script, d.Picks, d.ReplaceTags);
                    else if (dr == DialogResult.Yes) RunLinkChange(res.Script, d.Picks, false);
                    else if (dr == DialogResult.No) RunLinkChange(res.Script, d.Picks, true);
                }
            });
        }

        void RunFindUpdate(ScriptSource src, List<GridMatch> picks, bool replaceTags)
        {
            var groups = picks.GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var n = 0;
            Bg("Updating " + src.Title + " in " + Plural.N(groups.Count, "blueprint"), () =>
            {
                var results = new List<GridUpdateResult>();
                foreach (var g in groups)
                {
                    var pbs = g.Select(m => m.Pb).Distinct().ToList();
                    var e = g.First().E;
                    GridUpdateResult r;
                    try
                    {
                        if (src.IsWorkshop) r = WorkshopUpdate.Update(H, g.Key, src, pbs, e.Family, false, e.RelPath);
                        else
                            r = Up.Update(g.Key, new UpdateOptions
                            {
                                Codes = new List<string> { src.Code }, ReplaceOtherTags = replaceTags,
                                TagPicks = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase) { { src.Code, pbs } },
                            });
                    }
                    catch (Exception ex) { r = new GridUpdateResult { Dir = g.Key, Name = e.Name, RelPath = e.RelPath, Status = "Failed", Message = ex.Message }; }
                    results.Add(r);
                    Progress("Updated " + (++n) + " of " + groups.Count + ": " + r);
                }
                return results;
            }, results =>
            {
                SetStatus(src.Title + ": " + results.Count(r => r.Ok) + " of " + Plural.N(results.Count, "blueprint") + " ok");
                using (var rd = new ResultsDialog(results)) { rd.Text = "Find blueprints · " + src.Title + " · results"; rd.ShowDialog(this); }
                RefreshIndex();
            });
        }

        /// <summary>v7: "Mark only, don't update" / "Unlink ticked": sidecar-only edits; a snapshot is taken first.</summary>
        void RunLinkChange(ScriptSource src, List<GridMatch> picks, bool unlink)
        {
            if (!src.IsWorkshop || picks.Count == 0) return;
            var groups = picks.Where(m => !(unlink && m.Linked == null) && !(m.Linked != null && m.Linked.State == WsLinkState.PbMissing && !unlink)).GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            if (groups.Count == 0) { SetStatus("Nothing to " + (unlink ? "unlink" : "link")); return; }
            var results = new List<GridUpdateResult>();
            foreach (var g in groups)
            {
                var pbs = g.Where(m => m.Pb >= 0).Select(m => m.Pb).Distinct().ToList();
                var lc = unlink ? WorkshopLinks.Unlink(g.Key, src.Workshop.Id, pbs, false, H) : WorkshopLinks.Link(g.Key, src.Workshop.Id, src.Title, pbs, "marked", false, H);
                results.Add(new GridUpdateResult { Dir = g.Key, Name = g.First().E.Name, RelPath = g.First().E.RelPath, Status = lc.Status, Message = lc.Message });
            }
            SetStatus(src.Title + ": " + results.Count(r => r.Ok) + " of " + Plural.N(results.Count, "blueprint") + " ok");
            using (var rd = new ResultsDialog(results)) { rd.Text = (unlink ? "Unlink" : "Record link only") + " · " + src.Title + " · results"; rd.ShowDialog(this); }
            RefreshIndex();
        }
    }

    /// <summary>Find grids results: every PB that runs (a version of) the script, with the confidence; tick and update.</summary>
    class FindGridsDialog : QuietForm
    {
        readonly OrganizerForm F;
        readonly FindResult R;
        readonly DataGridView _g;
        readonly CheckBox _possible;
        readonly Button _ok;
        Button _mark, _unlink;
        readonly Label _count;
        readonly HashSet<GridMatch> _ticked = new HashSet<GridMatch>();
        public List<GridMatch> Picks = new List<GridMatch>();
        public bool ReplaceTags;
        bool Ws { get { return R.Script.IsWorkshop; } }

        public FindGridsDialog(OrganizerForm f, FindResult r)
        {
            F = f; R = r;
            Dlg.Sizable(this, 1240, 700);
            Text = "Find blueprints · " + r.Script.Label;
            foreach (var m in r.Matches) if (GridFinder.DefaultTick(m, Ws)) _ticked.Add(m);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            var back = Theme.Button("← Back to library", true);
            back.Margin = new Padding(0, 0, 0, 8); back.AccessibleName = "Back to library";
            new ToolTip().SetToolTip(back, "Close this list and go back to the library (Esc or Backspace).");
            back.Click += (o, e) => DialogResult = DialogResult.Cancel;
            top.Controls.Add(back);
            top.Controls.Add(Dlg.Title("Blueprints using " + r.Script.Label));
            top.Controls.Add(Dlg.Note(r.Script.SourcePath + "  ·  " + r.Script.Text.Length.ToString("N0") + " characters", Theme.Dim, 1180));
            top.Controls.Add(Dlg.Note(Ws
                ? "Workshop script: selected PBs get Script.cs as their program, and the link is recorded in the blueprint's notes file (bpo-notes.json), not as a visible tag. \"Record link only\" records the link without changing bp.sbc. No tag, no Custom Data change, no recipe or tests. Each bp.sbc write is snapshotted first, checked afterwards and restored if the check fails."
                : "Local project: selected PBs get the " + r.Script.PbTag + " tag (name reset to the default block name + tag, like Assign script) and the current build, with the recipe's missing Custom Data defaults, in one pass. " +
                  "Older versions and untagged copies are listed too. One snapshot per blueprint first; a failed check restores it.", Theme.Dim, 1180));
            top.Controls.Add(Dlg.Note("Exact = same code (whitespace ignored). Build stamp = the PB's first line names this project. Likely / possible = similar code, names and texts (older versions, edited copies; possible ones are not selected). " +
                                      "Confidence comes from fingerprints cached in the library index.", Theme.Dim, 1180));
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 2, 0, 4) };
            _possible = new CheckBox { Text = "Show possible matches", AutoSize = true, ForeColor = Theme.Txt, Checked = true, Margin = new Padding(0, 6, 14, 0), AccessibleName = "Show possible matches" };
            _possible.CheckedChanged += (o, e) => Fill();
            var tLikely = Theme.Button("Select all likely"); tLikely.Click += (o, e) => { _ticked.Clear(); foreach (var m in R.Matches) if (GridFinder.DefaultTick(m, Ws)) _ticked.Add(m); Fill(); };
            var tAll = Theme.Button("Select all"); tAll.Click += (o, e) => { foreach (DataGridViewRow row in _g.Rows) { var m = row.Tag as GridMatch; if (m != null && !(m.Linked != null && m.Linked.State == WsLinkState.PbMissing)) _ticked.Add(m); } Fill(); };
            tAll.AccessibleName = "Select all shown";
            new ToolTip().SetToolTip(tAll, "Select every PB listed: exact, likely and possible matches (clear the Show possible matches box first to leave those out). A recorded link whose PB is gone is never selected.");
            var tNone = Theme.Button("Select none"); tNone.Click += (o, e) => { _ticked.Clear(); Fill(); };
            bar.Controls.AddRange(new Control[] { _possible, tLikely, tAll, tNone });
            top.Controls.Add(bar);
            HeadLayout.Head(top);

            _g = Dlg.Grid();
            _g.AccessibleName = "Blueprints using the script";
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", Width = 34 });
            OrganizerForm.AddCol(_g, "bp", "Blueprint", 270);
            OrganizerForm.AddCol(_g, "pb", "Programmable block", 240);
            OrganizerForm.AddCol(_g, "conf", "Confidence", 80, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "match", "Match", 250);
            OrganizerForm.AddCol(_g, "state", "State", 250);
            OrganizerForm.AddCol(_g, "where", "Where", 200, fill: true);
            _g.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
                var m = _g.Rows[e.RowIndex].Tag as GridMatch;
                if (m == null) return;
                if (_ticked.Contains(m)) _ticked.Remove(m); else _ticked.Add(m);
                _g.Rows[e.RowIndex].Cells["tick"].Value = _ticked.Contains(m);
                Sync();
            };
            _g.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space) return;
                foreach (DataGridViewRow row in _g.SelectedRows) { var m = row.Tag as GridMatch; if (m == null) continue; if (_ticked.Contains(m)) _ticked.Remove(m); else _ticked.Add(m); row.Cells["tick"].Value = _ticked.Contains(m); }
                Sync(); e.Handled = true;
            };
            _g.CellDoubleClick += (o, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0) { var m = _g.Rows[e.RowIndex].Tag as GridMatch; if (m != null) { DialogResult = DialogResult.Cancel; F.BeginInvoke((Action)(() => F.ShowDetail(m.E))); } } };
            _g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var m = _g.Rows[e.RowIndex].Tag as GridMatch;
                if (m == null) return;
                var col = _g.Columns[e.ColumnIndex].Name;
                if (col == "conf" || col == "match")
                    e.CellStyle.ForeColor = m.Match.Kind == ScriptMatch.Kind.Exact || m.Match.Kind == ScriptMatch.Kind.Stamp ? Theme.Ok : m.Match.IsLikely ? Theme.Acc : m.Match.Kind == ScriptMatch.Kind.None ? Theme.Dim : Theme.Warn;
                if (col == "state" && m.OtherTags.Count > 0) e.CellStyle.ForeColor = Theme.Warn;
            };

            _count = Dlg.Note("", Theme.Txt, 600);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            _ok = Theme.Button("Update selected", true);
            _ok.Click += (o, e) => Confirm();
            var close = Theme.Button("Close"); close.Click += (o, e) => DialogResult = DialogResult.Cancel;
            bottom.Controls.Add(_ok); bottom.Controls.Add(close);
            if (Ws)
            {
                // v7: record / remove the link in the sidecar only (no bp.sbc write; the notes file is snapshotted first)
                _mark = Theme.Button("Record link only");
                new ToolTip().SetToolTip(_mark, "Record in each blueprint's notes file (bpo-notes.json) that the selected PBs use this workshop script. Nothing in bp.sbc changes.");
                _mark.Click += (o, e) => ConfirmLink(false);
                _unlink = Theme.Button("Unlink selected");
                new ToolTip().SetToolTip(_unlink, "Remove the recorded link of the selected PBs from the notes file. Nothing in bp.sbc changes.");
                _unlink.Click += (o, e) => ConfirmLink(true);
                bottom.Controls.Add(_unlink); bottom.Controls.Add(_mark);
            }
            bottom.Controls.Add(_count);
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
            return base.ProcessCmdKey(ref msg, keyData);   // Esc closes through CancelButton
        }

        string State(GridMatch m)
        {
            var s = new List<string>();
            if (m.Linked != null) s.Add(m.Linked.StateText);
            else if (m.Current) s.Add(Ws ? "up to date" : "same code");
            if (m.OtherLinks.Count > 0) s.Add("linked to " + string.Join(", ", m.OtherLinks));
            if (m.Tagged) s.Add("tagged " + R.Script.PbTag);
            else if (!Ws && m.OtherTags.Count == 0) s.Add("untagged");
            if (m.OtherTags.Count > 0) s.Add("tag of " + string.Join(", ", m.OtherTags));
            if (m.Stamp != null) s.Add("stamp " + m.Stamp);
            return string.Join(" · ", s);
        }

        void Fill()
        {
            _g.Rows.Clear();
            foreach (var m in R.Matches)
            {
                if (!_possible.Checked && m.Match.Kind == ScriptMatch.Kind.Similar && !m.Match.IsLikely && !_ticked.Contains(m)) continue;
                var conf = m.Match.Kind == ScriptMatch.Kind.None ? "-" : Math.Round(m.Match.Score * 100) + " %";
                var matchText = m.Match.Kind == ScriptMatch.Kind.None ? (Ws ? (m.Linked != null ? "recorded link" : "no program") : "tagged, no program") : m.Match.Text;
                var i = _g.Rows.Add(_ticked.Contains(m), m.E.RelPath ?? m.E.Name, "#" + m.Pb + " " + m.PbName, conf,
                    matchText, State(m), m.Projection ?? "");
                _g.Rows[i].Tag = m;
            }
            Sync();
        }

        void Sync()
        {
            var t = _ticked.ToList();
            var bps = t.Select(m => m.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            _count.Text = R.Summary + "\n" + Plural.N(t.Count, "PB") + " selected in " + Plural.N(bps, "blueprint");
            _ok.Text = t.Count == 0 ? "Update selected" : "Update " + Plural.N(t.Count, "PB") + " in " + Plural.N(bps, "blueprint") + "…";
            _ok.Enabled = t.Count > 0;
            if (_mark != null)
            {
                _mark.Enabled = t.Any(m => !(m.Linked != null && m.Linked.State == WsLinkState.PbMissing));
                _unlink.Enabled = t.Any(m => m.Linked != null);
            }
        }

        void Confirm()
        {
            var t = R.Matches.Where(_ticked.Contains).ToList();
            if (t.Count == 0) return;
            var bps = t.GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var other = t.Where(m => m.OtherTags.Count > 0).ToList();
            if (other.Count > 0)
            {
                var lines = other.Take(12).Select(m => "• " + (m.E.RelPath ?? m.E.Name) + "  #" + m.Pb + " '" + m.PbName + "' carries " + string.Join(", ", m.OtherTags) + " -> '" + "(default name) " + R.Script.PbTag + "'");
                var msg = Plural.N(other.Count, "selected PB") + " carry another project's tag. Replace it with " + R.Script.PbTag + "?\n\n" + string.Join("\n", lines) + (other.Count > 12 ? "\n… +" + (other.Count - 12) + " more" : "") + "\n\nNo = leave those PBs out.";
                var a = MessageBox.Show(this, msg, "Replace tags?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (a == DialogResult.Cancel) return;
                if (a == DialogResult.No) { t = t.Except(other).ToList(); bps = t.GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList(); if (t.Count == 0) return; }
                else ReplaceTags = true;
            }
            var list = string.Join("\n", bps.Take(14).Select(g => "• " + (g.First().E.RelPath ?? g.First().E.Name) + ": " + string.Join(", ", g.Select(m => "#" + m.Pb))));
            var what = Ws ? "write " + R.Script.Title + " (Script.cs) into " + Plural.N(t.Count, "PB") + " and record the link in each blueprint's notes file"
                          : "tag " + Plural.N(t.Count(m => !m.Tagged), "PB") + " with " + R.Script.PbTag + " and push the current " + R.Script.Code + " build to " + Plural.N(t.Count, "PB") + " (missing Custom Data defaults filled from recipe.json when there is one)";
            var text = "Update " + Plural.N(bps.Count, "blueprint") + ": " + what + ".\n\n" + list + (bps.Count > 14 ? "\n… +" + (bps.Count - 14) + " more" : "") +
                       "\n\nEach blueprint gets one snapshot in .history before it is written, is checked afterwards and restored if the check fails.";
            if (MessageBox.Show(this, text, "Update selected", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Picks = t;
            DialogResult = DialogResult.OK;
        }

        void ConfirmLink(bool unlink)
        {
            var t = R.Matches.Where(_ticked.Contains).ToList();
            t = unlink ? t.Where(m => m.Linked != null).ToList() : t.Where(m => !(m.Linked != null && m.Linked.State == WsLinkState.PbMissing)).ToList();
            if (t.Count == 0) return;
            var bps = t.GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var list = string.Join("\n", bps.Take(14).Select(g => "• " + (g.First().E.RelPath ?? g.First().E.Name) + ": " + string.Join(", ", g.Select(m => "#" + m.Pb))));
            var text = (unlink ? "Remove the recorded link to " : "Record in the notes file that these PBs use ") + R.Script.Title + " (workshop " + R.Script.Workshop.Id + ")" + (unlink ? " from " : ": ") +
                       Plural.N(t.Count, "PB") + " in " + Plural.N(bps.Count, "blueprint") + ".\n\n" + list + (bps.Count > 14 ? "\n… +" + (bps.Count - 14) + " more" : "") +
                       "\n\nOnly bpo-notes.json changes; bp.sbc, PB names and Custom Data stay as they are (a snapshot of the blueprint is taken first).";
            if (MessageBox.Show(this, text, unlink ? "Unlink selected" : "Record link only", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Picks = t;
            DialogResult = unlink ? DialogResult.No : DialogResult.Yes;
        }
    }
}
