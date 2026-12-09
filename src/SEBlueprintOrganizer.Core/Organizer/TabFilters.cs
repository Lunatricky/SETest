using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v12b: the filters of the Duplicates, History and Projections tabs. One <see cref="FilterChoice"/> per filter (a list of options, any number
    /// selected = "any of these") plus a date range for History. Filters combine with each other and with the search text (all must match).
    /// </summary>
    public class FilterChoice
    {
        public string Key, Label;
        public List<string> Options = new List<string>();
        public HashSet<string> Selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool Active { get { return Selected.Count > 0; } }
        public FilterChoice(string key, string label, params string[] options) { Key = key; Label = label; Options.AddRange(options); }
        /// <summary>True when no option is selected, or <paramref name="value"/> is one of the selected options.</summary>
        public bool Passes(string value) { return Selected.Count == 0 || (value != null && Selected.Contains(value)); }
        /// <summary>True when no option is selected, or one of <paramref name="values"/> is selected.</summary>
        public bool PassesAny(IEnumerable<string> values) { return Selected.Count == 0 || values.Any(v => v != null && Selected.Contains(v)); }
        public string ChipText { get { return Label + ": " + string.Join(", ", Options.Where(o => Selected.Contains(o))); } }
    }

    /// <summary>Duplicates tab filters.</summary>
    public class DupFilters
    {
        public const string Exact = "exact", Near = "near", Older = "older version", Part = "part of", Docked = "docked in";
        public const string ByGrid = "grid", ByBlocks = "blocks";
        public const string Local = "local", Workshop = "Workshop";
        public FilterChoice Type = new FilterChoice("type", "Type", Exact, Near, Older, Part, Docked);
        public FilterChoice Matched = new FilterChoice("matched", "Matched by", ByGrid, ByBlocks);
        public FilterChoice Folder = new FilterChoice("folder", "Folder", Local, Workshop);
        public bool SelectedOnly;
        public bool Active { get { return Type.Active || Matched.Active || Folder.Active || SelectedOnly; } }
        public void Clear() { Type.Selected.Clear(); Matched.Selected.Clear(); Folder.Selected.Clear(); SelectedOnly = false; }

        public static string TypeOf(DupRow r)
        {
            switch (r.Kind)
            {
                case DupKind.Exact: return Exact;
                case DupKind.Near: return Near;
                case DupKind.Older: return Older;
                case DupKind.Part: return Part;
                case DupKind.Docked: return Docked;
                default: return "";
            }
        }

        /// <summary>"grid" and/or "blocks": what the match of this row is based on (from the Why text and the part link).</summary>
        public static List<string> MatchedBy(DupRow r)
        {
            var res = new List<string>();
            var why = r.Why ?? "";
            if (r.Kind == DupKind.Exact) res.Add(ByGrid);
            if (why.IndexOf("grid EntityId", StringComparison.OrdinalIgnoreCase) >= 0 || why.IndexOf("subgrid", StringComparison.OrdinalIgnoreCase) >= 0) res.Add(ByGrid);
            if (why.IndexOf("block id", StringComparison.OrdinalIgnoreCase) >= 0) res.Add(ByBlocks);
            if (r.PartOf != null)
            {
                if (r.PartOf.ByGrids && !res.Contains(ByGrid)) res.Add(ByGrid);
                if (!r.PartOf.ByGrids && !res.Contains(ByBlocks)) res.Add(ByBlocks);
            }
            return res;
        }

        /// <summary>local, or Workshop when the blueprint sits in a folder named "workshop".</summary>
        public static string FolderOf(string relPath)
        {
            var parts = (relPath ?? "").Replace('\\', '/').Split('/');
            return parts.Take(Math.Max(0, parts.Length - 1)).Any(p => string.Equals(p, "workshop", StringComparison.OrdinalIgnoreCase)) ? Workshop : Local;
        }

        public bool Passes(DupRow r, bool selected)
        {
            if (SelectedOnly && !selected) return false;
            if (!Type.Passes(TypeOf(r))) return false;
            if (Matched.Active && !Matched.PassesAny(MatchedBy(r))) return false;
            if (!Folder.Passes(FolderOf(r.E.RelPath))) return false;
            return true;
        }
    }

    /// <summary>History tab filters.</summary>
    public class HistoryFilters
    {
        public const string Edit = "edit", Delete = "delete", Move = "move", Notes = "notes", Restore = "restore";
        public FilterChoice Action = new FilterChoice("action", "Action", Edit, Delete, Move, Notes, Restore);
        public DateTime? From, To;
        public bool GoneOnly;
        public bool Active { get { return Action.Active || From != null || To != null || GoneOnly; } }
        public void Clear() { Action.Selected.Clear(); From = To = null; GoneOnly = false; }

        /// <summary>The action of a snapshot from its trigger text ("Before delete of X" = delete, "Before move to Y" = move, notes = notes file / canonical / tags / link, restore = restore).</summary>
        public static string ActionOf(string trigger)
        {
            var t = (trigger ?? "").ToLowerInvariant();
            if (t.Contains("restore")) return Restore;
            if (t.Contains("delete")) return Delete;
            if (t.Contains("move")) return Move;
            if (t.Contains("notes") || t.Contains("canonical") || t.Contains("tag") || t.Contains("link")) return Notes;
            return Edit;
        }

        public bool Passes(SnapshotInfo s, bool blueprintExists)
        {
            if (GoneOnly && blueprintExists) return false;
            if (!Action.Passes(ActionOf(s.Trigger))) return false;
            var d = s.CreatedLocal.Date;
            if (From != null && d < From.Value.Date) return false;
            if (To != null && d > To.Value.Date) return false;
            return true;
        }

        public string DateChip
        {
            get
            {
                if (From == null && To == null) return null;
                return "Date: " + (From == null ? "…" : From.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) + " – " + (To == null ? "…" : To.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>What the Projections filters need about one blueprint (computed from its projectors).</summary>
    public class ProjectionStats
    {
        /// <summary>Deepest nesting: 1 = a projection inside a projection, 2 = one more level, ...</summary>
        public int Depth;
        /// <summary>Projectors that hold a projection (the blueprint's own and nested ones).</summary>
        public int Projectors;
        /// <summary>Small | Large | Mixed: the grid size of the projected grids.</summary>
        public string ProjectedSize = "";
    }

    /// <summary>Projections tab filters.</summary>
    public class ProjectionFilters
    {
        public const string D1 = "1", D2 = "2", D3 = "3 or more";
        public const string P1 = "1", P2 = "2–5", P6 = "6 or more";
        public const string Small = "Small", Large = "Large", Mixed = "Mixed";
        public const string Local = "local", Workshop = "Workshop";
        public FilterChoice Depth = new FilterChoice("depth", "Nesting depth", D1, D2, D3);
        public FilterChoice Projectors = new FilterChoice("projectors", "Projectors", P1, P2, P6);
        public FilterChoice Size = new FilterChoice("size", "Projected grid size", Small, Large, Mixed);
        public FilterChoice Folder = new FilterChoice("folder", "Folder", Local, Workshop);
        public bool Active { get { return Depth.Active || Projectors.Active || Size.Active || Folder.Active; } }
        public void Clear() { Depth.Selected.Clear(); Projectors.Selected.Clear(); Size.Selected.Clear(); Folder.Selected.Clear(); }

        public static string DepthBucket(int d) { return d <= 1 ? D1 : d == 2 ? D2 : D3; }
        public static string ProjectorBucket(int n) { return n <= 1 ? P1 : n <= 5 ? P2 : P6; }

        public bool Passes(BpEntry e, ProjectionStats st)
        {
            if (!Folder.Passes(DupFilters.FolderOf(e.RelPath))) return false;
            if (st == null) return !Depth.Active && !Projectors.Active && !Size.Active;
            if (!Depth.Passes(DepthBucket(st.Depth))) return false;
            if (!Projectors.Passes(ProjectorBucket(st.Projectors))) return false;
            if (!Size.Passes(st.ProjectedSize)) return false;
            return true;
        }
    }

    /// <summary>v12b: reads the projection stats of a blueprint for the Projections filters (one bp.sbc read per blueprint, cached by the caller).</summary>
    public static class ProjectionStatsReader
    {
        public static ProjectionStats Read(string dir)
        {
            var st = new ProjectionStats();
            BlueprintFile bp = null;
            try
            {
                bp = BlueprintFile.Load(dir);
                var sizes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in Projections.List(bp))
                {
                    if (!r.HasProjection) continue;
                    st.Projectors++;
                    if (r.Depth > st.Depth) st.Depth = r.Depth;
                    foreach (var c in r.El.ChildNodes.OfType<XmlElement>())
                    {
                        if (c.LocalName != "ProjectedGrid" && c.LocalName != "ProjectedGrids") continue;
                        var grids = c.LocalName == "ProjectedGrid" ? new List<XmlElement> { c } : c.ChildNodes.OfType<XmlElement>().ToList();
                        foreach (var g in grids)
                        {
                            var gs = BlueprintFile.ChildEl(g, "GridSizeEnum");
                            if (gs != null && gs.InnerText.Length > 0) sizes.Add(gs.InnerText.Trim());
                        }
                    }
                }
                st.ProjectedSize = sizes.Count == 0 ? "" : sizes.Count > 1 ? "Mixed" : sizes.First();
            }
            catch { }
            finally { if (bp != null) bp.Release(); }
            return st;
        }
    }
}