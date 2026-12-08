using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    public class MigrationItem
    {
        /// <summary>notes | manifest | file</summary>
        public string Kind;
        public string From, To;
        /// <summary>renamed | would rename | conflict | failed</summary>
        public string Status;
        public string Message;
    }

    public class MigrationReport
    {
        public bool DryRun;
        public List<MigrationItem> Items = new List<MigrationItem>();
        /// <summary>Blueprint folders looked at (notes files).</summary>
        public int BlueprintFolders;
        /// <summary>Project folders looked at (manifests).</summary>
        public int ProjectFolders;
        /// <summary>Index entries (bpindex.json) whose notes file is missing after the run; null when the index was not refreshed.</summary>
        public int? IndexMissingNotes;
        public bool IndexRefreshed;

        public int Count(string kind, params string[] statuses) { return Items.Count(i => i.Kind == kind && (statuses.Length == 0 || statuses.Contains(i.Status))); }
        public int Done(string kind) { return Count(kind, "renamed", "would rename"); }
        public int Conflicts { get { return Items.Count(i => i.Status == "conflict"); } }
        public int Failed { get { return Items.Count(i => i.Status == "failed"); } }
    }

    /// <summary>
    /// `bpo migrate`: the one-time rename of the data files from the setest names to the SE Blueprint Organizer names. Nothing is overwritten:
    /// when the new name already exists next to the old one both stay and it is reported as a conflict. Safe to run twice.
    /// </summary>
    public static class Migration
    {
        public const string OldNotesName = "setest-bp.json";
        public const string OldManifestName = "setest.json";

        /// <summary>
        /// Renames setest-bp.json to bpo-notes.json in every blueprint folder under local, setest.json to blueprint-organizer.json in every project
        /// folder of settings.json (uncommitted: the files are only renamed on disk), and moves the data files of each app folder into its data\
        /// (setest.log becomes bpo.log). A real run then refreshes the notes in bpindex.json. appFolders: folders holding an exe with its
        /// data files (the running one and, for example, the publish copy).
        /// </summary>
        public static MigrationReport Run(AppSettings s, bool dryRun, IEnumerable<string> appFolders, Action<string> progress = null)
        {
            var r = new MigrationReport { DryRun = dryRun };
            string status = dryRun ? "would rename" : "renamed";

            // 1. notes files in the blueprints
            var root = AppSettings.Expand(s.BlueprintsDir);
            var dirs = LibraryScan.BlueprintDirs(root);
            r.BlueprintFolders = dirs.Count;
            foreach (var d in dirs)
            {
                var from = Path.Combine(d, OldNotesName);
                if (!File.Exists(from)) continue;
                Rename(r, "notes", from, Sidecar.PathIn(d), dryRun, status);
            }
            if (progress != null) progress("notes files: " + r.Done("notes") + " in " + dirs.Count + " blueprint folders");

            // 2. project manifests
            foreach (var raw in (s.ProjectFolders ?? new List<string>()))
            {
                string folder;
                try { folder = Path.GetFullPath(AppSettings.Expand(raw)).TrimEnd('\\', '/'); } catch { continue; }
                if (!Directory.Exists(folder)) continue;
                r.ProjectFolders++;
                var from = Path.Combine(folder, OldManifestName);
                if (!File.Exists(from)) continue;
                Rename(r, "manifest", from, Path.Combine(folder, Manifest.FileName), dryRun, status);
            }
            if (progress != null) progress("project manifests: " + r.Done("manifest") + " in " + r.ProjectFolders + " project folders");

            // 3. data files next to each exe
            foreach (var app in (appFolders ?? new string[0]).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.TrimEnd('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(app)) continue;
                var data = Path.Combine(app, AppPaths.DataFolderName);
                foreach (var f in new[] { AppPaths.SettingsName, AppPaths.IndexName, AppPaths.TitlesName })
                {
                    var from = Path.Combine(app, f);
                    if (File.Exists(from)) Rename(r, "file", from, Path.Combine(data, f), dryRun, status);
                }
                var oldLog = Path.Combine(app, AppPaths.OldLogName);
                var plainLog = Path.Combine(app, AppPaths.LogName);
                if (File.Exists(plainLog)) Rename(r, "file", plainLog, Path.Combine(data, AppPaths.LogName), dryRun, status);
                if (File.Exists(oldLog)) MergeLog(r, oldLog, Path.Combine(data, AppPaths.LogName), dryRun, status);
            }
            if (progress != null) progress("data files: " + r.Done("file"));

            // 4. the cached notes in bpindex.json follow the new file names
            if (!dryRun && r.Done("notes") > 0 && AppPaths.DataDir != null && File.Exists(AppPaths.IndexPath))
            {
                try
                {
                    var idx = BlueprintIndex.LoadCache(AppPaths.IndexPath, root);
                    idx.UpdateSidecars();
                    r.IndexRefreshed = true;
                    r.IndexMissingNotes = idx.Entries.Count(e => e.SidecarMissing);
                }
                catch (Exception ex) { r.Items.Add(new MigrationItem { Kind = "file", From = AppPaths.IndexPath, Status = "failed", Message = "could not refresh the index: " + ex.Message }); }
            }
            return r;
        }

        static void Rename(MigrationReport r, string kind, string from, string to, bool dryRun, string okStatus)
        {
            var it = new MigrationItem { Kind = kind, From = from, To = to, Status = okStatus };
            try
            {
                if (File.Exists(to)) { it.Status = "conflict"; it.Message = "the new name already exists; both files were left as they are"; }
                else if (!dryRun)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Move(from, to);
                }
            }
            catch (Exception ex) { it.Status = "failed"; it.Message = ex.Message; }
            r.Items.Add(it);
        }

        /// <summary>setest.log: its lines go in front of the lines already in data\bpo.log (the app logs there as soon as it starts); the old file is then removed.</summary>
        static void MergeLog(MigrationReport r, string oldLog, string newLog, bool dryRun, string okStatus)
        {
            var it = new MigrationItem { Kind = "file", From = oldLog, To = newLog, Status = okStatus };
            try
            {
                if (!dryRun)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(newLog));
                    if (!File.Exists(newLog)) File.Move(oldLog, newLog);
                    else
                    {
                        var all = new List<byte>(File.ReadAllBytes(oldLog));
                        var tail = File.ReadAllBytes(newLog);
                        var tmp = newLog + ".bpo-tmp";
                        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        {
                            fs.Write(all.ToArray(), 0, all.Count);
                            fs.Write(tail, 0, tail.Length);
                        }
                        File.Delete(newLog);
                        File.Move(tmp, newLog);
                        File.Delete(oldLog);
                        it.Message = "merged in front of the lines already in bpo.log";
                    }
                }
                else if (File.Exists(newLog)) it.Message = "would be merged in front of the lines already in bpo.log";
            }
            catch (Exception ex) { it.Status = "failed"; it.Message = ex.Message; }
            r.Items.Add(it);
        }
    }
}
