using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SETest.Core
{
    /// <summary>One script SETest knows about: its short code, git repo, MDK project and deploy output.</summary>
    [DataContract]
    public class ScriptDef
    {
        [DataMember(Order = 1)] public string Code;
        [DataMember(Order = 2)] public string Name;
        /// <summary>Git repo folder (used for the commit stamp).</summary>
        [DataMember(Order = 3)] public string Repo;
        /// <summary>MDK project folder name inside the repo (informational).</summary>
        [DataMember(Order = 4)] public string Project;
        /// <summary>The script.cs MDK writes on deploy.</summary>
        [DataMember(Order = 5)] public string Deploy;
        [DataMember(Order = 6, EmitDefaultValue = false)] public string Note;

        public string RepoPath { get { return AppSettings.Expand(Repo); } }
        public string DeployPath { get { return AppSettings.Expand(Deploy); } }
        public string ProjectPath { get { return string.IsNullOrEmpty(Project) ? RepoPath : Path.Combine(RepoPath, Project); } }
        public bool DeployExists { get { return !string.IsNullOrEmpty(Deploy) && File.Exists(DeployPath); } }
        public override string ToString() { return Code + " · " + Name; }
    }

    /// <summary>settings.json next to SETest.exe. Portable: no registry, no AppData config.</summary>
    [DataContract]
    public class AppSettings
    {
        [DataMember(Order = 1)] public string BlueprintsDir;
        [DataMember(Order = 2)] public string BackupDir;
        [DataMember(Order = 3)] public string IngameScriptsDir;
        /// <summary>Blueprints named Prefix + Code + "-" are the default push targets, e.g. TEST-FS-Dock.</summary>
        [DataMember(Order = 4)] public string TestPrefix;
        /// <summary>Watcher waits this long after the last change before pushing.</summary>
        [DataMember(Order = 5)] public int StableMs;
        [DataMember(Order = 6)] public int MaxScriptChars;
        /// <summary>none | targets | all. Used by `setest watch` when --clear-customdata is not given.</summary>
        [DataMember(Order = 7)] public string WatcherCustomData;
        [DataMember(Order = 8)] public string GitExe;
        [DataMember(Order = 9)] public List<ScriptDef> Scripts;

        public AppSettings() { SetDefaults(); }

        [OnDeserializing]
        void OnDeserializing(StreamingContext c) { SetDefaults(); }

        void SetDefaults()
        {
            BlueprintsDir = @"%APPDATA%\SpaceEngineers\Blueprints\local";
            BackupDir = @"%APPDATA%\SpaceEngineers\Blueprints\_setest-backup";
            IngameScriptsDir = @"%APPDATA%\SpaceEngineers\IngameScripts\local";
            TestPrefix = "TEST-";
            StableMs = 1500;
            MaxScriptChars = 100000;
            WatcherCustomData = "none";
            GitExe = "git";
            Scripts = null;
        }

        public static List<ScriptDef> DefaultScripts()
        {
            const string repos = @"%USERPROFILE%\source\repos\";
            const string deploy = @"%APPDATA%\SpaceEngineers\IngameScripts\local\";
            return new List<ScriptDef>
            {
                new ScriptDef { Code = "FS",  Name = "Flight Systems", Repo = repos + "FlightSystems",  Project = "Flight Systems", Deploy = deploy + @"Flight Systems\script.cs" },
                new ScriptDef { Code = "CS",  Name = "Combat Systems", Repo = repos + "Combat Systems", Project = "Combat Systems", Deploy = deploy + @"Combat Systems\script.cs" },
                new ScriptDef { Code = "HS",  Name = "Hive Systems",   Repo = repos + "SmartGridAI",    Project = "SmartGridAI",    Deploy = deploy + @"SmartGridAI\script.cs", Note = "Hive Systems is the SmartGridAI project (renamed)." },
                new ScriptDef { Code = "GPS", Name = "GPS Manager",    Repo = repos + "FlightSystems",  Project = "GPS Manager",    Deploy = deploy + @"GPS Manager\script.cs", Note = "Project not created yet; update Project/Deploy when it exists." },
                new ScriptDef { Code = "SM",  Name = "System Manager", Repo = repos + "FlightSystems",  Project = "System Manager", Deploy = deploy + @"System Manager\script.cs", Note = "Project not created yet; update Project/Deploy when it exists." },
                new ScriptDef { Code = "RG",  Name = "Railgun-GAU",    Repo = repos + "Railgun-GAU",    Project = "",               Deploy = deploy + @"Railgun GAU\script.cs", Note = "Railgun GAU.csproj sits at the repo root." },
            };
        }

        public static string Expand(string p) { return string.IsNullOrEmpty(p) ? p : Environment.ExpandEnvironmentVariables(p); }

        public ScriptDef Find(string code)
        {
            return Scripts == null ? null : Scripts.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        }

        public static AppSettings Load(string path, out bool created)
        {
            created = false;
            AppSettings s;
            if (!File.Exists(path))
            {
                s = new AppSettings { Scripts = DefaultScripts() };
                s.Save(path);
                created = true;
                return s;
            }
            var ser = new DataContractJsonSerializer(typeof(AppSettings));
            // File.ReadAllText drops a BOM (Notepad adds one); the JSON reader would choke on it.
            var json = File.ReadAllText(path);
            using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json)))
                s = (AppSettings)ser.ReadObject(ms);
            if (s.Scripts == null || s.Scripts.Count == 0) s.Scripts = DefaultScripts();
            return s;
        }

        public void Save(string path)
        {
            var ser = new DataContractJsonSerializer(typeof(AppSettings));
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    ser.WriteObject(w, this);
                File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/"), new UTF8Encoding(false));
            }
        }
    }
}
