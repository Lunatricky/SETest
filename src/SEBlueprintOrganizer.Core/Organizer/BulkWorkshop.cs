using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>One PB picked for one workshop script in the all-scripts window.</summary>
    public class BulkPick
    {
        public ScriptSource Script;
        public GridMatch M;
    }

    /// <summary>The result of scanning every blueprint against every subscribed workshop script: one FindResult per script that has matches.</summary>
    public class BulkFindResult
    {
        public List<FindResult> Results = new List<FindResult>();
        public int Scripts, ScriptsWithMatches, Unreadable, Scanned, PbsScanned, NotIndexed;
        public List<string> Skipped = new List<string>();
        public IEnumerable<GridMatch> All { get { return Results.SelectMany(r => r.Matches); } }
        public string Summary
        {
            get
            {
                var all = All.ToList();
                int ex = all.Count(m => m.Match.Kind == ScriptMatch.Kind.Exact), li = all.Count(m => m.Match.Kind == ScriptMatch.Kind.Similar && m.Match.IsLikely),
                    po = all.Count(m => m.Match.Kind == ScriptMatch.Kind.Similar && !m.Match.IsLikely), lk = all.Count(m => m.Linked != null);
                return Plural.N(all.Count, "PB") + " in " + Plural.N(all.Select(m => m.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "blueprint") + " for " + Plural.N(ScriptsWithMatches, "workshop script") + " (of " + Scripts + "): "
                       + lk + " linked, " + ex + " exact, " + li + " likely, " + po + " possible  ·  " + PbsScanned + " PBs scanned in " + Scanned + " blueprints"
                       + (NotIndexed > 0 ? " (" + NotIndexed + " not fingerprinted yet)" : "") + (Unreadable > 0 ? "; " + Plural.N(Unreadable, "script") + " could not be read" : "");
            }
        }
    }

    /// <summary>What a clean-up of the library would remove before linking: copies and nested projections.</summary>
    public class CleanupAdvice
    {
        public int ExactGroups, ExactCopies, NearGroups, NearCopies, NestedBlueprints, NestedProjections;
        /// <summary>Blueprints that are copies of another one (exact or near), i.e. not the baseline of their group.</summary>
        public int DuplicateCount { get { return ExactCopies + NearCopies; } }
        public bool Any { get { return DuplicateCount > 0 || NestedBlueprints > 0; } }
        /// <summary>The Duplicates tab is the better first stop (copies are removed before projections are cleared); else the Projections tab.</summary>
        public string FirstTab { get { return DuplicateCount > 0 ? "dup" : "proj"; } }

        public string Message
        {
            get
            {
                var parts = new List<string>();
                if (DuplicateCount > 0) parts.Add(Plural.N(DuplicateCount, "duplicate"));
                if (NestedBlueprints > 0) parts.Add(Plural.N(NestedBlueprints, "blueprint") + " with nested projections");
                if (parts.Count == 0) return "";
                return string.Join(" and ", parts) + ". Cleaning up first means fewer blueprints to link.";
            }
        }

        public static CleanupAdvice For(IEnumerable<BpEntry> entries, IList<DupGroup> groups = null)
        {
            var list = (entries ?? new BpEntry[0]).Where(e => e != null && e.Error == null).ToList();
            groups = groups ?? Duplicates.Find(list);
            var a = new CleanupAdvice();
            foreach (var g in groups)
            {
                var copies = g.Members.Count(m => !m.Baseline);
                if (g.Exact) { a.ExactGroups++; a.ExactCopies += copies; } else { a.NearGroups++; a.NearCopies += copies; }
            }
            foreach (var e in list.Where(x => x.NestedProj > 0)) { a.NestedBlueprints++; a.NestedProjections += e.NestedProj; }
            return a;
        }
    }

    /// <summary>The Projections tab and its CLI twin: blueprints with projections inside projections (from the index, no file read) and the bulk clean.</summary>
    public static class ProjectionsLibrary
    {
        public static List<BpEntry> WithNested(IEnumerable<BpEntry> entries)
        {
            return (entries ?? new BpEntry[0]).Where(e => e != null && e.Error == null && e.NestedProj > 0).ToList();
        }

        /// <summary>Clears the nested projections of each blueprint (one snapshot each, checked, restored on failure). A failure does not stop the others.</summary>
        public static List<KeyValuePair<BpEntry, WriteOutcome>> CleanNested(HistoryStore h, IEnumerable<BpEntry> entries, bool dryRun = false, Action<int, int, string> progress = null)
        {
            return CleanNestedBatch(h, entries, dryRun, progress, null).Items.Where(i => i.State != BatchItemState.NotStarted).Select(i => new KeyValuePair<BpEntry, WriteOutcome>(i.Item, i.Outcome)).ToList();
        }

        /// <summary>v12: the same, abortable between blueprints (the one being cleared finishes: snapshot, write, check), with done / skipped / not started.</summary>
        public static BatchResult<BpEntry> CleanNestedBatch(HistoryStore h, IEnumerable<BpEntry> entries, bool dryRun = false, Action<int, int, string> progress = null, BatchStop stop = null)
        {
            var outcomes = new Dictionary<BpEntry, WriteOutcome>();
            var res = BatchRun.Run(entries ?? new BpEntry[0], e =>
            {
                WriteOutcome o;
                try { o = Projections.Clean(h, e.Path, ProjectionClean.Nested, null, dryRun, e.Family); }
                catch (Exception ex) { o = new WriteOutcome { Dir = e.Path, Name = e.Name, Status = "Failed", Message = ex.Message }; }
                outcomes[e] = o;
                var st = !o.Ok ? BatchItemState.Failed : o.Status == "Unchanged" ? BatchItemState.Skipped : BatchItemState.Done;
                return new KeyValuePair<BatchItemState, string>(st, o.Status + (string.IsNullOrEmpty(o.Message) ? "" : ": " + o.Message));
            }, stop, (i, n, e) => { if (progress != null) progress(i, n, e.RelPath ?? e.Name); });
            foreach (var it in res.Items) { WriteOutcome o; if (outcomes.TryGetValue(it.Item, out o)) it.Outcome = o; }
            return res;
        }
    }

    /// <summary>Scans every blueprint against every subscribed workshop script in one go, and links or updates the selected PBs.</summary>
    public static class BulkWorkshop
    {
        /// <summary>
        /// Every blueprint against every workshop script, reusing the cached PB fingerprints in the index (no bp.sbc is read; a script's own
        /// fingerprint is computed once). A PB that several scripts match is selected by default only under the best one.
        /// </summary>
        public static BulkFindResult FindAll(IEnumerable<BpEntry> entries, IEnumerable<WorkshopScript> scripts, IEnumerable<Project> projects, Action<int, int, string> progress = null)
        {
            var all = (entries ?? new BpEntry[0]).Where(e => e != null).ToList();
            var ws = (scripts ?? new WorkshopScript[0]).OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ThenBy(w => w.Id, StringComparer.Ordinal).ToList();
            var bulk = new BulkFindResult { Scripts = ws.Count };
            int n = 0;
            foreach (var w in ws)
            {
                n++;
                if (progress != null) progress(n, ws.Count, w.Title);
                FindResult r;
                try { r = GridFinder.Find(all, GridFinder.ForWorkshop(w), projects); }
                catch (Exception ex) { bulk.Unreadable++; bulk.Skipped.Add(w.Title + ": " + ex.Message); continue; }
                bulk.Scanned = Math.Max(bulk.Scanned, r.Scanned); bulk.NotIndexed = Math.Max(bulk.NotIndexed, r.NotIndexed);
                bulk.PbsScanned = Math.Max(bulk.PbsScanned, r.PbsScanned);
                if (r.Matches.Count > 0) bulk.Results.Add(r);
            }
            bulk.ScriptsWithMatches = bulk.Results.Count;
            // a PB matched by several scripts: the best match keeps the default selection
            foreach (var g in bulk.Results.SelectMany(r => r.Matches.Select(m => new { R = r, M = m })).GroupBy(x => x.M.E.Path.ToLowerInvariant() + "|" + x.M.Pb).Where(g => g.Count() > 1))
            {
                var best = g.OrderByDescending(x => x.M.Linked != null && x.M.Linked.State != WsLinkState.PbMissing).ThenByDescending(x => x.M.Match.Score).First();
                foreach (var x in g.Where(x => x != best)) { x.M.BestForPb = false; x.M.BetterScript = best.R.Script.Title; }
            }
            // biggest groups first
            bulk.Results = bulk.Results.OrderByDescending(r => r.Matches.Count(m => GridFinder.DefaultTick(m, true))).ThenBy(r => r.Script.Title, StringComparer.OrdinalIgnoreCase).ToList();
            return bulk;
        }

        /// <summary>PBs picked under more than one script (they can only be linked to one).</summary>
        public static List<IGrouping<string, BulkPick>> Conflicts(IEnumerable<BulkPick> picks)
        {
            return picks.GroupBy(p => p.M.E.Path.ToLowerInvariant() + "#" + p.M.Pb).Where(g => g.Select(p => p.Script.Workshop.Id).Distinct().Count() > 1).ToList();
        }

        /// <summary>The same PB under two scripts: keeps the best match, so executors never write a PB twice.</summary>
        static List<BulkPick> Unique(IEnumerable<BulkPick> picks)
        {
            return picks.GroupBy(p => p.M.E.Path.ToLowerInvariant() + "#" + p.M.Pb).Select(g => g.OrderByDescending(p => p.M.Match.Score).First()).ToList();
        }

        /// <summary>"Record link only": one sidecar write (one snapshot) per blueprint for all its picked PBs.</summary>
        public static List<GridUpdateResult> Link(HistoryStore h, IEnumerable<BulkPick> picks, bool dryRun = false, Action<int, int, string> progress = null)
        {
            var ps = Unique(picks).Where(p => !(p.M.Linked != null && p.M.Linked.State == WsLinkState.PbMissing) && p.M.Pb >= 0).ToList();
            var groups = ps.GroupBy(p => p.M.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var res = new List<GridUpdateResult>();
            int n = 0;
            foreach (var g in groups)
            {
                var items = g.GroupBy(p => p.Script.Workshop.Id).Select(s => new WorkshopLinks.LinkItem { WorkshopId = s.Key, Title = s.First().Script.Title, Picks = s.Select(p => p.M.Pb).Distinct().ToList() }).ToList();
                var lc = WorkshopLinks.LinkMany(g.Key, items, "marked", dryRun, h);
                var e = g.First().M.E;
                res.Add(new GridUpdateResult { Dir = g.Key, Name = e.Name, RelPath = e.RelPath, Status = lc.Status, Message = lc.Message, Snapshot = lc.Snapshot });
                n++;
                if (progress != null) progress(n, groups.Count, (e.RelPath ?? e.Name) + ": " + lc.Status);
            }
            return res;
        }

        /// <summary>"Update": writes each script's Script.cs into its picked PBs (snapshot, check, restore on failure) and records the links.</summary>
        public static List<GridUpdateResult> Update(HistoryStore h, IEnumerable<BulkPick> picks, bool dryRun = false, Action<int, int, string> progress = null)
        {
            var ps = Unique(picks).Where(p => !(p.M.Linked != null && p.M.Linked.State == WsLinkState.PbMissing) && p.M.Pb >= 0).ToList();
            var groups = ps.GroupBy(p => p.M.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var res = new List<GridUpdateResult>();
            int n = 0;
            foreach (var g in groups)
            {
                var e = g.First().M.E;
                foreach (var s in g.GroupBy(p => p.Script.Workshop.Id))
                {
                    GridUpdateResult r;
                    try { r = WorkshopUpdate.Update(h, g.Key, s.First().Script, s.Select(p => p.M.Pb).Distinct().ToList(), e.Family, dryRun, e.RelPath); }
                    catch (Exception ex) { r = new GridUpdateResult { Dir = g.Key, Name = e.Name, RelPath = e.RelPath, Status = "Failed", Message = ex.Message }; }
                    r.Message = s.First().Script.Title + ": " + r.Message;
                    res.Add(r);
                }
                n++;
                if (progress != null) progress(n, groups.Count, (e.RelPath ?? e.Name) + ": " + res.Last().Status);
            }
            return res;
        }
    }
}
