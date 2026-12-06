using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SETest.Core;

namespace SETest
{
    /// <summary>Command line front end. Exit codes: 0 ok, 1 error, 2 needs a decision (--pick / --all / --force), 3 nothing to push to.</summary>
    static class Cli
    {
        const string Usage = @"SETest - Space Engineers script test runner

  SETest.exe                       open the window
  setest list [--code FS] [--blueprint NAME] [--all]
                                   TEST-* blueprints (or one, or every blueprint with a PB) and their programmable blocks
  setest push <code> [--blueprint NAME] [--clear-customdata [targets|all]] [--all]
                     [--pick NAME|#INDEX] [--force] [--script FILE] [--dry-run]
                                   put the deployed script into TEST-<code>-* blueprints (or NAME)
  setest watch [--clear-customdata [targets|all]]
                                   push automatically after every MDK deploy (Ctrl+C to stop)
  setest roundtrip [--blueprint NAME | --all]
                                   read-only: check a blueprint re-saves byte-identical
  setest config                    show settings.json path and the script map
  setest help

Codes come from settings.json (FS, CS, HS, GPS, SM, RG).
--pick   choose the block when none is tagged [code] (it gets ' [code]' appended), or one of several tagged
--all    push to every block tagged [code] when there is more than one
--force  overwrite a block whose script carries another code's stamp
Exit codes: 0 ok, 1 error, 2 needs --pick/--all/--force, 3 no blueprints matched.";

        class Args
        {
            public List<string> Pos = new List<string>();
            public Dictionary<string, string> Flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool Has(string f) { return Flags.ContainsKey(f); }
            public string Get(string f) { string v; return Flags.TryGetValue(f, out v) ? v : null; }
        }

        static readonly HashSet<string> ValueFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--blueprint", "--pick", "--script", "--code" };

        static Args Parse(IEnumerable<string> raw)
        {
            var a = new Args();
            var list = raw.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                if (!t.StartsWith("--")) { a.Pos.Add(t); continue; }
                if (ValueFlags.Contains(t))
                {
                    if (i + 1 >= list.Count) throw new ArgumentException(t + " needs a value");
                    a.Flags[t] = list[++i];
                }
                else if (t.Equals("--clear-customdata", StringComparison.OrdinalIgnoreCase))
                {
                    string v = "targets";
                    if (i + 1 < list.Count && new[] { "targets", "all", "none" }.Contains(list[i + 1].ToLowerInvariant())) v = list[++i].ToLowerInvariant();
                    a.Flags[t] = v;
                }
                else a.Flags[t] = "";
            }
            return a;
        }

        static CustomDataMode ParseCd(string v)
        {
            switch ((v ?? "none").ToLowerInvariant())
            {
                case "targets": return CustomDataMode.Targets;
                case "all": return CustomDataMode.All;
                default: return CustomDataMode.None;
            }
        }

        public static int Run(string[] argv, AppSettings s)
        {
            Log.Line += (lvl, line) => (lvl == "INFO" ? Console.Out : Console.Error).WriteLine(line);
            Args a;
            try { a = Parse(argv.Skip(1)); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            var p = new Pusher(s);
            try
            {
                switch (argv[0].ToLowerInvariant())
                {
                    case "help": case "-h": case "--help": case "/?": Console.WriteLine(Usage); return 0;
                    case "config": return Config(s);
                    case "list": return List(p, a);
                    case "push": return Push(p, a);
                    case "watch": return Watch(s, p, a);
                    case "roundtrip": return RoundTrip(p, a);
                    default: Console.Error.WriteLine("Unknown command '" + argv[0] + "'.\n\n" + Usage); return 1;
                }
            }
            catch (Exception ex) { Log.Error(ex.Message); return 1; }
        }

        static int Config(AppSettings s)
        {
            Console.WriteLine("settings: " + Program.SettingsPath);
            Console.WriteLine("log:      " + Log.FilePath);
            Console.WriteLine("blueprints: " + AppSettings.Expand(s.BlueprintsDir));
            Console.WriteLine("backups:    " + AppSettings.Expand(s.BackupDir));
            Console.WriteLine("deploys:    " + AppSettings.Expand(s.IngameScriptsDir));
            foreach (var d in s.Scripts)
            {
                var g = Git.Get(d.RepoPath, s.GitExe);
                Console.WriteLine();
                Console.WriteLine(d.Code.PadRight(4) + d.Name);
                Console.WriteLine("    repo:    " + d.RepoPath + "  [" + g.Short + "]");
                Console.WriteLine("    project: " + d.ProjectPath + (Directory.Exists(d.ProjectPath) ? "" : "  (missing)"));
                Console.WriteLine("    deploy:  " + d.DeployPath + (d.DeployExists ? "" : "  (missing)"));
                if (!string.IsNullOrEmpty(d.Note)) Console.WriteLine("    note:    " + d.Note);
            }
            return 0;
        }

        static void PrintBlocks(BlueprintFile bp, IEnumerable<PbBlock> blocks, string code)
        {
            foreach (var pb in blocks)
                Console.WriteLine(string.Format("    #{0,-3} {1,-40} grid: {2,-28} script: {3}{4}", pb.Index, "\"" + pb.DisplayName + "\"", pb.Grid, pb.ScriptSummary,
                    code != null && pb.HasTag(code) ? "   <- tagged" : ""));
        }

        static int List(Pusher p, Args a)
        {
            var code = a.Get("--code");
            List<string> dirs;
            if (a.Get("--blueprint") != null) dirs = new List<string> { p.ResolveBlueprintDir(a.Get("--blueprint")) };
            else if (a.Has("--all"))
                dirs = Directory.EnumerateDirectories(p.BlueprintsDir).Where(d =>
                {
                    var f = Path.Combine(d, "bp.sbc");
                    return File.Exists(f) && File.ReadAllText(f).Contains("MyObjectBuilder_MyProgrammableBlock");
                }).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
            else
            {
                var pre = p.S.TestPrefix + (code != null ? code + "-" : "");
                dirs = Directory.EnumerateDirectories(p.BlueprintsDir).Where(d => Path.GetFileName(d).StartsWith(pre, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d, "bp.sbc")))
                    .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
            }
            if (dirs.Count == 0) { Console.WriteLine("No matching blueprints in " + p.BlueprintsDir + (a.Has("--all") ? "" : " (looking for " + p.S.TestPrefix + (code ?? "") + "*; use --all to see every blueprint with a programmable block)")); return 3; }
            foreach (var d in dirs)
            {
                try
                {
                    var bp = BlueprintFile.Load(d);
                    Console.WriteLine(bp.Name + "  (" + bp.GridCount + " grid(s), " + bp.Pbs.Count + " programmable block(s)" + (File.Exists(bp.B5Path) ? ", has bp.sbcB5" : "") + ")");
                    PrintBlocks(bp, bp.Pbs, code);
                }
                catch (Exception ex) { Console.WriteLine(Path.GetFileName(d) + "  ERROR " + ex.Message); }
            }
            return 0;
        }

        class CliDecider : IPushDecider
        {
            public string Pick; public bool All; public bool Force;

            PbBlock Match(BlueprintFile bp, IList<PbBlock> from)
            {
                if (Pick == null) return null;
                int idx;
                if (Pick.StartsWith("#") && int.TryParse(Pick.Substring(1), out idx)) return from.FirstOrDefault(b => b.Index == idx);
                var exact = from.Where(b => string.Equals(b.DisplayName, Pick, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count == 1) return exact[0];
                var part = from.Where(b => b.DisplayName.IndexOf(Pick, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (part.Count == 1) return part[0];
                if (exact.Count + part.Count > 1) Console.Error.WriteLine("  --pick \"" + Pick + "\" matches several blocks in " + bp.Name + "; use --pick #<index>.");
                return null;
            }

            public PbBlock PickUntagged(BlueprintFile bp, string code)
            {
                var m = Match(bp, bp.Pbs);
                if (m != null) return m;
                Console.WriteLine("  No block tagged [" + code + "] in " + bp.Name + ". Programmable blocks:");
                PrintBlocks(bp, bp.Pbs, code);
                Console.WriteLine("  Re-run with --pick \"<name>\" or --pick #<index>; the block gets ' [" + code + "]' added to its name.");
                return null;
            }

            public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string code, List<PbBlock> tagged)
            {
                if (All) return tagged;
                var m = Match(bp, tagged);
                if (m != null) return new List<PbBlock> { m };
                Console.WriteLine("  " + tagged.Count + " blocks are tagged [" + code + "] in " + bp.Name + ":");
                PrintBlocks(bp, tagged, code);
                Console.WriteLine("  Re-run with --all, or --pick to choose one.");
                return null;
            }

            public bool ConfirmOverwrite(BlueprintFile bp, PbBlock pb, string otherCode, string code)
            {
                if (Force) { Log.Warn(bp.Name + ": overwriting " + otherCode + " script in '" + pb.DisplayName + "' (--force)"); return true; }
                Console.WriteLine("  '" + pb.DisplayName + "' in " + bp.Name + " holds a " + otherCode + " script: " + pb.StampText + ". Re-run with --force to overwrite it.");
                return false;
            }
        }

        static int Push(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: setest push <code> [options]. See setest help."); return 1; }
            var o = new PushOptions
            {
                Code = a.Pos[0].ToUpperInvariant(),
                Blueprint = a.Get("--blueprint"),
                CustomData = ParseCd(a.Get("--clear-customdata")),
                ScriptPath = a.Get("--script"),
                DryRun = a.Has("--dry-run"),
            };
            var res = p.Push(o, new CliDecider { Pick = a.Get("--pick"), All = a.Has("--all"), Force = a.Has("--force") });
            if (res.Count == 0) return 3;
            if (res.Any(r => r.Status == PushStatus.Failed)) return 1;
            if (res.Any(r => r.Status == PushStatus.NeedsDecision)) return 2;
            return 0;
        }

        static int Watch(AppSettings s, Pusher p, Args a)
        {
            var w = new DeployWatcher(s, p) { CustomData = ParseCd(a.Get("--clear-customdata") ?? s.WatcherCustomData) };
            var stop = new ManualResetEvent(false);
            Console.CancelKeyPress += (o, e) => { e.Cancel = true; stop.Set(); };
            w.Start();
            Console.WriteLine("Watching. Press Ctrl+C to stop.");
            stop.WaitOne();
            w.Stop();
            return 0;
        }

        static int RoundTrip(Pusher p, Args a)
        {
            List<string> dirs;
            if (a.Get("--blueprint") != null) dirs = new List<string> { p.ResolveBlueprintDir(a.Get("--blueprint")) };
            else if (a.Has("--all")) dirs = Directory.EnumerateDirectories(p.BlueprintsDir).Where(d => File.Exists(Path.Combine(d, "bp.sbc"))).ToList();
            else dirs = Directory.EnumerateDirectories(p.BlueprintsDir).Where(d => Path.GetFileName(d).StartsWith(p.S.TestPrefix, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d, "bp.sbc"))).ToList();
            int ok = 0, diff = 0, err = 0;
            foreach (var d in dirs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string m;
                    if (Pusher.RoundTrip(d, out m)) { ok++; if (dirs.Count <= 20) Console.WriteLine("OK    " + Path.GetFileName(d) + ": " + m); }
                    else { diff++; Console.WriteLine("DIFF  " + Path.GetFileName(d) + ": " + m); }
                }
                catch (Exception ex) { err++; Console.WriteLine("ERROR " + Path.GetFileName(d) + ": " + ex.Message); }
            }
            Console.WriteLine("roundtrip: " + ok + " identical, " + diff + " differ, " + err + " unreadable (of " + dirs.Count + "). Nothing was written.");
            return diff + err > 0 ? 1 : 0;
        }
    }
}
