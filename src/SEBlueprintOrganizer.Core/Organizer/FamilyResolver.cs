using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Where one blueprint sits in the library's family grouping, and why.</summary>
    public class FamilyPlacement
    {
        public BpEntry E;
        /// <summary>The family it is listed under (library table and Duplicates tab).</summary>
        public string Family;
        /// <summary>The family its name (or notes file) puts it in.</summary>
        public string Own;
        /// <summary>True when the family above is not its own: the grid is an exact or near match of a blueprint of that family.</summary>
        public bool ByGrid;
        /// <summary>The blueprint of that family it matches directly (null when not ByGrid).</summary>
        public BpEntry MatchedWith;
        public bool Exact;
        public string Note
        {
            get
            {
                return ByGrid ? "Grouped by grid identity (" + (Exact ? "exact copy" : "near match") + " of \"" + (MatchedWith == null ? "?" : MatchedWith.Name) + "\"); its own family by name is \"" + Own + "\"" : null;
            }
        }
    }

    /// <summary>
    /// v11: ONE family resolution for the library table and the Duplicates tab. A blueprint sits in the family its name or notes file gives it,
    /// except when its grid is identified as a match of a blueprint of another family: then it sits in that family, wherever its name says
    /// otherwise (the original name is still shown, with a note).
    ///
    /// Guard against families growing by chains (A~B, B~C: A, B and C in one family): a blueprint only attaches on a DIRECT match with the
    /// baseline (canonical, else newest) of a duplicate group, and a baseline never moves. Two steps at most: a near match joins the family
    /// of its group's baseline; an exact copy follows the family of the blueprint it is a copy of (so the copies of a near match come
    /// along with it, nothing else does).
    /// </summary>
    public static class FamilyResolver
    {
        public static string OwnFamily(BpEntry e) { return e.Family ?? e.Name; }

        public static Dictionary<string, FamilyPlacement> Resolve(IEnumerable<BpEntry> entries, IList<DupGroup> groups)
        {
            var map = new Dictionary<string, FamilyPlacement>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
                if (e != null && e.Path != null && !map.ContainsKey(e.Path)) map[e.Path] = new FamilyPlacement { E = e, Family = OwnFamily(e), Own = OwnFamily(e) };
            if (groups == null) return map;
            // 1. near matches join the family of their group's baseline; 2. exact copies follow the family of their baseline (after 1)
            foreach (var step in new[] { false, true })
                foreach (var g in groups.Where(x => x.Exact == step))
                {
                    var b = g.Baseline ?? g.Members.FirstOrDefault();
                    FamilyPlacement bp;
                    if (b == null || !map.TryGetValue(b.E.Path, out bp)) continue;
                    foreach (var m in g.Members)
                    {
                        FamilyPlacement mp;
                        if (m == b || !map.TryGetValue(m.E.Path, out mp) || mp.ByGrid) continue;
                        if (string.Equals(mp.Own, bp.Family, StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsBaseline(groups, m.E)) continue;       // a baseline never moves
                        mp.Family = bp.Family; mp.ByGrid = true; mp.MatchedWith = b.E; mp.Exact = g.Exact;
                    }
                }
            return map;
        }

        static bool IsBaseline(IList<DupGroup> groups, BpEntry e)
        {
            foreach (var g in groups) { var b = g.Baseline ?? g.Members.FirstOrDefault(); if (b != null && ReferenceEquals(b.E, e) && !g.Exact) return true; }
            return false;
        }

        /// <summary>The family of an entry in a resolved map (its own family when it is not in the map).</summary>
        public static string FamilyOf(IDictionary<string, FamilyPlacement> map, BpEntry e)
        {
            FamilyPlacement p;
            return map != null && e.Path != null && map.TryGetValue(e.Path, out p) ? p.Family : OwnFamily(e);
        }

        /// <summary>Counts for a dry run: families by name and by grid identity, and what moved.</summary>
        public class Summary
        {
            public int Blueprints, FamiliesByName, FamiliesByGrid, Moved, MovedExact, MovedNear, EmptiedFamilies, LargestByName, LargestByGrid;
            public string LargestByNameName, LargestByGridName;
        }

        public static Summary Summarize(IEnumerable<BpEntry> entries, IDictionary<string, FamilyPlacement> map)
        {
            var list = entries.Where(e => e != null).ToList();
            var s = new Summary { Blueprints = list.Count };
            if (list.Count == 0) return s;
            var byName = list.GroupBy(OwnFamily, StringComparer.OrdinalIgnoreCase).ToList();
            var byGrid = list.GroupBy(e => FamilyOf(map, e), StringComparer.OrdinalIgnoreCase).ToList();
            s.FamiliesByName = byName.Count; s.FamiliesByGrid = byGrid.Count;
            var placed = list.Select(e => map.ContainsKey(e.Path) ? map[e.Path] : null).Where(p => p != null && p.ByGrid).ToList();
            s.Moved = placed.Count; s.MovedExact = placed.Count(p => p.Exact); s.MovedNear = placed.Count(p => !p.Exact);
            var gridNames = new HashSet<string>(byGrid.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
            s.EmptiedFamilies = byName.Count(g => !gridNames.Contains(g.Key));
            var big1 = byName.OrderByDescending(g => g.Count()).First(); s.LargestByName = big1.Count(); s.LargestByNameName = big1.Key;
            var big2 = byGrid.OrderByDescending(g => g.Count()).First(); s.LargestByGrid = big2.Count(); s.LargestByGridName = big2.Key;
            return s;
        }
    }
}
