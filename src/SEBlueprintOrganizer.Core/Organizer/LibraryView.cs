using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>What the Library list shows: one folder, or a script filter (one or more project codes, all of them or any of them).
    /// Picking a folder clears the script filter and ticking a script shows every blueprint carrying it (all folders), so the title
    /// always says what you are looking at.</summary>
    public class LibraryView
    {
        readonly List<string> _codes = new List<string>();
        /// <summary>The ticked project codes, in the order they were ticked.</summary>
        public IReadOnlyList<string> Codes { get { return _codes; } }
        /// <summary>The first ticked code, or null when no script filter is on.</summary>
        public string Code { get { return _codes.Count > 0 ? _codes[0] : null; } }
        /// <summary>true (default) = a blueprint must carry ALL the ticked scripts; false = ANY of them.</summary>
        public bool MatchAll { get; set; } = true;
        /// <summary>null = all folders, "" = only directly in local, else a folder relative to local ("Ships/Old").</summary>
        public string Folder { get; private set; }

        public void SelectFolder(string folder) { Folder = folder; _codes.Clear(); }
        /// <summary>Only this script (null = none).</summary>
        public void SelectScript(string code) { _codes.Clear(); if (code != null) _codes.Add(code); Folder = null; }
        public bool IsSelected(string code) { return code != null && _codes.Any(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)); }
        public void SetScript(string code, bool on)
        {
            if (code == null) return;
            if (on && !IsSelected(code)) _codes.Add(code);
            else if (!on) _codes.RemoveAll(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase));
            if (_codes.Count > 0) Folder = null;
        }
        /// <summary>Ticks or unticks one script; returns whether it is ticked now.</summary>
        public bool ToggleScript(string code) { var on = !IsSelected(code); SetScript(code, on); return on; }
        public void ClearScript() { _codes.Clear(); }

        public bool Matches(BpEntry e)
        {
            if (_codes.Count == 0) return true;
            var have = e.Codes ?? new List<string>();
            Func<string, bool> carries = c => have.Contains(c, StringComparer.OrdinalIgnoreCase);
            return MatchAll ? _codes.All(carries) : _codes.Any(carries);
        }

        public IEnumerable<BpEntry> Filter(IEnumerable<BpEntry> entries, string search = null)
        {
            var q = entries ?? Enumerable.Empty<BpEntry>();
            if (_codes.Count > 0) q = q.Where(Matches);
            if (Folder != null)
                q = Folder == "" ? q.Where(e => LibraryScan.FolderOf(e.RelPath) == "")
                                 : q.Where(e => e.RelPath != null && e.RelPath.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(search))
            {
                var t = search;
                q = q.Where(e => Has(e.Name, t) || Has(e.Family, t) || Has(e.RelPath, t) || Has(e.TagsText, t) || e.Codes.Any(c => Has(c, t)) || Has(e.Notes, t));
            }
            return q;
        }

        static bool Has(string s, string t) { return s != null && s.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0; }
    }

    /// <summary>Bulk Update scripts across several scripts: per blueprint, the selected scripts it carries.</summary>
    public static class UpdatePlan
    {
        public class Row { public BpEntry E; public List<string> Codes = new List<string>(); }

        /// <summary>The selected scripts this blueprint carries; null when nothing is selected or it carries none of them
        /// (then Update scripts falls back to every script on the grid).</summary>
        public static List<string> CodesFor(BpEntry e, IEnumerable<string> selected)
        {
            if (e == null || selected == null) return null;
            var have = e.Codes ?? new List<string>();
            var l = selected.Where(c => have.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => c.ToUpperInvariant()).Distinct().ToList();
            return l.Count == 0 ? null : l;
        }

        public static List<Row> Build(IEnumerable<BpEntry> targets, IEnumerable<string> selected)
        {
            var sel = selected == null ? null : selected.ToList();
            return targets.Where(t => t != null).Select(t => new Row { E = t, Codes = CodesFor(t, sel) ?? (t.Codes ?? new List<string>()).Select(c => c.ToUpperInvariant()).Distinct().ToList() }).ToList();
        }

        public static int Scripts(List<Row> rows) { return rows.SelectMany(r => r.Codes).Distinct(StringComparer.OrdinalIgnoreCase).Count(); }
        public static int Updates(List<Row> rows) { return rows.Sum(r => r.Codes.Count); }

        /// <summary>"12 blueprints × 2 scripts = 24 script updates" when every blueprint gets every script; otherwise the counts and a note.</summary>
        public static string Summary(List<Row> rows)
        {
            int b = rows.Count, sc = Scripts(rows), u = Updates(rows);
            var bp = b + (b == 1 ? " blueprint" : " blueprints");
            var us = u + (u == 1 ? " script update" : " script updates");
            if (u == b * sc) return bp + " × " + sc + (sc == 1 ? " script" : " scripts") + " = " + us;
            return bp + ", " + sc + (sc == 1 ? " script" : " scripts") + ", " + us + " (each blueprint gets the ones it carries)";
        }

        /// <summary>Short form for a button: "5 blueprints, 6 script updates".</summary>
        public static string Short(List<Row> rows) { var u = Updates(rows); return rows.Count + (rows.Count == 1 ? " blueprint, " : " blueprints, ") + u + (u == 1 ? " script update" : " script updates"); }
    }

    public enum TickState { None, Some, All }

    /// <summary>The family checkbox in the Duplicates tab: ticks every grid of the group except the newest (and never a canonical one).</summary>
    public static class DupTicks
    {
        /// <summary>The members kept when the family box is ticked: the newest (by bp.sbc time) and any canonical one.</summary>
        public static List<DupMember> Kept(DupGroup g)
        {
            var res = new List<DupMember>();
            if (g == null || g.Members.Count == 0) return res;
            res.Add(g.Members.OrderByDescending(m => m.E.SbcTicks).First());
            foreach (var m in g.Members) if (m.E.Canonical && !res.Contains(m)) res.Add(m);
            return res;
        }

        /// <summary>Paths the family box ticks.</summary>
        public static List<string> Candidates(DupGroup g)
        {
            var kept = Kept(g);
            return g == null ? new List<string>() : g.Members.Where(m => !kept.Contains(m)).Select(m => m.E.Path).ToList();
        }

        public static TickState HeaderState(DupGroup g, ICollection<string> ticked)
        {
            if (g == null) return TickState.None;
            var all = g.Members.Select(m => m.E.Path).ToList();
            var on = all.Where(ticked.Contains).ToList();
            if (on.Count == 0) return TickState.None;
            var cand = Candidates(g);
            if (cand.Count > 0 && on.Count == cand.Count && cand.All(on.Contains)) return TickState.All;
            return TickState.Some;
        }

        /// <summary>Header click: All -> clear the group's ticks; None or Some -> tick exactly the candidates.</summary>
        public static TickState Toggle(DupGroup g, ISet<string> ticked)
        {
            if (g == null) return TickState.None;
            var was = HeaderState(g, ticked);
            foreach (var m in g.Members) ticked.Remove(m.E.Path);
            if (was != TickState.All) foreach (var p in Candidates(g)) ticked.Add(p);
            return HeaderState(g, ticked);
        }

        /// <summary>Status text for a group's baseline in the Library, naming the copies (they can be in another family).</summary>
        public static string BaselineStatus(DupGroup g)
        {
            var others = g.Members.Where(m => !m.Baseline).Select(m => m.E.Name).ToList();
            var names = string.Join(", ", others.Take(2)) + (others.Count > 2 ? " +" + (others.Count - 2) + " more" : "");
            return (g.Exact ? (others.Count == 1 ? "has an exact duplicate: " : "has " + others.Count + " exact duplicates: ")
                            : (others.Count == 1 ? "near-duplicate baseline of: " : "near-duplicate baseline of " + others.Count + ": ")) + names;
        }
    }
}
