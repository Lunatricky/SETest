using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>v6 commands: workshop scripts, the project finder and "Find grids using this script".</summary>
    static partial class Cli
    {
        const string UsageFind = @"
Workshop scripts, project finder, find grids (v6):
  bpo workshop [--titles-from-steam]
                                   subscribed workshop scripts (Steam libraries > steamapps\workshop\content\244850\<id>\Script.cs);
                                   --titles-from-steam asks the public Steam web API for the titles (only the ids are sent)
  bpo project find [<root>]       MDK script projects under <root> (default: last used, else %USERPROFILE%\source\repos)
  bpo find-grids <CODE | ws:<id> | <workshop title>> [--min 0.3] [--script <file>]
                                   PBs running the script: exact (whitespace ignored), build stamp, tag, or similar (older
                                   versions; confidence from code and identifier fingerprints cached in the index)
  bpo find-grids ... --update [--all | --pick Ships/Bushy#0,Other#2] [--include-possible] [--replace-tags] [--yes] [--dry-run]
                                   --all = the default ticks (exact/stamp/likely/tagged, never another project's tag).
                                   Local project: tags the picked PBs (default name + tag) and runs Update scripts in one pass.
                                   Workshop script: writes Script.cs into the picked PBs. Snapshot per blueprint first.
";

        static readonly string[] FindValueFlags = { "--min", "--pick", "--script" };

        internal static string TitlesPath { get { return Path.Combine(Program.ExeDir, "workshop-titles.json"); } }

        internal static WorkshopScan ScanWorkshop(AppSettings s)
        {
            var dirs = s.WorkshopContentDirs != null && s.WorkshopContentDirs.Count > 0 ? s.WorkshopContentDirs.Select(AppSettings.Expand).ToList() : null;
            return WorkshopScripts.Scan(null, dirs, TitlesPath);
        }

        static int WorkshopCmd(Pusher p, Args a)
        {
            var scan = ScanWorkshop(p.S);
            if (a.Has("--titles-from-steam") && scan.Scripts.Count > 0)
            {
                try { var n = WorkshopScripts.FetchTitles(scan.Scripts.Select(x => x.Id), TitlesPath); Console.WriteLine("Steam titles: " + n + " of " + scan.Scripts.Count); scan = ScanWorkshop(p.S); }
                catch (Exception ex) { Console.Error.WriteLine("Could not get titles from Steam: " + ex.Message); }
            }
            foreach (var l in scan.Libraries) Console.WriteLine("library " + l.Key + (l.Value ? "  (lists Space Engineers)" : ""));
            Console.WriteLine("ID".PadRight(12) + "TITLE".PadRight(52) + "SOURCE".PadRight(8) + "UPDATED".PadRight(18) + "FILE");
            foreach (var w in scan.Scripts)
                Console.WriteLine(w.Id.PadRight(12) + Trunc(w.Title, 50).PadRight(52) + w.TitleSource.PadRight(8) + w.Updated.ToString("yyyy-MM-dd HH:mm").PadRight(18) + (w.InZip ? Path.GetFileName(w.Path) + " (zip)" : "Script.cs"));
            Console.WriteLine(scan.Summary);
            return 0;
        }


        static int ProjectFindCmd(AppSettings s, Args a)
        {
            var root = a.Pos.Count > 1 ? Path.GetFullPath(AppSettings.Expand(a.Pos[1])) : ProjectFinder.RootFor(s);
            if (!Directory.Exists(root)) { Console.Error.WriteLine("Folder not found: " + root); return 1; }
            var found = ProjectFinder.Scan(root, s);
            Console.WriteLine("MDK projects under " + root + ":");
            Console.WriteLine("STATE".PadRight(10) + "CODE".PadRight(6) + "MANIFEST".PadRight(10) + "DEPLOY".PadRight(8) + "FOLDER");
            foreach (var f in found)
                Console.WriteLine((f.Added ? "open" : f.CodeTaken ? "code used" : "").PadRight(10) + (f.Code ?? "?").PadRight(6) + (f.HasManifest ? "yes" : "guess").PadRight(10) + (f.DeployFound ? "yes" : "no").PadRight(8) + f.Rel + (f.ManifestError != null ? "  (" + f.ManifestError + ")" : ""));
            Console.WriteLine(found.Count + " project(s), " + found.Count(f => f.Added) + " already open, " + found.Count(f => f.HasManifest) + " with a manifest. Add one with: bpo project add <folder> [--create]");
            return 0;
        }

        internal static ScriptSource ResolveScript(Pusher p, string arg, string scriptFile, out WorkshopScan scan)
        {
            scan = null;
            var proj = p.S.Find(arg);
            if (proj != null && !arg.StartsWith("ws:", StringComparison.OrdinalIgnoreCase)) return GridFinder.ForProject(p, proj, scriptFile);
            scan = ScanWorkshop(p.S);
            var key = arg.StartsWith("ws:", StringComparison.OrdinalIgnoreCase) ? arg.Substring(3) : arg;
            var hits = scan.Scripts.Where(w => w.Id == key).ToList();
            if (hits.Count == 0) hits = scan.Scripts.Where(w => (w.Title ?? "").IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (hits.Count == 0) throw new ArgumentException("No open project or subscribed workshop script '" + arg + "'. Projects: " + string.Join(", ", p.S.Projects.Select(x => x.Code)) + "; workshop: bpo workshop");
            if (hits.Count > 1) throw new ArgumentException("'" + arg + "' matches " + hits.Count + " workshop scripts: " + string.Join(", ", hits.Take(8).Select(h => h.Id + " " + h.Title)) + ". Use ws:<id>.");
            var src = GridFinder.ForWorkshop(hits[0]);
            if (scriptFile != null) { src.Text = File.ReadAllText(scriptFile).Replace("\r\n", "\n"); src.SourcePath = scriptFile; }
            return src;
        }

        static int FindGridsCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo find-grids <CODE | ws:<id>> [--min 0.3] [--update ...]"); return 1; }
            WorkshopScan scan;
            var src = ResolveScript(p, a.Pos[0], a.Get("--script"), out scan);
            double min = ScriptMatch.Possible;
            if (a.Get("--min") != null) min = double.Parse(a.Get("--min"), System.Globalization.CultureInfo.InvariantCulture);
            var idx = LibIndex(p, a);
            var res = GridFinder.Find(idx.Entries, src, p.S.Projects, min);
            Console.WriteLine("Find grids using " + src.Label + "  (" + src.Text.Length.ToString("N0") + " chars, " + src.Sig.ShingleCount + " code shingles, " + src.Sig.IdentCount + " identifiers)");
            Console.WriteLine("TICK  " + "BLUEPRINT".PadRight(44) + "PB".PadRight(34) + "MATCH".PadRight(46) + "STATE");
            foreach (var m in res.Matches)
            {
                var state = new List<string>();
                if (m.Tagged) state.Add("tagged");
                if (m.OtherTags.Count > 0) state.Add("tag " + string.Join(",", m.OtherTags));
                if (m.Stamp != null) state.Add("stamp " + m.Stamp);
                if (m.Current) state.Add("current");
                Console.WriteLine((GridFinder.DefaultTick(m, src.IsWorkshop) ? "[x]   " : "[ ]   ") + Trunc(m.E.RelPath ?? m.E.Name, 42).PadRight(44) + Trunc("#" + m.Pb + " " + m.PbName + (m.Projection != null ? " (projected)" : ""), 32).PadRight(34) + Trunc(m.Match.Text, 44).PadRight(46) + string.Join(", ", state));
            }
            Console.WriteLine(res.Summary);
            if (!a.Has("--update")) return 0;

            // ---- picks
            List<GridMatch> picks;
            if (a.Get("--pick") != null)
            {
                picks = new List<GridMatch>();
                foreach (var part in a.Get("--pick").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var h = part.LastIndexOf('#');
                    if (h < 0) throw new ArgumentException("--pick takes <blueprint>#<pb>: " + part);
                    var dir = FindBp(p, idx, part.Substring(0, h).Trim());
                    int n = int.Parse(part.Substring(h + 1));
                    var m = res.Matches.FirstOrDefault(x => string.Equals(x.E.Path, dir, StringComparison.OrdinalIgnoreCase) && x.Pb == n);
                    if (m == null) throw new ArgumentException(part + " is not in the results");
                    picks.Add(m);
                }
            }
            else if (a.Has("--all")) picks = res.Matches.Where(m => GridFinder.DefaultTick(m, src.IsWorkshop) || (a.Has("--include-possible") && m.OtherTags.Count == 0 && !(src.IsWorkshop && m.Current))).ToList();
            else { Console.Error.WriteLine("--update needs --all or --pick <blueprint>#<pb>,..."); return 1; }
            if (picks.Count == 0) { Console.WriteLine("Nothing to update."); return 0; }
            var conflicts = picks.Where(m => m.OtherTags.Count > 0).ToList();
            if (conflicts.Count > 0 && !a.Has("--replace-tags"))
            {
                foreach (var c in conflicts) Console.Error.WriteLine("  " + (c.E.RelPath ?? c.E.Name) + " #" + c.Pb + " '" + c.PbName + "' carries " + string.Join(", ", c.OtherTags));
                Console.Error.WriteLine("Add --replace-tags to replace those tags with " + src.PbTag + ".");
                return 2;
            }
            var groups = picks.GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            Console.WriteLine((a.Has("--dry-run") ? "Would update " : "Update ") + picks.Count + " PB(s) in " + groups.Count + " blueprint(s) with " + src.Label + " (one snapshot per blueprint)");
            if (!a.Has("--yes") && !a.Has("--dry-run"))
            {
                if (!Interactive()) { Console.Error.WriteLine("Add --yes to write (snapshot first)."); return 2; }
                Console.Write("Continue? [y/N] ");
                var ans = Console.ReadLine();
                if (ans == null || !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return 2;
            }
            var results = new List<GridUpdateResult>();
            var fam = FamilyLookup(idx);
            var up = new ScriptUpdater(p.S, p.History) { FamilyOf = fam };
            foreach (var g in groups)
            {
                var pbs = g.Select(m => m.Pb).ToList();
                GridUpdateResult r;
                if (src.IsWorkshop) r = WorkshopUpdate.Update(p.History, g.Key, src, pbs, fam(g.Key), a.Has("--dry-run"), g.First().E.RelPath);
                else
                {
                    var o = new UpdateOptions { Codes = new List<string> { src.Code }, DryRun = a.Has("--dry-run"), ReplaceOtherTags = a.Has("--replace-tags"),
                        TagPicks = new Dictionary<string, List<int>> { { src.Code, pbs } } };
                    if (a.Get("--script") != null) o.ScriptPaths = new Dictionary<string, string> { { src.Code, a.Get("--script") } };
                    r = up.Update(g.Key, o);
                }
                results.Add(r);
                Console.WriteLine("  " + r);
            }
            Console.WriteLine(results.Count(r => r.Ok) + " of " + results.Count + " blueprint(s) ok");
            return results.All(r => r.Ok) ? 0 : 1;
        }
    }
}
