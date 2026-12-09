using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// settings.json in the data folder next to SEBlueprintOrganizer.exe (see AppPaths). Portable: no registry.
    /// It holds global options and the list of project folders; each project describes itself in its own blueprint-organizer.json.
    /// </summary>
    [DataContract]
    public class AppSettings
    {
        [DataMember(Order = 1)] public string BlueprintsDir;
        [DataMember(Order = 3)] public string IngameScriptsDir;
        /// <summary>Blueprints named Prefix + Code + "-" are the default push targets, e.g. TEST-FS-Dock.</summary>
        [DataMember(Order = 4)] public string TestPrefix;
        /// <summary>Watcher waits this long after the last change before pushing.</summary>
        [DataMember(Order = 5)] public int StableMs;
        [DataMember(Order = 6)] public int MaxScriptChars;
        /// <summary>none | manifest. What `bpo watch` does to Custom Data when --clear-customdata is not given. The watcher never wipes everything.</summary>
        [DataMember(Order = 7)] public string WatcherCustomData;
        [DataMember(Order = 8)] public string GitExe;
        /// <summary>The window starts the watcher when it opens.</summary>
        [DataMember(Order = 9)] public bool WatcherOnWithWindow;
        /// <summary>Folders of the open projects (each holds a blueprint-organizer.json).</summary>
        [DataMember(Order = 10)] public List<string> ProjectFolders;
        /// <summary>Snapshot store. Empty = ".history" beside the BlueprintsDir folder (Blueprints\.history next to local).</summary>
        [DataMember(Order = 13, EmitDefaultValue = false)] public string HistoryDir;
        /// <summary>Snapshots kept per family (1 or 2).</summary>
        [DataMember(Order = 14)] public int SnapshotsPerFamily;
        /// <summary>auto (7-Zip if 7z.exe is found, else Zip) | zip | 7z.</summary>
        [DataMember(Order = 15)] public string SnapshotFormat;
        /// <summary>Full path to 7z.exe; empty = look in Program Files and PATH.</summary>
        [DataMember(Order = 16, EmitDefaultValue = false)] public string SevenZipExe;
        /// <summary>Project finder: the folder scanned for MDK projects (last used). Empty = %USERPROFILE%\source\repos.</summary>
        [DataMember(Order = 18, EmitDefaultValue = false)] public string ProjectFinderRoot;
        /// <summary>Workshop script folders (steamapps\workshop\content\244850). Empty = found from Steam (libraryfolders.vdf).</summary>
        [DataMember(Order = 19, EmitDefaultValue = false)] public List<string> WorkshopContentDirs;
        /// <summary>Scripts panel filter: all | local | workshop.</summary>
        [DataMember(Order = 20, EmitDefaultValue = false)] public string ScriptsShow;
        /// <summary>v9 Scripts panel sort: name (default) | count (blueprints using the script) | date (last modified / updated).</summary>
        [DataMember(Order = 21, EmitDefaultValue = false)] public string ScriptsSort;
        /// <summary>v10: Workshop script ids the user removed from the Scripts panel list (Remove from list). Nothing is deleted; Tools > Show hidden Workshop scripts brings them back.</summary>
        [DataMember(Order = 22, EmitDefaultValue = false)] public List<string> HiddenWorkshop;

        public string HistoryRoot
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(HistoryDir)) return Path.GetFullPath(Expand(HistoryDir));
                var local = Path.GetFullPath(Expand(BlueprintsDir)).TrimEnd('\\', '/');
                var parent = Path.GetDirectoryName(local);
                return Path.Combine(string.IsNullOrEmpty(parent) ? local : parent, ".history");
            }
        }

        /// <summary>Loaded from the manifests; not stored in settings.json.</summary>
        public List<Project> Projects = new List<Project>();
        /// <summary>Folder -> why its manifest could not be loaded.</summary>
        public Dictionary<string, string> ProjectErrors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string FilePath;

        public AppSettings() { SetDefaults(); }

        [OnDeserializing]
        void OnDeserializing(StreamingContext c)
        {
            // DataContract deserialization skips constructors and field initialisers
            SetDefaults(); ProjectFolders = null;
            Projects = new List<Project>();
            ProjectErrors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        void SetDefaults()
        {
            BlueprintsDir = @"%APPDATA%\SpaceEngineers\Blueprints\local";
            IngameScriptsDir = @"%APPDATA%\SpaceEngineers\IngameScripts\local";
            TestPrefix = "TEST-";
            StableMs = 1500;
            MaxScriptChars = 100000;
            WatcherCustomData = "none";
            GitExe = "git";
            WatcherOnWithWindow = true;
            ProjectFolders = new List<string>();
            SnapshotsPerFamily = 2;
            SnapshotFormat = "auto";
        }

        [OnDeserialized]
        void OnDeserialized(StreamingContext c)
        {
            if (SnapshotsPerFamily < 1 || SnapshotsPerFamily > 2) SnapshotsPerFamily = 2;
            if (string.IsNullOrWhiteSpace(SnapshotFormat)) SnapshotFormat = "auto";
        }

        /// <summary>The projects SEBlueprintOrganizer starts with. A folder without a blueprint-organizer.json is reported and skipped.</summary>
        public static List<string> DefaultProjectFolders()
        {
            const string repos = @"%USERPROFILE%\source\repos\";
            return new List<string>
            {
                repos + @"FlightSystems\Flight Systems",
                repos + @"Combat Systems\Combat Systems",
                repos + @"SmartGridAI\SmartGridAI",
                repos + @"Railgun-GAU",
            };
        }

        public static string Expand(string p) { return string.IsNullOrEmpty(p) ? p : Environment.ExpandEnvironmentVariables(p); }

        public bool IsWorkshopHidden(string id) { return HiddenWorkshop != null && HiddenWorkshop.Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)); }

        /// <summary>Removes a Workshop script from the Scripts panel list (kept in settings.json; the workshop folder and the notes-file links are not touched).</summary>
        public bool HideWorkshop(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || IsWorkshopHidden(id)) return false;
            if (HiddenWorkshop == null) HiddenWorkshop = new List<string>();
            HiddenWorkshop.Add(id.Trim());
            return true;
        }

        /// <summary>Brings every hidden Workshop script back; returns how many.</summary>
        public int ShowAllWorkshop() { var n = HiddenWorkshop == null ? 0 : HiddenWorkshop.Count; HiddenWorkshop = null; return n; }

        public Project Find(string code)
        {
            return Projects.FirstOrDefault(x => string.Equals(x.Code, (code ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public string SettingsDir { get { return string.IsNullOrEmpty(FilePath) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(Path.GetFullPath(FilePath)); } }

        public static AppSettings Load(string path, out bool created)
        {
            created = false;
            AppSettings s;
            bool migrated = false;
            if (!File.Exists(path))
            {
                s = new AppSettings { ProjectFolders = DefaultProjectFolders() };
                s.FilePath = path;
                s.Save(path);
                created = true;
            }
            else
            {
                var ser = new DataContractJsonSerializer(typeof(AppSettings));
                // File.ReadAllText drops a BOM (Notepad adds one); the JSON reader would choke on it.
                var json = File.ReadAllText(path);
                using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json)))
                    s = (AppSettings)ser.ReadObject(ms);
                s.FilePath = path;
                if (s.ProjectFolders == null || (s.ProjectFolders.Count == 0 && json.IndexOf("\"ProjectFolders\"", StringComparison.Ordinal) < 0))
                {
                    // settings.json from stage 1 (script map inside) - the map now lives in the projects' blueprint-organizer.json files
                    s.ProjectFolders = DefaultProjectFolders();
                    migrated = true;
                }
            }
            s.LoadProjects();
            if (migrated) { s.Save(path); Log.Info("Migrated " + path + " to the project list (per-project blueprint-organizer.json)"); }
            return s;
        }

        public void Save(string path = null)
        {
            path = path ?? FilePath;
            var ser = new DataContractJsonSerializer(typeof(AppSettings));
            var parent = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    ser.WriteObject(w, this);
                File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/"), new UTF8Encoding(false));
            }
        }

        public void LoadProjects()
        {
            Projects = new List<Project>();
            ProjectErrors.Clear();
            foreach (var raw in ProjectFolders ?? new List<string>())
            {
                var folder = Expand(raw);
                var mp = Manifest.FindIn(folder);
                try
                {
                    if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("folder not found");
                    if (mp == null) throw new FileNotFoundException("no " + Manifest.FileName + " in this folder");
                    var m = Manifest.Load(mp);
                    var err = m.Validate();
                    if (err != null) throw new InvalidDataException(err);
                    var p = new Project(this, folder, m);
                    var dup = Projects.FirstOrDefault(x => x.Code == p.Code);
                    if (dup != null) throw new InvalidDataException("code " + p.Code + " is already used by " + dup.Folder);
                    Projects.Add(p);
                }
                catch (Exception ex)
                {
                    ProjectErrors[folder] = ex.Message;
                    Log.Warn("Project " + folder + ": " + ex.Message);
                }
            }
        }

        static string Norm(string p) { return Path.GetFullPath(Expand(p)).TrimEnd('\\', '/'); }

        /// <summary>Adds a folder holding a blueprint-organizer.json to the list. Returns the project, or null with an error.</summary>
        public Project AddProject(string folder, out string error)
        {
            error = null;
            folder = Norm(folder);
            var mp = Manifest.FindIn(folder);
            if (mp == null) { error = "No " + Manifest.FileName + " in " + folder; return null; }
            Manifest m;
            try { m = Manifest.Load(mp); } catch (Exception ex) { error = "Could not read " + mp + ": " + ex.Message; return null; }
            var v = m.Validate();
            if (v != null) { error = mp + ": " + v; return null; }
            var p = new Project(this, folder, m);
            var dup = Projects.FirstOrDefault(x => x.Code == p.Code);
            if (dup != null) { error = "Code " + p.Code + " is already used by " + dup.Folder + ". Remove that project from the list first or change the code."; return null; }
            if (!ProjectFolders.Any(f => string.Equals(Norm(f), folder, StringComparison.OrdinalIgnoreCase))) ProjectFolders.Add(folder);
            ProjectErrors.Remove(folder);
            Projects.Add(p);
            Save();
            Log.Info("Project added: " + p.Code + " (" + folder + ")");
            return p;
        }

        /// <summary>Removes a project from the list. Never touches files.</summary>
        public bool RemoveProject(string codeOrFolder)
        {
            var p = Find(codeOrFolder);
            string folder = p != null ? p.Folder : null;
            if (p == null)
            {
                try { folder = Norm(codeOrFolder); } catch { return false; }
                if (!ProjectFolders.Any(f => string.Equals(Norm(f), folder, StringComparison.OrdinalIgnoreCase))) return false;
            }
            ProjectFolders.RemoveAll(f => { try { return string.Equals(Norm(f), folder, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
            Projects.RemoveAll(x => string.Equals(x.Folder, folder, StringComparison.OrdinalIgnoreCase));
            ProjectErrors.Remove(folder);
            Save();
            Log.Info("Project removed from the list: " + (p != null ? p.Code + " " : "") + "(" + folder + "). Files were not touched.");
            return true;
        }
    }
}
