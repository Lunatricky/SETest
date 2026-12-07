using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SETest.Core;

namespace SETest
{
    /// <summary>Groups, sidecars, families, deleted-blueprint backups and recipes (check-setup / apply-setup).</summary>
    static partial class Cli
    {
        const string UsageMore = @"
Groups (scripts tested together, e.g. MotherShip + MissileGuidance + TargetControl):
  setest group list
  setest group add <code> --name ""Missile launch"" --members MS,MG,TC [--notes TEXT] [--recipe FILE] [--replace]
  setest group remove <code>       (removes only the group; projects and blueprints are not touched)
  setest push <group>              push every member into TEST-<group>-* (each to the PBs carrying its own tag;
                                   members already at this clean commit are reported current; --again pushes anyway)
  setest copy <source> --code <group> --setup Launch   copies to TEST-<group>-Launch

Blueprint sidecar (setest-bp.json next to bp.sbc: family, version, canonical, scripts, tags, notes, last push per script):
  setest sidecar show <blueprint>
  setest sidecar set <blueprint> [--family F] [--version V] [--canonical true|false] [--add-tag T] [--remove-tag T]
                     [--scripts FS,MS] [--notes TEXT] [--tested FS=true|false|null]
  setest sidecar missing           blueprints whose sidecar disappeared (e.g. the game re-saved them)
  setest sidecar restore <blueprint>   write it back from the index, else the newest snapshot, else a legacy _setest-backup copy
  setest sidecar forget <blueprint>    stop offering to restore it

Families (versions of the same blueprint; from sidecars, else names: Ship_2, Ship (3), Ship - Copy, Ship v2):
  setest family list [--name TEXT] [--multi]
  setest family show <family>
  setest family canonical <blueprint>      mark it canonical (clears the others in its family)
  setest family tag <family> --add-tag T | --remove-tag T
  setest family keep-newest <family> [--yes]
  setest family keep <family> --keep NAME[,NAME] [--yes]
  setest family delete-older <family> --before 2026-11-01 | --older-than 30d [--yes]
                                   without --yes only the plan is printed (exit 2). Each deleted folder is snapshotted to
                                   Blueprints\.history first (per-family retention, like every other write).
                                   Canonical blueprints and ones another sidecar names as its source are never deleted.
  setest deleted list | restore <name>   delete snapshots in .history, then legacy _setest-backup\_deleted zips (read only)

Recipes (recipe.json next to a project's setest.json; a group can name its own with --recipe):
  setest check-setup <blueprint> [--code FS | --group MSL] [--setup DockShip]
                                   read-only: what the test needs and what is there (exit 0 ok, 2 something required missing)
  setest apply-setup <blueprint> [--code ..] [--setup ..] [--tag FS=#3[,MS=#1]] [--replace-customdata] [--dry-run]
                                   writes PB tags, the Custom Data sections the scripts own, and the sidecar.
                                   Never creates blocks. One snapshot first; checked again afterwards.
";

        static readonly string[] MoreValueFlags = { "--members", "--notes", "--recipe", "--family", "--version", "--canonical", "--add-tag", "--remove-tag", "--scripts", "--tested", "--before", "--older-than", "--group", "--tag", "--keep" };
        static readonly string[] RepeatFlags = { "--pick", "--tag", "--tested", "--keep" };

        static int MoreCommand(string cmd, Pusher p, Args a, out bool handled)
        {
            handled = true;
            switch (cmd)
            {
                case "group": case "groups": return GroupCmd(p.S, p, a);
                case "sidecar": return SidecarCmd(p, a);
                case "family": case "families": return FamilyCmd(p, a);
                case "deleted": return DeletedCmd(p, a);
                case "check-setup": case "check": return CheckSetupCmd(p, a, false);
                case "apply-setup": case "apply": return CheckSetupCmd(p, a, true);
            }
            handled = false;
            return 0;
        }

        static List<string> CommaList(string v)
        {
            return (v ?? "").Split(new[] { ',', ';', '+', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        // ---------------- groups ----------------

        static int GroupCmd(AppSettings s, Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list":
                    if (s.Groups.Count == 0) { Console.WriteLine("No groups. Add one with: setest group add MSL --name \"Missile launch\" --members MS,MG,TC"); return 0; }
                    foreach (var g in s.Groups)
                    {
                        var missing = new List<string>();
                        var mem = s.Members(g, missing);
                        Console.WriteLine(g.CodeU.PadRight(7) + g.DisplayName);
                        Console.WriteLine("    members: " + string.Join(", ", g.Members.Select(m => m + (missing.Contains(m) ? " (not open)" : ""))));
                        var dirs = p.GroupBlueprintDirs(g);
                        Console.WriteLine("    blueprints: " + (dirs.Count == 0 ? "none named " + s.TestPrefix + g.CodeU + "-*" : string.Join(", ", dirs.Select(Path.GetFileName))));
                        var rp = g.RecipePath(s);
                        Console.WriteLine("    recipe: " + (rp != null ? rp + (File.Exists(rp) ? "" : " (missing)") : "members' recipe.json combined"));
                        if (!string.IsNullOrWhiteSpace(g.Notes)) Console.WriteLine("    notes: " + g.Notes);
                    }
                    return 0;
                case "add":
                    {
                        if (a.Pos.Count < 2 || a.Get("--members") == null) { Console.Error.WriteLine("Usage: setest group add <code> --name NAME --members MS,MG,TC [--notes T] [--recipe FILE] [--replace]"); return 1; }
                        var g = new GroupDef { Code = a.Pos[1], Name = a.Get("--name"), Members = CommaList(a.Get("--members")), Notes = a.Get("--notes"), Recipe = a.Get("--recipe") };
                        var err = s.AddGroup(g, a.Has("--replace"));
                        if (err != null) { Console.Error.WriteLine(err); return 1; }
                        var missing = new List<string>(); s.Members(g, missing);
                        Console.WriteLine("Group " + g.CodeU + " · " + g.DisplayName + " = " + string.Join(" + ", g.Members) + (missing.Count > 0 ? "   (not open yet: " + string.Join(", ", missing) + ")" : ""));
                        return 0;
                    }
                case "remove": case "delete":
                    if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest group remove <code>"); return 1; }
                    if (!s.RemoveGroup(a.Pos[1])) { Console.Error.WriteLine("No group '" + a.Pos[1] + "'."); return 1; }
                    Console.WriteLine("Removed group " + a.Pos[1].ToUpperInvariant() + ". Projects and blueprints were not touched.");
                    return 0;
                default: Console.Error.WriteLine("Unknown group command '" + sub + "'. Use list, add or remove."); return 1;
            }
        }

        static int PushGroupCmd(Pusher p, Args a, GroupDef g)
        {
            var o = new PushOptions { Code = g.CodeU, Blueprint = a.Get("--blueprint"), CustomData = ParseCd(a), DryRun = a.Has("--dry-run"), SkipCurrent = !a.Has("--again") };
            if (a.Get("--pick") != null || a.Get("--script") != null) { Console.Error.WriteLine("--pick and --script are for one script; push a member alone for that (setest push MS --blueprint ...)."); return 1; }
            var res = p.PushGroup(g.CodeU, o, new CliDecider { Force = a.Has("--force"), All = true });
            if (res.Count == 0) return 3;
            Console.WriteLine();
            foreach (var bp in res.GroupBy(r => r.Blueprint))
            {
                Console.WriteLine(bp.Key);
                foreach (var r in bp) Console.WriteLine("    " + (r.Code ?? "").PadRight(5) + r.Status.ToString().ToLowerInvariant().PadRight(14) + r.Message);
            }
            if (res.Any(r => r.Status == PushStatus.Failed)) return 1;
            if (res.Any(r => r.Status == PushStatus.NeedsDecision)) return 2;
            return 0;
        }

        // ---------------- sidecars ----------------

        static BlueprintIndex FreshIndex(Pusher p, Args a)
        {
            var idx = OpenIndex(p);
            if (!a.Has("--no-refresh") || idx.Entries.Count == 0) idx.Refresh();
            return idx;
        }

        static void PrintSidecar(Sidecar sc)
        {
            Console.WriteLine("    family:    " + sc.Family);
            Console.WriteLine("    version:   " + sc.Version);
            Console.WriteLine("    canonical: " + (sc.Canonical ? "yes ★" : "no"));
            Console.WriteLine("    scripts:   " + string.Join(", ", sc.Scripts));
            Console.WriteLine("    tags:      " + string.Join(", ", sc.Tags));
            if (!string.IsNullOrEmpty(sc.Source)) Console.WriteLine("    source:    " + sc.Source);
            if (!string.IsNullOrEmpty(sc.Created)) Console.WriteLine("    created:   " + sc.Created);
            if (!string.IsNullOrEmpty(sc.Notes)) Console.WriteLine("    notes:     " + sc.Notes.Replace("\n", "\n               "));
            foreach (var kv in sc.LastPushed.OrderBy(k => k.Key))
            {
                var t = kv.Value.PushedAtLocal;
                Console.WriteLine("    pushed " + kv.Key.PadRight(4) + " " + kv.Value.Sha + " " + kv.Value.Branch + (kv.Value.Dirty ? " +dirty" : "") + "  at " + (t.HasValue ? t.Value.ToString("yyyy-MM-dd HH:mm") : kv.Value.PushedAt) + "  tested: " + kv.Value.TestedText);
            }
        }

        static bool? ParseTri(string v)
        {
            switch ((v ?? "").Trim().ToLowerInvariant())
            {
                case "true": case "yes": case "1": case "ok": case "pass": return true;
                case "false": case "no": case "0": case "fail": return false;
                case "null": case "": case "unknown": case "-": return null;
            }
            throw new ArgumentException("'" + v + "' is not true, false or null");
        }

        static int SidecarCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "";
            switch (sub)
            {
                case "show":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest sidecar show <blueprint>"); return 1; }
                        var dir = p.ResolveBlueprintDir(a.Pos[1]);
                        var sc = Sidecar.Load(dir);
                        Console.WriteLine(Path.GetFileName(dir) + (sc == null ? ": no " + Sidecar.FileName + " (family guessed from the name: " + FamilyName.Guess(Path.GetFileName(dir)) + ")" : ""));
                        if (sc != null) PrintSidecar(sc);
                        return 0;
                    }
                case "set":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest sidecar set <blueprint> [--family F] [--canonical true|false] [--add-tag T] ..."); return 1; }
                        var dir = p.ResolveBlueprintDir(a.Pos[1]);
                        var sc = Sidecar.Load(dir) ?? Sidecar.New(Path.GetFileName(dir), null, null, null);
                        if (a.Get("--family") != null) sc.Family = a.Get("--family").Trim();
                        if (a.Get("--version") != null) sc.Version = a.Get("--version").Trim();
                        if (a.Get("--notes") != null) sc.Notes = a.Get("--notes");
                        if (a.Get("--scripts") != null) sc.Scripts = CommaList(a.Get("--scripts")).Select(x => x.ToUpperInvariant()).ToList();
                        foreach (var t in CommaList(a.Get("--add-tag"))) sc.AddTag(t);
                        foreach (var t in CommaList(a.Get("--remove-tag"))) sc.RemoveTag(t);
                        foreach (var t in CommaList(a.Get("--tested")))
                        {
                            var kv = t.Split('=');
                            if (kv.Length != 2) { Console.Error.WriteLine("--tested CODE=true|false|null"); return 1; }
                            LastPush lp;
                            if (!sc.LastPushed.TryGetValue(kv[0].Trim(), out lp)) { Console.Error.WriteLine("No push of " + kv[0].Trim().ToUpperInvariant() + " recorded in this sidecar yet."); return 1; }
                            lp.Tested = ParseTri(kv[1]);
                        }
                        string bk = null;
                        if (a.Get("--canonical") != null)
                        {
                            var want = ParseTri(a.Get("--canonical")) == true;
                            if (want)
                            {
                                bk = p.SaveSidecar(dir, sc);
                                var idx = FreshIndex(p, a);
                                foreach (var c in p.SetCanonical(idx, dir)) Console.WriteLine("  " + c);
                                idx.UpdateSidecars();
                                sc = Sidecar.Load(dir);
                            }
                            else sc.Canonical = false;
                        }
                        var b2 = p.SaveSidecar(dir, sc);
                        Console.WriteLine("Saved " + Sidecar.PathIn(dir) + ((bk ?? b2) != null ? "   (old one backed up to " + (bk ?? b2) + ")" : ""));
                        PrintSidecar(sc);
                        return 0;
                    }
                case "missing":
                    {
                        var idx = FreshIndex(p, a);
                        var list = idx.Entries.Where(e => e.SidecarMissing).ToList();
                        if (list.Count == 0) { Console.WriteLine("No missing sidecars."); return 0; }
                        foreach (var e in list) Console.WriteLine(e.Name + "   last seen " + new DateTime(e.SidecarTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "   (setest sidecar restore \"" + e.Name + "\")");
                        return 0;
                    }
                case "restore":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest sidecar restore <blueprint>"); return 1; }
                        var idx = OpenIndex(p);
                        string from;
                        var path = p.RestoreSidecar(idx, a.Pos[1], out from);
                        Console.WriteLine("Restored " + path + " from " + from);
                        idx.UpdateSidecars();
                        return 0;
                    }
                case "forget":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest sidecar forget <blueprint>"); return 1; }
                        var idx = OpenIndex(p);
                        idx.ForgetSidecar(p.ResolveBlueprintDir(a.Pos[1]));
                        Console.WriteLine("Forgot the missing sidecar of " + a.Pos[1] + ".");
                        return 0;
                    }
                default: Console.Error.WriteLine("Usage: setest sidecar show|set|missing|restore|forget ..."); return 1;
            }
        }

        // ---------------- families ----------------

        static void PrintFamily(FamilyInfo f, IEnumerable<BpEntry> all)
        {
            Console.WriteLine(f.Name + "   (" + f.Members.Count + " version(s), " + BlueprintIndex.FormatBytes(f.Bytes) + ")");
            var allList = all.ToList();
            foreach (var m in f.Members)
            {
                var why = Families.ProtectReason(m, allList);
                Console.WriteLine(string.Format("  {0} {1,-44} {2,-16} {3,9}  {4}{5}{6}", m.Canonical ? "★" : " ", m.Name.Length > 44 ? m.Name.Substring(0, 43) + "…" : m.Name,
                    m.Changed.ToString("yyyy-MM-dd HH:mm"), BlueprintIndex.FormatBytes(m.FolderBytes),
                    m.HasSidecar ? "sidecar" + (m.Version != null ? " " + m.Version : "") : m.SidecarMissing ? "SIDECAR MISSING" : "name guess",
                    m.Tags.Count > 0 ? "  tags " + m.TagsText : "", why != null && !m.Canonical ? "  (kept: " + why + ")" : ""));
            }
        }

        static void PrintPlan(DeletePlan plan)
        {
            foreach (var d in plan.Delete) Console.WriteLine("  delete  " + d.Name + "   " + d.Changed.ToString("yyyy-MM-dd HH:mm") + "   " + BlueprintIndex.FormatBytes(d.FolderBytes));
            foreach (var k in plan.Keep) Console.WriteLine("  keep    " + k.Name);
            foreach (var pr in plan.Protected) Console.WriteLine("          " + pr.Key.Name + " is kept: " + pr.Value);
            Console.WriteLine(plan.Summary);
        }

        static int FamilyCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            var idx = FreshIndex(p, a);
            var fams = Families.Build(idx.Entries);
            Func<FamilyInfo> fam = () =>
            {
                if (a.Pos.Count < 2) throw new ArgumentException("Which family? (setest family list)");
                var f = fams.FirstOrDefault(x => string.Equals(x.Name, a.Pos[1], StringComparison.OrdinalIgnoreCase));
                if (f == null)
                {
                    var e = idx.Find(a.Pos[1]);
                    if (e != null) f = fams.FirstOrDefault(x => string.Equals(x.Name, e.Family, StringComparison.OrdinalIgnoreCase));
                }
                if (f == null) throw new ArgumentException("No family or blueprint '" + a.Pos[1] + "'");
                return f;
            };
            switch (sub)
            {
                case "list":
                    {
                        var list = fams.Where(f => a.Get("--name") == null || f.Name.IndexOf(a.Get("--name"), StringComparison.OrdinalIgnoreCase) >= 0)
                                       .Where(f => !a.Has("--multi") || f.Members.Count > 1).ToList();
                        Console.WriteLine(string.Format("{0,-40} {1,8} {2,10}  {3,-16}  {4}", "Family", "Versions", "Size", "Newest", "Canonical"));
                        foreach (var f in list)
                            Console.WriteLine(string.Format("{0,-40} {1,8} {2,10}  {3,-16}  {4}", f.Name.Length > 40 ? f.Name.Substring(0, 39) + "…" : f.Name, f.Members.Count, BlueprintIndex.FormatBytes(f.Bytes),
                                f.Newest.Changed.ToString("yyyy-MM-dd HH:mm"), f.Canonical != null ? "★ " + f.Canonical.Name : ""));
                        Console.WriteLine(list.Count + " families (" + list.Sum(f => f.Members.Count) + " blueprints)");
                        return 0;
                    }
                case "show": PrintFamily(fam(), idx.Entries); return 0;
                case "canonical":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest family canonical <blueprint>"); return 1; }
                        foreach (var c in p.SetCanonical(idx, a.Pos[1])) Console.WriteLine("  " + c);
                        idx.UpdateSidecars();
                        return 0;
                    }
                case "tag":
                    {
                        var f = fam();
                        if (a.Get("--add-tag") == null && a.Get("--remove-tag") == null) { Console.Error.WriteLine("Usage: setest family tag <family> --add-tag T | --remove-tag T"); return 1; }
                        var n = p.TagFamily(idx, f.Name, a.Get("--add-tag"), a.Get("--remove-tag"));
                        idx.UpdateSidecars();
                        Console.WriteLine(n + " sidecar(s) written in family " + f.Name);
                        return 0;
                    }
                case "keep-newest": case "keep": case "delete-older":
                    {
                        var f = fam();
                        DeletePlan plan;
                        if (sub == "keep-newest") plan = Families.KeepNewest(f, idx.Entries, p.DeletedDays);
                        else if (sub == "keep")
                        {
                            var keep = CommaList(a.Get("--keep"));
                            if (keep.Count == 0) { Console.Error.WriteLine("Usage: setest family keep <family> --keep NAME[,NAME]"); return 1; }
                            var unknown = keep.Where(k => !f.Members.Any(m => string.Equals(m.Name, k, StringComparison.OrdinalIgnoreCase))).ToList();
                            if (unknown.Count > 0) { Console.Error.WriteLine("Not in family " + f.Name + ": " + string.Join(", ", unknown)); return 1; }
                            plan = Families.KeepSelected(f, idx.Entries, keep, p.DeletedDays);
                        }
                        else
                        {
                            DateTime cut;
                            if (a.Get("--before") != null) { if (!DateTime.TryParse(a.Get("--before"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out cut)) { Console.Error.WriteLine("--before: use a date like 2026-11-01"); return 1; } }
                            else if (a.Get("--older-than") != null) { if (!ParseSince(a.Get("--older-than"), out cut)) { Console.Error.WriteLine("--older-than: use 30d, 12h or 2w"); return 1; } }
                            else { Console.Error.WriteLine("Usage: setest family delete-older <family> --before DATE | --older-than 30d"); return 1; }
                            plan = Families.OlderThan(f, idx.Entries, cut, p.DeletedDays);
                        }
                        PrintPlan(plan);
                        if (plan.Delete.Count == 0) return 0;
                        if (!a.Has("--yes")) { Console.WriteLine("Nothing deleted. Re-run with --yes to delete (each folder is snapshotted to " + p.History.Root + " first)."); return 2; }
                        var done = p.DeleteBlueprints(plan.Delete, m => Console.WriteLine("  " + m));
                        idx.Refresh();
                        Console.WriteLine("Deleted " + done.Count + " blueprint(s); snapshots " + string.Join(", ", done.Select(d => d.SnapshotId)) + ". Undo with: setest deleted restore <name>");
                        return 0;
                    }
                default: Console.Error.WriteLine("Unknown family command '" + sub + "'. Use list, show, canonical, tag, keep-newest, keep or delete-older."); return 1;
            }
        }

        static int DeletedCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list":
                    {
                        var list = p.DeletedList();
                        if (list.Count == 0) { Console.WriteLine("No deleted blueprints (delete snapshots in " + p.History.Root + ", legacy zips in " + DeletedCatalog.Folder(p.BackupRoot) + ")."); return 0; }
                        foreach (var r in list)
                            Console.WriteLine(string.Format("{0,-44} deleted {1:yyyy-MM-dd HH:mm}  {2,9} -> {3,9}  {4}{5}", r.Name, SafeDeleted(r), BlueprintIndex.FormatBytes(r.Bytes), BlueprintIndex.FormatBytes(r.ZipBytes),
                                r.Legacy ? "legacy " + r.Zip : "snapshot " + r.SnapshotId, File.Exists(r.Zip) ? (Directory.Exists(r.Path) ? "  (folder exists again)" : "") : "  (ARCHIVE MISSING)"));
                        return 0;
                    }
                case "restore":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: setest deleted restore <name | snapshot id>"); return 1; }
                        var dest = p.RestoreDeleted(a.Pos[1]);
                        Console.WriteLine("Restored " + dest);
                        return 0;
                    }
                case "purge":
                    Console.WriteLine("Purge is off: old _setest-backup files are never deleted now. Snapshots in " + p.History.Root + " follow the per-family retention.");
                    return 0;
                default: Console.Error.WriteLine("Usage: setest deleted list | restore <name>"); return 1;
            }
        }

        static DateTime SafeDeleted(DeletedRecord r) { try { return r.Deleted.ToLocalTime(); } catch { return DateTime.MinValue; } }

        // ---------------- recipes ----------------

        static SetupOptions SetupOpts(Args a, out string error)
        {
            error = null;
            var o = new SetupOptions { Code = a.Get("--group") ?? a.Get("--code"), Setup = a.Get("--setup"), ReplaceCustomData = a.Has("--replace-customdata") };
            foreach (var t in CommaList(a.Get("--tag")))
            {
                var kv = t.Split('=');
                int i;
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim().TrimStart('#'), out i)) { error = "--tag CODE=#INDEX (for example --tag MS=#3); see the PB list in check-setup"; return null; }
                List<int> l;
                if (!o.TagPicks.TryGetValue(kv[0].Trim(), out l)) o.TagPicks[kv[0].Trim()] = l = new List<int>();
                l.Add(i);
            }
            return o;
        }

        public static void PrintReport(SetupReport r, TextWriter w)
        {
            w.WriteLine(r.Blueprint + " · " + (r.IsGroup ? "group " : "") + r.Target + " · setup " + (r.SetupName ?? "?") + (string.IsNullOrEmpty(r.Description) ? "" : " — " + r.Description));
            foreach (var s in r.Sources) w.WriteLine("  recipe: " + s);
            foreach (var pr in r.Problems) w.WriteLine("  recipe problem: " + pr);
            if (r.Error != null) { w.WriteLine("  " + r.Error); return; }
            foreach (var i in r.Items)
                w.WriteLine("  " + (i.Ok && !i.Fixable ? "OK      " : i.Fixable ? "WRITE   " : i.Required ? "MISSING " : "optional") + " " + (i.Code != null ? "[" + i.Code + "] " : "") + i.What + (string.IsNullOrEmpty(i.Found) ? "" : " — " + i.Found) + (string.IsNullOrEmpty(i.Note) ? "" : "   (" + i.Note + ")"));
            if (r.HasWrites)
            {
                w.WriteLine("  Apply setup would write:");
                foreach (var t in r.Tags) w.WriteLine("    tag PB #" + t.PbIndex + " '" + t.PbName + "' with " + t.Tag);
                foreach (var t in r.BlockTags) w.WriteLine("    tag " + t.Tag + " into the " + t.Where + " of " + t.Label);
                foreach (var c in r.CustomData) w.WriteLine("    [" + c.Section + "] in " + c.Label + ": " + (c.Result == IniSections.MergeResult.Added ? "add section" : c.Result == IniSections.MergeResult.KeysAdded ? "add keys " + string.Join(", ", c.Keys) : "replace section"));
                if (r.SidecarChanges) w.WriteLine("    " + Sidecar.FileName + (r.SidecarBefore == null ? " (new)" : "") + ": family " + r.SidecarAfter.Family + ", scripts " + string.Join(", ", r.SidecarAfter.Scripts) + (r.SidecarAfter.Tags.Count > 0 ? ", tags " + string.Join(", ", r.SidecarAfter.Tags) : ""));
            }
            w.WriteLine("  " + (r.RequiredMissing == 0 ? "ready" : r.RequiredMissing + " required item(s) missing (build them in game; Apply setup never creates blocks)") + (r.OptionalMissing > 0 ? ", " + r.OptionalMissing + " optional missing" : ""));
        }

        static int CheckSetupCmd(Pusher p, Args a, bool apply)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: setest " + (apply ? "apply-setup" : "check-setup") + " <blueprint> [--code FS | --group MSL] [--setup NAME]"); return 1; }
            string err;
            var o = SetupOpts(a, out err);
            if (o == null) { Console.Error.WriteLine(err); return 1; }
            var dir = p.ResolveBlueprintDir(a.Pos[0]);
            if (!apply)
            {
                var r = SetupChecker.Check(p.S, dir, o);
                PrintReport(r, Console.Out);
                Mem.Release();
                return r.Error != null ? 1 : r.RequiredMissing > 0 ? 2 : 0;
            }
            var ar = p.ApplySetup(dir, o, a.Has("--dry-run"));
            if (ar.DryRun) { PrintReport(ar.Before, Console.Out); Console.WriteLine("Dry run: nothing written."); return ar.Before.Error != null ? 1 : ar.Before.RequiredMissing > 0 ? 2 : 0; }
            if (ar.Wrote.Count > 0) { Console.WriteLine("Wrote:"); foreach (var x in ar.Wrote) Console.WriteLine("  " + x); }
            else if (ar.Error == null) Console.WriteLine("Nothing to write.");
            if (ar.SnapshotId != null) Console.WriteLine("Snapshot: " + ar.SnapshotId);
            if (ar.Error != null) { Console.Error.WriteLine(ar.Error); if (ar.Before != null && ar.Before.Error == null) PrintReport(ar.Before, Console.Out); return 1; }
            Console.WriteLine("After:");
            PrintReport(ar.After, Console.Out);
            return ar.After.RequiredMissing > 0 ? 2 : 0;
        }
    }
}
