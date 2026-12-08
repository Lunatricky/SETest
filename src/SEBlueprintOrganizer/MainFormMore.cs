using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Groups, sidecars, families and recipes in the main window.</summary>
    partial class MainForm
    {
        string SelectedDir()
        {
            var gv = _ggrid.Visible ? _ggrid : _grid;
            var row = gv.CurrentRow;
            var dir = row == null ? null : row.Tag as string;
            if (dir == null)
                foreach (DataGridViewRow r in gv.Rows) if (r.Tag is string) { dir = (string)r.Tag; break; }
            if (dir == null) MessageBox.Show(this, "No blueprint row to work on. Make a test copy first (Other blueprint… → Make test copy).", OrganizerForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return dir;
        }

        /// <summary>"family Nau · ★ · tested ✓" for the grid; "MISSING" when the index saw a sidecar that is gone now.</summary>
        string SidecarText(string dir, string code, out Color c)
        {
            c = Theme.Dim;
            string err;
            var sc = Sidecar.TryLoad(dir, out err);
            if (err != null) { c = Theme.Bad; return "unreadable " + Sidecar.FileName; }
            if (sc == null)
            {
                var e = _index == null ? null : _index.Find(dir);
                if (e != null && e.SidecarMissing) { c = Theme.Bad; return "MISSING · right-click → Restore"; }
                return "none yet (made on push)";
            }
            var t = "family " + sc.Family + (sc.Canonical ? " · ★" : "");
            LastPush lp;
            if (code != null && sc.LastPushed.TryGetValue(code, out lp))
            {
                t += " · tested " + (lp.Tested == null ? "?" : lp.Tested.Value ? "✓" : "✗");
                c = lp.Tested == true ? Theme.Ok : lp.Tested == false ? Theme.Bad : Theme.Txt;
            }
            else c = Theme.Txt;
            if (sc.Tags.Count > 0) t += " · " + string.Join(", ", sc.Tags.Take(3)) + (sc.Tags.Count > 3 ? "…" : "");
            return t;
        }

        void RefreshGroup()
        {
            var g = CurrentGroup;
            _grid.Visible = false; _ggrid.Visible = true;
            var missing = new List<string>();
            var members = S.Members(g, missing);
            _lblTitle.Text = g.DisplayName + "   " + g.CodeU;
            _lblChars.Text = "members " + string.Join(" · ", g.Members);
            _lblChars.ForeColor = missing.Count > 0 ? Theme.Warn : Theme.Txt;
            _btnPushAll.Text = "Push group to matching PBs";
            _chkCd.Text = "Clear each member's own Custom Data (from its setest.json)";
            _lblTree.Text = missing.Count > 0 ? "not open: " + string.Join(", ", missing) : "";
            _lblTree.ForeColor = Theme.Warn;

            _ggrid.Rows.Clear(); _ggrid.Columns.Clear();
            _ggrid.Columns.Add("bp", "Blueprint");
            foreach (var m in members) _ggrid.Columns.Add("m_" + m.Code, m.Code);
            _ggrid.Columns.Add("sc", "Sidecar");
            var btnCol = new DataGridViewButtonColumn { Name = "act", HeaderText = "", FlatStyle = FlatStyle.Flat };
            btnCol.DefaultCellStyle.BackColor = Theme.Btn; btnCol.DefaultCellStyle.ForeColor = Theme.Txt;
            btnCol.DefaultCellStyle.SelectionBackColor = Theme.Acc; btnCol.DefaultCellStyle.SelectionForeColor = Theme.Bg;
            _ggrid.Columns.Add(btnCol);
            _ggrid.Columns["bp"].FillWeight = 150; _ggrid.Columns["bp"].DefaultCellStyle.Font = Theme.Mono;
            _ggrid.Columns["sc"].FillWeight = 140; btnCol.FillWeight = 70;
            foreach (var m in members) { _ggrid.Columns["m_" + m.Code].FillWeight = 130; _ggrid.Columns["m_" + m.Code].DefaultCellStyle.Font = Theme.Mono; }

            var dirs = P.GroupBlueprintDirs(g);
            int needTags = 0;
            if (dirs.Count == 0)
            {
                var vals = new object[_ggrid.Columns.Count];
                vals[0] = "(none yet)";
                if (vals.Length > 2) vals[1] = "Make a test copy with code " + g.CodeU + " (Other blueprint… → Make test copy)";
                int i = _ggrid.Rows.Add(vals);
                _ggrid.Rows[i].DefaultCellStyle.ForeColor = Theme.Dim;
                _ggrid.Rows[i].Cells["act"] = new DataGridViewTextBoxCell();
            }
            foreach (var dir in dirs)
            {
                var info = BlueprintFile.ReadInfo(dir);
                var vals = new object[_ggrid.Columns.Count];
                vals[0] = info.Name;
                if (info.Error != null)
                {
                    vals[1] = "unreadable: " + info.Error;
                    int bi = _ggrid.Rows.Add(vals); _ggrid.Rows[bi].DefaultCellStyle.ForeColor = Theme.Bad; _ggrid.Rows[bi].Cells["act"] = new DataGridViewTextBoxCell();
                    continue;
                }
                var colors = new Dictionary<string, Color>();
                bool isGroupBp = Path.GetFileName(dir).StartsWith(S.TestPrefix + g.CodeU + "-", StringComparison.OrdinalIgnoreCase);
                bool anyMissing = false;
                for (int k = 0; k < members.Count; k++)
                {
                    var m = members[k];
                    var tagged = info.Pbs.Where(b => b.HasTag(m.PbTag)).ToList();
                    string text; Color c;
                    if (tagged.Count == 0) { text = "no PB tagged " + m.PbTag; c = isGroupBp ? Theme.Warn : Theme.Dim; anyMissing = true; }
                    else
                    {
                        GitState gs; lock (_git) _git.TryGetValue(m.Code, out gs);
                        var b = tagged[0];
                        var pre = "#" + b.Index + (tagged.Count > 1 ? " +" + (tagged.Count - 1) : "") + " ";
                        if (b.StampCode == null) { text = pre + b.ScriptSummary; c = Theme.Dim; }
                        else if (b.StampCode != m.Code.ToUpperInvariant()) { text = pre + b.StampText + " ⚠ other script"; c = Theme.Bad; }
                        else if (gs != null && gs.Ok && b.StampSha == gs.Sha) { text = pre + b.StampSha + " ✓ current" + (b.StampText.EndsWith("+dirty") ? " (+dirty)" : ""); c = Theme.Ok; }
                        else { text = pre + b.StampSha + " ⚠ behind"; c = Theme.Warn; }
                    }
                    vals[1 + k] = text; colors["m_" + m.Code] = c;
                }
                if (anyMissing && isGroupBp) needTags++;
                Color scc;
                vals[1 + members.Count] = SidecarText(dir, null, out scc);
                vals[2 + members.Count] = "Push group";
                int ri = _ggrid.Rows.Add(vals);
                _ggrid.Rows[ri].Tag = dir;
                foreach (var kv in colors) _ggrid.Rows[ri].Cells[kv.Key].Style.ForeColor = kv.Value;
                _ggrid.Rows[ri].Cells["sc"].Style.ForeColor = scc;
            }
            _lblStamp.Text = needTags > 0 ? needTags + " blueprint(s) missing tags" : (dirs.Count > 0 ? "all " + S.TestPrefix + g.CodeU + "-* tagged" : "");
            _lblStamp.ForeColor = needTags > 0 ? Theme.Warn : Theme.Ok;
            _note.Text = "Shows " + S.TestPrefix + g.CodeU + "-* and the members' own " + S.TestPrefix + "<code>-* blueprints. PBs are matched by each member's pbTag; missing tags are left alone (Check setup… → Apply tags them).\n" +
                         "Members already at this clean commit are skipped. Custom Data clear removes only each member's own sections. Every write takes a snapshot in " + P.History.Root + " first.";
        }

        void PushGroupInteractive(string dir)
        {
            var g = CurrentGroup;
            if (g == null) return;
            if (dir == null && P.GroupBlueprintDirs(g).Count == 0)
            {
                MessageBox.Show(this, "No blueprints named " + S.TestPrefix + g.CodeU + "-* (or the members' " + S.TestPrefix + "<code>-*) in\n" + P.BlueprintsDir + "\n\nUse Other blueprint… → Make test copy and choose the group " + g.CodeU + ".", "Nothing to push to", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (CdMode == CustomDataMode.WipeAll &&
                MessageBox.Show(this, "This empties the Custom Data of EVERY block in the blueprint(s), including other scripts' settings and GPS libraries.\n\nWipe everything?", "Wipe ALL Custom Data?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            var mode = CdMode;
            Cursor = Cursors.WaitCursor;
            try
            {
                var res = P.PushGroup(g.CodeU, new PushOptions { Code = g.CodeU, Blueprint = dir, CustomData = mode, SkipCurrent = true }, new GuiDecider(this));
                var failed = res.Where(r => r.Status == PushStatus.Failed).ToList();
                if (failed.Count > 0) MessageBox.Show(this, string.Join("\n\n", failed.Select(r => r.Blueprint + " · " + r.Code + ": " + r.Message)), "Group push failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                Log.Error(ex.Message);
                MessageBox.Show(this, ex.Message, "Group push", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { Cursor = Cursors.Default; if (mode == CustomDataMode.WipeAll) _chkWipe.Checked = false; RefreshPush(); }
        }

        void AddGroup(GroupDef edit)
        {
            using (var f = new GroupForm(S, edit))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                ReloadList(f.Result);
                RestartWatcherIfOn();
                RefreshAll();
            }
        }

        string CodeFor(string dir)
        {
            string c, st;
            if (Recipes.SplitTestName(S.TestPrefix, Path.GetFileName(dir), out c, out st) && (S.Find(c) != null || S.FindGroup(c) != null)) return c;
            return CurrentGroup != null ? CurrentGroup.CodeU : Current != null ? Current.Code : null;
        }

        void OpenSetup(string dir)
        {
            if (dir == null) return;
            using (var f = new SetupForm(P, dir, CodeFor(dir)))
                f.ShowDialog(this);
            if (_index != null) _index.UpdateSidecars();
            UpdateMissingLink();
            RefreshPush();
        }

        void EditSidecar(string dir)
        {
            if (dir == null) return;
            using (var f = new SidecarForm(P, _index, dir, S.Projects, CodeFor(dir)))
                if (f.ShowDialog(this) != DialogResult.OK) return;
            if (_index != null) _index.UpdateSidecars();
            UpdateMissingLink();
            RefreshPush();
        }

        void RestoreSidecar(string dir)
        {
            if (dir == null) return;
            try
            {
                string from;
                var path = P.RestoreSidecar(_index, dir, out from);
                MessageBox.Show(this, "Restored " + path + "\nfrom " + from, "Sidecar restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (_index != null) _index.UpdateSidecars();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Restore sidecar", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            UpdateMissingLink();
            RefreshPush();
        }

        void UpdateMissingLink()
        {
            if (_index == null) return;
            var n = _index.Entries.Count(e => e.SidecarMissing);
            _missingLink.Visible = n > 0;
            _missingLink.Text = "⚠ " + n + " blueprint sidecar" + (n == 1 ? "" : "s") + " missing — restore…";
        }

        void ShowMissingSidecars()
        {
            if (_index == null) return;
            using (var f = new MissingSidecarsForm(P, _index)) f.ShowDialog(this);
            UpdateMissingLink();
            RefreshPush();
        }

        void OpenFamilies()
        {
            if (_index == null) return;
            var grp = CurrentGroup; var d = Current;
            var code = d != null ? d.Code : grp != null ? grp.CodeU : null;
            using (var f = new BlueprintChooser(_index, S.Projects, P, code, S.TestPrefix, true))
            {
                var dr = f.ShowDialog(this);
                if (dr == DialogResult.Yes && f.CopiedDir != null)
                {
                    if (f.CopiedProject == null) { _index.RefreshAsync(); RefreshAll(); OpenSetup(f.CopiedDir); return; }
                    OfferTagAndPush(f.CopiedDir, f.CopiedProject);
                    _index.RefreshAsync();
                    RefreshAll();
                    return;
                }
                if (dr != DialogResult.OK || f.Selected == null || code == null) { RefreshPush(); return; }
                var name = f.Selected;
                if (MessageBox.Show(this, "Push " + code + " into \"" + name + "\"? A backup is made first.", "Push", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (grp != null) PushGroupInteractive(Path.Combine(P.BlueprintsDir, name));
                else PushInteractive(Path.Combine(P.BlueprintsDir, name));
            }
        }
    }
}
