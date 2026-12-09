using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>A script the finder looks for: an open project (local build) or a workshop script.</summary>
    public class ScriptSource
    {
        /// <summary>Project code (FS) for a local project; null for a workshop script.</summary>
        public string Code;
        /// <summary>The project's PB name tag ("[FS]"); null for a workshop script.</summary>
        public string PbTag;
        public WorkshopScript Workshop;
        public string Title;
        /// <summary>The script text as it goes into a PB (local: stamp line + MDK output; workshop: Script.cs, \n line ends).</summary>
        public string Text;
        public string SourcePath;
        public bool IsWorkshop { get { return Workshop != null; } }
        ScriptMatch.Sig _sig;
        public ScriptMatch.Sig Sig { get { if (_sig == null) _sig = ScriptMatch.Compute(Text); return _sig; } }
        public string Label { get { return IsWorkshop ? Title + " (workshop " + Workshop.Id + ")" : Code + " · " + Title; } }
    }

    /// <summary>One programmable block that runs (a version of) the script.</summary>
    public class GridMatch
    {
        public BpEntry E;
        /// <summary>PB number (#N, document order with projections) as BlueprintFile and Assign script use it.</summary>
        public int Pb;
        public string PbName, Projection, Stamp;
        public ScriptMatch.Result Match;
        /// <summary>The PB name already carries the project's tag.</summary>
        public bool Tagged;
        /// <summary>Codes of other open projects whose tag the PB name carries (tagging replaces it, after a confirmation).</summary>
        public List<string> OtherTags = new List<string>();
        public int ProgChars;
        /// <summary>The PB already holds exactly this script.</summary>
        public bool Current { get { return Match != null && Match.Kind == ScriptMatch.Kind.Exact; } }
        public string Where { get { return Projection == null ? "" : Projection; } }
        /// <summary>v7: the recorded workshop link of this PB to the searched workshop script (null when not linked).</summary>
        public LinkedPb Linked;
        /// <summary>v7: the PB is recorded as running another workshop script.</summary>
        public List<string> OtherLinks = new List<string>();
        /// <summary>v9 (all-scripts scan): false when another workshop script matches this PB better; it is then not selected by default.</summary>
        public bool BestForPb = true;
        /// <summary>v9: the title of the better matching script (when BestForPb is false).</summary>
        public string BetterScript;
    }

    public class FindResult
    {
        public ScriptSource Script;
        public List<GridMatch> Matches = new List<GridMatch>();
        public int Scanned, PbsScanned, NotIndexed;
        public int Blueprints { get { return Matches.Select(m => m.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(); } }
        public string Summary
        {
            get
            {
                int ex = Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Exact), st = Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Stamp),
                    li = Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Similar && m.Match.IsLikely), po = Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Similar && !m.Match.IsLikely),
                    tg = Matches.Count(m => m.Tagged && m.Match.Kind == ScriptMatch.Kind.None);
                int lk = Matches.Count(m => m.Linked != null);
                return Plural.N(Matches.Count, "PB") + " in " + Plural.N(Blueprints, "blueprint") + ": " + (Script.IsWorkshop ? lk + " linked, " : "") + ex + " exact, " + (Script.IsWorkshop ? "" : st + " by build stamp, " + tg + " tagged (other code), ") + li + " likely, " + po + " possible"
                       + "  ·  " + PbsScanned + " PBs scanned in " + Scanned + " blueprints" + (NotIndexed > 0 ? " (" + NotIndexed + " not fingerprinted yet)" : "");
            }
        }
    }

    /// <summary>"Find grids using this script": compares the script with every cached PB fingerprint in the index (no file is read).</summary>
    public static class GridFinder
    {
        public static FindResult Find(IEnumerable<BpEntry> entries, ScriptSource script, IEnumerable<Project> projects, double min = ScriptMatch.Possible)
        {
            var res = new FindResult { Script = script };
            var ps = (projects ?? new Project[0]).ToList();
            var sig = script.Sig;
            foreach (var e in entries ?? new BpEntry[0])
            {
                if (e == null || e.Pbs == null) continue;
                res.Scanned++;
                if (!e.SigsCurrent) { res.NotIndexed++; continue; }
                for (int i = 0; i < e.Pbs.Count; i++)
                {
                    var pb = e.Pbs[i];
                    bool linkedHere = script.IsWorkshop && WorkshopLinks.Of(e.Sidecar).Any(l => WorkshopLinks.ResolveIndexed(l, e.Pbs) == i);
                    if (!pb.HasProgram && script.PbTag == null && !linkedHere) continue;
                    res.PbsScanned++;
                    var name = pb.Name ?? "";
                    bool tagged = script.PbTag != null && name.IndexOf(script.PbTag, StringComparison.OrdinalIgnoreCase) >= 0;
                    var m = pb.HasProgram ? ScriptMatch.Compare(sig, pb.Sig, pb.Code, script.Code) : new ScriptMatch.Result();
                    var links = script.IsWorkshop ? WorkshopLinks.Of(e.Sidecar).Where(l => WorkshopLinks.ResolveIndexed(l, e.Pbs) == i).ToList() : new List<WorkshopLink>();
                    var mine = links.FirstOrDefault(l => string.Equals(l.WorkshopId, script.Workshop.Id, StringComparison.OrdinalIgnoreCase));
                    if (m.Kind == ScriptMatch.Kind.None && !tagged && mine == null) continue;
                    if (m.Kind == ScriptMatch.Kind.Similar && m.Score < min && !tagged && mine == null) continue;
                    var gm = new GridMatch { E = e, Pb = i, PbName = name, Projection = pb.Projection, Stamp = pb.Stamp, Match = m, Tagged = tagged, ProgChars = pb.ProgChars };
                    if (mine != null) gm.Linked = MakeLinked(e, mine, i, script);
                    gm.OtherLinks = links.Where(l => l != mine).Select(l => l.Title ?? ("workshop " + l.WorkshopId)).ToList();
                    foreach (var p in ps)
                        if (!string.Equals(p.Code, script.Code, StringComparison.OrdinalIgnoreCase) && name.IndexOf(p.PbTag, StringComparison.OrdinalIgnoreCase) >= 0) gm.OtherTags.Add(p.Code);
                    res.Matches.Add(gm);
                }
            }
            if (script.IsWorkshop)
            {
                // recorded links whose PB is gone still show ("linked · PB missing")
                foreach (var lp in WorkshopLinks.Linked(entries, script.Workshop.Id, ScriptMatch.ExactHash(script.Text)).Where(x => x.State == WsLinkState.PbMissing))
                    res.Matches.Add(new GridMatch { E = lp.E, Pb = lp.Link.Pb, PbName = lp.Link.Name, Projection = lp.Link.Projection, Match = new ScriptMatch.Result(), Linked = lp });
            }
            res.Matches = res.Matches.OrderByDescending(m => m.Linked != null).ThenByDescending(m => m.Match.Score).ThenBy(m => m.E.RelPath ?? m.E.Name, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Pb).ToList();
            return res;
        }

        static LinkedPb MakeLinked(BpEntry e, WorkshopLink l, int i, ScriptSource script)
        {
            var lp = new LinkedPb { E = e, Link = l, Pb = i, PbInfo = e.Pbs[i] };
            var now = lp.PbInfo.ProgHash;
            if (!string.Equals(now ?? "", l.Hash ?? "", StringComparison.OrdinalIgnoreCase)) lp.State = WsLinkState.CodeChanged;
            else if (!string.Equals(now ?? "", ScriptMatch.ExactHash(script.Text) ?? "", StringComparison.OrdinalIgnoreCase)) lp.State = WsLinkState.ScriptUpdated;
            else lp.State = WsLinkState.Current;
            return lp;
        }

        /// <summary>Selected by default: exact, stamped and likely matches (a workshop script's exact copy only needs its link recorded), plus tagged PBs; never a PB tagged for another project, one linked to another script, or a link whose code the player changed.</summary>
        public static bool DefaultTick(GridMatch m, bool workshop)
        {
            if (m.OtherTags.Count > 0) return false;
            if (!m.BestForPb) return false;
            if (workshop)
            {
                if (m.Linked != null && m.Linked.State == WsLinkState.PbMissing) return false;
                // a recorded link is the index: update it when the workshop script changed; never overwrite a code the player changed after linking
                if (m.Linked != null) return m.Linked.State == WsLinkState.ScriptUpdated;
                if (m.OtherLinks.Count > 0) return false;
            }
            // already the same code: for a workshop script it only needs its link recorded (selected by default, "Update" records it without writing);
            // a local one still needs its tag
            if (m.Current) return workshop || !m.Tagged;
            return m.Tagged || m.Match.IsLikely;
        }

        /// <summary>The local build of a project as a ScriptSource (what Update scripts would write).</summary>
        public static ScriptSource ForProject(Pusher pusher, Project p, string scriptPath = null)
        {
            var ps = pusher.Prepare(p.Code, scriptPath);
            return new ScriptSource { Code = p.Code, PbTag = p.PbTag, Title = p.Name, Text = ps.Text, SourcePath = ps.SourcePath };
        }

        public static ScriptSource ForWorkshop(WorkshopScript w)
        {
            return new ScriptSource { Workshop = w, Title = w.Title, Text = w.ReadText(), SourcePath = w.Path };
        }
    }
}
