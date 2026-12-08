using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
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

        static readonly Regex KeyLine = new Regex(@"^\s*(?<k>[^=;#\[\]][^=]*?)\s*=", RegexOptions.CultureInvariant);

        /// <summary>Key names in the body of one section (lines "Key=Value"), or null if the section is not there.</summary>
        public static List<string> KeysOf(string text, string section)
        {
            List<string> keys = null;
            bool inside = false;
            foreach (var line in SplitKeepEnds(text ?? ""))
            {
                var c = line.TrimEnd('\r', '\n');
                if (c.Trim() == "---") break;
                var m = Header.Match(c);
                if (m.Success) { inside = string.Equals(m.Groups["n"].Value.Trim(), section, StringComparison.OrdinalIgnoreCase); if (inside && keys == null) keys = new List<string>(); continue; }
                if (!inside) continue;
                var k = KeyLine.Match(c);
                if (k.Success) keys.Add(k.Groups["k"].Value.Trim());
            }
            return keys;
        }

        /// <summary>Key/value pairs of one section in file order (values trimmed), or null if the section is not there.</summary>
        public static List<KeyValuePair<string, string>> Pairs(string text, string section)
        {
            List<KeyValuePair<string, string>> res = null;
            bool inside = false;
            foreach (var line in SplitKeepEnds(text ?? ""))
            {
                var c = line.TrimEnd('\r', '\n');
                if (c.Trim() == "---") break;
                var m = Header.Match(c);
                if (m.Success) { inside = string.Equals(m.Groups["n"].Value.Trim(), section, StringComparison.OrdinalIgnoreCase); if (inside && res == null) res = new List<KeyValuePair<string, string>>(); continue; }
                if (!inside) continue;
                var k = KeyLine.Match(c);
                if (k.Success) res.Add(new KeyValuePair<string, string>(k.Groups["k"].Value.Trim(), c.Substring(c.IndexOf('=') + 1).Trim()));
            }
            return res;
        }

        /// <summary>Key/value pairs of an INI body without a header (a recipe customData text).</summary>
        public static List<KeyValuePair<string, string>> BodyPairs(string body)
        {
            var res = new List<KeyValuePair<string, string>>();
            foreach (var line in (body ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Split('\n'))
            {
                var k = KeyLine.Match(line);
                if (k.Success) res.Add(new KeyValuePair<string, string>(k.Groups["k"].Value.Trim(), line.Substring(line.IndexOf('=') + 1).Trim()));
            }
            return res;
        }

        public enum MergeResult { Unchanged, Added, KeysAdded, Replaced }

        /// <summary>
        /// Puts a section into INI text. If the section is missing it is added (before a "---" end marker if there is one, else at the end).
        /// If it exists: replace=false adds only the keys it does not have yet (existing values are kept);
        /// replace=true swaps the whole section for the new body. Everything else stays byte for byte. Uses \n line ends.
        /// </summary>
        public static string Merge(string text, string section, string body, bool replace, out MergeResult result, List<string> addedKeys = null)
        {
            text = text ?? "";
            section = section.Trim();
            var bodyLines = (body ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Split('\n').ToList();
            while (bodyLines.Count > 0 && bodyLines[bodyLines.Count - 1].Trim().Length == 0) bodyLines.RemoveAt(bodyLines.Count - 1);
            var newBlock = "[" + section + "]\n" + string.Concat(bodyLines.Select(l => l + "\n"));
            var existing = KeysOf(text, section);
            if (existing == null)
            {
                result = MergeResult.Added;
                if (addedKeys != null) foreach (var l in bodyLines) { var k = KeyLine.Match(l); if (k.Success) addedKeys.Add(k.Groups["k"].Value.Trim()); }
                var lines = SplitKeepEnds(text);
                int tail = lines.FindIndex(l => l.TrimEnd('\r', '\n').Trim() == "---");
                var head = tail < 0 ? text : string.Concat(lines.Take(tail));
                var rest = tail < 0 ? "" : string.Concat(lines.Skip(tail));
                var sep = head.Length == 0 ? "" : head.EndsWith("\n\n") || head.EndsWith("\r\n\r\n") ? "" : head.EndsWith("\n") ? "\n" : "\n\n";
                return head + sep + newBlock + (rest.Length > 0 ? "\n" + rest : "");
            }
            // locate the section's lines
            var all = SplitKeepEnds(text);
            int start = -1, end = all.Count;
            bool tailSeen = false;
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i].TrimEnd('\r', '\n');
                if (c.Trim() == "---") { if (start >= 0 && end == all.Count) end = i; tailSeen = true; break; }
                var m = Header.Match(c);
                if (!m.Success) continue;
                if (start >= 0) { end = i; break; }
                if (string.Equals(m.Groups["n"].Value.Trim(), section, StringComparison.OrdinalIgnoreCase)) start = i;
            }
            if (start < 0) { result = MergeResult.Unchanged; return text; }
            if (!tailSeen && end == all.Count) end = all.Count;
            // keep the blank lines that separate this section from the next one
            int bodyEnd = end;
            while (bodyEnd > start + 1 && all[bodyEnd - 1].Trim().Length == 0) bodyEnd--;
            var before = string.Concat(all.Take(start));
            var after = string.Concat(all.Skip(bodyEnd));
            var current = string.Concat(all.Skip(start).Take(bodyEnd - start));
            if (replace)
            {
                var block = newBlock;
                if (!current.EndsWith("\n") && after.Length == 0) block = block.TrimEnd('\n');
                if (current == block) { result = MergeResult.Unchanged; return text; }
                result = MergeResult.Replaced;
                return before + block + after;
            }
            var missing = new List<string>();
            foreach (var l in bodyLines)
            {
                var k = KeyLine.Match(l);
                if (k.Success && !existing.Any(e => string.Equals(e, k.Groups["k"].Value.Trim(), StringComparison.OrdinalIgnoreCase))) missing.Add(l);
            }
            if (missing.Count == 0) { result = MergeResult.Unchanged; return text; }
            if (addedKeys != null) foreach (var l in missing) addedKeys.Add(KeyLine.Match(l).Groups["k"].Value.Trim());
            result = MergeResult.KeysAdded;
            var cur = current.EndsWith("\n") ? current : current + "\n";
            return before + cur + string.Concat(missing.Select(l => l + "\n")) + (current.EndsWith("\n") ? "" : "") + after;
        }
    }
}
