using System;
using System.Collections.Generic;
using System.IO;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Outcome of one guarded blueprint write (tagging, projection cleaner, thumbnail).</summary>
    public class WriteOutcome
    {
        public string Dir, Name;
        /// <summary>Written | Unchanged | Preview | Failed | NeedsConfirm (Assign script: a picked PB carries another project's tag)</summary>
        public string Status;
        public string Message;
        public SnapshotInfo Snapshot;
        public bool Restored, B5Deleted;
        public bool Ok { get { return Status != "Failed" && Status != "NeedsConfirm"; } }
        /// <summary>Assign script: the picked PBs that carry another project's tag.</summary>
        public List<TagConflict> Conflicts = new List<TagConflict>();
        public bool NeedsConfirm;
        public override string ToString() { return Name + ": " + Status + " - " + Message; }
    }

    /// <summary>
    /// The single write pattern of the organizer: load, change the DOM, snapshot to Blueprints\.history, save, delete bp.sbcB5,
    /// read back and check; on any failure after the write the snapshot is put back.
    /// </summary>
    public static class GuardedWrite
    {
        /// <param name="edit">Changes the loaded blueprint and returns a short description, or null when there is nothing to change.</param>
        /// <param name="verify">Throws if the re-read blueprint is not what was meant.</param>
        /// <param name="afterSave">Runs after bp.sbc is written (sidecar notes); its failure also restores.</param>
        public static WriteOutcome Run(HistoryStore h, string dir, string trigger, Func<BlueprintFile, string> edit, Action<BlueprintFile> verify, bool dryRun = false, Action<string> afterSave = null, string family = null)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var r = new WriteOutcome { Dir = dir, Name = Path.GetFileName(dir) };
            lock (ScriptUpdater.WriteLock)
            {
                BlueprintFile bp = null, chk = null;
                bool written = false;
                try
                {
                    bp = BlueprintFile.Load(dir);
                    var what = edit(bp);
                    if (what == null) { r.Status = "Unchanged"; r.Message = "nothing to change"; return r; }
                    if (dryRun) { r.Status = "Preview"; r.Message = "would " + what; return r; }
                    r.Snapshot = h.Snapshot(dir, trigger, family);
                    var b5 = bp.B5Path;
                    written = true;
                    bp.Save();
                    if (File.Exists(b5)) { File.Delete(b5); r.B5Deleted = true; }
                    bp.Release(); bp = null; Mem.Release();
                    if (afterSave != null) afterSave(dir);
                    chk = BlueprintFile.Load(dir);
                    if (verify != null) verify(chk);
                    if (File.Exists(b5)) throw new IOException("check failed: bp.sbcB5 still exists");
                    chk.Release(); chk = null; Mem.Release();
                    r.Status = "Written";
                    r.Message = what + " (snapshot " + r.Snapshot.ArchiveName + (r.B5Deleted ? ", bp.sbcB5 deleted" : "") + ")";
                    Log.Info(r.Name + ": " + r.Message);
                    return r;
                }
                catch (Exception ex)
                {
                    r.Status = "Failed"; r.Message = ex.Message;
                    if (bp != null) { bp.Release(); bp = null; }
                    if (chk != null) { chk.Release(); chk = null; }
                    Mem.Release();
                    if (written && r.Snapshot != null)
                    {
                        try { h.Restore(r.Snapshot, dir, false); r.Restored = true; r.Message += " (restored from snapshot " + r.Snapshot.ArchiveName + ")"; }
                        catch (Exception rex) { r.Message += " (RESTORE FAILED: " + rex.Message + "; snapshot " + r.Snapshot.ArchivePath + ")"; }
                    }
                    Log.Warn(r.Name + ": " + trigger + " failed: " + r.Message);
                    return r;
                }
                finally
                {
                    if (bp != null) bp.Release();
                    if (chk != null) chk.Release();
                }
            }
        }
    }
}
