using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>The Scripts panel sort: by name, by the number of blueprints using the script, or by date (last modified / workshop update).</summary>
    public static class ScriptSort
    {
        public const string Name = "name", Count = "count", Date = "date";

        public static string Normalize(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant();
            return v == Count || v == Date ? v : Name;
        }

        public static string Label(string v)
        {
            v = Normalize(v);
            return v == Count ? "Blueprints using it" : v == Date ? "Date" : "Name";
        }

        /// <summary>Name A-Z; count and date highest / newest first, ties by name.</summary>
        public static List<T> Order<T>(IEnumerable<T> items, string sort, Func<T, string> name, Func<T, int> count, Func<T, DateTime> date)
        {
            sort = Normalize(sort);
            var cmp = StringComparer.OrdinalIgnoreCase;
            if (sort == Count) return items.OrderByDescending(count).ThenBy(name, cmp).ToList();
            if (sort == Date) return items.OrderByDescending(date).ThenBy(name, cmp).ToList();
            return items.OrderBy(name, cmp).ToList();
        }

        /// <summary>Newest write time of the project's source files (*.cs, not bin / obj / .git); MinValue when there is none.</summary>
        public static DateTime ProjectModified(string folder)
        {
            var best = DateTime.MinValue;
            try
            {
                if (string.IsNullOrEmpty(folder) || !System.IO.Directory.Exists(folder)) return best;
                foreach (var f in System.IO.Directory.EnumerateFiles(folder, "*.cs", System.IO.SearchOption.AllDirectories))
                {
                    var sep = System.IO.Path.DirectorySeparatorChar;
                    if (f.IndexOf(sep + "obj" + sep, StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf(sep + "bin" + sep, StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf(sep + ".git" + sep, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var t = System.IO.File.GetLastWriteTime(f);
                    if (t > best) best = t;
                }
            }
            catch { }
            return best;
        }
    }
}
