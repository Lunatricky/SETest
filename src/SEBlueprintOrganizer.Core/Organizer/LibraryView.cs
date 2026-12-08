using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>What the Library list shows: one script filter or one folder. Picking a folder clears the script filter and picking a
    /// script shows every blueprint carrying it (all folders), so the title always says what you are looking at.</summary>
    public class LibraryView
    {
        /// <summary>Project code; null = no script filter.</summary>
        public string Code { get; private set; }
        /// <summary>null = all folders, "" = only directly in local, else a folder relative to local ("Ships/Old").</summary>
        public string Folder { get; private set; }

        public void SelectFolder(string folder) { Folder = folder; Code = null; }
        public void SelectScript(string code) { Code = code; Folder = null; }
        public void ClearScript() { Code = null; }

        public IEnumerable<BpEntry> Filter(IEnumerable<BpEntry> entries, string search = null)
        {
            var q = entries ?? Enumerable.Empty<BpEntry>();
            if (Code != null) q = q.Where(e => e.Codes.Contains(Code, StringComparer.OrdinalIgnoreCase));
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
