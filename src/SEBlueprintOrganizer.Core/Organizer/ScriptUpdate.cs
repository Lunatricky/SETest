using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>INI defaults for a script from its optional recipe.json: every setup's customData items for its own sections, combined.</summary>
    public class RecipeDefaults
    {
        public class Item
        {
            public string Section, BlockName, Body;
            public List<KeyValuePair<string, string>> Pairs = new List<KeyValuePair<string, string>>();
        }

        public Project Project;
        public string RecipePath;
        /// <summary>False when the project has no recipe.json: recipe steps are skipped, not errors.</summary>
        public bool HasRecipe;
        public string Error;
        public List<string> SetupNames = new List<string>();
        public List<Item> Items = new List<Item>();
        public List<string> Problems = new List<string>();

        public static RecipeDefaults For(Project p)
        {
            var d = new RecipeDefaults { Project = p, RecipePath = Recipes.PathFor(p) };
            if (!File.Exists(d.RecipePath)) return d;
            d.HasRecipe = true;
            Recipe r;
            try { r = Recipe.Load(d.RecipePath); }
            catch (Exception ex) { d.Error = d.RecipePath + ": " + ex.Message; return d; }
            d.SetupNames = r.Setups.Keys.ToList();
            // Minimal first, then Full, then the named setups: the first value seen for a key wins (they should agree anyway)
            var order = r.Setups.OrderBy(kv => string.Equals(kv.Key, "Minimal", StringComparison.OrdinalIgnoreCase) ? 0 : string.Equals(kv.Key, "Full", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
            foreach (var kv in order)
                foreach (var cd in kv.Value.CustomData ?? new List<RecipeCustomData>())
                {
                    if (string.IsNullOrWhiteSpace(cd.Section)) continue;
                    if (!string.IsNullOrWhiteSpace(cd.Code) && !string.Equals(cd.Code.Trim(), p.Code, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!p.Owns(cd.Section)) { var msg = p.Code + " does not own [" + cd.Section.Trim() + "]; not written"; if (!d.Problems.Contains(msg)) d.Problems.Add(msg); continue; }
                    var key = (cd.BlockName ?? "").Trim();
                    var it = d.Items.FirstOrDefault(x => string.Equals(x.Section, cd.Section.Trim(), StringComparison.OrdinalIgnoreCase) && string.Equals(x.BlockName ?? "", key, StringComparison.OrdinalIgnoreCase));
                    if (it == null) { it = new Item { Section = cd.Section.Trim(), BlockName = key.Length == 0 ? null : key }; d.Items.Add(it); }
                    foreach (var pr in IniSections.BodyPairs(cd.Text))
                        if (!it.Pairs.Any(x => string.Equals(x.Key, pr.Key, StringComparison.OrdinalIgnoreCase))) it.Pairs.Add(pr);
                }
            foreach (var it in d.Items) it.Body = string.Join("\n", it.Pairs.Select(x => x.Key + "=" + x.Value));
            return d;
        }
    }

    public class UpdateOptions
    {
        /// <summary>Project codes to update; null = every open project the blueprint carries.</summary>
        public List<string> Codes;
        /// <summary>Remove the script's own sections first, so they are rewritten from the INI defaults (open decision: reset toggle).</summary>
        public bool ResetOwnSections;
        /// <summary>Empty the Custom Data of every block first (explicit opt-in).</summary>
        public bool WipeAll;
        /// <summary>Overwrite a PB holding another script's stamp.</summary>
        public bool Force;
        /// <summary>Plan only: nothing is written.</summary>
        public bool DryRun;
        /// <summary>Use these files instead of the MDK deploy output (code -> script.cs), for tests.</summary>
        public Dictionary<string, string> ScriptPaths;
        /// <summary>Find grids: PBs (by #N) to tag for a code before the update, in the same pass and snapshot. The name is reset to the
        /// default block name plus the tag, like Assign script. Picked PBs may hold an older or unstamped copy of the script.</summary>
        public Dictionary<string, List<int>> TagPicks;
        /// <summary>A picked PB that carries another open project's tag gets this project's tag instead (the user confirmed).</summary>
        public bool ReplaceOtherTags;

        public UpdateOptions Copy() { return (UpdateOptions)MemberwiseClone(); }
    }

    public class CdMergeRow
    {
        public string Code, Section, Block, Key, Current, Default, Result;
        public bool Fill, Fresh;
    }

    public class CodeUpdate
    {
        public string Code, Name, Status, Message, Stamp;
        public List<string> Blocks = new List<string>();
        public bool RecipeSkipped;
        /// <summary>PBs tagged in this update (Find grids).</summary>
        public int Tagged;
        public string RecipeNote;
        public int OwnedKeys, MissingKeys;
        public List<string> FreshSections = new List<string>();
        public bool Ok { get { return Status == "Updated" || Status == "Preview"; } }
        public string CdSummary { get { return RecipeSkipped ? "no recipe.json: INI defaults skipped" : MissingKeys == 0 ? (OwnedKeys == 0 ? "no owned keys in recipe" : "owned keys complete") : OwnedKeys + " owned keys, " + MissingKeys + " missing"; } }
    }

    public class GridUpdateResult
    {
        public string Dir, Name, RelPath;
        /// <summary>Updated | Preview | Skipped | Failed</summary>
        public string Status;
        public string Message;
        public SnapshotInfo Snapshot;
        public bool Restored;
        public List<CodeUpdate> Codes = new List<CodeUpdate>();
        public List<CdMergeRow> Merge = new List<CdMergeRow>();
        public bool Ok { get { return Status == "Updated" || Status == "Preview" || Status == "Linked" || Status == "Unlinked" || Status == "Unchanged"; } }
        public override string ToString() { return (RelPath ?? Name) + ": " + Status + (string.IsNullOrEmpty(Message) ? "" : " - " + Message); }
    }

    /// <summary>
    /// Update scripts: pushes the current local builds into each script's tagged programmable blocks. Per blueprint: save the scripts' own
    /// Custom Data sections, snapshot to .history, write the scripts, merge the owned Custom Data (only missing keys get the INI default,
    /// existing player values and key order stay), check by reading the file back, restore from the snapshot if a check fails.
    /// Every blueprint is independent (bulk update = one call per grid).
    /// </summary>
    public class ScriptUpdater
    {
        /// <summary>One write at a time to any blueprint (Update scripts, tagging, projection cleaner, thumbnails).</summary>
        internal static readonly object WriteLock = new object();
        public readonly AppSettings S;
        public readonly HistoryStore History;
        readonly Pusher _pusher;
        /// <summary>Family name for the snapshot of a blueprint folder (the window passes the index's family).</summary>
        public Func<string, string> FamilyOf;

        public ScriptUpdater(AppSettings s, HistoryStore history)
        {
            S = s; History = history; _pusher = new Pusher(s) { History = history };
        }

        /// <summary>Update every blueprint in turn. codesFor (optional) gives the scripts to update on each one (null = the options' codes);
        /// all scripts of one blueprint are written in one pass with one snapshot.</summary>
        public List<GridUpdateResult> UpdateAll(IEnumerable<string> dirs, UpdateOptions o, Action<GridUpdateResult> progress = null, Func<string, List<string>> codesFor = null)
        {
            var res = new List<GridUpdateResult>();
            foreach (var d in dirs)
            {
                GridUpdateResult r;
                try
                {
                    var oo = o;
                    var cf = codesFor == null ? null : codesFor(d);
                    if (cf != null) { oo = o.Copy(); oo.Codes = cf; }
                    r = Update(d, oo);
                }
                catch (Exception ex) { r = new GridUpdateResult { Dir = d, Name = Path.GetFileName(d), Status = "Failed", Message = ex.Message }; }
                res.Add(r);
                if (progress != null) progress(r);
            }
            return res;
        }

        public GridUpdateResult Preview(string dir, UpdateOptions o)
        {
            var p = o.Copy(); p.DryRun = true;
            return Update(dir, p);
        }

        class Plan
        {
            public Project P;
            public PreparedScript Ps;
            public List<PbBlock> Targets;
            public RecipeDefaults Defaults;
            public CodeUpdate Result;
        }

        static string RelOf(AppSettings s, string dir) { return LibraryScan.RelPath(AppSettings.Expand(s.BlueprintsDir), dir); }

        public GridUpdateResult Update(string dir, UpdateOptions o)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var r = new GridUpdateResult { Dir = dir, Name = Path.GetFileName(dir), RelPath = RelOf(S, dir) };
            lock (WriteLock)
            {
                BlueprintFile bp = null, chk = null;
                byte[] original = null;
                bool written = false;
                try
                {
                    bp = BlueprintFile.Load(dir);
                    original = bp.OriginalBytes;
                    // ---- Find grids: tag the picked PBs first (same DOM, same snapshot)
                    var pickedByCode = TagPicked(bp, o, r);
                    var codes = o.Codes != null ? o.Codes.Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList() : CarriedCodes(bp, dir);
                    if (o.Codes == null) foreach (var c in pickedByCode.Keys) if (!codes.Contains(c)) codes.Add(c);
                    if (codes.Count == 0) { r.Status = "Skipped"; r.Message = "no open project's tag or stamp in this blueprint"; return Done(r); }

                    // ---- plan every script
                    var plans = new List<Plan>();
                    foreach (var code in codes)
                    {
                        var cu = new CodeUpdate { Code = code };
                        r.Codes.Add(cu);
                        var p = S.Find(code);
                        if (p == null) { cu.Status = "Skipped"; cu.Message = code + " is not an open project"; continue; }
                        cu.Name = p.Name;
                        PreparedScript ps;
                        try { string sp = null; if (o.ScriptPaths != null) o.ScriptPaths.TryGetValue(code, out sp); ps = _pusher.Prepare(code, sp); }
                        catch (Exception ex) { cu.Status = "Failed"; cu.Message = ex.Message; continue; }
                        cu.Stamp = ps.Git.Sha;
                        var tagged = bp.Pbs.Where(b => b.HasTag(p.PbTag)).ToList();
                        if (tagged.Count == 0) { cu.Status = "Skipped"; cu.Message = "no PB tagged " + p.PbTag; continue; }
                        var targets = Pusher.WithProjectedCopies(bp, tagged, tagged);
                        targets = targets.GroupBy(t => t.Index).Select(g => g.First()).OrderBy(t => t.Index).ToList();
                        List<int> picked;
                        if (!pickedByCode.TryGetValue(code, out picked)) picked = new List<int>();
                        // a PB the user picked in Find grids may hold another stamp (an old fork): picking it is the confirmation
                        var conflicts = targets.Where(t => t.StampCode != null && t.StampCode != code && !picked.Contains(t.Index)).ToList();
                        if (conflicts.Count > 0 && !o.Force) { cu.Status = "Skipped"; cu.Message = string.Join(", ", conflicts.Select(t => "'" + t.DisplayName + "' holds a " + t.StampCode + " script")) + " (use force to overwrite)"; continue; }
                        cu.Blocks = targets.Select(t => t.DisplayName + (t.Projected ? " (in " + t.Grid + ")" : "")).ToList();
                        if (picked.Count > 0) cu.Tagged = picked.Count;
                        var defs = RecipeDefaults.For(p);
                        if (!defs.HasRecipe) { cu.RecipeSkipped = true; cu.RecipeNote = "no recipe.json: recipe steps and INI defaults skipped (not an error)"; }
                        else if (defs.Error != null) { cu.RecipeSkipped = true; cu.RecipeNote = "recipe.json unreadable: " + defs.Error; }
                        plans.Add(new Plan { P = p, Ps = ps, Targets = targets, Defaults = defs, Result = cu });
                    }
                    if (plans.Count == 0) { r.Status = r.Codes.Any(c => c.Status == "Failed") ? "Failed" : "Skipped"; r.Message = string.Join("; ", r.Codes.Select(c => c.Code + ": " + c.Message)); return Done(r); }

                    // ---- Custom Data plan (preview rows) on the text as it is now
                    foreach (var pl in plans) PlanMerge(bp, pl, o, r.Merge);
                    foreach (var pl in plans)
                    {
                        var rows = r.Merge.Where(m => m.Code == pl.P.Code).ToList();
                        pl.Result.OwnedKeys = rows.Count; pl.Result.MissingKeys = rows.Count(m => m.Fill);
                    }
                    if (o.DryRun)
                    {
                        foreach (var pl in plans) { pl.Result.Status = "Preview"; pl.Result.Message = "would push " + pl.Ps.Stamp.Substring(3) + " to " + string.Join(", ", pl.Result.Blocks) + (pl.Result.Tagged > 0 ? " (tagging " + Plural.N(pl.Result.Tagged, "PB") + " first)" : ""); }
                        r.Status = "Preview"; r.Message = Plural.N(plans.Count, "script") + " would be pushed";
                        return r;
                    }

                    // ---- save owned sections, snapshot
                    var all = bp.AllBlocks().ToList();
                    var saved = new List<SavedSection>();
                    for (int i = 0; i < all.Count; i++)
                    {
                        var text = BlueprintFile.GetCustomData(all[i]) ?? "";
                        if (text.Length == 0) continue;
                        foreach (var sec in IniSections.SectionNames(text))
                            if (plans.Any(pl => pl.P.Owns(sec)))
                                saved.Add(new SavedSection { Block = BlueprintFile.BlockLabel(all[i]), Ordinal = i, Section = sec, Text = SectionText(text, sec) });
                    }
                    r.Snapshot = History.Snapshot(dir, "Before Update scripts (" + string.Join(", ", plans.Select(x => x.P.Code)) + ")", FamilyOf != null ? FamilyOf(dir) : null, saved);

                    // ---- write
                    var before = all.Select(b => BlueprintFile.GetCustomData(b) ?? "").ToList();
                    if (o.WipeAll)
                        foreach (var b in all) if (BlueprintFile.ClearCustomData(b)) Log.Warn(bp.Name + ": wiped all Custom Data of '" + BlueprintFile.BlockLabel(b) + "'");
                    if (o.ResetOwnSections)
                        foreach (var pl in plans)
                            foreach (var b in all)
                            {
                                if (pl.P.OwnsWholePb && pl.Targets.Any(t => t.El == b)) BlueprintFile.ClearCustomData(b);
                                else if (pl.P.Sections.Count > 0) BlueprintFile.RemoveCustomDataSections(b, pl.P.Sections);
                            }
                    foreach (var pl in plans)
                    {
                        foreach (var t in pl.Targets) t.SetProgram(pl.Ps.Text);
                        if (pl.Result.RecipeSkipped) continue;
                        foreach (var it in pl.Defaults.Items)
                            foreach (var el in TargetsFor(bp, all, pl, it))
                            {
                                int ord = all.IndexOf(el);
                                var cur = BlueprintFile.GetCustomData(el) ?? "";
                                bool freshBefore = IniSections.KeysOf(ord >= 0 ? before[ord] : cur, it.Section) == null;
                                IniSections.MergeResult mr;
                                var nt = IniSections.Merge(cur, it.Section, it.Body, false, out mr);
                                if (mr != IniSections.MergeResult.Unchanged) BlueprintFile.SetCustomData(el, nt);
                                if ((freshBefore || o.ResetOwnSections || o.WipeAll) && !pl.Result.FreshSections.Contains(it.Section, StringComparer.OrdinalIgnoreCase)) pl.Result.FreshSections.Add(it.Section);
                            }
                    }
                    written = true;
                    bp.Save();
                    var b5 = bp.B5Path;
                    bool hadB5 = File.Exists(b5);
                    if (hadB5) File.Delete(b5);
                    var checks = plans.Select(pl => new { pl, idx = pl.Targets.Select(t => t.Index).ToList() }).ToList();
                    bp.Release(); bp = null; Mem.Release();

                    // ---- post-push checks (read back)
                    chk = BlueprintFile.Load(dir);
                    var chkAll = chk.AllBlocks().ToList();
                    foreach (var c in checks)
                    {
                        foreach (var i in c.idx)
                        {
                            var pb = chk.Pbs[i];
                            if (pb.Program != c.pl.Ps.Text) throw new InvalidDataException("check failed: script read back from '" + pb.DisplayName + "' differs from what was written");
                            if (!pb.HasTag(c.pl.P.PbTag)) throw new InvalidDataException("check failed: '" + pb.DisplayName + "' has no " + c.pl.P.PbTag + " tag after the update");
                        }
                        if (c.pl.Result.RecipeSkipped) continue;
                        foreach (var it in c.pl.Defaults.Items)
                            foreach (var el in TargetsFor(chk, chkAll, c.pl, it, c.idx))
                            {
                                var pairs = IniSections.Pairs(BlueprintFile.GetCustomData(el) ?? "", it.Section);
                                var label = BlueprintFile.BlockLabel(el);
                                if (pairs == null) throw new InvalidDataException("check failed: [" + it.Section + "] missing in '" + label + "' after the update");
                                foreach (var kv in it.Pairs)
                                {
                                    var have = pairs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                                    if (have.Key == null) throw new InvalidDataException("check failed: [" + it.Section + "] " + kv.Key + " missing in '" + label + "'");
                                    // INI defaults are only checked on a fresh install; existing player values win
                                    if (c.pl.Result.FreshSections.Contains(it.Section, StringComparer.OrdinalIgnoreCase) && have.Value != kv.Value)
                                        throw new InvalidDataException("check failed: fresh install of [" + it.Section + "] in '" + label + "' has " + kv.Key + "=" + have.Value + ", default is " + kv.Value);
                                }
                            }
                    }
                    if (File.Exists(b5)) throw new IOException("check failed: bp.sbcB5 still exists");
                    chk.Release(); chk = null; Mem.Release();

                    // ---- sidecar
                    string scNote = RecordInSidecar(dir, plans);
                    foreach (var pl in plans)
                    {
                        pl.Result.Status = "Updated";
                        pl.Result.Message = "pushed " + pl.Ps.Stamp.Substring(3) + " to " + string.Join(", ", pl.Result.Blocks) + (pl.Result.Tagged > 0 ? " (" + Plural.N(pl.Result.Tagged, "PB") + " tagged)" : "") + (pl.Result.RecipeSkipped ? "; " + pl.Result.RecipeNote : pl.Result.MissingKeys > 0 ? "; " + Plural.N(pl.Result.MissingKeys, "missing key") + " filled" : "");
                    }
                    var skipped = r.Codes.Where(c => c.Status == "Skipped" || c.Status == "Failed").ToList();
                    r.Status = "Updated";
                    r.Message = string.Join(", ", plans.Select(x => x.P.Code)) + " updated (snapshot " + r.Snapshot.ArchiveName + (hadB5 ? ", bp.sbcB5 deleted" : "") + scNote + ")" + (skipped.Count > 0 ? "; " + string.Join("; ", skipped.Select(c => c.Code + " " + c.Status.ToLowerInvariant() + ": " + c.Message)) : "");
                    return Done(r);
                }
                catch (Exception ex)
                {
                    r.Status = "Failed"; r.Message = ex.Message;
                    if (bp != null) { bp.Release(); bp = null; }
                    if (chk != null) { chk.Release(); chk = null; }
                    Mem.Release();
                    if (written)
                    {
                        try
                        {
                            if (r.Snapshot != null) { History.Restore(r.Snapshot, dir, false); r.Message += " (restored from snapshot " + r.Snapshot.ArchiveName + ")"; }
                            else { File.WriteAllBytes(Path.Combine(dir, "bp.sbc"), original); r.Message += " (bp.sbc restored)"; }
                            r.Restored = true;
                        }
                        catch (Exception rex) { r.Message += " (RESTORE FAILED: " + rex.Message + (r.Snapshot != null ? "; snapshot " + r.Snapshot.ArchivePath : "") + ")"; }
                    }
                    foreach (var c in r.Codes.Where(c => c.Status == null)) { c.Status = "Failed"; c.Message = ex.Message; }
                    return Done(r);
                }
                finally
                {
                    if (bp != null) bp.Release();
                    if (chk != null) chk.Release();
                }
            }
        }

        /// <summary>Renames the TagPicks PBs to their default name + the project's tag. Returns code -> picked PB numbers. Throws when a
        /// picked PB carries another open project's tag and ReplaceOtherTags is off (nothing is written then).</summary>
        Dictionary<string, List<int>> TagPicked(BlueprintFile bp, UpdateOptions o, GridUpdateResult r)
        {
            var res = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            if (o.TagPicks == null) return res;
            foreach (var kv in o.TagPicks)
            {
                var p = S.Find(kv.Key);
                if (p == null) throw new ArgumentException(kv.Key + " is not an open project");
                var list = new List<int>();
                foreach (var i in kv.Value.Distinct().OrderBy(x => x))
                {
                    if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("no PB #" + i + " (this blueprint has " + bp.Pbs.Count + " PBs)");
                    var b = bp.Pbs[i];
                    var other = S.Projects.Where(x => x.Code != p.Code && b.HasTag(x.PbTag)).Select(x => x.Code).ToList();
                    if (other.Count > 0 && !o.ReplaceOtherTags) throw new InvalidOperationException("PB #" + i + " '" + b.DisplayName + "' carries " + string.Join(", ", other) + " (confirm the replacement)");
                    var nn = PbTagging.TaggedName(b, p.PbTag);
                    if (b.DisplayName != nn && !(other.Count == 0 && b.HasTag(p.PbTag))) b.SetCustomName(nn);
                    list.Add(i);
                }
                if (list.Count > 0) res[p.Code] = list;
            }
            return res;
        }

        List<string> CarriedCodes(BlueprintFile bp, string dir)
        {
            var codes = new List<string>();
            foreach (var p in S.Projects)
                if (bp.Pbs.Any(b => b.HasTag(p.PbTag))) codes.Add(p.Code);
            return codes;
        }

        static IEnumerable<XmlElement> TargetsFor(BlueprintFile bp, List<XmlElement> all, Plan pl, RecipeDefaults.Item it, List<int> pbIdx = null)
        {
            if (!string.IsNullOrWhiteSpace(it.BlockName))
                return all.Where(b => { var cn = BlueprintFile.ChildEl(b, "CustomName"); return cn != null && string.Equals(cn.InnerText.Trim(), it.BlockName, StringComparison.OrdinalIgnoreCase); }).ToList();
            var idx = pbIdx ?? pl.Targets.Select(t => t.Index).ToList();
            return idx.Select(i => bp.Pbs[i].El).ToList();
        }

        static void PlanMerge(BlueprintFile bp, Plan pl, UpdateOptions o, List<CdMergeRow> rows)
        {
            if (pl.Result.RecipeSkipped) return;
            var all = bp.AllBlocks().ToList();
            foreach (var it in pl.Defaults.Items)
                foreach (var el in TargetsFor(bp, all, pl, it))
                {
                    var cur = o.WipeAll ? "" : BlueprintFile.GetCustomData(el) ?? "";
                    var pairs = o.ResetOwnSections ? null : IniSections.Pairs(cur, it.Section);
                    var label = BlueprintFile.BlockLabel(el);
                    foreach (var kv in it.Pairs)
                    {
                        var have = pairs == null ? default(KeyValuePair<string, string>) : pairs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                        var row = new CdMergeRow { Code = pl.P.Code, Section = it.Section, Block = label, Key = kv.Key, Default = kv.Value, Fresh = pairs == null };
                        if (have.Key == null) { row.Fill = true; row.Current = null; row.Result = "Fill default " + kv.Value + (pairs == null ? " (new section)" : " (appended)"); }
                        else { row.Current = have.Value; row.Result = have.Value == kv.Value ? "Keep player value" : "Keep player value " + have.Value; }
                        rows.Add(row);
                    }
                }
        }

        /// <summary>The section's text (header and body, no trailing blank lines).</summary>
        static string SectionText(string text, string section)
        {
            var lines = IniSections.SplitKeepEnds(text);
            var sb = new System.Text.StringBuilder();
            bool inside = false;
            foreach (var l in lines)
            {
                var c = l.TrimEnd('\r', '\n');
                if (c.Trim() == "---") break;
                var t = c.Trim();
                if (t.StartsWith("[") && t.EndsWith("]")) inside = string.Equals(t.Substring(1, t.Length - 2).Trim(), section, StringComparison.OrdinalIgnoreCase);
                if (inside) sb.Append(l);
            }
            return sb.ToString().TrimEnd('\r', '\n', ' ');
        }

        static string RecordInSidecar(string dir, List<Plan> plans)
        {
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) { Log.Warn(err + " (left as it is; update not recorded)"); return ", notes file unreadable"; }
                bool created = sc == null;
                if (created) sc = Sidecar.New(Path.GetFileName(dir), null, null, null);
                foreach (var pl in plans)
                {
                    sc.RecordPush(pl.P.Code, pl.Ps.Git);
                    if (pl.Result.FreshSections.Count > 0) sc.LastPushed[pl.P.Code].FreshSections = new List<string>(pl.Result.FreshSections);
                }
                sc.Save(dir);
                return created ? ", notes file created" : ", notes file updated";
            }
            catch (Exception ex) { Log.Warn(Path.GetFileName(dir) + ": could not write " + Sidecar.FileName + ": " + ex.Message); return ", notes file NOT written"; }
        }

        static GridUpdateResult Done(GridUpdateResult r)
        {
            var line = "Update scripts " + (r.RelPath ?? r.Name) + ": " + r.Status.ToUpperInvariant() + " - " + r.Message;
            if (r.Status == "Failed") Log.Error(line); else if (r.Status == "Skipped") Log.Warn(line); else Log.Info(line);
            return r;
        }
    }
}
