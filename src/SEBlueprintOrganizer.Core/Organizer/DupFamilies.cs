using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    public enum DupKind { None, Baseline, Exact, Near }

    /// <summary>One blueprint in the Duplicates tab: where it is listed and what it is there.</summary>
    public class DupRow
    {
        public BpEntry E;
        public DupKind Kind;
        /// <summary>The duplicate group this row belongs to (null for a plain family member).</summary>
        public DupGroup Group;
        public DupMember Member;
        /// <summary>The family it is listed under (a near match is listed under the baseline's family).</summary>
        public string Family;
        /// <summary>Why it is a duplicate; for a near match under another family's baseline it also names its own family.</summary>
        public string Why;
        public bool IsDuplicate { get { return Kind == DupKind.Exact || Kind == DupKind.Near; } }
        public DupMember BaselineMember { get { return Group == null ? null : (Group.Baseline ?? Group.Members.FirstOrDefault()); } }
    }

    /// <summary>A family of the main library table that holds at least one exact or near duplicate.</summary>
    public class DupFamily
    {
        public string Name;
        /// <summary>Canonical first, then newest (the same order as the library table).</summary>
        public List<DupRow> Rows = new List<DupRow>();
        public IEnumerable<DupRow> Duplicates { get { return Rows.Where(r => r.IsDuplicate); } }
        public int ExactCount { get { return Rows.Count(r => r.Kind == DupKind.Exact); } }
        public int NearCount { get { return Rows.Count(r => r.Kind == DupKind.Near); } }
    }

    /// <summary>
    /// v10: the Duplicates tab uses the library's family grouping. Only families that hold a duplicate are listed; every blueprint
    /// appears exactly once; the baseline (canonical, else newest) is never a selection candidate.
    /// </summary>
    public static class DupFamilies
    {
        /// <summary>The family a blueprint has in the library table.</summary>
        public static string FamilyKey(BpEntry e) { return e.Family ?? e.Name; }

        public static List<DupFamily> Build(IEnumerable<BpEntry> entries, IList<DupGroup> groups)
        {
            var all = entries.Where(e => e != null).ToList();
            var rows = new Dictionary<string, DupRow>(StringComparer.OrdinalIgnoreCase);
            // 1. baselines stay in their own family
            foreach (var g in groups)
            {
                var b = g.Baseline ?? g.Members.FirstOrDefault();
                if (b == null || rows.ContainsKey(b.E.Path)) continue;
                rows[b.E.Path] = new DupRow { E = b.E, Kind = DupKind.Baseline, Group = g, Member = b, Family = FamilyKey(b.E), Why = b.Why };
            }
            // 2. the copies go under the baseline's family (a near match with another name too), once, exact groups first
            foreach (var g in groups.OrderBy(x => x.Exact ? 0 : 1))
            {
                var b = g.Baseline ?? g.Members.FirstOrDefault();
                if (b == null) continue;
                foreach (var m in g.Members)
                {
                    if (m == b || rows.ContainsKey(m.E.Path)) continue;
                    var fam = FamilyKey(b.E);
                    var own = FamilyKey(m.E);
                    var why = m.Why ?? "";
                    if (!string.Equals(own, fam, StringComparison.OrdinalIgnoreCase)) why += (why.Length > 0 ? "  ·  " : "") + "own family: " + own;
                    rows[m.E.Path] = new DupRow { E = m.E, Kind = g.Exact ? DupKind.Exact : DupKind.Near, Group = g, Member = m, Family = fam, Why = why };
                }
            }
            // 3. everything else is a plain member of its own family
            foreach (var e in all)
                if (!rows.ContainsKey(e.Path)) rows[e.Path] = new DupRow { E = e, Kind = DupKind.None, Family = FamilyKey(e) };
            return rows.Values.GroupBy(r => r.Family, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Any(r => r.IsDuplicate))
                .Select(g => new DupFamily { Name = g.Key, Rows = g.OrderByDescending(r => r.E.Canonical).ThenByDescending(r => r.E.SbcTicks).ThenBy(r => r.E.Name, StringComparer.OrdinalIgnoreCase).ToList() })
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The duplicates of one family (never a baseline).</summary>
        public static List<string> Candidates(DupFamily f) { return f == null ? new List<string>() : f.Duplicates.Select(r => r.E.Path).ToList(); }

        public static List<string> AllCandidates(IEnumerable<DupFamily> fams) { return fams.SelectMany(Candidates).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        public static List<string> ExactCandidates(IEnumerable<DupFamily> fams) { return fams.SelectMany(f => f.Rows.Where(r => r.Kind == DupKind.Exact)).Select(r => r.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        /// <summary>The family box: none / some / all of the family's duplicates are selected.</summary>
        public static TickState HeaderState(DupFamily f, ICollection<string> selected)
        {
            var c = Candidates(f);
            if (c.Count == 0) return TickState.None;
            var on = c.Count(selected.Contains);
            return on == 0 ? TickState.None : on == c.Count ? TickState.All : TickState.Some;
        }

        /// <summary>Family box click: all selected -> clear the family; otherwise select every duplicate in it.</summary>
        public static TickState Toggle(DupFamily f, ISet<string> selected)
        {
            var was = HeaderState(f, selected);
            foreach (var p in Candidates(f)) { if (was == TickState.All) selected.Remove(p); else selected.Add(p); }
            return HeaderState(f, selected);
        }

        public static int SelectInFamily(DupFamily f, ISet<string> selected) { var c = Candidates(f); foreach (var p in c) selected.Add(p); return c.Count; }

        public static int SelectAll(IEnumerable<DupFamily> fams, ISet<string> selected) { var c = AllCandidates(fams); foreach (var p in c) selected.Add(p); return c.Count; }

        public static DupFamily FamilyOf(IEnumerable<DupFamily> fams, string path)
        {
            return fams.FirstOrDefault(f => f.Rows.Any(r => string.Equals(r.E.Path, path, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <summary>v10: what a multi-selection in the library table stands for.</summary>
    public static class LibrarySelection
    {
        /// <summary>
        /// The blueprints a selection of rows stands for: the selected blueprint rows plus, for a selected family row, every blueprint
        /// shown under it. Each blueprint once, in table order.
        /// </summary>
        public static List<BpEntry> Entries(IEnumerable<object> rowsInTableOrder, Func<object, IEnumerable<BpEntry>> familyMembers)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var res = new List<BpEntry>();
            foreach (var r in rowsInTableOrder)
            {
                var e = r as BpEntry;
                var list = e != null ? new[] { e } : (familyMembers(r) ?? new BpEntry[0]);
                foreach (var x in list) if (x != null && seen.Add(x.Path)) res.Add(x);
            }
            return res;
        }
    }
}
