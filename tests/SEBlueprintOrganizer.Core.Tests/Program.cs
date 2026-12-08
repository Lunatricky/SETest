using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>
    /// Unit tests for the SE Blueprint Organizer core: name normalising, the 10 % rule, the grid hash, the Custom Data merge, snapshot
    /// retention/restore, the nested library scan and moving with source-path updates. Everything runs in %TEMP%\bpo-tests; no real
    /// blueprint is read or written. Run: SEBlueprintOrganizer.Core.Tests.exe (exit 0 = all passed).
    /// </summary>
    static partial class Program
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
                new KeyValuePair<string, Action>("PbTagging", PbTaggingTests),
                new KeyValuePair<string, Action>("Projections", ProjectionTests),
                new KeyValuePair<string, Action>("Compare", CompareTests),
                new KeyValuePair<string, Action>("Thumbs", ThumbTests),
                new KeyValuePair<string, Action>("LegacyBackups", LegacyTests),
                new KeyValuePair<string, Action>("WorkshopThumb", WorkshopThumbTests),
                new KeyValuePair<string, Action>("DupFamilyTick", DupFamilyTickTests),
                new KeyValuePair<string, Action>("LibraryView", LibraryViewTests),
                new KeyValuePair<string, Action>("MultiScript", MultiScriptTests),
                new KeyValuePair<string, Action>("B5", B5Tests),
                new KeyValuePair<string, Action>("FolderTree", FolderTreeTests),
                new KeyValuePair<string, Action>("ScriptMatch", ScriptMatchTests),
                new KeyValuePair<string, Action>("WorkshopScan", WorkshopScanTests),
                new KeyValuePair<string, Action>("ProjectFinder", ProjectFinderTests),
                new KeyValuePair<string, Action>("FindGrids", FindGridsTests),
                new KeyValuePair<string, Action>("WorkshopLinks", WorkshopLinksTests),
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

        // ---------- v2 ----------
        static string Pb(string name, int x, string program = null)
        {
            return "<MyObjectBuilder_CubeBlock xsi:type=\"MyObjectBuilder_MyProgrammableBlock\"><SubtypeName>LargeProgrammableBlock</SubtypeName><Min x=\"" + x + "\" y=\"0\" z=\"0\" />"
                + "<BlockOrientation Forward=\"Forward\" Up=\"Up\" /><ColorMaskHSV x=\"0\" y=\"0\" z=\"0\" />" + (name != null ? "<CustomName>" + name + "</CustomName>" : "")
                + "<ShowOnHUD>false</ShowOnHUD><Enabled>true</Enabled>" + (program != null ? "<Program>" + program + "</Program>" : "") + "</MyObjectBuilder_CubeBlock>";
        }

        static string Projector(string name, int x, params string[] projectedGrids)
        {
            return "<MyObjectBuilder_CubeBlock xsi:type=\"MyObjectBuilder_Projector\"><SubtypeName>LargeProjector</SubtypeName><Min x=\"" + x + "\" y=\"5\" z=\"0\" /><CustomName>" + name + "</CustomName>"
                + (projectedGrids.Length > 0 ? "<ProjectedGrids>" + string.Concat(projectedGrids.Select(g => g.Replace("<CubeGrid>", "<MyObjectBuilder_CubeGrid>").Replace("</CubeGrid>", "</MyObjectBuilder_CubeGrid>"))) + "</ProjectedGrids>" : "")
                + "<KeepProjection>true</KeepProjection></MyObjectBuilder_CubeBlock>";
        }

        static Project Proj(string code)
        {
            var d = Path.Combine(Tmp, "projects", code);
            Directory.CreateDirectory(d);
            return new Project(new AppSettings(), d, new Manifest { Code = code, Name = code + " script", PbTag = "[" + code + "]" });
        }

        static HistoryStore Store(string root) { return new HistoryStore(Path.Combine(root, "Blueprints", ".history"), Path.Combine(root, "Blueprints", "local"), 2, "zip"); }

        static void PbTaggingTests()
        {
            var root = Path.Combine(Tmp, "tag");
            var h = Store(root);
            var dir = WriteBp(Path.Combine(h.LocalRoot, "Ships", "Miner"), Grid("Miner", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0),
                Pb(null, 1), Pb("Helm [CS]", 2, "// CS 1111111 main\nvoid Main(){}"), Projector("Bay", 3, Grid("Drone", "0", Pb("Drone PB", 0)))));
            File.WriteAllText(Path.Combine(dir, "bp.sbcB5"), "stale");
            new Sidecar { Family = "Miner", Scripts = new List<string> { "CS" } }.Save(dir, null);
            var fs = Proj("FS"); var cs = Proj("CS");
            var all = new List<Project> { fs, cs };
            var rows = PbTagging.List(dir, all);
            Eq("3 PBs listed (projection included)", 3, rows.Count);
            Check("#0 untagged, #1 CS, #2 in projection", rows[0].Untagged && rows[1].CodesText == "CS" && rows[2].Projected && rows[2].Untagged);
            Eq("ParsePicks", "0,2,3", string.Join(",", PbTagging.ParsePicks("#0, 2;#3")));
            var before = File.ReadAllBytes(Path.Combine(dir, "bp.sbc"));
            var dry = PbTagging.Tag(h, dir, fs, new[] { 0 }, all, true);
            Check("dry run: preview, file unchanged", dry.Status == "Preview" && File.ReadAllBytes(Path.Combine(dir, "bp.sbc")).SequenceEqual(before), dry.ToString());
            var bad = PbTagging.Tag(h, dir, fs, new[] { 1 }, all);
            Check("PB with another project's tag: needs confirmation, nothing written", bad.NeedsConfirm && bad.Status == "NeedsConfirm" && !bad.Ok && bad.Message.Contains("[CS]") && bad.Snapshot == null && File.ReadAllBytes(Path.Combine(dir, "bp.sbc")).SequenceEqual(before), bad.ToString());
            var conf = PbTagging.Conflicts(dir, fs, new[] { 0, 1 }, all);
            Check("Conflicts lists #1 (CS) only, with the new name", conf.Count == 1 && conf[0].Index == 1 && conf[0].OtherCodes.SequenceEqual(new[] { "CS" }) && conf[0].NewName == "Programmable Block [FS]", string.Join("; ", conf));
            var none = PbTagging.Tag(h, dir, fs, new[] { 7 }, all);
            Check("missing PB number refused", !none.Ok && none.Message.Contains("#7"), none.ToString());
            var r = PbTagging.Tag(h, dir, fs, new[] { 0, 2 }, all);
            Check("tagged", r.Status == "Written" && r.Snapshot != null && File.Exists(r.Snapshot.ArchivePath), r.ToString());
            Check("bp.sbcB5 deleted", r.B5Deleted && !File.Exists(Path.Combine(dir, "bp.sbcB5")));
            var bp = BlueprintFile.Load(dir);
            Check("#0 now named 'Programmable Block [FS]'", bp.Pbs[0].DisplayName == "Programmable Block [FS]", bp.Pbs[0].DisplayName);
            Check("#2 (projected) custom name reset to the default, then tagged", bp.Pbs[2].DisplayName == "Programmable Block [FS]", bp.Pbs[2].DisplayName);
            Check("#1 untouched", bp.Pbs[1].DisplayName == "Helm [CS]" && bp.Pbs[1].Program.StartsWith("// CS 1111111"));
            Eq("block count unchanged", 5, bp.AllBlocks().Count());
            bp.Release();
            Check("sidecar records FS", Sidecar.Load(dir).Scripts.Contains("FS") && Sidecar.Load(dir).Scripts.Contains("CS"));
            Check("snapshot holds the old file", h.Find(r.Snapshot.Id) != null && h.Find(r.Snapshot.Id).Trigger == "Before Assign script FS");
            var again = PbTagging.Tag(h, dir, fs, new[] { 0 }, all);
            Eq("tagging again changes nothing", "Unchanged", again.Status);
            Check("index sees FS on the grid now", Library.CodesOf(BlueprintIndex.Parse(dir), all).Contains("FS"));

            // replace another project's tag after confirmation
            var rep = PbTagging.Tag(h, dir, fs, new[] { 1 }, all, false, null, true);
            bp = BlueprintFile.Load(dir);
            Check("confirmed replacement: 'Helm [CS]' -> 'Programmable Block [FS]', CS tag gone", rep.Status == "Written" && bp.Pbs[1].DisplayName == "Programmable Block [FS]" && !bp.Pbs[1].HasTag("[CS]"), rep + " / " + bp.Pbs[1].DisplayName);
            Check("the script in the PB stays", bp.Pbs[1].Program.StartsWith("// CS 1111111"));
            bp.Release();

            // a custom name without any tag is reset too
            var dir2 = WriteBp(Path.Combine(h.LocalRoot, "Ships", "Named"), Grid("Named", "0", Pb("My flight computer", 1)));
            var rn = PbTagging.Tag(h, dir2, fs, new[] { 0 }, all);
            bp = BlueprintFile.Load(dir2);
            Check("custom name 'My flight computer' -> 'Programmable Block [FS]'", rn.Status == "Written" && bp.Pbs[0].DisplayName == "Programmable Block [FS]", bp.Pbs[0].DisplayName);
            bp.Release();
        }

        static void ProjectionTests()
        {
            var root = Path.Combine(Tmp, "proj");
            var h = Store(root);
            Func<string, string> make = name => WriteBp(Path.Combine(h.LocalRoot, name), Grid("Carrier", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0),
                Projector("Printer", 1, Grid("Missile", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0), Projector("Inner printer", 1, Grid("Bomblet", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0), Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 1, 0, 0))))),
                Projector("Spare", 2)));
            var dir = make("Carrier");
            var rows = Projections.List(dir);
            Eq("3 projectors (nested one included)", 3, rows.Count);
            var outer = rows.First(x => x.Name == "Printer"); var inner = rows.First(x => x.Name == "Inner printer"); var spare = rows.First(x => x.Name == "Spare");
            Check("depths 0 / 1", outer.Depth == 0 && inner.Depth == 1 && inner.Nested && !outer.Nested);
            Check("outer holds 1 grid, 4 blocks, 1 nested projector", outer.ProjectedGrids == 1 && outer.ProjectedBlocks == 4 && outer.NestedProjectors == 1, outer.ProjectedGrids + "/" + outer.ProjectedBlocks + "/" + outer.NestedProjectors);
            Check("inner holds 2 blocks; spare empty", inner.ProjectedBlocks == 2 && !spare.HasProjection && outer.Bytes > inner.Bytes && inner.Bytes > 0);
            Eq("nested plan = inner only", "Inner printer", string.Join(",", Projections.Plan(rows, ProjectionClean.Nested).Select(x => x.Name)));
            Eq("all plan = outermost only", "Printer", string.Join(",", Projections.Plan(rows, ProjectionClean.All).Select(x => x.Name)));
            var hash0 = BlueprintIndex.Parse(dir).GridHash;
            var before = File.ReadAllBytes(Path.Combine(dir, "bp.sbc"));
            var dry = Projections.Clean(h, dir, ProjectionClean.Nested, null, true);
            Check("dry run leaves the file", dry.Status == "Preview" && File.ReadAllBytes(Path.Combine(dir, "bp.sbc")).SequenceEqual(before), dry.ToString());
            var r = Projections.Clean(h, dir, ProjectionClean.Nested);
            Check("nested cleared", r.Status == "Written" && r.Snapshot != null, r.ToString());
            var after = Projections.List(dir);
            Check("outer projection kept, inner emptied", after.First(x => x.Name == "Printer").ProjectedBlocks == 2 && !after.First(x => x.Name == "Inner printer").HasProjection);
            Check("projector blocks and settings stay", after.Count == 3 && File.ReadAllText(Path.Combine(dir, "bp.sbc")).Contains("<KeepProjection>true</KeepProjection>"));
            Check("grid hash changed", BlueprintIndex.Parse(dir).GridHash != hash0);
            Eq("second nested clean: nothing to do", "Unchanged", Projections.Clean(h, dir, ProjectionClean.Nested).Status);
            var all = Projections.Clean(h, dir, ProjectionClean.All);
            Check("all cleared", all.Ok && Projections.List(dir).All(x => !x.HasProjection) && Projections.List(dir).Count == 2, all.ToString());
            var dir2 = make("Carrier 2");
            var sel = Projections.Clean(h, dir2, ProjectionClean.Selected, new[] { 0 });
            Check("selected #0 cleared (its nested projector went with it)", sel.Ok && Projections.List(dir2).Count == 2 && Projections.List(dir2).All(x => !x.HasProjection), sel.ToString());
            Check("bad projector number refused", !Projections.Clean(h, dir2, ProjectionClean.Selected, new[] { 9 }).Ok);
            Check("restore from the snapshot brings the projection back", h.Restore(r.Snapshot, dir) != null && Projections.List(dir).Count(x => x.HasProjection) == 2);
        }

        static void CompareTests()
        {
            var root = Path.Combine(Tmp, "cmp");
            Func<string, string[], string> bp = (n, g) => WriteBp(Path.Combine(root, n), g);
            var armor = Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "111", 1);
            var thr = Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Thruster", "111", 2);
            var pb = Pb("Brain [FS]", 3, "// FS 1234567 main\nx");
            var a = bp("A", new[] { Grid("Ship", "0", armor, thr, pb), Grid("Rover", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0)) });
            var b = bp("B", new[] { Grid("Rover", "50", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0)), Grid("Ship", "9", Block("MyObjectBuilder_Thrust", "LargeBlockLargeThrust", 0, 1, 0, "Main", "222", 9), Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "222", 8), pb) });
            var r = BlueprintCompare.Compare(a, b);
            Check("same build: hashes equal", r.SameHash && r.HashA == BlueprintIndex.Parse(a).GridHash, r.HashA + " / " + r.HashB);
            Check("grids matched by name, no differences", r.Grids.Count == 2 && r.Grids.All(g => g.Identical), string.Join(" | ", r.Lines()));
            var c = bp("C", new[] { Grid("Ship", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorSlope", 0, 0, 0), thr.Replace("Forward=\"Forward\"", "Forward=\"Left\""),
                Pb("Brain [FS]", 3, "// FS 7654321 main\nx"), Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 5, 5, 5, null, null, 0, "0.5,0,0")) });
            var d = BlueprintCompare.Compare(a, c);
            var ship = d.Grids.First(g => g.Label == "Ship");
            Check("different hash", !d.SameHash);
            Check("replaced 1, turned 1, added 1, same 1", ship.Replaced == 1 && ship.Reoriented == 1 && ship.Added == 1 && ship.Removed == 0 && ship.Same == 1, ship.Replaced + "/" + ship.Reoriented + "/" + ship.Added + "/" + ship.Removed + "/" + ship.Same);
            Check("Rover only in A", d.Grids.Any(g => g.OnlyInA && g.Label == "Rover"));
            Check("PB script change reported", d.Pbs.Any(p => p.Change == "script FS 1234567 -> FS 7654321"), string.Join(";", d.Pbs.Select(p => p.Change)));
            var slope = d.Subtypes.FirstOrDefault(s => s.Subtype == "CubeBlock/LargeBlockArmorSlope");
            Check("subtype count delta", slope != null && slope.Delta == 1 && d.Subtypes.First(s => s.Subtype == "CubeBlock/SmallBlockArmorBlock").Delta == -1);
            var e = bp("E", new[] { Grid("Ship", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "111", 1, "0.5,0,0"), thr, pb), Grid("Rover", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0)) });
            Eq("repaint counted", 1, BlueprintCompare.Compare(a, e).Repainted);
            Check("summary text", BlueprintCompare.Compare(a, e).Summary.Contains("1 repainted"));
            // projected grids matched by label
            var p1 = bp("P1", new[] { Grid("Carrier", "0", Projector("Bay", 1, Grid("Missile", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0)))) });
            var p2 = bp("P2", new[] { Grid("Carrier", "0", Projector("Bay", 1, Grid("Missile", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0), Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 1, 0, 0)))) });
            var pr = BlueprintCompare.Compare(p1, p2);
            var pg = pr.Grids.FirstOrDefault(g => g.Projected);
            Check("projection compared by label", pg != null && pg.Label == "Projector \"Bay\" > grid Missile" && pg.Added == 1 && pr.ProjectedBlocksB == 2, pg == null ? "none" : pg.Label + " +" + pg.Added);
            // with a snapshot
            var h = Store(root);
            var live = WriteBp(Path.Combine(h.LocalRoot, "Live"), Grid("Ship", "0", armor, thr));
            var snap = h.Snapshot(live, "t", "Live");
            WriteBp(live, Grid("Ship", "0", armor, thr, Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 2, 0)));
            var sr = BlueprintCompare.CompareWithSnapshot(h, snap, live);
            Check("snapshot (A) vs now (B): 1 added", sr.Added == 1 && sr.LabelA.StartsWith("snapshot ") && sr.LabelB == "Live", sr.Summary);
            Check("unreadable side reported", BlueprintCompare.Compare(a, Path.Combine(root, "missing")).ErrorB != null);
        }

        static void ThumbTests()
        {
            var root = Path.Combine(Tmp, "thumb");
            var h = Store(root);
            var dir = WriteBp(Path.Combine(h.LocalRoot, "Pic"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            var e = BlueprintIndex.Parse(dir);
            Check("no thumb yet", !e.HasThumb && !Thumbs.Has(dir));
            var notPng = Path.Combine(root, "x.png"); File.WriteAllText(notPng, "not a picture");
            Check("non-PNG refused", !Thumbs.Set(h, dir, notPng).Ok && !Thumbs.Has(dir));
            var png = Path.Combine(root, "p.png");
            File.WriteAllBytes(png, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(Enumerable.Range(0, 300).Select(i => (byte)i)).ToArray());
            var r = Thumbs.Set(h, dir, png);
            Check("thumb set with a snapshot", r.Status == "Written" && r.Snapshot != null && File.ReadAllBytes(Thumbs.PathIn(dir)).SequenceEqual(File.ReadAllBytes(png)), r.ToString());
            Eq("same picture again: unchanged", "Unchanged", Thumbs.Set(h, dir, png).Status);
            e.ResetThumb();
            Check("HasThumb after reset", e.HasThumb);
            Check("snapshot thumb readable", h.ReadBytes(h.Snapshot(dir, "x", "Pic"), Thumbs.FileName).Length == 308);
        }

        static void DupFamilyTickTests()
        {
            Func<string, string, long, BpEntry> E = (name, hash, ticks) => new BpEntry { Name = name, Path = "C:\\x\\" + name, RelPath = name, Blocks = 1000, GridHash = hash, SbcTicks = ticks };
            var g = new DupGroup { Exact = true, Title = "Ship" };
            var a = E("Ship", "h", 10); var b = E("Ship_1", "h", 30); var c = E("Ship old", "h", 20);
            g.Members.Add(new DupMember { E = a, Baseline = true }); g.Members.Add(new DupMember { E = b }); g.Members.Add(new DupMember { E = c });
            var ticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Eq("nothing ticked -> None", TickState.None, DupTicks.HeaderState(g, ticked));
            var cand = DupTicks.Candidates(g);
            Check("candidates are all but the newest (Ship_1)", cand.Count == 2 && !cand.Contains(b.Path) && cand.Contains(a.Path) && cand.Contains(c.Path), string.Join(",", cand));
            Eq("tick family -> All", TickState.All, DupTicks.Toggle(g, ticked));
            Check("newest stays unticked", !ticked.Contains(b.Path) && ticked.Count == 2);
            Eq("untick family -> None", TickState.None, DupTicks.Toggle(g, ticked));
            Eq("untick clears all", 0, ticked.Count);
            ticked.Add(c.Path);
            Eq("one of two candidates -> Some (mixed)", TickState.Some, DupTicks.HeaderState(g, ticked));
            Eq("mixed + click -> All", TickState.All, DupTicks.Toggle(g, ticked));
            ticked.Add(b.Path);
            Eq("newest ticked by hand too -> Some", TickState.Some, DupTicks.HeaderState(g, ticked));
            Eq("mixed with newest + click -> All, newest dropped", TickState.All, DupTicks.Toggle(g, ticked));
            Check("newest dropped", !ticked.Contains(b.Path));
            ticked.Add("C:\\x\\Unrelated");
            Eq("ticks outside the family do not matter", TickState.All, DupTicks.HeaderState(g, ticked));
            Eq("toggle off leaves other families alone", TickState.None, DupTicks.Toggle(g, ticked));
            Check("other family's tick kept", ticked.Count == 1 && ticked.Contains("c:\\x\\unrelated"));
            a.Canonical = true;
            cand = DupTicks.Candidates(g);
            Check("canonical member is never ticked", cand.Count == 1 && cand[0] == c.Path, string.Join(",", cand));
            var two = new DupGroup { Exact = true, Title = "Reliant" };
            two.Members.Add(new DupMember { E = E("Reliant 2nd oldest", "z", 50), Baseline = true }); two.Members.Add(new DupMember { E = E("Reliant oldest", "z", 40) });
            Eq("baseline status names the copy", "has an exact duplicate: Reliant oldest", DupTicks.BaselineStatus(two));
            two.Members.Add(new DupMember { E = E("R3", "z", 1) }); two.Members.Add(new DupMember { E = E("R4", "z", 1) });
            Eq("baseline status with several copies", "has 3 exact duplicates: Reliant oldest, R3 +1 more", DupTicks.BaselineStatus(two));
            Eq("empty group -> None", TickState.None, DupTicks.HeaderState(new DupGroup(), ticked));
        }

        static void LibraryViewTests()
        {
            Func<string, string, string[], BpEntry> E = (name, rel, codes) => new BpEntry { Name = name, Path = "C:\\l\\" + rel.Replace('/', '\\'), RelPath = rel, Codes = codes.ToList() };
            var all = new List<BpEntry> { E("A", "A", new[] { "FS" }), E("B", "Ships/B", new[] { "FS", "CS" }), E("C", "Ships/Old/C", new string[0]), E("D", "Bases/D", new[] { "CS" }) };
            var v = new LibraryView();
            Eq("default shows all", 4, v.Filter(all).Count());
            v.SelectScript("FS");
            Eq("script shows every grid with it, any folder", "A,B", string.Join(",", v.Filter(all).Select(e => e.Name)));
            Check("script resets the folder to all", v.Folder == null);
            v.SelectFolder("Ships");
            Check("folder clears the script filter", v.Code == null);
            Eq("folder lists its subtree", "B,C", string.Join(",", v.Filter(all).Select(e => e.Name)));
            v.SelectFolder("");
            Eq("local root lists only direct children", "A", string.Join(",", v.Filter(all).Select(e => e.Name)));
            v.SelectScript("cs");
            Eq("script match ignores case", "B,D", string.Join(",", v.Filter(all).Select(e => e.Name)));
            Eq("search narrows inside the script", "D", string.Join(",", v.Filter(all, "bases").Select(e => e.Name)));
            v.ClearScript();
            Check("clear script -> all", v.Code == null && v.Folder == null && v.Filter(all).Count() == 4);
            v.SelectFolder("Ship");
            Eq("folder prefix needs a slash (Ship is not Ships)", 0, v.Filter(all).Count());
        }

        static void MultiScriptTests()
        {
            Func<string, string, string[], BpEntry> E = (name, rel, codes) => new BpEntry { Name = name, Path = "C:\\l\\" + rel.Replace('/', '\\'), RelPath = rel, Codes = codes.ToList() };
            var all = new List<BpEntry> { E("A", "A", new[] { "FS" }), E("B", "Ships/B", new[] { "FS", "CS" }), E("C", "Ships/Old/C", new[] { "FS", "CS", "GM" }), E("D", "Bases/D", new[] { "CS" }), E("E", "E", new string[0]) };
            var v = new LibraryView();
            Check("match ALL is the default", v.MatchAll);
            Check("tick FS -> on", v.ToggleScript("FS") && v.Codes.Count == 1);
            Check("tick CS -> on", v.ToggleScript("cs") && v.Codes.Count == 2);
            Eq("FS and CS: only grids with both, any folder", "B,C", string.Join(",", v.Filter(all).Select(e => e.Name)));
            Check("untick FS keeps CS", !v.ToggleScript("fs") && v.Codes.Count == 1 && v.Code == "cs");
            Eq("CS alone", "B,C,D", string.Join(",", v.Filter(all).Select(e => e.Name)));
            v.ToggleScript("FS"); v.ToggleScript("GM");
            Eq("three scripts, all of them", "C", string.Join(",", v.Filter(all).Select(e => e.Name)));
            v.MatchAll = false;
            Eq("any of FS, CS, GM", "A,B,C,D", string.Join(",", v.Filter(all).Select(e => e.Name)));
            v.MatchAll = true;
            v.SelectFolder("Ships");
            Check("folder click clears every ticked script", v.Codes.Count == 0 && v.Code == null && v.Folder == "Ships");
            Eq("folder lists its subtree", "B,C", string.Join(",", v.Filter(all).Select(e => e.Name)));
            v.ToggleScript("CS");
            Check("ticking a script goes back to all folders", v.Folder == null);
            v.ToggleScript("FS");
            v.ClearScript();
            Check("Clear untick everything", v.Codes.Count == 0 && v.Filter(all).Count() == 5);
            v.SetScript("CS", false);
            Check("unticking an unticked script is harmless", v.Codes.Count == 0);
            v.SelectScript("FS"); v.SetScript("FS", true);
            Eq("no duplicate ticks", 1, v.Codes.Count);

            // bulk update plan
            var sel = new[] { "FS", "CS" };
            Eq("codes for a grid carrying both", "FS,CS", string.Join(",", UpdatePlan.CodesFor(all[1], sel)));
            Eq("codes for a grid carrying one of them", "CS", string.Join(",", UpdatePlan.CodesFor(all[3], sel)));
            Eq("only the selected ones, not GM", "FS,CS", string.Join(",", UpdatePlan.CodesFor(all[2], sel)));
            Check("grid with none of them -> null (falls back to its own)", UpdatePlan.CodesFor(all[4], sel) == null);
            Check("nothing selected -> null", UpdatePlan.CodesFor(all[1], null) == null);
            var rows = UpdatePlan.Build(new[] { all[1], all[2] }, sel);
            Eq("plan: 2 blueprints x 2 scripts = 4 updates", "2 blueprints × 2 scripts = 4 script updates", UpdatePlan.Summary(rows));
            rows = UpdatePlan.Build(new[] { all[1], all[3] }, sel);
            Eq("plan with the any filter counts what each carries", 3, UpdatePlan.Updates(rows));
            Eq("any-mode summary says each grid gets what it carries", "2 blueprints, 2 scripts, 3 script updates (each blueprint gets the ones it carries)", UpdatePlan.Summary(rows));
            Eq("short summary", "2 blueprints, 3 script updates", UpdatePlan.Short(rows));
            Eq("plan: one blueprint x one script", "1 blueprint × 1 script = 1 script update", UpdatePlan.Summary(UpdatePlan.Build(new[] { all[3] }, new[] { "CS" })));
            rows = UpdatePlan.Build(new[] { all[2] }, null);
            Eq("no selection: every script on the grid", "FS,CS,GM", string.Join(",", rows[0].Codes));

            // Library.WithCodes (CLI --all-with FS,CS [--any])
            Eq("WithCodes all", "B,C", string.Join(",", Library.WithCodes(all, new[] { "FS", "CS" }, true).Select(e => e.Name)));
            Eq("WithCodes any", "A,B,C,D", string.Join(",", Library.WithCodes(all, new[] { "FS", "CS" }, false).Select(e => e.Name)));
            Eq("WithCodes one code", "A,B,C", string.Join(",", Library.WithCodes(all, new[] { "fs" }, true).Select(e => e.Name)));
            Eq("WithCodes none", 0, Library.WithCodes(all, new string[0], true).Count);
        }

        static void B5Tests()
        {
            var root = Path.Combine(Tmp, "b5");
            var local = Path.Combine(root, "Blueprints", "local");
            Func<string, string, string> bp = (name, b5) =>
            {
                var d = Path.Combine(local, name);
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "bp.sbc"), "<x/>");
                if (b5 != null) File.WriteAllText(Path.Combine(d, "bp.sbcB5"), "bin");
                return d;
            };
            var ok = bp("Ok", "y");
            var miss = bp("Missing", null);
            var stale = bp("Stale", "y");
            var near = bp("Near", "y");
            var t0 = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            foreach (var d in new[] { ok, miss, stale, near }) File.SetLastWriteTimeUtc(Path.Combine(d, "bp.sbc"), t0);
            File.SetLastWriteTimeUtc(Path.Combine(ok, "bp.sbcB5"), t0.AddMinutes(1));
            File.SetLastWriteTimeUtc(Path.Combine(stale, "bp.sbcB5"), t0.AddMinutes(-10));
            File.SetLastWriteTimeUtc(Path.Combine(near, "bp.sbcB5"), t0.AddSeconds(-1));   // within the 2 s tolerance
            Eq("B5 present and newer -> Ok", B5State.Ok, B5.Check(ok));
            Eq("no B5 -> Missing", B5State.Missing, B5.Check(miss));
            Eq("B5 10 min older -> Stale", B5State.Stale, B5.Check(stale));
            Eq("B5 1 s older -> Ok (tolerance)", B5State.Ok, B5.Check(near));
            Eq("no bp.sbc -> NoSbc", B5State.NoSbc, B5.Check(Path.Combine(local, "nope")));
            Eq("short text missing", "NO B5", B5.ShortText(B5State.Missing));
            Eq("short text stale", "OLD B5", B5.ShortText(B5State.Stale));
            Eq("short text ok", "", B5.ShortText(B5State.Ok));

            // index fills the state on every publish
            var idx = new BlueprintIndex(Path.Combine(root, "bpindex.json"), local);
            idx.Refresh();
            var byName = idx.Entries.ToDictionary(e => e.Name, e => e.B5);
            Check("index: Missing", byName["Missing"] == B5State.Missing);
            Check("index: Stale", byName["Stale"] == B5State.Stale);
            Check("index: Ok", byName["Ok"] == B5State.Ok && byName["Near"] == B5State.Ok);

            // delete stale: snapshot first, B5 gone, bp.sbc untouched, restore brings B5 back
            var h = Store(root);
            var sbcHash = File.ReadAllBytes(Path.Combine(stale, "bp.sbc"));
            var r = B5.DeleteStale(h, stale);
            Check("delete stale: written", r.Ok && r.Status == "Written" && r.B5Deleted, r.Message);
            Check("delete stale: B5 removed", !File.Exists(Path.Combine(stale, "bp.sbcB5")));
            Check("delete stale: bp.sbc unchanged", File.ReadAllBytes(Path.Combine(stale, "bp.sbc")).SequenceEqual(sbcHash));
            Check("delete stale: snapshot taken", r.Snapshot != null && File.Exists(r.Snapshot.ArchivePath));
            h.Restore(r.Snapshot, stale, false);
            Check("restore brings the old B5 back", File.Exists(Path.Combine(stale, "bp.sbcB5")));

            var r2 = B5.DeleteStale(h, miss);
            Check("delete stale on a missing B5: unchanged", r2.Status == "Unchanged" && r2.Snapshot == null, r2.Message);
            var r3 = B5.DeleteStale(h, ok);
            Check("delete stale on an up-to-date B5: unchanged, B5 kept", r3.Status == "Unchanged" && File.Exists(Path.Combine(ok, "bp.sbcB5")), r3.Message);
        }

        static void FolderTreeTests()
        {
            var sp = Path.Combine(Tmp, "tree-settings.json");
            bool created;
            var s = AppSettings.Load(sp, out created);
            Check("ShowSubfolders defaults to off", !s.ShowSubfolders);
            s.ShowSubfolders = true;
            s.Save(sp);
            var s2 = AppSettings.Load(sp, out created);
            Check("ShowSubfolders is saved and loaded", s2.ShowSubfolders);
            s2.ShowSubfolders = false;
            s2.Save(sp);
            Check("ShowSubfolders off is saved", !AppSettings.Load(sp, out created).ShowSubfolders);
        }

        static void WorkshopThumbTests()
        {
            var root = Path.Combine(Tmp, "wthumb");
            var dir = WriteBp(Path.Combine(root, "Blueprints", "local", "Pic"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            // a noisy 1600x900 PNG (noise does not compress, so the size limit matters)
            var rnd = new Random(7);
            using (var bmp = new System.Drawing.Bitmap(1600, 900))
            {
                var data = new byte[1600 * 900 * 3];
                rnd.NextBytes(data);
                var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, 1600, 900), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                for (int y = 0; y < 900; y++) System.Runtime.InteropServices.Marshal.Copy(data, y * 1600 * 3, bd.Scan0 + y * bd.Stride, 1600 * 3);
                bmp.UnlockBits(bd);
                bmp.Save(Thumbs.PathIn(dir), System.Drawing.Imaging.ImageFormat.Png);
            }
            var pngBefore = File.ReadAllBytes(Thumbs.PathIn(dir));
            var r = WorkshopThumb.Export(dir);
            Check("workshop jpg written next to the blueprint", r.Written && File.Exists(Path.Combine(dir, "thumb-workshop.jpg")), r.Message);
            Check("under 2 MB", r.Bytes > 0 && r.Bytes < WorkshopThumb.Limit, r.Bytes.ToString());
            var jpg = File.ReadAllBytes(r.Output);
            Check("output is a JPEG", jpg.Length > 3 && jpg[0] == 0xFF && jpg[1] == 0xD8 && jpg[2] == 0xFF);
            var r3 = WorkshopThumb.Export(dir, null, Path.Combine(root, "small-limit2.jpg"), 300 * 1024);
            Check("limit 300 KB: scaled down to fit", r3.Written && r3.Bytes < 300 * 1024 && r3.Width < 1600 && r3.Height < 900 && Math.Abs(r3.Width / (double)r3.Height - 1600 / 900.0) < 0.01, r3.Message);
            Check("thumb.png unchanged", File.ReadAllBytes(Thumbs.PathIn(dir)).SequenceEqual(pngBefore));
            // a small smooth picture stays at full size and quality 90
            var dir2 = WriteBp(Path.Combine(root, "Blueprints", "local", "Small"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            using (var bmp = new System.Drawing.Bitmap(640, 360))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(System.Drawing.Color.DarkSlateBlue);
                bmp.Save(Thumbs.PathIn(dir2), System.Drawing.Imaging.ImageFormat.Png);
            }
            var r2 = WorkshopThumb.Export(dir2, null, Path.Combine(root, "small.jpg"));
            Check("small picture: full size, quality 90", r2.Written && r2.Width == 640 && r2.Height == 360 && r2.Quality == 90, r2.Message);
            var bad = WorkshopThumb.Export(dir2, null, Thumbs.PathIn(dir2));
            Check("refuses to overwrite thumb.png", !bad.Written && File.ReadAllBytes(Thumbs.PathIn(dir2)).Length > 0);
            var none = WorkshopThumb.Export(WriteBp(Path.Combine(root, "Blueprints", "local", "NoPic"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0))));
            Check("no thumb.png: not written, says so", !none.Written && none.Message.Contains("no thumb.png"), none.Message);
        }

        static string TreeHash(string dir)
        {
            var sb = new StringBuilder();
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
                sb.Append(f.Substring(dir.Length)).Append('|').Append(GridHash.Sha(Convert.ToBase64String(File.ReadAllBytes(f)))).Append('|').Append(File.GetLastWriteTimeUtc(f).Ticks).Append('\n');
            return GridHash.Sha(sb.ToString());
        }

        static void LegacyTests()
        {
            var root = Path.Combine(Tmp, "legacy");
            var h = Store(root);
            var backup = Path.Combine(root, "Blueprints", "_setest-backup");
            WriteBp(Path.Combine(backup, "Nau", "20261101-101010"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            WriteBp(Path.Combine(backup, "Nau", "20261102-101010"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            File.WriteAllText(Path.Combine(backup, "Nau", "setest-bp-20261101-101010.json"), "{\"family\":\"Nau\"}");
            var oldSrc = WriteBp(Path.Combine(root, "tmp-old", "Old ship"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "SmallBlockArmorBlock", 0, 0, 0)));
            Directory.CreateDirectory(DeletedCatalog.Folder(backup));
            var zip = Path.Combine(DeletedCatalog.Folder(backup), "Old ship-20261103-111111.zip");
            System.IO.Compression.ZipFile.CreateFromDirectory(oldSrc, zip);
            var cat = DeletedCatalog.Load(backup);
            cat.Records.Add(new DeletedRecord { Name = "Old ship", Path = Path.Combine(h.LocalRoot, "Old ship"), Zip = zip, DeletedAt = "2026-11-03T11:11:11Z", ExpiresAt = "2026-11-04T00:00:00Z", Bytes = 100, ZipBytes = 50, Files = 1 });
            cat.Save();
            // the live library: Nau exists, Old ship is gone; a full family "Full" already has 2 snapshots
            var nau = WriteBp(Path.Combine(h.LocalRoot, "Nau"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            var full = WriteBp(Path.Combine(h.LocalRoot, "Full"), Grid("g", "0"));
            h.Snapshot(full, "a", "Full"); h.Snapshot(full, "b", "Full");
            WriteBp(Path.Combine(backup, "Full", "20261101-090000"), Grid("g", "0"));
            var tree0 = TreeHash(backup);

            var items = LegacyBackups.Scan(backup);
            Check("scan: 3 folder copies, 1 deleted zip, 1 sidecar", items.Count(i => i.Kind == "folder") == 3 && items.Count(i => i.Kind == "deleted") == 1 && items.Count(i => i.Kind == "sidecar") == 1, string.Join(",", items.Select(i => i.Kind)));
            var plan = LegacyBackups.Import(h, backup, true);
            Check("plan: deleted blueprint first", plan[0].Kind == "deleted" && plan[0].Status == "import");
            Check("plan: full family skipped", plan.First(i => i.Blueprint == "Full").Status.StartsWith("skipped"));
            Eq("plan writes nothing", 0, h.List("Nau").Count);
            var res = LegacyBackups.Import(h, backup, false);
            Eq("3 imported", 3, res.Count(i => i.Status == "imported"));
            var nauSnaps = h.List("Nau");
            Check("Nau: both copies imported with their dates", nauSnaps.Count == 2 && nauSnaps[0].CreatedLocal == new DateTime(2026, 11, 2, 10, 10, 10) && nauSnaps[0].RelPath == "Nau" && nauSnaps[0].Trigger.StartsWith(LegacyBackups.MarkerPrefix),
                string.Join(",", nauSnaps.Select(s => s.CreatedLocal + " " + s.RelPath)));
            var old = h.List().FirstOrDefault(s => s.Blueprint == "Old ship");
            Check("deleted blueprint imported to its old path", old != null && old.RelPath == "Old ship" && old.CreatedLocal == new DateTime(2026, 11, 3, 11, 11, 11, DateTimeKind.Utc).ToLocalTime());
            Eq("full family still has its 2 own snapshots", "b,a", string.Join(",", h.List("Full").Select(s => s.Trigger)));
            Check("second import: all already imported or skipped", LegacyBackups.Import(h, backup, false).All(i => i.Status == "already imported" || i.Status.StartsWith("skipped")));
            Eq("_setest-backup untouched", tree0, TreeHash(backup));
            Check("import log written", File.Exists(Path.Combine(h.Root, "legacy-import.log")));

            // legacy window paths: delete -> .history, restore deleted (snapshot, then legacy zip kept), purge deletes nothing, sidecar restore from a snapshot
            var st = new AppSettings { BlueprintsDir = h.LocalRoot, BackupDir = backup };
            var p = new Pusher(st) { History = h };
            var victim = WriteBp(Path.Combine(h.LocalRoot, "Victim"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            new Sidecar { Family = "Victim", Notes = "keep me" }.Save(victim, null);
            var tree1 = TreeHash(backup);
            var done = p.DeleteBlueprints(new[] { BlueprintIndex.Parse(victim) }.Select(x => { x.Family = "Victim"; return x; }).ToList());
            Check("legacy delete snapshots to .history", done.Count == 1 && done[0].SnapshotId != null && h.Find(done[0].SnapshotId) != null && !Directory.Exists(victim));
            Eq("legacy delete wrote nothing to _setest-backup", tree1, TreeHash(backup));
            Check("deleted list has the snapshot and the legacy zip", p.DeletedList().Any(x => !x.Legacy && x.Name == "Victim") && p.DeletedList().Any(x => x.Legacy && x.Name == "Old ship"));
            var back = p.RestoreDeleted("Victim");
            Check("restored from the snapshot", File.Exists(Path.Combine(back, "bp.sbc")) && Sidecar.Load(back).Notes == "keep me");
            bool threw = false; try { p.RestoreDeleted("Victim"); } catch (IOException) { threw = true; }
            Check("never restores over an existing folder", threw);
            var oldBack = p.RestoreDeleted("Old ship");
            Check("legacy zip restore works and keeps the zip", File.Exists(Path.Combine(oldBack, "bp.sbc")) && File.Exists(zip));
            Check("purge deletes nothing (record past its old expiry)", p.PurgeExpired(false).Count == 1 && File.Exists(zip));
            Eq("_setest-backup still untouched", tree1, TreeHash(backup));
            File.Delete(Sidecar.PathIn(back));
            string from;
            p.RestoreSidecar(null, back, out from);
            Check("sidecar restored from the newest snapshot", from.StartsWith("snapshot ") && Sidecar.Load(back).Notes == "keep me", from);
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
