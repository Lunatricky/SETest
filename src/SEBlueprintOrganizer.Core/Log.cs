using System;
using System.IO;
using System.Threading;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Writes to setest.log next to the exe and raises Line for the window / console.</summary>
    public static class Log
    {
        static readonly object Gate = new object();
        static string _file;
        public static string FilePath { get { return _file; } }
        /// <summary>(level, full line). Raised on the calling thread.</summary>
        public static event Action<string, string> Line;

        public static void Init(string file) { _file = file; }
        public static void Info(string m) { Write("INFO", m); }
        public static void Warn(string m) { Write("WARN", m); }
        public static void Error(string m) { Write("ERROR", m); }

        static void Write(string level, string m)
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + m;
            lock (Gate)
            {
                if (_file != null)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        try { File.AppendAllText(_file, line + Environment.NewLine); break; }
                        catch (IOException) { Thread.Sleep(30); } // another SEBlueprintOrganizer instance writing
                        catch { break; }
                    }
                }
            }
            var h = Line;
            if (h != null) h(level, line);
        }
    }
}
