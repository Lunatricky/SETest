using System;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>The blueprint's thumb.png (what the game shows in the blueprint screen).</summary>
    public static class Thumbs
    {
        public const string FileName = "thumb.png";
        static readonly byte[] PngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public static string PathIn(string dir) { return Path.Combine(dir.TrimEnd('\\', '/'), FileName); }
        public static bool Has(string dir) { try { return File.Exists(PathIn(dir)); } catch { return false; } }

        public static bool IsPng(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var b = new byte[8];
                    return fs.Read(b, 0, 8) == 8 && b.SequenceEqual(PngSig);
                }
            }
            catch { return false; }
        }

        /// <summary>The thumbnail bytes (read fully, so the file is never kept open or locked), or null.</summary>
        public static byte[] Read(string dir)
        {
            try { var p = PathIn(dir); return File.Exists(p) ? File.ReadAllBytes(p) : null; }
            catch { return null; }
        }

        /// <summary>Replaces thumb.png with a PNG file: snapshot first, write through a temp file, check the bytes, restore on failure.</summary>
        public static WriteOutcome Set(HistoryStore h, string dir, string pngFile, bool dryRun = false, string family = null)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var r = new WriteOutcome { Dir = dir, Name = Path.GetFileName(dir) };
            if (!File.Exists(Path.Combine(dir, "bp.sbc"))) { r.Status = "Failed"; r.Message = "no bp.sbc in " + dir; return r; }
            if (!IsPng(pngFile)) { r.Status = "Failed"; r.Message = Path.GetFileName(pngFile) + " is not a PNG file"; return r; }
            var dest = PathIn(dir);
            var bytes = File.ReadAllBytes(pngFile);
            if (File.Exists(dest) && File.ReadAllBytes(dest).SequenceEqual(bytes)) { r.Status = "Unchanged"; r.Message = "thumb.png is already that picture"; return r; }
            if (dryRun) { r.Status = "Preview"; r.Message = "would replace thumb.png (" + BlueprintIndex.FormatBytes(bytes.Length) + ")"; return r; }
            lock (ScriptUpdater.WriteLock)
            {
                bool written = false;
                try
                {
                    r.Snapshot = h.Snapshot(dir, "Before Set thumbnail", family);
                    var tmp = dest + ".setest-tmp";
                    File.WriteAllBytes(tmp, bytes);
                    written = true;
                    File.Copy(tmp, dest, true);
                    File.Delete(tmp);
                    if (!File.ReadAllBytes(dest).SequenceEqual(bytes)) throw new IOException("check failed: thumb.png read back differs");
                    r.Status = "Written"; r.Message = "thumb.png replaced (" + BlueprintIndex.FormatBytes(bytes.Length) + "; snapshot " + r.Snapshot.ArchiveName + ")";
                    Log.Info(r.Name + ": " + r.Message);
                }
                catch (Exception ex)
                {
                    r.Status = "Failed"; r.Message = ex.Message;
                    if (written && r.Snapshot != null)
                    {
                        try { h.Restore(r.Snapshot, dir, false); r.Restored = true; r.Message += " (restored from snapshot " + r.Snapshot.ArchiveName + ")"; }
                        catch (Exception rex) { r.Message += " (RESTORE FAILED: " + rex.Message + ")"; }
                    }
                }
            }
            return r;
        }
    }
}
