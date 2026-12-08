using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Blueprints that are versions of the same thing (from sidecars, else from names).</summary>
    public class FamilyInfo
    {
        public string Name;
        /// <summary>Newest first (bp.sbc changed time).</summary>
        public List<BpEntry> Members = new List<BpEntry>();
        public BpEntry Canonical { get { return Members.FirstOrDefault(m => m.Canonical); } }
        public long Bytes { get { return Members.Sum(m => m.FolderBytes); } }
        public BpEntry Newest { get { return Members.FirstOrDefault(); } }
    }

    public class DeletePlan
    {
        public string Family;
        public List<BpEntry> Delete = new List<BpEntry>();
        public List<BpEntry> Keep = new List<BpEntry>();
        /// <summary>Asked for but kept, with the reason.</summary>
        public List<KeyValuePair<BpEntry, string>> Protected = new List<KeyValuePair<BpEntry, string>>();
        public long Bytes { get { return Delete.Sum(d => d.FolderBytes); } }
        public long EstimatedZipBytes;
        public int Days;
        public string Summary
        {
            get
            {
                return Delete.Count == 0 ? "nothing to delete"
                    : "delete " + Delete.Count + " blueprint(s), " + BlueprintIndex.FormatBytes(Bytes) + " (backup zip about " + BlueprintIndex.FormatBytes(EstimatedZipBytes) + ", kept " + Days + " days)";
            }
        }
    }

    [DataContract]
    public class DeletedRecord
    {
        [DataMember(Name = "name", Order = 1)] public string Name;
        [DataMember(Name = "path", Order = 2)] public string Path;
        [DataMember(Name = "zip", Order = 3)] public string Zip;
        [DataMember(Name = "family", Order = 4, EmitDefaultValue = false)] public string Family;
        [DataMember(Name = "deletedAt", Order = 5)] public string DeletedAt;
        [DataMember(Name = "expiresAt", Order = 6)] public string ExpiresAt;
        [DataMember(Name = "bytes", Order = 7)] public long Bytes;
        [DataMember(Name = "zipBytes", Order = 8)] public long ZipBytes;
        [DataMember(Name = "files", Order = 9)] public int Files;
        /// <summary>Set for a delete snapshot in .history (not stored in the legacy catalog).</summary>
        public string SnapshotId;
        /// <summary>From the legacy _setest-backup\_deleted catalog (read only).</summary>
        public bool Legacy;
        public bool Expiring { get { return !string.IsNullOrEmpty(ExpiresAt); } }

        public DateTime Expires { get { if (string.IsNullOrEmpty(ExpiresAt)) return DateTime.MaxValue; return DateTime.Parse(ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal); } }
        public DateTime Deleted { get { return DateTime.Parse(DeletedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal); } }
    }

    [DataContract]
    public class DeletedCatalog
    {
        public const string FolderName = "_deleted";
        public const string FileName = "deleted.json";
        [DataMember(Name = "deleted", Order = 1)] public List<DeletedRecord> Records = new List<DeletedRecord>();
        public string Path;

        [OnDeserialized] void OnDeserialized(StreamingContext c) { if (Records == null) Records = new List<DeletedRecord>(); Records.RemoveAll(r => r == null); }

        public static string Folder(string backupRoot) { return System.IO.Path.Combine(backupRoot, FolderName); }

        public static DeletedCatalog Load(string backupRoot)
        {
            var p = System.IO.Path.Combine(Folder(backupRoot), FileName);
            DeletedCatalog c = null;
            if (File.Exists(p))
            {
                // read as text first so a BOM (e.g. after editing in Notepad) is tolerated
                var json = File.ReadAllText(p).TrimStart('\uFEFF');
                using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json))) c = (DeletedCatalog)new DataContractJsonSerializer(typeof(DeletedCatalog)).ReadObject(ms);
            }
            c = c ?? new DeletedCatalog();
            c.Path = p;
            return c;
        }

        public void Save()
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            var tmp = Path + ".tmp";
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    new DataContractJsonSerializer(typeof(DeletedCatalog)).WriteObject(w, this);
                File.WriteAllText(tmp, Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/") + Environment.NewLine, new UTF8Encoding(false));
            }
            if (File.Exists(Path)) File.Delete(Path);
            File.Move(tmp, Path);
        }

        public List<DeletedRecord> Expired(DateTime utcNow) { return Records.Where(r => { try { return r.Expires <= utcNow; } catch { return false; } }).ToList(); }
    }

    public static class Families
    {
        public static List<FamilyInfo> Build(IEnumerable<BpEntry> entries)
        {
            return entries.Where(e => e.Family != null)
                .GroupBy(e => e.Family, StringComparer.OrdinalIgnoreCase)
                .Select(g => new FamilyInfo { Name = g.First().Family, Members = g.OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList() })
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static FamilyInfo Find(IEnumerable<BpEntry> entries, string family)
        {
            return Build(entries).FirstOrDefault(f => string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Why a blueprint must not be deleted, or null.</summary>
        public static string ProtectReason(BpEntry e, IEnumerable<BpEntry> all)
        {
            if (e.Canonical) return "canonical";
            var users = all.Where(o => o != e && o.HasSidecar && string.Equals(o.Source, e.Name, StringComparison.OrdinalIgnoreCase)).Select(o => o.Name).ToList();
            if (users.Count > 0) return "source of " + string.Join(", ", users.Take(3)) + (users.Count > 3 ? " …" : "");
            return null;
        }

        static DeletePlan Plan(FamilyInfo f, IEnumerable<BpEntry> all, Func<BpEntry, bool> delete, int days)
        {
            var p = new DeletePlan { Family = f.Name, Days = days };
            var allList = all.ToList();
            foreach (var m in f.Members)
            {
                if (!delete(m)) { p.Keep.Add(m); continue; }
                var why = ProtectReason(m, allList);
                if (why != null) { p.Protected.Add(new KeyValuePair<BpEntry, string>(m, why)); p.Keep.Add(m); continue; }
                p.Delete.Add(m);
            }
            if (p.Keep.Count == 0 && p.Delete.Count > 0) { var n = p.Delete[0]; p.Delete.RemoveAt(0); p.Keep.Add(n); p.Protected.Add(new KeyValuePair<BpEntry, string>(n, "newest; a family always keeps one")); }
            p.EstimatedZipBytes = EstimateZip(p.Delete);
            return p;
        }

        /// <summary>Keep the canonical one (if any) and the newest; delete the rest.</summary>
        public static DeletePlan KeepNewest(FamilyInfo f, IEnumerable<BpEntry> all, int days)
        {
            var newest = f.Newest;
            return Plan(f, all, m => m != newest && !m.Canonical, days);
        }

        public static DeletePlan KeepSelected(FamilyInfo f, IEnumerable<BpEntry> all, ICollection<string> keepNames, int days)
        {
            return Plan(f, all, m => !keepNames.Contains(m.Name, StringComparer.OrdinalIgnoreCase), days);
        }

        public static DeletePlan OlderThan(FamilyInfo f, IEnumerable<BpEntry> all, DateTime localCutoff, int days)
        {
            return Plan(f, all, m => m.Changed < localCutoff, days);
        }

        /// <summary>Deflates up to 4 MB of each folder and scales up. Good enough for "about".</summary>
        public static long EstimateZip(IEnumerable<BpEntry> list)
        {
            long total = 0;
            foreach (var e in list)
            {
                try
                {
                    long sampled = 0, packed = 0, budget = 4L << 20;
                    var files = new DirectoryInfo(e.Path).GetFiles("*", SearchOption.AllDirectories);
                    long all = files.Sum(f => f.Length);
                    var buf = new byte[81920];
                    foreach (var fi in files.OrderByDescending(f => f.Length))
                    {
                        if (budget <= 0) break;
                        using (var counter = new CountingStream())
                        {
                            using (var def = new DeflateStream(counter, CompressionLevel.Optimal, true))
                            using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            {
                                int n;
                                while (budget > 0 && (n = fs.Read(buf, 0, (int)Math.Min(buf.Length, budget))) > 0) { def.Write(buf, 0, n); sampled += n; budget -= n; }
                            }
                            packed += counter.Count;
                        }
                    }
                    total += sampled == 0 ? 0 : (long)(all * ((double)packed / sampled));
                }
                catch { total += e.FolderBytes; }
            }
            return total;
        }

        class CountingStream : Stream
        {
            public long Count;
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { return Count; } }
            public override long Position { get { return Count; } set { } }
            public override void Flush() { }
            public override int Read(byte[] b, int o, int c) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { }
            public override void Write(byte[] b, int o, int c) { Count += c; }
        }
    }

    public partial class Pusher
    {
        public int DeletedDays { get { return S.DeletedBackupDays > 0 ? S.DeletedBackupDays : 30; } }

        /// <summary>Trigger text of the snapshot taken before a delete; RestoreDeleted looks for it.</summary>
        public static string DeleteTrigger(string name) { return "Before delete of " + name; }

        /// <summary>
        /// Snapshots each blueprint folder into Blueprints\.history (checked archive), then deletes the folder. The snapshots of one call
        /// protect each other, so deleting several versions of a family at once keeps all of their snapshots until that family's next
        /// snapshot (then the normal per-family retention applies). Stops at the first failure; nothing is deleted without a snapshot.
        /// Nothing is written to the legacy _setest-backup folder any more.
        /// </summary>
        public List<DeletedRecord> DeleteBlueprints(IEnumerable<BpEntry> list, Action<string> progress = null)
        {
            var done = new List<DeletedRecord>();
            var root = Path.GetFullPath(BlueprintsDir).TrimEnd('\\', '/');
            var batch = new List<string>();
            try
            {
                foreach (var e in list)
                {
                    var dir = Path.GetFullPath(e.Path).TrimEnd('\\', '/');
                    if (!dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(e.Name + " is not in " + root + "; not deleting");
                    if (!Directory.Exists(dir)) { Log.Warn(e.Name + ": already gone"); continue; }
                    if (progress != null) progress("snapshot " + e.Name + "\u2026");
                    var snap = History.Snapshot(dir, DeleteTrigger(e.Name), e.Family, null, batch);
                    batch.Add(snap.Id);
                    Directory.Delete(dir, true);
                    var rec = new DeletedRecord
                    {
                        Name = e.Name, Path = dir, Zip = snap.ArchivePath, SnapshotId = snap.Id, Family = snap.Family, Bytes = snap.OriginalBytes, ZipBytes = snap.PackedBytes, Files = snap.Files,
                        DeletedAt = snap.Created, ExpiresAt = null,
                    };
                    done.Add(rec);
                    Log.Info("deleted blueprint " + e.Name + " (" + BlueprintIndex.FormatBytes(rec.Bytes) + "); snapshot " + snap.Id);
                }
            }
            finally { Mem.Release(); }
            return done;
        }

        /// <summary>Deleted blueprints that can be put back: delete snapshots in .history (newest first), then the legacy _deleted zips (read only).</summary>
        public List<DeletedRecord> DeletedList()
        {
            var res = new List<DeletedRecord>();
            foreach (var s in History.List().Where(s => (s.Trigger ?? "").StartsWith("Before delete of ", StringComparison.Ordinal)))
                res.Add(new DeletedRecord
                {
                    Name = s.Blueprint, Path = LibraryScan.FullPath(BlueprintsDir, string.IsNullOrEmpty(s.RelPath) ? s.Blueprint : s.RelPath), Zip = s.ArchivePath, SnapshotId = s.Id,
                    Family = s.Family, Bytes = s.OriginalBytes, ZipBytes = s.PackedBytes, Files = s.Files, DeletedAt = s.Created,
                });
            try
            {
                var cat = DeletedCatalog.Load(BackupRoot);
                foreach (var r in cat.Records.OrderByDescending(r => r.DeletedAt, StringComparer.Ordinal)) { r.Legacy = true; res.Add(r); }
            }
            catch (Exception ex) { Log.Warn("legacy " + DeletedCatalog.FileName + " unreadable: " + ex.Message); }
            return res;
        }

        /// <summary>
        /// Puts a deleted blueprint back (never over an existing folder): the newest delete snapshot of that name or id in .history, else a
        /// legacy _deleted zip. Neither the snapshot nor the legacy zip is removed afterwards.
        /// </summary>
        public string RestoreDeleted(string nameOrZip)
        {
            var arg = (nameOrZip ?? "").Trim();
            var list = DeletedList();
            var rec = list.FirstOrDefault(r => !r.Legacy && (string.Equals(r.Name, arg, StringComparison.OrdinalIgnoreCase) || string.Equals(r.SnapshotId, arg.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(r.Zip), arg, StringComparison.OrdinalIgnoreCase)))
                   ?? list.FirstOrDefault(r => r.Legacy && (string.Equals(r.Name, arg, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(r.Zip), arg, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Zip, arg, StringComparison.OrdinalIgnoreCase)));
            if (rec == null) throw new FileNotFoundException("No deleted blueprint '" + nameOrZip + "' in " + History.Root + " or " + DeletedCatalog.Folder(BackupRoot));
            if (!rec.Legacy)
            {
                var s = History.Find(rec.SnapshotId);
                if (s == null) throw new FileNotFoundException("Snapshot is gone: " + rec.SnapshotId);
                var target = LibraryScan.FullPath(BlueprintsDir, string.IsNullOrEmpty(s.RelPath) ? s.Blueprint : s.RelPath);
                if (Directory.Exists(target)) throw new IOException(target + " already exists; not overwriting");
                var dest = History.Restore(s, target, false);
                Log.Info("restored deleted blueprint " + rec.Name + " from snapshot " + s.Id);
                return dest;
            }
            if (!File.Exists(rec.Zip)) throw new FileNotFoundException("Backup zip is gone: " + rec.Zip);
            var ldest = Path.Combine(BlueprintsDir, rec.Name);
            if (Directory.Exists(ldest)) throw new IOException(ldest + " already exists; not overwriting");
            var tmp = ldest + ".setest-tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            ZipFile.ExtractToDirectory(rec.Zip, tmp);
            Directory.Move(tmp, ldest);
            Log.Info("restored deleted blueprint " + rec.Name + " from legacy " + rec.Zip + " (the zip is kept)");
            return ldest;
        }

        /// <summary>
        /// Off since the move to .history: old _setest-backup files are never deleted. Returns the legacy records past their old expiry
        /// date (for display only); nothing is removed, whatever dryRun says.
        /// </summary>
        public List<DeletedRecord> PurgeExpired(bool dryRun)
        {
            try { return DeletedCatalog.Load(BackupRoot).Expired(DateTime.UtcNow); }
            catch { return new List<DeletedRecord>(); }
        }
    }
}
