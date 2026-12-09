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
Workshop scripts, project finder, find blueprints:
  bpo workshop [--titles-from-steam]
                                   subscribed workshop scripts (Steam libraries > steamapps\workshop\content\244850\<id>\Script.cs);
                                   --titles-from-steam asks the public Steam web API for the titles (only the ids are sent)
  bpo workshop links [<ws:<id> | title>]   recorded workshop links (notes file bpo-notes.json workshopLinks) with their state
  bpo workshop link <ws:<id> | title> <blueprint>#<pb>[,<blueprint>#<pb>...] [--dry-run]
                                   record that these PBs use the workshop script (notes file only: no bp.sbc write, no snapshot)
  bpo workshop unlink <ws:<id> | title> [<blueprint>[#<pb>],...] [--yes] [--dry-run]
                                   remove recorded links (all of the script's links when no blueprint is given)
  bpo workshop update-linked <ws:<id> | title> [--include-changed] [--yes] [--dry-run]
                                   write the current Script.cs into the linked PBs whose workshop script changed (snapshot per blueprint)
  bpo project find [<root>]       MDK script projects under <root> (default: last used, else %USERPROFILE%\source\repos)
  bpo find-blueprints <CODE | ws:<id> | <workshop title>> [--min 0.3] [--script <file>]
                                   PBs running the script: exact (whitespace ignored), build stamp, tag, or similar (older
                                   versions; confidence from code and identifier fingerprints cached in the index)
  bpo find-blueprints ... --update [--all | --pick Ships/Bushy#0,Other#2] [--include-possible] [--replace-tags] [--yes] [--dry-run]
                                   --all = the default selects (exact/stamp/likely/tagged, never another project's tag).
                                   Local project: tags the picked PBs (default name + tag) and runs Update scripts in one pass.
                                   Workshop script: writes Script.cs into the picked PBs and records the link in the notes file.
  bpo find-blueprints <ws:...> --mark [--all | --pick ...] [--include-possible] [--dry-run]
                                   record the link of the picked PBs in the notes file only (no bp.sbc write, no snapshot)
  bpo find-blueprints --all-workshop [--mark | --update] [--include-possible] [--yes] [--dry-run]
                                   every blueprint against every subscribed workshop script in one pass, grouped by script. Without --mark /
                                   --update it only lists (read-only). --mark / --update act on the default selects (exact, likely, linked
                                   scripts that changed; a PB several scripts match goes to the best one); --include-possible adds the possible ones.
                                   Prints a note first when copies or nested projections are in the library (bpo dupes, bpo projections --library).
";

        static readonly string[] FindValueFlags = { "--min", "--pick", "--script" };

        internal static string TitlesPath { get { return AppPaths.TitlesPath; } }

        internal static WorkshopScan ScanWorkshop(AppSettings s)
        {
            var dirs = s.WorkshopContentDirs != null && s.WorkshopContentDirs.Count > 0 ? s.WorkshopContentDirs.Select(AppSettings.Expand).ToList() : null;
            return WorkshopScripts.Scan(null, dirs, TitlesPath);
        }

        static int WorkshopCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "";
            if (sub == "links" || sub == "list-links" || sub == "link" || sub == "unlink" || sub == "update-linked") return WorkshopLinksCmd(p, a, sub == "list-links" ? "links" : sub);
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
            Console.WriteLine(Plural.N(found.Count, "project") + ", " + found.Count(f => f.Added) + " already open, " + found.Count(f => f.HasManifest) + " with a manifest. Add one with: bpo project add <folder> [--create]");
            return 0;
        }

        /// <summary>"Ships/Bushy#0,Other" -> (blueprint dir, pb or -1 for the whole blueprint).</summary>
        static string WsArg(string x) { return x.StartsWith("ws:", StringComparison.OrdinalIgnoreCase) ? x : "ws:" + x; }

        static List<KeyValuePair<string, int>> ParseBpPicks(Pusher p, BlueprintIndex idx, string list)
        {
            var res = new List<KeyValuePair<string, int>>();
            foreach (var part in (list ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = part.Trim();
                var h = t.LastIndexOf('#');
                int n = -1;
                if (h >= 0 && int.TryParse(t.Substring(h + 1), out n)) t = t.Substring(0, h).Trim();
                else n = -1;
                res.Add(new KeyValuePair<string, int>(FindBp(p, idx, t), n));
            }
            return res;
        }

        static int WorkshopLinksCmd(Pusher p, Args a, string sub)
        {
            WorkshopScan scan;
            var idx = LibIndex(p, a);
            if (sub == "links")
            {
                scan = ScanWorkshop(p.S);
                var filter = a.Pos.Count > 1 ? ResolveScript(p, WsArg(a.Pos[1]), null, out scan) : null;
                var ids = idx.Entries.Where(e => e.Sidecar != null).SelectMany(e => WorkshopLinks.Of(e.Sidecar)).Select(l => l.WorkshopId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (filter != null) ids = ids.Where(x => string.Equals(x, filter.Workshop.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (ids.Count == 0) { Console.WriteLine("No recorded workshop links" + (filter != null ? " for " + filter.Label : "") + "."); return 0; }
                int total = 0;
                foreach (var id in ids.OrderBy(x => x))
                {
                    var w = scan.Scripts.FirstOrDefault(x => x.Id == id);
                    string hash = null, title = null;
                    if (w != null) { try { hash = ScriptMatch.ExactHash(w.ReadText()); title = w.Title; } catch { } }
                    var links = WorkshopLinks.Linked(idx.Entries, id, hash);
                    if (title == null) title = links.Select(l => l.Link.Title).FirstOrDefault(x => x != null) ?? ("workshop " + id);
                    Console.WriteLine(title + " (workshop " + id + ")" + (w == null ? "  [not subscribed / not found]" : "") + ": " + Plural.N(links.Count, "linked PB") + " in " + Plural.N(links.Select(l => l.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "blueprint"));
                    Console.WriteLine("  " + "BLUEPRINT".PadRight(44) + "PB".PadRight(30) + "STATE".PadRight(36) + "LINKED (UTC)  HOW");
                    foreach (var l in links)
                        Console.WriteLine("  " + Trunc(l.E.RelPath ?? l.E.Name, 42).PadRight(44) + Trunc(l.Pb >= 0 ? "#" + l.Pb + " " + (l.PbInfo != null ? l.PbInfo.Name : "") : "#" + l.Link.Pb + " " + l.Link.Name, 28).PadRight(30) +
                            l.StateText.PadRight(36) + (l.Link.LinkedAt ?? "").PadRight(22) + (l.Link.How ?? ""));
                    total += links.Count;
                }
                Console.WriteLine(Plural.N(total, "recorded link") + " for " + Plural.N(ids.Count, "workshop script"));
                return 0;
            }

            if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo workshop " + sub + " <ws:<id> | title> ..."); return 1; }
            var src = ResolveScript(p, WsArg(a.Pos[1]), null, out scan);
            bool dry = a.Has("--dry-run");
            if (sub == "link")
            {
                if (a.Pos.Count < 3) { Console.Error.WriteLine("Usage: bpo workshop link <ws:<id> | title> <blueprint>#<pb>[,...]"); return 1; }
                int bad = 0;
                foreach (var g in ParseBpPicks(p, idx, a.Pos[2]).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                {
                    if (g.Any(x => x.Value < 0)) { Console.Error.WriteLine("Give the PB number: <blueprint>#<pb>"); bad++; continue; }
                    var lc = WorkshopLinks.Link(g.Key, src.Workshop.Id, src.Title, g.Select(x => x.Value).ToList(), "marked", dry, p.History);
                    Console.WriteLine("  " + lc);
                    if (!lc.Ok) bad++;
                }
                return bad == 0 ? 0 : 1;
            }
            if (sub == "unlink")
            {
                var targets = new List<KeyValuePair<string, List<int>>>();
                if (a.Pos.Count > 2)
                {
                    foreach (var g in ParseBpPicks(p, idx, string.Join(",", a.Pos.Skip(2))).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                        targets.Add(new KeyValuePair<string, List<int>>(g.Key, g.Any(x => x.Value < 0) ? null : g.Select(x => x.Value).ToList()));
                }
                else
                    foreach (var e in idx.Entries.Where(e => WorkshopLinks.Of(e.Sidecar).Any(l => string.Equals(l.WorkshopId, src.Workshop.Id, StringComparison.OrdinalIgnoreCase))))
                        targets.Add(new KeyValuePair<string, List<int>>(e.Path, null));
                if (targets.Count == 0) { Console.WriteLine("No recorded links for " + src.Label + "."); return 0; }
                foreach (var t in targets) Console.WriteLine("  " + (idx.Find(t.Key) != null ? idx.Find(t.Key).RelPath : t.Key) + (t.Value != null ? " " + string.Join(", ", t.Value.Select(x => "#" + x)) : " (all links)"));
                if (!dry && !a.Has("--yes"))
                {
                    if (!Interactive()) { Console.Error.WriteLine("Add --yes to remove the links (notes file only)."); return 2; }
                    Console.Write("Remove these links? [y/N] ");
                    var ans = Console.ReadLine();
                    if (ans == null || !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return 2;
                }
                int bad = 0;
                foreach (var t in targets) { var lc = WorkshopLinks.Unlink(t.Key, src.Workshop.Id, t.Value, dry, p.History); Console.WriteLine("  " + lc); if (!lc.Ok) bad++; }
                return bad == 0 ? 0 : 1;
            }
            // update-linked
            {
                var links = WorkshopLinks.Linked(idx.Entries, src.Workshop.Id, ScriptMatch.ExactHash(src.Text));
                if (links.Count == 0) { Console.WriteLine("No recorded links for " + src.Label + "."); return 0; }
                foreach (var l in links)
                    Console.WriteLine("  " + Trunc(l.E.RelPath ?? l.E.Name, 42).PadRight(44) + ("#" + (l.Pb >= 0 ? l.Pb : l.Link.Pb)).PadRight(6) + l.StateText);
                var todo = links.Where(l => l.State == WsLinkState.ScriptUpdated || (a.Has("--include-changed") && l.State == WsLinkState.CodeChanged)).ToList();
                Console.WriteLine(Plural.N(links.Count, "linked PB") + ": " + todo.Count + " to update, " + links.Count(l => l.State == WsLinkState.Current) + " up to date, " +
                    links.Count(l => l.State == WsLinkState.CodeChanged) + " code changed" + (a.Has("--include-changed") ? " (included)" : " (left alone; --include-changed)") + ", " + links.Count(l => l.State == WsLinkState.PbMissing) + " PB missing");
                if (todo.Count == 0) return 0;
                if (!dry && !a.Has("--yes"))
                {
                    if (!Interactive()) { Console.Error.WriteLine("Add --yes to write (snapshot first)."); return 2; }
                    Console.Write("Continue? [y/N] ");
                    var ans = Console.ReadLine();
                    if (ans == null || !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return 2;
                }
                var fam = FamilyLookup(idx);
                int bad = 0, n = 0;
                foreach (var g in todo.GroupBy(l => l.E.Path, StringComparer.OrdinalIgnoreCase))
                {
                    var r = WorkshopUpdate.Update(p.History, g.Key, src, g.Select(l => l.Pb).ToList(), fam(g.Key), dry, g.First().E.RelPath);
                    Console.WriteLine("  " + r);
                    n++; if (!r.Ok) bad++;
                }
                Console.WriteLine((n - bad) + " of " + Plural.N(n, "blueprint") + " ok");
                return bad == 0 ? 0 : 1;
            }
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

        static int FindAllWorkshopCmd(Pusher p, Args a)
        {
            var scan = ScanWorkshop(p.S);
            if (scan.Scripts.Count == 0) { Console.Error.WriteLine("No subscribed workshop scripts found (" + (scan.Note ?? scan.Summary) + ")."); return 1; }
            var idx = LibIndex(p, a);
            var advice = CleanupAdvice.For(idx.Entries);
            if (advice.Any) Console.WriteLine("NOTE: " + advice.Message + "  (bpo dupes, bpo projections --library, bpo clean-projections --library)");
            var res = BulkWorkshop.FindAll(idx.Entries, scan.Scripts, p.S.Projects, (i, n, t) => { if (i % 25 == 0 || i == n) Console.Error.WriteLine("  scanned " + i + " of " + n + " workshop scripts"); });
            foreach (var fr in res.Results)
            {
                Console.WriteLine();
                Console.WriteLine(fr.Script.Title + "  (workshop " + fr.Script.Workshop.Id + ")  " + Plural.N(fr.Matches.Count, "PB") + " in " + Plural.N(fr.Blueprints, "blueprint"));
                foreach (var m in fr.Matches)
                {
                    var state = new List<string>();
                    if (m.Current && m.Linked == null) state.Add("same code, not linked");
                    if (m.Linked != null) state.Add(m.Linked.StateText);
                    if (!m.BestForPb) state.Add("better match: " + m.BetterScript);
                    if (m.OtherLinks.Count > 0) state.Add("linked to " + string.Join(", ", m.OtherLinks));
                    Console.WriteLine("  " + (GridFinder.DefaultTick(m, true) ? "[x]   " : "[ ]   ") + Trunc(m.E.RelPath ?? m.E.Name, 42).PadRight(44) + Trunc("#" + m.Pb + " " + m.PbName + (m.Projection != null ? " (projected)" : ""), 32).PadRight(34) + Trunc(m.Match.Text, 44).PadRight(46) + string.Join(", ", state));
                }
            }
            Console.WriteLine();
            Console.WriteLine(res.Summary);
            foreach (var s in res.Skipped) Console.Error.WriteLine("  skipped " + s);
            if (!a.Has("--mark") && !a.Has("--update")) return 0;
            var picks = res.Results.SelectMany(fr => fr.Matches.Where(m => GridFinder.DefaultTick(m, true) || (a.Has("--include-possible") && m.BestForPb && m.OtherTags.Count == 0 && m.OtherLinks.Count == 0 && !(m.Linked != null && m.Linked.State == WsLinkState.PbMissing) && m.Match.Kind == ScriptMatch.Kind.Similar && m.Linked == null))
                .Select(m => new BulkPick { Script = fr.Script, M = m })).ToList();
            if (picks.Count == 0) { Console.WriteLine("Nothing to " + (a.Has("--mark") ? "link" : "update") + "."); return 0; }
            var bps = picks.Select(x => x.M.E.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var dry = a.Has("--dry-run");
            Console.WriteLine((dry ? "Would " : "") + (a.Has("--mark") ? "record " + Plural.N(picks.Count, "link") + " (notes files only)" : "update " + Plural.N(picks.Count, "PB") + " (one snapshot per blueprint and script)") + " in " + Plural.N(bps, "blueprint") + " for " + Plural.N(picks.Select(x => x.Script.Workshop.Id).Distinct().Count(), "workshop script"));
            if (a.Has("--update") && !a.Has("--yes") && !dry)
            {
                if (!Interactive()) { Console.Error.WriteLine("Add --yes to write (snapshot first)."); return 2; }
                Console.Write("Continue? [y/N] ");
                var ans = Console.ReadLine();
                if (ans == null || !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return 2;
            }
            p.History.FamilyOf = FamilyLookup(idx);
            var results = a.Has("--mark") ? BulkWorkshop.Link(p.History, picks, dry) : BulkWorkshop.Update(p.History, picks, dry);
            foreach (var r in results) Console.WriteLine("  " + r);
            Console.WriteLine(results.Count(r => r.Ok) + " of " + results.Count + " ok");
            return results.All(r => r.Ok) ? 0 : 1;
        }

        static int FindGridsCmd(Pusher p, Args a)
        {
            if (a.Has("--all-workshop")) return FindAllWorkshopCmd(p, a);
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo find-blueprints <CODE | ws:<id>> [--min 0.3] [--update ...]"); return 1; }
            WorkshopScan scan;
            var src = ResolveScript(p, a.Pos[0], a.Get("--script"), out scan);
            double min = ScriptMatch.Possible;
            if (a.Get("--min") != null) min = double.Parse(a.Get("--min"), System.Globalization.CultureInfo.InvariantCulture);
            var idx = LibIndex(p, a);
            var res = GridFinder.Find(idx.Entries, src, p.S.Projects, min);
            Console.WriteLine("Find blueprints using " + src.Label + "  (" + src.Text.Length.ToString("N0") + " chars, " + src.Sig.ShingleCount + " code shingles, " + src.Sig.IdentCount + " identifiers)");
            Console.WriteLine("SEL   " + "BLUEPRINT".PadRight(44) + "PB".PadRight(34) + "MATCH".PadRight(46) + "STATE");
            foreach (var m in res.Matches)
            {
                var state = new List<string>();
                if (m.Tagged) state.Add("tagged");
                if (m.OtherTags.Count > 0) state.Add("tag " + string.Join(",", m.OtherTags));
                if (m.Stamp != null) state.Add("stamp " + m.Stamp);
                if (m.Current) state.Add("current");
                if (m.Linked != null) state.Add(m.Linked.StateText);
                if (m.OtherLinks.Count > 0) state.Add("linked to " + string.Join(", ", m.OtherLinks));
                Console.WriteLine((GridFinder.DefaultTick(m, src.IsWorkshop) ? "[x]   " : "[ ]   ") + Trunc(m.E.RelPath ?? m.E.Name, 42).PadRight(44) + Trunc("#" + m.Pb + " " + m.PbName + (m.Projection != null ? " (projected)" : ""), 32).PadRight(34) + Trunc(m.Match.Text, 44).PadRight(46) + string.Join(", ", state));
            }
            Console.WriteLine(res.Summary);
            if (a.Has("--mark"))
            {
                if (!src.IsWorkshop) { Console.Error.WriteLine("--mark is for workshop scripts (local projects use their PB tag)."); return 1; }
            }
            else if (!a.Has("--update")) return 0;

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
            else { Console.Error.WriteLine("--update / --mark needs --all or --pick <blueprint>#<pb>,..."); return 1; }
            if (picks.Count == 0) { Console.WriteLine("Nothing to update."); return 0; }
            var conflicts = picks.Where(m => m.OtherTags.Count > 0).ToList();
            if (conflicts.Count > 0 && !a.Has("--replace-tags"))
            {
                foreach (var c in conflicts) Console.Error.WriteLine("  " + (c.E.RelPath ?? c.E.Name) + " #" + c.Pb + " '" + c.PbName + "' carries " + string.Join(", ", c.OtherTags));
                Console.Error.WriteLine("Add --replace-tags to replace those tags with " + src.PbTag + ".");
                return 2;
            }
            var groups = picks.GroupBy(m => m.E.Path, StringComparer.OrdinalIgnoreCase).ToList();
            if (a.Has("--mark")) Console.WriteLine((a.Has("--dry-run") ? "Would record " : "Record ") + Plural.N(picks.Count, "link") + " to " + src.Label + " in " + Plural.N(groups.Count, "blueprint notes file") + " (notes file only)");
            else Console.WriteLine((a.Has("--dry-run") ? "Would update " : "Update ") + Plural.N(picks.Count, "PB") + " in " + Plural.N(groups.Count, "blueprint") + " with " + src.Label + " (one snapshot per blueprint)");
            if (!a.Has("--yes") && !a.Has("--dry-run") && !a.Has("--mark"))
            {
                if (!Interactive()) { Console.Error.WriteLine("Add --yes to write (snapshot first)."); return 2; }
                Console.Write("Continue? [y/N] ");
                var ans = Console.ReadLine();
                if (ans == null || !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return 2;
            }
            if (a.Has("--mark"))
            {
                int bad = 0;
                foreach (var g in groups)
                {
                    var lc = WorkshopLinks.Link(g.Key, src.Workshop.Id, src.Title, g.Select(m => m.Pb).Distinct().ToList(), "marked", a.Has("--dry-run"), p.History);
                    Console.WriteLine("  " + lc);
                    if (!lc.Ok) bad++;
                }
                Console.WriteLine((groups.Count - bad) + " of " + Plural.N(groups.Count, "blueprint") + " ok (notes file only)");
                return bad == 0 ? 0 : 1;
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
            Console.WriteLine(results.Count(r => r.Ok) + " of " + Plural.N(results.Count, "blueprint") + " ok");
            return results.All(r => r.Ok) ? 0 : 1;
        }
    }
}
