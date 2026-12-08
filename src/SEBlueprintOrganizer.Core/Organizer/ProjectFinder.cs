using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>An MDK script project found under the finder's root folder.</summary>
    public class FoundProject
    {
        public string Folder, Csproj, Name;
        /// <summary>Folder relative to the scanned root ("FlightSystems\Flight Systems").</summary>
        public string Rel;
        /// <summary>The repo (first folder under the root), for grouping.</summary>
        public string Repo;
        /// <summary>blueprint-organizer.json or setest.json is there.</summary>
        public bool HasManifest;
        public Manifest Manifest;
        public string ManifestError;
        /// <summary>Already open in the organizer (greyed out in the finder).</summary>
        public bool Added;
        /// <summary>MDK has deployed it (IngameScripts\local\&lt;name&gt;\script.cs exists).</summary>
        public bool DeployFound;
        /// <summary>MDK2 (Mal.Mdk2.PbPackager), MDK1 (MDK\MDK.options.props) or plain (game DLL references + Program.cs with MyGridProgram).</summary>
        public string Mdk;
        public string Code { get { return Manifest == null ? null : Manifest.Code; } }
        /// <summary>The code is already used by an open project (adding it needs another code).</summary>
        public bool CodeTaken;
        public override string ToString() { return Rel; }
    }

    /// <summary>
    /// Add project: finds MDK script projects under a root folder (default %USERPROFILE%\source\repos), so several can be ticked and
    /// added at once. A folder counts when its .csproj references Mal.Mdk2.PbPackager (MDK2), imports MDK\MDK.options.props (MDK1),
    /// sits next to a *.mdk.ini, or references the game DLLs with a Program.cs holding a MyGridProgram class. bin, obj, .git, .vs, node_modules and packages are skipped; read-only.
    /// </summary>
    public static class ProjectFinder
    {
        public const int MaxDepth = 4;
        static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", "node_modules", "packages", ".idea", "TestResults" };
        static readonly Regex Mdk2 = new Regex(@"<PackageReference\s+Include\s*=\s*""Mal\.Mdk2\.PbPackager""", RegexOptions.IgnoreCase);
        static readonly Regex Mdk1 = new Regex(@"MDK[\\/]MDK\.options\.props|MDK[\\/]MDK\.paths\.props", RegexOptions.IgnoreCase);

        public static string DefaultRoot() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos"); }

        public static string RootFor(AppSettings s)
        {
            var r = s == null ? null : AppSettings.Expand(s.ProjectFinderRoot);
            return !string.IsNullOrWhiteSpace(r) && Directory.Exists(r) ? r : DefaultRoot();
        }

        /// <summary>"MDK2", "MDK1" or null when the csproj is not an ingame script project.</summary>
        public static string MdkKind(string csproj)
        {
            try
            {
                var t = File.ReadAllText(csproj);
                if (Mdk2.IsMatch(t)) return "MDK2";
                if (Mdk1.IsMatch(t)) return "MDK1";
                var dir = Path.GetDirectoryName(csproj);
                if (Directory.EnumerateFiles(dir, "*.mdk.ini").Any()) return "MDK2";
                // an older plain project: game DLL references and a Program.cs with a MyGridProgram class
                if (t.IndexOf("SpaceEngineers", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Sandbox.Game", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var prog = Path.Combine(dir, "Program.cs");
                    if (File.Exists(prog) && File.ReadAllText(prog).Contains("MyGridProgram")) return "plain";
                }
            }
            catch { }
            return null;
        }

        public static List<FoundProject> Scan(string root, AppSettings s)
        {
            var res = new List<FoundProject>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return res;
            root = Path.GetFullPath(root).TrimEnd('\\', '/');
            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in (s == null ? null : s.ProjectFolders) ?? new List<string>())
                try { open.Add(Path.GetFullPath(AppSettings.Expand(f)).TrimEnd('\\', '/')); } catch { }
            var codes = new HashSet<string>((s == null ? new List<Project>() : s.Projects).Select(p => p.Code), StringComparer.OrdinalIgnoreCase);
            Walk(root, 0, d =>
            {
                string csproj;
                try { csproj = Directory.EnumerateFiles(d, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault(); } catch { return; }
                if (csproj == null) return;
                var kind = MdkKind(csproj);
                if (kind == null) return;
                var fp = new FoundProject { Folder = d, Csproj = csproj, Name = Path.GetFileNameWithoutExtension(csproj), Mdk = kind };
                fp.Rel = d.Length > root.Length ? d.Substring(root.Length + 1) : Path.GetFileName(d);
                fp.Repo = fp.Rel.Split('\\', '/')[0];
                fp.Added = open.Contains(d);
                var mp = Manifest.FindIn(d);
                fp.HasManifest = mp != null;
                bool deploy = false;
                try
                {
                    if (mp != null) { fp.Manifest = Manifest.Load(mp); fp.ManifestError = fp.Manifest.Validate(); }
                    else if (s != null) fp.Manifest = Manifest.Guess(d, s, out deploy);
                }
                catch (Exception ex) { fp.ManifestError = ex.Message; }
                if (fp.Manifest != null && s != null)
                {
                    if (mp != null) { try { deploy = new Project(s, d, fp.Manifest).DeployExists; } catch { } }
                    fp.CodeTaken = !fp.Added && fp.Code != null && codes.Contains(fp.Code.Trim());
                }
                fp.DeployFound = deploy;
                res.Add(fp);
            });
            return res.OrderBy(p => p.Rel, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static void Walk(string dir, int depth, Action<string> visit)
        {
            visit(dir);
            if (depth >= MaxDepth) return;
            IEnumerable<string> subs;
            try { subs = Directory.EnumerateDirectories(dir).ToList(); } catch { return; }
            foreach (var sd in subs)
            {
                var n = Path.GetFileName(sd);
                if (SkipDirs.Contains(n) || n.StartsWith(".")) continue;
                try { if ((File.GetAttributes(sd) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                Walk(sd, depth + 1, visit);
            }
        }
    }
}
