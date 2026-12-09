using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v9: block-id sketch, the EntityId near-duplicate rule, projection statistics in the index. All in %TEMP%\bpo-tests.</summary>
    static partial class Program
    {
        static IEnumerable<long> Range(long from, int count) { for (int i = 0; i < count; i++) yield return from + i; }

        static BpEntry NearE(string name, IEnumerable<long> ids, string[] grids, string hash, long ticks, int blocks = 0)
        {
            int n;
            var sk = BlockIdSketch.Build(ids.Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            return new BpEntry { Name = name, Path = "C:\\x\\" + name, RelPath = name, Blocks = blocks > 0 ? blocks : n, GridHash = hash, SbcTicks = ticks, IdCount = n, IdSketch = BlockIdSketch.Encode(sk), GridIds = grids == null ? null : string.Join(",", grids) };
        }

        static void BlockIdSketchTests()
        {
            Eq("hash is stable", BlockIdSketch.HashId("123456789012345"), BlockIdSketch.HashId("123456789012345"));
            Check("different ids hash differently", BlockIdSketch.HashId("1") != BlockIdSketch.HashId("2"));
            Eq("empty id -> 0", 0u, BlockIdSketch.HashId(""));
            int n;
            var small = BlockIdSketch.Build(Range(1, 100).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            Check("100 ids: all kept, sorted", n == 100 && small.Length == 100 && small.SequenceEqual(small.OrderBy(x => x)));
            var big = BlockIdSketch.Build(Range(1, 5000).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            Check("5000 ids: K kept, count exact", n == 5000 && big.Length == BlockIdSketch.K);
            Check("encode/decode round trip", BlockIdSketch.Decode(BlockIdSketch.Encode(big)).SequenceEqual(big));
            Check("bad base64 -> empty", BlockIdSketch.Decode("###").Length == 0);
            double shared; bool exact; int samples;
            var a = BlockIdSketch.Build(Range(1, 100).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            var b = BlockIdSketch.Build(Range(51, 100).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            var c = BlockIdSketch.Containment(a, 100, b, 100, out shared, out exact, out samples);
            Check("exact sets: 50 of 100 shared", exact && Math.Abs(c - 0.5) < 1e-9 && Math.Abs(shared - 50) < 1e-9, c + "/" + shared);
            var bx = BlockIdSketch.Build(Range(1, 5000).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            var by = BlockIdSketch.Build(Range(2001, 5000).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            c = BlockIdSketch.Containment(bx, 5000, by, 5000, out shared, out exact, out samples);
            Check("big sets: 3000 of 5000 shared (60 %) estimated within 12 points", !exact && Math.Abs(c - 0.6) < 0.12 && samples >= 100, c + "/" + samples);
            Check("estimated shared count near 3000", Math.Abs(shared - 3000) < 700, shared.ToString());
            var z = BlockIdSketch.Build(Range(100000, 5000).Select(i => BlockIdSketch.HashId(i.ToString())), out n);
            c = BlockIdSketch.Containment(bx, 5000, z, 5000, out shared, out exact, out samples);
            Check("unrelated big sets: ~0", c < 0.05, c.ToString());
            c = BlockIdSketch.Containment(new uint[0], 0, a, 100, out shared, out exact, out samples);
            Eq("empty sketch -> 0", 0.0, c);
        }

        static void NearDuplicateTests()
        {
            var A = NearE("Nau", Range(1, 100), null, "h1", 30); A.Canonical = true;
            var Twin = NearE("Nau (copy)", Range(1, 100), null, "h1", 20);                               // exact twin of A
            var Edited = NearE("Zeta", Range(1, 60).Concat(Range(1000, 40)), null, "h2", 10);            // 60 % of A's ids, another name entirely
            var SameNameOnly = NearE("Nau V2", Range(5000, 100), null, "h3", 40);                       // similar name, no shared id
            var Little = NearE("Little part", Range(61, 20).Concat(Range(9000, 100)), null, "h4", 5);    // 20 of its 120 ids = 17 %
            var Sub = NearE("Sub assembly", Range(1, 40), null, "h5", 6);                               // every id is in Nau (100 % of the smaller one), but 40 of 100 blocks: under the half-size cut
            var SubOk = NearE("Half size edit", Range(1, 55), null, "h9", 4);                            // every id is in Nau, 55 of 100 blocks: over the cut
            var G1 = NearE("Grid one", Range(20000, 30), new[] { "777", "778" }, "h6", 7);
            var G2 = NearE("Grid two", Range(30000, 50), new[] { "779", "777" }, "h7", 8);               // shares grid EntityId 777 only
            var Lone = NearE("Lone", Range(40000, 50), new[] { "1" }, "h8", 9);
            var all = new List<BpEntry> { A, Twin, Edited, SameNameOnly, Little, Sub, SubOk, G1, G2, Lone };
            var groups = Duplicates.Find(all);
            var near = groups.Where(g => !g.Exact).ToList();
            Eq("one exact group (Nau + copy)", 1, groups.Count(g => g.Exact));
            var nau = near.FirstOrDefault(g => g.Members.Any(m => m.E == A));
            Check("Nau near group: Nau, Zeta, Half size edit (not Sub assembly: under half the blocks)", nau != null && nau.Members.Count == 3 && nau.Members.Any(m => m.E == Edited) && nau.Members.Any(m => m.E == SubOk) && !nau.Members.Any(m => m.E == Sub), nau == null ? "none" : string.Join(",", nau.Members.Select(m => m.E.Name)));
            Check("baseline is the canonical one", nau.Baseline.E == A);
            Check("the exact twin is not repeated in the near group", !nau.Members.Any(m => m.E == Twin));
            Check("similar name, different ids: not near", !near.Any(g => g.Members.Any(m => m.E == SameNameOnly)));
            Check("17 % shared: not near", !near.Any(g => g.Members.Any(m => m.E == Little)));
            var grid = near.FirstOrDefault(g => g.Members.Any(m => m.E == G1));
            Check("shared grid EntityId: near, whatever the ids", grid != null && grid.Members.Any(m => m.E == G2) && grid.Members.Count == 2);
            Check("why mentions the grid id", grid.Members.Any(m => m.Why != null && m.Why.Contains("grid EntityId")));
            Check("why mentions the share of block ids", nau.Members.Any(m => m.Why != null && m.Why.Contains("block ids")));
            Check("lone blueprint is in no group", !groups.Any(g => g.Members.Any(m => m.E == Lone)));
            Eq("two near groups", 2, near.Count);
            // half-size cut: same ids but very different block counts (a part of a bigger build) is not near
            var X = NearE("X", Range(1, 100), null, "x1", 1, 100); var Y = NearE("Y", Range(1, 60).Concat(Range(500, 400)), null, "y1", 2, 460);
            Check("block counts 100 vs 460: not near (under half the blocks, though 60 % of the ids are shared)", Duplicates.Find(new[] { X, Y }).Count(g => !g.Exact) == 0);
            var X2 = NearE("X2", Range(1, 100), null, "x2", 1, 100); var Y2 = NearE("Y2", Range(1, 60).Concat(Range(500, 140)), null, "y2", 2, 200);
            Check("block counts 100 vs 200: near (exactly half)", Duplicates.Find(new[] { X2, Y2 }).Count(g => !g.Exact) == 1);
            var X3 = NearE("X3", Range(1, 100), null, "x3", 1, 100); var Y3 = NearE("Y3", Range(1, 60).Concat(Range(500, 141)), null, "y3", 2, 201);
            Check("block counts 100 vs 201: not near (just under half)", Duplicates.Find(new[] { X3, Y3 }).Count(g => !g.Exact) == 0);
            // the cut also applies to a shared grid EntityId
            var GA = NearE("Smaller with the grid", Range(1, 40), new[] { "555" }, "ga", 1); var GB = NearE("Big ship with the grid", Range(1, 400), new[] { "555" }, "gb", 2);
            Check("shared grid EntityId, but 40 vs 400 blocks: not near", Duplicates.Find(new[] { GA, GB }).Count(g => !g.Exact) == 0);
            var GC = NearE("Half of the big ship", Range(1, 200), new[] { "555" }, "gc", 2);
            Check("shared grid EntityId, 200 vs 400 blocks: near", Duplicates.Find(new[] { GC, GB }).Count(g => !g.Exact) == 1);
            Check("size cut constant 0.50", Math.Abs(EntityIdMatcher.MinBlockCountRatio - 0.50) < 1e-9);
            // big blueprints (sketched, not exact)
            var B1 = NearE("Big 1", Range(1, 5000), null, "b1", 1); var B2 = NearE("Big 2", Range(2001, 5000), null, "b2", 2); var B3 = NearE("Big 3", Range(100000, 5000), null, "b3", 3);
            var B4 = NearE("Big 4", Range(-4499, 5000), null, "b4", 4);   // ids 1..500 shared with Big 1 (10 %), none with Big 2
            var bg = Duplicates.Find(new[] { B1, B2, B3, B4 }).Where(g => !g.Exact).ToList();
            Check("big: 60 % shared is near, unrelated and 10 % are not", bg.Count == 1 && bg[0].Members.Count == 2 && bg[0].Members.Any(m => m.E == B1) && bg[0].Members.Any(m => m.E == B2), string.Join(";", bg.Select(g => string.Join(",", g.Members.Select(m => m.E.Name)))));
            // a small blueprint inside a big one is found through the sketch
            var Small = NearE("Small", Range(1, 150), null, "s1", 5);
            Check("150 ids all inside a 5000-id blueprint: not near (half-size cut)", Duplicates.Find(new[] { B1, Small }).Count(g => !g.Exact) == 0);
            // pairs and the legacy comparison
            Eq("pairs: Nau-Zeta, Nau-SubOk, Zeta-SubOk, Sub assembly-SubOk (55 % of each other), Grid one-two (Sub assembly is cut from Nau by size)", 5, Duplicates.NearPairs(all.Where(e => e != Twin)).Count);
            var legacy = LegacyNameRule.Pairs(new[] { A, Twin, SameNameOnly, Little });
            Check("legacy rule paired the similar names only when blocks are within 10 %", legacy.Count == 0 || legacy.All(p => NameKey.Similar(p.Item1.Name, p.Item2.Name)));
            // pluggable matcher
            var none = new NeverMatcher();
            Eq("a custom matcher decides", 0, Duplicates.Find(new[] { A, Edited }, none).Count(g => !g.Exact));
            Check("constants", Math.Abs(EntityIdMatcher.MinSharedBlockFraction - 0.30) < 1e-9 && EntityIdMatcher.MinSharedGridIds == 1);
            // nothing to compare: entries from an older index (no ids) are never near
            var old1 = new BpEntry { Name = "Old", Path = "C:\\o", RelPath = "o", GridHash = "o1" }; var old2 = new BpEntry { Name = "Old 2", Path = "C:\\o2", RelPath = "o2", GridHash = "o2" };
            Eq("no ids: no near group", 0, Duplicates.Find(new[] { old1, old2 }).Count);
        }

        class NeverMatcher : IDuplicateMatcher
        {
            public string Name { get { return "never"; } }
            public NearMatch Compare(BpEntry a, BpEntry b) { return new NearMatch(); }
            public IEnumerable<ulong> BlockingKeys(BpEntry e) { return null; }
        }

        static void IndexProjectionStatsTests()
        {
            var root = Path.Combine(Tmp, "v9stats");
            var plain = WriteBp(Path.Combine(root, "plain"), GridWithId(4242, "Ship", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, null, 501), Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 1, 0, 0, null, null, 502), Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 2, 0, 0)));
            var e = BlueprintIndex.Parse(plain);
            Eq("blocks", 3, e.Blocks);
            Eq("two block ids (the third has none)", 2, e.IdCount);
            Check("sketch stored", !string.IsNullOrEmpty(e.IdSketch) && e.IdValues.Length == 2);
            Eq("grid id", "4242", e.GridIds);
            Check("no projections", e.ProjBlocks == 0 && e.NestedProj == 0 && e.NestedProjBlocks == 0 && e.NestedProjBytesEstimate == 0);
            var arm = Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0, null, null, 9001);
            var carrier = WriteBp(Path.Combine(root, "carrier"), Grid("Carrier", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, null, 11),
                Projector("Printer", 1, Grid("Missile", "0", arm, Projector("Inner printer", 1, Grid("Bomblet", "0", arm, arm), Grid("Bomblet 2", "0", arm)))), Projector("Spare", 2)));
            var c = BlueprintIndex.Parse(carrier);
            Check("projected blocks are not counted as blocks or ids", c.Blocks == 3 && c.IdCount == 1, c.Blocks + "/" + c.IdCount);
            Check("projected grids' ids are not grid ids", c.GridIds != null && !c.GridIds.Contains(","), c.GridIds);
            Check("projected blocks: Missile 2 (a block and the inner projector) + 3 nested = 5, nested 3", c.ProjBlocks == 5 && c.NestedProjBlocks == 3, c.ProjBlocks + "/" + c.NestedProjBlocks);
            Eq("one nested projection (the inner projector's)", 1, c.NestedProj);
            Check("estimated nested size > 0 and below the file", c.NestedProjBytesEstimate > 0 && c.NestedProjBytesEstimate < c.SbcSize, c.NestedProjBytesEstimate + " of " + c.SbcSize);
            var rows = Projections.List(carrier);
            Eq("agrees with the projector list: nested plan", c.NestedProj, Projections.Plan(rows, ProjectionClean.Nested).Count);
        }

        // ---------- bulk workshop, projections library, advice, script sort ----------

        static WorkshopScript WsDir(string root, string id, string title, string text)
        {
            var d = Path.Combine(root, "ws", id); Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "Script.cs"), text);
            var w = WorkshopScripts.Probe(d); w.Title = title;
            return w;
        }

        static void BulkWorkshopTests()
        {
            var root = Path.Combine(Tmp, "v9bulk");
            var h = Store(root);
            var local = h.LocalRoot;
            Func<string, string> X = t => System.Security.SecurityElement.Escape(t);
            var alpha = WsFake("Alpha", 40, 1); var alphaOld = WsFake("Alpha", 30, 3); var beta = WsFake("Beta", 40, 2);
            var wa = WsDir(root, "9101", "Alpha script", alpha); var wb = WsDir(root, "9102", "Beta script", beta);
            var a = WriteBp(Path.Combine(local, "Ships", "A"), Grid("A", "0", Pb("Sorter", 1, X(alpha)), Pb("Old sorter", 2, X(alphaOld)), Pb("Nav", 3, X(beta)), Pb("Other", 4, "void Main(){}")));
            var b = WriteBp(Path.Combine(local, "Ships", "B"), Grid("B", "0", Pb("Sorter", 1, X(alpha))));
            var c = WriteBp(Path.Combine(local, "Ships", "C"), Grid("C", "0", Pb("Nothing", 1, "void Main(){}")));
            var entries = new[] { a, b, c }.Select(d => { var e = BlueprintIndex.Parse(d); e.RelPath = LibraryScan.RelPath(local, d); return e; }).ToList();
            BlueprintIndex.ReadSidecars(entries);
            var res = BulkWorkshop.FindAll(entries, new[] { wa, wb }, new List<Project>());
            Eq("two scripts have matches", 2, res.ScriptsWithMatches);
            Check("scanned 3 blueprints", res.Scanned == 3, res.Scanned.ToString());
            var ra = res.Results.First(r => r.Script.Workshop.Id == "9101"); var rb = res.Results.First(r => r.Script.Workshop.Id == "9102");
            Check("Alpha: exact in A#0 and B#0, older copy in A#1 (likely)", ra.Matches.Count == 3 && ra.Matches.Count(m => m.Match.Kind == ScriptMatch.Kind.Exact) == 2 && ra.Matches.Any(m => m.E.Path == a && m.Pb == 1 && m.Match.IsLikely), ra.Summary);
            Check("Beta: exact in A#2 only", rb.Matches.Count == 1 && rb.Matches[0].Pb == 2 && rb.Matches[0].Current);
            Check("exact and likely are selected by default, even unlinked (their link is recorded)", ra.Matches.All(m => GridFinder.DefaultTick(m, true)) && GridFinder.DefaultTick(rb.Matches[0], true));
            Check("summary", res.Summary.Contains("2 workshop scripts") && res.Summary.Contains("exact"), res.Summary);
            // a PB two scripts match equally: selected under one only
            var twin = WsDir(root, "9103", "Alpha twin", alpha);
            var res2 = BulkWorkshop.FindAll(entries, new[] { wa, twin }, new List<Project>());
            var onB = res2.All.Where(m => m.E.Path == b).ToList();
            Check("same PB under two scripts: exactly one keeps the default selection", onB.Count == 2 && onB.Count(m => GridFinder.DefaultTick(m, true)) == 1 && onB.Count(m => m.BestForPb) == 1 && onB.Any(m => m.BetterScript != null));
            var conf = BulkWorkshop.Conflicts(res2.Results.SelectMany(r => r.Matches.Where(m => m.E.Path == b).Select(m => new BulkPick { Script = r.Script, M = m })).ToList());
            Eq("selected under two scripts is a conflict", 1, conf.Count);
            // link: one snapshot and one notes write per blueprint, two scripts at once
            var picks = new List<BulkPick>();
            foreach (var r in res.Results) foreach (var m in r.Matches) if (m.E.Path == a && GridFinder.DefaultTick(m, true)) picks.Add(new BulkPick { Script = r.Script, M = m });
            Eq("A: 3 PBs picked (two Alpha, one Beta)", 3, picks.Count);
            var sbc = File.ReadAllBytes(Path.Combine(a, "bp.sbc"));
            var dry = BulkWorkshop.Link(h, picks, true);
            Check("dry run: preview, nothing written", dry.Count == 1 && dry[0].Status == "Preview" && !Sidecar.Exists(a));
            var lk = BulkWorkshop.Link(h, picks);
            Check("linked in one write with one snapshot", lk.Count == 1 && lk[0].Status == "Linked" && lk[0].Snapshot != null, lk.Count > 0 ? lk[0].ToString() : "none");
            var sc = Sidecar.Load(a);
            Check("notes file holds 3 links to two scripts", sc.WorkshopLinks.Count == 3 && sc.WorkshopLinks.Select(l => l.WorkshopId).Distinct().Count() == 2);
            Check("bp.sbc untouched by link only", File.ReadAllBytes(Path.Combine(a, "bp.sbc")).SequenceEqual(sbc));
            Eq("again: unchanged", "Unchanged", BulkWorkshop.Link(h, picks)[0].Status);
            // linked-and-current is no longer selected; the older copy (linked, script updated) is
            BlueprintIndex.ReadSidecars(entries);
            var res3 = BulkWorkshop.FindAll(entries, new[] { wa, wb }, new List<Project>());
            var cur = res3.All.Where(m => m.E.Path == a).ToDictionary(m => m.Pb);
            Check("after linking: exact ones are linked and current (not selected), the older copy is linked with an updated script (selected)",
                !GridFinder.DefaultTick(cur[0], true) && !GridFinder.DefaultTick(cur[2], true) && cur[1].Linked != null && cur[1].Linked.State == WsLinkState.ScriptUpdated && GridFinder.DefaultTick(cur[1], true));
            // update writes the script text and records the link
            var upd = BulkWorkshop.Update(h, res3.All.Where(m => m.E.Path == a && GridFinder.DefaultTick(m, true)).Select(m => new BulkPick { Script = res3.Results.First(r => r.Matches.Contains(m)).Script, M = m }).ToList());
            Check("update: the older Alpha copy now holds Alpha", upd.Count == 1 && upd[0].Ok, upd.Count > 0 ? upd[0].ToString() : "none");
            var bp = BlueprintFile.Load(a);
            Check("PB #1 program is the workshop script", bp.Pbs[1].Program == alpha && bp.Pbs[1].DisplayName == "Old sorter");
            bp.Release();
        }

        static void CleanupAdviceTests()
        {
            var e1 = NearE("A", Range(1, 50), null, "h1", 3); var e2 = NearE("A copy", Range(1, 50), null, "h1", 2);              // exact copy
            var e3 = NearE("B", Range(100, 50), null, "h2", 3); var e4 = NearE("B edited", Range(100, 30).Concat(Range(500, 30)), null, "h3", 2);   // near
            var e5 = NearE("C", Range(900, 50), null, "h4", 3); e5.NestedProj = 2; e5.NestedProjBlocks = 10;
            var clean = new[] { e1, e3, e5 }.ToList(); clean.Remove(e5);
            Check("a clean library: no advice", !CleanupAdvice.For(new[] { e1, e3 }).Any && CleanupAdvice.For(new[] { e1, e3 }).Message == "");
            var a = CleanupAdvice.For(new[] { e1, e2, e3, e4, e5 });
            Check("1 exact copy + 1 near copy = 2 duplicates; 1 blueprint with nested projections", a.ExactCopies == 1 && a.NearCopies == 1 && a.DuplicateCount == 2 && a.NestedBlueprints == 1 && a.NestedProjections == 2);
            Eq("message", "2 duplicates and 1 blueprint with nested projections. Cleaning up first means fewer blueprints to link.", a.Message);
            Eq("first stop is the Duplicates tab", "dup", a.FirstTab);
            var onlyProj = CleanupAdvice.For(new[] { e1, e5 });
            Eq("only projections: its own message and tab", "1 blueprint with nested projections. Cleaning up first means fewer blueprints to link.", onlyProj.Message);
            Eq("only projections: Projections tab", "proj", onlyProj.FirstTab);
            Eq("only duplicates", "1 duplicate. Cleaning up first means fewer blueprints to link.", CleanupAdvice.For(new[] { e1, e2 }).Message);
        }

        static void ProjectionsLibraryTests()
        {
            var root = Path.Combine(Tmp, "v9projlib");
            var h = Store(root);
            var arm = Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0);
            Func<string, string> make = name => WriteBp(Path.Combine(h.LocalRoot, name), Grid("Carrier", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0),
                Projector("Printer", 1, Grid("Missile", "0", arm, Projector("Inner printer", 1, Grid("Bomblet", "0", arm, arm))))));
            var withNested = make("Carrier");
            var withNested2 = make("Carrier 2");
            var plain = WriteBp(Path.Combine(h.LocalRoot, "Plain"), Grid("Plain", "0", arm));
            var entries = new[] { withNested, withNested2, plain }.Select(d => { var e = BlueprintIndex.Parse(d); e.RelPath = LibraryScan.RelPath(h.LocalRoot, d); return e; }).ToList();
            var rows = ProjectionsLibrary.WithNested(entries);
            Check("two blueprints listed, the plain one not", rows.Count == 2 && rows.All(e => e.NestedProj == 1 && e.NestedProjBlocks == 2));
            var before = File.ReadAllBytes(Path.Combine(withNested, "bp.sbc"));
            var dry = ProjectionsLibrary.CleanNested(h, rows, true);
            Check("dry run writes nothing", dry.All(r => r.Value.Status == "Preview") && File.ReadAllBytes(Path.Combine(withNested, "bp.sbc")).SequenceEqual(before));
            var steps = 0;
            var res = ProjectionsLibrary.CleanNested(h, rows.Take(1), false, (i, n, t) => steps++);
            Check("cleaned one: written with a snapshot; progress reported", res.Count == 1 && res[0].Value.Status == "Written" && res[0].Value.Snapshot != null && steps == 1, res.Count > 0 ? res[0].Value.ToString() : "none");
            var after = BlueprintIndex.Parse(rows[0].Path);
            Check("index: no nested projections left, the outer projection stays", after.NestedProj == 0 && after.NestedProjBlocks == 0 && after.ProjBlocks >= 1, after.NestedProj + "/" + after.ProjBlocks);
            Check("the other blueprint untouched", BlueprintIndex.Parse(rows[1].Path).NestedProj == 1);
            var again = ProjectionsLibrary.CleanNested(h, rows.Take(1));
            Eq("second run: unchanged", "Unchanged", again[0].Value.Status);
            Check("projector blocks stay", Projections.List(rows[0].Path).Count == 2);
        }

        static void ScriptSortTests()
        {
            var items = new[] { new { N = "Bravo", C = 2, D = new DateTime(2026, 1, 5) }, new { N = "alpha", C = 9, D = new DateTime(2026, 3, 1) }, new { N = "Charlie", C = 2, D = new DateTime(2026, 2, 1) } };
            Func<string, string> o = sort => string.Join(",", ScriptSort.Order(items, sort, x => x.N, x => x.C, x => x.D).Select(x => x.N));
            Eq("name, case-insensitive A-Z", "alpha,Bravo,Charlie", o("name"));
            Eq("count: most first, ties by name", "alpha,Bravo,Charlie", o("count"));
            Eq("date: newest first", "alpha,Charlie,Bravo", o("date"));
            Eq("unknown value = name", "alpha,Bravo,Charlie", o("nonsense"));
            Eq("null = name", ScriptSort.Name, ScriptSort.Normalize(null));
            Eq("labels", "Blueprints using it", ScriptSort.Label("COUNT"));
            var dir = Path.Combine(Tmp, "v9sort", "proj"); Directory.CreateDirectory(Path.Combine(dir, "obj"));
            File.WriteAllText(Path.Combine(dir, "Program.cs"), "x"); File.SetLastWriteTime(Path.Combine(dir, "Program.cs"), new DateTime(2026, 5, 1));
            File.WriteAllText(Path.Combine(dir, "obj", "Gen.cs"), "x"); File.SetLastWriteTime(Path.Combine(dir, "obj", "Gen.cs"), new DateTime(2026, 9, 1));
            Eq("project date: newest source file, obj ignored", new DateTime(2026, 5, 1), ScriptSort.ProjectModified(dir));
            Eq("missing folder", DateTime.MinValue, ScriptSort.ProjectModified(Path.Combine(Tmp, "v9sort", "nope")));
            var s = new AppSettings { ScriptsSort = "count" };
            var sp = Path.Combine(Tmp, "v9sort", "settings.json");
            s.Save(sp);
            bool created;
            Eq("sort choice round-trips in settings.json", "count", AppSettings.Load(sp, out created).ScriptsSort);
        }
    }
}
