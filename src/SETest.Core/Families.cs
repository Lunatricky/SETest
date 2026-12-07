using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SETest.Core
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

        public DateTime Expires { get { return DateTime.Parse(ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal); } }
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

        /// <summary>
        /// Zips each blueprint folder into BackupDir\_deleted, checks the zip lists every file with the right size, then deletes the folder.
        /// The zip is kept DeletedBackupDays days (purge removes it after that). Stops at the first failure; nothing is deleted without a checked zip.
        /// </summary>
        public List<DeletedRecord> DeleteBlueprints(IEnumerable<BpEntry> list, Action<string> progress = null)
        {
            var done = new List<DeletedRecord>();
            var cat = DeletedCatalog.Load(BackupRoot);
            var folder = DeletedCatalog.Folder(BackupRoot);
            Directory.CreateDirectory(folder);
            var root = Path.GetFullPath(BlueprintsDir).TrimEnd('\\', '/');
            try
            {
                foreach (var e in list)
                {
                    var dir = Path.GetFullPath(e.Path).TrimEnd('\\', '/');
                    if (!string.Equals(Path.GetDirectoryName(dir), root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(e.Name + " is not directly in " + root + "; not deleting");
                    if (!Directory.Exists(dir)) { Log.Warn(e.Name + ": already gone"); continue; }
                    if (progress != null) progress("zipping " + e.Name + "…");
                    var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    var zip = Path.Combine(folder, e.Name + "-" + stamp + ".zip");
                    for (int i = 2; File.Exists(zip); i++) zip = Path.Combine(folder, e.Name + "-" + stamp + "-" + i + ".zip");
                    var tmp = zip + ".tmp";
                    if (File.Exists(tmp)) File.Delete(tmp);
                    ZipFile.CreateFromDirectory(dir, tmp, CompressionLevel.Optimal, false);
                    var files = new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories);
                    using (var z = ZipFile.OpenRead(tmp))
                    {
                        var byName = z.Entries.Where(x => !x.FullName.EndsWith("/")).ToDictionary(x => x.FullName.Replace('/', '\\'), x => x.Length, StringComparer.OrdinalIgnoreCase);
                        foreach (var f in files)
                        {
                            var rel = f.FullName.Substring(dir.Length).TrimStart('\\', '/');
                            long len;
                            if (!byName.TryGetValue(rel, out len) || len != f.Length) throw new IOException("zip check failed for " + e.Name + ": " + rel);
                        }
                        if (byName.Count != files.Length) throw new IOException("zip check failed for " + e.Name + ": " + byName.Count + " entries, " + files.Length + " files");
                    }
                    File.Move(tmp, zip);
                    var rec = new DeletedRecord
                    {
                        Name = e.Name, Path = dir, Zip = zip, Family = e.Family, Bytes = files.Sum(f => f.Length), ZipBytes = new FileInfo(zip).Length, Files = files.Length,
                        DeletedAt = Sidecar.NowIso(), ExpiresAt = DateTime.UtcNow.AddDays(DeletedDays).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    };
                    cat.Records.Add(rec); cat.Save(); // record before deleting, so the zip is never orphaned
                    Directory.Delete(dir, true);
                    done.Add(rec);
                    Log.Info("deleted blueprint " + e.Name + " (" + BlueprintIndex.FormatBytes(rec.Bytes) + "); backup " + zip + " until " + rec.ExpiresAt);
                }
            }
            finally { Mem.Release(); }
            return done;
        }

        /// <summary>Unzips a deleted blueprint back into the blueprints folder (never over an existing folder) and drops its record.</summary>
        public string RestoreDeleted(string nameOrZip)
        {
            var cat = DeletedCatalog.Load(BackupRoot);
            var rec = cat.Records.LastOrDefault(r => string.Equals(r.Name, nameOrZip, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileName(r.Zip), nameOrZip, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Zip, nameOrZip, StringComparison.OrdinalIgnoreCase));
            if (rec == null) throw new FileNotFoundException("No deleted blueprint '" + nameOrZip + "' in " + cat.Path);
            if (!File.Exists(rec.Zip)) throw new FileNotFoundException("Backup zip is gone: " + rec.Zip);
            var dest = Path.Combine(BlueprintsDir, rec.Name);
            if (Directory.Exists(dest)) throw new IOException(dest + " already exists; not overwriting");
            var tmp = dest + ".setest-tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            ZipFile.ExtractToDirectory(rec.Zip, tmp);
            Directory.Move(tmp, dest);
            cat.Records.Remove(rec); cat.Save();
            File.Delete(rec.Zip);
            Log.Info("restored deleted blueprint " + rec.Name + " from " + rec.Zip);
            return dest;
        }

        /// <summary>Deletes backup zips past their expiry. dryRun lists them only.</summary>
        public List<DeletedRecord> PurgeExpired(bool dryRun)
        {
            var cat = DeletedCatalog.Load(BackupRoot);
            var exp = cat.Expired(DateTime.UtcNow);
            if (dryRun || exp.Count == 0) return exp;
            foreach (var r in exp)
            {
                try { if (File.Exists(r.Zip)) File.Delete(r.Zip); cat.Records.Remove(r); Log.Info("purged expired backup " + r.Zip); }
                catch (Exception ex) { Log.Warn("could not purge " + r.Zip + ": " + ex.Message); }
            }
            cat.Save();
            return exp;
        }
    }
}
