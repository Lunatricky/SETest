using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>One backup the legacy window left in _setest-backup.</summary>
    public class LegacyItem
    {
        /// <summary>folder (a copy made before a push / replace), deleted (a zip of a deleted blueprint), sidecar (a setest-bp.json copy)</summary>
        public string Kind;
        public string Blueprint, Path, RelSource, OriginalPath, Family;
        public DateTime WhenUtc;
        public long Bytes;
        /// <summary>Plan / result: "import", "imported", "already imported", "skipped: ...", "failed: ..."</summary>
        public string Status;
        public string SnapshotId;
        public string Marker { get { return LegacyBackups.MarkerPrefix + RelSource; } }
    }

    /// <summary>
    /// Read-only access to the legacy _setest-backup folder and its import into Blueprints\.history. Nothing in _setest-backup is
    /// ever changed or deleted: imported backups stay where they are.
    /// </summary>
    public static class LegacyBackups
    {
        public const string MarkerPrefix = "Imported from _setest-backup: ";

        public static string GuessFamily(string name)
        {
            var s = name ?? "";
            for (int i = 0; i < 8; i++) { var t = FamilyName.StripOnce(s); if (t == s) break; s = t; }
            return s.Length == 0 ? name : s;
        }

        static DateTime StampOr(string stamp, DateTime fallbackUtc)
        {
            DateTime d;
            var m = System.Text.RegularExpressions.Regex.Match(stamp ?? "", @"(\d{8}-\d{6})");
            if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out d)) return d.ToUniversalTime();
            return fallbackUtc;
        }

        static long Bytes(string dir) { try { return new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch { return 0; } }

        /// <summary>Everything in the legacy folder, newest first. Reads only.</summary>
        public static List<LegacyItem> Scan(string backupRoot)
        {
            var res = new List<LegacyItem>();
            if (string.IsNullOrEmpty(backupRoot) || !Directory.Exists(backupRoot)) return res;
            backupRoot = System.IO.Path.GetFullPath(backupRoot).TrimEnd('\\', '/');
            foreach (var bd in Directory.GetDirectories(backupRoot))
            {
                var name = System.IO.Path.GetFileName(bd);
                if (string.Equals(name, DeletedCatalog.FolderName, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var sd in Directory.GetDirectories(bd))
                {
                    if (!File.Exists(System.IO.Path.Combine(sd, "bp.sbc"))) continue;
                    res.Add(new LegacyItem
                    {
                        Kind = "folder", Blueprint = name, Path = sd, RelSource = name + "\\" + System.IO.Path.GetFileName(sd),
                        WhenUtc = StampOr(System.IO.Path.GetFileName(sd), Directory.GetLastWriteTimeUtc(sd)), Bytes = Bytes(sd),
                    });
                }
                foreach (var f in Directory.GetFiles(bd, "setest-bp-*.json"))
                    res.Add(new LegacyItem { Kind = "sidecar", Blueprint = name, Path = f, RelSource = name + "\\" + System.IO.Path.GetFileName(f), WhenUtc = StampOr(System.IO.Path.GetFileName(f), File.GetLastWriteTimeUtc(f)), Bytes = new FileInfo(f).Length });
            }
            var delDir = DeletedCatalog.Folder(backupRoot);
            if (Directory.Exists(delDir))
            {
                DeletedCatalog cat = null;
                try { cat = DeletedCatalog.Load(backupRoot); } catch (Exception ex) { Log.Warn("legacy " + DeletedCatalog.FileName + " unreadable: " + ex.Message); }
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (cat != null)
                    foreach (var r in cat.Records)
                    {
                        if (string.IsNullOrEmpty(r.Zip) || !File.Exists(r.Zip)) continue;
                        known.Add(System.IO.Path.GetFullPath(r.Zip));
                        DateTime when; try { when = r.Deleted; } catch { when = File.GetLastWriteTimeUtc(r.Zip); }
                        res.Add(new LegacyItem { Kind = "deleted", Blueprint = r.Name, Path = r.Zip, OriginalPath = r.Path, Family = r.Family, RelSource = DeletedCatalog.FolderName + "\\" + System.IO.Path.GetFileName(r.Zip), WhenUtc = when, Bytes = r.Bytes });
                    }
                foreach (var z in Directory.GetFiles(delDir, "*.zip"))
                {
                    if (known.Contains(System.IO.Path.GetFullPath(z))) continue;
                    var stem = System.IO.Path.GetFileNameWithoutExtension(z);
                    var m = System.Text.RegularExpressions.Regex.Match(stem, @"^(.*)-\d{8}-\d{6}(-\d+)?$");
                    res.Add(new LegacyItem { Kind = "deleted", Blueprint = m.Success ? m.Groups[1].Value : stem, Path = z, RelSource = DeletedCatalog.FolderName + "\\" + System.IO.Path.GetFileName(z), WhenUtc = StampOr(stem, File.GetLastWriteTimeUtc(z)), Bytes = new FileInfo(z).Length });
                }
            }
            return res.OrderByDescending(i => i.WhenUtc).ToList();
        }

        /// <summary>
        /// Imports legacy blueprint backups into .history as snapshots under their original name and date, only into free retention slots
        /// (an import never pushes out a real snapshot). Deleted blueprints that are not in the library any more come first, then the newest
        /// folder copies. Sidecar copies are not imported (Restore sidecar still reads them). _setest-backup is left exactly as it is.
        /// </summary>
        public static List<LegacyItem> Import(HistoryStore h, string backupRoot, bool dryRun, Func<string, string> familyOf = null, Action<LegacyItem> progress = null)
        {
            var all = Scan(backupRoot);
            var done = new HashSet<string>(h.List().Where(s => (s.Trigger ?? "").StartsWith(MarkerPrefix, StringComparison.Ordinal)).Select(s => s.Trigger), StringComparer.OrdinalIgnoreCase);
            var items = all.Where(i => i.Kind != "sidecar").ToList();
            foreach (var i in items)
            {
                if (string.IsNullOrWhiteSpace(i.Family)) i.Family = familyOf != null ? familyOf(i.Blueprint) : null;
                if (string.IsNullOrWhiteSpace(i.Family) && i.Kind == "folder")
                {
                    try { string err; var sc = Sidecar.TryLoad(i.Path, out err); if (sc != null && !string.IsNullOrWhiteSpace(sc.Family)) i.Family = sc.Family.Trim(); } catch { }
                }
                if (string.IsNullOrWhiteSpace(i.Family)) i.Family = GuessFamily(i.Blueprint);
            }
            Func<LegacyItem, bool> gone = i => !Directory.Exists(System.IO.Path.Combine(h.LocalRoot, i.Blueprint)) && (i.OriginalPath == null || !Directory.Exists(i.OriginalPath));
            var order = items.OrderBy(i => i.Kind == "deleted" && gone(i) ? 0 : 1).ThenByDescending(i => i.WhenUtc).ToList();
            var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var res = new List<LegacyItem>();
            foreach (var i in order)
            {
                res.Add(i);
                if (done.Contains(i.Marker)) { i.Status = "already imported"; Report(progress, i); continue; }
                int n;
                if (!used.TryGetValue(i.Family, out n)) used[i.Family] = n = h.List(i.Family).Count;
                if (n >= h.KeepPerFamily) { i.Status = "skipped: family " + i.Family + " already keeps " + h.KeepPerFamily + " snapshot(s)"; Report(progress, i); continue; }
                used[i.Family] = n + 1;
                if (dryRun) { i.Status = "import"; Report(progress, i); continue; }
                string tmp = null;
                try
                {
                    var src = i.Path;
                    if (i.Kind == "deleted")
                    {
                        tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bpo-restore", "legacy-" + Guid.NewGuid().ToString("N").Substring(0, 10));
                        ZipFile.ExtractToDirectory(i.Path, tmp);
                        src = tmp;
                    }
                    var rel = i.OriginalPath != null && System.IO.Path.GetFullPath(i.OriginalPath).StartsWith(h.LocalRoot + "\\", StringComparison.OrdinalIgnoreCase)
                        ? LibraryScan.RelPath(h.LocalRoot, i.OriginalPath) : i.Blueprint;
                    var existing = h.List(i.Family).Select(s => s.Id).ToList();
                    var s2 = h.SnapshotAs(src, i.Marker, i.Family, null, existing, rel, i.Blueprint, i.WhenUtc);
                    i.SnapshotId = s2.Id; i.Status = "imported";
                }
                catch (Exception ex) { i.Status = "failed: " + ex.Message; used[i.Family] = n; }
                finally { if (tmp != null) try { Directory.Delete(tmp, true); } catch { } }
                Report(progress, i);
            }
            if (!dryRun)
            {
                try
                {
                    Directory.CreateDirectory(h.Root);
                    File.AppendAllLines(System.IO.Path.Combine(h.Root, "legacy-import.log"), new[] { DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " import from " + backupRoot }
                        .Concat(res.Select(i => "  " + i.Status + "  " + i.Kind + "  " + i.RelSource + (i.SnapshotId != null ? " -> " + i.SnapshotId : ""))));
                }
                catch { }
            }
            Log.Info("Legacy import" + (dryRun ? " (plan)" : "") + ": " + res.Count(i => i.Status == "imported" || i.Status == "import") + " of " + res.Count + " backup(s); " + backupRoot + " left unchanged");
            return res;
        }

        static void Report(Action<LegacyItem> p, LegacyItem i) { if (p != null) try { p(i); } catch { } }
    }
}
