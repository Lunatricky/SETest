using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace SETest.Core
{
    /// <summary>A programmable block found in a blueprint (name and the stamp on its script's first line).</summary>
    [DataContract]
    public class BpPb
    {
        [DataMember(Order = 1)] public string Name;
        /// <summary>Code from a "// FS 45adcf1 main" stamp, or null if the script has no stamp.</summary>
        [DataMember(Order = 2, EmitDefaultValue = false)] public string Code;
        [DataMember(Order = 3, EmitDefaultValue = false)] public string Sha;
        public string Stamp { get { return Code == null ? null : Code + " " + Sha; } }
    }

    /// <summary>One blueprint folder. The parsed fields are cached; they are valid while path + bp.sbc mtime + bp.sbc size are unchanged.</summary>
    [DataContract]
    public class BpEntry
    {
        [DataMember(Order = 1)] public string Name;
        [DataMember(Order = 2)] public string Path;
        [DataMember(Order = 3)] public long SbcTicks;      // bp.sbc LastWriteTimeUtc
        [DataMember(Order = 4)] public long SbcSize;       // bp.sbc length
        [DataMember(Order = 5)] public long CreatedTicks;  // folder CreationTimeUtc
        [DataMember(Order = 6)] public long FolderBytes;   // everything in the folder
        [DataMember(Order = 7)] public string GridSize;    // Small | Large | Mixed | ""
        [DataMember(Order = 8)] public int Grids;
        [DataMember(Order = 9)] public int Blocks;
        [DataMember(Order = 10)] public List<BpPb> Pbs;
        [DataMember(Order = 11, EmitDefaultValue = false)] public string Error;

        public DateTime Created { get { return new DateTime(CreatedTicks, DateTimeKind.Utc).ToLocalTime(); } }
        public DateTime Changed { get { return new DateTime(SbcTicks, DateTimeKind.Utc).ToLocalTime(); } }
        public bool HasPb { get { return Pbs != null && Pbs.Count > 0; } }

        /// <summary>"FS 45adcf1, FS 41af58e; +2 untagged PB". A PB counts as tagged when its name contains an open project's pbTag.</summary>
        public string ScriptsText(IList<Project> projects, out int tagged, out int untagged)
        {
            tagged = 0; untagged = 0;
            var parts = new List<string>();
            foreach (var pb in Pbs ?? new List<BpPb>())
            {
                var p = projects == null ? null : projects.FirstOrDefault(x => (pb.Name ?? "").IndexOf(x.PbTag, StringComparison.OrdinalIgnoreCase) >= 0);
                if (p == null) { untagged++; continue; }
                tagged++;
                parts.Add(pb.Stamp ?? (p.Code + " (no stamp)"));
            }
            var s = string.Join(", ", parts);
            if (untagged > 0) s += (s.Length > 0 ? "; " : "") + "+" + untagged + " untagged PB";
            return s;
        }

        public BpEntry Clone() { return (BpEntry)MemberwiseClone(); }
    }

    [DataContract]
    class BpIndexFile
    {
        [DataMember(Order = 1)] public int Version;
        [DataMember(Order = 2)] public string Root;
        [DataMember(Order = 3)] public List<BpEntry> Entries;
    }

    public class IndexStats
    {
        public int Total, Reparsed, Reused, Removed, Errors;
        public bool Cancelled;
        public TimeSpan Elapsed;
        public override string ToString()
        {
            return Total + " blueprints: " + Reused + " from cache, " + Reparsed + " re-parsed, " + Removed + " gone" + (Errors > 0 ? ", " + Errors + " unreadable" : "")
                   + (Cancelled ? " (cancelled)" : "") + " in " + Elapsed.TotalSeconds.ToString("0.0") + "s";
        }
    }

    /// <summary>
    /// Index of every blueprint folder, cached in bpindex.json next to the exe. Loading the cache is instant; Refresh re-parses only the
    /// blueprints whose bp.sbc changed (key: path + mtime + size). Folder size and creation time are cheap and always re-read.
    /// </summary>
    public class BlueprintIndex
    {
        const int FormatVersion = 1;
        readonly object _gate = new object();
        public string CachePath { get; private set; }
        public string Root { get; private set; }
        volatile List<BpEntry> _entries = new List<BpEntry>();
        volatile bool _refreshing;
        CancellationTokenSource _cts;

        public List<BpEntry> Entries { get { return _entries; } }
        public bool IsRefreshing { get { return _refreshing; } }
        public IndexStats LastStats { get; private set; }
        /// <summary>Entries changed (raised from a background thread).</summary>
        public event Action Updated;
        /// <summary>A refresh finished (raised from a background thread).</summary>
        public event Action<IndexStats> Done;

        public BlueprintIndex(string cachePath, string root) { CachePath = cachePath; Root = root; }

        public static BlueprintIndex LoadCache(string cachePath, string root)
        {
            var idx = new BlueprintIndex(cachePath, root);
            try
            {
                if (File.Exists(cachePath))
                {
                    using (var fs = File.OpenRead(cachePath))
                    {
                        var f = (BpIndexFile)new DataContractJsonSerializer(typeof(BpIndexFile)).ReadObject(fs);
                        if (f != null && f.Version == FormatVersion && f.Entries != null && string.Equals(f.Root, root, StringComparison.OrdinalIgnoreCase))
                            idx._entries = f.Entries.Where(e => e != null && e.Path != null).ToList();
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Blueprint index cache ignored (" + ex.Message + "); it will be rebuilt"); }
            return idx;
        }

        public void Save()
        {
            try
            {
                var f = new BpIndexFile { Version = FormatVersion, Root = Root, Entries = _entries };
                var tmp = CachePath + ".tmp";
                using (var fs = File.Create(tmp)) new DataContractJsonSerializer(typeof(BpIndexFile)).WriteObject(fs, f);
                if (File.Exists(CachePath)) File.Delete(CachePath);
                File.Move(tmp, CachePath);
            }
            catch (Exception ex) { Log.Warn("Could not save " + CachePath + ": " + ex.Message); }
        }

        public void Cancel() { var c = _cts; if (c != null) c.Cancel(); }

        /// <summary>Refreshes in the background. Does nothing if a refresh is already running.</summary>
        public Task RefreshAsync()
        {
            lock (_gate) { if (_refreshing) return Task.FromResult(0); _refreshing = true; }
            return Task.Run(() =>
            {
                try { var st = Refresh(); var d = Done; if (d != null) d(st); }
                catch (Exception ex) { Log.Error("Blueprint index refresh failed: " + ex.Message); }
            });
        }

        /// <summary>Synchronous refresh. Returns what was reused and re-parsed.</summary>
        public IndexStats Refresh()
        {
            lock (_gate) { _refreshing = true; _cts = new CancellationTokenSource(); }
            var ct = _cts.Token;
            var sw = Stopwatch.StartNew();
            var st = new IndexStats();
            try
            {
                var old = new Dictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in _entries) old[e.Path] = e;
                var dirs = Directory.Exists(Root)
                    ? Directory.EnumerateDirectories(Root).Where(d => File.Exists(System.IO.Path.Combine(d, "bp.sbc"))).ToList()
                    : new List<string>();
                var result = new ConcurrentDictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
                var todo = new List<string>();
                foreach (var dir in dirs)
                {
                    FileInfo sbc;
                    try { sbc = new FileInfo(System.IO.Path.Combine(dir, "bp.sbc")); }
                    catch { continue; }
                    BpEntry cached;
                    if (old.TryGetValue(dir, out cached) && cached.SbcTicks == sbc.LastWriteTimeUtc.Ticks && cached.SbcSize == sbc.Length)
                    {
                        var e = cached.Clone();
                        e.CreatedTicks = Directory.GetCreationTimeUtc(dir).Ticks;
                        e.FolderBytes = FolderBytes(dir);
                        result[dir] = e; st.Reused++;
                    }
                    else todo.Add(dir);
                }
                st.Total = dirs.Count;
                // show what we have right away; blueprints still to parse keep their old entry (or are missing until parsed)
                foreach (var dir in todo) { BpEntry o; if (old.TryGetValue(dir, out o)) result[dir] = o; }
                Publish(result);
                int done = 0, errors = 0;
                try
                {
                    Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(4, Environment.ProcessorCount)), CancellationToken = ct }, dir =>
                    {
                        var e = Parse(dir);
                        if (e.Error != null) Interlocked.Increment(ref errors);
                        result[dir] = e;
                        if (Interlocked.Increment(ref done) % 20 == 0) Publish(result);
                    });
                }
                catch (OperationCanceledException) { st.Cancelled = true; }
                st.Reparsed = done; st.Errors = errors;
                st.Removed = old.Keys.Count(k => !dirs.Contains(k, StringComparer.OrdinalIgnoreCase));
                Publish(result);
                Save();
            }
            finally
            {
                sw.Stop(); st.Elapsed = sw.Elapsed;
                lock (_gate) { _refreshing = false; _cts = null; }
            }
            LastStats = st;
            Log.Info("Blueprint index: " + st);
            return st;
        }

        void Publish(ConcurrentDictionary<string, BpEntry> result)
        {
            _entries = result.Values.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var u = Updated; if (u != null) u();
        }

        static long FolderBytes(string dir)
        {
            long n = 0;
            try { foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)) n += f.Length; } catch { }
            return n;
        }

        /// <summary>Streams one bp.sbc (gunzipping if needed) and collects grid size, counts and programmable blocks.</summary>
        public static BpEntry Parse(string dir)
        {
            dir = dir.TrimEnd('\\', '/');
            var sbc = new FileInfo(System.IO.Path.Combine(dir, "bp.sbc"));
            var e = new BpEntry
            {
                Name = System.IO.Path.GetFileName(dir), Path = dir, SbcTicks = sbc.LastWriteTimeUtc.Ticks, SbcSize = sbc.Length,
                CreatedTicks = Directory.GetCreationTimeUtc(dir).Ticks, FolderBytes = FolderBytes(dir), GridSize = "", Pbs = new List<BpPb>(),
            };
            try
            {
                bool small = false, large = false;
                using (var fs = new FileStream(sbc.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                    Stream src = fs;
                    if (b0 == 0x1F && b1 == 0x8B) src = new GZipStream(fs, CompressionMode.Decompress);
                    var rs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, IgnoreWhitespace = true, IgnoreComments = true };
                    using (var r = XmlReader.Create(src, rs))
                    {
                        int blocksDepth = -1;
                        r.Read();
                        while (!r.EOF)
                        {
                            if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "CubeBlocks") { blocksDepth = -1; r.Read(); continue; }
                            if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                            var name = r.LocalName;
                            if (name == "CubeGrid") { e.Grids++; r.Read(); continue; }
                            if (name == "GridSizeEnum")
                            {
                                var v = r.ReadElementContentAsString();
                                if (v == "Small") small = true; else if (v == "Large") large = true;
                                continue;
                            }
                            if (name == "CubeBlocks") { blocksDepth = r.IsEmptyElement ? -1 : r.Depth; r.Read(); continue; }
                            if (blocksDepth >= 0 && r.Depth == blocksDepth + 1)
                            {
                                e.Blocks++;
                                var type = r.GetAttribute("type", BlueprintFile.XsiNs) ?? "";
                                if (type == "MyObjectBuilder_MyProgrammableBlock" && !r.IsEmptyElement) { e.Pbs.Add(ReadPb(r)); continue; }
                                r.Skip(); continue;
                            }
                            r.Read();
                        }
                    }
                }
                e.GridSize = small && large ? "Mixed" : small ? "Small" : large ? "Large" : "";
            }
            catch (Exception ex) { e.Error = ex.Message; e.Pbs = new List<BpPb>(); }
            return e;
        }

        static BpPb ReadPb(XmlReader r)
        {
            string name = null, prog = null;
            int number = 0;
            using (var sub = r.ReadSubtree())
            {
                sub.Read();
                int d = sub.Depth;
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == d + 1)
                    {
                        if (sub.LocalName == "CustomName") { name = sub.ReadElementContentAsString(); continue; }
                        if (sub.LocalName == "Program") { prog = sub.ReadElementContentAsString(); continue; }
                        if (sub.LocalName == "NumberInGrid") { int.TryParse(sub.ReadElementContentAsString(), out number); continue; }
                        sub.Skip(); continue;
                    }
                    sub.Read();
                }
            }
            var pb = new BpPb { Name = string.IsNullOrEmpty(name) ? "Programmable Block" + (number > 1 ? " " + number : "") : name };
            if (!string.IsNullOrEmpty(prog))
            {
                int i = prog.IndexOf('\n');
                var first = (i < 0 ? prog : prog.Substring(0, i)).TrimEnd('\r');
                var m = PbBlock.StampRx.Match(first);
                if (m.Success) { pb.Code = m.Groups["code"].Value.ToUpperInvariant(); pb.Sha = m.Groups["sha"].Value; }
            }
            return pb;
        }

        // ---------- shared formatting / filtering ----------

        public static string FormatBytes(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.#") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.#") + " MB";
            return (b / 1073741824.0).ToString("0.##") + " GB";
        }
    }
}
