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

namespace SEBlueprintOrganizer.Core
{
    /// <summary>A programmable block found in a blueprint (name and the stamp on its script's first line).</summary>
    [DataContract]
    public class BpPb
    {
        [DataMember(Order = 1)] public string Name;
        /// <summary>Code from a "// FS 45adcf1 main" stamp, or null if the script has no stamp.</summary>
        [DataMember(Order = 2, EmitDefaultValue = false)] public string Code;
        [DataMember(Order = 3, EmitDefaultValue = false)] public string Sha;
        /// <summary>Set for a PB inside a projector's projection: 'Projector "X" > grid Y'.</summary>
        [DataMember(Order = 4, EmitDefaultValue = false)] public string Projection;
        /// <summary>The block holds a (non-empty) script.</summary>
        [DataMember(Order = 5, EmitDefaultValue = false)] public bool HasProgram;
        /// <summary>ScriptMatch.ExactHash of the program (stamp line removed, whitespace collapsed).</summary>
        [DataMember(Order = 6, EmitDefaultValue = false)] public string ProgHash;
        /// <summary>ScriptMatch sketch of the program (Sig.Encode) for "Find grids using this script".</summary>
        [DataMember(Order = 7, EmitDefaultValue = false)] public string ProgSig;
        [DataMember(Order = 8, EmitDefaultValue = false)] public int ProgChars;
        /// <summary>v7: the PB's EntityId ("" when it has none), to find a linked PB again.</summary>
        [DataMember(Order = 9, EmitDefaultValue = false)] public string EntityId;
        /// <summary>v7: block position in its grid, Min x,y,z.</summary>
        [DataMember(Order = 10, EmitDefaultValue = false)] public string Pos;
        ScriptMatch.Sig _sig;
        /// <summary>The decoded sketch (null when the PB has no program or the entry predates ScriptMatch).</summary>
        public ScriptMatch.Sig Sig { get { if (_sig == null && ProgSig != null) _sig = ScriptMatch.Sig.Decode(ProgHash, ProgSig); return _sig; } }
        public bool Projected { get { return Projection != null; } }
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
        /// <summary>Last setest-bp.json content seen in the folder. Kept when the file disappears so it can be restored.</summary>
        [DataMember(Order = 12, EmitDefaultValue = false)] public string SidecarJson;
        [DataMember(Order = 13, EmitDefaultValue = false)] public long SidecarTicks;
        /// <summary>The folder had a sidecar before and does not now (for example the game re-saved the blueprint).</summary>
        [DataMember(Order = 14, EmitDefaultValue = false)] public bool SidecarMissing;
        /// <summary>Grid hash for exact-duplicate detection (block names, ownership, entity ids and grid position are not part of it).</summary>
        [DataMember(Order = 15, EmitDefaultValue = false)] public string GridHash;
        /// <summary>ScriptMatch.Version the PB fingerprints were made with (0 = none; re-read when the entry has programs).</summary>
        [DataMember(Order = 16, EmitDefaultValue = false)] public int SigV;

        /// <summary>v9: number of distinct block EntityIds (CubeBlocks of the real grids; projections not counted).</summary>
        [DataMember(Order = 17, EmitDefaultValue = false)] public int IdCount;
        /// <summary>v9: bottom-k sketch of the block EntityIds (BlockIdSketch, base64 of sorted 32-bit hashes).</summary>
        [DataMember(Order = 18, EmitDefaultValue = false)] public string IdSketch;
        /// <summary>v9: EntityIds of the real grids, comma separated (sorted).</summary>
        [DataMember(Order = 19, EmitDefaultValue = false)] public string GridIds;
        /// <summary>v9: blocks stored inside projector projections (any depth) and inside nested projections (a projector inside a projection).</summary>
        [DataMember(Order = 20, EmitDefaultValue = false)] public int ProjBlocks;
        [DataMember(Order = 21, EmitDefaultValue = false)] public int NestedProjBlocks;
        /// <summary>v9: projections held by a projector that is itself inside a projection (what "Clear nested projections" removes).</summary>
        [DataMember(Order = 22, EmitDefaultValue = false)] public int NestedProj;

        uint[] _idValues; HashSet<string> _gridIdSet;
        public uint[] IdValues { get { return _idValues ?? (_idValues = BlockIdSketch.Decode(IdSketch)); } }
        public HashSet<string> GridIdSet { get { return _gridIdSet ?? (_gridIdSet = new HashSet<string>((GridIds ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))); } }

        /// <summary>Rough size of the nested projections: the bp.sbc size times the share of nested projected blocks (an estimate, not measured).</summary>
        public long NestedProjBytesEstimate { get { var all = (long)Blocks + ProjBlocks; return all <= 0 || NestedProjBlocks <= 0 ? 0 : (long)(SbcSize * (double)NestedProjBlocks / all); } }

        /// <summary>The cached PB fingerprints are current (or there is no program to fingerprint).</summary>
        public bool SigsCurrent { get { return SigV == ScriptMatch.Version || Pbs == null || !Pbs.Any(p => p.HasProgram); } }

        /// <summary>Folder path relative to the index root with '/' (e.g. "Ships/Nau"); set on every refresh.</summary>
        public string RelPath;
        /// <summary>Exact project codes this blueprint carries (sidecar scripts, PB stamps, PB name tags); set by Library.AssignCodes.</summary>
        public List<string> Codes = new List<string>();

        // filled on every refresh from the sidecar (or the name when there is none); not cached
        public bool HasSidecar;
        public string SidecarError;
        public string Family;
        public bool FamilyFromSidecar;
        public bool Canonical;
        public string Version, Source, Notes;
        public List<string> Tags = new List<string>();
        public List<string> SidecarScripts = new List<string>();
        public Sidecar Sidecar;

        public DateTime Created { get { return new DateTime(CreatedTicks, DateTimeKind.Utc).ToLocalTime(); } }
        public DateTime Changed { get { return new DateTime(SbcTicks, DateTimeKind.Utc).ToLocalTime(); } }
        public bool HasPb { get { return Pbs != null && Pbs.Count > 0; } }
        /// <summary>bp.sbcB5 state, refreshed on every index publish (not cached: B5 can change without bp.sbc changing).</summary>
        public B5State B5;
        public long B5Ticks;
        bool? _thumb;
        /// <summary>The folder has a thumb.png (checked once per entry; ResetThumb after changing it).</summary>
        public bool HasThumb { get { if (_thumb == null) _thumb = Path != null && Thumbs.Has(Path); return _thumb.Value; } }
        public void ResetThumb() { _thumb = null; }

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

        public BpEntry Clone()
        {
            var c = (BpEntry)MemberwiseClone();
            c.Tags = new List<string>(Tags ?? new List<string>()); c.SidecarScripts = new List<string>(SidecarScripts ?? new List<string>());
            c.Codes = new List<string>(Codes ?? new List<string>());
            return c;
        }

        public string TagsText { get { return Tags == null ? "" : string.Join(", ", Tags); } }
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
        const int FormatVersion = 4; // 2: PBs inside projector projections are included; 3: nested folders, grid hash, HasProgram; 4: block/grid EntityId sketch, projection counts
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
        /// <summary>A refresh threw (raised from a background thread). Done is not raised then.</summary>
        public event Action<Exception> Failed;
        /// <summary>What the running refresh is doing. Read from any thread; ProgressTotal is 0 until the folder scan is finished.</summary>
        public volatile string ProgressPhase = "";
        public int ProgressDone, ProgressTotal, ProgressReused;
        public DateTime ProgressStarted;
        public string LastError { get; private set; }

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
                        {
                            idx._entries = f.Entries.Where(e => e != null && e.Path != null).ToList();
                            foreach (var e in idx._entries) { e.RelPath = LibraryScan.RelPath(root, e.Path); if (e.Codes == null) e.Codes = new List<string>(); if (e.Tags == null) e.Tags = new List<string>(); if (e.SidecarScripts == null) e.SidecarScripts = new List<string>(); }
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Blueprint index cache ignored (" + ex.Message + "); it will be rebuilt"); }
            return idx;
        }

        readonly object _saveGate = new object();
        public void Save()
        {
            lock (_saveGate)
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
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    Log.Error("Blueprint index refresh failed: " + ex);
                    var f = Failed; if (f != null) f(ex);
                }
            });
        }

        /// <summary>Synchronous refresh. Returns what was reused and re-parsed.</summary>
        public IndexStats Refresh()
        {
            lock (_gate) { _refreshing = true; _cts = new CancellationTokenSource(); }
            var ct = _cts.Token;
            var sw = Stopwatch.StartNew();
            var st = new IndexStats();
            LastError = null; ProgressPhase = "Scanning folders"; ProgressDone = 0; ProgressTotal = 0; ProgressReused = 0; ProgressStarted = DateTime.Now;
            try
            {
                if (string.IsNullOrEmpty(Root) || !Directory.Exists(Root)) throw new DirectoryNotFoundException("The blueprints folder does not exist: " + Root);
                var old = new Dictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in _entries) old[e.Path] = e;
                var dirs = LibraryScan.BlueprintDirs(Root);
                var result = new ConcurrentDictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
                var todo = new List<string>();
                foreach (var dir in dirs)
                {
                    FileInfo sbc;
                    try { sbc = new FileInfo(System.IO.Path.Combine(dir, "bp.sbc")); }
                    catch { continue; }
                    BpEntry cached;
                    if (old.TryGetValue(dir, out cached) && cached.SbcTicks == sbc.LastWriteTimeUtc.Ticks && cached.SbcSize == sbc.Length && cached.SigsCurrent)
                    {
                        var e = cached.Clone();
                        e.CreatedTicks = Directory.GetCreationTimeUtc(dir).Ticks;
                        e.FolderBytes = FolderBytes(dir);
                        result[dir] = e; st.Reused++;
                    }
                    else todo.Add(dir);
                }
                st.Total = dirs.Count;
                ProgressTotal = dirs.Count; ProgressReused = st.Reused; ProgressDone = st.Reused; ProgressPhase = todo.Count == 0 ? "Checking folders" : "Reading blueprints";
                // show what we have right away; blueprints still to parse keep their old entry (or are missing until parsed)
                foreach (var dir in todo) { BpEntry o; if (old.TryGetValue(dir, out o)) result[dir] = o; }
                ReadSidecars(result.Values);
                Publish(result);
                // the very biggest files start first so they don't become a long tail, small ones follow so the list fills in quickly, the next-biggest ones go in the middle
                var sized = todo.Select(d => new { d, n = SbcLength(d) }).OrderByDescending(x => x.n).Select(x => x.d).ToList();
                var big1 = sized.Take(8); var big2 = sized.Skip(8).Take(16);
                var rest = sized.Skip(24).Reverse().ToList();
                var order = big1.Concat(rest.Take(300)).Concat(big2).Concat(rest.Skip(300)).ToList();
                int done = 0, errors = 0;
                long lastPublish = Environment.TickCount, lastSave = Environment.TickCount;
                var pubGate = new object();
                try
                {
                    // NoBuffering: one blueprint at a time per thread. The default range partitioner hands out chunks, so the big files that
                    // sit next to each other in 'order' ended up on one thread (a 60 s single-core tail on the real library).
                    Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(order, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = Threads(), CancellationToken = ct }, dir =>
                    {
                        var t0 = Environment.TickCount;
                        var e = Parse(dir);
                        if (Environment.TickCount - t0 > 5000) Log.Info("Slow blueprint (" + ((Environment.TickCount - t0) / 1000) + " s, " + (e.SbcSize >> 20) + " MB): " + dir);
                        if (e.Error != null) Interlocked.Increment(ref errors);
                        result[dir] = e;
                        var n = Interlocked.Increment(ref done);
                        ProgressDone = st.Reused + n;
                        var now = Environment.TickCount;
                        if (now - lastPublish > 700 && Monitor.TryEnter(pubGate))
                        {
                            try
                            {
                                lastPublish = now;
                                Publish(result);
                                // keep what was read so far: closing the window half way loses nothing
                                if (now - lastSave > 20000) { lastSave = now; Save(); }
                            }
                            finally { Monitor.Exit(pubGate); }
                        }
                    });
                }
                catch (OperationCanceledException) { st.Cancelled = true; }
                ProgressPhase = "Reading notes files";
                st.Reparsed = done; st.Errors = errors;
                st.Removed = old.Keys.Count(k => !dirs.Contains(k, StringComparer.OrdinalIgnoreCase));
                ReadSidecars(result.Values);
                Publish(result);
                Save();
            }
            finally
            {
                sw.Stop(); st.Elapsed = sw.Elapsed;
                ProgressPhase = "";
                lock (_gate) { _refreshing = false; _cts = null; }
            }
            LastStats = st;
            Log.Info("Blueprint index: " + st);
            return st;
        }

        /// <summary>Parse threads: BPO_INDEX_THREADS overrides (for tuning), else a few, because the files are big and the disk is shared with the game.</summary>
        static int Threads()
        {
            int n;
            if (int.TryParse(Environment.GetEnvironmentVariable("BPO_INDEX_THREADS"), out n) && n > 0) return Math.Min(n, 32);
            return Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2));
        }

        static long SbcLength(string dir)
        {
            try { return new FileInfo(System.IO.Path.Combine(dir, "bp.sbc")).Length; } catch { return 0; }
        }

        public BpEntry Find(string dirOrName)
        {
            if (string.IsNullOrEmpty(dirOrName)) return null;
            var d = dirOrName.TrimEnd('\\', '/');
            return _entries.FirstOrDefault(e => string.Equals(e.Path, d, StringComparison.OrdinalIgnoreCase))
                ?? _entries.FirstOrDefault(e => string.Equals(e.Name, d, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Re-reads only the sidecars (cheap) after one was edited, then saves the cache.</summary>
        public void UpdateSidecars()
        {
            var list = _entries.Select(e => e.Clone()).ToList();
            foreach (var e in list) e.RelPath = LibraryScan.RelPath(Root, e.Path);
            ReadSidecars(list);
            _entries = list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var u = Updated; if (u != null) u();
            Save();
        }

        /// <summary>Sidecar fields for every entry; family from the sidecar, else from the folder names (strip _2, (3), - Copy, v2 ...).</summary>
        public static void ReadSidecars(IEnumerable<BpEntry> entries)
        {
            var list = entries.ToList();
            foreach (var e in list)
            {
                e.HasSidecar = false; e.SidecarError = null; e.Family = null; e.FamilyFromSidecar = false; e.Canonical = false;
                e.Version = e.Source = e.Notes = null; e.Tags = new List<string>(); e.SidecarScripts = new List<string>(); e.Sidecar = null;
                var p = Sidecar.PathIn(e.Path);
                try
                {
                    if (File.Exists(p))
                    {
                        var json = File.ReadAllText(p);
                        e.HasSidecar = true; e.SidecarMissing = false;
                        if (json != e.SidecarJson) { e.SidecarJson = json; e.SidecarTicks = File.GetLastWriteTimeUtc(p).Ticks; }
                        var sc = Sidecar.Parse(json);
                        e.Sidecar = sc;
                        if (!string.IsNullOrWhiteSpace(sc.Family)) { e.Family = sc.Family.Trim(); e.FamilyFromSidecar = true; }
                        e.Canonical = sc.Canonical; e.Version = sc.Version; e.Source = sc.Source; e.Notes = sc.Notes;
                        e.Tags = new List<string>(sc.Tags); e.SidecarScripts = new List<string>(sc.Scripts);
                    }
                    else if (!string.IsNullOrEmpty(e.SidecarJson)) e.SidecarMissing = true;
                }
                catch (Exception ex) { e.SidecarError = ex.Message; }
            }
            var guessed = FamilyName.Compute(list.Select(e => e.Name));
            var byName = new Dictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in list) byName[e.Name] = e;
            foreach (var e in list.Where(e => e.Family == null))
            {
                string f; f = guessed.TryGetValue(e.Name, out f) ? f : e.Name;
                BpEntry root;
                // the stripped name is a blueprint with its own sidecar family: join that family
                if (byName.TryGetValue(f, out root) && root.FamilyFromSidecar) f = root.Family;
                e.Family = f;
            }
        }

        /// <summary>Forget a missing sidecar (stop offering to restore it).</summary>
        public void ForgetSidecar(string dir)
        {
            var e = Find(dir);
            if (e == null) return;
            e.SidecarJson = null; e.SidecarMissing = false; e.SidecarTicks = 0;
            Save();
        }

        void Publish(ConcurrentDictionary<string, BpEntry> result)
        {
            foreach (var e in result.Values)
            {
                e.RelPath = LibraryScan.RelPath(Root, e.Path);
                DateTime sbc, b5;
                e.B5 = Core.B5.Check(e.Path, out sbc, out b5);
                e.B5Ticks = b5.Ticks;
            }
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
                        var v = new IndexVisitor { E = e };
                        BlueprintWalk.Walk(r, v);
                        e.GridHash = GridHash.Combine(v.GridHashes);
                        int idCount;
                        var sketch = BlockIdSketch.Build(v.Ids, out idCount);
                        e.IdCount = idCount; e.IdSketch = BlockIdSketch.Encode(sketch);
                        e.GridIds = v.GridIds.Count == 0 ? null : string.Join(",", v.GridIds.Distinct().OrderBy(x => x, StringComparer.Ordinal));
                        e.ProjBlocks = v.ProjBlocks; e.NestedProjBlocks = v.NestedProjBlocks; e.NestedProj = v.NestedProjections;
                        foreach (var kv in v.Where) kv.Key.Projection = kv.Value.Label;
                        small = v.Small; large = v.Large;
                    }
                }
                e.GridSize = small && large ? "Mixed" : small ? "Small" : large ? "Large" : "";
                e.SigV = ScriptMatch.Version;
            }
            catch (Exception ex) { e.Error = ex.Message; e.Pbs = new List<BpPb>(); }
            return e;
        }

        class IndexVisitor : BlueprintVisitor
        {
            public BpEntry E;
            public bool Small, Large;
            public List<KeyValuePair<BpPb, GridCtx>> Where = new List<KeyValuePair<BpPb, GridCtx>>();
            // grid hash: one signature list per open grid (projections nest inside their projector's grid)
            readonly Stack<GridHashSig> _open = new Stack<GridHashSig>();
            public readonly List<string> GridHashes = new List<string>();
            // v9: EntityIds (real grids only) and projection statistics
            public readonly List<uint> Ids = new List<uint>();
            public readonly List<string> GridIds = new List<string>();
            public int ProjBlocks, NestedProjBlocks;
            readonly HashSet<Tuple<GridCtx, string>> _nestedProjections = new HashSet<Tuple<GridCtx, string>>();
            public int NestedProjections { get { return _nestedProjections.Count; } }

            static int Depth(GridCtx g) { int d = 0; for (var x = g; x != null; x = x.Parent) if (x.Projected) d++; return d; }
            void CountProjected(GridCtx g) { if (!g.Projected) return; ProjBlocks++; if (Depth(g) >= 2) NestedProjBlocks++; }

            public override void GridStart(GridCtx g)
            {
                if (!g.Projected) E.Grids++;
                // a grid held by a projector that is inside a projection: that projector's projection is a nested one (counted once per projector)
                else if (Depth(g) == 2) _nestedProjections.Add(Tuple.Create(g.Parent, g.Projector));
                _open.Push(new GridHashSig { Projected = g.Projected });
            }
            public override void GridEnd(GridCtx g) { if (_open.Count > 0) GridHashes.Add(_open.Pop().Hash()); }
            public override bool GridField(GridCtx g, XmlReader r)
            {
                if (r.LocalName == "EntityId")
                {
                    var id = r.ReadElementContentAsString().Trim();
                    if (!g.Projected && id.Length > 0 && id != "0") GridIds.Add(id);
                    return true;
                }
                if (r.LocalName != "GridSizeEnum") return false;
                var val = r.ReadElementContentAsString();
                if (_open.Count > 0) _open.Peek().Size = val;
                if (!g.Projected) { if (val == "Small") Small = true; else if (val == "Large") Large = true; }
                return true;
            }
            public override void ProjectorBlock(GridCtx g, string t, string st, string n, int x, int y, int z)
            {
                if (!g.Projected) E.Blocks++; else CountProjected(g);
                if (_open.Count > 0) _open.Peek().Blocks.Add(GridHash.Signature(t, st, x + "," + y + "," + z, null, null, null));
            }
            public override void Block(GridCtx g, XmlReader r, string type)
            {
                if (!g.Projected) E.Blocks++; else CountProjected(g);
                bool isPb = type == "MyObjectBuilder_MyProgrammableBlock" || type.EndsWith(":MyObjectBuilder_MyProgrammableBlock");
                var f = r.IsEmptyElement ? new BlockFields() : ReadBlock(r, isPb);
                if (r.IsEmptyElement) r.Read();
                if (_open.Count > 0) _open.Peek().Blocks.Add(GridHash.Signature(type, f.Subtype, f.Min, f.Orientation, f.Color, f.Skin));
                if (!g.Projected && !string.IsNullOrEmpty(f.EntityId) && f.EntityId != "0") Ids.Add(BlockIdSketch.HashId(f.EntityId));
                if (isPb)
                {
                    var pb = MakePb(f);
                    E.Pbs.Add(pb);
                    if (g.Projected) Where.Add(new KeyValuePair<BpPb, GridCtx>(pb, g));
                }
            }
        }

        class GridHashSig
        {
            public bool Projected;
            public string Size = "";
            public List<string> Blocks = new List<string>();
            public string Hash() { return GridHash.OfGrid(Size, Projected, Blocks); }
        }

        internal class BlockFields
        {
            public string Subtype, Min, Orientation, Color, Skin;
            public string Name, Program, EntityId;
            public int Number;
        }

        /// <summary>Reads the fields the index and the grid hash need from one block element. Names and owners are not read; the EntityId is (v9 near-duplicate sketch, PB links).</summary>
        internal static BlockFields ReadBlock(XmlReader r, bool isPb)
        {
            var f = new BlockFields();
            using (var sub = r.ReadSubtree())
            {
                sub.Read();
                int d = sub.Depth;
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == d + 1)
                    {
                        switch (sub.LocalName)
                        {
                            case "SubtypeName": f.Subtype = sub.ReadElementContentAsString(); continue;
                            case "Min": f.Min = sub.GetAttribute("x") + "," + sub.GetAttribute("y") + "," + sub.GetAttribute("z"); sub.Skip(); continue;
                            case "BlockOrientation": f.Orientation = sub.GetAttribute("Forward") + "/" + sub.GetAttribute("Up"); sub.Skip(); continue;
                            case "ColorMaskHSV": f.Color = sub.GetAttribute("x") + "," + sub.GetAttribute("y") + "," + sub.GetAttribute("z"); sub.Skip(); continue;
                            case "SkinSubtypeId": f.Skin = sub.ReadElementContentAsString(); continue;
                            case "EntityId": f.EntityId = sub.ReadElementContentAsString().Trim(); continue;
                        }
                        if (isPb)
                        {
                            if (sub.LocalName == "CustomName") { f.Name = sub.ReadElementContentAsString(); continue; }
                            if (sub.LocalName == "Program") { f.Program = sub.ReadElementContentAsString(); continue; }
                            if (sub.LocalName == "NumberInGrid") { int.TryParse(sub.ReadElementContentAsString(), out f.Number); continue; }
                        }
                        sub.Skip(); continue;
                    }
                    sub.Read();
                }
            }
            return f;
        }

        internal static BpPb MakePb(BlockFields f)
        {
            var pb = new BpPb { Name = string.IsNullOrEmpty(f.Name) ? "Programmable Block" + (f.Number > 1 ? " " + f.Number : "") : f.Name, EntityId = string.IsNullOrEmpty(f.EntityId) ? null : f.EntityId, Pos = f.Min };
            var prog = f.Program;
            if (!string.IsNullOrEmpty(prog))
            {
                pb.HasProgram = prog.Trim().Length > 0;
                int i = prog.IndexOf('\n');
                var first = (i < 0 ? prog : prog.Substring(0, i)).TrimEnd('\r');
                var m = PbBlock.StampRx.Match(first);
                if (m.Success) { pb.Code = m.Groups["code"].Value.ToUpperInvariant(); pb.Sha = m.Groups["sha"].Value; }
                if (pb.HasProgram)
                {
                    var sig = ScriptMatch.Compute(prog);
                    pb.ProgHash = sig.Hash; pb.ProgSig = sig.Encode(); pb.ProgChars = sig.Chars;
                }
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
