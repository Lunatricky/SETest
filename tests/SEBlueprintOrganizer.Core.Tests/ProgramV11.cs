using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v11: one family resolution (grid identity) for both tables, older versions in the Duplicates tab, the baseline note.</summary>
    static partial class Program
    {
        static void FamilyResolverTests()
        {
            var ship = DupE("Ship", "Ship", Range(1, 100), "h1", 30, true);
            var ship2 = DupE("Ship_2", "Ship", Range(1, 100), "h1", 20);                       // exact copy, same family anyway
            var bushy = DupE("Bushy", "Bushy", Range(1, 100), "h1", 25);                         // exact copy of Ship under another name
            var bushy2 = DupE("Bushy v2", "Bushy", Range(9000, 100), "h9", 26);                  // same name family as Bushy, another build
            var zeta = DupE("Zeta", "Zeta", Range(1, 60).Concat(Range(1000, 40)), "h3", 10);    // near match of Ship, another name
            var lone = DupE("Lone", "Lone", Range(50000, 50), "h7", 7);
            var all = new List<BpEntry> { ship, ship2, bushy, bushy2, zeta, lone };
            var groups = Duplicates.Find(all);
            var map = FamilyResolver.Resolve(all, groups);
            Eq("the family a name gives is the default", "Lone", FamilyResolver.FamilyOf(map, lone));
            Eq("an exact copy under another name sits in the baseline's family", "Ship", FamilyResolver.FamilyOf(map, bushy));
            Check("with its own name kept and a note", map[bushy.Path].ByGrid && map[bushy.Path].Own == "Bushy" && map[bushy.Path].Exact && map[bushy.Path].Note.Contains("grid identity") && map[bushy.Path].Note.Contains("\"Bushy\""), map[bushy.Path].Note);
            Eq("a near match with another name too", "Ship", FamilyResolver.FamilyOf(map, zeta));
            Check("the near match says near", !map[zeta.Path].Exact && map[zeta.Path].Note.Contains("near match"));
            Eq("the baseline stays where it is", "Ship", FamilyResolver.FamilyOf(map, ship));
            Check("a blueprint in its own family is not marked", !map[ship2.Path].ByGrid && map[ship2.Path].Note == null);
            Eq("a sibling of the moved one with another grid stays in the name family", "Bushy", FamilyResolver.FamilyOf(map, bushy2));
            var sm = FamilyResolver.Summarize(all, map);
            Eq("families by name", 4, sm.FamiliesByName);          // Ship, Bushy, Zeta, Lone
            Eq("families by grid identity", 3, sm.FamiliesByGrid); // Ship (Ship, Ship_2, Bushy, Zeta), Bushy (v2), Lone
            Eq("two blueprints moved", 2, sm.Moved);
            Eq("one exact, one near", "1/1", sm.MovedExact + "/" + sm.MovedNear);
            Eq("Zeta's family is gone", 1, sm.EmptiedFamilies);

            // the library table and the Duplicates tab use the same families
            var fams = DupFamilies.Build(all, groups, map);
            Check("every Duplicates row sits in the family the resolver gives it", fams.SelectMany(f => f.Rows).All(r => string.Equals(r.Family, FamilyResolver.FamilyOf(map, r.E), StringComparison.OrdinalIgnoreCase)));
            Check("the same without passing the map", DupFamilies.Build(all, groups).SelectMany(f => f.Rows).All(r => string.Equals(r.Family, FamilyResolver.FamilyOf(map, r.E), StringComparison.OrdinalIgnoreCase)));
            var shipFam = fams.First(f => f.Name == "Ship");
            var bRow = shipFam.Rows.First(r => r.E == bushy);
            Check("the row keeps the original name and the note says why it is here", bRow.E.Name == "Bushy" && bRow.Why.Contains("grouped by grid identity") && bRow.Why.Contains("own family: Bushy"), bRow.Why);

            // chain guard: A (canonical) ~ B ~ C, A and C share nothing: only B attaches (a direct match with the baseline)
            var a = DupE("A", "A", Range(1, 100), "ha", 50, true);
            var b = DupE("B", "B", Range(51, 100), "hb", 40);      // 50 % of A's ids
            var c = DupE("C", "C", Range(101, 100), "hc", 30);     // 50 % of B's ids, none of A's
            var b2 = DupE("B copy", "Bcopy", Range(51, 100), "hb", 20);   // exact copy of B
            var chain = new List<BpEntry> { a, b, c, b2 };
            var gm = FamilyResolver.Resolve(chain, Duplicates.Find(chain));
            Eq("B joins A's family", "A", FamilyResolver.FamilyOf(gm, b));
            Eq("an exact copy of B comes along", "A", FamilyResolver.FamilyOf(gm, b2));
            Eq("C matches only B, not the baseline: it stays alone (no chain)", "C", FamilyResolver.FamilyOf(gm, c));
            Eq("A never moves", "A", FamilyResolver.FamilyOf(gm, a));
            Eq("no entries: nothing", 0, FamilyResolver.Resolve(new BpEntry[0], new List<DupGroup>()).Count);
            Eq("no groups: every blueprint in its own family", "Lone", FamilyResolver.FamilyOf(FamilyResolver.Resolve(all, new List<DupGroup>()), lone));
            Check("an entry the map does not know falls back to its own family", FamilyResolver.FamilyOf(map, DupE("New", "NewFam", Range(1, 3), "hn", 1)) == "NewFam");
        }

        static void OlderVersionsTests()
        {
            // Daniel's screenshot: "1 seater 3x3 rover", the baseline _3_3 is not the family's newest version
            var r34 = DupE("rover_3_4", "rover", Range(5000, 100), "h34", 50);
            var r33 = DupE("rover_3_3", "rover", Range(1, 100), "h33", 40);
            var r32 = DupE("rover_3_2", "rover", Range(1, 80), "h32", 30);         // near: every id is in _3_3
            var r31 = DupE("rover_3_1", "rover", Range(6000, 80), "h31", 20);
            var r3 = DupE("rover_3", "rover", Range(7000, 60), "h3", 15);
            var r2 = DupE("rover_2", "rover", Range(8000, 60), "h2", 12);
            var r1 = DupE("rover_1", "rover", Range(9000, 60), "h1", 10);
            var rv = DupE("rover", "rover", Range(9500, 60), "h0", 5);
            var all = new List<BpEntry> { r34, r33, r32, r31, r3, r2, r1, rv };
            var groups = Duplicates.Find(all);
            var fams = DupFamilies.Build(all, groups);
            Eq("one family", 1, fams.Count);
            var f = fams[0];
            Eq("8 versions", 8, f.Rows.Count);
            Eq("the baseline is _3_3: the newest of its duplicates", "rover_3_3", f.Rows.First(r => r.Kind == DupKind.Baseline).E.Name);
            var bl = f.Rows.First(r => r.Kind == DupKind.Baseline);
            Check("its note no longer says plain 'newest (kept)': the family has a newer version", bl.Why.Contains("newest of its near matches (kept)") && bl.Why.Contains("rover_3_4"), bl.Why);
            Eq("the family's newest is _3_4", "rover_3_4", f.Newest.Name);
            var n = f.Rows.First(r => r.E == r34);
            Check("_3_4 is kept, with no check box", n.Kind == DupKind.None && !n.CanSelect && n.Why.Contains("newest version of the family (kept)"), n.Why);
            Eq("_3_2 is the near duplicate", DupKind.Near, f.Rows.First(r => r.E == r32).Kind);
            Eq("five older versions", 5, f.OlderCount);
            Eq("the older ones", "rover,rover_1,rover_2,rover_3,rover_3_1", string.Join(",", f.Older.Select(r => r.E.Name).OrderBy(x => x)));
            Check("an older version has a check box and a why", f.Older.All(r => r.CanSelect && r.Why.Contains("older than \"rover_3_4\"")));
            var sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Eq("select all duplicates: just _3_2", 1, DupFamilies.SelectAll(fams, sel));
            Eq("also select older versions: five more", 5, DupFamilies.SelectOlder(fams, sel));
            Eq("six selected", 6, sel.Count);
            Check("never the baseline or the newest version", !sel.Contains(r33.Path) && !sel.Contains(r34.Path));
            Eq("all selectable", 6, DupFamilies.AllSelectable(fams).Count);
            sel.Clear();
            Eq("in this family only", 5, DupFamilies.SelectOlderInFamily(f, sel));
            Eq("the family box still means the duplicates only", TickState.None, DupFamilies.HeaderState(f, sel));

            // canonical and protected versions are never offered
            r3.Canonical = true;
            var fams2 = DupFamilies.Build(all, Duplicates.Find(all));
            Check("a canonical plain version is kept, not offered", fams2[0].Rows.First(r => r.E == r3).Kind == DupKind.None && fams2[0].Rows.First(r => r.E == r3).Why.Contains("canonical"));
            Eq("four older versions then", 4, fams2[0].OlderCount);
            r3.Canonical = false;
            var user = DupE("derived", "derived", Range(20000, 30), "hd", 3); user.HasSidecar = true; user.Source = "rover_1";   // a blueprint made from rover_1
            var all3 = new List<BpEntry>(all) { user };
            var fams3 = DupFamilies.Build(all3, Duplicates.Find(all3));
            var rover = fams3.First(x => x.Name == "rover");
            Check("the source of another blueprint is kept, not offered", rover.Rows.First(r => r.E == r1).Kind == DupKind.None && rover.Rows.First(r => r.E == r1).Why.Contains("source of"), rover.Rows.First(r => r.E == r1).Why);

            // the baseline is the family's newest: "newest (kept)"
            var a = DupE("A", "A", Range(1, 100), "ha", 30);
            var b = DupE("B", "A", Range(1, 100), "ha", 20);        // exact copy, older
            var fa = DupFamilies.Build(new[] { a, b }, Duplicates.Find(new[] { a, b }))[0];
            Eq("baseline that is the newest version", "newest (kept)", fa.Rows.First(r => r.Kind == DupKind.Baseline).Why);
            Eq("an exact copy is a duplicate, not an older version", 0, fa.OlderCount);
            Eq("family with nothing else: nothing older", 0, DupFamilies.AllOlder(new[] { fa }).Count);
        }
    }
}
