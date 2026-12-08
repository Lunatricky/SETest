using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>A programmable block as the "Assign script" picker shows it.</summary>
    public class PbRow
    {
        /// <summary>#N: the PB number used everywhere (--pick #N, --pb N): document order, projections included.</summary>
        public int Index;
        public string Name, Grid, Stamp;
        public bool Projected, HasProgram;
        /// <summary>Codes of the open projects whose tag the PB name carries.</summary>
        public List<string> Codes = new List<string>();
        public bool Untagged { get { return Codes.Count == 0; } }
        public string CodesText { get { return string.Join(", ", Codes); } }
    }

    /// <summary>Gives untagged programmable blocks a project's name tag (" [FS]"), so Update scripts finds them.</summary>
    public static class PbTagging
    {
        public static List<PbRow> List(string dir, IEnumerable<Project> projects)
        {
            var bp = BlueprintFile.Load(dir);
            try { return Rows(bp, projects); }
            finally { bp.Release(); Mem.Release(); }
        }

        public static List<PbRow> Rows(BlueprintFile bp, IEnumerable<Project> projects)
        {
            var ps = (projects ?? new Project[0]).ToList();
            return bp.Pbs.Select(b => new PbRow
            {
                Index = b.Index, Name = b.DisplayName, Grid = b.Grid, Projected = b.Projected, Stamp = b.StampCode == null ? null : b.StampCode + " " + b.StampSha,
                HasProgram = !string.IsNullOrWhiteSpace(b.Program), Codes = ps.Where(p => b.HasTag(p.PbTag)).Select(p => p.Code).ToList(),
            }).ToList();
        }

        /// <summary>"#0,#2", "0 2", "0;2" -> [0, 2].</summary>
        public static List<int> ParsePicks(string s)
        {
            var res = new List<int>();
            foreach (var part in (s ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int n;
                if (!int.TryParse(part.Trim().TrimStart('#'), out n) || n < 0) throw new ArgumentException("'" + part + "' is not a PB number (use #0, #1 ...)");
                if (!res.Contains(n)) res.Add(n);
            }
            return res;
        }

        /// <summary>
        /// Appends the project's tag to the name of each picked PB (snapshot first, verify, restore on failure) and records the script in the
        /// sidecar. Already tagged picks are left alone; a PB carrying another open project's tag is refused.
        /// </summary>
        public static WriteOutcome Tag(HistoryStore h, string dir, Project p, IList<int> picks, IEnumerable<Project> allProjects, bool dryRun = false, string family = null)
        {
            if (p == null) throw new ArgumentNullException("p");
            if (picks == null || picks.Count == 0) throw new ArgumentException("pick at least one PB");
            var tag = p.PbTag;
            var others = (allProjects ?? new Project[0]).Where(x => !string.Equals(x.Code, p.Code, StringComparison.OrdinalIgnoreCase)).ToList();
            var idx = picks.Distinct().OrderBy(i => i).ToList();
            int pbCount = 0;
            return GuardedWrite.Run(h, dir, "Before Assign script " + p.Code, bp =>
            {
                pbCount = bp.Pbs.Count;
                foreach (var i in idx) if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("no PB #" + i + " (this blueprint has " + bp.Pbs.Count + " PB" + (bp.Pbs.Count == 1 ? "" : "s") + ")");
                foreach (var i in idx)
                {
                    var o = others.FirstOrDefault(x => bp.Pbs[i].HasTag(x.PbTag));
                    if (o != null) throw new InvalidOperationException("PB #" + i + " '" + bp.Pbs[i].DisplayName + "' already carries " + o.PbTag + " (" + o.Code + "); one script per PB");
                }
                var todo = idx.Select(i => bp.Pbs[i]).Where(b => !b.HasTag(tag)).ToList();
                if (todo.Count == 0) return null;
                var names = todo.Select(b => "#" + b.Index + " '" + b.DisplayName + "'" + (b.Projected ? " (in " + b.Grid + ")" : "")).ToList();
                foreach (var b in todo) b.AppendTag(tag);
                return "tag " + string.Join(", ", names) + " with " + tag;
            }, chk =>
            {
                if (chk.Pbs.Count != pbCount) throw new InvalidDataException("check failed: " + chk.Pbs.Count + " PBs after tagging, " + pbCount + " before");
                foreach (var i in idx) if (!chk.Pbs[i].HasTag(tag)) throw new InvalidDataException("check failed: PB #" + i + " '" + chk.Pbs[i].DisplayName + "' has no " + tag + " after tagging");
            }, dryRun, d => RecordScript(d, p.Code), family);
        }

        static void RecordScript(string dir, string code)
        {
            string err;
            var sc = Sidecar.TryLoad(dir, out err);
            if (err != null) { Log.Warn(err + " (left as it is; script not recorded)"); return; }
            if (sc == null) return; // no sidecar: the tag in the name is enough
            if (sc.Scripts != null && sc.Scripts.Any(s => string.Equals(s, code, StringComparison.OrdinalIgnoreCase))) return;
            sc.AddScript(code);
            sc.Save(dir, null);
        }
    }
}
