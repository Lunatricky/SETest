using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>SE Blueprint Organizer v2 commands: Assign script, projection cleaner, compare, thumbnails, legacy backup import.</summary>
    static partial class Cli
    {
        static int PbsCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo pbs <blueprint>"); return 1; }
            var idx = OpenIndex(p);
            var dir = FindBp(p, idx, a.Pos[0]);
            var rows = PbTagging.List(dir, p.S.Projects);
            Console.WriteLine(LibraryScan.RelPath(p.BlueprintsDir, dir) + ": " + Plural.N(rows.Count, "programmable block") + ", " + rows.Count(r => r.Untagged) + " untagged");
            foreach (var r in rows)
                Console.WriteLine(("#" + r.Index).PadRight(5) + Trunc(r.Name, 40).PadRight(42) + (r.Codes.Count == 0 ? "untagged" : r.CodesText).PadRight(12) + (r.Stamp ?? (r.HasProgram ? "(script, no stamp)" : "(empty)")).PadRight(20) + r.Grid);
            return 0;
        }

        static int TagCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1 || a.Get("--code") == null || a.Get("--pb") == null) { Console.Error.WriteLine("Usage: bpo tag <blueprint> --code FS --pb #0[,#2] [--push] [--force] [--dry-run]"); return 1; }
            var idx = LibIndex(p, a);
            var dir = FindBp(p, idx, a.Pos[0]);
            var proj = p.S.Find(a.Get("--code"));
            if (proj == null) { Console.Error.WriteLine(a.Get("--code") + " is not an open project"); return 1; }
            p.History.FamilyOf = FamilyLookup(idx);
            var picks = PbTagging.ParsePicks(a.Get("--pb"));
            bool replace = a.Has("--force");
            var r = PbTagging.Tag(p.History, dir, proj, picks, p.S.Projects, a.Has("--dry-run"), null, replace);
            if (r.NeedsConfirm)
            {
                Console.WriteLine("These PBs carry another project's tag:");
                foreach (var c in r.Conflicts) Console.WriteLine("  " + c);
                if (!Interactive())
                {
                    Console.Error.WriteLine("Nothing written. Add --force to replace the other tag (the PB name is reset to its default name first).");
                    return 2;
                }
                Console.Write("Replace the other tag and rename to the default name + " + proj.PbTag + "? [y/N] ");
                var ans = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
                if (ans != "y" && ans != "yes") { Console.WriteLine("Cancelled, nothing written."); return 2; }
                r = PbTagging.Tag(p.History, dir, proj, picks, p.S.Projects, a.Has("--dry-run"), null, true);
            }
            Console.WriteLine(r.Name + ": " + r.Status.ToUpperInvariant() + " - " + r.Message);
            if (!r.Ok) return r.NeedsConfirm ? 2 : 1;
            if (a.Has("--push") && !a.Has("--dry-run"))
            {
                var up = new ScriptUpdater(p.S, p.History) { FamilyOf = FamilyLookup(idx) };
                var u = up.Update(dir, new UpdateOptions { Codes = new List<string> { proj.Code } });
                Console.WriteLine("Update scripts: " + u.Status.ToUpperInvariant() + " - " + u.Message);
                return u.Status == "Failed" ? 1 : 0;
            }
            return 0;
        }

        /// <summary>True when a person can answer a question: input is not redirected and no test hook says otherwise.</summary>
        static bool Interactive()
        {
            if (Environment.GetEnvironmentVariable("BPO_NO_PROMPT") == "1") return false;
            try { return !Console.IsInputRedirected; } catch { return false; }
        }

        static int ProjectionsCmd(Pusher p, Args a)
        {
            if (a.Has("--library"))
            {
                var all = LibIndex(p, a);
                var libRows = ProjectionsLibrary.WithNested(all.Entries).OrderByDescending(e => e.NestedProjBytesEstimate).ToList();
                foreach (var e in libRows)
                    Console.WriteLine(Trunc(e.RelPath ?? e.Name, 50).PadRight(52) + Plural.N(e.NestedProj, "nested projection").PadRight(24) + (e.NestedProjBlocks.ToString("N0") + " blocks").PadRight(16) + ("~" + BlueprintIndex.FormatBytes(e.NestedProjBytesEstimate)).PadRight(12) + "file " + BlueprintIndex.FormatBytes(e.SbcSize));
                Console.WriteLine(Plural.N(libRows.Count, "blueprint") + " with nested projections, about " + BlueprintIndex.FormatBytes(libRows.Sum(e => e.NestedProjBytesEstimate)) + " in them (estimate from the block counts)");
                return 0;
            }
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo projections <blueprint>"); return 1; }
            var idx = OpenIndex(p);
            var dir = FindBp(p, idx, a.Pos[0]);
            var rows = Projections.List(dir);
            Console.WriteLine(LibraryScan.RelPath(p.BlueprintsDir, dir) + ": " + Plural.N(rows.Count, "projector") + ", " + rows.Count(r => r.HasProjection) + " holding a projection, " + rows.Count(r => r.Nested && r.HasProjection) + " nested");
            foreach (var r in rows)
                Console.WriteLine(("#" + r.Index).PadRight(5) + Trunc(r.Name, 30).PadRight(32) + ("depth " + r.Depth).PadRight(9) + (r.HasProjection ? Plural.N(r.ProjectedGrids, "grid") + ", " + r.ProjectedBlocks.ToString("N0") + " blocks, " + BlueprintIndex.FormatBytes(r.Bytes) + (r.NestedProjectors > 0 ? ", " + Plural.N(r.NestedProjectors, "projector") + " inside" : "") : "empty").PadRight(52) + r.Grid);
            return 0;
        }

        static int CleanProjectionsCmd(Pusher p, Args a)
        {
            if (a.Has("--library"))
            {
                var all = LibIndex(p, a);
                var libRows = ProjectionsLibrary.WithNested(all.Entries);
                if (a.Get("--pick") != null)
                {
                    var wanted = new HashSet<string>(a.Get("--pick").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => FindBp(p, all, x.Trim())), StringComparer.OrdinalIgnoreCase);
                    libRows = libRows.Where(e => wanted.Contains(e.Path)).ToList();
                }
                if (libRows.Count == 0) { Console.WriteLine("No blueprint with nested projections" + (a.Get("--pick") != null ? " among the picked ones" : "") + "."); return 0; }
                Console.WriteLine((a.Has("--dry-run") ? "Would clear" : "Clear") + " the nested projections of " + Plural.N(libRows.Count, "blueprint") + " (about " + BlueprintIndex.FormatBytes(libRows.Sum(e => e.NestedProjBytesEstimate)) + "; one snapshot each)");
                if (!a.Has("--yes") && !a.Has("--dry-run"))
                {
                    if (!Interactive()) { Console.Error.WriteLine("Add --yes to write (snapshot first)."); return 2; }
                    Console.Write("Continue? [y/N] ");
                    var ans = Console.ReadLine();
                    if (ans == null || !ans.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase)) return 2;
                }
                p.History.FamilyOf = FamilyLookup(all);
                var stop = new BatchStop();
                BatchResult<BpEntry> batch;
                using (CliStop.Watch(stop)) batch = ProjectionsLibrary.CleanNestedBatch(p.History, libRows, a.Has("--dry-run"), null, stop);
                foreach (var it in batch.Items)
                {
                    var o = it.Outcome;
                    Console.WriteLine("  " + (it.State == BatchItemState.NotStarted ? "NOT STARTED" : o == null ? it.State.ToString().ToUpperInvariant() : o.Status.ToUpperInvariant()) + "  " + (it.Item.RelPath ?? it.Item.Name) + (o == null || string.IsNullOrEmpty(o.Message) ? "" : " - " + o.Message));
                }
                Console.WriteLine("Clear nested projections: " + batch.Summary("cleared"));
                return batch.Stopped ? 3 : batch.Failed > 0 ? 1 : 0;
            }
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo clean-projections <blueprint> [--nested | --all | --projector #1[,#3]] [--dry-run]  |  bpo clean-projections --library [--pick a,b] [--yes] [--dry-run]"); return 1; }
            var idx = LibIndex(p, a);
            var dir = FindBp(p, idx, a.Pos[0]);
            var mode = a.Get("--projector") != null ? ProjectionClean.Selected : a.Has("--all") ? ProjectionClean.All : ProjectionClean.Nested;
            var sel = mode == ProjectionClean.Selected ? PbTagging.ParsePicks(a.Get("--projector")) : null;
            p.History.FamilyOf = FamilyLookup(idx);
            var r = Projections.Clean(p.History, dir, mode, sel, a.Has("--dry-run"));
            Console.WriteLine(r.Name + ": " + r.Status.ToUpperInvariant() + " - " + r.Message);
            return r.Ok ? 0 : 1;
        }

        static int CompareCmd(Pusher p, Args a)
        {
            var idx = OpenIndex(p);
            CompareResult r;
            if (a.Get("--snapshot") != null)
            {
                if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo compare <blueprint> --snapshot <id>"); return 1; }
                var s = p.History.Find(a.Get("--snapshot"));
                if (s == null) { Console.Error.WriteLine("No snapshot " + a.Get("--snapshot")); return 1; }
                r = BlueprintCompare.CompareWithSnapshot(p.History, s, FindBp(p, idx, a.Pos[0]));
            }
            else
            {
                if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo compare <a> <b>  |  bpo compare <blueprint> --snapshot <id>"); return 1; }
                var da = FindBp(p, idx, a.Pos[0]); var db = FindBp(p, idx, a.Pos[1]);
                r = BlueprintCompare.Compare(da, db, LibraryScan.RelPath(p.BlueprintsDir, da), LibraryScan.RelPath(p.BlueprintsDir, db));
            }
            foreach (var l in r.Lines(25)) Console.WriteLine(l);
            return r.ErrorA != null || r.ErrorB != null ? 1 : r.SameHash ? 0 : 2;
        }

        static int ThumbCmd(Pusher p, Args a)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo thumb <blueprint> [--set picture.png] [--workshop-jpg [--out file.jpg]]"); return 1; }
            var idx = LibIndex(p, a);
            var dir = FindBp(p, idx, a.Pos[0]);
            if (a.Has("--workshop-jpg"))
            {
                var w = WorkshopThumb.Export(dir, null, a.Get("--out"), WorkshopThumb.Limit, p.History);
                Console.WriteLine(w.Message);
                return w.Written ? 0 : 2;
            }
            if (a.Get("--set") == null)
            {
                var t = Thumbs.PathIn(dir);
                Console.WriteLine(File.Exists(t) ? t + "  (" + BlueprintIndex.FormatBytes(new FileInfo(t).Length) + ")" : "no thumb.png in " + dir);
                return File.Exists(t) ? 0 : 2;
            }
            p.History.FamilyOf = FamilyLookup(idx);
            var r = Thumbs.Set(p.History, dir, Path.GetFullPath(a.Get("--set")), a.Has("--dry-run"));
            Console.WriteLine(r.Name + ": " + r.Status.ToUpperInvariant() + " - " + r.Message);
            return r.Ok ? 0 : 1;
        }
    }
}
