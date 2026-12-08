using System;
using System.Collections.Generic;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// A grid seen while walking a blueprint: a real (top-level) grid, or a grid stored inside a projector's projection.
    /// Projected grids sit at Projector block &gt; ProjectedGrids &gt; MyObjectBuilder_CubeGrid (older files: &gt; ProjectedGrid),
    /// and a projected grid can hold another projector, so they nest.
    /// </summary>
    public class GridCtx
    {
        public string Name = "(unnamed grid)";
        public GridCtx Parent;
        /// <summary>Name of the projector block holding this grid (null for a real grid).</summary>
        public string Projector;
        public bool Projected { get { return Projector != null; } }
        public int Index;
        public object Tag;

        /// <summary>"Ship" for a real grid; 'Projector "Missile Bay" &gt; grid H2 Missile' for a projected one (nested ones chain).</summary>
        public string Label { get { return Location.LabelFor(this); } }
    }

    public static class Location
    {
        public static string LabelFor(GridCtx g)
        {
            if (g == null) return "";
            if (!g.Projected) return g.Name;
            var prefix = g.Parent != null && g.Parent.Projected ? LabelFor(g.Parent) + " > " : "";
            return prefix + "Projector \"" + g.Projector + "\" > grid " + g.Name;
        }

        public static bool IsProjectorType(string xsiType)
        {
            return !string.IsNullOrEmpty(xsiType) && xsiType.IndexOf("Projector", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>Callbacks for <see cref="BlueprintWalk"/>. Block handlers must consume the element (Skip, ReadSubtree, ReadElement...).</summary>
    public abstract class BlueprintVisitor
    {
        public virtual void GridStart(GridCtx g) { }
        /// <summary>A direct child of a grid other than CubeBlocks. Return true if you consumed it.</summary>
        public virtual bool GridField(GridCtx g, XmlReader r) { return false; }
        public virtual void GridEnd(GridCtx g) { }
        /// <summary>A block that is not a projector. Must consume the element.</summary>
        public abstract void Block(GridCtx g, XmlReader r, string xsiType);
        /// <summary>A projector block (its children are read by the walker). Called once, before its projected grids.</summary>
        public virtual void ProjectorBlock(GridCtx g, string xsiType, string subtype, string name, int x, int y, int z) { }
    }

    /// <summary>
    /// Streams a blueprint's grids and blocks in document order, descending into projector projections (recursively).
    /// Document order matters: PB numbers (#0, #1 ...) must match the DOM order used by BlueprintFile.
    /// </summary>
    public static class BlueprintWalk
    {
        public static void Walk(XmlReader r, BlueprintVisitor v)
        {
            int grids = 0;
            r.Read();
            while (!r.EOF)
            {
                if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                var name = r.LocalName;
                if (name == "CubeGrid")
                {
                    if (r.IsEmptyElement) { r.Read(); continue; }
                    WalkGrid(r, new GridCtx { Index = grids++ }, v);
                    continue;
                }
                if (name == "Definitions" || name == "ShipBlueprints" || name == "ShipBlueprint" || name == "CubeGrids") { r.Read(); continue; }
                r.Skip();
            }
        }

        /// <summary>r is on a non-empty grid element. Leaves r on its end element (the caller's loop reads past it).</summary>
        static void WalkGrid(XmlReader r, GridCtx g, BlueprintVisitor v)
        {
            v.GridStart(g);
            using (var sub = r.ReadSubtree())
            {
                sub.Read();
                int d = sub.Depth;
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == d + 1)
                    {
                        if (sub.LocalName == "CubeBlocks") { WalkBlocks(sub, g, v); continue; }
                        if (sub.LocalName == "DisplayName")
                        {
                            var n = sub.ReadElementContentAsString();
                            if (!string.IsNullOrEmpty(n)) g.Name = n;
                            continue;
                        }
                        if (v.GridField(g, sub)) continue;
                        sub.Skip(); continue;
                    }
                    sub.Read();
                }
            }
            v.GridEnd(g);
        }

        static void WalkBlocks(XmlReader r, GridCtx g, BlueprintVisitor v)
        {
            if (r.IsEmptyElement) { r.Read(); return; }
            using (var sub = r.ReadSubtree())
            {
                sub.Read();
                int d = sub.Depth;
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == d + 1)
                    {
                        var type = sub.GetAttribute("type", BlueprintFile.XsiNs) ?? "";
                        if (Location.IsProjectorType(type) && !sub.IsEmptyElement) { WalkProjector(sub, g, type, v); continue; }
                        if (Location.IsProjectorType(type)) { v.ProjectorBlock(g, type, null, null, 0, 0, 0); sub.Read(); continue; }
                        v.Block(g, sub, type);
                        continue;
                    }
                    sub.Read();
                }
            }
            r.Read(); // past </CubeBlocks>
        }

        static void WalkProjector(XmlReader r, GridCtx g, string type, BlueprintVisitor v)
        {
            string subtype = null, name = null;
            int x = 0, y = 0, z = 0;
            bool reported = false;
            using (var sub = r.ReadSubtree())
            {
                sub.Read();
                int d = sub.Depth;
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == d + 1)
                    {
                        var n = sub.LocalName;
                        if (n == "SubtypeName") { subtype = sub.ReadElementContentAsString(); continue; }
                        if (n == "CustomName") { name = sub.ReadElementContentAsString(); continue; }
                        if (n == "Min")
                        {
                            int.TryParse(sub.GetAttribute("x"), out x); int.TryParse(sub.GetAttribute("y"), out y); int.TryParse(sub.GetAttribute("z"), out z);
                            sub.Skip(); continue;
                        }
                        if (n == "ProjectedGrids" || n == "ProjectedGrid")
                        {
                            if (!reported) { v.ProjectorBlock(g, type, subtype, name, x, y, z); reported = true; }
                            var label = string.IsNullOrEmpty(name) ? (string.IsNullOrEmpty(subtype) ? "Projector" : subtype) : name;
                            if (sub.IsEmptyElement) { sub.Read(); continue; }
                            if (n == "ProjectedGrid")
                            {
                                // old format: the element itself is the grid
                                WalkGrid(sub, new GridCtx { Parent = g, Projector = label, Index = -1 }, v);
                                sub.Read();
                                continue;
                            }
                            using (var gs = sub.ReadSubtree())
                            {
                                gs.Read();
                                int gd = gs.Depth;
                                gs.Read();
                                while (!gs.EOF)
                                {
                                    if (gs.NodeType == XmlNodeType.Element && gs.Depth == gd + 1)
                                    {
                                        if (gs.IsEmptyElement) { gs.Read(); continue; }
                                        WalkGrid(gs, new GridCtx { Parent = g, Projector = label, Index = -1 }, v);
                                        gs.Read();
                                        continue;
                                    }
                                    gs.Read();
                                }
                            }
                            sub.Read();
                            continue;
                        }
                        sub.Skip(); continue;
                    }
                    sub.Read();
                }
            }
            if (!reported) v.ProjectorBlock(g, type, subtype, name, x, y, z);
        }
    }
}
