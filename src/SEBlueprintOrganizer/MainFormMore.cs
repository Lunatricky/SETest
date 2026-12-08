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
            var gv = _grid;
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

        string CodeFor(string dir)
        {
            string c, st;
            if (Recipes.SplitTestName(S.TestPrefix, Path.GetFileName(dir), out c, out st) && S.Find(c) != null) return c;
            return Current != null ? Current.Code : null;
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
                MessageBox.Show(this, "Restored " + path + "\nfrom " + from, "Notes file restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (_index != null) _index.UpdateSidecars();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Restore notes file", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            UpdateMissingLink();
            RefreshPush();
        }

        void UpdateMissingLink()
        {
            if (_index == null) return;
            var n = _index.Entries.Count(e => e.SidecarMissing);
            _missingLink.Visible = n > 0;
            _missingLink.Text = "⚠ " + n + " blueprint notes file" + (n == 1 ? "" : "s") + " missing — restore…";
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
            var d = Current;
            var code = d != null ? d.Code : null;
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
                PushInteractive(Path.Combine(P.BlueprintsDir, name));
            }
        }
    }
}
