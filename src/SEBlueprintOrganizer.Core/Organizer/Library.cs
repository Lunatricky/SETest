using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Finding blueprint folders under local (any depth) and the paths the organizer stores.</summary>
    public static class LibraryScan
    {
        /// <summary>Folder names the indexer never enters: the snapshot store.</summary>
        public static readonly string[] SkippedFolders = { ".history" };

        public static bool IsSkipped(string folderName)
        {
            if (string.IsNullOrEmpty(folderName)) return false;
            return SkippedFolders.Any(x => string.Equals(x, folderName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Every folder under root (any depth) that holds a bp.sbc. A blueprint folder is not searched further; organisational
        /// folders are. .history folders are skipped.
        /// </summary>
        public static List<string> BlueprintDirs(string root)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return res;
            var stack = new Stack<string>();
            stack.Push(root.TrimEnd('\\', '/'));
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                IEnumerable<string> subs;
                try { subs = Directory.EnumerateDirectories(dir).ToList(); }
                catch (Exception ex) { Log.Warn("Cannot list " + dir + ": " + ex.Message); continue; }
                foreach (var d in subs)
                {
                    var name = Path.GetFileName(d);
                    if (IsSkipped(name)) continue;
                    if (File.Exists(Path.Combine(d, "bp.sbc"))) res.Add(d);
                    else stack.Push(d);
                }
            }
            res.Sort(StringComparer.OrdinalIgnoreCase);
            return res;
        }

        /// <summary>Organisational folders (no bp.sbc) under root, relative with '/', sorted. Root itself is "".</summary>
        public static List<string> Folders(string root)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return res;
            var stack = new Stack<string>();
            stack.Push(root.TrimEnd('\\', '/'));
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                IEnumerable<string> subs;
                try { subs = Directory.EnumerateDirectories(dir).ToList(); } catch { continue; }
                foreach (var d in subs)
                {
                    if (IsSkipped(Path.GetFileName(d)) || File.Exists(Path.Combine(d, "bp.sbc"))) continue;
                    res.Add(RelPath(root, d));
                    stack.Push(d);
                }
            }
            res.Sort(StringComparer.OrdinalIgnoreCase);
            return res;
        }

        /// <summary>"Ships/Nau" for root\Ships\Nau. A path outside root is returned as given.</summary>
        public static string RelPath(string root, string path)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path)) return path;
            var r = Path.GetFullPath(root).TrimEnd('\\', '/') + "\\";
            var p = Path.GetFullPath(path).TrimEnd('\\', '/');
            if (!p.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return path;
            return p.Substring(r.Length).Replace('\\', '/');
        }

        public static string FullPath(string root, string rel)
        {
            return Path.GetFullPath(Path.Combine(root, (rel ?? "").Replace('/', '\\')));
        }

        /// <summary>Folder part of a relative path ("Ships" for "Ships/Nau", "" for "Nau").</summary>
        public static string FolderOf(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return "";
            int i = rel.LastIndexOf('/');
            return i < 0 ? "" : rel.Substring(0, i);
        }

        public static bool SameRel(string a, string b)
        {
            return string.Equals((a ?? "").Replace('\\', '/').Trim('/'), (b ?? "").Replace('\\', '/').Trim('/'), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Library-level views on the index: exact project codes per blueprint and families.</summary>
    public static class Library
    {
        /// <summary>
        /// Exact project codes each blueprint carries: sidecar "scripts", the code in a PB's script stamp, and every open project
        /// whose pbTag (e.g. "[FS]") is in a PB name. Free-form sidecar tags are never used for matching.
        /// </summary>
        public static void AssignCodes(IEnumerable<BpEntry> entries, IList<Project> projects)
        {
            foreach (var e in entries) e.Codes = CodesOf(e, projects);
        }

        public static List<string> CodesOf(BpEntry e, IList<Project> projects)
        {
            var set = new List<string>();
            Action<string> add = c => { c = (c ?? "").Trim().ToUpperInvariant(); if (c.Length > 0 && !set.Contains(c)) set.Add(c); };
            foreach (var c in e.SidecarScripts ?? new List<string>()) add(c);
            foreach (var pb in e.Pbs ?? new List<BpPb>())
            {
                if (pb.Code != null) add(pb.Code);
                if (projects != null)
                    foreach (var p in projects)
                        if ((pb.Name ?? "").IndexOf(p.PbTag, StringComparison.OrdinalIgnoreCase) >= 0) add(p.Code);
            }
            return set;
        }

        /// <summary>Blueprints that carry all (matchAll) or any of these codes.</summary>
        public static List<BpEntry> WithCodes(IEnumerable<BpEntry> entries, IEnumerable<string> codes, bool matchAll)
        {
            var list = (codes ?? new string[0]).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
            var per = list.Select(c => new HashSet<string>(WithCode(entries, c).Select(e => e.Path), StringComparer.OrdinalIgnoreCase)).ToList();
            if (per.Count == 0) return new List<BpEntry>();
            return entries.Where(e => matchAll ? per.All(h => h.Contains(e.Path)) : per.Any(h => h.Contains(e.Path))).ToList();
        }

        /// <summary>Blueprints that carry this exact code.</summary>
        public static List<BpEntry> WithCode(IEnumerable<BpEntry> entries, string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            return entries.Where(e => e.Codes != null && e.Codes.Contains(code)).ToList();
        }
    }

    /// <summary>
    /// Exact-duplicate grid hash. Per grid: block type, subtype, position inside the grid, orientation, colour and skin, sorted, plus grid size.
    /// Grids (projections included) are sorted too. Block and grid names, owner/builder, entity ids and the grid's world position are not used,
    /// so copies that differ only in those hash the same.
    /// </summary>
    public static class GridHash
    {
        public static string Signature(string type, string subtype, string min, string orientation, string color, string skin)
        {
            return (type ?? "") + "|" + (subtype ?? "") + "|" + (min ?? "") + "|" + (orientation ?? "") + "|" + (color ?? "") + "|" + (skin ?? "");
        }

        public static string OfGrid(string size, bool projected, List<string> blockSignatures)
        {
            var list = new List<string>(blockSignatures);
            list.Sort(StringComparer.Ordinal);
            return Sha((projected ? "P:" : "G:") + (size ?? "") + "\n" + string.Join("\n", list));
        }

        public static string Combine(List<string> gridHashes)
        {
            if (gridHashes == null || gridHashes.Count == 0) return null;
            var list = new List<string>(gridHashes);
            list.Sort(StringComparer.Ordinal);
            return Sha(string.Join("\n", list)).Substring(0, 32);
        }

        public static string Sha(string s)
        {
            using (var h = SHA256.Create())
            {
                var b = h.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(b.Length * 2);
                foreach (var x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// "Similar names": strip V2-style versions, dates, "copy", "(2)" and the game's _1 / _2 / _1_1 suffixes, then compare what is left
    /// (case-insensitive, runs of spaces, dashes and underscores count as one space).
    /// </summary>
    public static class NameKey
    {
        static readonly Regex[] Suffixes =
        {
            new Regex(@"[\s_\-.]*\(\d+\)$"),                                                  // " (2)"
            new Regex(@"[\s_\-.]+copy(\s*\(?\d+\)?)?$", RegexOptions.IgnoreCase),              // " - Copy", "-copy", " copy 2"
            new Regex(@"(_\d+)+$"),                                                          // _1, _2, _1_1
            new Regex(@"(^|[\s_\-.]+)v\d+([._]\d+)*[a-z]?$", RegexOptions.IgnoreCase),          // " V2", "-v1.2"
            new Regex(@"[\s_\-.]*(\d{4}[-_.]\d{1,2}([-_.]\d{1,2})?|\d{8}|\d{1,2}[-_.]\d{1,2}[-_.]\d{4})$"), // 2026-11-07, 2026-11, 20261107, 07.11.2026
        };

        public static string Normalize(string name)
        {
            var s = (name ?? "").Trim();
            for (int guard = 0; guard < 16; guard++)
            {
                var before = s;
                foreach (var rx in Suffixes)
                {
                    var t = rx.Replace(s, "").TrimEnd(' ', '_', '-', '.');
                    if (t.Length > 0) s = t;
                }
                if (s == before) break;
            }
            s = Regex.Replace(s, @"[\s_\-]+", " ").Trim().ToLowerInvariant();
            return s;
        }

        public static bool Similar(string a, string b)
        {
            var x = Normalize(a);
            return x.Length > 0 && x == Normalize(b);
        }
    }

    public class DupMember
    {
        public BpEntry E;
        public bool Baseline;
        /// <summary>Block count difference to the baseline in percent (negative = fewer blocks).</summary>
        public double DeltaPct;
        public string Why;
    }

    public class DupGroup
    {
        public bool Exact;
        public string Title;
        public string Key;
        public List<DupMember> Members = new List<DupMember>();
        public DupMember Baseline { get { return Members.FirstOrDefault(m => m.Baseline); } }
    }

    /// <summary>Exact duplicates (same grid hash, any names) and near duplicates (similar names, then block counts within 10 %).</summary>
    public static class Duplicates
    {
        public const double NearFraction = 0.10;

        public static bool WithinTenPercent(int a, int b)
        {
            int max = Math.Max(a, b);
            if (max <= 0) return a == b;
            return Math.Abs(a - b) <= NearFraction * max + 1e-9;
        }

        static BpEntry PickBaseline(IEnumerable<BpEntry> list)
        {
            return list.OrderByDescending(e => e.Canonical).ThenByDescending(e => e.SbcTicks).First();
        }

        static double Delta(BpEntry baseline, BpEntry e)
        {
            return baseline.Blocks <= 0 ? 0 : (e.Blocks - baseline.Blocks) * 100.0 / baseline.Blocks;
        }

        public static List<DupGroup> Find(IEnumerable<BpEntry> entries)
        {
            var all = entries.Where(e => e.Error == null).ToList();
            var res = new List<DupGroup>();
            // exact
            foreach (var g in all.Where(e => !string.IsNullOrEmpty(e.GridHash)).GroupBy(e => e.GridHash).Where(g => g.Count() > 1))
            {
                var b = PickBaseline(g);
                var grp = new DupGroup { Exact = true, Key = g.Key, Title = b.Name };
                grp.Members.Add(new DupMember { E = b, Baseline = true, Why = b.Canonical ? "canonical" : "newest" });
                foreach (var e in g.Where(x => x != b).OrderByDescending(x => x.SbcTicks))
                    grp.Members.Add(new DupMember { E = e, Why = "same grid hash as " + b.Name });
                res.Add(grp);
            }
            // near: name gate first, then block count within 10 % of the baseline
            foreach (var g in all.GroupBy(e => NameKey.Normalize(e.Name)).Where(g => g.Key.Length > 0 && g.Count() > 1))
            {
                var b = PickBaseline(g);
                var grp = new DupGroup { Exact = false, Key = g.Key, Title = b.Name };
                grp.Members.Add(new DupMember { E = b, Baseline = true, Why = "baseline (" + (b.Canonical ? "canonical" : "newest") + ")" });
                foreach (var e in g.Where(x => x != b).OrderByDescending(x => x.SbcTicks))
                {
                    if (!string.IsNullOrEmpty(e.GridHash) && e.GridHash == b.GridHash) continue; // listed as exact
                    if (!WithinTenPercent(b.Blocks, e.Blocks)) continue;
                    grp.Members.Add(new DupMember { E = e, DeltaPct = Delta(b, e), Why = "name gate: \"" + e.Name + "\" ~ \"" + b.Name + "\"" });
                }
                if (grp.Members.Count > 1) res.Add(grp);
            }
            return res.OrderBy(x => x.Exact ? 0 : 1).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>Folder operations on blueprints: move (keeps sidecar source paths pointing at it) and delete (snapshot first).</summary>
    public static class LibraryOps
    {
        /// <summary>
        /// Moves a blueprint folder to another folder under root (destFolderRel "" = local itself) and rewrites every sidecar "source"
        /// that pointed at the old path (or, for older sidecars, at the old folder name). Returns the new folder.
        /// </summary>
        public static string Move(string root, string dir, string destFolderRel, out int sourcesUpdated, HistoryStore history = null)
        {
            sourcesUpdated = 0;
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var oldRel = LibraryScan.RelPath(root, dir);
            var destParent = LibraryScan.FullPath(root, destFolderRel ?? "");
            if (!destParent.StartsWith(Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("destination is outside " + root);
            var dest = Path.Combine(destParent, Path.GetFileName(dir));
            if (string.Equals(dest, dir, StringComparison.OrdinalIgnoreCase)) return dir;
            if (Directory.Exists(dest)) throw new IOException("there is already a folder " + LibraryScan.RelPath(root, dest));
            Directory.CreateDirectory(destParent);
            if (history != null) history.Snapshot(dir, "Before move to " + (string.IsNullOrEmpty(destFolderRel) ? "local" : destFolderRel));
            Directory.Move(dir, dest);
            var newRel = LibraryScan.RelPath(root, dest);
            sourcesUpdated = UpdateSources(root, oldRel, newRel, Path.GetFileName(dir), history, Path.GetFullPath(dest).TrimEnd('\\', '/'));
            Log.Info("Moved " + oldRel + " to " + newRel + (sourcesUpdated > 0 ? " (" + Plural.N(sourcesUpdated, "source path") + " updated)" : ""));
            return dest;
        }

        /// <summary>Rewrites sidecar "source" values equal to oldRel (or the bare old name in older sidecars) to newRel.</summary>
        public static int UpdateSources(string root, string oldRel, string newRel, string oldName, HistoryStore history = null, string movedTo = null)
        {
            int n = 0;
            foreach (var d in LibraryScan.BlueprintDirs(root))
            {
                string err;
                var sc = Sidecar.TryLoad(d, out err);
                if (sc == null || string.IsNullOrWhiteSpace(sc.Source)) continue;
                var src = sc.Source.Trim();
                bool hit = LibraryScan.SameRel(src, oldRel) || (src.IndexOf('/') < 0 && src.IndexOf('\\') < 0 && string.Equals(src, oldName, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(LibraryScan.FullPath(root, src)));
                if (!hit) continue;
                sc.Source = newRel;
                // the moved blueprint itself was snapshotted before the move
                if (history != null && !string.Equals(Path.GetFullPath(d).TrimEnd('\\', '/'), movedTo, StringComparison.OrdinalIgnoreCase)) history.Snapshot(d, "Before updating the source path in the notes file");
                sc.Save(d);
                n++;
            }
            return n;
        }

        /// <summary>Deletes a blueprint folder after a snapshot. No guards: canonical, source and last-of-family blueprints can be deleted.</summary>
        public static SnapshotInfo Delete(HistoryStore h, string dir, string family = null)
        {
            var snap = h.Snapshot(dir, "Before delete of " + Path.GetFileName(dir.TrimEnd('\\', '/')), family);
            Directory.Delete(dir, true);
            Log.Info("Deleted " + dir + " (snapshot " + snap.Id + ")");
            return snap;
        }
    }
}
