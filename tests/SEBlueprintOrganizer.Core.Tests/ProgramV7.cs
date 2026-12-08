using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v7: workshop script links recorded in the blueprint notes file (bpo-notes.json "workshopLinks"). All in %TEMP%\bpo-tests.</summary>
    static partial class Program
    {
        static string WsFake(string prefix, int parts, int v)
        {
            return FakeScript(prefix, i => i < parts, v);
        }

        static void WorkshopLinksTests()
        {
            var root = Path.Combine(Tmp, "wslinks");
            var h = Store(root);
            var local = h.LocalRoot;
            Func<string, string> X = t => System.Security.SecurityElement.Escape(t);
            Func<string, string, string> WithId = (pb, id) => pb.Replace("<Min ", "<EntityId>" + id + "</EntityId><Min ");
            var wsText = WsFake("Ws", 40, 1);
            var older = WsFake("Ws", 30, 3);

            // A: two PBs, entity ids; B: no entity ids; C: projected copy
            var a = WriteBp(Path.Combine(local, "Ships", "A"), Grid("A", "0", WithId(Pb("Sorter", 1, X(older)), "111"), WithId(Pb("Lights", 2, "void Main(){}"), "222")));
            var b = WriteBp(Path.Combine(local, "Ships", "B"), Grid("B", "0", Pb("Sorter", 4, X(older)), Pb("Sorter", 5, X(wsText))));
            var entries = new[] { a, b }.Select(d => { var e = BlueprintIndex.Parse(d); e.RelPath = LibraryScan.RelPath(local, d); return e; }).ToList();
            Check("index caches PB EntityId and position", entries[0].Pbs[0].EntityId == "111" && entries[0].Pbs[1].EntityId == "222" && entries[0].Pbs[1].Pos == "2,0,0" && entries[1].Pbs[0].EntityId == null, string.Join(",", entries[0].Pbs.Select(p => p.EntityId + "@" + p.Pos)));

            // ---- mark only (sidecar created, bp.sbc untouched)
            var sbcA = File.ReadAllBytes(Path.Combine(a, "bp.sbc"));
            var lc = WorkshopLinks.Link(a, "9001", "Test workshop", new[] { 0 }, "marked");
            Check("mark only: sidecar created with the link", lc.Status == "Linked" && lc.Added == 1 && Sidecar.Exists(a), lc.ToString());
            Check("mark only: bp.sbc unchanged", File.ReadAllBytes(Path.Combine(a, "bp.sbc")).SequenceEqual(sbcA));
            var json = File.ReadAllText(Sidecar.PathIn(a));
            Check("sidecar JSON holds workshopLinks with id, title, hash, date, entityId, name, pos", json.Contains("\"workshopLinks\"") && json.Contains("\"workshopId\": \"9001\"") && json.Contains("\"title\": \"Test workshop\"") &&
                json.Contains("\"hash\": \"" + ScriptMatch.ExactHash(older) + "\"") && json.Contains("\"linkedAt\"") && json.Contains("\"entityId\": \"111\"") && json.Contains("\"name\": \"Sorter\"") && json.Contains("\"pos\": \"1,0,0\"") && json.Contains("\"how\": \"marked\""), json);
            var sc = Sidecar.Load(a);
            Check("sidecar round trip", sc.WorkshopLinks != null && sc.WorkshopLinks.Count == 1 && sc.WorkshopLinks[0].Pb == 0);
            lc = WorkshopLinks.Link(a, "9001", "Test workshop", new[] { 0 }, "marked");
            Check("mark again: unchanged", lc.Status == "Unchanged", lc.ToString());
            lc = WorkshopLinks.Link(a, "9001", "Test workshop", new[] { 7 }, "marked");
            Check("missing PB number refused", lc.Status == "Failed" && lc.Message.Contains("#7"), lc.ToString());

            // existing sidecar fields kept
            sc = Sidecar.Load(a); sc.Family = "Fam A"; sc.AddTag("keep"); sc.Save(a);
            WorkshopLinks.Link(b, "9001", "Test workshop", new[] { 1 }, "marked");
            sc = Sidecar.Load(a);
            Check("existing sidecar fields kept", sc.Family == "Fam A" && sc.Tags.Contains("keep") && sc.WorkshopLinks.Count == 1);

            // ---- index + links
            BlueprintIndex.ReadSidecars(entries);
            var cur = ScriptMatch.ExactHash(wsText);
            var links = WorkshopLinks.Linked(entries, "9001", cur);
            Check("linked PBs resolved: A #0 and B #1 (same name as B #0, told apart by position)", links.Count == 2 && links.Any(l => l.E.Path == a && l.Pb == 0) && links.Any(l => l.E.Path == b && l.Pb == 1), string.Join("; ", links.Select(l => l.E.Name + "#" + l.Pb)));
            Check("state: A linked but code differs from Script.cs -> workshop script updated; B #1 same code -> up to date",
                links.First(l => l.E.Path == a).State == WsLinkState.ScriptUpdated && links.First(l => l.E.Path == b).State == WsLinkState.Current,
                string.Join("; ", links.Select(l => l.E.Name + " " + l.State)));
            var counts = WorkshopLinks.Counts(entries);
            Check("counts per workshop script: 2 blueprints", counts.ContainsKey("9001") && counts["9001"] == 2);

            // ---- Find grids shows linked
            var wsDir = Path.Combine(root, "ws", "9001"); Directory.CreateDirectory(wsDir);
            File.WriteAllText(Path.Combine(wsDir, "Script.cs"), wsText);
            var src = GridFinder.ForWorkshop(WorkshopScripts.Probe(wsDir)); src.Title = "Test workshop";
            var res = GridFinder.Find(entries, src, new List<Project>());
            var ma = res.Matches.FirstOrDefault(m => m.E.Path == a && m.Pb == 0);
            Check("Find grids: linked PB shown as linked (workshop script updated) and selected", ma != null && ma.Linked != null && ma.Linked.State == WsLinkState.ScriptUpdated && GridFinder.DefaultTick(ma, true), ma == null ? "missing" : ma.Linked == null ? "not linked" : ma.Linked.StateText);
            var mb = res.Matches.FirstOrDefault(m => m.E.Path == b && m.Pb == 1);
            Check("Find grids: linked and up to date, not selected", mb != null && mb.Linked != null && mb.Linked.State == WsLinkState.Current && !GridFinder.DefaultTick(mb, true));
            var mb0 = res.Matches.FirstOrDefault(m => m.E.Path == b && m.Pb == 0);
            Check("Find grids: unlinked candidate still found (older copy, likely)", mb0 != null && mb0.Linked == null && mb0.Match.IsLikely, mb0 == null ? "missing" : mb0.Match.Text);
            Check("summary counts linked", res.Summary.Contains("2 linked"), res.Summary);

            // ---- workshop update records the link (snapshot, B5 deleted)
            File.WriteAllText(Path.Combine(a, "bp.sbcB5"), "stale");
            var wr = WorkshopUpdate.Update(h, a, src, new[] { 0 }, "Fam A");
            sc = Sidecar.Load(a);
            Check("update: written, snapshot, B5 deleted", wr.Status == "Updated" && wr.Snapshot != null && !File.Exists(Path.Combine(a, "bp.sbcB5")), wr.ToString());
            Check("update: link hash refreshed to the written code, how=updated", sc.WorkshopLinks.Count == 1 && sc.WorkshopLinks[0].Hash == cur && sc.WorkshopLinks[0].How == "updated", sc.ToJson());
            Check("update: PB names unchanged", BlueprintNames(a).SequenceEqual(new[] { "Sorter", "Lights" }), string.Join(",", BlueprintNames(a)));

            // ---- code changed after linking
            var bp = BlueprintFile.Load(b);
            bp.Pbs[1].SetProgram(WsFake("Other", 40, 2));
            bp.Save(); bp.Release();
            var eb = BlueprintIndex.Parse(b); eb.RelPath = "Ships/B";
            BlueprintIndex.ReadSidecars(new[] { eb });
            links = WorkshopLinks.Linked(new[] { eb }, "9001", cur);
            Check("code changed after linking: still listed as linked, code changed", links.Count == 1 && links[0].State == WsLinkState.CodeChanged, string.Join(";", links.Select(l => l.State.ToString())));
            res = GridFinder.Find(new[] { eb }, src, new List<Project>());
            var mc = res.Matches.FirstOrDefault(m => m.Pb == 1);
            Check("Find grids: linked PB with changed code listed, not selected", mc != null && mc.Linked != null && mc.Linked.State == WsLinkState.CodeChanged && !GridFinder.DefaultTick(mc, true), mc == null ? "missing" : mc.Linked == null ? "not linked" : mc.Linked.StateText);

            // ---- identity: EntityId survives a rename; position fallback when no id
            bp = BlueprintFile.Load(a);
            bp.Pbs[0].SetCustomName("Renamed sorter");
            bp.Save(); bp.Release();
            var la = Sidecar.Load(a).WorkshopLinks[0];
            bp = BlueprintFile.Load(a);
            Check("EntityId finds the PB after a rename", WorkshopLinks.Resolve(la, bp.Pbs) == 0);
            bp.Release();
            var lb = Sidecar.Load(b).WorkshopLinks[0];
            bp = BlueprintFile.Load(b);
            Check("no EntityId: name + position finds B #1", WorkshopLinks.Resolve(lb, bp.Pbs) == 1, "got " + WorkshopLinks.Resolve(lb, bp.Pbs));
            bp.Release();

            // ---- PB removed
            bp = BlueprintFile.Load(b);
            bp.Pbs[1].El.ParentNode.RemoveChild(bp.Pbs[1].El);
            bp.Save(); bp.Release();
            eb = BlueprintIndex.Parse(b); eb.RelPath = "Ships/B";
            BlueprintIndex.ReadSidecars(new[] { eb });
            links = WorkshopLinks.Linked(new[] { eb }, "9001", cur);
            Check("linked PB removed from the blueprint: linked, PB missing", links.Count == 1 && links[0].State == WsLinkState.PbMissing, string.Join(";", links.Select(l => l.Pb + " " + l.State)));
            res = GridFinder.Find(new[] { eb }, src, new List<Project>());
            Check("Find grids lists the missing linked PB", res.Matches.Any(m => m.Linked != null && m.Linked.State == WsLinkState.PbMissing));

            // ---- unlink
            var sbcBefore = File.ReadAllBytes(Path.Combine(a, "bp.sbc"));
            var ul = WorkshopLinks.Unlink(a, "9001", new[] { 0 });
            sc = Sidecar.Load(a);
            Check("unlink: link removed, other sidecar fields kept, bp.sbc unchanged", ul.Status == "Unlinked" && (sc.WorkshopLinks == null || sc.WorkshopLinks.Count == 0) && sc.Family == "Fam A" && File.ReadAllBytes(Path.Combine(a, "bp.sbc")).SequenceEqual(sbcBefore), ul.ToString());
            ul = WorkshopLinks.Unlink(a, "9001", null);
            Check("unlink again: nothing to do", ul.Status == "Unchanged", ul.ToString());
        }

        static List<string> BlueprintNames(string dir)
        {
            var bp = BlueprintFile.Load(dir);
            try { return bp.Pbs.Select(p => p.DisplayName).ToList(); } finally { bp.Release(); }
        }
    }
}
