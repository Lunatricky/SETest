using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>A programmable block (MyObjectBuilder_MyProgrammableBlock) inside a blueprint.</summary>
    public class PbBlock
    {
        public XmlElement El;
        /// <summary>Grid label: the grid name, or 'Projector "X" > grid Y' for a PB inside a projection.</summary>
        public string Grid;
        /// <summary>True for a PB stored inside a projector's projection (a copy the projector will print).</summary>
        public bool Projected;
        /// <summary>Position among all programmable blocks in the file (stable across reloads).</summary>
        public int Index;
        public BlueprintFile Owner;

        public static readonly Regex StampRx = new Regex(@"^//\s*(?<code>[A-Za-z]{2,4})\s+(?<sha>[0-9a-f]{7,40}|nogit)\b(?<rest>.*)$");

        public XmlElement Child(string name) { return BlueprintFile.ChildEl(El, name); }

        public string CustomName { get { var c = Child("CustomName"); return c == null ? null : c.InnerText; } }
        public int NumberInGrid { get { int n; var c = Child("NumberInGrid"); return c != null && int.TryParse(c.InnerText, out n) ? n : 0; } }
        public string EntityId { get { var c = Child("EntityId"); return c == null ? "" : c.InnerText; } }
        /// <summary>Block position in its grid: Min x,y,z ("" when the block has no Min, i.e. 0,0,0).</summary>
        public string Position
        {
            get
            {
                var m = Child("Min");
                if (m == null) return "";
                return m.GetAttribute("x") + "," + m.GetAttribute("y") + "," + m.GetAttribute("z");
            }
        }
        /// <summary>The game's default name when CustomName is absent.</summary>
        public string DefaultName { get { return "Programmable Block" + (NumberInGrid > 1 ? " " + NumberInGrid : ""); } }
        public bool HasCustomName { get { return !string.IsNullOrEmpty(CustomName); } }
        public string DisplayName { get { return HasCustomName ? CustomName : DefaultName; } }
        public string Program { get { var c = Child("Program"); return c == null ? null : c.InnerText; } }

        public string FirstLine
        {
            get
            {
                var p = Program;
                if (string.IsNullOrEmpty(p)) return "";
                int i = p.IndexOf('\n');
                return (i < 0 ? p : p.Substring(0, i)).TrimEnd('\r');
            }
        }

        Match Stamp { get { return StampRx.Match(FirstLine); } }
        public string StampCode { get { var m = Stamp; return m.Success ? m.Groups["code"].Value.ToUpperInvariant() : null; } }
        public string StampSha { get { var m = Stamp; return m.Success ? m.Groups["sha"].Value : null; } }
        public string StampText { get { var m = Stamp; return m.Success ? FirstLine.Substring(2).Trim() : null; } }

        public string ScriptSummary
        {
            get
            {
                var p = Program;
                if (p == null || p.Trim().Length == 0) return "(empty)";
                if (StampText != null) return StampText;
                var f = p.TrimStart().Split('\n')[0].Trim();
                return "unstamped: " + (f.Length > 40 ? f.Substring(0, 40) + "…" : f);
            }
        }

        public bool HasTag(string tag) { return DisplayName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0; }

        public string CustomData { get { return BlueprintFile.GetCustomData(El); } }

        /// <summary>Appends " TAG" (e.g. " [FS]") to the block name, creating CustomName if the block uses its default name.</summary>
        public string AppendTag(string tag)
        {
            var name = DisplayName + " " + tag;
            var cn = Child("CustomName");
            if (cn != null) { cn.InnerText = name; return name; }
            cn = El.OwnerDocument.CreateElement("CustomName", El.NamespaceURI);
            cn.InnerText = name;
            var anchor = Child("ShowOnHUD") ?? Child("ShowInTerminal") ?? Child("ShowInToolbarConfig") ?? Child("ShowInInventory")
                         ?? Child("NumberInGrid") ?? Child("Enabled") ?? Child("Program");
            BlueprintFile.InsertBefore(El, cn, anchor);
            return name;
        }

        /// <summary>Sets the block name (CustomName), creating the element if the block uses its default name.</summary>
        public string SetCustomName(string name)
        {
            var cn = Child("CustomName");
            if (cn != null) { cn.InnerText = name; return name; }
            cn = El.OwnerDocument.CreateElement("CustomName", El.NamespaceURI);
            cn.InnerText = name;
            var anchor = Child("ShowOnHUD") ?? Child("ShowInTerminal") ?? Child("ShowInToolbarConfig") ?? Child("ShowInInventory")
                         ?? Child("NumberInGrid") ?? Child("Enabled") ?? Child("Program");
            BlueprintFile.InsertBefore(El, cn, anchor);
            return name;
        }

        public void SetProgram(string text)
        {
            var p = Child("Program");
            if (p == null)
            {
                p = El.OwnerDocument.CreateElement("Program", El.NamespaceURI);
                BlueprintFile.InsertBefore(El, p, Child("Storage"));
            }
            p.InnerText = text;
        }
    }

    /// <summary>bp.sbc loaded with whitespace preserved so a save keeps the file as close to byte-identical as possible.</summary>
    public partial class BlueprintFile
    {
        public const string XsiNs = "http://www.w3.org/2001/XMLSchema-instance";
        /// <summary>Key of the custom data entry in MyModStorageComponent (how SE stores Custom Data).</summary>
        public const string CustomDataKey = "74de02b3-27f9-4960-b1c4-27351f2b06d1";

        public string Name, Dir, SbcPath, B5Path;
        public XmlDocument Doc;
        public List<PbBlock> Pbs = new List<PbBlock>();
        /// <summary>The file exactly as read (what the backup holds).</summary>
        public byte[] OriginalBytes;
        /// <summary>The XML text bytes (OriginalBytes, decompressed if the file was gzip).</summary>
        public byte[] XmlBytes;
        public bool Gzip;
        bool _bom;
        string _decl;

        public static BlueprintFile Load(string dir)
        {
            var b = new BlueprintFile { Dir = dir.TrimEnd('\\', '/') };
            b.Name = Path.GetFileName(b.Dir);
            b.SbcPath = Path.Combine(b.Dir, "bp.sbc");
            b.B5Path = b.SbcPath + "B5";
            var bytes = File.ReadAllBytes(b.SbcPath);
            b.OriginalBytes = bytes;
            if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B) // some blueprints are saved gzip-compressed
            {
                b.Gzip = true;
                using (var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
                using (var outMs = new MemoryStream()) { gz.CopyTo(outMs); bytes = outMs.ToArray(); }
            }
            b.XmlBytes = bytes;
            b._bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            b.Doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            // Normalization=false keeps line endings exactly as stored: the game writes the XML structure with CRLF
            // but text (scripts, Custom Data, LCD text) with LF. A normalising reader would turn all of it into one style.
            using (var ms = new MemoryStream(bytes))
            using (var r = new XmlTextReader(ms) { Normalization = false, WhitespaceHandling = WhitespaceHandling.All, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })
                b.Doc.Load(r);
            var decl = b.Doc.FirstChild as XmlDeclaration;
            b._decl = decl == null ? null : decl.OuterXml;
            b.Scan();
            return b;
        }

        void Scan()
        {
            Pbs.Clear();
            int i = 0;
            foreach (var blk in AllBlocksWithGrid())
            {
                var t = blk.El.GetAttribute("type", XsiNs);
                if (t == "MyObjectBuilder_MyProgrammableBlock" || t.EndsWith(":MyObjectBuilder_MyProgrammableBlock"))
                    Pbs.Add(new PbBlock { El = blk.El, Grid = blk.Grid.Label, Projected = blk.Grid.Projected, Index = i++, Owner = this });
            }
        }

        public struct BlockAt { public XmlElement El; public GridCtx Grid; }

        /// <summary>
        /// Every block in document order, including blocks inside projector projections (recursively), so a PB in a
        /// printed missile is found as well as the live one. Same order as the streaming readers (BlueprintWalk).
        /// </summary>
        public IEnumerable<BlockAt> AllBlocksWithGrid()
        {
            var root = Doc.DocumentElement;
            if (root == null) yield break;
            foreach (XmlNode g in root.SelectNodes("//*[local-name()='CubeGrids']/*[local-name()='CubeGrid']"))
            {
                var grid = g as XmlElement;
                if (grid == null) continue;
                foreach (var b in BlocksOf(grid, new GridCtx { Name = GridName(grid) })) yield return b;
            }
        }

        static string GridName(XmlElement grid)
        {
            var dn = ChildEl(grid, "DisplayName");
            return dn == null || dn.InnerText.Length == 0 ? "(unnamed grid)" : dn.InnerText;
        }

        static IEnumerable<BlockAt> BlocksOf(XmlElement grid, GridCtx ctx)
        {
            var blocks = ChildEl(grid, "CubeBlocks");
            if (blocks == null) yield break;
            foreach (XmlNode n in blocks.ChildNodes)
            {
                var e = n as XmlElement;
                if (e == null) continue;
                yield return new BlockAt { El = e, Grid = ctx };
                if (!Location.IsProjectorType(e.GetAttribute("type", XsiNs))) continue;
                var cn = ChildEl(e, "CustomName");
                var st = ChildEl(e, "SubtypeName");
                var label = cn != null && cn.InnerText.Length > 0 ? cn.InnerText : st != null && st.InnerText.Length > 0 ? st.InnerText : "Projector";
                foreach (XmlNode c in e.ChildNodes)
                {
                    var ce = c as XmlElement;
                    if (ce == null) continue;
                    if (ce.LocalName == "ProjectedGrid")
                    {
                        foreach (var b in BlocksOf(ce, new GridCtx { Name = GridName(ce), Parent = ctx, Projector = label })) yield return b;
                    }
                    else if (ce.LocalName == "ProjectedGrids")
                    {
                        foreach (XmlNode pg in ce.ChildNodes)
                        {
                            var pge = pg as XmlElement;
                            if (pge == null) continue;
                            foreach (var b in BlocksOf(pge, new GridCtx { Name = GridName(pge), Parent = ctx, Projector = label })) yield return b;
                        }
                    }
                }
            }
        }

        public IEnumerable<XmlElement> AllBlocks() { return AllBlocksWithGrid().Select(k => k.El); }
        public int GridCount { get { return Doc.SelectNodes("//*[local-name()='CubeGrids']/*[local-name()='CubeGrid']").Count; } }

        public byte[] Serialize()
        {
            var ws = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                NewLineHandling = NewLineHandling.None, // line endings were kept as-is on load
                CheckCharacters = false,
                OmitXmlDeclaration = true, // written by hand below so it stays exactly as the game wrote it
                Indent = false,
                ConformanceLevel = ConformanceLevel.Document,
            };
            using (var ms = new MemoryStream())
            {
                if (_bom) ms.Write(new byte[] { 0xEF, 0xBB, 0xBF }, 0, 3);
                if (_decl != null) { var d = Encoding.UTF8.GetBytes(_decl); ms.Write(d, 0, d.Length); }
                using (var w = XmlWriter.Create(ms, ws))
                {
                    foreach (XmlNode n in Doc.ChildNodes)
                        if (!(n is XmlDeclaration)) n.WriteTo(w);
                }
                return ms.ToArray();
            }
        }

        /// <summary>Writes bp.sbc through a temp file.</summary>
        public void Save()
        {
            var bytes = Serialize();
            if (Gzip)
            {
                using (var ms = new MemoryStream())
                {
                    using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true)) gz.Write(bytes, 0, bytes.Length);
                    bytes = ms.ToArray();
                }
            }
            var tmp = SbcPath + ".setest-tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Copy(tmp, SbcPath, true);
            File.Delete(tmp);
        }

        // ---------- helpers ----------

        public static XmlElement ChildEl(XmlElement parent, string name)
        {
            foreach (XmlNode c in parent.ChildNodes)
            {
                var e = c as XmlElement;
                if (e != null && e.LocalName == name) return e;
            }
            return null;
        }

        /// <summary>Inserts newEl before anchor, copying anchor's indentation. Appends at the end if anchor is null.</summary>
        public static void InsertBefore(XmlElement parent, XmlElement newEl, XmlNode anchor)
        {
            var doc = parent.OwnerDocument;
            if (anchor == null)
            {
                // append before the trailing whitespace, reusing the indentation of the last element
                var last = parent.LastChild;
                XmlElement lastEl = null;
                for (var n = parent.LastChild; n != null; n = n.PreviousSibling) { lastEl = n as XmlElement; if (lastEl != null) break; }
                string indent = lastEl != null && lastEl.PreviousSibling is XmlWhitespace ? lastEl.PreviousSibling.Value : null;
                if (last is XmlWhitespace)
                {
                    if (indent != null) parent.InsertBefore(doc.CreateWhitespace(indent), last);
                    parent.InsertBefore(newEl, last);
                }
                else
                {
                    if (indent != null) parent.AppendChild(doc.CreateWhitespace(indent));
                    parent.AppendChild(newEl);
                }
                return;
            }
            var ws = anchor.PreviousSibling as XmlWhitespace;
            parent.InsertBefore(newEl, anchor);
            if (ws != null) parent.InsertBefore(doc.CreateWhitespace(ws.Value), anchor);
        }

        public static IEnumerable<XmlElement> CustomDataValues(XmlElement block)
        {
            // Current format: ComponentContainer/Components/ComponentData[TypeId=MyModStorageComponent]/Component/Storage/dictionary/item[Key=74de02b3...]/Value
            // Only under the block's own ComponentContainer: a projector also holds whole grids (ProjectedGrids) whose
            // blocks have their own Custom Data, and those must not be read or changed as the projector's.
            var cc = ChildEl(block, "ComponentContainer");
            var items = cc == null ? (IEnumerable)new XmlNode[0] : cc.SelectNodes(".//*[local-name()='item']");
            foreach (XmlNode n in items)
            {
                var item = n as XmlElement;
                var key = ChildEl(item, "Key");
                if (key == null || !string.Equals(key.InnerText.Trim(), CustomDataKey, StringComparison.OrdinalIgnoreCase)) continue;
                var v = ChildEl(item, "Value");
                if (v != null) yield return v;
            }
            // Old format: <CustomData> directly on the block
            var legacy = ChildEl(block, "CustomData");
            if (legacy != null) yield return legacy;
        }

        public static string GetCustomData(XmlElement block)
        {
            var sb = new StringBuilder();
            foreach (var v in CustomDataValues(block)) sb.Append(v.InnerText);
            return sb.ToString();
        }

        public static string BlockLabel(XmlElement block)
        {
            var cn = ChildEl(block, "CustomName");
            if (cn != null && cn.InnerText.Length > 0) return cn.InnerText;
            var st = ChildEl(block, "SubtypeName");
            return st != null ? st.InnerText : block.LocalName;
        }

        /// <summary>Replaces the text of one Custom Data entry (empty text leaves an empty element).</summary>
        public static void SetCustomDataText(XmlElement value, string text)
        {
            while (value.HasChildNodes) value.RemoveChild(value.FirstChild);
            if (text.Length == 0) value.IsEmpty = true; else value.InnerText = text;
        }

        /// <summary>
        /// Removes only the INI sections matching patterns from the block's Custom Data; everything else stays byte for byte.
        /// Returns the removed section names (empty if nothing matched).
        /// </summary>
        public static List<string> RemoveCustomDataSections(XmlElement block, IEnumerable<string> patterns)
        {
            var all = new List<string>();
            var pl = patterns.ToList();
            foreach (var v in CustomDataValues(block).ToList())
            {
                var text = v.InnerText;
                if (text.Length == 0) continue;
                var removed = new List<string>();
                var next = IniSections.Remove(text, pl, removed);
                if (removed.Count == 0) continue;
                SetCustomDataText(v, next);
                all.AddRange(removed);
            }
            return all;
        }

        /// <summary>Indentation (spaces after the last line break) of the whitespace just before an element, or null.</summary>
        static string IndentOf(XmlNode n)
        {
            var ws = n == null ? null : n.PreviousSibling as XmlCharacterData;
            if (ws == null || !(ws is XmlWhitespace || ws is XmlSignificantWhitespace)) return null;
            var v = ws.Value; int i = v.LastIndexOf('\n');
            return i < 0 ? v : v.Substring(i + 1);
        }

        static string NewLineOf(XmlElement block)
        {
            foreach (XmlNode c in block.ChildNodes)
                if (c is XmlWhitespace || c is XmlSignificantWhitespace) return c.Value.Contains("\r\n") ? "\r\n" : "\n";
            return "\r\n";
        }

        static XmlElement Elem(XmlDocument d, string ns, string name, string text = null)
        {
            var e = d.CreateElement(name, ns);
            if (text != null) { if (text.Length == 0) e.IsEmpty = true; else e.InnerText = text; }
            return e;
        }

        /// <summary>Adds child as the last element of parent, indented like the game writes it (parent at parentIndent, one level = unit).</summary>
        static void AppendIndented(XmlElement parent, XmlNode child, string parentIndent, string unit, string nl)
        {
            var d = parent.OwnerDocument;
            XmlNode lastEl = null;
            for (var n = parent.LastChild; n != null; n = n.PreviousSibling) if (n is XmlElement) { lastEl = n; break; }
            if (lastEl == null)
            {
                while (parent.HasChildNodes) parent.RemoveChild(parent.FirstChild);
                parent.IsEmpty = false;
                parent.AppendChild(d.CreateWhitespace(nl + parentIndent + unit));
                parent.AppendChild(child);
                parent.AppendChild(d.CreateWhitespace(nl + parentIndent));
                return;
            }
            var after = lastEl.NextSibling;
            parent.InsertAfter(child, lastEl);
            parent.InsertAfter(d.CreateWhitespace(nl + parentIndent + unit), lastEl);
        }

        /// <summary>Puts whitespace inside a freshly built element tree so it reads like the game's own XML.</summary>
        static void Pretty(XmlElement e, string indent, string unit, string nl)
        {
            var kids = e.ChildNodes.OfType<XmlElement>().ToList();
            if (kids.Count == 0) return;
            var d = e.OwnerDocument;
            foreach (var k in kids)
            {
                e.InsertBefore(d.CreateWhitespace(nl + indent + unit), k);
                Pretty(k, indent + unit, unit, nl);
            }
            e.AppendChild(d.CreateWhitespace(nl + indent));
        }

        /// <summary>
        /// Sets a block's Custom Data. If the block has none yet, the game's storage entry is created
        /// (ComponentContainer / Components / ComponentData MyModStorageComponent / Storage / dictionary / item[Key=74de02b3...] / Value),
        /// indented like the rest of the file.
        /// </summary>
        public static void SetCustomData(XmlElement block, string text)
        {
            text = text ?? "";
            var vals = CustomDataValues(block).ToList();
            if (vals.Count > 0)
            {
                SetCustomDataText(vals[0], text);
                for (int i = 1; i < vals.Count; i++) SetCustomDataText(vals[i], "");
                return;
            }
            if (text.Length == 0) return;
            var d = block.OwnerDocument; var ns = block.NamespaceURI;
            var nl = NewLineOf(block);
            var blockIndent = IndentOf(block) ?? "";
            var firstChild = block.ChildNodes.OfType<XmlElement>().FirstOrDefault();
            var childIndent = IndentOf(firstChild) ?? (blockIndent + "  ");
            var unit = childIndent.Length > blockIndent.Length && childIndent.StartsWith(blockIndent) ? childIndent.Substring(blockIndent.Length) : "  ";

            var cc = ChildEl(block, "ComponentContainer");
            if (cc == null)
            {
                cc = Elem(d, ns, "ComponentContainer");
                cc.AppendChild(Elem(d, ns, "Components"));
                Pretty(cc, childIndent, unit, nl);
                var anchor = ChildEl(block, "CustomName") ?? ChildEl(block, "ShowOnHUD") ?? ChildEl(block, "ShowInTerminal") ?? ChildEl(block, "ShowInToolbarConfig")
                             ?? ChildEl(block, "ShowInInventory") ?? ChildEl(block, "NumberInGrid") ?? ChildEl(block, "Enabled") ?? ChildEl(block, "Program");
                InsertBefore(block, cc, anchor);
            }
            var comps = ChildEl(cc, "Components");
            var ccIndent = IndentOf(cc) ?? childIndent;
            if (comps == null)
            {
                comps = Elem(d, ns, "Components");
                AppendIndented(cc, comps, ccIndent, unit, nl);
            }
            var compsIndent = IndentOf(comps) ?? (ccIndent + unit);

            var data = Elem(d, ns, "ComponentData");
            data.AppendChild(Elem(d, ns, "TypeId", "MyModStorageComponent"));
            var comp = Elem(d, ns, "Component");
            var at = d.CreateAttribute("xsi", "type", XsiNs); at.Value = "MyObjectBuilder_ModStorageComponent";
            comp.Attributes.Append(at);
            var storage = Elem(d, ns, "Storage");
            var dict = Elem(d, ns, "dictionary");
            var item = Elem(d, ns, "item");
            item.AppendChild(Elem(d, ns, "Key", CustomDataKey));
            item.AppendChild(Elem(d, ns, "Value", text));
            dict.AppendChild(item); storage.AppendChild(dict); comp.AppendChild(storage); data.AppendChild(comp);
            Pretty(data, compsIndent + unit, unit, nl);
            AppendIndented(comps, data, compsIndent, unit, nl);
        }

        /// <summary>Empties the block's Custom Data. Returns true if there was something to clear.</summary>
        public static bool ClearCustomData(XmlElement block)
        {
            bool any = false;
            foreach (var v in CustomDataValues(block).ToList())
            {
                if (v.InnerText.Length == 0) continue;
                while (v.HasChildNodes) v.RemoveChild(v.FirstChild);
                v.IsEmpty = true;
                any = true;
            }
            return any;
        }
    }
}
