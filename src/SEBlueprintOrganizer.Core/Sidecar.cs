using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v7: a programmable block that the user confirmed runs a Steam Workshop script. The app's own index for workshop scripts: no visible
    /// tag in the PB name, no Custom Data change. The PB is found again by EntityId, else by name + position (+ projection).
    /// </summary>
    [DataContract]
    public class WorkshopLink
    {
        [DataMember(Name = "workshopId", Order = 1)] public string WorkshopId;
        [DataMember(Name = "title", Order = 2, EmitDefaultValue = false)] public string Title;
        /// <summary>ScriptMatch.ExactHash of the program in the PB when it was linked or last written by the app (stamp line and whitespace ignored).</summary>
        [DataMember(Name = "hash", Order = 3, EmitDefaultValue = false)] public string Hash;
        /// <summary>ISO 8601 UTC.</summary>
        [DataMember(Name = "linkedAt", Order = 4, EmitDefaultValue = false)] public string LinkedAt;
        /// <summary>"updated" (the app wrote Script.cs into the PB) or "marked" (link only).</summary>
        [DataMember(Name = "how", Order = 5, EmitDefaultValue = false)] public string How;

        // ---- which PB
        [DataMember(Name = "entityId", Order = 6, EmitDefaultValue = false)] public string EntityId;
        /// <summary>PB name as shown (custom name, or the default "Programmable Block").</summary>
        [DataMember(Name = "name", Order = 7, EmitDefaultValue = false)] public string Name;
        /// <summary>Block position in its grid: Min x,y,z.</summary>
        [DataMember(Name = "pos", Order = 8, EmitDefaultValue = false)] public string Pos;
        /// <summary>Set for a PB inside a projection: 'Projector "X" &gt; grid Y'.</summary>
        [DataMember(Name = "projection", Order = 9, EmitDefaultValue = false)] public string Projection;
        /// <summary>#N of the PB when it was linked (document order, projections included); a hint used last.</summary>
        [DataMember(Name = "pb", Order = 10)] public int Pb;

        public string PbText { get { return "#" + Pb + " " + (Name ?? ""); } }
    }

    /// <summary>What was last pushed into a blueprint for one script code.</summary>
    [DataContract]
    public class LastPush
    {
        [DataMember(Name = "sha", Order = 1)] public string Sha;
        [DataMember(Name = "branch", Order = 2)] public string Branch;
        [DataMember(Name = "dirty", Order = 3)] public bool Dirty;
        /// <summary>ISO 8601 UTC, e.g. 2026-12-06T21:10:05Z.</summary>
        [DataMember(Name = "pushedAt", Order = 4)] public string PushedAt;
        /// <summary>true / false after a test in game, null = not tested yet. A new push resets it to null.</summary>
        [DataMember(Name = "tested", Order = 5)] public bool? Tested;
        /// <summary>Owned Custom Data sections this push created from scratch (a fresh install). Static test checks INI defaults only for these.</summary>
        [DataMember(Name = "freshSections", Order = 6, EmitDefaultValue = false)] public List<string> FreshSections;

        public DateTime? PushedAtLocal
        {
            get
            {
                DateTime t;
                return DateTime.TryParse(PushedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? (DateTime?)t.ToLocalTime() : null;
            }
        }
        public string TestedText { get { return Tested == null ? "null" : Tested.Value ? "true" : "false"; } }
    }

    /// <summary>
    /// setest-bp.json next to bp.sbc: identity and bookkeeping for a blueprint that the game ignores.
    /// (setest.json is the project manifest in a script repo; this is a different file.)
    /// </summary>
    [DataContract]
    public class Sidecar
    {
        public const string FileName = "setest-bp.json";

        [DataMember(Name = "family", Order = 1)] public string Family;
        [DataMember(Name = "version", Order = 2)] public string Version;
        [DataMember(Name = "canonical", Order = 3)] public bool Canonical;
        [DataMember(Name = "scripts", Order = 4)] public List<string> Scripts;
        [DataMember(Name = "tags", Order = 5)] public List<string> Tags;
        [DataMember(Name = "notes", Order = 6)] public string Notes;
        /// <summary>ISO 8601 UTC.</summary>
        [DataMember(Name = "created", Order = 7)] public string Created;
        /// <summary>Blueprint this one was copied from: folder path relative to local with '/' (older sidecars: just the folder name), or null.</summary>
        [DataMember(Name = "source", Order = 8)] public string Source;
        [DataMember(Name = "lastPushed", Order = 9)] public Dictionary<string, LastPush> LastPushed;
        /// <summary>v7: workshop scripts confirmed for PBs of this blueprint (one link per PB).</summary>
        [DataMember(Name = "workshopLinks", Order = 10, EmitDefaultValue = false)] public List<WorkshopLink> WorkshopLinks;

        public Sidecar() { Fix(); }

        [OnDeserialized] void OnDeserialized(StreamingContext c) { Fix(); }

        void Fix()
        {
            if (Scripts == null) Scripts = new List<string>();
            if (Tags == null) Tags = new List<string>();
            if (LastPushed == null) LastPushed = new Dictionary<string, LastPush>(StringComparer.OrdinalIgnoreCase);
            else if (!(LastPushed.Comparer is StringComparer))
            {
                var d = new Dictionary<string, LastPush>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in LastPushed) if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null) d[kv.Key.Trim().ToUpperInvariant()] = kv.Value;
                LastPushed = d;
            }
            Scripts = Scripts.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().ToUpperInvariant()).Distinct().ToList();
            Tags = Tags.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static DataContractJsonSerializer Ser()
        {
            return new DataContractJsonSerializer(typeof(Sidecar), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
        }

        public static string PathIn(string dir) { return System.IO.Path.Combine(dir.TrimEnd('\\', '/'), FileName); }
        public static bool Exists(string dir) { return File.Exists(PathIn(dir)); }

        public static Sidecar Parse(string json)
        {
            using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json)))
                return (Sidecar)Ser().ReadObject(ms);
        }

        /// <summary>The sidecar in a blueprint folder, or null if there is none. Throws if it exists but is not valid JSON.</summary>
        public static Sidecar Load(string dir)
        {
            var p = PathIn(dir);
            if (!File.Exists(p)) return null;
            return Parse(File.ReadAllText(p));
        }

        public static Sidecar TryLoad(string dir, out string error)
        {
            error = null;
            try { return Load(dir); }
            catch (Exception ex) { error = Path.GetFileName(dir) + "\\" + FileName + ": " + ex.Message; return null; }
        }

        public string ToJson()
        {
            Fix();
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    Ser().WriteObject(w, this);
                return Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/") + Environment.NewLine;
            }
        }

        /// <summary>
        /// Writes the sidecar through a temp file. If a different sidecar is already there and backupRoot is given,
        /// the old file is copied to backupRoot\&lt;blueprint&gt;\setest-bp-&lt;time&gt;.json first. Returns the backup path or null.
        /// </summary>
        public string Save(string dir, string backupRoot)
        {
            var p = PathIn(dir);
            var json = ToJson();
            string backup = null;
            if (File.Exists(p))
            {
                var old = File.ReadAllText(p);
                if (old == json) return null;
                if (!string.IsNullOrEmpty(backupRoot)) backup = BackupFile(p, Path.GetFileName(dir.TrimEnd('\\', '/')), backupRoot);
            }
            var tmp = p + ".setest-tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(p)) File.Delete(p);
            File.Move(tmp, p);
            return backup;
        }

        public static string BackupFile(string sidecarPath, string blueprintName, string backupRoot)
        {
            var root = Path.Combine(backupRoot, blueprintName);
            Directory.CreateDirectory(root);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dest = Path.Combine(root, "setest-bp-" + stamp + ".json");
            for (int i = 2; File.Exists(dest); i++) dest = Path.Combine(root, "setest-bp-" + stamp + "-" + i + ".json");
            File.Copy(sidecarPath, dest);
            return dest;
        }

        /// <summary>Newest sidecar copy in the backups of this blueprint (sidecar backups and push backups), or null.</summary>
        public static string NewestBackup(string backupRoot, string blueprintName)
        {
            var root = Path.Combine(backupRoot ?? "", blueprintName ?? "");
            if (!Directory.Exists(root)) return null;
            var files = new List<FileInfo>();
            try
            {
                files.AddRange(new DirectoryInfo(root).GetFiles("setest-bp-*.json"));
                foreach (var d in new DirectoryInfo(root).GetDirectories())
                {
                    var f = new FileInfo(Path.Combine(d.FullName, FileName));
                    if (f.Exists) files.Add(f);
                }
            }
            catch { return null; }
            var best = files.OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            return best == null ? null : best.FullName;
        }

        public static string NowIso() { return DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); }

        /// <summary>"2026-12-06-a": the date plus a letter so two versions made on one day still sort.</summary>
        public static string NewVersion(IEnumerable<string> taken = null)
        {
            var day = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var set = new HashSet<string>(taken ?? new string[0], StringComparer.OrdinalIgnoreCase);
            for (char c = 'a'; c <= 'z'; c++) { var v = day + "-" + c; if (!set.Contains(v)) return v; }
            return day + "-" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);
        }

        public static Sidecar New(string blueprintName, string family, IEnumerable<string> scripts, string source)
        {
            return new Sidecar
            {
                Family = string.IsNullOrWhiteSpace(family) ? FamilyName.Guess(blueprintName) : family.Trim(),
                Version = NewVersion(),
                Scripts = (scripts ?? new string[0]).ToList(),
                Created = NowIso(),
                Source = source,
            };
        }

        public void AddScript(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length > 0 && !Scripts.Contains(code)) Scripts.Add(code);
        }

        public bool AddTag(string tag)
        {
            tag = (tag ?? "").Trim();
            if (tag.Length == 0 || Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))) return false;
            Tags.Add(tag); return true;
        }

        public bool RemoveTag(string tag) { return Tags.RemoveAll(t => string.Equals(t, (tag ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) > 0; }

        public void RecordPush(string code, GitState g)
        {
            code = code.Trim().ToUpperInvariant();
            AddScript(code);
            LastPushed[code] = new LastPush { Sha = g.Sha, Branch = g.Branch, Dirty = g.Dirty, PushedAt = NowIso(), Tested = null };
        }
    }

    /// <summary>Family names for blueprints that have no sidecar: strip version suffixes like _2, " (3)", " - Copy", -v2.</summary>
    public static class FamilyName
    {
        static readonly Regex[] Suffixes =
        {
            new Regex(@"^(?<b>.+?)_\d+$"),
            new Regex(@"^(?<b>.+?)\s*\(\d+\)$"),
            new Regex(@"^(?<b>.+?)\s*-\s*Copy(\s*\(\d+\))?$", RegexOptions.IgnoreCase),
            new Regex(@"^(?<b>.+?)[ _-]v\d+$", RegexOptions.IgnoreCase),
        };

        /// <summary>Removes one version suffix, or returns the name unchanged.</summary>
        public static string StripOnce(string name)
        {
            name = (name ?? "").Trim();
            foreach (var rx in Suffixes)
            {
                var m = rx.Match(name);
                if (m.Success && m.Groups["b"].Value.Trim().Length > 0) return m.Groups["b"].Value.Trim();
            }
            return name;
        }

        /// <summary>Family of a single name without knowing the others: one suffix stripped.</summary>
        public static string Guess(string name) { return StripOnce(name); }

        /// <summary>
        /// Family for every name, using the whole list: a suffix is stripped while the shorter name is itself a blueprint
        /// or is shared by another blueprint (IFV_4_2 -> IFV_4 because IFV_4 exists; Nau_5, Nau_6 -> Nau).
        /// </summary>
        public static Dictionary<string, string> Compute(IEnumerable<string> names)
        {
            var all = names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var exists = new HashSet<string>(all, StringComparer.OrdinalIgnoreCase);
            var stripCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in all)
            {
                var t = StripOnce(n);
                if (!string.Equals(t, n, StringComparison.OrdinalIgnoreCase)) { int c; stripCount.TryGetValue(t, out c); stripCount[t] = c + 1; }
            }
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in all)
            {
                var s = n;
                for (int guard = 0; guard < 8; guard++)
                {
                    var t = StripOnce(s);
                    if (string.Equals(t, s, StringComparison.OrdinalIgnoreCase)) break;
                    int c; stripCount.TryGetValue(t, out c);
                    if (exists.Contains(t) || c >= 2) s = t; else break;
                }
                res[n] = s;
            }
            return res;
        }
    }
}
