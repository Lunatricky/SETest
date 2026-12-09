using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// Writes a workshop script into picked programmable blocks (found by "Find grids using this script"). Workshop scripts are not
    /// projects: no tag, no stamp, no recipe, no Custom Data change; only the PB's Program is replaced with Script.cs. Guarded like every
    /// write: snapshot to .history, save, delete bp.sbcB5, read back, restore the snapshot on a failed check.
    /// </summary>
    public static class WorkshopUpdate
    {
        public static GridUpdateResult Update(HistoryStore h, string dir, ScriptSource src, IList<int> picks, string family = null, bool dryRun = false, string relPath = null)
        {
            if (src == null || !src.IsWorkshop) throw new ArgumentException("not a workshop script");
            var text = src.Text;
            var idx = (picks ?? new int[0]).Distinct().OrderBy(i => i).ToList();
            var r = new GridUpdateResult { Dir = dir, Name = Path.GetFileName(dir.TrimEnd('\\', '/')), RelPath = relPath };
            var cu = new CodeUpdate { Code = "WS " + src.Workshop.Id, Name = src.Title, RecipeSkipped = true, RecipeNote = "workshop script: Custom Data not touched" };
            r.Codes.Add(cu);
            if (idx.Count == 0) { r.Status = cu.Status = "Skipped"; r.Message = cu.Message = "no PB picked"; return r; }
            int pbCount = 0;
            var w = GuardedWrite.Run(h, dir, "Before Update workshop script " + src.Workshop.Id, bp =>
            {
                pbCount = bp.Pbs.Count;
                foreach (var i in idx) if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("no PB #" + i + " (this blueprint has " + bp.Pbs.Count + " PBs)");
                var todo = idx.Select(i => bp.Pbs[i]).Where(b => b.Program != text).ToList();
                cu.Blocks = idx.Select(i => bp.Pbs[i]).Select(b => "#" + b.Index + " " + b.DisplayName + (b.Projected ? " (in " + b.Grid + ")" : "")).ToList();
                if (todo.Count == 0) return null;
                foreach (var b in todo) b.SetProgram(text);
                return "wrote " + src.Title + " to " + string.Join(", ", todo.Select(b => "#" + b.Index + " '" + b.DisplayName + "'"));
            }, chk =>
            {
                if (chk.Pbs.Count != pbCount) throw new InvalidDataException("check failed: " + chk.Pbs.Count + " PBs after the update, " + pbCount + " before");
                foreach (var i in idx)
                    if (chk.Pbs[i].Program != text) throw new InvalidDataException("check failed: the script read back from PB #" + i + " '" + chk.Pbs[i].DisplayName + "' differs from Script.cs");
            }, dryRun, d =>
            {
                // v7: record the link in the sidecar (after the bp.sbc write and its snapshot; a sidecar failure restores the snapshot)
                var lc = WorkshopLinks.Link(d, src.Workshop.Id, src.Title, idx, "updated");
                if (lc.Status == "Failed") throw new IOException("the workshop link could not be recorded: " + lc.Message);
            }, family);
            r.Snapshot = w.Snapshot; r.Restored = w.Restored;
            switch (w.Status)
            {
                case "Written": r.Status = cu.Status = "Updated"; break;
                case "Preview": r.Status = cu.Status = "Preview"; break;
                case "Unchanged":
                    r.Status = cu.Status = "Updated"; w.Message = "already up to date";
                    // nothing written to bp.sbc (no snapshot): still record the link in the sidecar
                    if (!dryRun)
                    {
                        var lc = WorkshopLinks.Link(dir, src.Workshop.Id, src.Title, idx, "updated", false, h);
                        if (lc.Status == "Linked") w.Message += "; " + lc.Message;
                        else if (lc.Status == "Failed") { r.Status = cu.Status = "Failed"; w.Message += "; link not recorded: " + lc.Message; }
                    }
                    break;
                default: r.Status = cu.Status = "Failed"; break;
            }
            r.Message = cu.Message = w.Message;
            return r;
        }
    }
}
