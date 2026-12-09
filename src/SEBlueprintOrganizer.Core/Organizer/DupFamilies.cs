using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    public enum DupKind { None, Baseline, Exact, Near, Older, Part, Docked }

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
        /// <summary>v11: a plain older version of the family (not a duplicate, not kept): it can be selected too, with "Also select older versions".</summary>
        public bool IsOlder { get { return Kind == DupKind.Older; } }
        /// <summary>v11: a duplicate or an older version: the rows that have a check box.</summary>
        public bool CanSelect { get { return IsDuplicate || IsOlder; } }
        /// <summary>v12: only a subgrid / part of <see cref="PartOf"/> (the fuller blueprint, which is kept). Not a duplicate, never selected by "Select all duplicates".</summary>
        public bool IsPart { get { return Kind == DupKind.Part; } }
        public PartLink PartOf;
        /// <summary>v12b: a ship or piece inside a much bigger build of another family ("Docked in X"). Stays in its own family, never selected, never offered for deletion.</summary>
        public bool IsDocked { get { return Kind == DupKind.Docked; } }
        /// <summary>v12b: the full blueprint, listed here next to a part / docked row that belongs to it (it is listed in its own family too). Kept, never selected.</summary>
        public bool Companion;
        /// <summary>v11: set when the family is not the one the name gives (the blueprint was grouped by grid identity); see <see cref="FamilyPlacement.Note"/>.</summary>
        public FamilyPlacement Placement;
        public DupMember BaselineMember { get { return Group == null ? null : (Group.Baseline ?? Group.Members.FirstOrDefault()); } }
    }

    /// <summary>A family of the main library table that holds at least one exact or near duplicate.</summary>
    public class DupFamily
    {
        public string Name;
        /// <summary>Canonical first, then newest (the same order as the library table).</summary>
        public List<DupRow> Rows = new List<DupRow>();
        public IEnumerable<DupRow> Duplicates { get { return Rows.Where(r => r.IsDuplicate); } }
        public IEnumerable<DupRow> Older { get { return Rows.Where(r => r.IsOlder); } }
        public int OlderCount { get { return Rows.Count(r => r.IsOlder); } }
        /// <summary>The newest version of the family (any kind); it is never an older version.</summary>
        public BpEntry Newest { get { return Rows.Count == 0 ? null : Rows.OrderByDescending(r => r.E.SbcTicks).First().E; } }
        public int ExactCount { get { return Rows.Count(r => r.Kind == DupKind.Exact); } }
        public int PartCount { get { return Rows.Count(r => r.IsPart); } }
        public int DockedCount { get { return Rows.Count(r => r.IsDocked); } }
        public int NearCount { get { return Rows.Count(r => r.Kind == DupKind.Near); } }
    }

    /// <summary>
    /// v10: the Duplicates tab uses the library's family grouping. Only families that hold a duplicate are listed; every blueprint
    /// appears exactly once; the baseline (canonical, else newest) is never a selection candidate. v11: the family of each blueprint comes from
    /// <see cref="FamilyResolver"/> (the same one the library table uses), plain older versions can be selected too, and the baseline's note
    /// no longer calls it "newest" when a newer plain version exists.
    /// </summary>
    public static class DupFamilies
    {
        /// <summary>The family a blueprint has in the library table.</summary>
        public static string FamilyKey(BpEntry e) { return e.Family ?? e.Name; }

        public static List<DupFamily> Build(IEnumerable<BpEntry> entries, IList<DupGroup> groups, IDictionary<string, FamilyPlacement> placement = null, IDictionary<string, PartLink> parts = null)
        {
            var all = entries.Where(e => e != null).ToList();
            if (parts == null) parts = SubgridParts.BestLinks(SubgridParts.Find(all));
            if (placement == null) placement = FamilyResolver.Resolve(all, groups);
            SubgridParts.MarkDocked(parts.Values, placement);   // v12b: different family = "Docked in X"
            Func<BpEntry, string> famOf = e => FamilyResolver.FamilyOf(placement, e);
            Func<BpEntry, FamilyPlacement> placeOf = e => { FamilyPlacement p; return placement.TryGetValue(e.Path, out p) ? p : null; };
            Func<BpEntry, string, string> grid = (e, why) =>
            {
                var p = placeOf(e);
                return p != null && p.ByGrid ? (string.IsNullOrEmpty(why) ? "" : why + "  ·  ") + "grouped by grid identity, own family: " + p.Own : why;
            };
            var rows = new Dictionary<string, DupRow>(StringComparer.OrdinalIgnoreCase);
            // 1. baselines (canonical, else newest of their duplicates); they sit in the family the resolver gives them
            foreach (var g in groups)
            {
                var b = g.Baseline ?? g.Members.FirstOrDefault();
                if (b == null || rows.ContainsKey(b.E.Path)) continue;
                rows[b.E.Path] = new DupRow { E = b.E, Kind = DupKind.Baseline, Group = g, Member = b, Family = famOf(b.E), Placement = placeOf(b.E), Why = b.Why };
            }
            // 2. the copies go to the family the resolver gives them (a near or exact match with another name sits under its baseline's family)
            foreach (var g in groups.OrderBy(x => x.Exact ? 0 : 1))
            {
                var b = g.Baseline ?? g.Members.FirstOrDefault();
                if (b == null) continue;
                foreach (var m in g.Members)
                {
                    if (m == b || rows.ContainsKey(m.E.Path)) continue;
                    PartLink pl;
                    if (parts.TryGetValue(m.E.Path ?? "", out pl))
                        rows[m.E.Path] = new DupRow { E = m.E, Kind = pl.Docked ? DupKind.Docked : DupKind.Part, PartOf = pl, Group = g, Member = m, Family = famOf(m.E), Placement = placeOf(m.E), Why = grid(m.E, pl.Why) };
                    else
                        rows[m.E.Path] = new DupRow { E = m.E, Kind = g.Exact ? DupKind.Exact : DupKind.Near, Group = g, Member = m, Family = famOf(m.E), Placement = placeOf(m.E), Why = grid(m.E, m.Why ?? "") };
                }
            }
            // 3. everything else is a plain member of its family
            foreach (var e in all)
            {
                if (rows.ContainsKey(e.Path)) continue;
                PartLink pl3;
                if (parts.TryGetValue(e.Path ?? "", out pl3)) rows[e.Path] = new DupRow { E = e, Kind = pl3.Docked ? DupKind.Docked : DupKind.Part, PartOf = pl3, Family = famOf(e), Placement = placeOf(e), Why = grid(e, pl3.Why) };
                else rows[e.Path] = new DupRow { E = e, Kind = DupKind.None, Family = famOf(e), Placement = placeOf(e), Why = grid(e, "") };
            }
            var res = rows.Values.GroupBy(r => r.Family, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Any(r => r.IsDuplicate || r.IsPart || r.IsDocked))
                .Select(g => new DupFamily { Name = g.Key, Rows = g.OrderByDescending(r => r.E.Canonical).ThenByDescending(r => r.E.SbcTicks).ThenBy(r => r.E.Name, StringComparer.OrdinalIgnoreCase).ToList() })
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var f in res) PreferWholeAsBaseline(f, parts);
            foreach (var f in res) MarkKeptAndOlder(f, all, parts);
            foreach (var f in res) AddWholeCompanions(f, parts, famOf);
            return res;
        }

        /// <summary>
        /// v12: when the baseline row of a family is only a part of a fuller blueprint that is listed in the same family (but not in the same duplicate
        /// group), the baseline moves to that fuller blueprint. The part becomes a "Part of" row.
        /// </summary>
        static void PreferWholeAsBaseline(DupFamily f, IDictionary<string, PartLink> parts)
        {
            if (parts == null || parts.Count == 0) return;
            foreach (var b in f.Rows.Where(r => r.Kind == DupKind.Baseline).ToList())
            {
                PartLink link;
                if (!parts.TryGetValue(b.E.Path ?? "", out link) || link.Whole == null) continue;
                var whole = f.Rows.FirstOrDefault(r => r != b && string.Equals(r.E.Path, link.Whole.Path, StringComparison.OrdinalIgnoreCase));
                if (whole == null || whole.Kind == DupKind.Baseline) continue;
                if (parts.ContainsKey(whole.E.Path ?? "")) continue;   // the "whole" is itself a part of something else
                whole.Kind = DupKind.Baseline;
                b.Kind = link.Docked ? DupKind.Docked : DupKind.Part; b.PartOf = link;
                b.Why = link.Why;
            }
        }

        /// <summary>
        /// v11. Within a family: the baseline's note says what it is the baseline of ("newest" only when it really is the family's newest: a
        /// baseline is picked inside its duplicate group, so a newer plain version can exist), the newest version and a canonical one are kept,
        /// and every other plain version is an "older version" that can be selected (never when it is protected: canonical, the source of another).
        /// </summary>
        static void MarkKeptAndOlder(DupFamily f, IList<BpEntry> all, IDictionary<string, PartLink> parts)
        {
            var newest = f.Newest;
            // v12: the full blueprints that have a part in this family are kept (never an older version)
            var wholes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (parts != null)
                foreach (var r in f.Rows)
                {
                    if (r.PartOf == null || r.PartOf.Whole == null) continue;
                    List<string> l;
                    if (!wholes.TryGetValue(r.PartOf.Whole.Path, out l)) wholes[r.PartOf.Whole.Path] = l = new List<string>();
                    l.Add(r.E.Name);
                }
            foreach (var r in f.Rows)
            {
                List<string> partNames;
                var isWhole = wholes.TryGetValue(r.E.Path ?? "", out partNames);
                if (r.Kind == DupKind.Baseline)
                {
                    if (r.E.Canonical) r.Why = "canonical (kept)";
                    else if (ReferenceEquals(r.E, newest)) r.Why = "newest (kept)";
                    else if (isWhole) r.Why = "the full blueprint (kept)  ·  newer, but only a part of it: " + string.Join(", ", partNames);
                    else r.Why = "newest of its " + (r.Group != null && r.Group.Exact ? "exact copies" : "near matches") + " (kept)  ·  the family has a newer version: " + (newest == null ? "?" : newest.Name);
                    if (r.Placement != null && r.Placement.ByGrid) r.Why += "  ·  grouped by grid identity, own family: " + r.Placement.Own;
                    continue;
                }
                if (r.Kind != DupKind.None) continue;
                var protect = Families.ProtectReason(r.E, all);
                var grid = r.Placement != null && r.Placement.ByGrid ? "  ·  grouped by grid identity, own family: " + r.Placement.Own : "";
                if (isWhole) r.Why = "the full blueprint (kept): " + string.Join(", ", partNames) + (partNames.Count == 1 ? " is only a part of it" : " are only parts of it") + grid;
                else if (ReferenceEquals(r.E, newest)) r.Why = "newest version of the family (kept)" + grid;
                else if (protect != null) r.Why = "kept: " + protect + grid;
                else
                {
                    r.Kind = DupKind.Older;
                    r.Why = "older than \"" + (newest == null ? "?" : newest.Name) + "\", the family's newest version (kept)" + grid;
                }
            }
        }

        /// <summary>
        /// v12b: every part / docked row is listed next to its full blueprint. When the full blueprint is not in the same listed family, a companion row
        /// for it is added to this family (it stays listed in its own family as well). The companion is kept and never selected.
        /// </summary>
        static void AddWholeCompanions(DupFamily f, IDictionary<string, PartLink> parts, Func<BpEntry, string> famOf)
        {
            if (parts == null || parts.Count == 0) return;
            var add = new List<DupRow>();
            foreach (var r in f.Rows)
            {
                if (!(r.IsPart || r.IsDocked) || r.PartOf == null || r.PartOf.Whole == null) continue;
                var w = r.PartOf.Whole;
                if (f.Rows.Any(x => string.Equals(x.E.Path, w.Path, StringComparison.OrdinalIgnoreCase))) continue;
                if (add.Any(x => string.Equals(x.E.Path, w.Path, StringComparison.OrdinalIgnoreCase))) continue;
                var names = f.Rows.Where(x => (x.IsPart || x.IsDocked) && x.PartOf != null && x.PartOf.Whole != null && string.Equals(x.PartOf.Whole.Path, w.Path, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.E.Name).Distinct().ToList();
                var own = famOf(w);
                add.Add(new DupRow
                {
                    E = w, Kind = DupKind.None, Companion = true, Family = f.Name,
                    Why = "the full blueprint (kept): " + string.Join(", ", names) + (names.Count == 1 ? " is " : " are ") + (r.IsDocked ? "docked in it" : "only a part of it")
                          + (string.Equals(own, f.Name, StringComparison.OrdinalIgnoreCase) ? "" : "  ·  listed in its own family: " + own)
                });
            }
            if (add.Count == 0) return;
            f.Rows.AddRange(add);
            f.Rows = f.Rows.OrderByDescending(r => r.E.Canonical).ThenByDescending(r => r.E.SbcTicks).ThenBy(r => r.E.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The duplicates of one family (never a baseline).</summary>
        public static List<string> Candidates(DupFamily f) { return f == null ? new List<string>() : f.Duplicates.Select(r => r.E.Path).ToList(); }

        public static List<string> AllCandidates(IEnumerable<DupFamily> fams) { return fams.SelectMany(Candidates).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        /// <summary>v11: the plain older versions of one family (never the baseline, the newest version or a canonical one).</summary>
        public static List<string> OlderCandidates(DupFamily f) { return f == null ? new List<string>() : f.Older.Select(r => r.E.Path).ToList(); }

        public static List<string> AllOlder(IEnumerable<DupFamily> fams) { return fams.SelectMany(OlderCandidates).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        /// <summary>Everything that has a check box: the duplicates and the older versions.</summary>
        public static List<string> AllSelectable(IEnumerable<DupFamily> fams) { return fams.SelectMany(f => f.Rows.Where(r => r.CanSelect)).Select(r => r.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        public static int SelectOlderInFamily(DupFamily f, ISet<string> selected) { var c = OlderCandidates(f); foreach (var p in c) selected.Add(p); return c.Count; }

        public static int SelectOlder(IEnumerable<DupFamily> fams, ISet<string> selected) { var c = AllOlder(fams); foreach (var p in c) selected.Add(p); return c.Count; }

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
