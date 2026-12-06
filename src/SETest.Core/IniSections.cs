using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SETest.Core
{
    /// <summary>
    /// Section-aware editing of INI text (MyIni style: [Section] headers, key=value lines).
    /// Removing a section removes its header line and every line up to the next header and leaves all other text
    /// (including a non-INI preamble before the first header, and anything after a "---" end marker) exactly as it was.
    /// </summary>
    public static class IniSections
    {
        static readonly Regex Header = new Regex(@"^\s*\[(?<n>.*)\]\s*$", RegexOptions.CultureInvariant);

        public static bool Matches(string name, IEnumerable<string> patterns)
        {
            if (patterns == null) return false;
            name = (name ?? "").Trim();
            foreach (var p in patterns)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                var pat = p.Trim();
                if (pat.IndexOfAny(new[] { '*', '?' }) < 0) { if (string.Equals(name, pat, StringComparison.OrdinalIgnoreCase)) return true; }
                else if (Regex.IsMatch(name, "^" + Regex.Escape(pat).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)) return true;
            }
            return false;
        }

        /// <summary>Lines with their terminators kept (\r\n, \n or \r).</summary>
        public static List<string> SplitKeepEnds(string text)
        {
            var lines = new List<string>();
            int i = 0;
            while (i < text.Length)
            {
                int j = i;
                while (j < text.Length && text[j] != '\r' && text[j] != '\n') j++;
                if (j < text.Length) { if (text[j] == '\r' && j + 1 < text.Length && text[j + 1] == '\n') j += 2; else j++; }
                lines.Add(text.Substring(i, j - i));
                i = j;
            }
            return lines;
        }

        public static List<string> SectionNames(string text)
        {
            var names = new List<string>();
            foreach (var line in SplitKeepEnds(text ?? ""))
            {
                var c = line.TrimEnd('\r', '\n');
                if (c.Trim() == "---") break;
                var m = Header.Match(c);
                if (m.Success) names.Add(m.Groups["n"].Value.Trim());
            }
            return names;
        }

        /// <summary>Returns the text without the sections matching patterns. removed receives the names of the removed sections.</summary>
        public static string Remove(string text, IEnumerable<string> patterns, List<string> removed)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            var plist = patterns == null ? new List<string>() : patterns.ToList();
            var sb = new StringBuilder(text.Length);
            bool dropping = false, tail = false;
            foreach (var line in SplitKeepEnds(text))
            {
                var c = line.TrimEnd('\r', '\n');
                if (!tail && c.Trim() == "---") { tail = true; dropping = false; }
                if (!tail)
                {
                    var m = Header.Match(c);
                    if (m.Success)
                    {
                        var name = m.Groups["n"].Value.Trim();
                        dropping = Matches(name, plist);
                        if (dropping) removed.Add(name);
                    }
                }
                if (!dropping) sb.Append(line);
            }
            var result = sb.ToString();
            if (removed.Count > 0 && result.Trim().Length == 0) return ""; // nothing left: clear the entry
            return result;
        }
    }
}
