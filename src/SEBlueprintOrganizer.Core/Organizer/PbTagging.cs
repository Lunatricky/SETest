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
        /// <summary>The name the game gives the block when it has no custom name ("Programmable Block", "Programmable Block 2").</summary>
        public string DefaultName;
        /// <summary>The name after tagging with the project in question: DefaultName + " " + tag.</summary>
        public string NewName;
    }

    /// <summary>A picked PB whose name carries another open project's tag; tagging it replaces that tag (needs confirmation).</summary>
    public class TagConflict
    {
        public int Index;
        public string Name, NewName;
        public List<string> OtherCodes = new List<string>();
        public override string ToString()
        {
            return "PB #" + Index + " '" + Name + "' carries " + string.Join(", ", OtherCodes) + " -> '" + NewName + "'";
        }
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
                HasProgram = !string.IsNullOrWhiteSpace(b.Program), Codes = ps.Where(p => b.HasTag(p.PbTag)).Select(p => p.Code).ToList(), DefaultName = b.DefaultName,
            }).ToList();
        }

        /// <summary>Name a PB gets when it is tagged: its default block name, then the tag ("Programmable Block [FS]"). A custom name is not kept.</summary>
        public static string TaggedName(PbBlock b, string tag) { return b.DefaultName + " " + tag; }

        /// <summary>Picked PBs that carry another open project's tag (the caller asks the user before replacing it).</summary>
        public static List<TagConflict> Conflicts(string dir, Project p, IList<int> picks, IEnumerable<Project> allProjects)
        {
            if (p == null) throw new ArgumentNullException("p");
            var others = Others(p, allProjects);
            var res = new List<TagConflict>();
            var bp = BlueprintFile.Load(dir);
            try
            {
                foreach (var i in (picks ?? new int[0]).Distinct().OrderBy(x => x))
                {
                    if (i < 0 || i >= bp.Pbs.Count) continue;
                    var b = bp.Pbs[i];
                    var oc = others.Where(x => b.HasTag(x.PbTag)).Select(x => x.Code).ToList();
                    if (oc.Count > 0) res.Add(new TagConflict { Index = i, Name = b.DisplayName, NewName = TaggedName(b, p.PbTag), OtherCodes = oc });
                }
            }
            finally { bp.Release(); Mem.Release(); }
            return res;
        }

        static List<Project> Others(Project p, IEnumerable<Project> allProjects)
        {
            return (allProjects ?? new Project[0]).Where(x => !string.Equals(x.Code, p.Code, StringComparison.OrdinalIgnoreCase)).ToList();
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
        /// Resets the name of each picked PB to its default block name and adds the project's tag ("Programmable Block [FS]"), which is what Update
        /// scripts looks for (snapshot first, verify, restore on failure), and records the script in the sidecar.
        /// A PB that already has exactly that name is left alone. A PB carrying another open project's tag is only changed when
        /// <paramref name="replaceOther"/> is true (the caller asked the user, or --force); otherwise nothing is written and the outcome is
        /// Status "NeedsConfirm" with the conflicts.
        /// </summary>
        public static WriteOutcome Tag(HistoryStore h, string dir, Project p, IList<int> picks, IEnumerable<Project> allProjects, bool dryRun = false, string family = null, bool replaceOther = false)
        {
            if (p == null) throw new ArgumentNullException("p");
            if (picks == null || picks.Count == 0) throw new ArgumentException("pick at least one PB");
            var tag = p.PbTag;
            var others = Others(p, allProjects);
            var idx = picks.Distinct().OrderBy(i => i).ToList();
            int pbCount = 0;
            var conflicts = new List<TagConflict>();
            var r = GuardedWrite.Run(h, dir, "Before Assign script " + p.Code, bp =>
            {
                pbCount = bp.Pbs.Count;
                foreach (var i in idx) if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("no PB #" + i + " (this blueprint has " + bp.Pbs.Count + " PB" + (bp.Pbs.Count == 1 ? "" : "s") + ")");
                foreach (var i in idx)
                {
                    var b = bp.Pbs[i];
                    var oc = others.Where(x => b.HasTag(x.PbTag)).Select(x => x.Code).ToList();
                    if (oc.Count > 0) conflicts.Add(new TagConflict { Index = i, Name = b.DisplayName, NewName = TaggedName(b, tag), OtherCodes = oc });
                }
                if (conflicts.Count > 0 && !replaceOther)
                    throw new TagConfirmNeeded(string.Join("; ", conflicts.Select(c => c.ToString())) + " (confirm the replacement" + (dryRun ? "" : ", or use --force") + ")");
                var todo = idx.Select(i => bp.Pbs[i]).Where(b => b.DisplayName != TaggedName(b, tag)).ToList();
                if (todo.Count == 0) return null;
                var names = todo.Select(b => "#" + b.Index + " '" + b.DisplayName + "' -> '" + TaggedName(b, tag) + "'" + (b.Projected ? " (in " + b.Grid + ")" : "")).ToList();
                foreach (var b in todo) b.SetCustomName(TaggedName(b, tag));
                return "name " + string.Join(", ", names);
            }, chk =>
            {
                if (chk.Pbs.Count != pbCount) throw new InvalidDataException("check failed: " + chk.Pbs.Count + " PBs after tagging, " + pbCount + " before");
                foreach (var i in idx)
                {
                    var b = chk.Pbs[i];
                    if (b.DisplayName != TaggedName(b, tag)) throw new InvalidDataException("check failed: PB #" + i + " is named '" + b.DisplayName + "', expected '" + TaggedName(b, tag) + "'");
                }
            }, dryRun, d => RecordScript(d, p.Code), family);
            r.Conflicts = conflicts;
            if (conflicts.Count > 0 && !replaceOther && r.Status == "Failed") { r.Status = "NeedsConfirm"; r.NeedsConfirm = true; }
            return r;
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

    /// <summary>Thrown inside the guarded write when a picked PB carries another project's tag and the replacement was not confirmed.</summary>
    class TagConfirmNeeded : Exception
    {
        public TagConfirmNeeded(string m) : base(m) { }
    }
}
