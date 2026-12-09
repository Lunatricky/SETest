using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v12: one blueprint that is only a part (a subgrid, or most of its blocks) of another, fuller blueprint.</summary>
    public class PartLink
    {
        /// <summary>The smaller blueprint: only a part of <see cref="Whole"/>.</summary>
        public BpEntry Part;
        /// <summary>The fuller blueprint (the superset). It is kept.</summary>
        public BpEntry Whole;
        /// <summary>True when the part's grid EntityIds are a proper subset of the whole's; false when it was found by block ids.</summary>
        public bool ByGrids;
        public int PartGrids, WholeGrids;
        /// <summary>Share (0..1) of the part's block ids that are in the whole.</summary>
        public double BlockShare;
        public bool BlocksEstimated;
        /// <summary>
        /// v12b: the part and the full blueprint are in different families (by name / notes file, and in the library's resolved families): the part is a
        /// ship or piece sitting inside a much bigger build ("Docked in X"). It stays in its own family and is never a "Part of".
        /// </summary>
        public bool Docked;

        /// <summary>"only the subgrid(s) of X (1 of 3 grids)"</summary>
        public string Why
        {
            get
            {
                var name = Whole == null ? "?" : Whole.Name;
                if (ByGrids) return "only the subgrid" + (PartGrids == 1 ? "" : "s") + " of \"" + name + "\" (" + PartGrids + " of " + WholeGrids + " grids)";
                return "only part of \"" + name + "\": " + (BlocksEstimated ? "about " : "") + Math.Round(BlockShare * 100) + " % of its block ids are in it, and it has " +
                       (Part == null ? 0 : Part.Blocks) + " of its " + (Whole == null ? 0 : Whole.Blocks) + " blocks";
            }
        }
    }

    /// <summary>
    /// v12: subgrid / part detection. A blueprint P is a "part of" W when P's grids (grid EntityIds) are a proper subset of W's grids, or when most
    /// (<see cref="MinBlockShare"/>) of P's block ids are in W and W has clearly more blocks. A part is not a duplicate of the whole: the whole is kept
    /// (it is preferred as the baseline even when it is older), and the part is never selected by "Select all duplicates".
    /// </summary>
    public static class SubgridParts
    {
        /// <summary>Block-id rule: the share of the part's block ids that must be in the whole.</summary>
        public const double MinBlockShare = 0.80;
        /// <summary>Block-id rule: the whole must have at least this many times the part's blocks (a version that only added a few blocks is not a "whole").</summary>
        public const double MinWholeToPartBlocks = 1.10;

        static int Blocks(BpEntry e) { return e.Blocks > 0 ? e.Blocks : e.IdCount; }

        /// <summary>Share of <paramref name="part"/>'s block ids that are also in <paramref name="whole"/> (0..1).</summary>
        public static double BlockShareOf(BpEntry part, BpEntry whole, out bool estimated)
        {
            double shared; bool exact; int samples;
            BlockIdSketch.Containment(part.IdValues, part.IdCount, whole.IdValues, whole.IdCount, out shared, out exact, out samples);
            estimated = !exact;
            if (part.IdCount <= 0) return 0;
            return Math.Min(1.0, shared / part.IdCount);
        }

        /// <summary>The link when <paramref name="p"/> is a part of <paramref name="w"/>, else null.</summary>
        public static PartLink Check(BpEntry p, BpEntry w)
        {
            if (p == null || w == null || ReferenceEquals(p, w)) return null;
            if (!string.IsNullOrEmpty(p.GridHash) && p.GridHash == w.GridHash) return null;   // identical grids: exact copies
            var pg = p.GridIdSet; var wg = w.GridIdSet;
            if (pg.Count > 0 && wg.Count > pg.Count && pg.All(wg.Contains))
                return new PartLink { Part = p, Whole = w, ByGrids = true, PartGrids = pg.Count, WholeGrids = wg.Count };
            // block ids: only when the grids do not say the opposite (the whole's grids inside the part's)
            if (wg.Count > 0 && pg.Count > wg.Count && wg.All(pg.Contains)) return null;
            if (p.IdCount <= 0 || w.IdCount <= 0) return null;
            // the block-id rule needs the whole to have more grids: an older version that only lost some blocks of the same grids stays a near duplicate
            if (wg.Count <= pg.Count) return null;
            if (Blocks(w) < Blocks(p) * MinWholeToPartBlocks) return null;
            bool est;
            var share = BlockShareOf(p, w, out est);
            if (share < MinBlockShare) return null;
            return new PartLink { Part = p, Whole = w, ByGrids = false, PartGrids = pg.Count, WholeGrids = wg.Count, BlockShare = share, BlocksEstimated = est };
        }

        /// <summary>Every part link among the entries (blocking on shared block ids and grid ids, like the near-duplicate search).</summary>
        public static List<PartLink> Find(IEnumerable<BpEntry> entries)
        {
            var all = entries.Where(e => e != null && e.Error == null).ToList();
            var res = new List<PartLink>();
            var matcher = Duplicates.Matcher;
            var byKey = new Dictionary<ulong, List<int>>();
            for (int i = 0; i < all.Count; i++)
            {
                var cand = new HashSet<int>();
                var keys = matcher.BlockingKeys(all[i]);
                if (keys == null) { for (int j = 0; j < i; j++) cand.Add(j); }
                else
                    foreach (var k in keys.Distinct())
                    {
                        List<int> l;
                        if (!byKey.TryGetValue(k, out l)) byKey[k] = l = new List<int>();
                        foreach (var j in l) cand.Add(j);
                        l.Add(i);
                    }
                foreach (var j in cand)
                {
                    var a = all[j]; var b = all[i];
                    var l1 = Check(a, b); var l2 = Check(b, a);
                    if (l1 != null && l2 != null) continue;   // each "part of" the other: not a part
                    if (l1 != null) res.Add(l1);
                    else if (l2 != null) res.Add(l2);
                }
            }
            return res;
        }

        /// <summary>
        /// part path -> the link to the fullest blueprint it is a part of. When a part sits in several wholes, the one with the most grids, then the
        /// most blocks, is used. A part that is itself the whole of another blueprint is kept as a link too (a chain of parts).
        /// </summary>
        public static Dictionary<string, PartLink> BestLinks(IEnumerable<PartLink> links)
        {
            var map = new Dictionary<string, PartLink>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in links)
            {
                if (l.Part == null || l.Part.Path == null) continue;
                PartLink cur;
                if (!map.TryGetValue(l.Part.Path, out cur) || Better(l.Whole, cur.Whole)) map[l.Part.Path] = l;
            }
            return map;
        }

        static bool Better(BpEntry a, BpEntry b)
        {
            if (a.GridIdSet.Count != b.GridIdSet.Count) return a.GridIdSet.Count > b.GridIdSet.Count;
            if (Blocks(a) != Blocks(b)) return Blocks(a) > Blocks(b);
            return a.SbcTicks > b.SbcTicks;
        }

        /// <summary>
        /// v12b: marks every link whose part and full blueprint are in different families. Same family = the same own family (name or notes file), or the same
        /// family in the library (grid identity can put a part into the full blueprint's family, as with "Turret 4 railgun hinge part").
        /// </summary>
        public static void MarkDocked(IEnumerable<PartLink> links, IDictionary<string, FamilyPlacement> placement)
        {
            foreach (var l in links)
            {
                if (l == null || l.Part == null || l.Whole == null) continue;
                var ownSame = string.Equals(FamilyResolver.OwnFamily(l.Part), FamilyResolver.OwnFamily(l.Whole), StringComparison.OrdinalIgnoreCase);
                var libSame = string.Equals(FamilyResolver.FamilyOf(placement, l.Part), FamilyResolver.FamilyOf(placement, l.Whole), StringComparison.OrdinalIgnoreCase);
                l.Docked = !ownSame && !libSame;
            }
        }

        /// <summary>The status text of a link: "Part of X" or "Docked in X".</summary>
        public static string StatusText(PartLink l)
        {
            if (l == null || l.Whole == null) return "";
            return (l.Docked ? "Docked in " : "Part of ") + l.Whole.Name;
        }

        public static bool IsPart(IDictionary<string, PartLink> parts, BpEntry e)
        {
            return parts != null && e != null && e.Path != null && parts.ContainsKey(e.Path);
        }

        /// <summary>
        /// v12: in every duplicate group whose baseline is a part of another member of the same group, the baseline moves to that fuller blueprint
        /// (canonical first, then the fullest, then the newest). The old baseline becomes an ordinary member. Returns how many groups changed.
        /// </summary>
        public static int ApplyBaselines(IList<DupGroup> groups, IDictionary<string, PartLink> parts)
        {
            int changed = 0;
            if (groups == null || parts == null || parts.Count == 0) return 0;
            foreach (var g in groups)
            {
                var b = g.Baseline;
                if (b == null) continue;
                PartLink link;
                if (!parts.TryGetValue(b.E.Path ?? "", out link)) continue;
                // the fuller blueprint must be in this group
                var whole = g.Members.FirstOrDefault(m => m != b && ReferenceEquals(m.E, link.Whole));
                if (whole == null) whole = g.Members.FirstOrDefault(m => m != b && string.Equals(m.E.Path, link.Whole.Path, StringComparison.OrdinalIgnoreCase));
                if (whole == null) continue;
                // prefer a canonical member that is not a part itself
                var cands = g.Members.Where(m => !IsPart(parts, m.E)).ToList();
                var pick = cands.Where(m => m.E.Canonical).OrderByDescending(m => m.E.SbcTicks).FirstOrDefault() ?? whole;
                if (pick == b) continue;
                b.Baseline = false;
                b.Why = b.Why != null && b.Why.StartsWith("baseline") ? "" : b.Why;
                pick.Baseline = true;
                pick.Why = "baseline (" + (pick.E.Canonical ? "canonical" : "the full blueprint; kept") + ")";
                g.Title = pick.E.Name;
                changed++;
            }
            return changed;
        }
    }
}
