using System;
using System.IO;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Add project / Close project, shared by the organizer's Scripts panel and the legacy window.
    /// Only settings.json changes (and, for a folder without a manifest, the setest.json the small form writes); nothing is committed or deleted.</summary>
    static class ProjectActions
    {
        /// <summary>Asks for an MDK project folder and opens it. Returns the project, or null when cancelled or refused.</summary>
        public static Project Add(IWin32Window owner, AppSettings s)
        {
            using (var fb = new FolderBrowserDialog { Description = "Pick the MDK project folder (the one with the .csproj)", ShowNewFolderButton = false })
            {
                var repos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos");
                if (Directory.Exists(repos)) fb.SelectedPath = repos;
                if (fb.ShowDialog(owner) != DialogResult.OK) return null;
                var folder = fb.SelectedPath;
                var mp = Manifest.PathIn(folder);
                if (!File.Exists(mp))
                {
                    if (Manifest.FindCsproj(folder) == null &&
                        MessageBox.Show(owner, "There is no .csproj in this folder. MDK projects keep their manifest next to the .csproj.\n\nUse this folder anyway?", "No .csproj here", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return null;
                    using (var f = new NewProjectForm(folder, s))
                    {
                        if (f.ShowDialog(owner) != DialogResult.OK) return null;
                        try { f.Result.Save(mp); Log.Info("Wrote " + mp + " (not committed)"); }
                        catch (Exception ex) { MessageBox.Show(owner, ex.Message, "Could not write the project manifest", MessageBoxButtons.OK, MessageBoxIcon.Error); return null; }
                    }
                }
                string err;
                var p = s.AddProject(folder, out err);
                if (p == null) { MessageBox.Show(owner, err, "Add project", MessageBoxButtons.OK, MessageBoxIcon.Warning); return null; }
                return p;
            }
        }

        /// <summary>Asks, then removes the project from settings.json. Returns true when it was closed.</summary>
        public static bool Close(IWin32Window owner, AppSettings s, Project p)
        {
            if (p == null) return false;
            if (MessageBox.Show(owner, "Close " + p.Code + " · " + p.Name + "?\n\nIt is only removed from this list. No files, blueprints or snapshots are deleted, and its manifest stays in the project folder.", "Close project", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;
            return s.RemoveProject(p.Code);
        }
    }
}
