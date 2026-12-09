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
            var Sub = NearE("Sub assembly", Range(1, 40), null, "h5", 6);                               // every id is in Nau (100 % of the smaller one)
            var G1 = NearE("Grid one", Range(20000, 30), new[] { "777", "778" }, "h6", 7);
            var G2 = NearE("Grid two", Range(30000, 50), new[] { "779", "777" }, "h7", 8);               // shares grid EntityId 777 only
            var Lone = NearE("Lone", Range(40000, 50), new[] { "1" }, "h8", 9);
            var all = new List<BpEntry> { A, Twin, Edited, SameNameOnly, Little, Sub, G1, G2, Lone };
            var groups = Duplicates.Find(all);
            var near = groups.Where(g => !g.Exact).ToList();
            Eq("one exact group (Nau + copy)", 1, groups.Count(g => g.Exact));
            var nau = near.FirstOrDefault(g => g.Members.Any(m => m.E == A));
            Check("Nau near group: Nau, Zeta, Sub assembly", nau != null && nau.Members.Count == 3 && nau.Members.Any(m => m.E == Edited) && nau.Members.Any(m => m.E == Sub), nau == null ? "none" : string.Join(",", nau.Members.Select(m => m.E.Name)));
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
            // block count plays no part: same ids with very different declared block counts
            var X = NearE("X", Range(1, 100), null, "x1", 1, 100); var Y = NearE("Y", Range(1, 60).Concat(Range(500, 400)), null, "y1", 2, 460);
            Check("block counts 100 vs 460 still near (60 % of the smaller)", Duplicates.Find(new[] { X, Y }).Count(g => !g.Exact) == 1);
            // big blueprints (sketched, not exact)
            var B1 = NearE("Big 1", Range(1, 5000), null, "b1", 1); var B2 = NearE("Big 2", Range(2001, 5000), null, "b2", 2); var B3 = NearE("Big 3", Range(100000, 5000), null, "b3", 3);
            var B4 = NearE("Big 4", Range(-4499, 5000), null, "b4", 4);   // ids 1..500 shared with Big 1 (10 %), none with Big 2
            var bg = Duplicates.Find(new[] { B1, B2, B3, B4 }).Where(g => !g.Exact).ToList();
            Check("big: 60 % shared is near, unrelated and 10 % are not", bg.Count == 1 && bg[0].Members.Count == 2 && bg[0].Members.Any(m => m.E == B1) && bg[0].Members.Any(m => m.E == B2), string.Join(";", bg.Select(g => string.Join(",", g.Members.Select(m => m.E.Name)))));
            // a small blueprint inside a big one is found through the sketch
            var Small = NearE("Small", Range(1, 150), null, "s1", 5);
            Check("150 ids all inside a 5000-id blueprint: near", Duplicates.Find(new[] { B1, Small }).Count(g => !g.Exact) == 1);
            // pairs and the legacy comparison
            Eq("pairs: Nau-Zeta, Nau-Sub, Zeta-Sub (Zeta and Sub share ids 1..40 in the first 60), Grid one-two", 4, Duplicates.NearPairs(all.Where(e => e != Twin)).Count);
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
    }
}
