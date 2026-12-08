using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// setest.json at an MDK project root (next to the .csproj). Tells SEBlueprintOrganizer what the script is called,
    /// where MDK deploys it, which block tag it uses and which Custom Data sections it owns.
    /// </summary>
    [DataContract]
    public class Manifest
    {
        /// <summary>Project manifest name since SE Blueprint Organizer (decided 2026-12-07).</summary>
        public const string FileName = "blueprint-organizer.json";
        /// <summary>Older name, still read when the folder has no blueprint-organizer.json.</summary>
        public const string LegacyFileName = "setest.json";

        /// <summary>The manifest in a folder: blueprint-organizer.json, else setest.json, else null.</summary>
        public static string FindIn(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            var p = Path.Combine(folder, FileName);
            if (File.Exists(p)) return p;
            var l = Path.Combine(folder, LegacyFileName);
            return File.Exists(l) ? l : null;
        }

        /// <summary>Where a manifest in this folder is read from or written to: the existing file, or blueprint-organizer.json for a new one.</summary>
        public static string PathIn(string folder) { return FindIn(folder) ?? Path.Combine(folder, FileName); }

        /// <summary>Short code used in blueprint names (TEST-&lt;code&gt;-*) and in the build stamp, e.g. FS.</summary>
        [DataMember(Name = "code", Order = 1)] public string Code;
        [DataMember(Name = "name", Order = 2)] public string Name;
        /// <summary>Text in a programmable block's name that marks it as this script's block, e.g. "[FS]". Default: [code].</summary>
        [DataMember(Name = "pbTag", Order = 3)] public string PbTag;
        /// <summary>Folder name under IngameScripts\local (MDK deploys to &lt;folder&gt;\script.cs), or a full path to a folder or script.cs.</summary>
        [DataMember(Name = "deploy", Order = 4)] public string Deploy;
        /// <summary>Git repo folder, absolute or relative to this file. Default: the git root above the manifest.</summary>
        [DataMember(Name = "repo", Order = 5, EmitDefaultValue = false)] public string Repo;
        /// <summary>INI section names the script owns in Custom Data. Exact (case-insensitive) or a pattern with * and ?, e.g. "FS_*".</summary>
        [DataMember(Name = "customData", Order = 6)] public List<string> CustomData;
        /// <summary>The script's own programmable block holds nothing but this script's Custom Data (not INI). Clearing empties the target block entirely.</summary>
        [DataMember(Name = "ownsWholePbCustomData", Order = 7)] public bool OwnsWholePbCustomData;
        /// <summary>Name tags the script looks for on other blocks (informational for now).</summary>
        [DataMember(Name = "blockTags", Order = 8, EmitDefaultValue = false)] public List<string> BlockTags;
        /// <summary>Folder with this script's test definitions (used by a later stage).</summary>
        [DataMember(Name = "testsDir", Order = 9, EmitDefaultValue = false)] public string TestsDir;
        [DataMember(Name = "notes", Order = 10, EmitDefaultValue = false)] public string Notes;

        public Manifest() { CustomData = new List<string>(); }

        [OnDeserializing]
        void OnDeserializing(StreamingContext c) { CustomData = new List<string>(); }

        [OnDeserialized]
        void OnDeserialized(StreamingContext c) { if (CustomData == null) CustomData = new List<string>(); }

        public string Validate()
        {
            if (string.IsNullOrWhiteSpace(Code)) return "code is missing";
            if (!Regex.IsMatch(Code.Trim(), @"^[A-Za-z0-9]{1,6}$")) return "code must be 1-6 letters or digits";
            if (string.IsNullOrWhiteSpace(Name)) return "name is missing";
            if (string.IsNullOrWhiteSpace(Deploy)) return "deploy is missing";
            if (!string.IsNullOrWhiteSpace(PbTag) && PbTag.Trim().Length < 2) return "pbTag is too short";
            return null;
        }

        public static Manifest Load(string path)
        {
            var json = File.ReadAllText(path); // drops a BOM
            using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json)))
                return (Manifest)new DataContractJsonSerializer(typeof(Manifest)).ReadObject(ms);
        }

        public void Save(string path)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    new DataContractJsonSerializer(typeof(Manifest)).WriteObject(w, this);
                File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/") + Environment.NewLine, new UTF8Encoding(false));
            }
        }

        // ---------- guessing defaults for a new project ----------

        public static string FindCsproj(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            return Directory.EnumerateFiles(folder, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }

        public static string GuessCode(string name)
        {
            var words = Regex.Split(Regex.Replace(name ?? "", @"([a-z])([A-Z])", "$1 $2"), @"[^A-Za-z0-9]+").Where(w => w.Length > 0).ToList();
            string code = words.Count >= 2 ? string.Concat(words.Take(4).Select(w => w[0])) : (words.Count == 1 ? words[0].Substring(0, Math.Min(3, words[0].Length)) : "XX");
            return code.ToUpperInvariant();
        }

        /// <summary>Pre-fills a manifest from the csproj name (what MDK uses as the deploy folder name).</summary>
        public static Manifest Guess(string folder, AppSettings s, out bool deployFound)
        {
            var csproj = FindCsproj(folder);
            var name = csproj != null ? Path.GetFileNameWithoutExtension(csproj) : Path.GetFileName(folder.TrimEnd('\\', '/'));
            var code = GuessCode(name);
            var deploy = name;
            var root = AppSettings.Expand(s.IngameScriptsDir);
            deployFound = Directory.Exists(root) && File.Exists(Path.Combine(root, deploy, "script.cs"));
            if (!deployFound && Directory.Exists(root))
            {
                // MDK may name the folder after the project folder instead of the csproj
                var alt = Path.GetFileName(folder.TrimEnd('\\', '/'));
                if (File.Exists(Path.Combine(root, alt, "script.cs"))) { deploy = alt; deployFound = true; }
            }
            return new Manifest { Code = code, Name = name, PbTag = "[" + code + "]", Deploy = deploy };
        }
    }

    /// <summary>A script project loaded from its setest.json.</summary>
    public class Project
    {
        public Manifest M;
        public string Folder;
        public string ManifestPath;
        readonly AppSettings _s;

        public Project(AppSettings s, string folder, Manifest m)
        {
            _s = s; Folder = folder.TrimEnd('\\', '/'); M = m; ManifestPath = Manifest.PathIn(Folder);
        }

        public string Code { get { return M.Code.Trim().ToUpperInvariant(); } }
        public string Name { get { return M.Name.Trim(); } }
        public string PbTag { get { return string.IsNullOrWhiteSpace(M.PbTag) ? "[" + Code + "]" : M.PbTag.Trim(); } }
        public string Note { get { return M.Notes; } }
        public IList<string> Sections { get { return M.CustomData ?? new List<string>(); } }
        public bool OwnsWholePb { get { return M.OwnsWholePbCustomData; } }
        public string ProjectPath { get { return Folder; } }

        public string RepoPath
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(M.Repo))
                {
                    var r = AppSettings.Expand(M.Repo.Trim());
                    return Path.GetFullPath(Path.IsPathRooted(r) ? r : Path.Combine(Folder, r));
                }
                for (var d = new DirectoryInfo(Folder); d != null; d = d.Parent)
                    if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git"))) return d.FullName;
                return Folder;
            }
        }

        public string DeployPath
        {
            get
            {
                var d = AppSettings.Expand(M.Deploy.Trim());
                if (Path.IsPathRooted(d))
                    return d.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? d : Path.Combine(d, "script.cs");
                return Path.Combine(AppSettings.Expand(_s.IngameScriptsDir), d, "script.cs");
            }
        }

        public bool DeployExists { get { return File.Exists(DeployPath); } }

        public bool Owns(string sectionName) { return IniSections.Matches(sectionName, Sections); }

        public override string ToString() { return Code + " · " + Name; }
    }
}
