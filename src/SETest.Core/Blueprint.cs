using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace SETest.Core
{
    /// <summary>A programmable block (MyObjectBuilder_MyProgrammableBlock) inside a blueprint.</summary>
    public class PbBlock
    {
        public XmlElement El;
        public string Grid;
        /// <summary>Position among all programmable blocks in the file (stable across reloads).</summary>
        public int Index;
        public BlueprintFile Owner;

        public static readonly Regex StampRx = new Regex(@"^//\s*(?<code>[A-Za-z]{2,4})\s+(?<sha>[0-9a-f]{7,40}|nogit)\b(?<rest>.*)$");

        public XmlElement Child(string name) { return BlueprintFile.ChildEl(El, name); }

        public string CustomName { get { var c = Child("CustomName"); return c == null ? null : c.InnerText; } }
        public int NumberInGrid { get { int n; var c = Child("NumberInGrid"); return c != null && int.TryParse(c.InnerText, out n) ? n : 0; } }
        public string EntityId { get { var c = Child("EntityId"); return c == null ? "" : c.InnerText; } }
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
                var t = blk.Key.GetAttribute("type", XsiNs);
                if (t == "MyObjectBuilder_MyProgrammableBlock" || t.EndsWith(":MyObjectBuilder_MyProgrammableBlock"))
                    Pbs.Add(new PbBlock { El = blk.Key, Grid = blk.Value, Index = i++, Owner = this });
            }
        }

        IEnumerable<KeyValuePair<XmlElement, string>> AllBlocksWithGrid()
        {
            foreach (XmlNode g in Doc.SelectNodes("//*[local-name()='CubeGrid']"))
            {
                var grid = g as XmlElement;
                if (grid == null) continue;
                var dn = ChildEl(grid, "DisplayName");
                var gname = dn == null || dn.InnerText.Length == 0 ? "(unnamed grid)" : dn.InnerText;
                var blocks = ChildEl(grid, "CubeBlocks");
                if (blocks == null) continue;
                foreach (XmlNode n in blocks.ChildNodes)
                {
                    var e = n as XmlElement;
                    if (e != null) yield return new KeyValuePair<XmlElement, string>(e, gname);
                }
            }
        }

        public IEnumerable<XmlElement> AllBlocks() { return AllBlocksWithGrid().Select(k => k.Key); }
        public int GridCount { get { return Doc.SelectNodes("//*[local-name()='CubeGrid']").Count; } }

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
            foreach (XmlNode n in block.SelectNodes(".//*[local-name()='item']"))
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
