using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    public enum CheckState { Ok, Warn, Fail, Skipped, Info }

    public class StaticCheck
    {
        public CheckState State;
        public string Code, Name, Result;
        public string Mark { get { return State == CheckState.Ok ? "✓" : State == CheckState.Warn ? "!" : State == CheckState.Fail ? "✗" : State == CheckState.Skipped ? "–" : "i"; } }
        public override string ToString() { return Mark + " " + (Code != null ? "[" + Code + "] " : "") + Name + ": " + Result; }
    }

    public class ForeignSection
    {
        public string Block, PbCode, Section, Owner;
        public override string ToString() { return Block + " (" + PbCode + ") contains [" + Section + "], owned by " + Owner; }
    }

    public class StaticReport
    {
        public string Dir, Name, RelPath, Error;
        public List<string> Codes = new List<string>();
        public List<StaticCheck> Checks = new List<StaticCheck>();
        public List<ForeignSection> Foreign = new List<ForeignSection>();
        public DateTime When = DateTime.Now;
        public int Fails { get { return Checks.Count(c => c.State == CheckState.Fail); } }
        public int Warns { get { return Checks.Count(c => c.State == CheckState.Warn); } }
        public bool Ok { get { return Error == null && Fails == 0; } }
        public string Summary { get { return Error != null ? "error: " + Error : Fails + " failed, " + Plural.N(Warns, "warning") + ", " + Plural.N(Foreign.Count, "foreign section"); } }
    }

    /// <summary>
    /// Static test: read-only inspection of a blueprint on disk. Tagged PBs hold a script, recipe items (only when the script has a
    /// recipe.json; otherwise skipped, not an error), INI defaults only after a fresh install, other scripts' Custom Data sections in a script's
    /// PB flagged for manual review. Never writes and never restores anything.
    /// </summary>
    public static class StaticTest
    {
        public static StaticReport Run(AppSettings s, string dir, string setup = null, IEnumerable<string> codes = null)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var rep = new StaticReport { Dir = dir, Name = Path.GetFileName(dir), RelPath = LibraryScan.RelPath(AppSettings.Expand(s.BlueprintsDir), dir) };
            if (!File.Exists(Path.Combine(dir, "bp.sbc"))) { rep.Error = "no bp.sbc in " + dir; return rep; }
            var entry = BlueprintIndex.Parse(dir);
            if (entry.Error != null) { rep.Error = entry.Error; return rep; }
            string scErr;
            var sc = Sidecar.TryLoad(dir, out scErr);
            entry.SidecarScripts = sc != null ? new List<string>(sc.Scripts) : new List<string>();
            var scan = BlueprintScan.Read(dir);
            if (scan.Error != null) { rep.Error = scan.Error; return rep; }
            rep.Codes = codes != null ? codes.Select(c => c.Trim().ToUpperInvariant()).ToList() : Library.CodesOf(entry, s.Projects);

            if (scErr != null) rep.Checks.Add(new StaticCheck { State = CheckState.Warn, Name = "Notes file", Result = scErr });
            else rep.Checks.Add(new StaticCheck { State = CheckState.Info, Name = "Notes file", Result = sc == null ? "no " + Sidecar.FileName + " (created on the first update)" : "family " + (sc.Family ?? "-") + ", scripts " + (sc.Scripts.Count == 0 ? "-" : string.Join(", ", sc.Scripts)) });
            if (rep.Codes.Count == 0) rep.Checks.Add(new StaticCheck { State = CheckState.Info, Name = "Scripts", Result = "no open project's tag, stamp or notes file code in this blueprint" });

            var pbs = scan.AllBlocks.Where(b => b.PbIndex >= 0).OrderBy(b => b.PbIndex).ToList();
            foreach (var code in rep.Codes)
            {
                var p = s.Find(code);
                if (p == null) { rep.Checks.Add(new StaticCheck { State = CheckState.Info, Code = code, Name = "Project", Result = code + " is not an open project; not checked" }); continue; }
                // tagged PBs contain a script
                var tagged = entry.Pbs.Select((pb, i) => new { pb, i }).Where(x => (x.pb.Name ?? "").IndexOf(p.PbTag, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                var c1 = new StaticCheck { Code = code, Name = "Tagged PBs contain a script" };
                if (tagged.Count == 0) { c1.State = CheckState.Fail; c1.Result = "no PB tagged " + p.PbTag; }
                else
                {
                    var empty = tagged.Where(x => !x.pb.HasProgram).ToList();
                    var other = tagged.Where(x => x.pb.HasProgram && x.pb.Code != null && x.pb.Code != code).ToList();
                    var unstamped = tagged.Where(x => x.pb.HasProgram && x.pb.Code == null).ToList();
                    if (empty.Count > 0) { c1.State = CheckState.Fail; c1.Result = "empty: " + string.Join(", ", empty.Select(x => x.pb.Name)); }
                    else if (other.Count > 0) { c1.State = CheckState.Fail; c1.Result = string.Join(", ", other.Select(x => x.pb.Name + " holds " + x.pb.Code)); }
                    else if (unstamped.Count > 0) { c1.State = CheckState.Warn; c1.Result = "no build stamp in " + string.Join(", ", unstamped.Select(x => x.pb.Name)) + " (not pushed by the app)"; }
                    else { c1.State = CheckState.Ok; c1.Result = string.Join(", ", tagged.Select(x => x.pb.Name + " (" + x.pb.Sha + ")")); }
                }
                rep.Checks.Add(c1);

                // recipe (optional)
                var defs = RecipeDefaults.For(p);
                if (!defs.HasRecipe)
                {
                    rep.Checks.Add(new StaticCheck { State = CheckState.Skipped, Code = code, Name = "Recipe", Result = "skipped: " + p.Name + " has no recipe.json (not an error)" });
                }
                else
                {
                    var name = setup;
                    if (string.IsNullOrWhiteSpace(name)) name = defs.SetupNames.FirstOrDefault(n => string.Equals(n, "Full", StringComparison.OrdinalIgnoreCase)) ?? defs.SetupNames.FirstOrDefault(n => string.Equals(n, "default", StringComparison.OrdinalIgnoreCase)) ?? defs.SetupNames.FirstOrDefault();
                    var chk = SetupChecker.Check(s, dir, new SetupOptions { Code = code, Setup = name }, sc, scan);
                    if (chk.Error != null) rep.Checks.Add(new StaticCheck { State = CheckState.Warn, Code = code, Name = "Recipe (" + (name ?? "?") + ")", Result = chk.Error });
                    else
                    {
                        Action<string, Func<CheckItem, bool>> group = (title, pick) =>
                        {
                            var items = chk.Items.Where(pick).ToList();
                            if (items.Count == 0) return;
                            var req = items.Where(i => i.Required && !i.Ok).ToList();
                            var opt = items.Where(i => !i.Required && !i.Ok).ToList();
                            var st = new StaticCheck { Code = code, Name = title + " (" + chk.SetupName + ")" };
                            if (req.Count > 0) { st.State = CheckState.Fail; st.Result = "missing: " + string.Join("; ", req.Select(i => i.What + (string.IsNullOrEmpty(i.Found) ? "" : " (" + i.Found + ")"))); }
                            else if (opt.Count > 0) { st.State = CheckState.Warn; st.Result = "optional missing: " + string.Join("; ", opt.Select(i => i.What)); }
                            else { st.State = CheckState.Ok; st.Result = Plural.N(items.Count, "item") + " OK"; }
                            rep.Checks.Add(st);
                        };
                        group("Required groups exist", i => i.Kind == CheckKind.Group);
                        group("Blocks against the recipe", i => i.Kind == CheckKind.Block || i.Kind == CheckKind.Grid || i.Kind == CheckKind.PbTag);
                        group("Custom Data sections", i => i.Kind == CheckKind.CustomData || i.Kind == CheckKind.Absent);
                    }
                }

                // INI defaults: only after a fresh install (the update records which sections it created)
                LastPush lp = null;
                if (sc != null) sc.LastPushed.TryGetValue(code, out lp);
                var fresh = lp == null || lp.FreshSections == null ? new List<string>() : lp.FreshSections;
                if (fresh.Count == 0 || !defs.HasRecipe)
                    rep.Checks.Add(new StaticCheck { State = CheckState.Skipped, Code = code, Name = "INI default validation", Result = !defs.HasRecipe ? "skipped: no recipe.json" : "skipped: not a fresh install; player values win and are not flagged" });
                else
                {
                    var diffs = new List<string>();
                    var taggedPbs = pbs.Where(b => (b.Name ?? "").IndexOf(p.PbTag, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    foreach (var it in defs.Items.Where(i => fresh.Contains(i.Section, StringComparer.OrdinalIgnoreCase)))
                    {
                        var blocks = string.IsNullOrWhiteSpace(it.BlockName) ? taggedPbs : scan.AllBlocks.Where(b => string.Equals((b.Name ?? "").Trim(), it.BlockName, StringComparison.OrdinalIgnoreCase)).ToList();
                        foreach (var b in blocks)
                        {
                            var pairs = IniSections.Pairs(b.CustomData ?? "", it.Section);
                            if (pairs == null) { diffs.Add(b.Label + ": [" + it.Section + "] missing"); continue; }
                            foreach (var kv in it.Pairs)
                            {
                                var have = pairs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                                if (have.Key == null) diffs.Add(b.Label + ": " + kv.Key + " missing");
                                else if (have.Value != kv.Value) diffs.Add(b.Label + ": " + kv.Key + "=" + have.Value + " (default " + kv.Value + ")");
                            }
                        }
                    }
                    rep.Checks.Add(new StaticCheck { Code = code, Name = "INI default validation", State = diffs.Count == 0 ? CheckState.Ok : CheckState.Warn, Result = diffs.Count == 0 ? "fresh install of " + string.Join(", ", fresh.Select(f => "[" + f + "]")) + ": defaults present" : string.Join("; ", diffs.Take(8)) + (diffs.Count > 8 ? "; …" : "") });
                }
            }

            // foreign Custom Data in each script's PB: flagged for manual review, never cleared
            foreach (var b in pbs)
            {
                var owner = s.Projects.FirstOrDefault(p => (b.Name ?? "").IndexOf(p.PbTag, StringComparison.OrdinalIgnoreCase) >= 0);
                if (owner == null || string.IsNullOrEmpty(b.CustomData)) continue;
                foreach (var sec in IniSections.SectionNames(b.CustomData))
                {
                    if (owner.Owns(sec)) continue;
                    var other = s.Projects.FirstOrDefault(p => p.Code != owner.Code && p.Owns(sec));
                    if (other != null) rep.Foreign.Add(new ForeignSection { Block = b.Label, PbCode = owner.Code, Section = sec, Owner = other.Code });
                }
            }
            rep.Checks.Add(new StaticCheck
            {
                Name = "Foreign Custom Data",
                State = rep.Foreign.Count == 0 ? CheckState.Ok : CheckState.Warn,
                Result = rep.Foreign.Count == 0 ? "none" : "flagged for manual review: " + string.Join("; ", rep.Foreign.Select(f => f.ToString())),
            });
            Log.Info("Static test " + rep.RelPath + ": " + rep.Summary);
            return rep;
        }
    }
}
