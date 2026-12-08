using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>One projector block and what its projection holds.</summary>
    public class ProjectorRow
    {
        /// <summary>Projector number in document order (projections included).</summary>
        public int Index;
        public string Name;
        /// <summary>Where the projector sits: the grid label ('Projector "Bay" &gt; grid Missile' when it is itself inside a projection).</summary>
        public string Grid;
        /// <summary>0 = on a real grid; 1 = inside one projection; 2+ = nested deeper.</summary>
        public int Depth;
        public int ProjectedGrids, ProjectedBlocks, NestedProjectors;
        /// <summary>Approximate size of the projection XML (UTF-8).</summary>
        public long Bytes;
        public List<string> GridNames = new List<string>();
        public bool HasProjection { get { return ProjectedGrids > 0; } }
        public bool Nested { get { return Depth > 0; } }
        internal XmlElement El;
        public string Signature { get { return Index + "|" + Name + "|" + Depth + "|" + ProjectedGrids + "|" + ProjectedBlocks; } }
    }

    public enum ProjectionClean
    {
        /// <summary>Projections held by projectors that are themselves inside a projection (a printed ship's own printers).</summary>
        Nested,
        /// <summary>Every projection in the blueprint.</summary>
        All,
        /// <summary>Only the projectors listed by number.</summary>
        Selected,
    }

    /// <summary>
    /// Projector list and projection cleaner. Removing a projection deletes the projector's ProjectedGrids (older files: ProjectedGrid)
    /// element; the projector block itself and its settings (offset, rotation, keep projection) stay.
    /// </summary>
    public static class Projections
    {
        public static List<ProjectorRow> List(string dir)
        {
            var bp = BlueprintFile.Load(dir);
            try { return List(bp); }
            finally { bp.Release(); Mem.Release(); }
        }

        public static List<ProjectorRow> List(BlueprintFile bp)
        {
            var res = new List<ProjectorRow>();
            foreach (var b in bp.AllBlocksWithGrid())
            {
                if (!Location.IsProjectorType(b.El.GetAttribute("type", BlueprintFile.XsiNs))) continue;
                int depth = 0;
                for (var g = b.Grid; g != null && g.Projected; g = g.Parent) depth++;
                var cn = BlueprintFile.ChildEl(b.El, "CustomName");
                var st = BlueprintFile.ChildEl(b.El, "SubtypeName");
                var row = new ProjectorRow
                {
                    Index = res.Count, El = b.El, Depth = depth, Grid = b.Grid.Label,
                    Name = cn != null && cn.InnerText.Length > 0 ? cn.InnerText : st != null && st.InnerText.Length > 0 ? st.InnerText : "Projector",
                };
                foreach (var c in Containers(b.El))
                {
                    var grids = c.LocalName == "ProjectedGrid" ? new List<XmlElement> { c } : c.ChildNodes.OfType<XmlElement>().ToList();
                    foreach (var g in grids)
                    {
                        row.ProjectedGrids++;
                        var dn = BlueprintFile.ChildEl(g, "DisplayName");
                        row.GridNames.Add(dn == null || dn.InnerText.Length == 0 ? "(unnamed grid)" : dn.InnerText);
                    }
                    foreach (XmlNode n in c.SelectNodes(".//*[local-name()='CubeBlocks']/*"))
                    {
                        var e = n as XmlElement;
                        if (e == null) continue;
                        row.ProjectedBlocks++;
                        if (Location.IsProjectorType(e.GetAttribute("type", BlueprintFile.XsiNs))) row.NestedProjectors++;
                    }
                    row.Bytes += Size(c);
                }
                res.Add(row);
            }
            return res;
        }

        static List<XmlElement> Containers(XmlElement projector)
        {
            return projector.ChildNodes.OfType<XmlElement>().Where(c => (c.LocalName == "ProjectedGrids" || c.LocalName == "ProjectedGrid") && (c.LocalName == "ProjectedGrid" || c.HasChildNodes)).ToList();
        }

        static long Size(XmlElement e)
        {
            var cs = new CountStream();
            using (var w = XmlWriter.Create(cs, new XmlWriterSettings { Encoding = new UTF8Encoding(false), OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment, CheckCharacters = false }))
                e.WriteTo(w);
            return cs.Count;
        }

        /// <summary>Which projectors a clean would empty (only those that hold a projection).</summary>
        public static List<ProjectorRow> Plan(List<ProjectorRow> rows, ProjectionClean mode, ICollection<int> selected = null)
        {
            var hit = rows.Where(r => r.HasProjection && (mode == ProjectionClean.All || (mode == ProjectionClean.Nested && r.Nested) || (mode == ProjectionClean.Selected && selected != null && selected.Contains(r.Index)))).ToList();
            // a projection inside one that is removed goes with it: list only the outermost
            return hit.Where(r => !hit.Any(o => o != r && IsInside(r.El, o.El))).ToList();
        }

        static bool IsInside(XmlElement inner, XmlElement outer)
        {
            for (var n = inner.ParentNode; n != null; n = n.ParentNode) if (n == outer) return true;
            return false;
        }

        /// <summary>Removes the planned projections (snapshot first, verify by re-listing, restore on failure).</summary>
        public static WriteOutcome Clean(HistoryStore h, string dir, ProjectionClean mode, ICollection<int> selected = null, bool dryRun = false, string family = null)
        {
            List<string> expected = null;
            return GuardedWrite.Run(h, dir, "Before Clear projections (" + mode.ToString().ToLowerInvariant() + ")", bp =>
            {
                var rows = List(bp);
                if (mode == ProjectionClean.Selected && selected != null)
                    foreach (var i in selected) if (i < 0 || i >= rows.Count) throw new ArgumentException("no projector #" + i + " (this blueprint has " + rows.Count + ")");
                var plan = Plan(rows, mode, selected);
                if (plan.Count == 0) return null;
                int blocks = plan.Sum(r => r.ProjectedBlocks); long bytes = plan.Sum(r => r.Bytes);
                var what = "clear " + plan.Count + " projection" + (plan.Count == 1 ? "" : "s") + " (" + string.Join(", ", plan.Select(r => "#" + r.Index + " '" + r.Name + "'" + (r.Nested ? " in " + r.Grid : ""))) + "; "
                           + blocks.ToString("N0") + " projected blocks, " + BlueprintIndex.FormatBytes(bytes) + ")";
                foreach (var r in plan) foreach (var c in Containers(r.El)) c.ParentNode.RemoveChild(c);
                expected = List(bp).Select(r => r.Signature).ToList();
                return what;
            }, chk =>
            {
                var got = List(chk).Select(r => r.Signature).ToList();
                if (!got.SequenceEqual(expected)) throw new InvalidDataException("check failed: the projectors read back differ from what was written (" + got.Count + " vs " + expected.Count + ")");
                if (mode != ProjectionClean.Selected && List(chk).Any(r => r.HasProjection && (mode == ProjectionClean.All || r.Nested))) throw new InvalidDataException("check failed: a projection is still there");
            }, dryRun, null, family);
        }

        class CountStream : Stream
        {
            public long Count;
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { return Count; } }
            public override long Position { get { return Count; } set { } }
            public override void Flush() { }
            public override int Read(byte[] b, int o, int c) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { }
            public override void Write(byte[] b, int o, int c) { Count += c; }
        }
    }
}
