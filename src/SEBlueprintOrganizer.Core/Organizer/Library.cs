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
        /// <summary>Block count difference to the baseline in percent (negative = fewer blocks). Informational only.</summary>
        public double DeltaPct;
        /// <summary>Near groups: strength of the strongest match to another member (share of block ids, 1 = shared grid id).</summary>
        public double Score;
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

    /// <summary>
    /// Exact duplicates (same grid hash, any names) and near duplicates. Near (v9, option C): two blueprints are near-duplicates when they
    /// share a grid EntityId or at least 30 % of the smaller blueprint's block EntityIds (see <see cref="EntityIdMatcher"/>), whatever they
    /// are called and however many blocks they have. A near group is a baseline (canonical, else newest) with the blueprints that match it directly; chains of unrelated builds are not merged. Similar names alone only make a
    /// family (Families), never a near-duplicate; block counts are shown and used for sorting only. The matcher is replaceable
    /// (IDuplicateMatcher) so a stricter or looser rule can be tried without touching the rest.
    /// </summary>
    public static class Duplicates
    {
        /// <summary>The rule in use; assign another IDuplicateMatcher to change it (tests, experiments).</summary>
        public static IDuplicateMatcher Matcher = new EntityIdMatcher();

        static BpEntry PickBaseline(IEnumerable<BpEntry> list)
        {
            return list.OrderByDescending(e => e.Canonical).ThenByDescending(e => e.SbcTicks).First();
        }

        static double Delta(BpEntry baseline, BpEntry e)
        {
            return baseline.Blocks <= 0 ? 0 : (e.Blocks - baseline.Blocks) * 100.0 / baseline.Blocks;
        }

        /// <summary>One representative per exact-duplicate set (the baseline of that set); entries without a hash stand for themselves.</summary>
        static List<BpEntry> Representatives(List<BpEntry> all)
        {
            var reps = new List<BpEntry>();
            foreach (var e in all.Where(e => string.IsNullOrEmpty(e.GridHash))) reps.Add(e);
            foreach (var g in all.Where(e => !string.IsNullOrEmpty(e.GridHash)).GroupBy(e => e.GridHash)) reps.Add(PickBaseline(g));
            return reps;
        }

        /// <summary>Every near-duplicate pair among the entries (exact copies of each other are not paired), strongest first.</summary>
        public static List<Tuple<BpEntry, BpEntry, NearMatch>> NearPairs(IEnumerable<BpEntry> entries, IDuplicateMatcher matcher = null)
        {
            matcher = matcher ?? Matcher;
            var all = entries.Where(e => e != null && e.Error == null).ToList();
            var pairs = new List<Tuple<BpEntry, BpEntry, NearMatch>>();
            var byKey = new Dictionary<ulong, List<int>>();
            var seen = new HashSet<long>();
            for (int i = 0; i < all.Count; i++)
            {
                var cand = new HashSet<int>();
                var keys = matcher.BlockingKeys(all[i]);
                if (keys == null) { for (int j = 0; j < i; j++) cand.Add(j); }
                else
                    foreach (var k in keys.Distinct())
                    {
                        List<int> l;
                        if (!byKey.TryGetValue(k, out l)) byKey[k] = l = new List<int>();
                        foreach (var j in l) cand.Add(j);
                        l.Add(i);
                    }
                foreach (var j in cand)
                {
                    var a = all[j]; var b = all[i];
                    if (!string.IsNullOrEmpty(a.GridHash) && a.GridHash == b.GridHash) continue;   // exact copies are listed as exact
                    var m = matcher.Compare(a, b);
                    if (m != null && m.IsNear) pairs.Add(Tuple.Create(a, b, m));
                }
            }
            return pairs.OrderByDescending(p => p.Item3.Score).ToList();
        }

        public static List<DupGroup> Find(IEnumerable<BpEntry> entries, IDuplicateMatcher matcher = null)
        {
            matcher = matcher ?? Matcher;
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
            // near: one representative per exact set; groups are built round a baseline (canonical, else newest) and hold the blueprints that
            // match that baseline directly, so a chain A~B~C of unrelated builds (a ship docked in a carrier, the carrier docked in a base)
            // does not become one big group. The ones left over are grouped again among themselves.
            var reps = Representatives(all);
            var edges = new Dictionary<BpEntry, Dictionary<BpEntry, NearMatch>>();
            foreach (var p in NearPairs(reps, matcher))
            {
                if (!edges.ContainsKey(p.Item1)) edges[p.Item1] = new Dictionary<BpEntry, NearMatch>();
                if (!edges.ContainsKey(p.Item2)) edges[p.Item2] = new Dictionary<BpEntry, NearMatch>();
                edges[p.Item1][p.Item2] = p.Item3; edges[p.Item2][p.Item1] = p.Item3;
            }
            var left = new HashSet<BpEntry>(edges.Keys);
            while (left.Count > 0)
            {
                var removed = new HashSet<BpEntry>();
                var visited = new HashSet<BpEntry>();
                foreach (var start in left.OrderBy(e => e.RelPath, StringComparer.OrdinalIgnoreCase))
                {
                    if (!visited.Add(start)) continue;
                    var comp = new List<BpEntry> { start };
                    for (int i = 0; i < comp.Count; i++)
                        foreach (var n in edges[comp[i]].Keys)
                            if (left.Contains(n) && visited.Add(n)) comp.Add(n);
                    if (comp.Count < 2) continue;
                    var b = PickBaseline(comp);
                    var mates = edges[b].Where(kv => left.Contains(kv.Key)).OrderByDescending(kv => kv.Key.SbcTicks).ToList();
                    var grp = new DupGroup { Exact = false, Key = b.GridHash ?? b.RelPath, Title = b.Name };
                    grp.Members.Add(new DupMember { E = b, Baseline = true, Score = mates.Max(m => m.Value.Score), Why = "baseline (" + (b.Canonical ? "canonical" : "newest") + ")" });
                    foreach (var kv in mates)
                        grp.Members.Add(new DupMember { E = kv.Key, DeltaPct = Delta(b, kv.Key), Score = kv.Value.Score, Why = kv.Value.Why + " with \"" + b.Name + "\"" });
                    res.Add(grp);
                    removed.Add(b);
                    foreach (var kv in mates) removed.Add(kv.Key);
                }
                if (removed.Count == 0) break;
                left.ExceptWith(removed);
                // what is left only stays a candidate while it still has an unplaced neighbour
                left.RemoveWhere(e => !edges[e].Keys.Any(left.Contains));
            }
            SubgridParts.ApplyBaselines(res, SubgridParts.BestLinks(SubgridParts.Find(all)));   // v12: a part (subgrid) is never the baseline; the fuller blueprint is
            return res.OrderBy(x => x.Exact ? 0 : 1).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>
    /// The rule before v9, kept only so the two rules can be compared on a real library (`bpo dupes --compare-old`): similar names, then block
    /// count within 10 % of the baseline. Nothing in the app uses it any more.
    /// </summary>
    public static class LegacyNameRule
    {
        public const double NearFraction = 0.10;

        public static bool WithinTenPercent(int a, int b)
        {
            int max = Math.Max(a, b);
            if (max <= 0) return a == b;
            return Math.Abs(a - b) <= NearFraction * max + 1e-9;
        }

        /// <summary>Every pair with similar names, block counts within 10 % and different grid hashes (pair-wise, unlike the baseline-based groups).</summary>
        public static List<Tuple<BpEntry, BpEntry>> Pairs(IEnumerable<BpEntry> entries)
        {
            var res = new List<Tuple<BpEntry, BpEntry>>();
            foreach (var g in entries.Where(e => e.Error == null).GroupBy(e => NameKey.Normalize(e.Name)).Where(g => g.Key.Length > 0 && g.Count() > 1))
            {
                var l = g.ToList();
                for (int i = 0; i < l.Count; i++)
                    for (int j = i + 1; j < l.Count; j++)
                    {
                        if (!string.IsNullOrEmpty(l[i].GridHash) && l[i].GridHash == l[j].GridHash) continue;
                        if (WithinTenPercent(l[i].Blocks, l[j].Blocks)) res.Add(Tuple.Create(l[i], l[j]));
                    }
            }
            return res;
        }

        /// <summary>The old near groups (baseline = canonical, else newest; members within 10 % of it).</summary>
        public static List<DupGroup> Groups(IEnumerable<BpEntry> entries)
        {
            var res = new List<DupGroup>();
            foreach (var g in entries.Where(e => e.Error == null).GroupBy(e => NameKey.Normalize(e.Name)).Where(g => g.Key.Length > 0 && g.Count() > 1))
            {
                var b = g.OrderByDescending(e => e.Canonical).ThenByDescending(e => e.SbcTicks).First();
                var grp = new DupGroup { Exact = false, Key = g.Key, Title = b.Name };
                grp.Members.Add(new DupMember { E = b, Baseline = true });
                foreach (var e in g.Where(x => x != b).OrderByDescending(x => x.SbcTicks))
                {
                    if (!string.IsNullOrEmpty(e.GridHash) && e.GridHash == b.GridHash) continue;
                    if (!WithinTenPercent(b.Blocks, e.Blocks)) continue;
                    grp.Members.Add(new DupMember { E = e });
                }
                if (grp.Members.Count > 1) res.Add(grp);
            }
            return res;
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
