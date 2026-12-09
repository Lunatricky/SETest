using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v10: the shared button gap, the family view of the Duplicates tab, multi-selection, hidden Workshop scripts.</summary>
    static partial class Program
    {
        static void UiLayoutTests()
        {
            Eq("button gap is 12 px", 12, UiLayout.ButtonGap);
            Eq("head height = lowest control + the gap", 77 + 12, UiLayout.HeadHeight(77));
            Eq("head of nothing is just the gap", 12, UiLayout.HeadHeight(-5));
            Eq("gap between buttons ending at 80 and a table at 92", 12, UiLayout.GapBetween(80, 92));
            Check("12 px: enough", UiLayout.HasGap(80, 92));
            Check("11 px: not enough", !UiLayout.HasGap(80, 91));
            Check("touching: not enough", !UiLayout.HasGap(84, 84));
            Check("overlap is a negative gap", UiLayout.GapBetween(90, 84) == -6 && !UiLayout.HasGap(90, 84));
            // the old Duplicates head: 84 px high with its buttons ending at 83 = 1 px, the bug in the screenshot
            Check("the old 84 px Duplicates head failed the rule", !UiLayout.HasGap(83, 84));
            Check("the new head passes it by construction", UiLayout.HasGap(83, UiLayout.HeadHeight(83)));
        }

        static BpEntry DupE(string name, string family, IEnumerable<long> ids, string hash, long ticks, bool canonical = false)
        {
            var e = NearE(name, ids, null, hash, ticks);
            e.Family = family; e.Canonical = canonical; e.RelPath = name; e.Path = "C:\\x\\" + name;
            return e;
        }

        static void DupFamiliesTests()
        {
            var ship = DupE("Ship", "Ship", Range(1, 100), "h1", 30, true);
            var ship2 = DupE("Ship_2", "Ship", Range(1, 100), "h1", 20);                                   // exact copy of Ship
            var ship3 = DupE("Ship v3", "Ship", Range(5000, 100), "h2", 40);                               // same family, a different build
            var zeta = DupE("Zeta", "Zeta", Range(1, 60).Concat(Range(1000, 40)), "h3", 10);               // another name, 60 % of Ship's ids
            var dock = DupE("Dock", "Dock", Range(20000, 50), "h4", 50);
            var dockCopy = DupE("Dock - Copy", "Dock", Range(20000, 50), "h4", 45);                        // exact copy of Dock
            var quiet1 = DupE("Quiet", "Quiet", Range(30000, 50), "h5", 5);
            var quiet2 = DupE("Quiet v2", "Quiet", Range(40000, 50), "h6", 6);                             // same family, nothing in common
            var lone = DupE("Lone", "Lone", Range(50000, 50), "h7", 7);
            var all = new List<BpEntry> { ship, ship2, ship3, zeta, dock, dockCopy, quiet1, quiet2, lone };
            var groups = Duplicates.Find(all);
            var fams = DupFamilies.Build(all, groups);

            Eq("only the families with a duplicate: Dock and Ship", "Dock,Ship", string.Join(",", fams.Select(f => f.Name)));
            var s = fams.First(f => f.Name == "Ship");
            Check("Ship lists its whole family plus the near match from another name", s.Rows.Select(r => r.E.Name).OrderBy(x => x).SequenceEqual(new[] { "Ship", "Ship v3", "Ship_2", "Zeta" }), string.Join(",", s.Rows.Select(r => r.E.Name)));
            Eq("Ship (canonical) is first, like the library table", "Ship", s.Rows[0].E.Name);
            Eq("baseline = canonical", DupKind.Baseline, s.Rows.First(r => r.E == ship).Kind);
            Eq("exact copy", DupKind.Exact, s.Rows.First(r => r.E == ship2).Kind);
            Eq("near match under the baseline's family", DupKind.Near, s.Rows.First(r => r.E == zeta).Kind);
            Eq("a sibling that is no copy is a plain member", DupKind.None, s.Rows.First(r => r.E == ship3).Kind);
            Check("the why of a near match with another name names its own family", s.Rows.First(r => r.E == zeta).Why.Contains("own family: Zeta"), s.Rows.First(r => r.E == zeta).Why);
            Check("and still says why it is near", s.Rows.First(r => r.E == zeta).Why.Contains("block ids"));
            Check("no family of its own for Zeta", !fams.Any(f => f.Name == "Zeta"));
            Check("Quiet (same family, no copy) and Lone are not listed", !fams.Any(f => f.Name == "Quiet" || f.Name == "Lone"));
            var every = fams.SelectMany(f => f.Rows).Select(r => r.E.Path).ToList();
            Check("every blueprint appears once", every.Count == every.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Eq("counts: 1 exact, 1 near", "1/1", s.ExactCount + "/" + s.NearCount);
            Eq("candidates of Ship: the exact copy and the near match", "Ship_2,Zeta", string.Join(",", DupFamilies.Candidates(s).Select(p => Path.GetFileName(p)).OrderBy(x => x)));
            var all2 = DupFamilies.AllCandidates(fams);
            Eq("select all duplicates: 3 (never a baseline)", 3, all2.Count);
            Check("baselines are never candidates", !all2.Contains(ship.Path) && !all2.Contains(dock.Path) && !all2.Contains(ship3.Path));
            Eq("exact only: 2", 2, DupFamilies.ExactCandidates(fams).Count);

            var sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Eq("nothing selected: none", TickState.None, DupFamilies.HeaderState(s, sel));
            Eq("family box click selects its duplicates", TickState.All, DupFamilies.Toggle(s, sel));
            Check("only the two duplicates of Ship", sel.Count == 2 && sel.Contains(ship2.Path) && sel.Contains(zeta.Path));
            sel.Remove(zeta.Path);
            Eq("one of two: mixed", TickState.Some, DupFamilies.HeaderState(s, sel));
            Eq("clicking a mixed box selects all", TickState.All, DupFamilies.Toggle(s, sel));
            Eq("clicking a full box clears the family", TickState.None, DupFamilies.Toggle(s, sel));
            Eq("select duplicates in this family", 2, DupFamilies.SelectInFamily(s, sel));
            Check("the other family is untouched", !sel.Contains(dockCopy.Path));
            sel.Clear();
            Eq("select all duplicates", 3, DupFamilies.SelectAll(fams, sel));
            Check("the family of a blueprint is found", DupFamilies.FamilyOf(fams, zeta.Path) == s && DupFamilies.FamilyOf(fams, lone.Path) == null);
            Eq("empty library: nothing", 0, DupFamilies.Build(new BpEntry[0], new List<DupGroup>()).Count);

            // a blueprint that is the baseline of one group and a copy in another stays a baseline, once
            var a = DupE("A", "A", Range(1, 100), "ha", 30, true);
            var b = DupE("B", "B", Range(1, 100), "hb", 20);       // shares every id with A (near), another hash
            var famsAB = DupFamilies.Build(new[] { a, b }, Duplicates.Find(new[] { a, b }));
            Eq("near match B under A's family", "A", string.Join(",", famsAB.Select(f => f.Name)));
            Eq("A baseline, B near", "Baseline,Near", string.Join(",", famsAB[0].Rows.Select(r => r.Kind.ToString())));
            Check("collapsing a family keeps counts: exact + near = candidates", famsAB[0].Duplicates.Count() == 1);
        }

        static void LibrarySelectionTests()
        {
            var a = DupE("A", "F", Range(1, 5), "a", 1); var b = DupE("B", "F", Range(1, 5), "b", 2); var c = DupE("C", "G", Range(1, 5), "c", 3);
            var famF = new object(); var famG = new object();
            Func<object, IEnumerable<BpEntry>> members = o => o == famF ? new[] { a, b } : o == famG ? new[] { c } : null;
            Eq("two blueprint rows", "A,C", string.Join(",", LibrarySelection.Entries(new object[] { a, c }, members).Select(e => e.Name)));
            Eq("a family row stands for all its versions", "A,B", string.Join(",", LibrarySelection.Entries(new object[] { famF }, members).Select(e => e.Name)));
            Eq("family row plus one of its rows: each once, in order", "A,B,C", string.Join(",", LibrarySelection.Entries(new object[] { famF, b, famG, c }, members).Select(e => e.Name)));
            Eq("Ctrl+A (everything): each blueprint once", 3, LibrarySelection.Entries(new object[] { famF, a, b, famG, c }, members).Count);
            Eq("unknown row: nothing", 0, LibrarySelection.Entries(new object[] { "x" }, members).Count);
            Eq("empty selection", 0, LibrarySelection.Entries(new object[0], members).Count);
        }

        static void HiddenWorkshopTests()
        {
            var dir = Path.Combine(Tmp, "v10ws"); Directory.CreateDirectory(dir);
            var s = new AppSettings();
            Check("nothing hidden at first", !s.IsWorkshopHidden("123"));
            Check("hide returns true", s.HideWorkshop("123"));
            Check("hide again: no change", !s.HideWorkshop("123"));
            Check("blank id is refused", !s.HideWorkshop(" "));
            s.HideWorkshop("456");
            Check("hidden", s.IsWorkshopHidden("123") && s.IsWorkshopHidden("456") && !s.IsWorkshopHidden("789"));
            var p = Path.Combine(dir, "settings.json");
            s.Save(p);
            bool created;
            var back = AppSettings.Load(p, out created);
            Check("round-trips in settings.json", back.IsWorkshopHidden("123") && back.IsWorkshopHidden("456") && back.HiddenWorkshop.Count == 2);
            Eq("show all returns how many", 2, back.ShowAllWorkshop());
            Check("then nothing is hidden", !back.IsWorkshopHidden("123"));
            Eq("show all again", 0, back.ShowAllWorkshop());
            back.Save(p);
            Check("an empty list is not written", !File.ReadAllText(p).Contains("HiddenWorkshop"));
            Check("an old settings.json without the field loads", !AppSettings.Load(p, out created).IsWorkshopHidden("123"));
        }
    }
}
