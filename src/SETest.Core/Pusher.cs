using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SETest.Core
{
    public enum CustomDataMode { None, Targets, All }
    public enum PushStatus { Pushed, Skipped, NeedsDecision, Failed, DryRun }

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
    }

    public class PushResult
    {
        public string Blueprint;
        public PushStatus Status;
        public string Message;
        public List<string> Blocks = new List<string>();
        public string BackupDir;
        public int CustomDataCleared;
        public override string ToString() { return Blueprint + ": " + Status + (string.IsNullOrEmpty(Message) ? "" : " - " + Message); }
    }

    public class PreparedScript
    {
        public ScriptDef Def;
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
        /// <summary>No block carries [CODE]. Return the block to tag, or null to skip.</summary>
        PbBlock PickUntagged(BlueprintFile bp, string code);
        /// <summary>Several blocks carry [CODE]. Return the ones to push to, or null to skip.</summary>
        List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string code, List<PbBlock> tagged);
        /// <summary>The block holds a script stamped with another code. Return true to overwrite.</summary>
        bool ConfirmOverwrite(BlueprintFile bp, PbBlock pb, string otherCode, string code);
    }

    public class UnattendedDecider : IPushDecider
    {
        public PbBlock PickUntagged(BlueprintFile bp, string code) { return null; }
        public List<PbBlock> ChooseAmongTagged(BlueprintFile bp, string code, List<PbBlock> tagged) { return tagged; }
        public bool ConfirmOverwrite(BlueprintFile bp, PbBlock pb, string otherCode, string code) { return false; }
    }

    public class Pusher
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
            if (def == null) throw new ArgumentException("Unknown script code '" + code + "'. Known: " + string.Join(", ", S.Scripts.Select(x => x.Code)));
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
            if (dirs.Count == 0) Log.Warn("No blueprints named " + S.TestPrefix + ps.Def.Code + "-* in " + BlueprintsDir);
            return dirs.Select(dir => PushOne(dir, ps, o, d)).ToList();
        }

        public PushResult PushOne(string dir, PreparedScript ps, PushOptions o, IPushDecider d)
        {
            var r = new PushResult { Blueprint = Path.GetFileName(dir.TrimEnd('\\')) };
            var code = ps.Def.Code;
            string backup = null;
            bool written = false;
            string sbc = Path.Combine(dir, "bp.sbc");
            try
            {
                lock (PushLock)
                {
                    var bp = BlueprintFile.Load(dir);
                    if (bp.Pbs.Count == 0) { r.Status = PushStatus.Failed; r.Message = "no programmable blocks in this blueprint"; return Done(r, o); }

                    var tagged = bp.Pbs.Where(p => p.HasTag(code)).ToList();
                    List<PbBlock> targets;
                    PbBlock toTag = null;
                    if (tagged.Count == 0)
                    {
                        var pick = d.PickUntagged(bp, code);
                        if (pick == null) { r.Status = o.Unattended ? PushStatus.Skipped : PushStatus.NeedsDecision; r.Message = "no block tagged [" + code + "]" + (o.Unattended ? " (open SETest or use --pick to choose one)" : "; pick one"); return Done(r, o); }
                        toTag = pick;
                        targets = new List<PbBlock> { pick };
                    }
                    else if (tagged.Count == 1) targets = tagged;
                    else
                    {
                        targets = d.ChooseAmongTagged(bp, code, tagged);
                        if (targets == null || targets.Count == 0) { r.Status = PushStatus.NeedsDecision; r.Message = tagged.Count + " blocks are tagged [" + code + "]; choose all (--all) or one (--pick)"; return Done(r, o); }
                    }

                    foreach (var t in targets)
                    {
                        var oc = t.StampCode;
                        if (oc != null && oc != code.ToUpperInvariant() && !d.ConfirmOverwrite(bp, t, oc, code))
                        {
                            r.Status = o.Unattended ? PushStatus.Skipped : PushStatus.NeedsDecision;
                            r.Message = "'" + t.DisplayName + "' holds a " + oc + " script (" + t.StampText + "); confirm to overwrite (--force)";
                            return Done(r, o);
                        }
                    }

                    r.Blocks = targets.Select(t => t.DisplayName + (toTag == t ? " [" + code + "]" : "")).ToList();
                    if (o.DryRun) { r.Status = PushStatus.DryRun; r.Message = "would push to " + string.Join(", ", r.Blocks); return Done(r, o); }

                    backup = Backup(bp);
                    r.BackupDir = backup;

                    if (toTag != null)
                    {
                        var old = toTag.DisplayName;
                        var nn = toTag.AppendTag(code);
                        Log.Info(r.Blueprint + ": renamed '" + old + "' to '" + nn + "'");
                    }
                    foreach (var t in targets) t.SetProgram(ps.Text);

                    if (o.CustomData == CustomDataMode.Targets)
                        r.CustomDataCleared = targets.Count(t => BlueprintFile.ClearCustomData(t.El));
                    else if (o.CustomData == CustomDataMode.All)
                        r.CustomDataCleared = bp.AllBlocks().ToList().Count(BlueprintFile.ClearCustomData);

                    written = true;
                    bp.Save();
                    bool hadB5 = File.Exists(bp.B5Path);
                    if (hadB5) File.Delete(bp.B5Path);

                    // verify by reading the file back
                    var chk = BlueprintFile.Load(dir);
                    foreach (var t in targets)
                    {
                        var c = chk.Pbs[t.Index];
                        if (c.Program != ps.Text) throw new InvalidDataException("verify failed: script read back from '" + c.DisplayName + "' differs from what was written");
                        if (!c.HasTag(code)) throw new InvalidDataException("verify failed: '" + c.DisplayName + "' has no [" + code + "] tag after push");
                    }
                    if (File.Exists(bp.B5Path)) throw new IOException("verify failed: bp.sbcB5 still exists");

                    r.Status = PushStatus.Pushed;
                    r.Blocks = targets.Select(t => chk.Pbs[t.Index].DisplayName).ToList();
                    var cd = o.CustomData == CustomDataMode.None ? "Custom Data kept" : "Custom Data cleared on " + r.CustomDataCleared + " block(s)" + (o.CustomData == CustomDataMode.All ? " (all blocks)" : "");
                    r.Message = "pushed " + ps.Stamp.Substring(3) + " to " + string.Join(", ", r.Blocks) + " (backup ok, " + cd + ", " + (hadB5 ? "bp.sbcB5 deleted" : "no bp.sbcB5") + ")";
                    return Done(r, o);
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

        static PushResult Done(PushResult r, PushOptions o)
        {
            var line = r.Blueprint + ": " + r.Status.ToString().ToUpperInvariant() + " - " + r.Message;
            if (r.Status == PushStatus.Failed) Log.Error(line);
            else if (r.Status == PushStatus.NeedsDecision || r.Status == PushStatus.Skipped) Log.Warn(line);
            else Log.Info(line);
            return r;
        }

        public string Backup(BlueprintFile bp)
        {
            var root = Path.Combine(BackupRoot, bp.Name);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dest = Path.Combine(root, stamp);
            for (int i = 2; Directory.Exists(dest); i++) dest = Path.Combine(root, stamp + "-" + i);
            Directory.CreateDirectory(dest);
            File.WriteAllBytes(Path.Combine(dest, "bp.sbc"), bp.OriginalBytes); // exactly what we loaded
            if (File.Exists(bp.B5Path)) File.Copy(bp.B5Path, Path.Combine(dest, "bp.sbcB5"));
            if (new FileInfo(Path.Combine(dest, "bp.sbc")).Length != bp.OriginalBytes.Length) throw new IOException("backup size mismatch in " + dest);
            return dest;
        }

        /// <summary>Read-only check: load and re-serialise without changes, compare with the file on disk.</summary>
        public static bool RoundTrip(string dir, out string message)
        {
            var bp = BlueprintFile.Load(dir);
            var a = bp.XmlBytes;
            var b = bp.Serialize();
            int n = Math.Min(a.Length, b.Length), i = 0;
            while (i < n && a[i] == b[i]) i++;
            if (i == n && a.Length == b.Length) { message = "identical (" + a.Length.ToString("N0") + " bytes" + (bp.Gzip ? " after gunzip" : "") + ", " + bp.Pbs.Count + " PB)"; return true; }
            int from = Math.Max(0, i - 40);
            message = "differs at byte " + i + " (file " + a.Length + ", rewrite " + b.Length + "): file '" + Snip(a, from, i + 40) + "' vs rewrite '" + Snip(b, from, i + 40) + "'";
            return false;
        }

        static string Snip(byte[] x, int from, int to)
        {
            to = Math.Min(to, x.Length);
            return Encoding.UTF8.GetString(x, from, Math.Max(0, to - from)).Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }
}
