using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    public class CopyExistsException : Exception
    {
        public string DestDir;
        public CopyExistsException(string dest) : base("Already exists: " + Path.GetFileName(dest) + ". Re-run with --force to replace it (a backup is made first).") { DestDir = dest; }
    }

    public class CopyResult
    {
        public string SourceDir, DestDir, DestName, BackupDir;
        public bool Overwrote, Gzip;
        public string Subtype;
        public override string ToString()
        {
            return "copied " + Path.GetFileName(SourceDir) + " -> " + DestName
                + (Overwrote ? " (replaced, backup " + BackupDir + ")" : "")
                + (Gzip ? ", gzip bp.sbc" : "")
                + ", identity Subtype=\"" + Subtype + "\"";
        }
    }

    /// <summary>
    /// Copies a local blueprint folder to TEST-&lt;code&gt;-&lt;setup&gt;, then rewrites the ShipBlueprint Id
    /// Subtype so the game treats it as a new blueprint. The source folder is never written to.
    /// </summary>
    public static class BlueprintCopy
    {
        /// <summary>Letters, digits and dashes only; dashes separate parts (DockShip, Hangar-Bay-2).</summary>
        public static readonly Regex SetupNameRx = new Regex(@"^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$");

        public static bool ValidSetupName(string setup) { return !string.IsNullOrEmpty(setup) && SetupNameRx.IsMatch(setup); }

        public static string DestName(string prefix, string code, string setup)
        {
            return (prefix ?? "TEST-") + (code ?? "").Trim().ToUpperInvariant() + "-" + setup;
        }

        /// <summary>
        /// In every real local blueprint we opened (1,206 of them) the ShipBlueprint identity is
        /// <c>&lt;Id Type="MyObjectBuilder_ShipBlueprintDefinition" Subtype="..." /&gt;</c>.
        /// DisplayName is the author (often with a private-use prefix, e.g. "Lunatricky"), never the
        /// folder name (0 matches). This rewrites only the Id Subtype (or a SubtypeId child if one
        /// appears). DisplayName is left alone. Gzip sources stay gzip on save.
        /// </summary>
        public static void SetShipBlueprintSubtype(BlueprintFile bp, string subtype)
        {
            if (bp == null || string.IsNullOrEmpty(subtype)) throw new ArgumentException("subtype");
            var ship = bp.Doc.SelectSingleNode("//*[local-name()='ShipBlueprint']") as XmlElement;
            if (ship == null) throw new InvalidDataException("bp.sbc has no ShipBlueprint element");
            var id = BlueprintFile.ChildEl(ship, "Id");
            if (id == null) throw new InvalidDataException("ShipBlueprint has no Id");
            bool any = false;
            if (id.HasAttribute("Subtype")) { id.SetAttribute("Subtype", subtype); any = true; }
            var el = BlueprintFile.ChildEl(id, "SubtypeId");
            if (el != null) { el.InnerText = subtype; any = true; }
            if (!any) id.SetAttribute("Subtype", subtype);
        }

        public static string ReadShipBlueprintSubtype(BlueprintFile bp)
        {
            var id = bp.Doc.SelectSingleNode("//*[local-name()='ShipBlueprint']/*[local-name()='Id']") as XmlElement;
            if (id == null) return null;
            if (id.HasAttribute("Subtype")) return id.GetAttribute("Subtype");
            var el = BlueprintFile.ChildEl(id, "SubtypeId");
            return el == null ? null : el.InnerText;
        }

        public static string ReadShipBlueprintDisplayName(BlueprintFile bp)
        {
            var ship = bp.Doc.SelectSingleNode("//*[local-name()='ShipBlueprint']") as XmlElement;
            if (ship == null) return null;
            var dn = BlueprintFile.ChildEl(ship, "DisplayName");
            return dn == null ? null : dn.InnerText;
        }

        public static Dictionary<string, string> HashTree(string dir)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            dir = dir.TrimEnd('\\', '/');
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(dir.Length).TrimStart('\\', '/').Replace('/', '\\');
                d[rel] = HashFile(f);
            }
            return d;
        }

        public static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var h = sha.ComputeHash(fs);
                return BitConverter.ToString(h).Replace("-", "").ToLowerInvariant();
            }
        }

        public static bool SameHashes(Dictionary<string, string> a, Dictionary<string, string> b, out string diff)
        {
            foreach (var k in a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase))
            {
                string ha, hb;
                if (!a.TryGetValue(k, out ha)) { diff = "source lost " + k; return false; }
                if (!b.TryGetValue(k, out hb)) { diff = "source gained " + k; return false; }
                if (!string.Equals(ha, hb, StringComparison.OrdinalIgnoreCase)) { diff = k + " changed (" + ha + " -> " + hb + ")"; return false; }
            }
            diff = null; return true;
        }

        /// <summary>
        /// Rewrites the ShipBlueprint Id Subtype in bp.sbc without loading the file as an XmlDocument.
        /// The identity lives in the first few kilobytes, so a 127 MB ship is patched in the header
        /// and the rest of the file is copied as-is. Gzip files are decompressed, patched, and re-compressed.
        /// DisplayName is not touched (it is the author in local blueprints).
        /// </summary>
        public static void RewriteSubtype(string sbcPath, string subtype)
        {
            if (string.IsNullOrEmpty(subtype)) throw new ArgumentException("subtype");
            var bytes = File.ReadAllBytes(sbcPath);
            bool gzip = bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;
            byte[] xml = gzip ? Gunzip(bytes) : bytes;
            byte[] patched;
            if (!PatchIdSubtype(xml, subtype, out patched))
                throw new InvalidDataException("Could not find ShipBlueprint Id Subtype in " + sbcPath);
            var outBytes = gzip ? Gzip(patched) : patched;
            var tmp = sbcPath + ".setest-tmp";
            File.WriteAllBytes(tmp, outBytes);
            File.Copy(tmp, sbcPath, true);
            File.Delete(tmp);
        }

        public static string PeekSubtype(string sbcPath)
        {
            using (var fs = File.OpenRead(sbcPath))
            {
                var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                Stream src = fs;
                if (b0 == 0x1F && b1 == 0x8B) src = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress);
                var rs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true };
                using (var r = System.Xml.XmlReader.Create(src, rs))
                {
                    while (r.Read())
                    {
                        if (r.NodeType != System.Xml.XmlNodeType.Element) continue;
                        if (r.LocalName == "Id")
                        {
                            var type = r.GetAttribute("Type") ?? "";
                            var sub = r.GetAttribute("Subtype");
                            if (type.Contains("ShipBlueprint") && sub != null) return sub;
                            if (r.IsEmptyElement) continue;
                        }
                        if (r.LocalName == "CubeGrids") break;
                    }
                }
            }
            return null;
        }

        public static string PeekDisplayName(string sbcPath)
        {
            using (var fs = File.OpenRead(sbcPath))
            {
                var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                Stream src = fs;
                if (b0 == 0x1F && b1 == 0x8B) src = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress);
                var rs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true };
                using (var r = System.Xml.XmlReader.Create(src, rs))
                {
                    while (r.Read())
                    {
                        if (r.NodeType == System.Xml.XmlNodeType.Element && r.LocalName == "DisplayName")
                            return r.ReadElementContentAsString();
                        if (r.NodeType == System.Xml.XmlNodeType.Element && r.LocalName == "CubeGrids") break;
                    }
                }
            }
            return null;
        }

        static bool PatchIdSubtype(byte[] xml, string subtype, out byte[] patched)
        {
            patched = null;
            int n = Math.Min(xml.Length, 16384);
            var type = Encoding.UTF8.GetBytes("Type=\"MyObjectBuilder_ShipBlueprintDefinition\"");
            int t = IndexOf(xml, n, type, 0);
            if (t < 0) return false;
            int lt = t, gt = t;
            while (lt > 0 && xml[lt] != (byte)'<') lt--;
            while (gt < n && xml[gt] != (byte)'>') gt++;
            if (gt >= n) return false;
            var sub = Encoding.UTF8.GetBytes("Subtype=\"");
            int s = IndexOf(xml, gt + 1, sub, lt);
            if (s < 0 || s > gt) return false;
            int val = s + sub.Length, end = val;
            while (end < gt && xml[end] != (byte)'"') end++;
            if (end >= gt) return false;
            var neu = Encoding.UTF8.GetBytes(subtype);
            var next = new byte[xml.Length - (end - val) + neu.Length];
            Buffer.BlockCopy(xml, 0, next, 0, val);
            Buffer.BlockCopy(neu, 0, next, val, neu.Length);
            Buffer.BlockCopy(xml, end, next, val + neu.Length, xml.Length - end);
            patched = next;
            return true;
        }

        static int IndexOf(byte[] hay, int hayLen, byte[] needle, int from)
        {
            int last = hayLen - needle.Length;
            for (int i = from; i <= last; i++)
            {
                int k = 0;
                for (; k < needle.Length && hay[i + k] == needle[k]; k++) { }
                if (k == needle.Length) return i;
            }
            return -1;
        }

        static byte[] Gunzip(byte[] gz)
        {
            using (var ms = new MemoryStream(gz))
            using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var outMs = new MemoryStream()) { z.CopyTo(outMs); return outMs.ToArray(); }
        }

        static byte[] Gzip(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
                return ms.ToArray();
            }
        }

    
    }

    public partial class Pusher
    {
        /// <summary>Copies a blueprint folder to TEST-&lt;code&gt;-&lt;setup&gt;. Never writes to the source. bp.sbcB5 is not copied.</summary>
        public CopyResult CopyToTest(string sourceNameOrPath, string code, string setup, bool force)
        {
            var def = S.Find(code);
            var grp = def == null ? S.FindGroup(code) : null;
            if (def == null && grp == null) throw new ArgumentException("Unknown script or group code '" + code + "'. Open projects: " + (S.Projects.Count == 0 ? "(none)" : string.Join(", ", S.Projects.Select(x => x.Code))) + (S.Groups.Count > 0 ? "; groups: " + string.Join(", ", S.Groups.Select(g => g.CodeU)) : "") + ".");
            var targetCode = def != null ? def.Code : grp.CodeU;
            setup = (setup ?? "").Trim();
            if (!BlueprintCopy.ValidSetupName(setup)) throw new ArgumentException("Setup name must be letters, digits and dashes only (for example DockShip or Hangar-Bay-2).");
            var src = ResolveBlueprintDir(sourceNameOrPath);
            var destName = BlueprintCopy.DestName(S.TestPrefix, targetCode, setup);
            var dest = Path.Combine(BlueprintsDir, destName);
            if (string.Equals(src, dest, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Source and destination are the same folder (" + destName + ").");
            if (Directory.Exists(dest) && File.Exists(Path.Combine(dest, "bp.sbc")) && !force) throw new CopyExistsException(dest);

            var before = BlueprintCopy.HashTree(src);
            var tmp = dest + ".setest-tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            string backup = null;
            try
            {
                CopyFolder(src, tmp, skipB5: true);
                var tmpSbc = Path.Combine(tmp, "bp.sbc");
                if (!File.Exists(tmpSbc)) throw new IOException("Copy produced no bp.sbc");
                BlueprintCopy.RewriteSubtype(tmpSbc, destName);
                var b5 = tmpSbc + "B5";
                if (File.Exists(b5)) File.Delete(b5);

                string hdiff;
                var mid = BlueprintCopy.HashTree(src);
                if (!BlueprintCopy.SameHashes(before, mid, out hdiff)) throw new IOException("Source blueprint changed while copying: " + hdiff);

                if (Directory.Exists(dest))
                {
                    backup = BackupFolder(dest);
                    Directory.Delete(dest, true);
                }
                Directory.Move(tmp, dest);

                var after = BlueprintCopy.HashTree(src);
                if (!BlueprintCopy.SameHashes(before, after, out hdiff)) throw new IOException("Source blueprint was modified: " + hdiff);

                var destSbc = Path.Combine(dest, "bp.sbc");
                var got = BlueprintCopy.PeekSubtype(destSbc);
                if (got != destName) throw new InvalidDataException("verify failed: ShipBlueprint Subtype is '" + got + "', expected '" + destName + "'");
                if (File.Exists(Path.Combine(dest, "bp.sbcB5"))) throw new IOException("verify failed: bp.sbcB5 was copied");
                var raw = File.ReadAllBytes(destSbc);
                bool gzip = raw.Length > 2 && raw[0] == 0x1F && raw[1] == 0x8B;

                // sidecar for the copy: same family as the source, scripts = the project (or the group's members), source = where it came from
                string scErr;
                var srcSc = Sidecar.TryLoad(src, out scErr);
                var srcName = Path.GetFileName(src.TrimEnd('\\', '/'));
                var scripts = def != null ? new List<string> { def.Code } : grp.Members.Select(m => m.Trim().ToUpperInvariant()).ToList();
                var family = srcSc != null && !string.IsNullOrWhiteSpace(srcSc.Family) ? srcSc.Family : FamilyName.Guess(srcName);
                var sc = Sidecar.New(destName, family, scripts, srcName);
                if (srcSc != null) foreach (var t in srcSc.Tags) sc.AddTag(t);
                // v7: workshop links follow the copy (same PBs, same EntityIds)
                if (srcSc != null && srcSc.WorkshopLinks != null && srcSc.WorkshopLinks.Count > 0) sc.WorkshopLinks = Sidecar.Parse(srcSc.ToJson()).WorkshopLinks;
                var scPath = Sidecar.PathIn(dest);
                if (File.Exists(scPath)) File.Delete(scPath); // the source's sidecar came along with the folder copy
                sc.Save(dest, null);

                var r = new CopyResult { SourceDir = src, DestDir = dest, DestName = destName, BackupDir = backup, Overwrote = backup != null, Gzip = gzip, Subtype = got };
                Log.Info(r.ToString() + "  source hash ok (" + before.Count + " files unchanged)");
                Mem.Release();
                return r;
            }
            catch
            {
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                throw;
            }
        }

        /// <summary>Snapshots a blueprint folder into Blueprints\.history before it is replaced (a TEST- copy). Returns the snapshot archive.</summary>
        public string BackupFolder(string dir)
        {
            dir = dir.TrimEnd('\\', '/');
            // own family (the copy's folder name), so replacing a test copy never uses up the source family's snapshots
            var s = History.Snapshot(dir, "Before replace by Copy to test", Path.GetFileName(dir));
            return s.ArchivePath;
        }

        static void CopyFolder(string src, string dest, bool skipB5)
        {
            src = src.TrimEnd('\\', '/');
            dest = dest.TrimEnd('\\', '/');
            Directory.CreateDirectory(dest);
            foreach (var d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            {
                var rel = d.Substring(src.Length).TrimStart('\\', '/');
                Directory.CreateDirectory(Path.Combine(dest, rel));
            }
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(src.Length).TrimStart('\\', '/');
                if (skipB5 && string.Equals(Path.GetFileName(f), "bp.sbcB5", StringComparison.OrdinalIgnoreCase)) continue;
                var to = Path.Combine(dest, rel);
                var parent = Path.GetDirectoryName(to);
                if (!Directory.Exists(parent)) Directory.CreateDirectory(parent);
                File.Copy(f, to, true);
            }
        }
    }
}
