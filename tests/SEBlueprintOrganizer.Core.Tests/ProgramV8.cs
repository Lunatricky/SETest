using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v8: plurals, the data\ layout, the one-time migration, the notes file name, the Workshop filter. All in %TEMP%\bpo-tests.</summary>
    static partial class Program
    {
        static void PluralTests()
        {
            Eq("1 blueprint", "1 blueprint", Plural.N(1, "blueprint"));
            Eq("2 blueprints", "2 blueprints", Plural.N(2, "blueprint"));
            Eq("0 blueprints", "0 blueprints", Plural.N(0, "blueprint"));
            Eq("1 PB", "1 PB", Plural.N(1, "PB"));
            Eq("3 PBs", "3 PBs", Plural.N(3, "PB"));
            Eq("1 family", "1 family", Plural.N(1, "family", "families"));
            Eq("2 families", "2 families", Plural.N(2, "family", "families"));
            Eq("long counts", "5000000000 blueprints", Plural.N(5000000000L, "blueprint"));
        }

        static void AppPathsTests()
        {
            var root = Path.Combine(Tmp, "apppaths");
            // first run: the files next to the exe move into data\
            var exe = Path.Combine(root, "app1"); Directory.CreateDirectory(exe);
            File.WriteAllText(Path.Combine(exe, "settings.json"), "{\"a\":1}");
            File.WriteAllText(Path.Combine(exe, "bpindex.json"), "{}");
            File.WriteAllText(Path.Combine(exe, "workshop-titles.json"), "{}");
            File.WriteAllText(Path.Combine(exe, "bpo.log"), "log");
            File.WriteAllText(Path.Combine(exe, "SEBlueprintOrganizer.exe"), "exe");
            var data = AppPaths.Init(exe, Path.Combine(root, "local1"));
            Eq("data folder next to the exe", Path.Combine(exe, "data"), data);
            Check("not the fallback", !AppPaths.UsedFallback);
            Check("settings, index, titles and log moved into data", new[] { "settings.json", "bpindex.json", "workshop-titles.json", "bpo.log" }.All(f => File.Exists(Path.Combine(data, f)) && !File.Exists(Path.Combine(exe, f))));
            Eq("four files moved", 4, AppPaths.Moved.Count);
            Check("the exe stays at the top", File.Exists(Path.Combine(exe, "SEBlueprintOrganizer.exe")));
            Eq("settings path", Path.Combine(data, "settings.json"), AppPaths.SettingsPath);
            Eq("log path", Path.Combine(data, "bpo.log"), AppPaths.LogPath);
            Eq("settings content kept", "{\"a\":1}", File.ReadAllText(AppPaths.SettingsPath));
            // second start: nothing moves, nothing is overwritten
            AppPaths.Init(exe, Path.Combine(root, "local1"));
            Eq("second start moves nothing", 0, AppPaths.Moved.Count);
            File.WriteAllText(Path.Combine(exe, "settings.json"), "{\"stray\":1}");
            AppPaths.Init(exe, Path.Combine(root, "local1"));
            Eq("a file already in data wins", "{\"a\":1}", File.ReadAllText(AppPaths.SettingsPath));
            Check("the stray copy is left where it is", File.Exists(Path.Combine(exe, "settings.json")));

            // an exe folder that is not writable: %LOCALAPPDATA%\SEBlueprintOrganizer
            var exe2 = Path.Combine(root, "app2"); Directory.CreateDirectory(exe2);
            File.WriteAllText(Path.Combine(exe2, "data"), "a file where the folder should be");
            var la = Path.Combine(root, "local2");
            var d2 = AppPaths.Init(exe2, la);
            Check("fallback used", AppPaths.UsedFallback);
            Eq("fallback folder", Path.Combine(la, "SEBlueprintOrganizer"), d2);
            Check("fallback folder created", Directory.Exists(d2));
            Check("describe says why", AppPaths.Describe().IndexOf("LOCALAPPDATA", StringComparison.OrdinalIgnoreCase) >= 0 || AppPaths.Describe().IndexOf("SEBlueprintOrganizer", StringComparison.Ordinal) >= 0, AppPaths.Describe());

            // leaveFilesAlone (bpo migrate): only sets the paths
            var exe3 = Path.Combine(root, "app3"); Directory.CreateDirectory(exe3);
            File.WriteAllText(Path.Combine(exe3, "settings.json"), "{}");
            AppPaths.Init(exe3, null, true);
            Check("leaveFilesAlone creates and moves nothing", File.Exists(Path.Combine(exe3, "settings.json")) && !Directory.Exists(Path.Combine(exe3, "data")));
        }

        static void NotesFileNameTests()
        {
            var d = Path.Combine(Tmp, "notesname"); Directory.CreateDirectory(d);
            Eq("notes file name", "bpo-notes.json", Sidecar.FileName);
            new Sidecar { Family = "Fam", Notes = "n" }.Save(d);
            Check("written as bpo-notes.json", File.Exists(Path.Combine(d, "bpo-notes.json")));
            Check("no old-named file written", !File.Exists(Path.Combine(d, "setest-bp.json")));
            Eq("round trip", "Fam", Sidecar.Load(d).Family);
            var d2 = Path.Combine(Tmp, "notesname-old"); Directory.CreateDirectory(d2);
            File.WriteAllText(Path.Combine(d2, "setest-bp.json"), "{\"family\":\"Old\"}");
            Check("an old-named file is not read (no fallback)", !Sidecar.Exists(d2) && Sidecar.Load(d2) == null);
            Eq("manifest name", "blueprint-organizer.json", Manifest.FileName);
        }

        static string[] TreeFiles(string root)
        {
            return Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => f.Substring(root.Length) + "|" + new FileInfo(f).Length).OrderBy(x => x, StringComparer.Ordinal).ToArray() : new string[0];
        }

        static void MigrationTests()
        {
            var root = Path.Combine(Tmp, "migrate");
            var local = Path.Combine(root, "Blueprints", "local");
            var a = WriteBp(Path.Combine(local, "Ships", "Alpha"), Grid("g", "0"));
            var b = WriteBp(Path.Combine(local, "Beta"), Grid("g", "0"));
            var c = WriteBp(Path.Combine(local, "Gamma"), Grid("g", "0"));
            var both = WriteBp(Path.Combine(local, "Both"), Grid("g", "0"));
            File.WriteAllText(Path.Combine(a, "setest-bp.json"), "{\"family\":\"Alpha\",\"notes\":\"x\"}");
            File.WriteAllText(Path.Combine(b, "setest-bp.json"), "{\"family\":\"Beta\"}");
            File.WriteAllText(Path.Combine(both, "setest-bp.json"), "{\"family\":\"OldBoth\"}");
            File.WriteAllText(Path.Combine(both, "bpo-notes.json"), "{\"family\":\"NewBoth\"}");
            var prjA = Path.Combine(root, "scripts", "A"); Directory.CreateDirectory(prjA);
            var prjB = Path.Combine(root, "scripts", "B"); Directory.CreateDirectory(prjB);
            var prjC = Path.Combine(root, "scripts", "C"); Directory.CreateDirectory(prjC);   // already migrated
            File.WriteAllText(Path.Combine(prjA, "setest.json"), "{\"code\":\"AA\"}");
            File.WriteAllText(Path.Combine(prjB, "setest.json"), "{\"code\":\"BB\"}");
            File.WriteAllText(Path.Combine(prjC, "blueprint-organizer.json"), "{\"code\":\"CC\"}");
            var app = Path.Combine(root, "publish"); Directory.CreateDirectory(app);
            File.WriteAllText(Path.Combine(app, "settings.json"), "{}");
            File.WriteAllText(Path.Combine(app, "bpindex.json"), "{}");
            File.WriteAllText(Path.Combine(app, "setest.log"), "old line\r\n");
            File.WriteAllText(Path.Combine(app, "SEBlueprintOrganizer.exe"), "exe");
            AppPaths.Init(Path.Combine(root, "runner"), null, true);
            var s = new AppSettings { BlueprintsDir = local, ProjectFolders = new List<string> { prjA, prjB, prjC, Path.Combine(root, "scripts", "gone") } };

            var before = TreeFiles(root);
            var dry = Migration.Run(s, true, new[] { app });
            Eq("dry run touches nothing", string.Join("\n", before), string.Join("\n", TreeFiles(root)));
            Check("dry run flagged", dry.DryRun);
            Eq("dry: notes files", 2, dry.Done("notes"));
            Eq("dry: manifests", 2, dry.Done("manifest"));
            Eq("dry: data files (settings, index, log)", 3, dry.Done("file"));
            Eq("dry: one conflict (both names exist)", 1, dry.Conflicts);
            Eq("dry: project folders looked at (missing one skipped)", 3, dry.ProjectFolders);
            Check("dry: blueprint folders counted", dry.BlueprintFolders >= 4);

            var real = Migration.Run(s, false, new[] { app });
            Eq("real: notes files match the dry run", dry.Done("notes"), real.Done("notes"));
            Eq("real: manifests match the dry run", dry.Done("manifest"), real.Done("manifest"));
            Eq("real: data files match the dry run", dry.Done("file"), real.Done("file"));
            Eq("real: conflicts match the dry run", dry.Conflicts, real.Conflicts);
            Eq("real: nothing failed", 0, real.Failed);
            Check("notes renamed with their content", File.ReadAllText(Path.Combine(a, "bpo-notes.json")).Contains("\"notes\":\"x\"") && !File.Exists(Path.Combine(a, "setest-bp.json")) && File.Exists(Path.Combine(b, "bpo-notes.json")));
            Check("the conflict keeps both files untouched", File.ReadAllText(Path.Combine(both, "bpo-notes.json")).Contains("NewBoth") && File.Exists(Path.Combine(both, "setest-bp.json")));
            Check("manifests renamed", File.Exists(Path.Combine(prjA, "blueprint-organizer.json")) && !File.Exists(Path.Combine(prjA, "setest.json")) && File.Exists(Path.Combine(prjB, "blueprint-organizer.json")));
            Check("the migrated project is left alone", File.ReadAllText(Path.Combine(prjC, "blueprint-organizer.json")).Contains("CC"));
            var data = Path.Combine(app, "data");
            Check("settings, index and log moved into data", File.Exists(Path.Combine(data, "settings.json")) && File.Exists(Path.Combine(data, "bpindex.json")) && File.Exists(Path.Combine(data, "bpo.log")) && !File.Exists(Path.Combine(app, "setest.log")) && !File.Exists(Path.Combine(app, "settings.json")));
            Check("old log lines kept", File.ReadAllText(Path.Combine(data, "bpo.log")).Contains("old line"));
            Check("the exe is not touched", File.Exists(Path.Combine(app, "SEBlueprintOrganizer.exe")));

            var again = Migration.Run(s, false, new[] { app });
            Eq("second run: nothing left to rename (notes)", 0, again.Done("notes"));
            Eq("second run: nothing left to rename (manifests)", 0, again.Done("manifest"));
            Eq("second run: nothing left to rename (files)", 0, again.Done("file"));
            Check("old name no longer read after the run", Sidecar.Load(a).Notes == "x" && Manifest.FindIn(prjA) != null);
        }

        static void WorkshopFilterTests()
        {
            Func<string, string[], string[], BpEntry> E = (name, codes, ws) => new BpEntry
            {
                Name = name, Path = "C:\\l\\" + name, RelPath = name, Codes = codes.ToList(),
                Sidecar = ws.Length == 0 ? null : new Sidecar { WorkshopLinks = ws.Select(id => new WorkshopLink { WorkshopId = id }).ToList() }
            };
            var all = new List<BpEntry> { E("A", new[] { "FS" }, new[] { "111" }), E("B", new[] { "FS", "CS" }, new string[0]), E("C", new string[0], new[] { "111", "222" }), E("D", new[] { "CS" }, new[] { "222" }), E("E", new string[0], new string[0]) };
            Func<LibraryView, string> names = v => string.Join(",", v.Filter(all).Select(e => e.Name));
            var v1 = new LibraryView();
            v1.SetWorkshop("111", true);
            Eq("one workshop script filters by the recorded links", "A,C", names(v1));
            Eq("one selected item", 1, v1.TickedCount);
            v1.SetWorkshop("222", true);
            Eq("two workshop scripts: AND", "C", names(v1));
            v1.MatchAll = false;
            Eq("two workshop scripts: ANY", "A,C,D", names(v1));
            v1.MatchAll = true;
            v1.SetScript("FS", true);
            Eq("local + workshop together: AND", "", names(v1));
            v1.SetWorkshop("222", false);
            Eq("local FS + workshop 111: AND", "A", names(v1));
            v1.MatchAll = false;
            Eq("local FS + workshop 111: ANY", "A,B,C", names(v1));
            Eq("search narrows inside the filter", "B", string.Join(",", v1.Filter(all, "cs").Select(e => e.Name)));
            Check("workshop selection survives and clears", v1.IsWorkshopSelected("111") && !v1.IsWorkshopSelected("222"));
            v1.ClearScript();
            Eq("clear -> everything", 5, v1.Filter(all).Count());
        }
    }
}
