using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Watches the MDK deploy folder. When a known script.cs settles, pushes it to every TEST-&lt;code&gt;-* blueprint that has a tagged block.</summary>
    public class DeployWatcher : IDisposable
    {
        readonly AppSettings S;
        readonly Pusher P;
        readonly List<FileSystemWatcher> _ws = new List<FileSystemWatcher>();
        readonly Dictionary<string, Timer> _timers = new Dictionary<string, Timer>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _lastHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>None or Manifest. The watcher never wipes everything unattended.</summary>
        public CustomDataMode CustomData = CustomDataMode.None;
        public bool Running { get { return _ws.Count > 0; } }
        /// <summary>Raised after an automatic push (code, results).</summary>
        public event Action<string, List<PushResult>> Pushed;

        public DeployWatcher(AppSettings s, Pusher p) { S = s; P = p; }

        public void Start()
        {
            if (_ws.Count > 0) return;
            var root = AppSettings.Expand(S.IngameScriptsDir);
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Deploy folder not found: " + root);
            AddWatcher(root, "script.cs", true);
            // projects whose manifest deploys somewhere outside the usual folder
            foreach (var p in S.Projects)
            {
                var dir = Path.GetDirectoryName(p.DeployPath);
                if (dir == null || !Directory.Exists(dir)) continue;
                if (Path.GetFullPath(dir).StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                AddWatcher(dir, Path.GetFileName(p.DeployPath), false);
            }
            Log.Info("Watcher on: " + root + " (" + (S.Projects.Count == 0 ? "no projects open" : string.Join(", ", S.Projects.Select(x => x.Code))) + (S.Groups.Count > 0 ? "; groups " + string.Join(", ", S.Groups.Select(g => g.CodeU)) : "") + "; Custom Data: " + CustomData.ToString().ToLowerInvariant() + ")");
        }

        void AddWatcher(string dir, string filter, bool sub)
        {
            var w = new FileSystemWatcher(dir, filter)
            {
                IncludeSubdirectories = sub,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
            w.Changed += OnEvent;
            w.Created += OnEvent;
            w.Renamed += (s, e) => OnEvent(s, e);
            w.Error += (s, e) => Log.Error("Watcher error: " + e.GetException().Message);
            w.EnableRaisingEvents = true;
            _ws.Add(w);
        }

        public void Stop()
        {
            if (_ws.Count == 0) return;
            foreach (var w in _ws) { w.EnableRaisingEvents = false; w.Dispose(); }
            _ws.Clear();
            lock (_timers) { foreach (var t in _timers.Values) t.Dispose(); _timers.Clear(); }
            Log.Info("Watcher off");
        }

        public void Dispose() { Stop(); }

        Project Map(string path)
        {
            string full;
            try { full = Path.GetFullPath(path); } catch { return null; }
            return S.Projects.FirstOrDefault(x => string.Equals(Path.GetFullPath(x.DeployPath), full, StringComparison.OrdinalIgnoreCase));
        }

        void OnEvent(object sender, FileSystemEventArgs e)
        {
            var def = Map(e.FullPath);
            if (def == null) return;
            lock (_timers)
            {
                if (_ws.Count == 0) return;
                Timer t;
                if (!_timers.TryGetValue(def.Code, out t))
                {
                    t = new Timer(_ => Fire(def), null, Timeout.Infinite, Timeout.Infinite);
                    _timers[def.Code] = t;
                }
                t.Change(Math.Max(200, S.StableMs), Timeout.Infinite); // restart the quiet period
            }
        }

        void Reschedule(Project def)
        {
            lock (_timers) { Timer t; if (_ws.Count > 0 && _timers.TryGetValue(def.Code, out t)) t.Change(Math.Max(200, S.StableMs), Timeout.Infinite); }
        }

        void Fire(Project def)
        {
            try
            {
                var path = def.DeployPath;
                if (!File.Exists(path)) return;
                byte[] bytes;
                try
                {
                    // fails while MDK still has the file open for writing
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        bytes = new byte[fs.Length];
                        int read = 0;
                        while (read < bytes.Length) { int n = fs.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                    }
                }
                catch (IOException) { Reschedule(def); return; }

                string hash;
                using (var sha = SHA1.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes));
                string last;
                if (_lastHash.TryGetValue(def.Code, out last) && last == hash) return; // same deploy reported twice
                _lastHash[def.Code] = hash;

                Log.Info("MDK deploy detected: " + Path.GetFileName(Path.GetDirectoryName(path)) + "\\script.cs (" + bytes.Length.ToString("N0") + " bytes)");
                var cd = CustomData == CustomDataMode.WipeAll ? CustomDataMode.Manifest : CustomData;
                var res = P.Push(new PushOptions { Code = def.Code, CustomData = cd, Unattended = true }, new UnattendedDecider());
                // groups this script belongs to: push it into their TEST-<group>-* blueprints too (only into PBs tagged for it)
                var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in S.GroupsWith(def.Code))
                {
                    // the script's own TEST-<code>-* blueprints were pushed above; here: the group's and the other members' ones,
                    // only where a PB carries this script's tag (others are skipped quietly)
                    var own = P.TestBlueprintDirs(def.Code);
                    var dirs = P.GroupBlueprintDirs(g).Where(x => !own.Contains(x, StringComparer.OrdinalIgnoreCase) && !done.Contains(x)).ToList();
                    if (dirs.Count == 0) continue;
                    var ps = P.Prepare(def.Code);
                    foreach (var dir in dirs)
                    {
                        done.Add(dir);
                        res.AddRange(P.PushGroupInto(dir, new List<PreparedScript> { ps }, new PushOptions { Code = def.Code, CustomData = cd, Unattended = true }, new UnattendedDecider(), quietUntagged: true));
                    }
                }
                var h = Pushed;
                if (h != null) h(def.Code, res);
            }
            catch (Exception ex) { Log.Error("Watcher push for " + def.Code + " failed: " + ex.Message); }
        }
    }
}
