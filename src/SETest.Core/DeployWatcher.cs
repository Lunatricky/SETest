using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace SETest.Core
{
    /// <summary>Watches the MDK deploy folder. When a known script.cs settles, pushes it to every TEST-&lt;code&gt;-* blueprint that has a tagged block.</summary>
    public class DeployWatcher : IDisposable
    {
        readonly AppSettings S;
        readonly Pusher P;
        FileSystemWatcher _w;
        readonly Dictionary<string, Timer> _timers = new Dictionary<string, Timer>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _lastHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public CustomDataMode CustomData = CustomDataMode.None;
        public bool Running { get { return _w != null; } }
        /// <summary>Raised after an automatic push (code, results).</summary>
        public event Action<string, List<PushResult>> Pushed;

        public DeployWatcher(AppSettings s, Pusher p) { S = s; P = p; }

        public void Start()
        {
            if (_w != null) return;
            var root = AppSettings.Expand(S.IngameScriptsDir);
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Deploy folder not found: " + root);
            _w = new FileSystemWatcher(root, "script.cs")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
            _w.Changed += OnEvent;
            _w.Created += OnEvent;
            _w.Renamed += (s, e) => OnEvent(s, e);
            _w.Error += (s, e) => Log.Error("Watcher error: " + e.GetException().Message);
            _w.EnableRaisingEvents = true;
            Log.Info("Watcher on: " + root + " (" + string.Join(", ", S.Scripts.Select(x => x.Code)) + "; Custom Data: " + CustomData.ToString().ToLowerInvariant() + ")");
        }

        public void Stop()
        {
            if (_w == null) return;
            _w.EnableRaisingEvents = false;
            _w.Dispose();
            _w = null;
            lock (_timers) { foreach (var t in _timers.Values) t.Dispose(); _timers.Clear(); }
            Log.Info("Watcher off");
        }

        public void Dispose() { Stop(); }

        ScriptDef Map(string path)
        {
            string full;
            try { full = Path.GetFullPath(path); } catch { return null; }
            return S.Scripts.FirstOrDefault(x => !string.IsNullOrEmpty(x.Deploy) && string.Equals(Path.GetFullPath(x.DeployPath), full, StringComparison.OrdinalIgnoreCase));
        }

        void OnEvent(object sender, FileSystemEventArgs e)
        {
            var def = Map(e.FullPath);
            if (def == null) return;
            lock (_timers)
            {
                if (_w == null) return;
                Timer t;
                if (!_timers.TryGetValue(def.Code, out t))
                {
                    t = new Timer(_ => Fire(def), null, Timeout.Infinite, Timeout.Infinite);
                    _timers[def.Code] = t;
                }
                t.Change(Math.Max(200, S.StableMs), Timeout.Infinite); // restart the quiet period
            }
        }

        void Reschedule(ScriptDef def)
        {
            lock (_timers) { Timer t; if (_w != null && _timers.TryGetValue(def.Code, out t)) t.Change(Math.Max(200, S.StableMs), Timeout.Infinite); }
        }

        void Fire(ScriptDef def)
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
                var res = P.Push(new PushOptions { Code = def.Code, CustomData = CustomData, Unattended = true }, new UnattendedDecider());
                var h = Pushed;
                if (h != null) h(def.Code, res);
            }
            catch (Exception ex) { Log.Error("Watcher push for " + def.Code + " failed: " + ex.Message); }
        }
    }
}
