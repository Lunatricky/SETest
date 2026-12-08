using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>A Steam Workshop ingame script the player is subscribed to (read-only: the app never writes in Steam folders).</summary>
    public class WorkshopScript
    {
        public string Id;
        public string Title;
        /// <summary>Where the title came from: steam (cached from the Steam web API), header (first comment of Script.cs) or id.</summary>
        public string TitleSource;
        /// <summary>The item folder (steamapps\workshop\content\244850\&lt;id&gt;).</summary>
        public string Folder;
        /// <summary>Script.cs, or the *_legacy.bin zip that holds it.</summary>
        public string Path;
        /// <summary>Script.cs inside a *_legacy.bin zip (older workshop items).</summary>
        public bool InZip;
        /// <summary>Listed in the library's appworkshop_244850.acf (WorkshopItemsInstalled).</summary>
        public bool Subscribed;
        public DateTime Updated;
        public long Bytes;
        public string Library;

        /// <summary>Script.cs text with line ends normalised to \n (what the game puts in the PB).</summary>
        public string ReadText()
        {
            string t;
            if (!InZip) t = File.ReadAllText(Path);
            else
                using (var z = ZipFile.OpenRead(Path))
                {
                    var e = z.Entries.FirstOrDefault(x => string.Equals(x.Name, "Script.cs", StringComparison.OrdinalIgnoreCase));
                    if (e == null) throw new FileNotFoundException("no Script.cs in " + Path);
                    using (var r = new StreamReader(e.Open(), Encoding.UTF8, true)) t = r.ReadToEnd();
                }
            return t.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        public string Key { get { return "WS:" + Id; } }
        public override string ToString() { return Title + " (" + Id + ")"; }
    }

    public class WorkshopScan
    {
        public List<WorkshopScript> Scripts = new List<WorkshopScript>();
        /// <summary>Steam library folders found in libraryfolders.vdf, and whether each lists Space Engineers (244850).</summary>
        public List<KeyValuePair<string, bool>> Libraries = new List<KeyValuePair<string, bool>>();
        public List<string> ContentDirs = new List<string>();
        public int Items, NotSubscribed;
        public string SteamPath, Note;
        public string Summary
        {
            get
            {
                return Plural.N(Scripts.Count, "workshop script") + " from " + Plural.N(Items, "Space Engineers workshop item") + " in " + (ContentDirs.Count == 0 ? "(no workshop folder found)" : string.Join("; ", ContentDirs))
                       + (NotSubscribed > 0 ? "; " + Plural.N(NotSubscribed, "script folder") + " not in the subscription list skipped" : "") + (Note != null ? "; " + Note : "");
            }
        }
    }

    /// <summary>
    /// Finds the workshop scripts the player is subscribed to:
    /// Steam (HKCU\Software\Valve\Steam SteamPath, else Program Files (x86)\Steam) > steamapps\libraryfolders.vdf > the libraries that list
    /// app 244850 > steamapps\workshop\content\244850\&lt;id&gt;\Script.cs (or Script.cs inside an older &lt;n&gt;_legacy.bin zip).
    /// An item counts as subscribed when that library's appworkshop_244850.acf lists it. Mods and blueprints (no Script.cs) are skipped.
    /// Titles: cached Steam titles (workshop-titles.json, filled by "Get titles from Steam"), else the first comment line of Script.cs, else the id.
    /// </summary>
    public static class WorkshopScripts
    {
        public const string AppId = "244850";

        public static string SteamPath()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    var p = k == null ? null : k.GetValue("SteamPath") as string;
                    if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return System.IO.Path.GetFullPath(p.Replace('/', '\\'));
                }
            }
            catch { }
            var pf = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            return Directory.Exists(pf) ? pf : null;
        }

        // ---------- VDF (Valve KeyValues text) ----------

        public class Vdf
        {
            public string Value;
            public List<KeyValuePair<string, Vdf>> Children = new List<KeyValuePair<string, Vdf>>();
            public Vdf this[string key] { get { return Children.Where(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Select(c => c.Value).FirstOrDefault(); } }
        }

        public static Vdf ParseVdf(string text)
        {
            var toks = new List<string>(); var isStr = new List<bool>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
                if (c == '{' || c == '}') { toks.Add(c.ToString()); isStr.Add(false); i++; continue; }
                var sb = new StringBuilder();
                if (c == '"')
                {
                    i++;
                    while (i < text.Length && text[i] != '"') { if (text[i] == '\\' && i + 1 < text.Length) { i++; sb.Append(text[i] == 'n' ? '\n' : text[i] == 't' ? '\t' : text[i]); } else sb.Append(text[i]); i++; }
                    i++;
                }
                else while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '{' && text[i] != '}') sb.Append(text[i++]);
                toks.Add(sb.ToString()); isStr.Add(true);
            }
            int pos = 0;
            var root = new Vdf();
            ParseBlock(toks, isStr, ref pos, root);
            return root;
        }

        static void ParseBlock(List<string> t, List<bool> s, ref int pos, Vdf into)
        {
            while (pos < t.Count)
            {
                if (!s[pos] && t[pos] == "}") { pos++; return; }
                var key = t[pos++];
                if (pos >= t.Count) return;
                if (!s[pos] && t[pos] == "{") { pos++; var child = new Vdf(); ParseBlock(t, s, ref pos, child); into.Children.Add(new KeyValuePair<string, Vdf>(key, child)); }
                else into.Children.Add(new KeyValuePair<string, Vdf>(key, new Vdf { Value = t[pos++] }));
            }
        }

        /// <summary>Library folders from libraryfolders.vdf (path, lists app 244850). The Steam folder itself is always included.</summary>
        public static List<KeyValuePair<string, bool>> Libraries(string steam)
        {
            var res = new List<KeyValuePair<string, bool>>();
            if (steam == null) return res;
            var vdf = System.IO.Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    var root = ParseVdf(File.ReadAllText(vdf));
                    var lf = root["libraryfolders"] ?? root["LibraryFolders"];
                    if (lf != null)
                        foreach (var kv in lf.Children)
                        {
                            // new format: "0" { "path" "..." "apps" { "244850" "..." } }; old format: "1" "D:\\Games\\Steam"
                            var path = kv.Value.Value ?? (kv.Value["path"] == null ? null : kv.Value["path"].Value);
                            if (string.IsNullOrEmpty(path)) continue;
                            var apps = kv.Value["apps"];
                            bool hasSe = apps != null && apps[AppId] != null;
                            res.Add(new KeyValuePair<string, bool>(System.IO.Path.GetFullPath(path), hasSe));
                        }
                }
                catch (Exception ex) { Log.Warn("Could not read " + vdf + ": " + ex.Message); }
            }
            if (!res.Any(r => string.Equals(r.Key.TrimEnd('\\'), steam.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                res.Insert(0, new KeyValuePair<string, bool>(steam, false));
            return res;
        }

        /// <summary>Item ids in appworkshop_244850.acf (WorkshopItemsInstalled, plus WorkshopItemDetails), or null when there is no acf.</summary>
        public static HashSet<string> SubscribedIds(string library)
        {
            var acf = System.IO.Path.Combine(library, "steamapps", "workshop", "appworkshop_" + AppId + ".acf");
            if (!File.Exists(acf)) return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                var root = ParseVdf(File.ReadAllText(acf))["AppWorkshop"];
                foreach (var sec in new[] { "WorkshopItemsInstalled", "WorkshopItemDetails" })
                {
                    var s = root == null ? null : root[sec];
                    if (s != null) foreach (var kv in s.Children) ids.Add(kv.Key);
                }
            }
            catch (Exception ex) { Log.Warn("Could not read " + acf + ": " + ex.Message); return null; }
            return ids;
        }

        /// <summary>Scans the Steam libraries (or the given content folders, for tests) for subscribed workshop scripts.</summary>
        public static WorkshopScan Scan(string steamPath = null, IEnumerable<string> contentDirs = null, string titlesPath = null)
        {
            var scan = new WorkshopScan();
            var dirs = new List<KeyValuePair<string, HashSet<string>>>();
            if (contentDirs != null)
            {
                foreach (var d in contentDirs) if (Directory.Exists(d)) dirs.Add(new KeyValuePair<string, HashSet<string>>(d, SubscribedIds(LibraryOfContent(d))));
            }
            else
            {
                var steam = steamPath ?? SteamPath();
                scan.SteamPath = steam;
                if (steam == null) { scan.Note = "Steam not found"; return scan; }
                scan.Libraries = Libraries(steam);
                // the libraries that list Space Engineers; other libraries can hold a stale copy from an old install
                var libs = scan.Libraries.Where(l => l.Value).Select(l => l.Key).ToList();
                if (libs.Count == 0) libs = scan.Libraries.Select(l => l.Key).ToList();
                foreach (var lib in libs)
                {
                    var c = System.IO.Path.Combine(lib, "steamapps", "workshop", "content", AppId);
                    if (Directory.Exists(c)) dirs.Add(new KeyValuePair<string, HashSet<string>>(c, SubscribedIds(lib)));
                }
            }
            var titles = LoadTitles(titlesPath);
            var seen = new HashSet<string>();
            foreach (var kv in dirs)
            {
                scan.ContentDirs.Add(kv.Key);
                foreach (var item in Directory.EnumerateDirectories(kv.Key))
                {
                    var id = System.IO.Path.GetFileName(item);
                    if (!id.All(char.IsDigit) || seen.Contains(id)) continue;
                    scan.Items++;
                    var ws = Probe(item);
                    if (ws == null) continue;
                    ws.Subscribed = kv.Value == null || kv.Value.Contains(id);
                    if (!ws.Subscribed) { scan.NotSubscribed++; continue; }
                    seen.Add(id);
                    ws.Library = kv.Key;
                    string t;
                    if (titles.TryGetValue(id, out t) && !string.IsNullOrWhiteSpace(t)) { ws.Title = t; ws.TitleSource = "steam"; }
                    else
                    {
                        try { t = HeaderTitle(ws.ReadText()); } catch { t = null; }
                        ws.Title = t ?? ("Workshop " + id); ws.TitleSource = t == null ? "id" : "header";
                    }
                    scan.Scripts.Add(ws);
                }
            }
            scan.Scripts = scan.Scripts.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
            return scan;
        }

        static string LibraryOfContent(string contentDir)
        {
            // <lib>\steamapps\workshop\content\244850 -> <lib>
            var d = new DirectoryInfo(contentDir);
            for (int i = 0; i < 4 && d != null; i++) d = d.Parent;
            return d == null ? contentDir : d.FullName;
        }

        /// <summary>A workshop item folder that holds a script: Script.cs, or a *_legacy.bin zip with Script.cs. Null otherwise.</summary>
        public static WorkshopScript Probe(string item)
        {
            var id = System.IO.Path.GetFileName(item);
            var cs = System.IO.Path.Combine(item, "Script.cs");
            if (File.Exists(cs))
            {
                var fi = new FileInfo(cs);
                return new WorkshopScript { Id = id, Folder = item, Path = cs, Updated = fi.LastWriteTime, Bytes = fi.Length };
            }
            foreach (var bin in Directory.EnumerateFiles(item, "*_legacy.bin"))
            {
                try
                {
                    using (var z = ZipFile.OpenRead(bin))
                    {
                        var e = z.Entries.FirstOrDefault(x => string.Equals(x.Name, "Script.cs", StringComparison.OrdinalIgnoreCase));
                        if (e == null) continue;
                        return new WorkshopScript { Id = id, Folder = item, Path = bin, InZip = true, Updated = new FileInfo(bin).LastWriteTime, Bytes = e.Length };
                    }
                }
                catch { }
            }
            return null;
        }

        static readonly Regex Skip = new Regex(@"^(author|by|version|v\d|description|created|updated|last|copyright|license|changelog|todo|note|instructions?|readme|r e a d m e|usage|setup|how to|credits?)\b", RegexOptions.IgnoreCase);

        /// <summary>A title from the first lines of a script's leading comment: "Whip's Speed Matcher v25.0.1 - 2023/11/05" -> that line.
        /// Null when nothing looks like a title.</summary>
        public static string HeaderTitle(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            text = ScriptMatch.StripStamp(text);
            int seen = 0;
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0) continue;
                bool comment = l.StartsWith("//") || l.StartsWith("/*") || l.StartsWith("*") || l.EndsWith("*/");
                if (!comment && seen > 0 && !l.StartsWith("=") && !l.StartsWith("-") && !l.StartsWith("_")) break;
                if (!comment && seen == 0) return null;
                seen++;
                if (seen > 12) break;
                var t = l.Trim('/', '*', ' ', '\t', '=', '-', '_', '#', '|', '~', '+').Trim();
                if (t.Length < 4 || t.Count(char.IsLetter) < 3 || Skip.IsMatch(t)) continue;
                if (t.Length > 70) t = t.Substring(0, 70).TrimEnd() + "…";
                return t;
            }
            return null;
        }

        // ---------- titles cache (workshop-titles.json next to the exe) ----------

        [DataContract]
        class TitleFile
        {
            [DataMember(Order = 1)] public Dictionary<string, string> Titles = new Dictionary<string, string>();
        }

        public static Dictionary<string, string> LoadTitles(string path)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return d;
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var f = (TitleFile)new DataContractJsonSerializer(typeof(TitleFile), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).ReadObject(fs);
                    if (f != null && f.Titles != null) foreach (var kv in f.Titles) d[kv.Key] = kv.Value;
                }
            }
            catch (Exception ex) { Log.Warn("Ignored " + path + ": " + ex.Message); }
            return d;
        }

        public static void SaveTitles(string path, Dictionary<string, string> titles)
        {
            var f = new TitleFile { Titles = new Dictionary<string, string>(titles) };
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp)) new DataContractJsonSerializer(typeof(TitleFile), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).WriteObject(fs, f);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

#pragma warning disable 0649 // set by the JSON serializer
        [DataContract] class SteamResp { [DataMember(Name = "response")] public SteamInner Response; }
        [DataContract] class SteamInner { [DataMember(Name = "publishedfiledetails")] public List<SteamItem> Items; }
        [DataContract] class SteamItem { [DataMember(Name = "publishedfileid")] public string Id; [DataMember(Name = "title")] public string Title; [DataMember(Name = "result")] public int Result; }

#pragma warning restore 0649

        /// <summary>Asks the public Steam web API (ISteamRemoteStorage/GetPublishedFileDetails, no key, only the item ids are sent)
        /// for the titles and merges them into the cache. Returns how many titles were found.</summary>
        public static int FetchTitles(IEnumerable<string> ids, string titlesPath)
        {
            var all = ids.Distinct().ToList();
            var titles = LoadTitles(titlesPath);
            int found = 0;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            for (int start = 0; start < all.Count; start += 100)
            {
                var batch = all.Skip(start).Take(100).ToList();
                var body = new StringBuilder("itemcount=" + batch.Count);
                for (int i = 0; i < batch.Count; i++) body.Append("&publishedfileids%5B" + i + "%5D=" + Uri.EscapeDataString(batch[i]));
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
                    wc.Headers[HttpRequestHeader.UserAgent] = "SE-Blueprint-Organizer";
                    var json = wc.UploadString("https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/", body.ToString());
                    var r = (SteamResp)new DataContractJsonSerializer(typeof(SteamResp)).ReadObject(new MemoryStream(Encoding.UTF8.GetBytes(json)));
                    if (r == null || r.Response == null || r.Response.Items == null) continue;
                    foreach (var it in r.Response.Items)
                        if (it.Result == 1 && !string.IsNullOrWhiteSpace(it.Title)) { titles[it.Id] = it.Title.Trim(); found++; }
                }
            }
            SaveTitles(titlesPath, titles);
            Log.Info("Workshop titles from Steam: " + found + " of " + all.Count);
            return found;
        }
    }
}
