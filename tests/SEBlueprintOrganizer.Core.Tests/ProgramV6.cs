using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v6: script fingerprints, workshop discovery, project finder, Find grids with tagging and workshop updates. All in %TEMP%\bpo-tests.</summary>
    static partial class Program
    {
        /// <summary>A made-up script with its own names and texts. keep: which of the 40 parts are in this version; v: a value that changes between versions.</summary>
        static string FakeScript(string prefix, Func<int, bool> keep, int v = 1, bool minify = false)
        {
            var sb = new StringBuilder();
            sb.Append("// " + prefix + " script\n");
            sb.Append("public Program() { Runtime.UpdateFrequency = UpdateFrequency.Update10; }\n");
            for (int i = 0; i < 40; i++)
            {
                if (!keep(i)) continue;
                var name = minify ? "a" + (char)('a' + i % 26) + (i / 26) : prefix + "Handle" + Words[i % Words.Length] + i;
                var field = minify ? "b" + i : prefix + "State" + Words[(i * 7) % Words.Length] + i;
                sb.Append("    int " + field + " = " + (i * v) + ";\n");
                sb.Append("    void " + name + "(IMyTextSurface surface)\n    {\n");
                sb.Append("        var key = \"" + prefix + " section " + Words[(i * 3) % Words.Length] + " " + i + "\";\n");
                sb.Append("        if (" + field + " > " + (i + 3) + ") { surface.WriteText(key + \" value " + i + "\"); " + field + "--; }\n");
                sb.Append("        else Echo(\"" + prefix + " waiting for " + Words[(i * 5) % Words.Length] + "\");\n    }\n");
            }
            sb.Append("public void Main(string argument, UpdateType updateSource) { Echo(\"" + prefix + " running\"); }\n");
            return sb.ToString();
        }

        static readonly string[] Words = { "Thrust", "Gyro", "Dock", "Cargo", "Antenna", "Sensor", "Turret", "Missile", "Rotor", "Hinge", "Piston", "Battery", "Reactor", "Tank", "Light", "Door", "Camera", "Merge", "Connector", "Wheel" };

        static void ScriptMatchTests()
        {
            var a = FakeScript("Fs", i => true);
            Eq("whitespace collapsed", "a b c", ScriptMatch.CollapseWhitespace("  a \r\n\tb\n\n c "));
            Eq("CRLF and indentation do not change the exact hash", ScriptMatch.ExactHash(a), ScriptMatch.ExactHash(a.Replace("\n", "\r\n").Replace("    ", "\t")));
            Eq("a build stamp line is ignored", ScriptMatch.ExactHash(a), ScriptMatch.ExactHash("// FS 45adcf1 main\n" + a));
            Check("a real change changes the hash", ScriptMatch.ExactHash(a) != ScriptMatch.ExactHash(a.Replace("> 3)", "> 4)")));
            Check("empty program has no hash", ScriptMatch.ExactHash("  \n ") == null);
            var toks = ScriptMatch.Tokens("int x = 5; // note\n/* block */ var s = @\"a\"\"b\"; var c = 'q'; Echo($\"hi {x}\");");
            Check("comments dropped, strings kept whole", !toks.Contains("note") && !toks.Contains("block") && toks.Contains("@\"a\"\"b\"") && toks.Contains("'q'") && toks.Contains("$\"hi {x}\""), string.Join(" | ", toks));

            var sa = ScriptMatch.Compute(a);
            var back = ScriptMatch.Sig.Decode(sa.Hash, sa.Encode());
            Check("fingerprint survives Encode/Decode", back != null && back.Shingles.SequenceEqual(sa.Shingles) && back.Idents.SequenceEqual(sa.Idents) && back.Strings.SequenceEqual(sa.Strings) && back.ShingleCount == sa.ShingleCount);
            Check("sketches hold at most k values", sa.Shingles.Length <= ScriptMatch.K && sa.Idents.Length <= ScriptMatch.K && sa.Strings.Length <= ScriptMatch.K);
            var same = ScriptMatch.Compare(sa, ScriptMatch.Compute(a.Replace("\n", "\r\n")));
            Check("exact match", same.Kind == ScriptMatch.Kind.Exact && same.Score == 1 && same.IsLikely);
            var older = ScriptMatch.Compare(sa, ScriptMatch.Compute(FakeScript("Fs", i => i < 30, 2)));
            Check("older version (75 % of the parts, other values): likely", older.Kind == ScriptMatch.Kind.Similar && older.IsLikely, older.Text);
            var mini = ScriptMatch.Compare(sa, ScriptMatch.Compute(FakeScript("Fs", i => true, 1, true)));
            Check("minified build (own names renamed): still likely from the texts", mini.Kind == ScriptMatch.Kind.Similar && mini.IsLikely, mini.Text);
            var other = ScriptMatch.Compare(sa, ScriptMatch.Compute(FakeScript("Gps", i => true, 3)));
            Check("another script with the same API calls: no match", other.Kind == ScriptMatch.Kind.None, other.Text);
            var tiny = ScriptMatch.Compare(ScriptMatch.Compute("void Main(){ Echo(\"hi\"); }"), ScriptMatch.Compute("void Main(){ Echo(\"ho\"); }"));
            Check("tiny programs are not called similar", tiny.Kind == ScriptMatch.Kind.None, tiny.Text);
            var st = ScriptMatch.Compare(sa, ScriptMatch.Compute("// FS 1234567 main\n" + FakeScript("Gps", i => true)), "FS", "FS");
            Check("PB stamped with the project's code: build stamp match", st.Kind == ScriptMatch.Kind.Stamp && st.IsLikely);
            Eq("Jaccard of identical sketches", 1.0, ScriptMatch.Jaccard(sa.Shingles, sa.Shingles));
            Eq("Jaccard with an empty sketch", 0.0, ScriptMatch.Jaccard(sa.Shingles, new uint[0]));
        }

        static void WorkshopScanTests()
        {
            var root = Path.Combine(Tmp, "steam");
            var steam = Path.Combine(root, "Steam");
            var lib2 = Path.Combine(root, "Games", "SteamLib");
            var stale = Path.Combine(root, "Old");
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
                "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + steam.Replace("\\", "\\\\") + "\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"228980\"\t\t\"1\"\n\t\t}\n\t}\n" +
                "\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + lib2.Replace("\\", "\\\\") + "\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"244850\"\t\t\"45362508983\"\n\t\t}\n\t}\n" +
                "\t\"2\"\n\t{\n\t\t\"path\"\t\t\"" + stale.Replace("\\", "\\\\") + "\"\n\t}\n}\n");
            var libs = WorkshopScripts.Libraries(steam);
            Check("three libraries read from libraryfolders.vdf", libs.Count == 3, string.Join("; ", libs.Select(l => l.Key + "=" + l.Value)));
            Check("only the second lists Space Engineers", libs.Count(l => l.Value) == 1 && libs.First(l => l.Value).Key == Path.GetFullPath(lib2));

            var content = Path.Combine(lib2, "steamapps", "workshop", "content", "244850");
            Func<string, string> item = id => { var d = Path.Combine(content, id); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "metadata.mod"), "<ModMetadata><ModVersion>1.0</ModVersion></ModMetadata>"); return d; };
            File.WriteAllText(Path.Combine(item("111"), "Script.cs"), "/*\n * Author: Someone\n * Whip's Speed Matcher v25.0.1 - 2023/11/05\n */\nvoid Main(){}\r\n");
            var zipDir = item("222");
            using (var z = ZipFile.Open(Path.Combine(zipDir, "936059466821921207_legacy.bin"), ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("Script.cs").Open())) w.Write("// Old Zip Script\r\nvoid Main(){}\r\n");
            File.WriteAllText(Path.Combine(item("333"), "bp.sbc"), "<Definitions/>");   // a blueprint, not a script
            File.WriteAllText(Path.Combine(item("444"), "Script.cs"), "// Unsubscribed leftover\nvoid Main(){}");
            File.WriteAllText(Path.Combine(item("555"), "Script.cs"), "void Main(){}");
            // the stale library has a script too, but it is not the library that lists the game
            Directory.CreateDirectory(Path.Combine(stale, "steamapps", "workshop", "content", "244850", "999"));
            File.WriteAllText(Path.Combine(stale, "steamapps", "workshop", "content", "244850", "999", "Script.cs"), "// stale\nvoid Main(){}");
            File.WriteAllText(Path.Combine(lib2, "steamapps", "workshop", "appworkshop_244850.acf"),
                "\"AppWorkshop\"\n{\n\t\"appid\"\t\t\"244850\"\n\t\"WorkshopItemsInstalled\"\n\t{\n\t\t\"111\"\n\t\t{\n\t\t\t\"size\"\t\t\"1\"\n\t\t}\n\t\t\"222\"\n\t\t{\n\t\t}\n\t\t\"333\"\n\t\t{\n\t\t}\n\t\t\"555\"\n\t\t{\n\t\t}\n\t}\n}\n");
            Check("subscribed ids from the acf", WorkshopScripts.SubscribedIds(lib2).SetEquals(new[] { "111", "222", "333", "555" }));

            var titles = Path.Combine(root, "workshop-titles.json");
            WorkshopScripts.SaveTitles(titles, new Dictionary<string, string> { { "555", "Cached Steam Title" } });
            Eq("titles cache round trip", "Cached Steam Title", WorkshopScripts.LoadTitles(titles)["555"]);
            var scan = WorkshopScripts.Scan(steam, null, titles);
            Eq("scripts found: Script.cs, legacy zip and the cached one", "111,222,555", string.Join(",", scan.Scripts.Select(s => s.Id).OrderBy(x => x)));
            Eq("items counted (mod/blueprint folders too)", 5, scan.Items);
            Eq("unsubscribed leftover skipped", 1, scan.NotSubscribed);
            Check("stale library not scanned", scan.ContentDirs.Count == 1 && scan.ContentDirs[0] == content, string.Join("; ", scan.ContentDirs));
            var w111 = scan.Scripts.First(s => s.Id == "111");
            Check("title from the header comment (Author line skipped)", w111.Title == "Whip's Speed Matcher v25.0.1 - 2023/11/05" && w111.TitleSource == "header", w111.Title);
            var w222 = scan.Scripts.First(s => s.Id == "222");
            Check("legacy zip: in zip, text read with \\n line ends", w222.InZip && w222.ReadText() == "// Old Zip Script\nvoid Main(){}\n" && w222.Title == "Old Zip Script", w222.Title);
            var w555 = scan.Scripts.First(s => s.Id == "555");
            Check("cached Steam title wins", w555.Title == "Cached Steam Title" && w555.TitleSource == "steam");
            Check("no header -> no title", WorkshopScripts.HeaderTitle("void Main(){}") == null);
            Eq("header title skips decoration", "Cool Script", WorkshopScripts.HeaderTitle("//=========\n// Cool Script\n// Version 2\nvoid Main(){}"));
            var direct = WorkshopScripts.Scan(null, new[] { content }, null);
            Eq("explicit content folder (settings WorkshopContentDirs)", 3, direct.Scripts.Count);
            var vdf = WorkshopScripts.ParseVdf("\"a\" { \"b\" \"c\\\\d\" // comment\n \"e\" { } }");
            Check("VDF: nested blocks, escapes, comments", vdf["a"]["b"].Value == "c\\d" && vdf["a"]["e"] != null && vdf["a"]["e"].Children.Count == 0);
        }

        static void ProjectFinderTests()
        {
            var root = Path.Combine(Tmp, "repos");
            Func<string, string, string> proj = (rel, csproj) => { var d = Path.Combine(root, rel); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, Path.GetFileName(rel) + ".csproj"), csproj); return d; };
            var mdk2 = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Mal.Mdk2.PbPackager\" Version=\"2.3.3\" /></ItemGroup></Project>";
            var fs = proj(@"FlightSystems\Flight Systems", mdk2);
            File.WriteAllText(Path.Combine(fs, "blueprint-organizer.json"), "{\"code\":\"FS\",\"name\":\"Flight Systems\",\"pbTag\":\"[FS]\",\"deploy\":\"Flight Systems\",\"customData\":[]}");
            var dock = proj(@"FlightSystems\Docking Routine", mdk2);
            proj(@"Missiles\MotherShip", "<Project><Import Project=\"MDK/MDK.options.props\" /></Project>");
            var plain = proj(@"spaceengineers-scripts\Lift Control", "<Project><Reference Include=\"SpaceEngineers.Game\"><HintPath>N:\\Steam\\Bin64\\SpaceEngineers.Game.dll</HintPath></Reference></Project>");
            File.WriteAllText(Path.Combine(plain, "Program.cs"), "partial class Program : MyGridProgram { }");
            proj(@"Tools\Library", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><PackageId>Mal.Mdk2.PbPackager</PackageId></PropertyGroup></Project>");   // the packager's own source is not a script
            proj(@"FlightSystems\Flight Systems\bin\Debug\Copy", mdk2);   // build output skipped
            proj(@"a\b\c\d\e\Deep", mdk2);   // deeper than 4 levels
            var s = new AppSettings { IngameScriptsDir = Path.Combine(Tmp, "nodeploy"), BlueprintsDir = Path.Combine(Tmp, "nolib") };
            s.ProjectFolders = new List<string> { fs };
            s.Projects.Add(new Project(s, fs, Manifest.Load(Path.Combine(fs, "blueprint-organizer.json"))));
            var found = ProjectFinder.Scan(root, s);
            Eq("found the 4 script projects", @"FlightSystems\Docking Routine,FlightSystems\Flight Systems,Missiles\MotherShip,spaceengineers-scripts\Lift Control", string.Join(",", found.Select(f => f.Rel)));
            var f0 = found.First(f => f.Folder == fs);
            Check("open project marked added, manifest read", f0.Added && f0.HasManifest && f0.Code == "FS" && f0.Mdk == "MDK2");
            var f1 = found.First(f => f.Folder == dock);
            Check("no manifest: guessed manifest, not added", !f1.Added && !f1.HasManifest && f1.Manifest != null && f1.Repo == "FlightSystems", f1.Code);
            Check("MDK1 and plain projects recognised", found.Any(f => f.Mdk == "MDK1") && found.Any(f => f.Mdk == "plain"));
            Eq("default root", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos"), ProjectFinder.DefaultRoot());
            s.ProjectFinderRoot = root;
            Eq("remembered root", root, ProjectFinder.RootFor(s));
            s.ProjectFinderRoot = Path.Combine(root, "missing");
            Eq("missing remembered root falls back to the default", ProjectFinder.DefaultRoot(), ProjectFinder.RootFor(s));
        }

        static void FindGridsTests()
        {
            var root = Path.Combine(Tmp, "find");
            var h = Store(root);
            var local = h.LocalRoot;
            var s = new AppSettings { BlueprintsDir = local, HistoryDir = Path.Combine(root, "Blueprints", ".history"), IngameScriptsDir = Path.Combine(root, "scripts"), GitExe = "git-not-installed-here" };
            var fsDir = Path.Combine(root, "projects", "FS"); Directory.CreateDirectory(fsDir);
            var csDir = Path.Combine(root, "projects", "CS"); Directory.CreateDirectory(csDir);
            var fsM = new Manifest { Code = "FS", Name = "Flight Systems", PbTag = "[FS]", Deploy = "FS" }; fsM.Save(Path.Combine(fsDir, "blueprint-organizer.json"));
            var csM = new Manifest { Code = "CS", Name = "Combat Systems", PbTag = "[CS]", Deploy = "CS" }; csM.Save(Path.Combine(csDir, "blueprint-organizer.json"));
            s.Projects.Add(new Project(s, fsDir, fsM)); s.Projects.Add(new Project(s, csDir, csM));
            var current = FakeScript("Fs", i => true);
            var deploy = Path.Combine(root, "scripts", "FS", "script.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(deploy));
            File.WriteAllText(deploy, current.Replace("\n", "\r\n"));
            Func<string, string> X = t => System.Security.SecurityElement.Escape(t);

            var exact = WriteBp(Path.Combine(local, "Ships", "Exact"), Grid("Exact", "0", Pb("Flight computer", 1, X(current.Replace("\n", "\r\n")))));
            var old = WriteBp(Path.Combine(local, "Ships", "Old"), Grid("Old", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0), Pb(null, 1, X(FakeScript("Fs", i => i < 30, 2))), Pb("Other", 2, X(FakeScript("Gps", i => true)))));
            var tagged = WriteBp(Path.Combine(local, "Ships", "Tagged"), Grid("Tagged", "0", Pb("Programmable Block [FS]", 1)));
            var cs = WriteBp(Path.Combine(local, "Drones", "Cs"), Grid("Cs", "0", Pb("Gunner [CS]", 1, X(FakeScript("Fs", i => i < 30, 2)))));
            var proj = WriteBp(Path.Combine(local, "Carrier"), Grid("Carrier", "0", Projector("Bay", 3, Grid("Drone", "0", Pb("Drone PB", 0, X(current))))));
            File.WriteAllText(Path.Combine(old, "bp.sbcB5"), "stale");
            var entries = new[] { exact, old, tagged, cs, proj }.Select(d => { var e = BlueprintIndex.Parse(d); e.RelPath = LibraryScan.RelPath(local, d); return e; }).ToList();
            Check("index entries carry fingerprints", entries.All(e => e.SigsCurrent && e.SigV == ScriptMatch.Version) && entries[0].Pbs[0].ProgHash != null && entries[0].Pbs[0].Sig != null);
            var stale = entries[0].Clone(); stale.SigV = 0;
            Check("an entry from an older index with programs is not current (re-read on refresh)", !stale.SigsCurrent);

            var pusher = new Pusher(s);
            var src = GridFinder.ForProject(pusher, s.Find("FS"));
            Check("local source = stamp line + deploy output", src.Text.StartsWith("// FS ") && src.Text.Contains("FsHandle"), src.Text.Substring(0, 30));
            var res = GridFinder.Find(entries, src, s.Projects);
            Func<string, int, GridMatch> M = (d, pb) => res.Matches.FirstOrDefault(m => m.E.Path == d && m.Pb == pb);
            Check("exact copy found (CRLF, no stamp)", M(exact, 0) != null && M(exact, 0).Match.Kind == ScriptMatch.Kind.Exact && M(exact, 0).Current);
            Check("older untagged version found as likely", M(old, 0) != null && M(old, 0).Match.Kind == ScriptMatch.Kind.Similar && M(old, 0).Match.IsLikely, M(old, 0) == null ? "missing" : M(old, 0).Match.Text);
            Check("unrelated PB not listed", M(old, 1) == null);
            Check("tagged PB without a program listed", M(tagged, 0) != null && M(tagged, 0).Tagged && M(tagged, 0).Match.Kind == ScriptMatch.Kind.None);
            Check("PB with another project's tag listed with that tag", M(cs, 0) != null && M(cs, 0).OtherTags.SequenceEqual(new[] { "CS" }));
            Check("projected copy found", M(proj, 0) != null && M(proj, 0).Projection != null && M(proj, 0).Current);
            Check("default selects: exact untagged, older, tagged, projected; not the CS one", GridFinder.DefaultTick(M(exact, 0), false) && GridFinder.DefaultTick(M(old, 0), false) && GridFinder.DefaultTick(M(tagged, 0), false) && !GridFinder.DefaultTick(M(cs, 0), false));
            Check("workshop: an exact copy that is not linked yet is selected (its link gets recorded)", GridFinder.DefaultTick(M(exact, 0), true));
            Check("summary", res.Summary.Contains("blueprint") && res.Blueprints == 5, res.Summary);

            // local update with tagging, one snapshot
            var up = new ScriptUpdater(s, h);
            var beforeCs = File.ReadAllBytes(Path.Combine(cs, "bp.sbc"));
            var o = new UpdateOptions { Codes = new List<string> { "FS" }, TagPicks = new Dictionary<string, List<int>> { { "FS", new List<int> { 0 } } } };
            var r = up.Update(old, o);
            Check("older copy: tagged and updated", r.Status == "Updated" && r.Codes[0].Tagged == 1, r.ToString());
            var bp = BlueprintFile.Load(old);
            Check("PB renamed 'Programmable Block [FS]' and holds the current build", bp.Pbs[0].DisplayName == "Programmable Block [FS]" && bp.Pbs[0].Program.StartsWith("// FS ") && bp.Pbs[0].Program.Contains("FsHandleWheel39"), bp.Pbs[0].DisplayName);
            Check("other PB untouched", bp.Pbs[1].DisplayName == "Other" && bp.Pbs[1].Program.Contains("GpsHandle"));
            bp.Release();
            Check("one snapshot, bp.sbcB5 deleted", r.Snapshot != null && !File.Exists(Path.Combine(old, "bp.sbcB5")));
            var rc = up.Update(cs, new UpdateOptions { Codes = new List<string> { "FS" }, TagPicks = new Dictionary<string, List<int>> { { "FS", new List<int> { 0 } } } });
            Check("PB with the CS tag: refused without confirmation, file unchanged", rc.Status == "Failed" && rc.Message.Contains("confirm") && File.ReadAllBytes(Path.Combine(cs, "bp.sbc")).SequenceEqual(beforeCs) && rc.Snapshot == null, rc.ToString());
            rc = up.Update(cs, new UpdateOptions { Codes = new List<string> { "FS" }, ReplaceOtherTags = true, TagPicks = new Dictionary<string, List<int>> { { "FS", new List<int> { 0 } } } });
            bp = BlueprintFile.Load(cs);
            Check("confirmed: CS tag replaced by FS, script updated", rc.Status == "Updated" && bp.Pbs[0].DisplayName == "Programmable Block [FS]" && !bp.Pbs[0].HasTag("[CS]") && bp.Pbs[0].Program.StartsWith("// FS "), rc + " / " + bp.Pbs[0].DisplayName);
            bp.Release();
            var dry = up.Preview(exact, new UpdateOptions { Codes = new List<string> { "FS" }, TagPicks = new Dictionary<string, List<int>> { { "FS", new List<int> { 0 } } } });
            Check("preview mentions the tagging, writes nothing", dry.Status == "Preview" && dry.Codes[0].Message.Contains("tagging 1"), dry.Codes.Count > 0 ? dry.Codes[0].Message : dry.ToString());

            // workshop update
            var wsDir = Path.Combine(root, "ws", "777"); Directory.CreateDirectory(wsDir);
            var wsText = FakeScript("Ws", i => true);
            File.WriteAllText(Path.Combine(wsDir, "Script.cs"), wsText.Replace("\n", "\r\n"));
            var wsScript = WorkshopScripts.Probe(wsDir); wsScript.Title = "Test workshop";
            var wsrc = GridFinder.ForWorkshop(wsScript);
            Check("workshop text normalised to \\n", wsrc.Text == wsText && wsrc.IsWorkshop && wsrc.PbTag == null);
            var target = WriteBp(Path.Combine(local, "Ws"), Grid("Ws", "0", Pb("Miner PB", 1, X(FakeScript("Ws", i => i < 28, 5))), Pb("Lights", 2, "void Main(){}")));
            File.WriteAllText(Path.Combine(target, "bp.sbcB5"), "stale");
            var te = BlueprintIndex.Parse(target); te.RelPath = "Ws";
            var wres = GridFinder.Find(new[] { te }, wsrc, s.Projects);
            Check("workshop: the older copy is found, the other PB is not", wres.Matches.Count == 1 && wres.Matches[0].Pb == 0 && wres.Matches[0].Match.IsLikely, wres.Summary);
            var before = File.ReadAllBytes(Path.Combine(target, "bp.sbc"));
            var wp = WorkshopUpdate.Update(h, target, wsrc, new[] { 0 }, null, true);
            Check("workshop dry run writes nothing", wp.Status == "Preview" && File.ReadAllBytes(Path.Combine(target, "bp.sbc")).SequenceEqual(before));
            var wr = WorkshopUpdate.Update(h, target, wsrc, new[] { 0 }, "Ws");
            bp = BlueprintFile.Load(target);
            Check("workshop: Script.cs written, name and the other PB unchanged", wr.Status == "Updated" && bp.Pbs[0].Program == wsText && bp.Pbs[0].DisplayName == "Miner PB" && bp.Pbs[1].Program == "void Main(){}", wr.ToString());
            bp.Release();
            Check("workshop: snapshot first, bp.sbcB5 deleted", wr.Snapshot != null && File.Exists(wr.Snapshot.ArchivePath) && !File.Exists(Path.Combine(target, "bp.sbcB5")));
            var again = WorkshopUpdate.Update(h, target, wsrc, new[] { 0 }, "Ws");
            Check("workshop: second time already up to date, no snapshot", again.Ok && again.Snapshot == null && again.Message.Contains("up to date"), again.ToString());
            var badPick = WorkshopUpdate.Update(h, target, wsrc, new[] { 9 }, "Ws");
            Check("workshop: missing PB number refused", badPick.Status == "Failed" && badPick.Message.Contains("#9"), badPick.ToString());
        }
    }
}
