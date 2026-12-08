using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>None: keep. Manifest: remove only the sections the script owns (setest.json). WipeAll: empty every block's Custom Data.</summary>
    public enum CustomDataMode { None, Manifest, WipeAll }
    public enum PushStatus { Pushed, Skipped, NeedsDecision, Failed, DryRun, Current }

    public class PushOptions
    {
        public string Code;
        /// <summary>Blueprint folder name or full path. Null = every TEST-&lt;code&gt;-* blueprint.</summary>
        public string Blueprint;
        public CustomDataMode CustomData;
        /// <summary>Use this file instead of the MDK deploy output.</summary>
        public string ScriptPath;
        public bool DryRun;
        /// <summary>Watcher mode: never asks; untagged blueprints are skipped.</summary>
        public bool Unattended;
        /// <summary>If set, push (and tag if needed) exactly these programmable-block indices, skipping the picker.</summary>
        public List<int> PickIndices;
        /// <summary>Group push: skip a member whose tagged PBs already carry this exact clean commit.</summary>
        public bool SkipCurrent;
    }

    public class PushResult
    {
        public string Blueprint;
        /// <summary>Script code of this push (a group push gives one result per member and blueprint).</summary>
        public string Code;
        public PushStatus Status;
        public string Message;
        public List<string> Blocks = new List<string>();
        public string BackupDir;
        /// <summary>Snapshot in Blueprints\.history taken before the push.</summary>
        public string SnapshotId;
        public int CustomDataCleared;
        /// <summary>PBs inside projector projections that were pushed along with the live ones.</summary>
        public int ProjectedCopies;
        public override string ToString() { return Blueprint + ": " + Status + (string.IsNullOrEmpty(Message) ? "" : " - " + Message); }
    }

    public class PreparedScript
    {
        public Project Def;
        public string SourcePath;
        /// <summary>Stamp line + script, newlines normalised to \n (what the game reads back).</summary>
        public string Text;
        public string Stamp;
        public GitState Git;
        public int Chars { get { return Text.Length; } }
        public bool TooBig;
    }

    /// <summary>How push asks the user. The window shows dialogs, the CLI uses flags, the watcher never asks.</summary>
    public interface IPushDecider
    {
        /// <summary>No block carries the tag (e.g. "[FS]"). Return the blocks to tag and push to, or null to skip.</summary>
        List<PbBlock> PickUntagged(BlueprintFile bp, string tag);
        /// <summary>Several blocks carry the tag. Return the ones to push to, or null to skip.</summary>
        List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string tag, List<PbBlock> tagged);
        /// <summary>Some of the chosen blocks hold a script stamped with another code. Return true to overwrite all of them.</summary>
        bool ConfirmOverwrite(BlueprintFile bp, IList<PbBlock> others, string code);
    }

    public class UnattendedDecider : IPushDecider
    {
        public List<PbBlock> PickUntagged(BlueprintFile bp, string tag) { return null; }
        public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string tag, List<PbBlock> tagged) { return tagged; }
        public bool ConfirmOverwrite(BlueprintFile bp, IList<PbBlock> others, string code) { return false; }
    }

    public partial class Pusher
    {
        static readonly object PushLock = new object();
        public readonly AppSettings S;
        public Pusher(AppSettings s) { S = s; }

        public string BlueprintsDir { get { return AppSettings.Expand(S.BlueprintsDir); } }
        public string BackupRoot { get { return AppSettings.Expand(S.BackupDir); } }

        public List<string> TestBlueprintDirs(string code)
        {
            var dir = BlueprintsDir;
            if (!Directory.Exists(dir)) return new List<string>();
            var pre = S.TestPrefix + code + "-";
            return Directory.EnumerateDirectories(dir)
                .Where(d => Path.GetFileName(d).StartsWith(pre, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d, "bp.sbc")))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public string ResolveBlueprintDir(string nameOrPath)
        {
            if (Path.IsPathRooted(nameOrPath) && File.Exists(Path.Combine(nameOrPath, "bp.sbc"))) return nameOrPath.TrimEnd('\\');
            var d = Path.Combine(BlueprintsDir, nameOrPath);
            if (!File.Exists(Path.Combine(d, "bp.sbc"))) throw new FileNotFoundException("Blueprint not found: " + d + "\\bp.sbc");
            return d;
        }

        public static string StripStamp(string text)
        {
            int i = text.IndexOf('\n');
            var first = i < 0 ? text : text.Substring(0, i);
            return PbBlock.StampRx.IsMatch(first) ? (i < 0 ? "" : text.Substring(i + 1)) : text;
        }

        public static string Normalize(string s)
        {
            if (s.Length > 0 && s[0] == '\uFEFF') s = s.Substring(1);
            return s.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        public PreparedScript Prepare(string code, string scriptPath = null)
        {
            var def = S.Find(code);
            if (def == null) throw new ArgumentException("Unknown script code '" + code + "'. Open projects: " + (S.Projects.Count == 0 ? "(none)" : string.Join(", ", S.Projects.Select(x => x.Code))) + ". Add one with: bpo project add <folder>");
            var path = scriptPath ?? def.DeployPath;
            if (!File.Exists(path)) throw new FileNotFoundException("No script for " + def.Code + " at " + path + ". Deploy it from Visual Studio first (MDK).");
            var body = StripStamp(Normalize(File.ReadAllText(path)));
            var git = Git.Get(def.RepoPath, S.GitExe);
            var stamp = git.Stamp(def.Code);
            var ps = new PreparedScript { Def = def, SourcePath = path, Git = git, Stamp = stamp, Text = stamp + "\n" + body };
            ps.TooBig = ps.Chars > S.MaxScriptChars;
            return ps;
        }

        public List<PushResult> Push(PushOptions o, IPushDecider d)
        {
            var ps = Prepare(o.Code, o.ScriptPath);
            if (!ps.Git.Ok) Log.Warn(ps.Def.Code + ": " + ps.Git.Error + " (stamp uses '" + ps.Git.Sha + "')");
            Log.Info(ps.Def.Code + ": " + ps.SourcePath + " (" + ps.Chars.ToString("N0") + " chars), stamp " + ps.Stamp);
            if (ps.TooBig) Log.Warn(ps.Def.Code + ": script is " + ps.Chars.ToString("N0") + " chars, over the " + S.MaxScriptChars.ToString("N0") + " programmable block limit. The game will refuse to compile it. Pushing anyway.");
            var dirs = o.Blueprint != null ? new List<string> { ResolveBlueprintDir(o.Blueprint) } : TestBlueprintDirs(ps.Def.Code);
            SnapshotTrigger = null;
            if (dirs.Count == 0) Log.Warn("No blueprints named " + S.TestPrefix + ps.Def.Code + "-* in " + BlueprintsDir);
            return dirs.Select(dir => PushOne(dir, ps, o, d)).ToList();
        }

        public PushResult PushOne(string dir, PreparedScript ps, PushOptions o, IPushDecider d)
        {
            var r = new PushResult { Blueprint = Path.GetFileName(dir.TrimEnd('\\')), Code = ps.Def.Code };
            var code = ps.Def.Code;
            string backup = null;
            bool written = false;
            string sbc = Path.Combine(dir, "bp.sbc");
            try
            {
                lock (PushLock)
                {
                    BlueprintFile bp = null, chk = null;
                    try
                    {
                    bp = BlueprintFile.Load(dir);
                    if (bp.Pbs.Count == 0) { r.Status = PushStatus.Failed; r.Message = "no programmable blocks in this blueprint"; return Done(r, o); }

                    var tag = ps.Def.PbTag;
                    var tagged = bp.Pbs.Where(p => p.HasTag(tag)).ToList();
                    List<PbBlock> targets;
                    if (o.PickIndices != null)
                    {
                        targets = o.PickIndices.Distinct().OrderBy(i => i).Select(i =>
                        {
                            if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("No programmable block #" + i + " in " + bp.Name);
                            return bp.Pbs[i];
                        }).ToList();
                        if (targets.Count == 0) { r.Status = PushStatus.NeedsDecision; r.Message = "no programmable blocks were chosen"; return Done(r, o); }
                    }
                    else if (tagged.Count == 0)
                    {
                        targets = d.PickUntagged(bp, tag);
                        if (targets == null || targets.Count == 0) { r.Status = o.Unattended ? PushStatus.Skipped : PushStatus.NeedsDecision; r.Message = "no block tagged " + tag + (o.Unattended ? " (open SE Blueprint Organizer or use --pick to choose one or more)" : "; pick one or more"); return Done(r, o); }
                    }
                    else
                    {
                        // Copies inside projector projections (a printed missile's PB) always follow the tag; only
                        // several *live* tagged PBs need a choice.
                        var taggedLive = tagged.Where(p => !p.Projected).ToList();
                        if (taggedLive.Count <= 1) targets = tagged;
                        else
                        {
                            targets = d.ChooseAmongTagged(bp, tag, tagged);
                            if (targets == null || targets.Count == 0) { r.Status = PushStatus.NeedsDecision; r.Message = taggedLive.Count + " blocks are tagged " + tag + "; choose all (--all) or some (--pick #0,#2)"; return Done(r, o); }
                        }
                    }
                    targets = WithProjectedCopies(bp, targets, tagged, r);
                    // unique, file order
                    targets = targets.GroupBy(t => t.Index).Select(g => g.First()).OrderBy(t => t.Index).ToList();

                    var want = code.ToUpperInvariant();
                    var conflicts = targets.Where(t => t.StampCode != null && t.StampCode != want).ToList();
                    if (conflicts.Count > 0 && !d.ConfirmOverwrite(bp, conflicts, code))
                    {
                        r.Status = o.Unattended ? PushStatus.Skipped : PushStatus.NeedsDecision;
                        r.Message = conflicts.Count == 1
                            ? "'" + conflicts[0].DisplayName + "' holds a " + conflicts[0].StampCode + " script (" + conflicts[0].StampText + "); confirm to overwrite (--force)"
                            : conflicts.Count + " blocks hold another script (" + string.Join("; ", conflicts.Select(t => "'" + t.DisplayName + "' " + t.StampText)) + "); confirm to overwrite (--force)";
                        return Done(r, o);
                    }

                    var willTag = targets.Where(t => !t.HasTag(tag)).ToList();
                    r.Blocks = targets.Select(t => t.DisplayName + (t.HasTag(tag) ? "" : " " + tag) + (t.Projected ? " (in " + t.Grid + ")" : "")).ToList();
                    if (o.DryRun) { r.Status = PushStatus.DryRun; r.Message = "would push to " + string.Join(", ", r.Blocks); return Done(r, o); }

                    SnapshotTrigger = "Before push " + code;
                    backup = Backup(bp);
                    r.BackupDir = backup;
                    r.SnapshotId = LastSnapshot == null ? null : LastSnapshot.Id;

                    foreach (var t in willTag)
                    {
                        var oldName = t.DisplayName;
                        var nn = t.AppendTag(tag);
                        Log.Info(r.Blueprint + ": renamed '" + oldName + "' to '" + nn + "'");
                    }
                    foreach (var t in targets) t.SetProgram(ps.Text);

                    string cdNote = ClearCustomData(bp, targets, ps.Def, o.CustomData, r);

                    written = true;
                    bp.Save();
                    bool hadB5 = File.Exists(bp.B5Path);
                    if (hadB5) File.Delete(bp.B5Path);
                    var verifyAt = targets.Select(t => t.Index).ToList();
                    var b5Path = bp.B5Path;
                    bp.Release();
                    bp = null;

                    // verify by reading the file back (writer already released so two DOMs are never alive together)
                    chk = BlueprintFile.Load(dir);
                    foreach (var i in verifyAt)
                    {
                        var c = chk.Pbs[i];
                        if (c.Program != ps.Text) throw new InvalidDataException("verify failed: script read back from '" + c.DisplayName + "' differs from what was written");
                        if (!c.HasTag(tag)) throw new InvalidDataException("verify failed: '" + c.DisplayName + "' has no " + tag + " tag after push");
                    }
                    if (File.Exists(b5Path)) throw new IOException("verify failed: bp.sbcB5 still exists");

                    r.Status = PushStatus.Pushed;
                    r.Blocks = targets.Select(t => chk.Pbs[t.Index].DisplayName + (chk.Pbs[t.Index].Projected ? " (in " + chk.Pbs[t.Index].Grid + ")" : "")).ToList();
                    var scNote = RecordPushInSidecar(dir, ps);
                    r.Message = "pushed " + ps.Stamp.Substring(3) + " to " + string.Join(", ", r.Blocks) + " (backup ok, " + cdNote + ", " + (hadB5 ? "bp.sbcB5 deleted" : "no bp.sbcB5") + scNote + ")";
                    return Done(r, o);
                    }
                    finally
                    {
                        if (bp != null) bp.Release();
                        if (chk != null) chk.Release();
                        Mem.Release();
                    }
                }
            }
            catch (Exception ex)
            {
                r.Status = PushStatus.Failed;
                r.Message = ex.Message;
                if (written && backup != null)
                {
                    try
                    {
                        File.Copy(Path.Combine(backup, "bp.sbc"), sbc, true);
                        var b5 = Path.Combine(backup, "bp.sbcB5");
                        if (File.Exists(b5)) File.Copy(b5, sbc + "B5", true);
                        r.Message += " (restored from backup " + backup + ")";
                    }
                    catch (Exception rex) { r.Message += " (RESTORE FAILED: " + rex.Message + "; backup is in " + backup + ")"; }
                }
                return Done(r, o);
            }
        }

        /// <summary>
        /// Adds the PBs inside projector projections that belong with the chosen targets: every projected PB already
        /// carrying the tag, and projected PBs with the same name as a chosen live PB (the copy a printer projects).
        /// </summary>
        public static List<PbBlock> WithProjectedCopies(BlueprintFile bp, List<PbBlock> targets, List<PbBlock> tagged, PushResult r = null)
        {
            var list = new List<PbBlock>(targets);
            foreach (var t in tagged) if (t.Projected && !list.Contains(t)) list.Add(t);
            var liveNames = new HashSet<string>(targets.Where(t => !t.Projected).Select(t => (t.DisplayName ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
            foreach (var p in bp.Pbs)
                if (p.Projected && !list.Contains(p) && liveNames.Contains((p.DisplayName ?? "").Trim())) list.Add(p);
            int added = list.Count - targets.Count;
            if (added > 0 && r != null)
            {
                r.ProjectedCopies = added;
                Log.Info(r.Blueprint + ": also pushing " + added + " projected cop" + (added == 1 ? "y" : "ies") + " (" + string.Join("; ", list.Skip(targets.Count).Select(p => p.Grid + " > " + p.DisplayName)) + ")");
            }
            return list;
        }

        /// <summary>
        /// Manifest mode removes only the INI sections the script's setest.json lists, from every block, and empties the whole
        /// Custom Data of the target block when the manifest says the script owns it entirely. Other scripts' sections are left byte for byte.
        /// </summary>
        string ClearCustomData(BlueprintFile bp, List<PbBlock> targets, Project def, CustomDataMode mode, PushResult r)
        {
            if (mode == CustomDataMode.None) return "Custom Data kept";
            int blocks = 0, sections = 0;
            if (mode == CustomDataMode.WipeAll)
            {
                foreach (var b in bp.AllBlocks().ToList())
                    if (BlueprintFile.ClearCustomData(b)) { blocks++; Log.Warn(bp.Name + ": wiped all Custom Data of '" + BlueprintFile.BlockLabel(b) + "'"); }
                r.CustomDataCleared = blocks;
                return "ALL Custom Data wiped on " + blocks + " block(s)";
            }
            bool whole = def.OwnsWholePb, any = whole || def.Sections.Count > 0;
            if (!any) Log.Warn(def.Code + ": setest.json lists no Custom Data sections and does not own the whole PB data, so nothing was cleared");
            foreach (var b in bp.AllBlocks().ToList())
            {
                var label = BlueprintFile.BlockLabel(b);
                if (whole && targets.Any(t => t.El == b))
                {
                    if (BlueprintFile.ClearCustomData(b)) { blocks++; Log.Info(bp.Name + ": '" + label + "': emptied its Custom Data (" + def.Code + " owns the whole PB data)"); }
                }
                if (def.Sections.Count > 0)
                {
                    var removed = BlueprintFile.RemoveCustomDataSections(b, def.Sections);
                    if (removed.Count > 0) { blocks++; sections += removed.Count; Log.Info(bp.Name + ": '" + label + "': removed " + string.Join(", ", removed.Select(x => "[" + x + "]"))); }
                }
            }
            r.CustomDataCleared = blocks;
            if (!any) return "no " + def.Code + " Custom Data to clear";
            return def.Code + " Custom Data cleared on " + blocks + " block(s)" + (sections > 0 ? " (" + sections + " section(s))" : "");
        }

        static PushResult Done(PushResult r, PushOptions o)
        {
            var line = r.Blueprint + ": " + r.Status.ToString().ToUpperInvariant() + " - " + r.Message;
            if (r.Status == PushStatus.Failed) Log.Error(line);
            else if (r.Status == PushStatus.NeedsDecision || r.Status == PushStatus.Skipped) Log.Warn(line);
            else Log.Info(line);
            return r;
        }

        HistoryStore _history;
        /// <summary>Snapshot store (Blueprints\.history). Every write goes through Backup, which snapshots there first.</summary>
        public HistoryStore History { get { return _history ?? (_history = HistoryStore.For(S)); } set { _history = value; } }
        /// <summary>Label for the next snapshot ("Before Update scripts", "Before Apply recipe" ...). Reset after each Backup.</summary>
        public string SnapshotTrigger;
        /// <summary>The snapshot the last Backup made.</summary>
        public SnapshotInfo LastSnapshot;

        /// <summary>
        /// Single backup policy: snapshots the blueprint folder into Blueprints\.history (compressed, per-family retention), then writes an
        /// uncompressed working copy of exactly the bytes that were loaded to %TEMP%\bpo-restore for the immediate restore when the
        /// post-write checks fail. Returns the working copy folder.
        /// </summary>
        public string Backup(BlueprintFile bp)
        {
            LastSnapshot = History.Snapshot(bp.Dir, SnapshotTrigger ?? "Before write");
            SnapshotTrigger = null;
            var root = Path.Combine(Path.GetTempPath(), "bpo-restore");
            CleanWorkCopies(root);
            var baseDest = Path.Combine(root, "work-" + HistoryStore.SafeName(bp.Name) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var dest = baseDest;
            for (int i = 2; Directory.Exists(dest); i++) dest = baseDest + "-" + i;
            Directory.CreateDirectory(dest);
            File.WriteAllBytes(Path.Combine(dest, "bp.sbc"), bp.OriginalBytes); // exactly what we loaded
            if (File.Exists(bp.B5Path)) File.Copy(bp.B5Path, Path.Combine(dest, "bp.sbcB5"));
            var sc = Sidecar.PathIn(bp.Dir);
            if (File.Exists(sc)) File.Copy(sc, Path.Combine(dest, Sidecar.FileName));
            if (new FileInfo(Path.Combine(dest, "bp.sbc")).Length != bp.OriginalBytes.Length) throw new IOException("backup size mismatch in " + dest);
            return dest;
        }

        static void CleanWorkCopies(string root)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                foreach (var d in Directory.GetDirectories(root))
                    if (Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) { try { Directory.Delete(d, true); } catch { } }
            }
            catch { }
        }

        /// <summary>Read-only check: load and re-serialise without changes, compare with the file on disk.</summary>
        public static bool RoundTrip(string dir, out string message)
        {
            var bp = BlueprintFile.Load(dir);
            try
            {
            var a = bp.XmlBytes;
            var b = bp.Serialize();
            int n = Math.Min(a.Length, b.Length), i = 0;
            while (i < n && a[i] == b[i]) i++;
            if (i == n && a.Length == b.Length) { message = "identical (" + a.Length.ToString("N0") + " bytes" + (bp.Gzip ? " after gunzip" : "") + ", " + bp.Pbs.Count + " PB)"; return true; }
            int from = Math.Max(0, i - 40);
            message = "differs at byte " + i + " (file " + a.Length + ", rewrite " + b.Length + "): file '" + Snip(a, from, i + 40) + "' vs rewrite '" + Snip(b, from, i + 40) + "'";
            return false;
            }
            finally { bp.Release(); Mem.Release(); }
        }

        static string Snip(byte[] x, int from, int to)
        {
            to = Math.Min(to, x.Length);
            return Encoding.UTF8.GetString(x, from, Math.Max(0, to - from)).Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }
}
