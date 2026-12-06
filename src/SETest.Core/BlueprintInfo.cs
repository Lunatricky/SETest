using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace SETest.Core
{
    /// <summary>Lightweight programmable-block facts, with no XmlDocument and no script body.</summary>
    public class PbInfo
    {
        public int Index;
        public string Name, Grid, FirstLine;
        public bool HasCustomName;
        public string CustomData;
        public string StampCode, StampSha, StampText, ScriptSummary;

        public bool HasTag(string tag) { return (Name ?? "").IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0; }

        public static PbInfo From(PbBlock b)
        {
            return new PbInfo
            {
                Index = b.Index, Name = b.DisplayName, Grid = b.Grid, FirstLine = b.FirstLine,
                HasCustomName = b.HasCustomName, CustomData = b.CustomData,
                StampCode = b.StampCode, StampSha = b.StampSha, StampText = b.StampText, ScriptSummary = b.ScriptSummary,
            };
        }

        internal void Finish()
        {
            if (string.IsNullOrEmpty(Name)) Name = "Programmable Block";
            var f = FirstLine ?? "";
            var m = PbBlock.StampRx.Match(f);
            if (m.Success)
            {
                StampCode = m.Groups["code"].Value.ToUpperInvariant();
                StampSha = m.Groups["sha"].Value;
                StampText = f.Length > 2 ? f.Substring(2).Trim() : f;
                ScriptSummary = StampText;
            }
            else if (f.Trim().Length == 0) ScriptSummary = "(empty)";
            else
            {
                var t = f.Trim();
                ScriptSummary = "unstamped: " + (t.Length > 40 ? t.Substring(0, 40) + "…" : t);
            }
        }
    }

    public class BlueprintInfo
    {
        public string Name, Dir, Error;
        public int Grids, Blocks;
        public bool Gzip;
        public List<PbInfo> Pbs = new List<PbInfo>();
    }

    /// <summary>Forces the large-object heap to be given back after a full blueprint load.</summary>
    public static class Mem
    {
        public static void Release()
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
        }
    }

    public partial class BlueprintFile
    {
        public void Release()
        {
            if (Pbs != null)
            {
                foreach (var p in Pbs) { p.El = null; p.Owner = null; }
                Pbs.Clear();
            }
            Doc = null;
            OriginalBytes = null;
            XmlBytes = null;
        }

        /// <summary>
        /// Streams a blueprint and returns PB names, stamps (first line of the script only) and Custom Data.
        /// Does not build an XmlDocument, so a 127 MB ship stays a few MB instead of ~700 MB.
        /// </summary>
        public static BlueprintInfo ReadInfo(string dir)
        {
            dir = dir.TrimEnd('\\', '/');
            var info = new BlueprintInfo { Dir = dir, Name = Path.GetFileName(dir) };
            var sbc = Path.Combine(dir, "bp.sbc");
            try
            {
                using (var fs = new FileStream(sbc, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                    Stream src = fs;
                    if (b0 == 0x1F && b1 == 0x8B) { info.Gzip = true; src = new GZipStream(fs, CompressionMode.Decompress); }
                    var rs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true, IgnoreComments = true };
                    using (var r = XmlReader.Create(src, rs))
                    {
                        int blocksDepth = -1;
                        int gridDepth = -1;
                        int pbsAtGridStart = 0;
                        string gridName = "(unnamed grid)";
                        r.Read();
                        while (!r.EOF)
                        {
                            if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "CubeBlocks") { blocksDepth = -1; r.Read(); continue; }
                            if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "CubeGrid") { gridDepth = -1; r.Read(); continue; }
                            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                            var name = r.LocalName;
                            if (name == "CubeGrid")
                            {
                                info.Grids++;
                                gridName = "(unnamed grid)";
                                gridDepth = r.Depth;
                                pbsAtGridStart = info.Pbs.Count;
                                r.Read(); continue;
                            }
                            // Keen puts DisplayName after CubeBlocks; assign it to PBs already collected on this grid.
                            if (name == "DisplayName" && gridDepth >= 0 && r.Depth == gridDepth + 1)
                            {
                                var v = r.ReadElementContentAsString();
                                if (!string.IsNullOrEmpty(v))
                                {
                                    gridName = v;
                                    for (int i = pbsAtGridStart; i < info.Pbs.Count; i++)
                                        info.Pbs[i].Grid = gridName;
                                }
                                continue;
                            }
                            if (name == "CubeBlocks") { blocksDepth = r.IsEmptyElement ? -1 : r.Depth; r.Read(); continue; }
                            if (blocksDepth >= 0 && r.Depth == blocksDepth + 1)
                            {
                                info.Blocks++;
                                var type = r.GetAttribute("type", XsiNs) ?? "";
                                if (type == "MyObjectBuilder_MyProgrammableBlock" && !r.IsEmptyElement)
                                {
                                    var pb = ReadPbInfo(r, gridName, info.Pbs.Count);
                                    pb.Finish();
                                    info.Pbs.Add(pb);
                                    continue;
                                }
                                r.Skip(); continue;
                            }
                            if (name != "Definitions" && name != "ShipBlueprints" && name != "ShipBlueprint" && name != "CubeGrids")
                            { r.Skip(); continue; }
                            r.Read();
                        }
                    }
                }
            }
            catch (Exception ex) { info.Error = ex.Message; }
            return info;
        }

        static PbInfo ReadPbInfo(XmlReader r, string grid, int index)
        {
            var pb = new PbInfo { Index = index, Grid = grid, CustomData = "" };
            int number = 0;
            var cd = new StringBuilder();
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
                        if (sub.LocalName == "CustomName") { pb.Name = sub.ReadElementContentAsString(); pb.HasCustomName = !string.IsNullOrEmpty(pb.Name); continue; }
                        if (sub.LocalName == "Program") { pb.FirstLine = ReadFirstLine(sub); continue; }
                        if (sub.LocalName == "NumberInGrid") { int.TryParse(sub.ReadElementContentAsString(), out number); continue; }
                        if (sub.LocalName == "CustomData") { cd.Append(sub.ReadElementContentAsString()); continue; }
                        if (sub.LocalName != "ComponentContainer") { sub.Skip(); continue; }
                        // ComponentContainer is walked so we can read the Custom Data item below

                    }
                    if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "Key")
                    {
                        pendingKey = sub.ReadElementContentAsString();
                        continue;
                    }
                    if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "Value" && pendingKey != null)
                    {
                        if (string.Equals(pendingKey.Trim(), CustomDataKey, StringComparison.OrdinalIgnoreCase))
                            cd.Append(sub.ReadElementContentAsString());
                        else sub.Skip();
                        pendingKey = null;
                        continue;
                    }
                    if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "item") pendingKey = null;
                    sub.Read();
                }
            }
            if (string.IsNullOrEmpty(pb.Name)) pb.Name = "Programmable Block" + (number > 1 ? " " + number : "");
            pb.CustomData = cd.ToString();
            return pb;
        }

        /// <summary>Reads only the first line of an element's text, without keeping the rest (scripts can be 100 KB).</summary>
        static string ReadFirstLine(XmlReader r)
        {
            if (r.IsEmptyElement) { r.Read(); return ""; }
            var sb = new StringBuilder(160);
            bool got = false;
            var buf = new char[256];
            int depth = r.Depth;
            if (!r.Read()) return "";
            while (!r.EOF && r.Depth >= depth)
            {
                if (r.Depth == depth && r.NodeType == XmlNodeType.EndElement) { r.Read(); break; }
                if (r.NodeType == XmlNodeType.Text || r.NodeType == XmlNodeType.CDATA || r.NodeType == XmlNodeType.SignificantWhitespace || r.NodeType == XmlNodeType.Whitespace)
                {
                    try
                    {
                        int n;
                        while ((n = r.ReadValueChunk(buf, 0, buf.Length)) > 0)
                        {
                            if (got) continue;
                            int i;
                            for (i = 0; i < n; i++) if (buf[i] == '\n') break;
                            if (i < n) { sb.Append(buf, 0, i); got = true; }
                            else sb.Append(buf, 0, n);
                        }
                    }
                    catch (InvalidOperationException) { }
                    if (!r.Read()) break;
                }
                else if (!r.Read()) break;
            }
            return sb.ToString().TrimEnd('\r');
        }
    }
}
