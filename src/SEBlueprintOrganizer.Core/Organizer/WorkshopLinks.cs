using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>How a recorded workshop link stands now.</summary>
    public enum WsLinkState
    {
        /// <summary>The PB still holds the code that was written or seen when it was linked, and that is the current Script.cs.</summary>
        Current,
        /// <summary>The PB holds the linked code, but the workshop Script.cs has changed since (Steam updated it): update available.</summary>
        ScriptUpdated,
        /// <summary>The PB's code changed after linking (edited in game, or another script put in).</summary>
        CodeChanged,
        /// <summary>The linked PB is no longer in the blueprint.</summary>
        PbMissing,
    }

    /// <summary>One recorded link (sidecar workshopLinks) resolved against the library index.</summary>
    public class LinkedPb
    {
        public BpEntry E;
        public WorkshopLink Link;
        /// <summary>PB number now (#N), or -1 when the PB is gone.</summary>
        public int Pb = -1;
        public BpPb PbInfo;
        public WsLinkState State;
        public string StateText
        {
            get
            {
                switch (State)
                {
                    case WsLinkState.Current: return "linked · up to date";
                    case WsLinkState.ScriptUpdated: return "linked · workshop script updated";
                    case WsLinkState.CodeChanged: return "linked · code changed";
                    default: return "linked · PB missing";
                }
            }
        }
    }

    /// <summary>
    /// v7: workshop script links recorded in the blueprint notes file (bpo-notes.json, "workshopLinks"). The links are the app's index for
    /// workshop scripts (no visible tag). Every change of the notes file is snapshotted to .history first (when a HistoryStore is passed).
    /// </summary>
    public static class WorkshopLinks
    {
        // ---------- identity ----------

        static string Norm(string s) { return (s ?? "").Trim(); }
        static bool Same(string a, string b) { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
        static bool Zero(string id) { id = Norm(id); return id.Length == 0 || id == "0"; }
        static string PosKey(string pos)
        {
            pos = Norm(pos);
            return pos.Length == 0 || pos == "0,0,0" ? "" : pos;
        }

        /// <summary>A link for PB #index of a loaded blueprint.</summary>
        public static WorkshopLink For(PbBlock b, string workshopId, string title, string how)
        {
            return new WorkshopLink
            {
                WorkshopId = workshopId, Title = title, How = how, LinkedAt = Sidecar.NowIso(),
                Hash = ScriptMatch.ExactHash(b.Program),
                EntityId = Zero(b.EntityId) ? null : b.EntityId.Trim(),
                Name = b.DisplayName, Pos = b.Position.Length == 0 ? null : b.Position,
                Projection = b.Projected ? b.Grid : null, Pb = b.Index,
            };
        }

        /// <summary>
        /// Finds the PB a link points at: by EntityId (when the link and exactly one PB have it), else by name + position + projection,
        /// else by name alone when unique, else by the stored #N when its name still matches. -1 when the PB is gone.
        /// </summary>
        public static int Resolve(WorkshopLink l, IList<PbBlock> pbs)
        {
            if (l == null || pbs == null) return -1;
            if (!Zero(l.EntityId))
            {
                var byId = Enumerable.Range(0, pbs.Count).Where(i => Same(pbs[i].EntityId, l.EntityId)).ToList();
                if (byId.Count == 1) return byId[0];
                if (byId.Count > 1)
                {
                    var both = byId.Where(i => Same(pbs[i].DisplayName, l.Name)).ToList();
                    if (both.Count == 1) return both[0];
                }
            }
            var all = Enumerable.Range(0, pbs.Count).ToList();
            var np = all.Where(i => Same(pbs[i].DisplayName, l.Name) && PosKey(pbs[i].Position) == PosKey(l.Pos) && Same(pbs[i].Projected ? pbs[i].Grid : null, l.Projection)).ToList();
            if (np.Count >= 1) return np.OrderBy(i => Math.Abs(i - l.Pb)).First();
            // name alone only when the PB moved (its position changed): a PB with the same name at another recorded position is another PB
            var n = all.Where(i => Same(pbs[i].DisplayName, l.Name) && Same(pbs[i].Projected ? pbs[i].Grid : null, l.Projection)).ToList();
            if (n.Count == 1 && (l.Pos == null || pbs[n[0]].Position.Length == 0)) return n[0];
            if (l.Pb >= 0 && l.Pb < pbs.Count && Same(pbs[l.Pb].DisplayName, l.Name)) return l.Pb;
            return -1;
        }

        /// <summary>Same as Resolve, on the cached index data (EntityId, name, position, projection per PB).</summary>
        public static int ResolveIndexed(WorkshopLink l, IList<BpPb> pbs)
        {
            if (l == null || pbs == null) return -1;
            if (!Zero(l.EntityId))
            {
                var byId = Enumerable.Range(0, pbs.Count).Where(i => Same(pbs[i].EntityId, l.EntityId)).ToList();
                if (byId.Count == 1) return byId[0];
                if (byId.Count > 1)
                {
                    var both = byId.Where(i => Same(pbs[i].Name, l.Name)).ToList();
                    if (both.Count == 1) return both[0];
                }
            }
            var all = Enumerable.Range(0, pbs.Count).ToList();
            var np = all.Where(i => Same(pbs[i].Name, l.Name) && PosKey(pbs[i].Pos) == PosKey(l.Pos) && Same(pbs[i].Projection, l.Projection)).ToList();
            if (np.Count >= 1) return np.OrderBy(i => Math.Abs(i - l.Pb)).First();
            var n = all.Where(i => Same(pbs[i].Name, l.Name) && Same(pbs[i].Projection, l.Projection)).ToList();
            if (n.Count == 1 && (l.Pos == null || string.IsNullOrEmpty(pbs[n[0]].Pos))) return n[0];
            if (l.Pb >= 0 && l.Pb < pbs.Count && Same(pbs[l.Pb].Name, l.Name)) return l.Pb;
            return -1;
        }

        // ---------- reading ----------

        /// <summary>True when the blueprint's notes file records a link to this workshop script (what the library filter uses).</summary>
        public static bool HasLink(BpEntry e, string workshopId)
        {
            return e != null && e.Sidecar != null && Of(e.Sidecar).Any(l => Same(l.WorkshopId, workshopId));
        }

        public static List<WorkshopLink> Of(Sidecar sc) { return sc == null || sc.WorkshopLinks == null ? new List<WorkshopLink>() : sc.WorkshopLinks; }

        /// <summary>Every recorded link of one workshop script in the library, resolved against the index.</summary>
        public static List<LinkedPb> Linked(IEnumerable<BpEntry> entries, string workshopId, string currentScriptHash)
        {
            var res = new List<LinkedPb>();
            foreach (var e in entries ?? new BpEntry[0])
            {
                if (e == null || e.Sidecar == null) continue;
                foreach (var l in Of(e.Sidecar).Where(x => Same(x.WorkshopId, workshopId)))
                {
                    var lp = new LinkedPb { E = e, Link = l };
                    var i = ResolveIndexed(l, e.Pbs);
                    lp.Pb = i;
                    if (i < 0) lp.State = WsLinkState.PbMissing;
                    else
                    {
                        lp.PbInfo = e.Pbs[i];
                        var now = lp.PbInfo.ProgHash;
                        if (!Same(now, l.Hash)) lp.State = WsLinkState.CodeChanged;
                        else if (currentScriptHash != null && !Same(now, currentScriptHash)) lp.State = WsLinkState.ScriptUpdated;
                        else lp.State = WsLinkState.Current;
                    }
                    res.Add(lp);
                }
            }
            return res.OrderBy(x => x.E.RelPath ?? x.E.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Pb).ToList();
        }

        /// <summary>Workshop id -> blueprints with at least one recorded link (for the count in the Scripts panel).</summary>
        public static Dictionary<string, int> Counts(IEnumerable<BpEntry> entries)
        {
            var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries ?? new BpEntry[0])
            {
                if (e == null || e.Sidecar == null) continue;
                foreach (var id in Of(e.Sidecar).Select(l => Norm(l.WorkshopId)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    int n; res.TryGetValue(id, out n); res[id] = n + 1;
                }
            }
            return res;
        }

        // ---------- writing (sidecar only) ----------

        public class LinkChange
        {
            public string Dir, Name, Status, Message;
            public int Added, Refreshed, Removed;
            /// <summary>Snapshot taken before the notes file was written (null when no HistoryStore was passed).</summary>
            public SnapshotInfo Snapshot;
            public bool Ok { get { return Status != "Failed"; } }
            public override string ToString() { return (Name ?? Path.GetFileName(Dir ?? "")) + ": " + Status + (string.IsNullOrEmpty(Message) ? "" : " - " + Message); }
        }

        /// <summary>
        /// Records links for the picked PBs (#N) of one blueprint in its sidecar, without touching bp.sbc. A PB already linked to this
        /// workshop script gets its hash, title and date refreshed; a PB linked to another workshop script is re-linked to this one.
        /// Creates the sidecar when there is none.
        /// </summary>
        public static LinkChange Link(string dir, string workshopId, string title, IList<int> picks, string how, bool dryRun = false, HistoryStore history = null)
        {
            return LinkMany(dir, new[] { new LinkItem { WorkshopId = workshopId, Title = title, Picks = picks } }, how, dryRun, history);
        }

        /// <summary>One workshop script and the PBs (#N) of a blueprint to record against it.</summary>
        public class LinkItem
        {
            public string WorkshopId, Title;
            public IList<int> Picks;
        }

        /// <summary>
        /// v9: records links to several workshop scripts in one blueprint with one sidecar write (and one snapshot). A PB that appears under
        /// two scripts is linked to the last one.
        /// </summary>
        public static LinkChange LinkMany(string dir, IList<LinkItem> items, string how, bool dryRun = false, HistoryStore history = null)
        {
            var r = new LinkChange { Dir = dir, Name = Path.GetFileName(dir.TrimEnd('\\', '/')) };
            BlueprintFile bp = null;
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) throw new InvalidDataException("notes file cannot be read: " + err);
                bool created = sc == null;
                if (created) sc = Sidecar.New(r.Name, null, null, null);
                if (sc.WorkshopLinks == null) sc.WorkshopLinks = new List<WorkshopLink>();
                bp = BlueprintFile.Load(dir);
                var notes = new List<string>();
                foreach (var item in items ?? new LinkItem[0])
                    foreach (var i in (item.Picks ?? new int[0]).Distinct().OrderBy(x => x))
                    {
                        if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("no PB #" + i + " (this blueprint has " + bp.Pbs.Count + " PBs)");
                        var b = bp.Pbs[i];
                        var nl = For(b, item.WorkshopId, item.Title, how);
                        // an existing link of this PB (to any workshop script)
                        var old = sc.WorkshopLinks.Where(l => Resolve(l, bp.Pbs) == i).ToList();
                        var same = old.FirstOrDefault(l => Same(l.WorkshopId, item.WorkshopId));
                        if (same != null && Same(same.Hash, nl.Hash) && Same(same.Title, nl.Title))
                        {
                            notes.Add("#" + i + " already linked");
                            continue;
                        }
                        foreach (var o in old) sc.WorkshopLinks.Remove(o);
                        sc.WorkshopLinks.Add(nl);
                        if (same != null) { r.Refreshed++; notes.Add("#" + i + " link refreshed"); }
                        else { r.Added++; notes.Add("#" + i + " '" + b.DisplayName + "' linked" + (old.Count > 0 ? " (was " + old[0].WorkshopId + ")" : "")); }
                    }
                bp.Release(); bp = null;
                if (r.Added + r.Refreshed == 0) { r.Status = "Unchanged"; r.Message = string.Join(", ", notes); return r; }
                if (dryRun) { r.Status = "Preview"; r.Message = "would record: " + string.Join(", ", notes); return r; }
                sc.WorkshopLinks = sc.WorkshopLinks.OrderBy(l => l.Pb).ToList();
                if (history != null) r.Snapshot = history.Snapshot(dir, "Before recording a workshop link");
                sc.Save(dir);
                r.Status = "Linked";
                r.Message = string.Join(", ", notes) + (created ? " (notes file created)" : "") + " in " + Sidecar.FileName;
                return r;
            }
            catch (Exception ex) { r.Status = "Failed"; r.Message = ex.Message; return r; }
            finally { if (bp != null) bp.Release(); }
        }

        /// <summary>Removes links of a workshop script from a blueprint's sidecar: the picked PBs (#N now), or all of them when picks is null.</summary>
        public static LinkChange Unlink(string dir, string workshopId, IList<int> picks, bool dryRun = false, HistoryStore history = null)
        {
            var r = new LinkChange { Dir = dir, Name = Path.GetFileName(dir.TrimEnd('\\', '/')) };
            BlueprintFile bp = null;
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) throw new InvalidDataException("notes file cannot be read: " + err);
                var links = Of(sc).Where(l => Same(l.WorkshopId, workshopId)).ToList();
                if (links.Count == 0) { r.Status = "Unchanged"; r.Message = "no link to workshop " + workshopId; return r; }
                List<WorkshopLink> remove;
                if (picks == null) remove = links;
                else
                {
                    bp = BlueprintFile.Load(dir);
                    // a link whose PB is gone is picked by its stored #N
                    remove = links.Where(l => { var i = Resolve(l, bp.Pbs); return picks.Contains(i >= 0 ? i : l.Pb); }).ToList();
                    bp.Release(); bp = null;
                }
                if (remove.Count == 0) { r.Status = "Unchanged"; r.Message = "the picked PBs are not linked to workshop " + workshopId; return r; }
                r.Removed = remove.Count;
                if (dryRun) { r.Status = "Preview"; r.Message = "would remove " + Plural.N(remove.Count, "link"); return r; }
                foreach (var l in remove) sc.WorkshopLinks.Remove(l);
                if (history != null) r.Snapshot = history.Snapshot(dir, "Before removing a workshop link");
                if (sc.WorkshopLinks.Count == 0) sc.WorkshopLinks = null;
                sc.Save(dir);
                r.Status = "Unlinked";
                r.Message = Plural.N(remove.Count, "link") + " to workshop " + workshopId + " removed from " + Sidecar.FileName;
                return r;
            }
            catch (Exception ex) { r.Status = "Failed"; r.Message = ex.Message; return r; }
            finally { if (bp != null) bp.Release(); }
        }
    }
}
