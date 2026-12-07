using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SETest.Core;

namespace SETest.Core.Tests
{
    /// <summary>
    /// Unit tests for the SE Blueprint Organizer core: name normalising, the 10 % rule, the grid hash, the Custom Data merge, snapshot
    /// retention/restore, the nested library scan and moving with source-path updates. Everything runs in %TEMP%\bpo-tests; no real
    /// blueprint is read or written. Run: SETest.Core.Tests.exe (exit 0 = all passed).
    /// </summary>
    static class Program
    {
        static int pass, fail;
        static string Tmp;

        static void Check(string name, bool ok, string detail = null)
        {
            if (ok) { pass++; Console.ForegroundColor = ConsoleColor.Green; Console.WriteLine("PASS  " + name); }
            else { fail++; Console.ForegroundColor = ConsoleColor.Red; Console.WriteLine("FAIL  " + name + (detail == null ? "" : "  -> " + detail)); }
            Console.ResetColor();
        }
        static void Eq<T>(string name, T expected, T actual) { Check(name, EqualityComparer<T>.Default.Equals(expected, actual), "expected <" + expected + "> got <" + actual + ">"); }

        static int Main(string[] args)
        {
            Tmp = Path.Combine(Path.GetTempPath(), "bpo-tests");
            if (Directory.Exists(Tmp)) Directory.Delete(Tmp, true);
            Directory.CreateDirectory(Tmp);
            Log.Init(Path.Combine(Tmp, "test.log"));
            var tests = new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>("NameKey", NameKeyTests),
                new KeyValuePair<string, Action>("TenPercent", TenPercentTests),
                new KeyValuePair<string, Action>("GridHash", GridHashTests),
                new KeyValuePair<string, Action>("Duplicates", DuplicateTests),
                new KeyValuePair<string, Action>("CdMerge", CdMergeTests),
                new KeyValuePair<string, Action>("Snapshots (zip)", () => SnapshotTests("zip")),
                new KeyValuePair<string, Action>("Snapshots (7z)", () => SnapshotTests("7z")),
                new KeyValuePair<string, Action>("LibraryScan", LibraryScanTests),
                new KeyValuePair<string, Action>("Move", MoveTests),
                new KeyValuePair<string, Action>("Manifest", ManifestTests),
                new KeyValuePair<string, Action>("IndexLoad", IndexLoadTests),
            };
            foreach (var t in tests)
            {
                Console.WriteLine("--- " + t.Key);
                try { t.Value(); }
                catch (Exception ex) { Check(t.Key + " threw", false, ex.ToString()); }
            }
            Console.WriteLine();
            Console.WriteLine(pass + " passed, " + fail + " failed");
            return fail == 0 ? 0 : 1;
        }

        // ---------- names ----------
        static void NameKeyTests()
        {
            Eq("Missile-Salvo V2 -> missile salvo", "missile salvo", NameKey.Normalize("Missile-Salvo V2"));
            Eq("Missile-Salvo_1_1 -> missile salvo", "missile salvo", NameKey.Normalize("Missile-Salvo_1_1"));
            Eq("Nau_1 -> nau", "nau", NameKey.Normalize("Nau_1"));
            Eq("Nau 2026-11-copy -> nau", "nau", NameKey.Normalize("Nau 2026-11-copy"));
            Eq("Ship - Copy (2) -> ship", "ship", NameKey.Normalize("Ship - Copy (2)"));
            Eq("Ship (3) -> ship", "ship", NameKey.Normalize("Ship (3)"));
            Eq("Drone 2026-12-07 -> drone", "drone", NameKey.Normalize("Drone 2026-12-07"));
            Eq("Drone 20261207 -> drone", "drone", NameKey.Normalize("Drone 20261207"));
            Eq("Drone v1.2 -> drone", "drone", NameKey.Normalize("Drone v1.2"));
            Eq("Interceptor_2 V3 copy -> interceptor", "interceptor", NameKey.Normalize("Interceptor_2 V3 copy"));
            Eq("Nav2 kept (no separator before v)", "nav2", NameKey.Normalize("Nav2"));
            Eq("V2 alone is kept", "v2", NameKey.Normalize("V2"));
            Eq("Mk2 kept", "rover mk2", NameKey.Normalize("Rover Mk2"));
            Check("similar: Missile-Salvo / Missile-Salvo V2", NameKey.Similar("Missile-Salvo", "Missile-Salvo V2"));
            Check("not similar: Hive Tender / Railgun Platform", !NameKey.Similar("Hive Tender", "Railgun Platform"));
            Check("not similar: Nau / Nautilus", !NameKey.Similar("Nau", "Nautilus"));
        }

        static void TenPercentTests()
        {
            Check("100 vs 90 within", Duplicates.WithinTenPercent(100, 90));
            Check("100 vs 89 outside", !Duplicates.WithinTenPercent(100, 89));
            Check("2140 vs 2018 within (5.7%)", Duplicates.WithinTenPercent(2140, 2018));
            Check("4110 vs 3020 outside", !Duplicates.WithinTenPercent(4110, 3020));
            Check("0 vs 0 within", Duplicates.WithinTenPercent(0, 0));
            Check("symmetric", Duplicates.WithinTenPercent(90, 100));
        }

        // ---------- grid hash ----------
        const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

        static string Block(string type, string subtype, int x, int y, int z, string name = null, string owner = null, long entity = 0, string color = "0,0,0", string extra = "")
        {
            var c = color.Split(',');
            return "<MyObjectBuilder_CubeBlock xsi:type=\"" + type + "\"><SubtypeName>" + subtype + "</SubtypeName>" + (entity != 0 ? "<EntityId>" + entity + "</EntityId>" : "")
                + "<Min x=\"" + x + "\" y=\"" + y + "\" z=\"" + z + "\" /><BlockOrientation Forward=\"Forward\" Up=\"Up\" /><ColorMaskHSV x=\"" + c[0] + "\" y=\"" + c[1] + "\" z=\"" + c[2] + "\" />"
                + (owner != null ? "<Owner>" + owner + "</Owner><BuiltBy>" + owner + "</BuiltBy>" : "") + (name != null ? "<CustomName>" + name + "</CustomName>" : "") + extra + "</MyObjectBuilder_CubeBlock>";
        }

        static string Grid(string displayName, string pos, params string[] blocks)
        {
            return "<CubeGrid><SubtypeName /><EntityId>99</EntityId><PersistentFlags>CastShadows</PersistentFlags><PositionAndOrientation><Position x=\"" + pos + "\" y=\"0\" z=\"0\" /><Forward x=\"0\" y=\"0\" z=\"-1\" /><Up x=\"0\" y=\"1\" z=\"0\" /></PositionAndOrientation>"
                + "<GridSizeEnum>Large</GridSizeEnum><CubeBlocks>" + string.Concat(blocks) + "</CubeBlocks><DisplayName>" + displayName + "</DisplayName></CubeGrid>";
        }

        public static string WriteBp(string dir, params string[] grids)
        {
            Directory.CreateDirectory(dir);
            var xml = "<?xml version=\"1.0\"?>\n<Definitions xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"" + Xsi + "\"><ShipBlueprints><ShipBlueprint xsi:type=\"MyObjectBuilder_ShipBlueprintDefinition\"><Id Type=\"MyObjectBuilder_ShipBlueprintDefinition\" Subtype=\""
                + Path.GetFileName(dir) + "\" /><DisplayName>Morto</DisplayName><CubeGrids>" + string.Concat(grids) + "</CubeGrids></ShipBlueprint></ShipBlueprints></Definitions>";
            File.WriteAllText(Path.Combine(dir, "bp.sbc"), xml, new UTF8Encoding(false));
            return dir;
        }

        static void GridHashTests()
        {
            var root = Path.Combine(Tmp, "hash");
            var a = WriteBp(Path.Combine(root, "A"), Grid("Ship A", "10", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "111", 1), Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Thruster 1", "111", 2)));
            // same build: other names, owner, entity ids, grid name and position, blocks listed in another order
            var b = WriteBp(Path.Combine(root, "B"), Grid("Renamed grid", "5000", Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Main thrust", "222", 77), Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "222", 78)));
            var c = WriteBp(Path.Combine(root, "C"), Grid("Ship A", "10", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorSlope", 0, 0, 0, null, "111", 1), Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Thruster 1", "111", 2)));
            var d = WriteBp(Path.Combine(root, "D"), Grid("Ship A", "10", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 1, null, "111", 1), Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Thruster 1", "111", 2)));
            var e = WriteBp(Path.Combine(root, "E"), Grid("Ship A", "10", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "111", 1, "0.5,0,0"), Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Thruster 1", "111", 2)));
            var pa = BlueprintIndex.Parse(a); var pb = BlueprintIndex.Parse(b); var pc = BlueprintIndex.Parse(c); var pd = BlueprintIndex.Parse(d); var pe = BlueprintIndex.Parse(e);
            Check("parse ok", pa.Error == null && pb.Error == null, pa.Error ?? pb.Error);
            Eq("block count", 2, pa.Blocks);
            Check("hash present", !string.IsNullOrEmpty(pa.GridHash));
            Eq("names/ownership/ids/position ignored", pa.GridHash, pb.GridHash);
            Check("different subtype -> different hash", pa.GridHash != pc.GridHash);
            Check("different block position -> different hash", pa.GridHash != pd.GridHash);
            Check("different paint -> different hash", pa.GridHash != pe.GridHash);
            // two grids, order swapped
            var g1 = Grid("one", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0));
            var g2 = Grid("two", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0));
            Eq("grid order ignored", BlueprintIndex.Parse(WriteBp(Path.Combine(root, "F"), g1, g2)).GridHash, BlueprintIndex.Parse(WriteBp(Path.Combine(root, "G"), g2, g1)).GridHash);
            // PB still indexed (name, stamp, HasProgram)
            var pbBlock = "<MyObjectBuilder_CubeBlock xsi:type=\"MyObjectBuilder_MyProgrammableBlock\"><SubtypeName>LargeProgrammableBlock</SubtypeName><Min x=\"1\" y=\"0\" z=\"0\" /><CustomName>PB [FS]</CustomName><Program>// FS 1234567 main\nvoid Main(){}</Program></MyObjectBuilder_CubeBlock>";
            var ph = BlueprintIndex.Parse(WriteBp(Path.Combine(root, "H"), Grid("pb", "0", pbBlock)));
            Check("PB indexed with stamp", ph.Pbs.Count == 1 && ph.Pbs[0].Code == "FS" && ph.Pbs[0].Sha == "1234567" && ph.Pbs[0].HasProgram && ph.Pbs[0].Name == "PB [FS]");
        }

        static void DuplicateTests()
        {
            Func<string, int, string, long, BpEntry> E = (name, blocks, hash, ticks) => new BpEntry { Name = name, Path = "C:\\x\\" + name, RelPath = name, Blocks = blocks, GridHash = hash, SbcTicks = ticks };
            var list = new List<BpEntry>
            {
                E("Nau", 14820, "h1", 30), E("Nau_1", 14820, "h1", 20), E("Nau 2026-11-copy", 13610, "h2", 10),
                E("Missile-Salvo", 2140, "m1", 30), E("Missile-Salvo V2", 2086, "m2", 20), E("Missile-Salvo_1_1", 2018, "m3", 10),
                E("Railgun Platform", 3020, "r", 5), E("Hive Tender", 3100, "t", 5), E("Wasp", 1000, "w1", 5), E("Wasp_2", 500, "w2", 4),
            };
            list[0].Canonical = true;
            var groups = Duplicates.Find(list);
            var exact = groups.Where(g => g.Exact).ToList();
            var near = groups.Where(g => !g.Exact).ToList();
            Eq("one exact group", 1, exact.Count);
            Check("exact group is Nau + Nau_1, baseline canonical Nau", exact.Count == 1 && exact[0].Members.Count == 2 && exact[0].Baseline.E.Name == "Nau");
            var nau = near.FirstOrDefault(g => g.Key == "nau");
            Check("Nau near group has the -copy (8% fewer) and not the exact twin", nau != null && nau.Members.Count == 2 && nau.Members.Any(m => m.E.Name == "Nau 2026-11-copy"));
            var ms = near.FirstOrDefault(g => g.Key == "missile salvo");
            Check("Missile-Salvo near group has V2 and _1_1", ms != null && ms.Members.Count == 3);
            Check("Railgun/Hive not compared (names differ)", !groups.Any(g => g.Members.Any(m => m.E.Name == "Railgun Platform")));
            Check("Wasp_2 at 50% is not near", !near.Any(g => g.Key == "wasp"));
            var d = ms.Members.First(m => m.E.Name == "Missile-Salvo_1_1").DeltaPct;
            Check("delta -5.7%", Math.Abs(d - (-5.7)) < 0.05, d.ToString());
        }

        // ---------- Custom Data merge ----------
        static void CdMergeTests()
        {
            var text = "[Other Script]\nX=1\n\n[Flight Systems]\nCruiseSpeed=85\nEnabled=true\n\n[Toggles]\nA=1\n";
            IniSections.MergeResult mr; var added = new List<string>();
            var res = IniSections.Merge(text, "Flight Systems", "Enabled=true\nCruiseSpeed=100\nDockApproach=8", false, out mr, added);
            Eq("keys added", IniSections.MergeResult.KeysAdded, mr);
            Eq("only the missing key is filled", "DockApproach", string.Join(",", added));
            var pairs = IniSections.Pairs(res, "Flight Systems");
            Eq("player value kept", "85", pairs.First(p => p.Key == "CruiseSpeed").Value);
            Eq("previous key order kept, new key appended", "CruiseSpeed,Enabled,DockApproach", string.Join(",", pairs.Select(p => p.Key)));
            Check("other sections byte for byte", res.StartsWith("[Other Script]\nX=1\n\n[Flight Systems]\n") && res.EndsWith("\n[Toggles]\nA=1\n"), res);
            var again = IniSections.Merge(res, "Flight Systems", "Enabled=true\nCruiseSpeed=100\nDockApproach=8", false, out mr);
            Eq("idempotent", IniSections.MergeResult.Unchanged, mr);
            Eq("idempotent text", res, again);
            var fresh = IniSections.Merge("[Other Script]\nX=1\n", "Flight Systems", "Enabled=true\nCruiseSpeed=100", false, out mr);
            Eq("fresh install adds the section", IniSections.MergeResult.Added, mr);
            Eq("fresh install gets defaults", "true,100", string.Join(",", IniSections.Pairs(fresh, "Flight Systems").Select(p => p.Value)));
            Eq("Pairs of a missing section is null", null, (object)IniSections.Pairs("[A]\nk=v\n", "B"));
            Eq("BodyPairs", "a=1;b=two words", string.Join(";", IniSections.BodyPairs("a=1\r\n; comment\nb = two words\n").Select(p => p.Key + "=" + p.Value)));
        }

        // ---------- snapshots ----------
        static void SnapshotTests(string format)
        {
            if (format == "7z" && HistoryStore.FindSevenZip(null) == null) { Console.WriteLine("SKIP  7z.exe not found"); return; }
            var root = Path.Combine(Tmp, "snap-" + format);
            var local = Path.Combine(root, "Blueprints", "local");
            var history = Path.Combine(root, "Blueprints", ".history");
            var a = WriteBp(Path.Combine(local, "Ships", "Nau"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            File.WriteAllBytes(Path.Combine(a, "thumb.png"), Enumerable.Range(0, 5000).Select(i => (byte)(i % 7)).ToArray());
            var b = WriteBp(Path.Combine(local, "Ships", "Nau_1"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            var h = new HistoryStore(history, local, 2, format);
            Eq("format used", format == "7z", h.Uses7z);
            var s1 = h.Snapshot(a, "t1", "Nau"); System.Threading.Thread.Sleep(20);
            var s2 = h.Snapshot(b, "t2", "Nau"); System.Threading.Thread.Sleep(20);
            var s3 = h.Snapshot(a, "t3", "Nau");
            var list = h.List("Nau");
            Eq("retention per family keeps 2", 2, list.Count);
            Check("newest two kept (t3, t2)", list.Count == 2 && list[0].Trigger == "t3" && list[1].Trigger == "t2", string.Join(",", list.Select(x => x.Trigger)));
            Check("oldest archive deleted", !File.Exists(s1.ArchivePath) && !File.Exists(s1.MetaPath));
            Eq("relPath stored", "Ships/Nau", s3.RelPath);
            Check("archive smaller than folder", s3.PackedBytes < s3.OriginalBytes, s3.PackedBytes + " vs " + s3.OriginalBytes);
            Check("store beside local", Path.GetDirectoryName(Path.GetDirectoryName(s3.ArchivePath)) == Path.GetFullPath(history));
            // other family untouched
            var other = WriteBp(Path.Combine(local, "Drone"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0)));
            h.Snapshot(other, "d1", "Drone");
            Eq("other family has its own slots", 2, h.List("Nau").Count);
            // restore: modify and put back
            var orig = File.ReadAllBytes(Path.Combine(a, "bp.sbc"));
            File.WriteAllText(Path.Combine(a, "bp.sbc"), "broken");
            File.WriteAllText(Path.Combine(a, "extra.txt"), "new file");
            h.Restore(s3);
            Check("restore brings bp.sbc back", File.ReadAllBytes(Path.Combine(a, "bp.sbc")).SequenceEqual(orig));
            Check("restore brings thumb back", File.Exists(Path.Combine(a, "thumb.png")) && new FileInfo(Path.Combine(a, "thumb.png")).Length == 5000);
            Check("restore replaces the folder contents", !File.Exists(Path.Combine(a, "extra.txt")));
            var after = h.List("Nau");
            Check("restore snapshotted the current state first and kept the restored snapshot", after.Count == 2 && after.Any(x => x.Id == s3.Id) && after[0].Trigger.StartsWith("Before restore"), string.Join(",", after.Select(x => x.Trigger)));
            // restore a deleted blueprint
            var snapB = LibraryOps.Delete(h, b, "Nau");
            Check("delete removed the folder", !Directory.Exists(b));
            h.Restore(h.Find(snapB.Id));
            Check("deleted blueprint restored to its path", File.Exists(Path.Combine(b, "bp.sbc")));
            // keep 1
            var h1 = new HistoryStore(history, local, 1, format);
            h1.Snapshot(other, "d2", "Drone");
            Eq("keep 1 per family", 1, h1.List("Drone").Count);
            Check("skipped by the indexer", !LibraryScan.BlueprintDirs(Path.Combine(root, "Blueprints")).Any(x => x.IndexOf(".history", StringComparison.OrdinalIgnoreCase) >= 0));
        }

        // ---------- library ----------
        static void IndexLoadTests()
        {
            // a missing blueprints folder is reported (Failed event, LastError), not swallowed into an empty list
            var missing = new BlueprintIndex(Path.Combine(Tmp, "idx-missing", "c.json"), Path.Combine(Tmp, "idx-missing", "nope"));
            Exception got = null; var failed = new System.Threading.ManualResetEventSlim(false);
            missing.Failed += ex => { got = ex; failed.Set(); };
            missing.RefreshAsync();
            Check("Failed raised for a missing folder", failed.Wait(10000) && got is DirectoryNotFoundException, got == null ? "no event" : got.Message);
            Check("LastError set and refresh finished", missing.LastError != null && !missing.IsRefreshing);

            // 60 blueprints: progress reaches the total, the second run reads everything from the cache (grid hash included)
            var local = Path.Combine(Tmp, "idx-many", "local");
            for (int i = 0; i < 60; i++)
                WriteBp(Path.Combine(local, "F" + (i % 5), "Bp" + i), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", i, 0, 0)));
            var cache = Path.Combine(Tmp, "idx-many", "cache.json");
            var idx = new BlueprintIndex(cache, local);
            var st = idx.Refresh();
            Eq("first run parses all", 60, st.Reparsed);
            Eq("progress reached the total", 60, idx.ProgressDone);
            Eq("progress total", 60, idx.ProgressTotal);
            Check("every entry has a grid hash", idx.Entries.All(e => !string.IsNullOrEmpty(e.GridHash)));
            var idx2 = BlueprintIndex.LoadCache(cache, local);
            Eq("cache holds all entries before any refresh", 60, idx2.Entries.Count);
            var st2 = idx2.Refresh();
            Eq("second run: all from cache", 60, st2.Reused);
            Eq("second run: nothing re-parsed", 0, st2.Reparsed);
            Eq("grid hash kept from cache", idx.Entries.First(e => e.Name == "Bp7").GridHash, idx2.Entries.First(e => e.Name == "Bp7").GridHash);
            // touching one bp.sbc re-parses just that one
            File.SetLastWriteTimeUtc(Path.Combine(local, "F2", "Bp7", "bp.sbc"), DateTime.UtcNow.AddHours(1));
            Eq("changed blueprint re-parsed only", 1, BlueprintIndex.LoadCache(cache, local).Refresh().Reparsed);
        }

        static void LibraryScanTests()
        {
            var local = Path.Combine(Tmp, "scan", "local");
            WriteBp(Path.Combine(local, "Top"), Grid("g", "0"));
            WriteBp(Path.Combine(local, "Ships", "Big", "Nau"), Grid("g", "0"));
            WriteBp(Path.Combine(local, "_setest-backup", "Old"), Grid("g", "0"));
            WriteBp(Path.Combine(local, ".history", "X"), Grid("g", "0"));
            File.WriteAllText(Path.Combine(local, "Top", "thumb.png"), "x");
            Directory.CreateDirectory(Path.Combine(local, "Top", "sub")); // a blueprint folder is not searched further
            WriteBp(Path.Combine(local, "Top", "sub", "Inner"), Grid("g", "0"));
            var dirs = LibraryScan.BlueprintDirs(local).Select(d => LibraryScan.RelPath(local, d)).ToList();
            Eq("nested blueprints found, skipped folders ignored", "Ships/Big/Nau,Top", string.Join(",", dirs));
            Eq("folders", "Ships,Ships/Big", string.Join(",", LibraryScan.Folders(local)));
            Eq("FolderOf", "Ships/Big", LibraryScan.FolderOf("Ships/Big/Nau"));
            var e = new BpEntry { Name = "Nau", Pbs = new List<BpPb> { new BpPb { Name = "Helm [FS]" }, new BpPb { Name = "x", Code = "MS" }, new BpPb { Name = "PB [FS_home]" } }, SidecarScripts = new List<string> { "tc" } };
            var codes = Library.CodesOf(e, new List<Project>());
            Eq("codes from sidecar + stamps (no projects open)", "TC,MS", string.Join(",", codes));
        }

        static void MoveTests()
        {
            var local = Path.Combine(Tmp, "move", "local");
            var src = WriteBp(Path.Combine(local, "Missiles", "Salvo"), Grid("g", "0"));
            var copy = WriteBp(Path.Combine(local, "Missiles", "Salvo V2"), Grid("g", "0"));
            var legacy = WriteBp(Path.Combine(local, "Legacy copy"), Grid("g", "0"));
            new Sidecar { Family = "Salvo", Source = "Missiles/Salvo" }.Save(copy, null);
            new Sidecar { Family = "Salvo", Source = "Salvo" }.Save(legacy, null);
            int n;
            var dest = LibraryOps.Move(local, src, "Archive/2026", out n);
            Check("moved", File.Exists(Path.Combine(dest, "bp.sbc")) && !Directory.Exists(src));
            Eq("relative destination", "Archive/2026/Salvo", LibraryScan.RelPath(local, dest));
            Eq("two sidecars updated", 2, n);
            Eq("source path follows the move", "Archive/2026/Salvo", Sidecar.Load(copy).Source);
            Eq("older name-only source converted", "Archive/2026/Salvo", Sidecar.Load(legacy).Source);
            bool threw = false;
            try { int m; LibraryOps.Move(local, copy, "..\\..", out m); } catch (ArgumentException) { threw = true; }
            Check("cannot move outside local", threw);
        }

        static void ManifestTests()
        {
            var d = Path.Combine(Tmp, "manifest");
            Directory.CreateDirectory(d);
            Eq("new manifest path for an empty folder", Path.Combine(d, "blueprint-organizer.json"), Manifest.PathIn(d));
            File.WriteAllText(Path.Combine(d, "setest.json"), "{}");
            Eq("falls back to setest.json", Path.Combine(d, "setest.json"), Manifest.FindIn(d));
            File.WriteAllText(Path.Combine(d, "blueprint-organizer.json"), "{}");
            Eq("prefers blueprint-organizer.json", Path.Combine(d, "blueprint-organizer.json"), Manifest.FindIn(d));
        }
    }
}
