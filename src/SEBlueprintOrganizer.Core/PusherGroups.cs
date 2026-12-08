using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    public class ApplyResult
    {
        public SetupReport Before, After;
        public string Error, BackupDir, SidecarBackup;
        /// <summary>Snapshot in Blueprints\.history taken before the write (BackupDir is only the temporary working copy).</summary>
        public string SnapshotId;
        public bool DryRun;
        public List<string> Wrote = new List<string>();
        public bool Ok { get { return Error == null && After != null && After.Error == null && After.RequiredMissing == 0; } }
    }

    public partial class Pusher
    {
        /// <summary>After a verified push: create the blueprint's sidecar if it has none, and record what was pushed. Never fails the push.</summary>
        string RecordPushInSidecar(string dir, PreparedScript ps)
        {
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) { Log.Warn(err + " (left as it is; push not recorded)"); return ", sidecar unreadable"; }
                bool created = sc == null;
                if (created) sc = Sidecar.New(Path.GetFileName(dir.TrimEnd('\\', '/')), null, null, null);
                sc.RecordPush(ps.Def.Code, ps.Git);
                sc.Save(dir, null);
                return created ? ", sidecar created" : ", sidecar updated";
            }
            catch (Exception ex) { Log.Warn(Path.GetFileName(dir) + ": could not write " + Sidecar.FileName + ": " + ex.Message); return ", sidecar NOT written"; }
        }

        /// <summary>TEST-&lt;group&gt;-* blueprints, then each member's own TEST-&lt;code&gt;-* ones (a member blueprint can carry PBs of other members too).</summary>
        public List<string> GroupBlueprintDirs(GroupDef g, bool includeMembers = true)
        {
            var list = TestBlueprintDirs(g.CodeU);
            if (includeMembers)
                foreach (var m in S.Members(g))
                    foreach (var d in TestBlueprintDirs(m.Code))
                        if (!list.Contains(d, StringComparer.OrdinalIgnoreCase)) list.Add(d);
            return list;
        }

        /// <summary>
        /// Pushes every member of a group into each TEST-&lt;group&gt;-* blueprint (or o.Blueprint): each member goes to the PBs carrying its own tag.
        /// A member with no tagged PB is skipped (tag one with Apply setup, or push that member alone); a member already at this clean commit is reported Current.
        /// </summary>
        public List<PushResult> PushGroup(string groupCode, PushOptions o, IPushDecider d)
        {
            var g = S.FindGroup(groupCode);
            if (g == null) throw new ArgumentException("Unknown group '" + groupCode + "'");
            var missing = new List<string>();
            var members = S.Members(g, missing);
            foreach (var m in missing) Log.Warn(g.CodeU + ": member " + m + " is not an open project, skipped");
            var prepared = new List<PreparedScript>();
            var res = new List<PushResult>();
            foreach (var m in members)
            {
                try
                {
                    var ps = Prepare(m.Code, null);
                    if (ps.TooBig) Log.Warn(ps.Def.Code + ": script is " + ps.Chars.ToString("N0") + " chars, over the PB limit. Pushing anyway.");
                    prepared.Add(ps);
                }
                catch (Exception ex) { res.Add(Done(new PushResult { Blueprint = "(" + g.CodeU + ")", Code = m.Code, Status = PushStatus.Failed, Message = ex.Message }, o)); }
            }
            var dirs = o.Blueprint != null ? new List<string> { ResolveBlueprintDir(o.Blueprint) } : GroupBlueprintDirs(g);
            if (dirs.Count == 0) Log.Warn("No blueprints named " + S.TestPrefix + g.CodeU + "-* in " + BlueprintsDir);
            foreach (var dir in dirs) res.AddRange(PushGroupInto(dir, prepared, o, d));
            return res;
        }

        public List<PushResult> PushGroupInto(string dir, List<PreparedScript> prepared, PushOptions o, IPushDecider d, bool quietUntagged = false)
        {
            var res = new List<PushResult>();
            var name = Path.GetFileName(dir.TrimEnd('\\', '/'));
            BlueprintInfo info;
            try { info = BlueprintFile.ReadInfo(dir); }
            catch (Exception ex) { res.Add(Done(new PushResult { Blueprint = name, Status = PushStatus.Failed, Message = ex.Message }, o)); return res; }
            if (info.Error != null) { res.Add(Done(new PushResult { Blueprint = name, Status = PushStatus.Failed, Message = info.Error }, o)); return res; }
            foreach (var ps in prepared)
            {
                var tag = ps.Def.PbTag;
                var tagged = info.Pbs.Where(p => p.HasTag(tag)).ToList();
                if (tagged.Count == 0)
                {
                    if (quietUntagged) continue;
                    res.Add(Done(new PushResult { Blueprint = name, Code = ps.Def.Code, Status = PushStatus.Skipped, Message = "no PB tagged " + tag + " (tag one with Apply setup, or push " + ps.Def.Code + " to this blueprint alone)" }, o));
                    continue;
                }
                if (o.SkipCurrent && !ps.Git.Dirty && ps.Git.Ok && tagged.All(p => (p.FirstLine ?? "").TrimEnd() == ps.Stamp))
                {
                    res.Add(Done(new PushResult { Blueprint = name, Code = ps.Def.Code, Status = PushStatus.Current, Message = "already current (" + ps.Stamp.Substring(3) + " in " + string.Join(", ", tagged.Select(p => p.Name)) + ")", Blocks = tagged.Select(p => p.Name).ToList() }, o));
                    continue;
                }
                var mo = new PushOptions { Code = ps.Def.Code, Blueprint = dir, CustomData = o.CustomData, DryRun = o.DryRun, Unattended = o.Unattended, SkipCurrent = o.SkipCurrent };
                res.Add(PushOne(dir, ps, mo, new GroupDecider(d)));
            }
            return res;
        }

        /// <summary>In a group push every tagged PB gets its member's script; overwriting another script still asks.</summary>
        class GroupDecider : IPushDecider
        {
            readonly IPushDecider inner;
            public GroupDecider(IPushDecider d) { inner = d; }
            public List<PbBlock> PickUntagged(BlueprintFile bp, string tag) { return null; }
            public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string tag, List<PbBlock> tagged) { return tagged; }
            public bool ConfirmOverwrite(BlueprintFile bp, IList<PbBlock> others, string code) { return inner.ConfirmOverwrite(bp, others, code); }
        }

        // ---------------- sidecars ----------------

        public string SaveSidecar(string dir, Sidecar sc) { return sc.Save(dir, null); }

        /// <summary>Sets canonical on one blueprint and clears it on every other blueprint of the family that has a sidecar.</summary>
        public List<string> SetCanonical(BlueprintIndex index, string dir)
        {
            var changed = new List<string>();
            dir = ResolveBlueprintDir(dir);
            var me = index.Find(dir);
            string err;
            var sc = Sidecar.TryLoad(dir, out err);
            if (err != null) throw new InvalidDataException(err);
            if (sc == null) sc = Sidecar.New(Path.GetFileName(dir), me != null ? me.Family : null, null, null);
            var fam = sc.Family;
            if (!sc.Canonical) { sc.Canonical = true; SaveSidecar(dir, sc); changed.Add(Path.GetFileName(dir) + ": canonical"); }
            foreach (var e in index.Entries.Where(x => !string.Equals(x.Path, dir, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Family, fam, StringComparison.OrdinalIgnoreCase)))
            {
                var o = Sidecar.TryLoad(e.Path, out err);
                if (o == null || !o.Canonical) continue;
                o.Canonical = false; SaveSidecar(e.Path, o); changed.Add(e.Name + ": no longer canonical");
            }
            return changed;
        }

        /// <summary>Adds (or removes) a tag on every blueprint of a family, creating sidecars where needed.</summary>
        public int TagFamily(BlueprintIndex index, string family, string addTag, string removeTag)
        {
            int n = 0;
            foreach (var e in index.Entries.Where(x => string.Equals(x.Family, family, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string err;
                var sc = Sidecar.TryLoad(e.Path, out err);
                if (err != null) { Log.Warn(err); continue; }
                if (sc == null) sc = Sidecar.New(e.Name, e.Family, null, null);
                bool ch = false;
                if (!string.IsNullOrWhiteSpace(addTag)) ch |= sc.AddTag(addTag);
                if (!string.IsNullOrWhiteSpace(removeTag)) ch |= sc.RemoveTag(removeTag);
                if (ch || !Sidecar.Exists(e.Path)) { SaveSidecar(e.Path, sc); n++; }
            }
            return n;
        }

        /// <summary>Writes back a sidecar that went missing (for example after the game re-saved the blueprint) from the index, else the newest backup.</summary>
        public string RestoreSidecar(BlueprintIndex index, string dir, out string from)
        {
            dir = ResolveBlueprintDir(dir);
            from = null;
            if (Sidecar.Exists(dir)) throw new InvalidOperationException(Path.GetFileName(dir) + " already has a " + Sidecar.FileName);
            var e = index == null ? null : index.Find(dir);
            string json = null;
            if (e != null && !string.IsNullOrEmpty(e.SidecarJson)) { json = e.SidecarJson; from = "index (last seen " + new DateTime(e.SidecarTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") + ")"; }
            else
            {
                // newest snapshot of this blueprint that holds a sidecar, then the legacy _setest-backup copies (read only)
                var name = Path.GetFileName(dir);
                foreach (var s in History.List().Where(s => string.Equals(s.Blueprint, name, StringComparison.OrdinalIgnoreCase)).Take(10))
                {
                    string t = null;
                    try { t = History.ReadText(s, Sidecar.FileName); } catch (Exception ex) { Log.Warn("could not read " + s.Id + ": " + ex.Message); }
                    if (t != null) { json = t; from = "snapshot " + s.Id; break; }
                }
                if (json == null)
                {
                    var b = Sidecar.NewestBackup(BackupRoot, name);
                    if (b != null) { json = File.ReadAllText(b); from = b + " (legacy backup)"; }
                }
            }
            if (json == null) throw new FileNotFoundException("No earlier " + Sidecar.FileName + " for " + Path.GetFileName(dir) + " in the index, the snapshots in " + History.Root + " or the legacy " + BackupRoot);
            var sc = Sidecar.Parse(json);
            sc.Save(dir, null);
            Log.Info(Path.GetFileName(dir) + ": restored " + Sidecar.FileName + " from " + from);
            return Sidecar.PathIn(dir);
        }

        // ---------------- Apply setup ----------------

        /// <summary>
        /// Writes what Check setup planned: PB tags, Custom Data sections the scripts own, and the sidecar. Never creates blocks.
        /// One load, one backup, verify by re-checking; restores the backup if the write cannot be verified.
        /// </summary>
        public ApplyResult ApplySetup(string nameOrDir, SetupOptions o, bool dryRun)
        {
            var dir = ResolveBlueprintDir(nameOrDir);
            var ar = new ApplyResult { DryRun = dryRun };
            ar.Before = SetupChecker.Check(S, dir, o);
            if (ar.Before.Error != null) { ar.Error = ar.Before.Error; return ar; }
            if (dryRun || !ar.Before.HasWrites) { ar.After = ar.Before; return ar; }
            var plan = ar.Before;
            var sbc = Path.Combine(dir, "bp.sbc");
            lock (PushLock)
            {
                if (plan.WritesSbc)
                {
                    BlueprintFile bp = null;
                    bool written = false;
                    try
                    {
                        bp = BlueprintFile.Load(dir);
                        SnapshotTrigger = "Before Apply recipe" + (plan.SetupName != null ? " (" + plan.SetupName + ")" : "");
                        ar.BackupDir = Backup(bp);
                        ar.SnapshotId = LastSnapshot == null ? null : LastSnapshot.Id;
                        foreach (var t in plan.Tags)
                        {
                            if (t.PbIndex < 0 || t.PbIndex >= bp.Pbs.Count) throw new InvalidDataException("PB #" + t.PbIndex + " is not in " + bp.Name + " any more");
                            var pb = bp.Pbs[t.PbIndex];
                            if (pb.HasTag(t.Tag)) continue;
                            var old = pb.DisplayName;
                            var nn = pb.AppendTag(t.Tag);
                            ar.Wrote.Add("renamed '" + old + "' to '" + nn + "'");
                        }
                        foreach (var cd in plan.CustomData)
                        {
                            List<XmlElement> els;
                            if (cd.PbIndex >= 0) els = new List<XmlElement> { bp.Pbs[cd.PbIndex].El };
                            else els = bp.AllBlocks().Where(b => { var cn = BlueprintFile.ChildEl(b, "CustomName"); return cn != null && string.Equals(cn.InnerText.Trim(), (cd.BlockName ?? "").Trim(), StringComparison.OrdinalIgnoreCase); }).ToList();
                            foreach (var el in els)
                            {
                                IniSections.MergeResult mr;
                                var cur = BlueprintFile.GetCustomData(el) ?? "";
                                var nt = IniSections.Merge(cur, cd.Section, cd.Body, o != null && o.ReplaceCustomData, out mr);
                                if (mr == IniSections.MergeResult.Unchanged) continue;
                                BlueprintFile.SetCustomData(el, nt);
                                ar.Wrote.Add(BlueprintFile.BlockLabel(el) + ": [" + cd.Section + "] " + (mr == IniSections.MergeResult.Added ? "added" : mr == IniSections.MergeResult.KeysAdded ? "missing keys added" : "replaced"));
                            }
                        }
                        if (plan.BlockTags.Count > 0)
                        {
                            // tags for existing non-PB blocks (also blocks inside projector projections): the block is found by its position
                            // in document order and double-checked by type and name; the name gets " TAG" appended, the Custom Data gets the
                            // tag as a new last line. Nothing else in either is touched, and a tag already there is left alone.
                            var all = bp.AllBlocks().ToList();
                            var touched = new HashSet<int>();
                            foreach (var t in plan.BlockTags)
                            {
                                if (t.Ordinal < 0 || t.Ordinal >= all.Count) throw new InvalidDataException("block " + t.Label + " is not in " + bp.Name + " any more");
                                var el = all[t.Ordinal];
                                var cn = BlueprintFile.ChildEl(el, "CustomName");
                                var curName = cn == null ? "" : cn.InnerText;
                                if (!touched.Contains(t.Ordinal) && (BlueprintScan.ShortType(el.GetAttribute("type", BlueprintFile.XsiNs) ?? "") != t.BlockType || !string.Equals(curName, t.BlockName ?? "", StringComparison.Ordinal)))
                                    throw new InvalidDataException("block " + t.Label + " changed since the check; run check setup again");
                                touched.Add(t.Ordinal);
                                if (t.WriteName)
                                {
                                    if (cn == null || curName.Length == 0) throw new InvalidDataException(t.Label + " has no custom name to add " + t.Tag + " to");
                                    if (curName.IndexOf(t.Tag, StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        cn.InnerText = curName + " " + t.Tag;
                                        ar.Wrote.Add("renamed '" + curName + "' to '" + cn.InnerText + "'" + (t.Label.Contains("Projector \"") ? " (inside a projection)" : ""));
                                    }
                                }
                                if (t.WriteCd)
                                {
                                    var cur = BlueprintFile.GetCustomData(el) ?? "";
                                    if (!CdTags.Has(cur, t.Tag, t.Match))
                                    {
                                        BlueprintFile.SetCustomData(el, CdTags.AppendLine(cur, t.Tag));
                                        ar.Wrote.Add(BlueprintFile.BlockLabel(el) + ": added the line " + t.Tag + " to its Custom Data" + (t.Label.Contains("Projector \"") ? " (inside a projection)" : ""));
                                    }
                                }
                            }
                        }
                        written = true;
                        bp.Save();
                        if (File.Exists(bp.B5Path)) { File.Delete(bp.B5Path); ar.Wrote.Add("bp.sbcB5 deleted (the game rebuilds it)"); }
                    }
                    catch (Exception ex)
                    {
                        ar.Error = ex.Message;
                        if (written && ar.BackupDir != null) RestoreSbc(ar, sbc);
                        return ar;
                    }
                    finally { if (bp != null) bp.Release(); Mem.Release(); }
                }
                // sidecar (re-read: the planned one was made before the write)
                try
                {
                    string err;
                    var cur = Sidecar.TryLoad(dir, out err);
                    var after = plan.SidecarAfter;
                    if (cur != null && after != null) { after.LastPushed = cur.LastPushed; }
                    if (after != null && (cur == null || cur.ToJson() != after.ToJson()))
                    {
                        ar.SidecarBackup = SaveSidecar(dir, after);
                        ar.Wrote.Add(Sidecar.FileName + (cur == null ? " created" : " updated") + " (scripts " + string.Join(", ", after.Scripts) + (after.Tags.Count > 0 ? "; tags " + string.Join(", ", after.Tags) : "") + ")");
                    }
                }
                catch (Exception ex) { ar.Wrote.Add(Sidecar.FileName + " NOT written: " + ex.Message); }
            }
            ar.After = SetupChecker.Check(S, dir, o);
            if (ar.After.Error != null) { ar.Error = "re-check failed: " + ar.After.Error; if (plan.WritesSbc && ar.BackupDir != null) RestoreSbc(ar, sbc); return ar; }
            var healed = ar.Before.Items.Where(i => i.Kind == CheckKind.Block && i.Fixable).Select(i => i.What).ToList();
            var stillOpen = ar.After.Items.Where(i => i.Kind == CheckKind.Block && !i.Ok && healed.Contains(i.What)).Select(i => i.What).ToList();
            if (plan.WritesSbc && (ar.After.BlockTags.Count > 0 || stillOpen.Count > 0))
            {
                ar.Error = "verify failed: " + (stillOpen.Count > 0 ? string.Join(", ", stillOpen) : string.Join(", ", ar.After.BlockTags.Select(c => c.Tag + " in " + c.Label))) + " still not satisfied after the write";
                RestoreSbc(ar, sbc);
                return ar;
            }
            var notWritten = ar.After.CustomData.Where(c => c.Result == IniSections.MergeResult.Added).ToList();
            if (plan.WritesSbc && notWritten.Count > 0)
            {
                ar.Error = "verify failed: " + string.Join(", ", notWritten.Select(c => "[" + c.Section + "] in " + c.Label)) + " still missing after the write";
                RestoreSbc(ar, sbc);
            }
            Log.Info(plan.Blueprint + ": apply setup " + (plan.SetupName ?? "") + ": " + (ar.Wrote.Count == 0 ? "nothing to write" : string.Join("; ", ar.Wrote)) + (ar.BackupDir != null ? " (backup " + ar.BackupDir + ")" : ""));
            return ar;
        }

        static void RestoreSbc(ApplyResult ar, string sbc)
        {
            try
            {
                File.Copy(Path.Combine(ar.BackupDir, "bp.sbc"), sbc, true);
                var b5 = Path.Combine(ar.BackupDir, "bp.sbcB5");
                if (File.Exists(b5)) File.Copy(b5, sbc + "B5", true);
                ar.Error += " (restored from backup " + ar.BackupDir + ")";
            }
            catch (Exception rex) { ar.Error += " (RESTORE FAILED: " + rex.Message + "; backup is in " + ar.BackupDir + ")"; }
        }
    }
}
