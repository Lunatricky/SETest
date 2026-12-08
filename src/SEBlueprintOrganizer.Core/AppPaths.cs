using System;
using System.Collections.Generic;
using System.IO;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// Where the app keeps what it writes. Portable layout: the app files stay at the top of the folder and everything the app writes
    /// goes into data\ next to the exe (settings.json, bpindex.json, workshop-titles.json, bpo.log). If the exe folder is not writable
    /// (for example Program Files), %LOCALAPPDATA%\SEBlueprintOrganizer is used instead and that is logged.
    /// </summary>
    public static class AppPaths
    {
        public const string DataFolderName = "data";
        public const string FallbackFolderName = "SEBlueprintOrganizer";
        public const string SettingsName = "settings.json";
        public const string IndexName = "bpindex.json";
        public const string TitlesName = "workshop-titles.json";
        public const string LogName = "bpo.log";
        /// <summary>The log name before v8; `bpo migrate` renames it.</summary>
        public const string OldLogName = "setest.log";

        /// <summary>The files the app writes, in data\.</summary>
        public static readonly string[] DataFiles = { SettingsName, IndexName, TitlesName, LogName };

        public static string ExeDir { get; private set; }
        public static string DataDir { get; private set; }
        /// <summary>True when the exe folder was not writable and the %LOCALAPPDATA% folder is used.</summary>
        public static bool UsedFallback { get; private set; }
        /// <summary>Files moved into data\ at startup (for the log).</summary>
        public static List<string> Moved = new List<string>();

        public static string SettingsPath { get { return Path.Combine(DataDir, SettingsName); } }
        public static string IndexPath { get { return Path.Combine(DataDir, IndexName); } }
        public static string TitlesPath { get { return Path.Combine(DataDir, TitlesName); } }
        public static string LogPath { get { return Path.Combine(DataDir, LogName); } }

        /// <summary>
        /// Picks and creates the data folder and, on the first run, moves settings.json, bpindex.json, workshop-titles.json and bpo.log found
        /// next to the exe into it (a file that is already in data\ wins; the old one is left where it is then). localAppData is for tests.
        /// leaveFilesAlone: only sets the paths (nothing is created or moved), for `bpo migrate`.
        /// </summary>
        public static string Init(string exeDir, string localAppData = null, bool leaveFilesAlone = false)
        {
            ExeDir = exeDir.TrimEnd('\\', '/');
            UsedFallback = false;
            Moved = new List<string>();
            var data = Path.Combine(ExeDir, DataFolderName);
            if (leaveFilesAlone) { DataDir = data; return DataDir; }   // `bpo migrate`: it moves (and counts) the files itself
            if (!TryPrepare(data))
            {
                var la = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                data = Path.Combine(la, FallbackFolderName);
                Directory.CreateDirectory(data);
                UsedFallback = true;
            }
            DataDir = data;
            if (!UsedFallback)
                foreach (var f in DataFiles)
                {
                    var from = Path.Combine(ExeDir, f);
                    var to = Path.Combine(DataDir, f);
                    try
                    {
                        if (File.Exists(from) && !File.Exists(to)) { File.Move(from, to); Moved.Add(f); }
                    }
                    catch { /* left where it is; the app then starts with defaults in data\ */ }
                }
            return DataDir;
        }

        /// <summary>The line to log once Log is initialised.</summary>
        public static string Describe()
        {
            var s = "Data folder: " + DataDir;
            if (UsedFallback) s += " (the program folder " + ExeDir + " is not writable, so %LOCALAPPDATA%\\" + FallbackFolderName + " is used)";
            if (Moved.Count > 0) s += ". Moved into it from the program folder: " + string.Join(", ", Moved);
            return s;
        }

        static bool TryPrepare(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }
    }
}
