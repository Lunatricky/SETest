using System;
using System.Collections.Generic;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Where a recipe block item reads its tag (RecipeBlock.TagIn): the block name, the Custom Data, either, or both.</summary>
    public enum TagLocation { Name, CustomData, Either, Both }

    /// <summary>How a Custom Data tag is matched: a whole line (the default) or text anywhere in the Custom Data.</summary>
    public enum CdMatch { Line, Contains }

    /// <summary>
    /// Tags in Custom Data. A tag is a whole line, compared exactly like Flight Systems' StaticConnectorStamp.HasExactLine:
    /// lines split on '\n', a trailing '\r' dropped, then an ordinal (case-sensitive) comparison with nothing trimmed from the data line.
    /// Appending never touches the existing text (same as StaticConnectorStamp.AppendExactLine) and is a no-op when the line is already there.
    /// </summary>
    public static class CdTags
    {
        public static bool HasExactLine(string data, string line)
        {
            if (string.IsNullOrEmpty(data) || string.IsNullOrEmpty(line)) return false;
            int i = 0;
            while (i <= data.Length)
            {
                int nl = data.IndexOf('\n', i), end = nl < 0 ? data.Length : nl, contentEnd = end;
                if (contentEnd > i && data[contentEnd - 1] == '\r') contentEnd--;
                if (contentEnd - i == line.Length && string.CompareOrdinal(data, i, line, 0, line.Length) == 0) return true;
                if (nl < 0) break;
                i = nl + 1;
            }
            return false;
        }

        /// <summary>Contains, ordinal (the scripts that read a tag with string.Contains).</summary>
        public static bool HasText(string data, string text)
        {
            return !string.IsNullOrEmpty(data) && !string.IsNullOrEmpty(text) && data.IndexOf(text, StringComparison.Ordinal) >= 0;
        }

        public static bool Has(string data, string tag, CdMatch how)
        {
            return how == CdMatch.Contains ? HasText(data, tag) : HasExactLine(data, tag);
        }

        /// <summary>data plus the tag as a new last line. Existing text is kept byte for byte.</summary>
        public static string AppendLine(string data, string line)
        {
            if (string.IsNullOrEmpty(data)) return line;
            if (data[data.Length - 1] == '\n') return data + line;
            return data + "\n" + line;
        }

        /// <summary>The recipe's tagIn / tagPrefer / cdMatch text to its enum; null/empty = the default. False for an unknown word.</summary>
        public static bool TryParseLocation(string s, out TagLocation loc)
        {
            loc = TagLocation.Name;
            if (string.IsNullOrWhiteSpace(s)) return true;
            switch (s.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", ""))
            {
                case "name": loc = TagLocation.Name; return true;
                case "customdata": case "cd": loc = TagLocation.CustomData; return true;
                case "either": loc = TagLocation.Either; return true;
                case "both": loc = TagLocation.Both; return true;
            }
            return false;
        }

        public static bool TryParseMatch(string s, out CdMatch m)
        {
            m = CdMatch.Line;
            if (string.IsNullOrWhiteSpace(s)) return true;
            switch (s.Trim().ToLowerInvariant())
            {
                case "line": m = CdMatch.Line; return true;
                case "contains": m = CdMatch.Contains; return true;
            }
            return false;
        }

        public static string Word(TagLocation l)
        {
            return l == TagLocation.CustomData ? "customData" : l.ToString().ToLowerInvariant();
        }
    }
}