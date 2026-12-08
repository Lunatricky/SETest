using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>One block seen by the streaming scan (no XmlDocument).</summary>
    public class BlockInfo
    {
        /// <summary>xsi:type without the MyObjectBuilder_ prefix, e.g. Cockpit, ShipConnector, MyProgrammableBlock.</summary>
        public string Type;
        public string Subtype;
        /// <summary>CustomName, or null when the block uses its default name.</summary>
        public string Name;
        public int X, Y, Z;
        public int Grid;
        /// <summary>Index among all programmable blocks (same numbering as push --pick), or -1.</summary>
        public int PbIndex = -1;
        /// <summary>Custom Data text (only for blocks that have one).</summary>
        public string CustomData;
        /// <summary>Position among all blocks in document order (projector blocks and blocks inside projections included); the same order as BlueprintFile.AllBlocks(), so Apply setup can find the block in the DOM.</summary>
        public int Ordinal = -1;
        /// <summary>True for a projector block: the scan does not read its Custom Data (CustomData stays null).</summary>
        public bool CustomDataNotScanned;
        public string Label { get { return !string.IsNullOrEmpty(Name) ? Name : Subtype ?? Type; } }
    }

    public class GridInfo
    {
        public int Index;
        public string Name = "(unnamed grid)";
        /// <summary>A grid stored in a projector's projection (not built yet). Label then reads 'Projector "X" > grid Y'.</summary>
        public bool Projected;
        public string Label;
        public bool IsStatic;
        public string GridSize;
        public List<BlockInfo> Blocks = new List<BlockInfo>();
        /// <summary>Block group name -> positions (Min) of its blocks on this grid.</summary>
        public Dictionary<string, List<int[]>> Groups = new Dictionary<string, List<int[]>>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Everything Check setup needs: blocks with type, subtype, name and position, block groups, grid names and static flags.</summary>
    public class BlueprintScanResult
    {
        public string Dir, Name, Error;
        public List<GridInfo> Grids = new List<GridInfo>();
        public BlueprintInfo Info;
        public IEnumerable<BlockInfo> AllBlocks { get { return Grids.SelectMany(g => g.Blocks); } }

        public bool InGroup(BlockInfo b, string group)
        {
            var g = Grids[b.Grid];
            List<int[]> pos;
            if (!g.Groups.TryGetValue(group, out pos)) return false;
            return pos.Any(p => p[0] == b.X && p[1] == b.Y && p[2] == b.Z);
        }

        /// <summary>Group names across all grids.</summary>
        public HashSet<string> GroupNames
        {
            get { var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var g in Grids) foreach (var k in g.Groups.Keys) h.Add(k); return h; }
        }
    }

    public static class BlueprintScan
    {
        /// <summary>Streams bp.sbc once. A 127 MB ship stays a few MB: script bodies are not kept, only Custom Data and names.</summary>
        public static BlueprintScanResult Read(string dir)
        {
            dir = dir.TrimEnd('\\', '/');
            var res = new BlueprintScanResult { Dir = dir, Name = Path.GetFileName(dir) };
            var sbc = Path.Combine(dir, "bp.sbc");
            try
            {
                using (var fs = new FileStream(sbc, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                    Stream src = fs;
                    if (b0 == 0x1F && b1 == 0x8B) src = new GZipStream(fs, CompressionMode.Decompress);
                    var rs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true, IgnoreComments = true };
                    using (var r = XmlReader.Create(src, rs))
                    {
                        var v = new ScanVisitor { Res = res };
                        BlueprintWalk.Walk(r, v);
                        foreach (var kv in v.Ctx) { kv.Key.Name = kv.Value.Name; kv.Key.Label = kv.Value.Label; }
                    }
                }
            }
            catch (Exception ex) { res.Error = ex.Message; }
            return res;
        }

        class ScanVisitor : BlueprintVisitor
        {
            public BlueprintScanResult Res;
            public List<KeyValuePair<GridInfo, GridCtx>> Ctx = new List<KeyValuePair<GridInfo, GridCtx>>();
            int _pbs, _ord;
            GridInfo G(GridCtx g) { return (GridInfo)g.Tag; }
            public override void GridStart(GridCtx g)
            {
                var gi = new GridInfo { Index = Res.Grids.Count, Projected = g.Projected };
                Res.Grids.Add(gi);
                g.Tag = gi;
                Ctx.Add(new KeyValuePair<GridInfo, GridCtx>(gi, g));
            }
            public override bool GridField(GridCtx g, XmlReader r)
            {
                var gi = G(g);
                var name = r.LocalName;
                if (name == "IsStatic") { gi.IsStatic = string.Equals(r.ReadElementContentAsString().Trim(), "true", StringComparison.OrdinalIgnoreCase); return true; }
                if (name == "GridSizeEnum") { gi.GridSize = r.ReadElementContentAsString(); return true; }
                if (name == "BlockGroups") { ReadGroups(r, gi); return true; }
                return false;
            }
            public override void ProjectorBlock(GridCtx g, string type, string subtype, string name, int x, int y, int z)
            {
                G(g).Blocks.Add(new BlockInfo { Type = ShortType(type), Subtype = subtype, Name = string.IsNullOrEmpty(name) ? null : name, X = x, Y = y, Z = z, Grid = G(g).Index, Ordinal = _ord++, CustomDataNotScanned = true });
            }
            public override void Block(GridCtx g, XmlReader r, string type)
            {
                var gi = G(g);
                var b = new BlockInfo { Type = ShortType(type), Grid = gi.Index, Ordinal = _ord++ };
                if (type == "MyObjectBuilder_MyProgrammableBlock" || type.EndsWith(":MyObjectBuilder_MyProgrammableBlock")) b.PbIndex = _pbs++;
                gi.Blocks.Add(b);
                if (r.IsEmptyElement) { r.Read(); return; }
                ReadBlock(r, b);
            }
        }

        public static string ShortType(string xsiType)
        {
            var t = xsiType ?? "";
            int c = t.LastIndexOf(':'); if (c >= 0) t = t.Substring(c + 1);
            return t.StartsWith("MyObjectBuilder_") ? t.Substring("MyObjectBuilder_".Length) : t;
        }

        static void ReadGroups(XmlReader r, GridInfo grid)
        {
            if (r.IsEmptyElement) { r.Read(); return; }
            using (var sub = r.ReadSubtree())
            {
                List<int[]> pos = null;
                int[] cur = null;
                sub.Read();
                bool more = sub.Read();
                while (more && !sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element)
                    {
                        var n = sub.LocalName;
                        if (n == "MyObjectBuilder_BlockGroup") { pos = new List<int[]>(); cur = null; more = sub.Read(); continue; }
                        if (n == "Name")
                        {
                            var gname = sub.ReadElementContentAsString();
                            if (pos != null)
                            {
                                List<int[]> ex;
                                if (grid.Groups.TryGetValue(gname, out ex)) { ex.AddRange(pos); pos = ex; } else grid.Groups[gname] = pos;
                            }
                            continue;
                        }
                        if (n == "Vector3I")
                        {
                            cur = new int[3];
                            if (pos != null) pos.Add(cur);
                            more = sub.Read(); continue;
                        }
                        if (n == "X" || n == "Y" || n == "Z")
                        {
                            int v; int.TryParse(sub.ReadElementContentAsString(), out v);
                            if (cur != null) cur[n == "X" ? 0 : n == "Y" ? 1 : 2] = v;
                            continue;
                        }
                    }
                    more = sub.Read();
                }
            }
            r.Read();
        }

        static void ReadBlock(XmlReader r, BlockInfo b)
        {
            var cd = new StringBuilder();
            bool hasCd = false;
            using (var sub = r.ReadSubtree())
            {
                sub.Read();
                int d = sub.Depth;
                sub.Read();
                string pendingKey = null;
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == d + 1)
                    {
                        var n = sub.LocalName;
                        if (n == "SubtypeName") { b.Subtype = sub.ReadElementContentAsString(); continue; }
                        if (n == "CustomName") { var v = sub.ReadElementContentAsString(); b.Name = string.IsNullOrEmpty(v) ? null : v; continue; }
                        if (n == "Min")
                        {
                            int x, y, z;
                            int.TryParse(sub.GetAttribute("x"), out x); int.TryParse(sub.GetAttribute("y"), out y); int.TryParse(sub.GetAttribute("z"), out z);
                            b.X = x; b.Y = y; b.Z = z;
                            sub.Skip(); continue;
                        }
                        if (n == "CustomData") { cd.Append(sub.ReadElementContentAsString()); hasCd = true; continue; }
                        if (n != "ComponentContainer") { sub.Skip(); continue; }
                    }
                    if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "Key") { pendingKey = sub.ReadElementContentAsString(); continue; }
                    if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "Value" && pendingKey != null)
                    {
                        if (string.Equals(pendingKey.Trim(), BlueprintFile.CustomDataKey, StringComparison.OrdinalIgnoreCase)) { cd.Append(sub.ReadElementContentAsString()); hasCd = true; }
                        else sub.Skip();
                        pendingKey = null;
                        continue;
                    }
                    if (sub.NodeType == XmlNodeType.Element && (sub.LocalName == "TextPanelsContents" || sub.LocalName == "Program" || sub.LocalName == "Storage" && sub.Depth == d + 1)) { sub.Skip(); continue; }
                    sub.Read();
                }
            }
            if (hasCd) b.CustomData = cd.ToString();
        }
    }
}
