using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Per-grid differences between two blueprints. Blocks are matched by their position (Min) inside the grid.</summary>
    public class GridDiff
    {
        public string Key, NameA, NameB;
        public bool Projected;
        public int BlocksA, BlocksB, Same, Added, Removed, Replaced, Reoriented, Repainted;
        public bool OnlyInA { get { return NameB == null; } }
        public bool OnlyInB { get { return NameA == null; } }
        public bool Identical { get { return NameA != null && NameB != null && Added == 0 && Removed == 0 && Replaced == 0 && Reoriented == 0 && Repainted == 0; } }
        public string Label { get { return NameA == null ? NameB : NameB == null || NameA == NameB ? NameA : NameA + " / " + NameB; } }
    }

    public class CountDelta
    {
        public string Subtype;
        public int A, B;
        public int Delta { get { return B - A; } }
    }

    public class PbDiff
    {
        public string Grid, NameA, NameB, StampA, StampB;
        public string Change
        {
            get
            {
                if (NameA == null) return "added";
                if (NameB == null) return "removed";
                var c = new List<string>();
                if (NameA != NameB) c.Add("renamed");
                if (StampA != StampB) c.Add("script " + (StampA ?? "none") + " -> " + (StampB ?? "none"));
                return string.Join(", ", c);
            }
        }
    }

    public class CompareResult
    {
        public string PathA, PathB, LabelA, LabelB, HashA, HashB, ErrorA, ErrorB;
        public int GridsA, GridsB, BlocksA, BlocksB, ProjectedBlocksA, ProjectedBlocksB;
        public long BytesA, BytesB;
        public List<GridDiff> Grids = new List<GridDiff>();
        public List<CountDelta> Subtypes = new List<CountDelta>();
        public List<PbDiff> Pbs = new List<PbDiff>();
        public bool SameHash { get { return HashA != null && HashA == HashB; } }
        public int Added { get { return Grids.Sum(g => g.Added); } }
        public int Removed { get { return Grids.Sum(g => g.Removed); } }
        public int Replaced { get { return Grids.Sum(g => g.Replaced); } }
        public int Reoriented { get { return Grids.Sum(g => g.Reoriented); } }
        public int Repainted { get { return Grids.Sum(g => g.Repainted); } }

        public string Summary
        {
            get
            {
                if (ErrorA != null || ErrorB != null) return "could not read " + (ErrorA != null ? LabelA + ": " + ErrorA : LabelB + ": " + ErrorB);
                if (SameHash) return "same build (structure + paint hash equal); only names, ownership, ids or position can differ";
                var parts = new List<string>();
                if (Added > 0) parts.Add(Added.ToString("N0") + " added");
                if (Removed > 0) parts.Add(Removed.ToString("N0") + " removed");
                if (Replaced > 0) parts.Add(Replaced.ToString("N0") + " replaced");
                if (Reoriented > 0) parts.Add(Reoriented.ToString("N0") + " turned");
                if (Repainted > 0) parts.Add(Repainted.ToString("N0") + " repainted");
                int onlyA = Grids.Count(g => g.OnlyInA), onlyB = Grids.Count(g => g.OnlyInB);
                if (onlyA > 0) parts.Add(Plural.N(onlyA, "grid") + " only in A");
                if (onlyB > 0) parts.Add(Plural.N(onlyB, "grid") + " only in B");
                if (parts.Count == 0) parts.Add("blocks match, grid sizes or projection layout differ");
                return "different: " + string.Join(", ", parts);
            }
        }

        public List<string> Lines(int topSubtypes = 15)
        {
            var l = new List<string>
            {
                "A: " + LabelA + "   (" + Plural.N(GridsA, "grid") + ", " + BlocksA.ToString("N0") + " blocks" + (ProjectedBlocksA > 0 ? " + " + ProjectedBlocksA.ToString("N0") + " projected" : "") + ", " + BlueprintIndex.FormatBytes(BytesA) + ")",
                "B: " + LabelB + "   (" + Plural.N(GridsB, "grid") + ", " + BlocksB.ToString("N0") + " blocks" + (ProjectedBlocksB > 0 ? " + " + ProjectedBlocksB.ToString("N0") + " projected" : "") + ", " + BlueprintIndex.FormatBytes(BytesB) + ")",
                "Hash: " + (HashA ?? "-") + (SameHash ? " = " : " vs ") + (HashB ?? "-"),
                Summary,
                "",
                "Grids:",
            };
            foreach (var g in Grids)
            {
                if (g.OnlyInA) { l.Add("  - " + g.Label + ": only in A (" + g.BlocksA + " blocks)"); continue; }
                if (g.OnlyInB) { l.Add("  + " + g.Label + ": only in B (" + g.BlocksB + " blocks)"); continue; }
                l.Add("  " + (g.Identical ? "= " : "~ ") + g.Label + (g.Projected ? " [projection]" : "") + ": " + g.BlocksA + " -> " + g.BlocksB + " blocks"
                      + (g.Identical ? ", same" : ", +" + g.Added + " -" + g.Removed + " replaced " + g.Replaced + " turned " + g.Reoriented + " repainted " + g.Repainted));
            }
            var subs = Subtypes.Where(s => s.Delta != 0).ToList();
            if (subs.Count > 0)
            {
                l.Add("");
                l.Add("Block count changes (real grids):");
                foreach (var s in subs.Take(topSubtypes)) l.Add("  " + (s.Delta > 0 ? "+" : "") + s.Delta + "  " + s.Subtype + "  (" + s.A + " -> " + s.B + ")");
                if (subs.Count > topSubtypes) l.Add("  ... " + (subs.Count - topSubtypes) + " more");
            }
            var pbs = Pbs.Where(p => p.Change.Length > 0).ToList();
            if (pbs.Count > 0)
            {
                l.Add("");
                l.Add("Programmable blocks:");
                foreach (var p in pbs) l.Add("  " + (p.NameB ?? p.NameA) + " (" + p.Grid + "): " + p.Change);
            }
            return l;
        }
    }

    /// <summary>
    /// Compares two blueprints (or a blueprint and one of its snapshots) block by block. Uses the same block signature as the
    /// duplicate hash (type, subtype, position, orientation, colour, skin) so "same hash" and "no differences" agree.
    /// Top-level grids are matched by name when the name is unique on both sides, then by order; projected grids by their label.
    /// </summary>
    public static class BlueprintCompare
    {
        class Sig { public string Type, Subtype, Orientation, Color, Skin; }
        class Side
        {
            public string Error, Hash;
            public int Grids, Blocks, ProjectedBlocks;
            public long Bytes;
            public List<GridData> GridList = new List<GridData>();
            public Dictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal);
        }
        class GridData
        {
            public string Name, Label, Size = "", Key;
            public GridCtx Ctx;
            public bool Projected;
            public int Index;
            public Dictionary<string, Sig> Blocks = new Dictionary<string, Sig>(StringComparer.Ordinal);
            public Dictionary<string, BpPb> Pbs = new Dictionary<string, BpPb>(StringComparer.Ordinal);
            public List<string> Sigs = new List<string>();
        }

        class Visitor : BlueprintVisitor
        {
            public Side S;
            readonly Stack<GridData> _open = new Stack<GridData>();
            public readonly List<string> Hashes = new List<string>();
            int _top;
            public override void GridStart(GridCtx g)
            {
                var d = new GridData { Ctx = g, Projected = g.Projected, Index = g.Projected ? -1 : _top++ };
                if (!g.Projected) S.Grids++;
                _open.Push(d);
                S.GridList.Add(d);
            }
            public override void GridEnd(GridCtx g)
            {
                if (_open.Count == 0) return;
                var d = _open.Pop();
                Hashes.Add(GridHash.OfGrid(d.Size, d.Projected, d.Sigs));
            }
            public override bool GridField(GridCtx g, XmlReader r)
            {
                if (r.LocalName == "GridSizeEnum") { var v = r.ReadElementContentAsString(); if (_open.Count > 0) _open.Peek().Size = v; return true; }
                return false;
            }
            void Add(GridCtx g, string type, string subtype, string min, string orient, string color, string skin, BpPb pb)
            {
                if (_open.Count == 0) return;
                var d = _open.Peek();
                d.Sigs.Add(GridHash.Signature(type, subtype, min, orient, color, skin));
                var key = min ?? "";
                for (int i = 2; d.Blocks.ContainsKey(key); i++) key = (min ?? "") + "#" + i;
                d.Blocks[key] = new Sig { Type = type, Subtype = subtype, Orientation = orient, Color = color, Skin = skin };
                if (pb != null) d.Pbs[key] = pb;
                if (g.Projected) S.ProjectedBlocks++;
                else
                {
                    S.Blocks++;
                    var k = ShortType(type) + "/" + (subtype ?? "");
                    int n; S.Counts.TryGetValue(k, out n); S.Counts[k] = n + 1;
                }
            }
            public override void ProjectorBlock(GridCtx g, string t, string st, string n, int x, int y, int z)
            {
                Add(g, t, st, x + "," + y + "," + z, null, null, null, null);
            }
            public override void Block(GridCtx g, XmlReader r, string type)
            {
                bool isPb = type == "MyObjectBuilder_MyProgrammableBlock" || type.EndsWith(":MyObjectBuilder_MyProgrammableBlock");
                BlueprintIndex.BlockFields f;
                if (r.IsEmptyElement) { f = new BlueprintIndex.BlockFields(); r.Read(); }
                else f = BlueprintIndex.ReadBlock(r, isPb);
                Add(g, type, f.Subtype, f.Min, f.Orientation, f.Color, f.Skin, isPb ? BlueprintIndex.MakePb(f) : null);
            }
        }

        static string ShortType(string t)
        {
            t = t ?? "";
            var i = t.IndexOf("MyObjectBuilder_", StringComparison.Ordinal);
            return i >= 0 ? t.Substring(i + "MyObjectBuilder_".Length) : t;
        }

        static Side Read(string dir)
        {
            var s = new Side();
            try
            {
                var sbc = Path.Combine(dir, "bp.sbc");
                s.Bytes = new FileInfo(sbc).Length;
                using (var fs = new FileStream(sbc, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                    Stream src = fs;
                    if (b0 == 0x1F && b1 == 0x8B) src = new GZipStream(fs, CompressionMode.Decompress);
                    var rs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true, IgnoreComments = true };
                    using (var r = XmlReader.Create(src, rs))
                    {
                        var v = new Visitor { S = s };
                        BlueprintWalk.Walk(r, v);
                        s.Hash = GridHash.Combine(v.Hashes);
                    }
                    // grid names are read at the end of each grid, so labels are taken once the walk is done
                    foreach (var g in s.GridList) { g.Name = g.Ctx.Name; g.Label = g.Ctx.Label; g.Ctx = null; }
                }
                // keys: projected grids by label (dups numbered); top-level grids are matched later
                var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var g in s.GridList.Where(g => g.Projected))
                {
                    int n; seen.TryGetValue(g.Label, out n); seen[g.Label] = n + 1;
                    g.Key = n == 0 ? g.Label : g.Label + " (" + (n + 1) + ")";
                }
            }
            catch (Exception ex) { s.Error = ex.Message; }
            return s;
        }

        public static CompareResult Compare(string dirA, string dirB, string labelA = null, string labelB = null)
        {
            var a = Read(dirA); var b = Read(dirB);
            try { return Build(a, b, dirA, dirB, labelA ?? Path.GetFileName(dirA.TrimEnd('\\', '/')), labelB ?? Path.GetFileName(dirB.TrimEnd('\\', '/'))); }
            finally { Mem.Release(); }
        }

        /// <summary>Compares a snapshot (A, older) with a blueprint folder (B, usually the current one).</summary>
        public static CompareResult CompareWithSnapshot(HistoryStore h, SnapshotInfo s, string dir)
        {
            var tmp = h.Extract(s);
            try { return Compare(tmp, dir, "snapshot " + s.Id + " (" + s.CreatedLocal.ToString("yyyy-MM-dd HH:mm") + ")", Path.GetFileName(dir.TrimEnd('\\', '/'))); }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        static CompareResult Build(Side a, Side b, string pa, string pb, string la, string lb)
        {
            var r = new CompareResult
            {
                PathA = pa, PathB = pb, LabelA = la, LabelB = lb, HashA = a.Hash, HashB = b.Hash, ErrorA = a.Error, ErrorB = b.Error,
                GridsA = a.Grids, GridsB = b.Grids, BlocksA = a.Blocks, BlocksB = b.Blocks, ProjectedBlocksA = a.ProjectedBlocks, ProjectedBlocksB = b.ProjectedBlocks, BytesA = a.Bytes, BytesB = b.Bytes,
            };
            if (a.Error != null || b.Error != null) return r;

            // ---- pair grids
            var pairs = new List<KeyValuePair<GridData, GridData>>();
            var topA = a.GridList.Where(g => !g.Projected).ToList();
            var topB = b.GridList.Where(g => !g.Projected).ToList();
            var usedB = new HashSet<GridData>();
            var restA = new List<GridData>();
            foreach (var g in topA)
            {
                var sameA = topA.Count(x => x.Name == g.Name);
                var hits = topB.Where(x => x.Name == g.Name).ToList();
                if (sameA == 1 && hits.Count == 1) { pairs.Add(new KeyValuePair<GridData, GridData>(g, hits[0])); usedB.Add(hits[0]); }
                else restA.Add(g);
            }
            var restB = topB.Where(x => !usedB.Contains(x)).ToList();
            for (int i = 0; i < Math.Max(restA.Count, restB.Count); i++)
                pairs.Add(new KeyValuePair<GridData, GridData>(i < restA.Count ? restA[i] : null, i < restB.Count ? restB[i] : null));
            var projB = b.GridList.Where(g => g.Projected).ToDictionary(g => g.Key, StringComparer.Ordinal);
            foreach (var g in a.GridList.Where(g => g.Projected))
            {
                GridData o; projB.TryGetValue(g.Key, out o);
                pairs.Add(new KeyValuePair<GridData, GridData>(g, o));
                if (o != null) projB.Remove(g.Key);
            }
            foreach (var g in b.GridList.Where(g => g.Projected && projB.ContainsKey(g.Key))) pairs.Add(new KeyValuePair<GridData, GridData>(null, g));

            foreach (var p in pairs)
            {
                var ga = p.Key; var gb = p.Value;
                var d = new GridDiff
                {
                    NameA = ga == null ? null : ga.Projected ? ga.Label : ga.Name, NameB = gb == null ? null : gb.Projected ? gb.Label : gb.Name,
                    Projected = (ga ?? gb).Projected, BlocksA = ga == null ? 0 : ga.Blocks.Count, BlocksB = gb == null ? 0 : gb.Blocks.Count,
                };
                d.Key = d.Label;
                var empty = new Dictionary<string, Sig>();
                var ba = ga == null ? empty : ga.Blocks; var bb = gb == null ? empty : gb.Blocks;
                foreach (var kv in ba)
                {
                    Sig o;
                    if (!bb.TryGetValue(kv.Key, out o)) { d.Removed++; continue; }
                    var s = kv.Value;
                    if (s.Type != o.Type || s.Subtype != o.Subtype) d.Replaced++;
                    else if (s.Orientation != o.Orientation) d.Reoriented++;
                    else if (s.Color != o.Color || s.Skin != o.Skin) d.Repainted++;
                    else d.Same++;
                }
                d.Added = bb.Keys.Count(k => !ba.ContainsKey(k));
                r.Grids.Add(d);

                // PBs at the same position
                var pbA = ga == null ? new Dictionary<string, BpPb>() : ga.Pbs; var pbB = gb == null ? new Dictionary<string, BpPb>() : gb.Pbs;
                foreach (var k in pbA.Keys.Union(pbB.Keys))
                {
                    BpPb x, y; pbA.TryGetValue(k, out x); pbB.TryGetValue(k, out y);
                    r.Pbs.Add(new PbDiff { Grid = d.Label, NameA = x == null ? null : x.Name, NameB = y == null ? null : y.Name, StampA = x == null ? null : x.Stamp, StampB = y == null ? null : y.Stamp });
                }
            }

            foreach (var k in a.Counts.Keys.Union(b.Counts.Keys))
            {
                int x, y; a.Counts.TryGetValue(k, out x); b.Counts.TryGetValue(k, out y);
                r.Subtypes.Add(new CountDelta { Subtype = k, A = x, B = y });
            }
            r.Subtypes = r.Subtypes.OrderByDescending(s => Math.Abs(s.Delta)).ThenBy(s => s.Subtype, StringComparer.OrdinalIgnoreCase).ToList();
            return r;
        }
    }
}
