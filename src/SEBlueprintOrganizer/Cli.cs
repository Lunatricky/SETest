using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Command line front end. Exit codes: 0 ok, 1 error, 2 needs a decision (--pick / --all / --force), 3 nothing to push to.</summary>
    static partial class Cli
    {
        const string Usage = @"SE Blueprint Organizer (bpo) - Space Engineers blueprints and script updates

  SEBlueprintOrganizer.exe                       open the SE Blueprint Organizer window (the push and watch window is under Tools)
  bpo list [--code FS] [--blueprint NAME]
                                   TEST-* blueprints (or one) and their programmable blocks
  bpo list --name TEXT [--since 2026-12-01|7d] [--sort name|created|changed|size|grids|blocks] [--reverse]
              [--has-pb] [--tagged] [--family F] [--tag T] [--detail] [--no-refresh]
                                   table of ALL blueprints (from the cached index): created, changed, size, grid size, grids, blocks, scripts
  bpo index [--rebuild]         refresh the blueprint index (bpindex.json); only changed blueprints are re-parsed
  bpo push <code> [--blueprint NAME] [--clear-customdata] [--wipe-all-customdata] [--all]
                     [--pick NAME|#INDEX[,...]] [--force] [--script FILE] [--dry-run]
                                   put the deployed script into TEST-<code>-* blueprints (or NAME)
  bpo copy <source> --code FS --setup DockShip [--force]
                                   copy a blueprint folder to TEST-<code>-<setup> (source is left unchanged;
                                   the copy gets a bpo-notes.json with the source's family)
  bpo watch [--clear-customdata]
                                   push automatically after every MDK deploy (Ctrl+C to stop)
  bpo project list              the projects in the list and what their blueprint-organizer.json says
  bpo project add <folder> [--create [--code X] [--name N] [--pb-tag T] [--deploy D] [--sections ""A;B;C""] [--owns-pb-data]]
                                   add a project; --create writes a blueprint-organizer.json first if the folder has none
  bpo project remove <code>     remove a project from the list (deletes nothing)
  bpo roundtrip [--blueprint NAME | --all]
                                   read-only: check a blueprint re-saves byte-identical
  bpo config                    show the data folder, settings.json path and the projects in the list
  bpo migrate [--dry-run] [--app-folder DIR[;DIR]]
                                   one-time move to the current file names: the blueprints' notes files, each project's
                                   manifest, the log and the data files (into data\ next to the exe). --dry-run only
                                   counts. --app-folder also migrates the data files of another copy of the app.
                                   Safe to run twice.
  bpo help

Codes come from each project's blueprint-organizer.json.
--clear-customdata      remove only the Custom Data sections the script's blueprint-organizer.json lists (other scripts' data stays)
--wipe-all-customdata   DANGEROUS: empty the Custom Data of EVERY block in the blueprint
--pick   choose the block(s) when none carries the tag (each gets ' <tag>' appended to its name), or some of several tagged.
         Repeat the flag or pass a comma list: --pick #0,#2   --pick #0 --pick #2
--all    push to every block carrying the tag when there is more than one
--force  overwrite a block whose script carries another code's stamp; with copy, replace an existing TEST- copy (backed up first)
--setup  the <setup> part of TEST-<code>-<setup> (letters, digits and dashes only)
Exit codes: 0 ok, 1 error, 2 needs --pick/--all/--force (or --force to replace an existing copy), 3 no blueprints matched.";

        class Args
        {
            public List<string> Pos = new List<string>();
            public Dictionary<string, string> Flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool Has(string f) { return Flags.ContainsKey(f); }
            public string Get(string f) { string v; return Flags.TryGetValue(f, out v) ? v : null; }
        }

        static readonly HashSet<string> ValueFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "--blueprint", "--pick", "--script", "--code", "--name", "--pb-tag", "--deploy", "--sections", "--since", "--sort", "--setup", "--app-folder" };

        static Args Parse(IEnumerable<string> raw)
        {
            var a = new Args();
            var list = raw.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                if (!t.StartsWith("--")) { a.Pos.Add(t); continue; }
                if (ValueFlags.Contains(t) || MoreValueFlags.Contains(t, StringComparer.OrdinalIgnoreCase) || OrgValueFlags.Contains(t, StringComparer.OrdinalIgnoreCase) || FindValueFlags.Contains(t, StringComparer.OrdinalIgnoreCase))
                {
                    if (i + 1 >= list.Count) throw new ArgumentException(t + " needs a value");
                    var v = list[++i];
                    string prev;
                    if (RepeatFlags.Contains(t, StringComparer.OrdinalIgnoreCase) && a.Flags.TryGetValue(t, out prev) && !string.IsNullOrEmpty(prev))
                        a.Flags[t] = prev + "," + v;
                    else a.Flags[t] = v;
                }
                else if (t.Equals("--clear-customdata", StringComparison.OrdinalIgnoreCase))
                {
                    string v = "manifest";
                    if (i + 1 < list.Count && new[] { "manifest", "targets", "all", "none" }.Contains(list[i + 1].ToLowerInvariant())) v = list[++i].ToLowerInvariant();
                    if (v == "all") throw new ArgumentException("--clear-customdata no longer takes 'all'. Use --wipe-all-customdata to empty every block's Custom Data.");
                    a.Flags[t] = v == "none" ? "none" : "manifest";
                }
                else a.Flags[t] = "";
            }
            return a;
        }

        static CustomDataMode ParseCd(Args a, string fallback = "none")
        {
            if (a.Has("--wipe-all-customdata")) return CustomDataMode.WipeAll;
            switch ((a.Get("--clear-customdata") ?? fallback ?? "none").ToLowerInvariant())
            {
                case "manifest": return CustomDataMode.Manifest;
                case "wipe-all": return CustomDataMode.WipeAll;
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
                    case "help": case "-h": case "--help": case "/?": Console.WriteLine(Usage + UsageMore + UsageOrganizer + UsageFind); return 0;
                    case "config": return Config(s);
                    case "migrate": return MigrateCmd(s, a);
                    case "project": return ProjectCmd(s, a);
                    case "list": return IsTableMode(a) ? Table(p, a) : List(p, a);
                    case "index": return IndexCmd(p, a);
                    case "push": return Push(p, a);
                    case "copy": return CopyCmd(p, a);
                    case "watch": return Watch(s, p, a);
                    case "roundtrip": return RoundTrip(p, a);
                    default:
                        {
                            bool handled;
                            var rc = MoreCommand(argv[0].ToLowerInvariant(), p, a, out handled);
                            if (handled) return rc;
                            rc = OrganizerCommand(argv[0].ToLowerInvariant(), p, a, out handled);
                            if (handled) return rc;
                            Console.Error.WriteLine("Unknown command '" + argv[0] + "'.\n\n" + Usage + UsageMore + UsageOrganizer); return 1;
                        }
                }
            }
            catch (Exception ex) { Log.Error(ex.Message); return 1; }
        }

        static int MigrateCmd(AppSettings s, Args a)
        {
            bool dry = a.Has("--dry-run");
            var folders = new List<string> { Program.ExeDir };
            if (a.Get("--app-folder") != null) folders.AddRange(a.Get("--app-folder").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
            Console.WriteLine((dry ? "DRY RUN (nothing is renamed)" : "Migrating") + ": blueprints in " + AppSettings.Expand(s.BlueprintsDir) + ", " + Plural.N(s.ProjectFolders.Count, "project folder") + " from settings.json, app folders: " + string.Join("; ", folders));
            var r = Migration.Run(s, dry, folders);
            foreach (var i in r.Items.Where(x => x.Kind != "notes" || x.Status != (dry ? "would rename" : "renamed") || a.Has("--detail")))
                Console.WriteLine("  " + i.Status.PadRight(13) + i.Kind.PadRight(9) + i.From + (i.To != null ? "  ->  " + i.To : "") + (i.Message != null ? "   (" + i.Message + ")" : ""));
            Console.WriteLine();
            string verb = dry ? "would be renamed" : "renamed";
            Console.WriteLine("notes files:       " + r.Done("notes") + " " + verb + " (" + Plural.N(r.BlueprintFolders, "blueprint folder") + " looked at), " + r.Count("notes", "conflict") + " conflicts, " + r.Count("notes", "failed") + " failed");
            Console.WriteLine("project manifests: " + r.Done("manifest") + " " + verb + " (" + Plural.N(r.ProjectFolders, "project folder") + " looked at), " + r.Count("manifest", "conflict") + " conflicts, " + r.Count("manifest", "failed") + " failed");
            Console.WriteLine("other data files:  " + r.Done("file") + " " + verb + ", " + r.Count("file", "conflict") + " conflicts, " + r.Count("file", "failed") + " failed");
            if (r.IndexRefreshed) Console.WriteLine("bpindex.json:      refreshed; " + Plural.N(r.IndexMissingNotes ?? 0, "blueprint") + " with a missing notes file");
            if (!dry) { Directory.CreateDirectory(AppPaths.DataDir); Log.Init(AppPaths.LogPath); Log.Info("bpo migrate: " + r.Done("notes") + " notes files, " + r.Done("manifest") + " manifests, " + r.Done("file") + " other files renamed or moved"); }
            if (!dry && r.Done("manifest") > 0) Console.WriteLine("The renamed manifests are uncommitted changes in their repos (the old file shows as deleted, the new one as untracked); commit them there when you are ready.");
            if (r.Failed > 0) return 1;
            return r.Conflicts > 0 ? 2 : 0;
        }

        static int Config(AppSettings s)
        {
            Console.WriteLine("data:     " + AppPaths.DataDir + (AppPaths.UsedFallback ? "  (program folder not writable)" : ""));
            Console.WriteLine("settings: " + Program.SettingsPath);
            Console.WriteLine("log:      " + Log.FilePath);
            Console.WriteLine("blueprints: " + AppSettings.Expand(s.BlueprintsDir));
            Console.WriteLine("snapshots:  " + System.IO.Path.Combine(AppSettings.Expand(s.BlueprintsDir), ".history"));
            Console.WriteLine("deploys:    " + AppSettings.Expand(s.IngameScriptsDir));
            return ProjectList(s);
        }

        static int ProjectList(AppSettings s)
        {
            foreach (var d in s.Projects)
            {
                var g = Git.Get(d.RepoPath, s.GitExe);
                Console.WriteLine();
                Console.WriteLine(d.Code.PadRight(4) + d.Name + "   pb tag " + d.PbTag);
                Console.WriteLine("    folder:  " + d.Folder);
                Console.WriteLine("    repo:    " + d.RepoPath + "  [" + g.Short + "]");
                Console.WriteLine("    deploy:  " + d.DeployPath + (d.DeployExists ? "" : "  (missing)"));
                Console.WriteLine("    custom data: " + (d.OwnsWholePb ? "owns the whole PB Custom Data (not INI)" + (d.Sections.Count > 0 ? "; plus " : "") : "") + (d.Sections.Count > 0 ? string.Join(", ", d.Sections.Select(x => "[" + x + "]")) : (d.OwnsWholePb ? "" : "none (script does not use Custom Data)")));
                if (!string.IsNullOrEmpty(d.Note)) Console.WriteLine("    note:    " + d.Note);
            }
            foreach (var e in s.ProjectErrors)
            {
                Console.WriteLine();
                Console.WriteLine("(not loaded) " + e.Key + "   " + e.Value);
            }
            if (s.Projects.Count == 0 && s.ProjectErrors.Count == 0) Console.WriteLine("No projects open. Add one with: bpo project add <folder>");
            return 0;
        }

        static int ProjectCmd(AppSettings s, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list": return ProjectList(s);
                case "find": return ProjectFindCmd(s, a);
                case "remove": case "close":
                    if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo project remove <code>"); return 1; }
                    if (!s.RemoveProject(a.Pos[1])) { Console.Error.WriteLine("No project '" + a.Pos[1] + "' in the list."); return 1; }
                    Console.WriteLine("Removed " + a.Pos[1] + " from the list. Nothing was deleted.");
                    return 0;
                case "add": case "open":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo project add <folder> [--create ...]"); return 1; }
                        var folder = Path.GetFullPath(AppSettings.Expand(a.Pos[1]));
                        if (!Directory.Exists(folder)) { Console.Error.WriteLine("Folder not found: " + folder); return 1; }
                        var mp = Manifest.PathIn(folder);
                        if (!File.Exists(mp))
                        {
                            if (!a.Has("--create"))
                            {
                                bool found;
                                var g = Manifest.Guess(folder, s, out found);
                                Console.Error.WriteLine("No " + Manifest.FileName + " in " + folder + ".");
                                Console.Error.WriteLine("Create one with: bpo project add \"" + folder + "\" --create   (guess: code " + g.Code + ", name '" + g.Name + "', deploy '" + g.Deploy + "'" + (found ? "" : ", deploy not found yet") + ")");
                                return 1;
                            }
                            bool df;
                            var m = Manifest.Guess(folder, s, out df);
                            if (a.Get("--code") != null) { m.Code = a.Get("--code").ToUpperInvariant(); m.PbTag = "[" + m.Code + "]"; }
                            if (a.Get("--name") != null) m.Name = a.Get("--name");
                            if (a.Get("--pb-tag") != null) m.PbTag = a.Get("--pb-tag");
                            if (a.Get("--deploy") != null) m.Deploy = a.Get("--deploy");
                            if (a.Get("--sections") != null) m.CustomData = a.Get("--sections").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                            m.OwnsWholePbCustomData = a.Has("--owns-pb-data");
                            var err = m.Validate();
                            if (err != null) { Console.Error.WriteLine("Cannot create " + Manifest.FileName + ": " + err); return 1; }
                            m.Save(mp);
                            Console.WriteLine("Wrote " + mp + " (not committed; commit it in the project's repo when you are happy with it)");
                        }
                        string error;
                        var p = s.AddProject(folder, out error);
                        if (p == null) { Console.Error.WriteLine(error); return 1; }
                        Console.WriteLine("Opened " + p.Code + " · " + p.Name + (p.DeployExists ? "" : "   (no deploy at " + p.DeployPath + " yet)"));
                        return 0;
                    }
                default:
                    Console.Error.WriteLine("Unknown project command '" + sub + "'. Use list, add or remove."); return 1;
            }
        }

        static void PrintBlocks(IEnumerable<PbInfo> blocks, string tag)
        {
            foreach (var pb in blocks)
                Console.WriteLine(string.Format("    #{0,-3} {1,-40} {2,-34} script: {3}{4}", pb.Index, "\"" + pb.Name + "\"", (pb.Projected ? "in: " : "grid: ") + pb.Grid, pb.ScriptSummary,
                    tag != null && pb.HasTag(tag) ? "   <- tagged" : ""));
        }

        static bool IsTableMode(Args a)
        {
            return a.Has("--name") || a.Has("--family") || a.Has("--tag") || a.Has("--since") || a.Has("--sort") || a.Has("--all") || a.Has("--has-pb") || a.Has("--tagged") || a.Has("--reverse") || a.Has("--detail") || a.Has("--no-refresh");
        }

        static BlueprintIndex OpenIndex(Pusher p)
        {
            return BlueprintIndex.LoadCache(AppPaths.IndexPath, p.BlueprintsDir);
        }

        static int IndexCmd(Pusher p, Args a)
        {
            var cache = AppPaths.IndexPath;
            if (a.Has("--rebuild") && File.Exists(cache)) File.Delete(cache);
            var idx = OpenIndex(p);
            var st = idx.Refresh();
            Console.WriteLine(st.ToString());
            return 0;
        }

        static bool ParseSince(string v, out DateTime since)
        {
            var m = System.Text.RegularExpressions.Regex.Match(v.Trim(), @"^(\d+)\s*([hdw])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success)
            {
                double n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var u = char.ToLowerInvariant(m.Groups[2].Value[0]);
                since = DateTime.Now - TimeSpan.FromHours(u == 'h' ? n : u == 'd' ? n * 24 : n * 168);
                return true;
            }
            return DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out since);
        }

        class TRow { public BpEntry E; public string Scripts; public int Tagged; }

        static int Table(Pusher p, Args a)
        {
            DateTime since = DateTime.MinValue;
            if (a.Get("--since") != null && !ParseSince(a.Get("--since"), out since)) { Console.Error.WriteLine("--since: use a date like 2026-12-01 or a span like 7d, 12h, 2w"); return 1; }
            var sort = (a.Get("--sort") ?? "changed").ToLowerInvariant();
            if (!new[] { "name", "created", "changed", "size", "grids", "blocks", "gridsize" }.Contains(sort)) { Console.Error.WriteLine("--sort: name, created, changed, size, grids, blocks or gridsize"); return 1; }
            var idx = OpenIndex(p);
            if (!a.Has("--no-refresh") || idx.Entries.Count == 0) idx.Refresh();
            var all = idx.Entries;
            var rows = all.Where(e => a.Get("--name") == null || e.Name.IndexOf(a.Get("--name"), StringComparison.OrdinalIgnoreCase) >= 0)
                          .Where(e => e.Changed >= since)
                          .Where(e => a.Get("--family") == null || string.Equals(e.Family, a.Get("--family"), StringComparison.OrdinalIgnoreCase))
                          .Where(e => a.Get("--tag") == null || CommaList(a.Get("--tag")).All(t => e.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
                          .Select(e => { int t, u; var sc = e.ScriptsText(p.S.Projects, out t, out u); return new TRow { E = e, Scripts = sc, Tagged = t }; })
                          .Where(r => !(a.Has("--has-pb") || a.Has("--all")) || r.E.HasPb)
                          .Where(r => !a.Has("--tagged") || r.Tagged > 0).ToList();
            IOrderedEnumerable<TRow> ordered;
            switch (sort)
            {
                case "name": ordered = rows.OrderBy(r => r.E.Name, StringComparer.OrdinalIgnoreCase); break;
                case "created": ordered = rows.OrderByDescending(r => r.E.CreatedTicks); break;
                case "size": ordered = rows.OrderByDescending(r => r.E.FolderBytes); break;
                case "grids": ordered = rows.OrderByDescending(r => r.E.Grids); break;
                case "blocks": ordered = rows.OrderByDescending(r => r.E.Blocks); break;
                case "gridsize": ordered = rows.OrderBy(r => r.E.GridSize); break;
                default: ordered = rows.OrderByDescending(r => r.E.SbcTicks); break;
            }
            var list = ordered.ToList();
            if (a.Has("--reverse")) list.Reverse();
            Console.WriteLine(string.Format("{0,-44} {1,-16} {2,-16} {3,9} {4,-6} {5,5} {6,7}  {7}", "Name", "Created", "Last changed", "Size", "Grid", "Grids", "Blocks", "Scripts"));
            foreach (var r in list)
            {
                var e = r.E;
                var nm = e.Name.Length > 44 ? e.Name.Substring(0, 43) + "…" : e.Name;
                Console.WriteLine(string.Format("{0,-44} {1,-16} {2,-16} {3,9} {4,-6} {5,5} {6,7}  {7}", nm, e.Created.ToString("yyyy-MM-dd HH:mm"), e.Changed.ToString("yyyy-MM-dd HH:mm"),
                    BlueprintIndex.FormatBytes(e.FolderBytes), e.GridSize, e.Grids, e.Blocks, e.Error != null ? "ERROR " + e.Error : r.Scripts));
                if (a.Has("--detail"))
                {
                    Console.WriteLine("      family " + e.Family + (e.Canonical ? " ★" : "") + (e.HasSidecar ? "  (notes file" + (e.Version != null ? " " + e.Version : "") + ")" : e.SidecarMissing ? "  (Notes file missing: bpo notes restore)" : "  (from name)") + (e.Tags.Count > 0 ? "  tags " + e.TagsText : ""));
                    foreach (var pb in e.Pbs) Console.WriteLine("      PB \"" + pb.Name + "\"  " + (pb.Stamp ?? "(no stamp)") + (pb.Projected ? "  [in " + pb.Projection + "]" : ""));
                }
            }
            Console.WriteLine(list.Count + " of " + all.Count + " blueprints");
            return 0;
        }

        static int List(Pusher p, Args a)
        {
            var code = a.Get("--code");
            var lp = code != null ? p.S.Find(code) : null;
            var ltag = lp != null ? lp.PbTag : null;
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
                    var bp = BlueprintFile.ReadInfo(d);
                    if (bp.Error != null) throw new System.Exception(bp.Error);
                    Console.WriteLine(bp.Name + "  (" + Plural.N(bp.Grids, "grid") + ", " + Plural.N(bp.Pbs.Count, "programmable block") + (File.Exists(Path.Combine(d, "bp.sbcB5")) ? ", has bp.sbcB5" : "") + ")");
                    PrintBlocks(bp.Pbs, ltag);
                }
                catch (Exception ex) { Console.WriteLine(Path.GetFileName(d) + "  ERROR " + ex.Message); }
            }
            return 0;
        }

        class CliDecider : IPushDecider
        {
            public string Pick; public bool All; public bool Force;

            static IEnumerable<string> Tokens(string raw)
            {
                if (string.IsNullOrEmpty(raw)) yield break;
                foreach (var p in raw.Split(','))
                {
                    var s = p.Trim();
                    if (s.Length > 0) yield return s;
                }
            }

            PbBlock MatchOne(string token, BlueprintFile bp, IList<PbBlock> from)
            {
                int idx;
                if (token.StartsWith("#") && int.TryParse(token.Substring(1), out idx))
                {
                    var b = from.FirstOrDefault(x => x.Index == idx);
                    if (b == null) Console.Error.WriteLine("  --pick " + token + " is not in " + bp.Name + ".");
                    return b;
                }
                var exact = from.Where(b => string.Equals(b.DisplayName, token, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count == 1) return exact[0];
                var part = from.Where(b => b.DisplayName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (part.Count == 1) return part[0];
                if (exact.Count + part.Count > 1) Console.Error.WriteLine("  --pick \"" + token + "\" matches several blocks in " + bp.Name + "; use --pick #<index>.");
                else Console.Error.WriteLine("  --pick \"" + token + "\" matches no block in " + bp.Name + ".");
                return null;
            }

            List<PbBlock> Match(BlueprintFile bp, IList<PbBlock> from)
            {
                var list = new List<PbBlock>();
                var seen = new HashSet<int>();
                bool any = false, ok = true;
                foreach (var t in Tokens(Pick))
                {
                    any = true;
                    var b = MatchOne(t, bp, from);
                    if (b == null) { ok = false; continue; }
                    if (seen.Add(b.Index)) list.Add(b);
                }
                if (!ok) return null;
                return any && list.Count > 0 ? list : null;
            }

            public List<PbBlock> PickUntagged(BlueprintFile bp, string tag)
            {
                var m = Match(bp, bp.Pbs);
                if (m != null) return m;
                Console.WriteLine("  No block tagged " + tag + " in " + bp.Name + ". Programmable blocks:");
                PrintBlocks(bp.Pbs.Select(PbInfo.From), tag);
                Console.WriteLine("  Re-run with --pick \"<name>\" or --pick #<index> (comma list or repeated --pick); each block gets ' " + tag + "' added to its name.");
                return null;
            }

            public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string tag, List<PbBlock> tagged)
            {
                if (All) return tagged;
                var m = Match(bp, tagged);
                if (m != null) return m;
                Console.WriteLine("  " + tagged.Count + " blocks are tagged " + tag + " in " + bp.Name + ":");
                PrintBlocks(tagged.Select(PbInfo.From), tag);
                Console.WriteLine("  Re-run with --all, or --pick #0,#2 to choose some.");
                return null;
            }

            public bool ConfirmOverwrite(BlueprintFile bp, IList<PbBlock> others, string code)
            {
                if (Force)
                {
                    foreach (var pb in others)
                        Log.Warn(bp.Name + ": overwriting " + pb.StampCode + " script in '" + pb.DisplayName + "' (--force)");
                    return true;
                }
                foreach (var pb in others)
                    Console.WriteLine("  '" + pb.DisplayName + "' in " + bp.Name + " holds a " + pb.StampCode + " script: " + pb.StampText + ".");
                Console.WriteLine("  Re-run with --force to overwrite " + (others.Count == 1 ? "it" : "them") + ".");
                return false;
            }
        }

        static int CopyCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1 || a.Get("--code") == null || a.Get("--setup") == null)
            { Console.Error.WriteLine("Usage: bpo copy <source> --code FS --setup DockShip [--force]. See bpo help."); return 1; }
            try
            {
                var r = p.CopyToTest(a.Pos[0], a.Get("--code"), a.Get("--setup"), a.Has("--force"));
                Console.WriteLine(r);
                return 0;
            }
            catch (CopyExistsException ex)
            {
                Console.Error.WriteLine("  " + ex.Message);
                return 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        static int Push(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo push <code> [options]. See bpo help."); return 1; }
            var o = new PushOptions
            {
                Code = a.Pos[0].ToUpperInvariant(),
                Blueprint = a.Get("--blueprint"),
                CustomData = ParseCd(a),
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
            if (a.Has("--wipe-all-customdata")) { Console.Error.WriteLine("The watcher never wipes all Custom Data unattended. Use --clear-customdata (script's own sections only)."); return 1; }
            var w = new DeployWatcher(s, p) { CustomData = a.Has("--wipe-all-customdata") ? CustomDataMode.None : ParseCd(a, s.WatcherCustomData) };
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
