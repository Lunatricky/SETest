using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>State of the binary copy bp.sbcB5 that Space Engineers keeps next to bp.sbc.</summary>
    public enum B5State
    {
        /// <summary>bp.sbcB5 exists and is at least as new as bp.sbc.</summary>
        Ok,
        /// <summary>No bp.sbcB5. The game writes it from bp.sbc the next time it loads or opens the blueprint.</summary>
        Missing,
        /// <summary>bp.sbcB5 is older than bp.sbc. For local blueprints the game reads B5 first, so it can load the old content.</summary>
        Stale,
        /// <summary>No bp.sbc to compare with.</summary>
        NoSbc,
    }

    /// <summary>
    /// bp.sbcB5 check. The game (MyBlueprintUtils.LoadPrefab) reads bp.sbcB5 with its protobuf serializer when the file exists, and only
    /// falls back to bp.sbc when B5 is missing or unreadable; it then writes B5 from what it read. It compares timestamps only for
    /// workshop items. So a missing B5 is harmless (the game rebuilds it), while a stale B5 can make the game load outdated content.
    /// </summary>
    public static class B5
    {
        public const string FileName = "bp.sbcB5";
        /// <summary>B5 counts as stale only when it is older than bp.sbc by more than this (copies can differ by a second or two).</summary>
        public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(2);

        public static B5State Check(string dir, out DateTime sbcUtc, out DateTime b5Utc)
        {
            sbcUtc = b5Utc = DateTime.MinValue;
            if (string.IsNullOrEmpty(dir)) return B5State.NoSbc;
            var sbc = new FileInfo(Path.Combine(dir, "bp.sbc"));
            if (!sbc.Exists) return B5State.NoSbc;
            sbcUtc = sbc.LastWriteTimeUtc;
            var b5 = new FileInfo(Path.Combine(dir, FileName));
            if (!b5.Exists) return B5State.Missing;
            b5Utc = b5.LastWriteTimeUtc;
            return sbcUtc - b5Utc > Tolerance ? B5State.Stale : B5State.Ok;
        }

        public static B5State Check(string dir) { DateTime a, b; return Check(dir, out a, out b); }

        /// <summary>Short status for the Library and details page; "" when fine.</summary>
        public static string ShortText(B5State s)
        {
            return s == B5State.Missing ? "Missing .sbcB5" : s == B5State.Stale ? "Outdated .sbcB5" : "";
        }

        public static string Describe(B5State s, DateTime sbcUtc, DateTime b5Utc)
        {
            switch (s)
            {
                case B5State.Missing:
                    return "No bp.sbcB5. Harmless: Space Engineers writes it from bp.sbc the next time it loads or opens this blueprint.";
                case B5State.Stale:
                    return "bp.sbcB5 is older than bp.sbc (B5 " + b5Utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + ", bp.sbc " + sbcUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") +
                           "). Space Engineers reads B5 first for local blueprints, so it can load the old content. Deleting the stale B5 (snapshot first) makes the game rebuild it from bp.sbc.";
                case B5State.NoSbc:
                    return "No bp.sbc.";
                default:
                    return "bp.sbcB5 is up to date.";
            }
        }

        /// <summary>
        /// Deletes a stale bp.sbcB5 so the game rebuilds it from bp.sbc. Snapshot of the whole folder first (B5 included), so the
        /// History tab can put it back. Does nothing when B5 is missing or up to date. bp.sbc is never touched.
        /// </summary>
        public static WriteOutcome DeleteStale(HistoryStore h, string dir, string family = null)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var r = new WriteOutcome { Dir = dir, Name = Path.GetFileName(dir) };
            lock (ScriptUpdater.WriteLock)
            {
                var state = Check(dir);
                if (state != B5State.Stale)
                {
                    r.Status = "Unchanged";
                    r.Message = state == B5State.Missing ? "no bp.sbcB5 (the game writes it when it loads the blueprint)" : state == B5State.NoSbc ? "no bp.sbc" : "bp.sbcB5 is up to date";
                    return r;
                }
                bool deleted = false;
                try
                {
                    r.Snapshot = h.Snapshot(dir, "Before deleting stale bp.sbcB5", family);
                    File.Delete(Path.Combine(dir, FileName));
                    deleted = true;
                    if (File.Exists(Path.Combine(dir, FileName))) throw new IOException("bp.sbcB5 still exists");
                    if (!File.Exists(Path.Combine(dir, "bp.sbc"))) throw new IOException("bp.sbc is missing");
                    r.B5Deleted = true;
                    r.Status = "Written";
                    r.Message = "stale bp.sbcB5 deleted (snapshot " + r.Snapshot.ArchiveName + "); Space Engineers rebuilds it from bp.sbc";
                    Log.Info(r.Name + ": " + r.Message);
                    return r;
                }
                catch (Exception ex)
                {
                    r.Status = "Failed"; r.Message = ex.Message;
                    if (deleted && r.Snapshot != null)
                    {
                        try { h.Restore(r.Snapshot, dir, false); r.Restored = true; r.Message += " (restored from snapshot " + r.Snapshot.ArchiveName + ")"; }
                        catch (Exception rex) { r.Message += " (RESTORE FAILED: " + rex.Message + ")"; }
                    }
                    Log.Warn(r.Name + ": deleting stale bp.sbcB5 failed: " + r.Message);
                    return r;
                }
            }
        }
    }
}
