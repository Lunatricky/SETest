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
  bpo lib [--code FS[,CS] [--any]] [--folder Ships] [--name TEXT]
                                   blueprints with relative path, family, blocks, exact project codes, grid hash
  bpo update <blueprint>... [--code FS[,CS]] [--reset-own] [--wipe-all-customdata] [--force] [--dry-run]
  bpo update --all-with FS[,CS] [--any] [--exclude NAME[,NAME]] [...]
                                   Update scripts: snapshot, push the local build into the tagged PBs, fill only the missing
                                   owned Custom Data keys from recipe.json (optional), check, restore on failure. --all-with
                                   runs it on every blueprint carrying that project code, each grid independently. With
                                   several codes it takes the blueprints that carry ALL of them (--any: at least one) and
                                   updates every listed script each blueprint carries in one pass, one snapshot per blueprint.
  bpo static-test <blueprint> [--setup Full] [--code FS]
                                   read-only file check (exit 0 ok, 2 something failed)
  bpo dupes                     exact duplicates (grid hash) and near duplicates (similar names, blocks within 10 %)
  bpo snapshot <blueprint>      take a snapshot now
  bpo history [--family F]      snapshots in the store, newest first
  bpo restore <snapshot-id> [--to <folder>]
  bpo move <blueprint> <folder> move under local (folder relative to local, """" = local); sidecar source paths follow
  bpo delete <blueprint>... --yes   snapshot, then delete (no guards)
  bpo pbs <blueprint>           programmable blocks with their #number, grid, script stamp and project tags
  bpo tag <blueprint> --code FS --pb #0[,#2] [--push] [--force] [--dry-run]
                                   Assign script: reset each picked PB's name to its default block name and add the project tag
                                   (""Programmable Block [FS]""; snapshot, check, restore on failure). A PB carrying another
                                   project's tag needs a confirmation (asked in a console, else exit 2; --force skips the question);
                                   --push then runs Update scripts for that code
  bpo projections <blueprint>   projectors, what their projections hold and how deep they nest
  bpo clean-projections <blueprint> [--nested | --all | --projector #1[,#3]] [--dry-run]
                                   remove projections (default --nested: only projections inside projected grids)
  bpo compare <a> <b>           block-by-block comparison (structure + paint), grids, block counts, PB scripts
  bpo compare <blueprint> --snapshot <id>   compare a snapshot (A) with the blueprint as it is now (B)
  bpo thumb <blueprint> [--set picture.png]   show or replace thumb.png (snapshot first)
  bpo thumb <blueprint> --workshop-jpg [--out file.jpg]
                                   Workshop preview: JPG under 2 MB from thumb.png (quality from 90 down, then smaller)
  bpo lib --no-thumb            blueprints without a thumb.png
  bpo legacy                    what the legacy window left in _setest-backup (read only)
  bpo legacy import [--yes]     import those backups into .history under their original names and dates
                                   (only into free retention slots; _setest-backup itself is never changed)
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
                case "legacy": return LegacyCmd(p, a);
            }
            handled = false;
            return 0;
        }

        static BlueprintIndex LibIndex(Pusher p, Args a)
        {
            var idx = FreshIndex(p, a);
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

        static int LibCmd(Pusher p, Args a)
        {
            var idx = LibIndex(p, a);
            IEnumerable<BpEntry> rows = idx.Entries;
            if (a.Get("--code") != null) rows = Library.WithCodes(rows, CommaList(a.Get("--code")), !a.Has("--any"), p.S);
            if (a.Get("--folder") != null) { var f = a.Get("--folder").Replace('\\', '/').Trim('/'); rows = rows.Where(e => LibraryScan.FolderOf(e.RelPath).Equals(f, StringComparison.OrdinalIgnoreCase) || LibraryScan.FolderOf(e.RelPath).StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)); }
            if (a.Get("--name") != null) rows = rows.Where(e => e.Name.IndexOf(a.Get("--name"), StringComparison.OrdinalIgnoreCase) >= 0);
            if (a.Has("--no-thumb")) rows = rows.Where(e => !e.HasThumb);
            var list = rows.OrderBy(e => e.Family, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.RelPath, StringComparer.OrdinalIgnoreCase).ToList();
            Console.WriteLine("REL PATH".PadRight(44) + "FAMILY".PadRight(24) + "BLOCKS".PadLeft(8) + "  CODES".PadRight(16) + "HASH");
            foreach (var e in list)
                Console.WriteLine(Trunc(e.RelPath, 43).PadRight(44) + Trunc(e.Family ?? "", 23).PadRight(24) + e.Blocks.ToString().PadLeft(8) + ("  " + string.Join(",", e.Codes)).PadRight(16) + (e.GridHash == null ? "-" : e.GridHash.Substring(0, 12)) + (e.Canonical ? " ★" : "") + (e.Error != null ? "  ERROR " + e.Error : ""));
            Console.WriteLine(list.Count + " blueprint(s)");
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
                foreach (var e in Library.WithCodes(idx.Entries, withCodes, matchAll, p.S))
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
            var groups = Duplicates.Find(idx.Entries);
            foreach (var g in groups)
            {
                Console.WriteLine((g.Exact ? "EXACT " : "NEAR  ") + g.Title + (g.Exact ? "  (grid hash " + g.Key.Substring(0, 12) + ")" : "  (name key \"" + g.Key + "\")"));
                foreach (var m in g.Members)
                    Console.WriteLine("   " + (m.Baseline ? "keep  " : "      ") + Trunc(m.E.RelPath, 50).PadRight(52) + m.E.Blocks.ToString().PadLeft(8) + " blocks" + (g.Exact || m.Baseline ? "" : "  " + m.DeltaPct.ToString("+0.0;-0.0;0") + "%") + "  " + m.Why);
            }
            Console.WriteLine(groups.Count(g => g.Exact) + " exact group(s), " + groups.Count(g => !g.Exact) + " near group(s)");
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
            Console.WriteLine(list.Count + " snapshot(s)");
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
            var dest = LibraryOps.Move(p.BlueprintsDir, dir, a.Pos[1], out n);
            Console.WriteLine("Moved to " + LibraryScan.RelPath(p.BlueprintsDir, dest) + (n > 0 ? " (" + n + " sidecar source path(s) updated)" : ""));
            return 0;
        }

        static int DeleteCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo delete <blueprint>... --yes"); return 1; }
            var idx = LibIndex(p, a);
            var dirs = a.Pos.Select(x => FindBp(p, idx, x)).ToList();
            if (!a.Has("--yes")) { foreach (var d in dirs) Console.WriteLine("would snapshot and delete " + LibraryScan.RelPath(p.BlueprintsDir, d)); Console.WriteLine("Add --yes to delete."); return 2; }
            foreach (var d in dirs)
            {
                var e = idx.Find(d);
                var s = LibraryOps.Delete(p.History, d, e == null ? null : e.Family);
                Console.WriteLine("Deleted " + LibraryScan.RelPath(p.BlueprintsDir, d) + " (snapshot " + s.Id + ")");
            }
            return 0;
        }
    }
}
