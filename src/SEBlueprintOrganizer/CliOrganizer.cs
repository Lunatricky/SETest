using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>SE Blueprint Organizer commands: library, Update scripts (single and bulk), Static test, duplicates, snapshots, move, delete.</summary>
    static partial class Cli
    {
        const string UsageOrganizer = @"
SE Blueprint Organizer (library under BlueprintsDir, any folder depth; snapshots in Blueprints\.history):
  bpo lib [--code FS[,CS] [--any]] [--folder Ships] [--name TEXT] [--missing-b5]
                                   blueprints with relative path, family, blocks, exact project codes, grid hash.
                                   --missing-b5: only blueprints without bp.sbcB5 or with a bp.sbcB5 older than bp.sbc
  bpo b5 check                    count and list missing / stale bp.sbcB5 (read-only)
  bpo b5 delete-stale [<blueprint>...] [--yes] [--dry-run]
                                   delete bp.sbcB5 files older than bp.sbc (snapshot first); the game rebuilds B5 from bp.sbc
  bpo update <blueprint>... [--code FS[,CS]] [--reset-own] [--wipe-all-customdata] [--force] [--dry-run]
  bpo update --all-with FS[,CS] [--any] [--exclude NAME[,NAME]] [...]
                                   Update scripts: snapshot, push the local build into the tagged PBs, fill only the missing
                                   owned Custom Data keys from recipe.json (optional), check, restore on failure. --all-with
                                   runs it on every blueprint carrying that project code, each grid independently. With
                                   several codes it takes the blueprints that carry ALL of them (--any: at least one) and
                                   updates every listed script each blueprint carries in one pass, one snapshot per blueprint.
  bpo static-test <blueprint> [--setup Full] [--code FS]
                                   read-only file check (exit 0 ok, 2 something failed)
  bpo dupes [--compare-old|--families|--family-counts|--parts]  exact duplicates (grid hash) and near duplicates (shared grid EntityIds, or >= 30 % of the smaller blueprint's
                                block EntityIds) and the smaller has >= 50 % of the larger one's blocks; --compare-old lists how the old rule (similar names, blocks within 10 %) differs; --families prints them the way the Duplicates tab lists them (library families that hold a copy, baseline kept, older versions marked); --family-counts is a dry run of the family grouping: families by name vs by grid identity, and what moves. Read-only.
  bpo snapshot <blueprint>      take a snapshot now
  bpo history [--family F]      snapshots in the store, newest first
  bpo restore <snapshot-id> [--to <folder>]
  bpo move <blueprint> <folder> move under local (folder relative to local, """" = local); source paths follow
  bpo delete <blueprint>... --yes   snapshot, then delete (no guards)
  bpo pbs <blueprint>           programmable blocks with their #number, grid, script stamp and project tags
  bpo tag <blueprint> --code FS --pb #0[,#2] [--push] [--force] [--dry-run]
                                   Assign script: reset each picked PB's name to its default block name and add the project tag
                                   (""Programmable Block [FS]""; snapshot, check, restore on failure). A PB carrying another
                                   project's tag needs a confirmation (asked in a console, else exit 2; --force skips the question);
                                   --push then runs Update scripts for that code
  bpo projections <blueprint>   projectors, what their projections hold and how deep they nest
  bpo projections --library     every blueprint with nested projections (count, blocks, estimated size)
  bpo clean-projections --library [--pick a,b] [--yes] [--dry-run]
                                   clear the nested projections of every blueprint that has them (snapshot per blueprint)
  bpo clean-projections <blueprint> [--nested | --all | --projector #1[,#3]] [--dry-run]
                                   remove projections (default --nested: only projections inside projected grids)
  bpo compare <a> <b>           block-by-block comparison (structure + paint), grids, block counts, PB scripts
  bpo compare <blueprint> --snapshot <id>   compare a snapshot (A) with the blueprint as it is now (B)
  bpo thumb <blueprint> [--set picture.png]   show or replace thumb.png (snapshot first)
  bpo thumb <blueprint> --workshop-jpg [--out file.jpg]
                                   Preview JPG for publishing: under 2 MB from thumb.png (quality from 90 down, then smaller)
  bpo lib --no-thumb            blueprints without a thumb.png
<blueprint> is a path relative to local (Ships/Nau), a full path, or a folder name that is unique.
";

        static readonly string[] OrgValueFlags = { "--all-with", "--exclude", "--to", "--folder", "--pb", "--snapshot", "--projector", "--set", "--out" };

        static int OrganizerCommand(string cmd, Pusher p, Args a, out bool handled)
        {
            handled = true;
            switch (cmd)
            {
                case "lib": case "library": return LibCmd(p, a);
                case "update": return UpdateCmd(p, a);
                case "static-test": case "static": return StaticCmd(p, a);
                case "dupes": case "duplicates": return DupesCmd(p, a);
                case "snapshot": return SnapshotCmd(p, a);
                case "history": return HistoryCmd(p, a);
                case "restore": return RestoreCmd(p, a);
                case "move": return MoveCmd(p, a);
                case "delete": return DeleteCmd(p, a);
                case "pbs": return PbsCmd(p, a);
                case "tag": return TagCmd(p, a);
                case "projections": return ProjectionsCmd(p, a);
                case "clean-projections": return CleanProjectionsCmd(p, a);
                case "compare": return CompareCmd(p, a);
                case "thumb": return ThumbCmd(p, a);
                case "dialog-audit": return DialogAudit.Run(p.S);
                case "b5": return B5Cmd(p, a);
                case "workshop": return WorkshopCmd(p, a);
                case "find-grids":
                    case "find-blueprints": return FindGridsCmd(p, a);
            }
            handled = false;
            return 0;
        }

        static BlueprintIndex LibIndex(Pusher p, Args a)
        {
            var idx = FreshIndex(p, a);
            // the cached index carries no family: read the notes files and the names again (in memory, nothing is saved) so the families match what the app shows
            if (a.Has("--no-refresh")) BlueprintIndex.ReadSidecars(idx.Entries);
            Library.AssignCodes(idx.Entries, p.S.Projects);
            return idx;
        }

        static string FindBp(Pusher p, BlueprintIndex idx, string arg)
        {
            var root = p.BlueprintsDir;
            if (Path.IsPathRooted(arg) && File.Exists(Path.Combine(arg, "bp.sbc"))) return Path.GetFullPath(arg).TrimEnd('\\');
            var rel = LibraryScan.FullPath(root, arg);
            if (File.Exists(Path.Combine(rel, "bp.sbc"))) return rel.TrimEnd('\\');
            var hits = idx.Entries.Where(e => string.Equals(e.Name, arg, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 1) return hits[0].Path;
            if (hits.Count > 1) throw new ArgumentException("'" + arg + "' is ambiguous: " + string.Join(", ", hits.Select(h => h.RelPath)) + ". Use the relative path.");
            throw new FileNotFoundException("Blueprint not found: " + arg);
        }

        static Func<string, string> FamilyLookup(BlueprintIndex idx)
        {
            return d => { var e = idx.Find(d); return e == null ? null : e.Family; };
        }

        static string B5Text(B5State s)
        {
            return s == B5State.Missing ? "missing" : s == B5State.Stale ? "older than bp.sbc" : s == B5State.NoSbc ? "no bp.sbc" : "ok";
        }

        static int B5Cmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "check";
            var idx = LibIndex(p, a);
            if (sub == "check")
            {
                var rows = idx.Entries.Select(e => { DateTime s1, b1; var st = B5.Check(e.Path, out s1, out b1); return new { e, st, s1, b1 }; }).ToList();
                var bad = rows.Where(x => x.st == B5State.Missing || x.st == B5State.Stale).OrderBy(x => x.st).ThenBy(x => x.e.RelPath, StringComparer.OrdinalIgnoreCase).ToList();
                Console.WriteLine("B5".PadRight(20) + "REL PATH".PadRight(60) + "bp.sbc".PadRight(18) + "bp.sbcB5");
                foreach (var x in bad)
                    Console.WriteLine(B5Text(x.st).PadRight(20) + Trunc(x.e.RelPath, 59).PadRight(60) + x.s1.ToLocalTime().ToString("yyyy-MM-dd HH:mm").PadRight(18) + (x.st == B5State.Missing ? "-" : x.b1.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));
                int miss = rows.Count(x => x.st == B5State.Missing), stale = rows.Count(x => x.st == B5State.Stale);
                Console.WriteLine(rows.Count + " blueprints: " + miss + " without bp.sbcB5, " + stale + " with bp.sbcB5 older than bp.sbc");
                Console.WriteLine("Missing B5 is harmless: Space Engineers writes it from bp.sbc when it loads or opens the blueprint.");
                Console.WriteLine("A stale B5 can make the game load old content (for local blueprints it reads B5 first): 'bpo b5 delete-stale' removes it after a snapshot.");
                return 0;
            }
            if (sub == "delete-stale")
            {
                var dirs = new List<string>();
                var names = a.Pos.Skip(1).ToList();
                if (names.Count > 0) foreach (var n in names) dirs.Add(FindBp(p, idx, n));
                else dirs = idx.Entries.Where(e => B5.Check(e.Path) == B5State.Stale).Select(e => e.Path).ToList();
                var staleDirs = dirs.Where(d => B5.Check(d) == B5State.Stale).ToList();
                foreach (var d in dirs.Except(staleDirs)) Console.WriteLine(LibraryScan.RelPath(p.BlueprintsDir, d) + ": not stale (" + B5Text(B5.Check(d)) + "), left as it is");
                if (staleDirs.Count == 0) { Console.WriteLine("Nothing to do: no stale bp.sbcB5."); return 0; }
                foreach (var d in staleDirs) Console.WriteLine((a.Has("--dry-run") ? "would delete stale bp.sbcB5: " : "stale bp.sbcB5: ") + LibraryScan.RelPath(p.BlueprintsDir, d));
                if (a.Has("--dry-run")) return 0;
                if (!a.Has("--yes"))
                {
                    if (!Interactive()) { Console.Error.WriteLine("Add --yes to delete " + Plural.N(staleDirs.Count, "stale bp.sbcB5 file") + " (snapshot first)."); return 2; }
                    Console.Write("Delete " + Plural.N(staleDirs.Count, "stale bp.sbcB5 file") + " (snapshot first)? [y/N] ");
                    var ans = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
                    if (ans != "y" && ans != "yes") { Console.WriteLine("Cancelled."); return 0; }
                }
                int failed = 0;
                foreach (var d in staleDirs)
                {
                    var e = idx.Find(d);
                    var r = B5.DeleteStale(p.History, d, e == null ? null : e.Family);
                    Console.WriteLine(LibraryScan.RelPath(p.BlueprintsDir, d) + ": " + r.Status.ToUpperInvariant() + " - " + r.Message);
                    if (!r.Ok) failed++;
                }
                return failed > 0 ? 1 : 0;
            }
            Console.Error.WriteLine("Usage: bpo b5 check | bpo b5 delete-stale [<blueprint>...] [--yes] [--dry-run]");
            return 1;
        }

        static int LibCmd(Pusher p, Args a)
        {
            var idx = LibIndex(p, a);
            IEnumerable<BpEntry> rows = idx.Entries;
            if (a.Get("--code") != null) rows = Library.WithCodes(rows, CommaList(a.Get("--code")), !a.Has("--any"));
            if (a.Get("--folder") != null) { var f = a.Get("--folder").Replace('\\', '/').Trim('/'); rows = rows.Where(e => LibraryScan.FolderOf(e.RelPath).Equals(f, StringComparison.OrdinalIgnoreCase) || LibraryScan.FolderOf(e.RelPath).StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)); }
            if (a.Get("--name") != null) rows = rows.Where(e => e.Name.IndexOf(a.Get("--name"), StringComparison.OrdinalIgnoreCase) >= 0);
            if (a.Has("--no-thumb")) rows = rows.Where(e => !e.HasThumb);
            foreach (var e in idx.Entries) { DateTime s1, b1; e.B5 = B5.Check(e.Path, out s1, out b1); }
            var b5Only = a.Has("--missing-b5") || a.Has("--b5");
            if (b5Only) rows = rows.Where(e => e.B5 == B5State.Missing || e.B5 == B5State.Stale);
            var list = rows.OrderBy(e => e.Family, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.RelPath, StringComparer.OrdinalIgnoreCase).ToList();
            Console.WriteLine("REL PATH".PadRight(44) + "FAMILY".PadRight(24) + "BLOCKS".PadLeft(8) + "  CODES".PadRight(16) + "HASH".PadRight(14) + (b5Only ? "B5" : ""));
            foreach (var e in list)
                Console.WriteLine(Trunc(e.RelPath, 43).PadRight(44) + Trunc(e.Family ?? "", 23).PadRight(24) + e.Blocks.ToString().PadLeft(8) + ("  " + string.Join(",", e.Codes)).PadRight(16) + (e.GridHash == null ? "-" : e.GridHash.Substring(0, 12)).PadRight(14) + (e.Canonical ? "★ " : "") + (e.Error != null ? "ERROR " + e.Error + " " : "") + (b5Only ? B5Text(e.B5) : B5.ShortText(e.B5)));
            Console.WriteLine(Plural.N(list.Count, "blueprint"));
            int miss = idx.Entries.Count(e => e.B5 == B5State.Missing), stale = idx.Entries.Count(e => e.B5 == B5State.Stale);
            if (b5Only || miss + stale > 0)
                Console.WriteLine("bp.sbcB5: " + miss + " missing (the game writes it when it loads the blueprint), " + stale + " older than bp.sbc (the game can load the old content; 'bpo b5 delete-stale' removes it after a snapshot)");
            return list.Count == 0 ? 3 : 0;
        }

        static string Trunc(string s, int n) { s = s ?? ""; return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        static int UpdateCmd(Pusher p, Args a)
        {
            var idx = LibIndex(p, a);
            var dirs = new List<string>();
            var withCodes = a.Get("--all-with") != null ? CommaList(a.Get("--all-with")).Select(x => x.ToUpperInvariant()).ToList() : null;
            var matchAll = !a.Has("--any");
            if (withCodes != null && withCodes.Count > 0)
            {
                var ex = (a.Get("--exclude") ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                foreach (var e in Library.WithCodes(idx.Entries, withCodes, matchAll))
                    if (!ex.Any(x => string.Equals(x, e.Name, StringComparison.OrdinalIgnoreCase) || LibraryScan.SameRel(x, e.RelPath))) dirs.Add(e.Path);
                if (dirs.Count == 0) { Console.Error.WriteLine("No blueprint carries " + (withCodes.Count > 1 ? (matchAll ? "all of " : "any of ") : "") + string.Join(", ", withCodes)); return 3; }
            }
            foreach (var arg in a.Pos) dirs.Add(FindBp(p, idx, arg));
            if (dirs.Count == 0) { Console.Error.WriteLine("Usage: bpo update <blueprint>... | --all-with CODE[,CODE] [--any]"); return 1; }
            var o = new UpdateOptions
            {
                Codes = a.Get("--code") != null ? CommaList(a.Get("--code")) : withCodes != null && withCodes.Count > 0 ? withCodes : null,
                ResetOwnSections = a.Has("--reset-own"), WipeAll = a.Has("--wipe-all-customdata"), Force = a.Has("--force"), DryRun = a.Has("--dry-run"),
            };
            var up = new ScriptUpdater(p.S, p.History) { FamilyOf = FamilyLookup(idx) };
            // with several scripts, each blueprint gets the ones it carries (all of them with --all-with A,B; the carried subset with --any), one snapshot each
            var carried = idx.Entries.GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            Func<string, List<string>> codesFor = o.Codes == null || o.Codes.Count < 2 || a.Get("--code") != null ? (Func<string, List<string>>)null : d => { BpEntry en; return carried.TryGetValue(d, out en) ? UpdatePlan.CodesFor(en, o.Codes) : null; };
            var results = up.UpdateAll(dirs, o, r =>
            {
                Console.WriteLine((r.RelPath ?? r.Name) + ": " + r.Status.ToUpperInvariant() + " - " + r.Message);
                foreach (var c in r.Codes) Console.WriteLine("    " + c.Code.PadRight(4) + " " + (c.Status ?? "-").PadRight(8) + " " + (c.Message ?? "") + (c.Status == "Preview" ? "  [" + c.CdSummary + "]" : ""));
                if (o.DryRun) foreach (var m in r.Merge) Console.WriteLine("      [" + m.Section + "] " + m.Key + ": current " + (m.Current ?? "(missing)") + ", default " + m.Default + " -> " + m.Result);
            }, codesFor);
            int failed = results.Count(r => r.Status == "Failed"), updated = results.Count(r => r.Ok);
            Console.WriteLine(updated + " updated" + (o.DryRun ? " (dry run)" : "") + ", " + results.Count(r => r.Status == "Skipped") + " skipped, " + failed + " failed");
            return failed > 0 ? 1 : updated == 0 ? 3 : 0;
        }

        static int StaticCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo static-test <blueprint> [--setup S] [--code FS]"); return 1; }
            var idx = OpenIndex(p);
            var dir = FindBp(p, idx, a.Pos[0]);
            var rep = StaticTest.Run(p.S, dir, a.Get("--setup"), a.Get("--code") != null ? CommaList(a.Get("--code")) : null);
            Console.WriteLine("Static test (read-only): " + rep.RelPath + "  codes: " + (rep.Codes.Count == 0 ? "-" : string.Join(", ", rep.Codes)));
            if (rep.Error != null) { Console.Error.WriteLine("  " + rep.Error); return 1; }
            foreach (var c in rep.Checks) Console.WriteLine("  " + c);
            Console.WriteLine(rep.Summary);
            return rep.Fails > 0 ? 2 : 0;
        }

        static int DupesCmd(Pusher p, Args a)
        {
            var idx = LibIndex(p, a);
            if (a.Has("--compare-old")) return CompareDupes(idx);
            var groups = Duplicates.Find(idx.Entries);
            if (a.Has("--parts")) return PartsCmd(idx, groups);
            if (a.Has("--families")) return DupFamiliesCmd(idx, groups);
            if (a.Has("--family-counts")) return FamilyCountsCmd(idx, groups);
            foreach (var g in groups)
            {
                Console.WriteLine((g.Exact ? "EXACT " : "NEAR  ") + g.Title + (g.Exact ? "  (grid hash " + g.Key.Substring(0, 12) + ")" : ""));
                foreach (var m in g.Members)
                    Console.WriteLine("   " + (m.Baseline ? "keep  " : "      ") + Trunc(m.E.RelPath, 50).PadRight(52) + m.E.Blocks.ToString().PadLeft(8) + " blocks" + (g.Exact || m.Baseline ? "" : "  " + m.DeltaPct.ToString("+0.0;-0.0;0") + "%") + "  " + m.Why);
            }
            Console.WriteLine(Plural.N(groups.Count(g => g.Exact), "exact group") + ", " + Plural.N(groups.Count(g => !g.Exact), "near group") + "  (rule: " + Duplicates.Matcher.Name + ")");
            return 0;
        }

        /// <summary>v12, read-only: every blueprint that is only a subgrid / part of a fuller blueprint, and how the Duplicates tab shows it.</summary>
        static int PartsCmd(BlueprintIndex idx, List<DupGroup> groups)
        {
            var entries = idx.Entries.Where(e => e != null).ToList();
            var links = SubgridParts.Find(entries);
            var best = SubgridParts.BestLinks(links);
            var placement = FamilyResolver.Resolve(entries, groups);
            SubgridParts.MarkDocked(best.Values, placement);   // v12b
            var fams = DupFamilies.Build(entries, groups, placement, best);
            var rowOf = new Dictionary<string, DupRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in fams) foreach (var r in f.Rows) if (!rowOf.ContainsKey(r.E.Path)) rowOf[r.E.Path] = r;
            Console.WriteLine("Blueprints: " + entries.Count);
            Console.WriteLine("Part links (a blueprint that is only a subgrid / part of a fuller one): " + links.Count + "   blueprints: " + best.Count + "   by grids: " + links.Count(l => l.ByGrids) + "   by block ids: " + links.Count(l => !l.ByGrids));
            Console.WriteLine("   same family (\"Part of\"): " + best.Values.Count(l => !l.Docked) + "   different family (\"Docked in\"): " + best.Values.Count(l => l.Docked));
            Console.WriteLine();
            foreach (var l in best.Values.OrderBy(l => l.Whole.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Part.Name, StringComparer.OrdinalIgnoreCase))
            {
                DupRow pr, wr;
                rowOf.TryGetValue(l.Part.Path, out pr); rowOf.TryGetValue(l.Whole.Path, out wr);
                Console.WriteLine("  part  " + Trunc(l.Part.RelPath, 44).PadRight(46) + l.Part.Blocks.ToString().PadLeft(6) + " blocks " + l.PartGrids + " grids   " + l.Part.Changed.ToString("yyyy-MM-dd HH:mm"));
                Console.WriteLine("  full  " + Trunc(l.Whole.RelPath, 44).PadRight(46) + l.Whole.Blocks.ToString().PadLeft(6) + " blocks " + l.WholeGrids + " grids   " + l.Whole.Changed.ToString("yyyy-MM-dd HH:mm"));
                Console.WriteLine("        " + l.Why + (l.Part.SbcTicks > l.Whole.SbcTicks ? "   (the part is newer)" : ""));
                Console.WriteLine("        Duplicates tab: part = " + (pr == null ? "not listed" : KindText(pr.Kind) + " in \"" + pr.Family + "\"") + ";  full = " + (wr == null ? "not listed" : KindText(wr.Kind) + " in \"" + wr.Family + "\""));
                Console.WriteLine();
            }
            return 0;
        }

        static string KindText(DupKind k)
        {
            return k == DupKind.Baseline ? "Baseline (kept)" : k == DupKind.Exact ? "Exact duplicate" : k == DupKind.Near ? "Near duplicate" : k == DupKind.Older ? "Older version" : k == DupKind.Part ? "Part of" : k == DupKind.Docked ? "Docked in" : "plain version (kept)";
        }

        /// <summary>v10, read-only: the Duplicates tab as text: the library's families that hold a duplicate, copies marked, the baseline kept.</summary>
        static int DupFamiliesCmd(BlueprintIndex idx, List<DupGroup> groups)
        {
            var fams = DupFamilies.Build(idx.Entries, groups);
            foreach (var f in fams)
            {
                Console.WriteLine(f.Name + "  (" + f.Rows.Count + " versions, " + f.ExactCount + " exact, " + f.NearCount + " near" + (f.PartCount > 0 ? ", " + f.PartCount + " part" + (f.PartCount == 1 ? "" : "s") : "") + (f.DockedCount > 0 ? ", " + f.DockedCount + " docked" : "") + ")");
                foreach (var r in f.Rows)
                    Console.WriteLine("   " + (r.Kind == DupKind.Baseline ? "keep  " : r.Kind == DupKind.Exact ? "EXACT " : r.Kind == DupKind.Near ? "NEAR  " : r.Kind == DupKind.Older ? "older " : r.Kind == DupKind.Part ? "PART  " : r.Kind == DupKind.Docked ? "DOCK  " : r.Companion ? "full  " : "      ") + Trunc(r.E.RelPath, 50).PadRight(52) + r.E.Blocks.ToString().PadLeft(8) + " blocks" + (string.IsNullOrEmpty(r.Why) ? "" : "   " + r.Why));
            }
            var sel = DupFamilies.AllCandidates(fams);
            Console.WriteLine(Plural.N(fams.Count, "family", "families") + ", " + Plural.N(sel.Count, "duplicate") + " to select (" + Plural.N(DupFamilies.ExactCandidates(fams).Count, "exact copy", "exact copies") + "); baselines are never selected; " + Plural.N(DupFamilies.AllOlder(fams).Count, "older version") + " more with \"Also select older versions\"" + (fams.Sum(f => f.PartCount) > 0 ? "; " + Plural.N(fams.Sum(f => f.PartCount), "part") + " of a fuller blueprint (not selected)" : "") + (fams.Sum(f => f.DockedCount) > 0 ? "; " + fams.Sum(f => f.DockedCount) + " docked in a bigger build of another family (not selected)" : ""));
            return 0;
        }

        /// <summary>v11, read-only dry run: how many families the library has by name and by grid identity, what moves, and the biggest families.</summary>
        static int FamilyCountsCmd(BlueprintIndex idx, List<DupGroup> groups)
        {
            var entries = idx.Entries.Where(e => e != null).ToList();
            var map = FamilyResolver.Resolve(entries, groups);
            var s = FamilyResolver.Summarize(entries, map);
            Console.WriteLine("Blueprints: " + s.Blueprints);
            Console.WriteLine("Families by name only (v10):      " + s.FamiliesByName + "   (largest: " + s.LargestByName + " versions, \"" + s.LargestByNameName + "\")");
            Console.WriteLine("Families by grid identity (v11):  " + s.FamiliesByGrid + "   (largest: " + s.LargestByGrid + " versions, \"" + s.LargestByGridName + "\")");
            Console.WriteLine("Blueprints that moved family:     " + s.Moved + "  (" + s.MovedExact + " exact copies, " + s.MovedNear + " near matches); " + s.EmptiedFamilies + " name families no longer exist as such");
            var dupFams = DupFamilies.Build(entries, groups, map);
            Console.WriteLine("Duplicates tab: " + dupFams.Count + " families, " + dupFams.Sum(f => f.ExactCount) + " exact, " + dupFams.Sum(f => f.NearCount) + " near, " + dupFams.Sum(f => f.OlderCount) + " older versions");
            Console.WriteLine();
            Console.WriteLine("Moves (own family -> family it sits in), largest target families first:");
            var moved = map.Values.Where(p => p.ByGrid).GroupBy(p => p.Family, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(15);
            foreach (var g in moved)
                Console.WriteLine("  " + g.Key + "  <-  " + string.Join(" | ", g.Take(6).Select(p => "\"" + p.E.Name + "\" (" + p.Own + ", " + (p.Exact ? "exact" : "near") + ")")) + (g.Count() > 6 ? " +" + (g.Count() - 6) + " more" : ""));
            return 0;
        }

        /// <summary>Read-only: the pairs and groups of the old near-duplicate rule next to the current one, with examples each way.</summary>
        static int CompareDupes(BlueprintIndex idx)
        {
            var entries = idx.Entries.Where(e => e != null && e.Error == null).ToList();
            var oldPairs = LegacyNameRule.Pairs(entries);
            var newPairs = Duplicates.NearPairs(entries);
            Func<BpEntry, BpEntry, string> key = (x, y) => string.CompareOrdinal(x.Path, y.Path) < 0 ? x.Path + "|" + y.Path : y.Path + "|" + x.Path;
            var oldKeys = new HashSet<string>(oldPairs.Select(t => key(t.Item1, t.Item2)), StringComparer.OrdinalIgnoreCase);
            var newKeys = new HashSet<string>(newPairs.Select(t => key(t.Item1, t.Item2)), StringComparer.OrdinalIgnoreCase);
            var oldG = LegacyNameRule.Groups(entries);
            var all = Duplicates.Find(entries);
            var newG = all.Where(g => !g.Exact).ToList();
            Console.WriteLine("Blueprints: " + entries.Count + "   exact groups: " + all.Count(g => g.Exact) + " (" + all.Where(g => g.Exact).Sum(g => g.Members.Count) + " blueprints)");
            Console.WriteLine("Blueprints with block ids: " + entries.Count(e => e.IdCount > 0) + ", with grid ids: " + entries.Count(e => e.GridIdSet.Count > 0));
            Console.WriteLine("OLD rule (similar name + blocks within 10 %): " + oldPairs.Count + " pairs, " + oldG.Count + " groups, " + oldG.Sum(g => g.Members.Count) + " blueprints");
            Console.WriteLine("NEW rule (" + Duplicates.Matcher.Name + "): " + newPairs.Count + " pairs, " + newG.Count + " groups, " + newG.Sum(g => g.Members.Count) + " blueprints");
            Console.WriteLine("Pairs in both: " + newPairs.Count(t => oldKeys.Contains(key(t.Item1, t.Item2))) + "   new only: " + newPairs.Count(t => !oldKeys.Contains(key(t.Item1, t.Item2))) + "   old only: " + oldPairs.Count(t => !newKeys.Contains(key(t.Item1, t.Item2))));
            Func<BpEntry, string> d = e => "\"" + e.Name + "\" [" + LibraryScan.FolderOf(e.RelPath) + ", " + e.Blocks + " blocks]";
            Console.WriteLine();
            Console.WriteLine("Found by the new rule, missed by the old (strongest first):");
            foreach (var t in newPairs.Where(t => !oldKeys.Contains(key(t.Item1, t.Item2))).Take(12))
                Console.WriteLine("  " + d(t.Item1) + "  <->  " + d(t.Item2) + "   " + t.Item3.Why);
            Console.WriteLine();
            Console.WriteLine("Found by the old rule, not by the new:");
            foreach (var t in oldPairs.Where(t => !newKeys.Contains(key(t.Item1, t.Item2))).Take(12))
                Console.WriteLine("  " + d(t.Item1) + "  <->  " + d(t.Item2));
            Console.WriteLine();
            Console.WriteLine("Near groups (new rule), largest first:");
            foreach (var g in newG.OrderByDescending(g => g.Members.Count).Take(12))
                Console.WriteLine("  " + g.Members.Count + " x " + g.Title + ": " + string.Join(" | ", g.Members.Take(6).Select(m => m.E.Name)));
            // how much of the new rule's match is by block id vs grid id, and the score spread
            var strong = newPairs.Count(t => t.Item3.Score >= 0.9); var mid = newPairs.Count(t => t.Item3.Score >= 0.5 && t.Item3.Score < 0.9); var weak = newPairs.Count(t => t.Item3.Score < 0.5);
            Console.WriteLine();
            Console.WriteLine("New-rule pair strength: >= 90 %: " + strong + ", 50-90 %: " + mid + ", 30-50 %: " + weak + "; by shared grid id: " + newPairs.Count(t => t.Item3.SharedGridIds > 0));
            Func<Tuple<BpEntry, BpEntry, NearMatch>, double> ratio = t => Math.Min(t.Item1.Blocks, t.Item2.Blocks) / (double)Math.Max(1, Math.Max(t.Item1.Blocks, t.Item2.Blocks));
            Console.WriteLine("New-rule pairs where the smaller blueprint has under 50 % of the larger one's blocks (a part of a bigger build rather than another version): " + newPairs.Count(t => ratio(t) < 0.5) + " of " + newPairs.Count);
            return 0;
        }

        static int SnapshotCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo snapshot <blueprint>"); return 1; }
            var idx = LibIndex(p, a);
            var dir = FindBp(p, idx, a.Pos[0]);
            var e = idx.Find(dir);
            var s = p.History.Snapshot(dir, "Manual snapshot", e == null ? null : e.Family);
            Console.WriteLine(s.Id + "  " + BlueprintIndex.FormatBytes(s.OriginalBytes) + " -> " + BlueprintIndex.FormatBytes(s.PackedBytes) + " (" + s.Format + ")");
            return 0;
        }

        static int HistoryCmd(Pusher p, Args a)
        {
            var h = p.History;
            Console.WriteLine("Store: " + h.Root + "  (" + h.FormatText + ", " + h.KeepPerFamily + " per family)");
            var list = h.List(a.Get("--family"));
            foreach (var s in list)
                Console.WriteLine("  " + s.CreatedLocal.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s.Id.PadRight(56) + " " + BlueprintIndex.FormatBytes(s.PackedBytes).PadLeft(9) + "  " + s.Trigger + "  [" + s.RelPath + "]");
            Console.WriteLine(Plural.N(list.Count, "snapshot"));
            return 0;
        }

        static int RestoreCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo restore <snapshot-id> [--to <folder>]"); return 1; }
            var s = p.History.Find(a.Pos[0]);
            if (s == null) { Console.Error.WriteLine("No snapshot " + a.Pos[0] + " (see bpo history)"); return 1; }
            string to = a.Get("--to") == null ? null : (Path.IsPathRooted(a.Get("--to")) ? a.Get("--to") : LibraryScan.FullPath(p.BlueprintsDir, a.Get("--to")));
            var dir = p.History.Restore(s, to);
            Console.WriteLine("Restored " + s.Id + " to " + dir);
            return 0;
        }

        static int MoveCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo move <blueprint> <folder>"); return 1; }
            var idx = OpenIndex(p);
            var dir = FindBp(p, idx, a.Pos[0]);
            int n;
            var dest = LibraryOps.Move(p.BlueprintsDir, dir, a.Pos[1], out n, p.History);
            Console.WriteLine("Moved to " + LibraryScan.RelPath(p.BlueprintsDir, dest) + (n > 0 ? " (" + Plural.N(n, "source path") + " updated)" : ""));
            return 0;
        }

        static int DeleteCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo delete <blueprint>... --yes"); return 1; }
            var idx = LibIndex(p, a);
            var dirs = a.Pos.Select(x => FindBp(p, idx, x)).ToList();
            if (!a.Has("--yes")) { foreach (var d in dirs) Console.WriteLine("would snapshot and delete " + LibraryScan.RelPath(p.BlueprintsDir, d)); Console.WriteLine("Add --yes to delete."); return 2; }
            var stop = new BatchStop();
            BatchResult<string> r;
            using (CliStop.Watch(stop))
                r = BatchRun.Run(dirs, d =>
                {
                    var e = idx.Find(d);
                    var s = LibraryOps.Delete(p.History, d, e == null ? null : e.Family);   // snapshot, then delete
                    return new KeyValuePair<BatchItemState, string>(BatchItemState.Done, "snapshot " + s.Id);
                }, stop);
            foreach (var it in r.Items)
                Console.WriteLine("  " + (it.State == BatchItemState.Done ? "Deleted    " : it.State == BatchItemState.NotStarted ? "not started" : "FAILED     ") + " " + LibraryScan.RelPath(p.BlueprintsDir, it.Item) + (string.IsNullOrEmpty(it.Message) ? "" : " (" + it.Message + ")"));
            Console.WriteLine("Delete: " + r.Summary("deleted"));
            return r.Stopped ? 3 : r.Failed > 0 ? 1 : 0;
        }
    }
}
