using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    public class GitState
    {
        public string Sha = "nogit";
        public string Branch = "nobranch";
        public bool Dirty;
        public string Error;
        public bool Ok { get { return Error == null; } }
        /// <summary>The first line SEBlueprintOrganizer writes into the programmable block: "// FS 45adcf1 main +dirty".</summary>
        public string Stamp(string code) { return "// " + code + " " + Sha + " " + Branch + (Dirty ? " +dirty" : ""); }
        public string Short { get { return Ok ? Sha + " " + Branch + (Dirty ? " +dirty" : "") : Error; } }
    }

    public static class Git
    {
        public static GitState Get(string repo, string gitExe)
        {
            var g = new GitState();
            if (string.IsNullOrEmpty(repo) || !Directory.Exists(repo)) { g.Error = "repo folder not found: " + repo; return g; }
            string o, e;
            if (Run(gitExe, repo, "rev-parse --short HEAD", out o, out e) != 0) { g.Error = "git: " + (e ?? "").Trim(); return g; }
            g.Sha = o.Trim();
            if (Run(gitExe, repo, "rev-parse --abbrev-ref HEAD", out o, out e) == 0)
            {
                var b = o.Trim();
                g.Branch = b == "HEAD" ? "detached" : b.Replace(' ', '_');
            }
            if (Run(gitExe, repo, "status --porcelain", out o, out e) == 0)
                // a new (untracked) manifest or recipe.json, and the old manifest that `bpo migrate` renamed, must not make every stamp "+dirty"
                g.Dirty = o.Split('\n').Select(l => l.TrimEnd('\r')).Any(l => l.Trim().Length > 0 && !IgnoredStatus(l.TrimEnd('"')));
            return g;
        }

        static bool IgnoredStatus(string line)
        {
            if (line.EndsWith("setest.json", StringComparison.OrdinalIgnoreCase)) return true;   // renamed by `bpo migrate`, not committed yet
            return line.StartsWith("??") && (line.EndsWith("blueprint-organizer.json", StringComparison.OrdinalIgnoreCase) || line.EndsWith("recipe.json", StringComparison.OrdinalIgnoreCase));
        }

        public static int Run(string exe, string dir, string args, out string stdout, out string stderr)
        {
            var psi = new ProcessStartInfo
            {
                FileName = string.IsNullOrEmpty(exe) ? "git" : exe,
                Arguments = "-C \"" + dir.TrimEnd('\\') + "\" " + args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            try
            {
                using (var p = Process.Start(psi))
                {
                    var so = p.StandardOutput.ReadToEndAsync();
                    var se = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } stdout = ""; stderr = "git timed out"; return -1; }
                    stdout = so.Result; stderr = se.Result;
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { stdout = ""; stderr = ex.Message; return -1; }
        }
    }
}
