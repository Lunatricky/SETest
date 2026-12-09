using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v12: subgrid / part detection, abortable batches, tab search.</summary>
    static partial class Program
    {
        static BpEntry PartE(string name, string family, IEnumerable<long> ids, string[] grids, string hash, long ticks, int blocks)
        {
            var e = NearE(name, ids, grids, hash, ticks, blocks);
            e.Family = family; e.RelPath = name; e.Path = "C:\\x\\" + name;
            return e;
        }

        static void SubgridPartTests()
        {
            // Daniel's example: "Turret 4 railgun" = 3 grids (53 blocks); "Turret 4 railgun hinge part" = only the small-grid subgrid (45 blocks), saved later
            var full = PartE("Turret 4 railgun", "Turret 4 railgun", Range(1, 19), new[] { "g-base", "g-mid", "g-top" }, "hf", 10, 53);
            var part = PartE("Turret 4 railgun hinge part", "Turret 4 railgun", Range(1, 11), new[] { "g-top" }, "hp", 20, 45);
            var link = SubgridParts.Check(part, full);
            Check("the hinge part is a part of the full turret (by grids)", link != null && link.ByGrids && link.Part == part && link.Whole == full);
            Check("the full turret is not a part of the hinge part", SubgridParts.Check(full, part) == null);
            Eq("why text", "only the subgrid of \"Turret 4 railgun\" (1 of 3 grids)", link.Why);

            var groups = Duplicates.Find(new List<BpEntry> { full, part });
            var near = groups.FirstOrDefault(g => !g.Exact);
            Check("they are still one near group", near != null && near.Members.Count == 2, groups.Count.ToString());
            Eq("the baseline is the full turret although it is older", "Turret 4 railgun", near.Baseline.E.Name);

            var fams = DupFamilies.Build(new List<BpEntry> { full, part }, groups);
            Eq("one family listed", 1, fams.Count);
            var f = fams[0];
            var pr = f.Rows.First(r => r.E == part);
            var fr = f.Rows.First(r => r.E == full);
            Eq("the part row says Part", DupKind.Part, pr.Kind);
            Eq("the full row is the baseline", DupKind.Baseline, fr.Kind);
            Check("the baseline note says it is the full blueprint", fr.Why.Contains("the full blueprint (kept)"), fr.Why);
            Check("the part has no check box", !pr.CanSelect);
            var sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Eq("Select all duplicates selects nothing (the part is not a duplicate)", 0, DupFamilies.SelectAll(fams, sel));
            Eq("Also select older versions does not select the part", 0, DupFamilies.SelectOlder(fams, sel));
            Eq("one part counted", 1, f.PartCount);

            // block-id rule: most of the block ids in a fuller blueprint that has more grids, but the grid ids are not a subset
            var big = PartE("Big", "Big", Range(100, 40), new[] { "b1", "b2", "b3" }, "hb", 5, 400);
            var small = PartE("Small", "Small", Range(100, 36), new[] { "s1", "b2" }, "hs", 6, 60);
            var lb = SubgridParts.Check(small, big);
            Check("block-id rule: 90 % of the ids in a much bigger blueprint with more grids", lb != null && !lb.ByGrids, lb == null ? "null" : lb.Why);

            // an older version that only lost some blocks of the same grids stays a near duplicate
            var v2 = PartE("Rover_2", "Rover", Range(1, 80), new[] { "r1" }, "h2", 3, 80);
            var v3 = PartE("Rover_3", "Rover", Range(1, 100), new[] { "r1" }, "h3", 4, 100);
            Check("same grid ids, fewer blocks: not a part", SubgridParts.Check(v2, v3) == null);
            var n1 = PartE("NoGrid_1", "N", Range(1, 80), null, "n1", 3, 80);
            var n2 = PartE("NoGrid_2", "N", Range(1, 100), null, "n2", 4, 100);
            Check("no grid ids at all: not a part", SubgridParts.Check(n1, n2) == null);

            // exact copies are never parts
            var c1 = PartE("Copy", "Copy", Range(1, 10), new[] { "c1" }, "same", 1, 10);
            var c2 = PartE("Copy 2", "Copy", Range(1, 10), new[] { "c1", "c2" }, "same", 2, 10);
            Check("same grid hash: not a part", SubgridParts.Check(c1, c2) == null);
        }

        static void BatchRunTests()
        {
            var items = Enumerable.Range(1, 5).ToList();
            var stop = new BatchStop();
            var ran = new List<int>();
            var r = BatchRun.Run(items, i =>
            {
                ran.Add(i);
                if (i == 2) stop.Request();   // abort arrives while item 2 is running: item 2 still finishes
                return new KeyValuePair<BatchItemState, string>(i == 1 ? BatchItemState.Skipped : BatchItemState.Done, "");
            }, stop);
            Eq("items run: 1 and 2 only", "1,2", string.Join(",", ran));
            Check("stopped", r.Stopped);
            Eq("done", 1, r.Done);
            Eq("skipped", 1, r.Skipped);
            Eq("not started", 3, r.NotStarted);
            Eq("summary", "Stopped after 2 of 5: 1 done, 1 skipped, 3 not started", r.Summary());

            var r2 = BatchRun.Run(items, i =>
            {
                if (i == 3) throw new InvalidOperationException("boom");
                return new KeyValuePair<BatchItemState, string>(BatchItemState.Done, "");
            });
            Check("no stop: not stopped", !r2.Stopped);
            Eq("a failing item is failed and the batch goes on", "4/1/0", r2.Done + "/" + r2.Failed + "/" + r2.NotStarted);
            Eq("finished summary", "Finished: 4 done, 1 skipped (1 failed), 0 not started", r2.Summary());

            var pre = new BatchStop(); pre.Request();
            var r3 = BatchRun.Run(items, i => new KeyValuePair<BatchItemState, string>(BatchItemState.Done, ""), pre);
            Eq("stop before the start: nothing started", 5, r3.NotStarted);
        }

        static void TabSearchTests()
        {
            Check("empty query matches", TabSearch.Matches("", "a"));
            Check("name", TabSearch.Matches("turr", "Turret 4 railgun", null, "Ships"));
            Check("folder", TabSearch.Matches("ships", "Turret", null, "Ships/Old"));
            Check("why", TabSearch.Matches("subgrid", "x", "only the subgrid of y"));
            Check("all words must match", !TabSearch.Matches("turr missing", "Turret", "Ships"));
            Check("words may be in different texts", TabSearch.Matches("turr ships", "Turret", "Ships"));
        }

        /// <summary>v12: abort on the real batch paths (batch delete, clear nested projections) in the test sandbox.</summary>
        static void BatchAbortPathTests()
        {
            var root = Path.Combine(Tmp, "v12abort");
            var h = Store(root);
            var p = new Pusher(new AppSettings { BlueprintsDir = h.LocalRoot }) { History = h };
            var names = new[] { "Abort A", "Abort B", "Abort C", "Abort D" };
            var dirs = names.Select(n => WriteBp(Path.Combine(h.LocalRoot, n), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)))).ToList();
            var list = dirs.Select(d => BlueprintIndex.Parse(d)).ToList();
            var stop = new BatchStop();
            var res = new BatchResult<BpEntry>();
            int calls = 0;
            p.DeleteBlueprints(list, msg => { if (++calls == 1) stop.Request(); }, stop, res);   // abort arrives while the first blueprint is being deleted
            Eq("delete: the first blueprint is deleted (it finishes), the rest not started", "1/3", res.Done + "/" + res.NotStarted);
            Check("delete: stopped", res.Stopped);
            Check("delete: the deleted one is gone and has a snapshot", !Directory.Exists(dirs[0]) && h.List().Any(x => x.Blueprint == "Abort A"));
            Check("delete: the others are still there, untouched", dirs.Skip(1).All(Directory.Exists));
            Eq("delete: summary", "Stopped after 1 of 4: 1 done, 0 skipped, 3 not started", res.Summary());

            // clear nested projections
            var root2 = Path.Combine(Tmp, "v12abortproj");
            var h2 = Store(root2);
            var arm = Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0);
            Func<string, string> make = name => WriteBp(Path.Combine(h2.LocalRoot, name), Grid("Carrier", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0),
                Projector("Printer", 1, Grid("Missile", "0", arm, Projector("Inner printer", 1, Grid("Bomblet", "0", arm, arm))))));
            var pdirs = new[] { make("Carrier A"), make("Carrier B"), make("Carrier C") };
            var rows = ProjectionsLibrary.WithNested(pdirs.Select(d => { var e = BlueprintIndex.Parse(d); e.RelPath = LibraryScan.RelPath(h2.LocalRoot, d); return e; }).ToList());
            Eq("three blueprints with nested projections", 3, rows.Count);
            var stop2 = new BatchStop();
            var b2 = ProjectionsLibrary.CleanNestedBatch(h2, rows, false, (i, n, t) => { if (i == 1) stop2.Request(); }, stop2);
            Eq("clean: first cleared, two not started", "1/2", b2.Done + "/" + b2.NotStarted);
            Check("clean: the cleared one has no nested projections and a snapshot", BlueprintIndex.Parse(rows[0].Path).NestedProj == 0 && b2.Items[0].Outcome != null && b2.Items[0].Outcome.Snapshot != null);
            Check("clean: the others keep their nested projections", rows.Skip(1).All(e => BlueprintIndex.Parse(e.Path).NestedProj == 1));
        }

        static void DockedTests()
        {
            // same family (grid identity puts the hinge part into "Turret 4 railgun"): "Part of"
            var full = PartE("Turret 4 railgun", "Turret 4 railgun", Range(1, 19), new[] { "g-base", "g-mid", "g-top" }, "hf", 10, 53);
            var part = PartE("Turret 4 railgun hinge part", "Turret 4 railgun", Range(1, 11), new[] { "g-top" }, "hp", 20, 45);
            // different family: a miner sitting inside a big base
            var baseB = PartE("Big base", "Big base", Range(500, 60), new[] { "bb1", "bb2", "bb3", "bb4" }, "hbb", 30, 5000);
            var miner = PartE("Atmo miner", "Atmo miner", Range(500, 12), new[] { "bb3" }, "hm", 31, 240);
            var all = new List<BpEntry> { full, part, baseB, miner };
            var groups = Duplicates.Find(all);
            var fams = DupFamilies.Build(all, groups);
            var rows = fams.SelectMany(f => f.Rows).ToList();
            var pr = rows.First(r => r.E == part && !r.Companion);
            var mr = rows.First(r => r.E == miner && !r.Companion);
            Eq("same family: the hinge part is 'Part of'", DupKind.Part, pr.Kind);
            Eq("different family: the miner is 'Docked in'", DupKind.Docked, mr.Kind);
            Eq("status text part", "Part of Turret 4 railgun", SubgridParts.StatusText(pr.PartOf));
            Eq("status text docked", "Docked in Big base", SubgridParts.StatusText(mr.PartOf));
            var mf = fams.First(f => f.Rows.Contains(mr));
            Eq("the docked one stays in its own family", "Atmo miner", mf.Name);
            var comp = mf.Rows.FirstOrDefault(r => r.Companion && r.E == baseB);
            Check("the full blueprint (Big base) is listed alongside the docked one", comp != null);
            Check("the companion says it is the full blueprint", comp != null && comp.Why.Contains("the full blueprint (kept)") && comp.Why.Contains("docked in it"), comp == null ? "" : comp.Why);
            Check("docked: no check box", !mr.CanSelect);
            Check("companion: no check box", comp != null && !comp.CanSelect);
            var sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DupFamilies.SelectAll(fams, sel); DupFamilies.SelectOlder(fams, sel);
            Check("Select all duplicates / older versions never select a docked one or a companion", !sel.Contains(miner.Path) && !sel.Contains(baseB.Path) && !sel.Contains(part.Path));
            Eq("docked counted in its family", 1, mf.DockedCount);
        }

        static void TabFilterTests()
        {
            var d = new DupFilters();
            var full = PartE("Turret 4 railgun", "Turret 4 railgun", Range(1, 19), new[] { "g-base", "g-mid", "g-top" }, "hf", 10, 53);
            var part = PartE("Turret 4 railgun hinge part", "Turret 4 railgun", Range(1, 11), new[] { "g-top" }, "hp", 20, 45);
            var all = new List<BpEntry> { full, part };
            var fams = DupFamilies.Build(all, Duplicates.Find(all));
            var pr = fams.SelectMany(f => f.Rows).First(r => r.E == part);
            Check("no filter: everything passes", d.Passes(pr, false));
            d.Type.Selected.Add(DupFilters.Docked);
            Check("type docked: a 'Part of' row is hidden", !d.Passes(pr, false));
            d.Type.Selected.Add(DupFilters.Part);
            Check("type part of (or docked): the part row is shown", d.Passes(pr, false));
            d.Matched.Selected.Add(DupFilters.ByBlocks);
            Check("matched by blocks: a grid-subset part is hidden", !d.Passes(pr, false));
            d.Matched.Selected.Clear(); d.Matched.Selected.Add(DupFilters.ByGrid);
            Check("matched by grid: the grid-subset part is shown", d.Passes(pr, false));
            d.SelectedOnly = true;
            Check("selected only: an unselected row is hidden", !d.Passes(pr, false));
            Check("selected only: a selected row is shown", d.Passes(pr, true));
            Eq("folder: local", "local", DupFilters.FolderOf("Ships/Nau"));
            Eq("folder: workshop", "Workshop", DupFilters.FolderOf("Workshop/123/Nau"));
            Eq("chip text", "Type: part of, docked in", d.Type.ChipText);

            var h = new HistoryFilters();
            Eq("trigger delete", "delete", HistoryFilters.ActionOf("Before delete of Nau"));
            Eq("trigger move", "move", HistoryFilters.ActionOf("Before move to Ships"));
            Eq("trigger notes", "notes", HistoryFilters.ActionOf("Before saving notes"));
            Eq("trigger restore", "restore", HistoryFilters.ActionOf("Before restore of Nau"));
            Eq("trigger edit", "edit", HistoryFilters.ActionOf("Before Update scripts"));
            var s1 = new SnapshotInfo { Trigger = "Before delete of Nau", Created = "2026-12-01T10:00:00Z" };
            h.Action.Selected.Add(HistoryFilters.Delete);
            Check("history action delete passes", h.Passes(s1, true));
            h.From = new DateTime(2026, 12, 5);
            Check("history date from later: hidden", !h.Passes(s1, true));
            h.From = null; h.GoneOnly = true;
            Check("gone only: existing blueprint hidden", !h.Passes(s1, true));
            Check("gone only: missing blueprint shown", h.Passes(s1, false));

            var p = new ProjectionFilters();
            var e = new BpEntry { Name = "Carrier", RelPath = "Ships/Carrier" };
            var st = new ProjectionStats { Depth = 2, Projectors = 3, ProjectedSize = "Small" };
            Check("no projection filter: passes", p.Passes(e, st));
            p.Depth.Selected.Add(ProjectionFilters.D2);
            Check("depth 2 passes", p.Passes(e, st));
            p.Projectors.Selected.Add(ProjectionFilters.P6);
            Check("projectors 6+ hides 3", !p.Passes(e, st));
            p.Projectors.Selected.Clear();
            p.Size.Selected.Add(ProjectionFilters.Large);
            Check("size Large hides Small", !p.Passes(e, st));
        }
    }
}
