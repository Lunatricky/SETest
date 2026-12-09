using System;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v12: the search of the Duplicates, History and Projections tabs: every word of the query must be in one of the texts (name, family, folder, why / action).</summary>
    public static class TabSearch
    {
        public static bool Matches(string query, params string[] texts)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            foreach (var word in query.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var hit = false;
                foreach (var t in texts)
                    if (!string.IsNullOrEmpty(t) && t.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) { hit = true; break; }
                if (!hit) return false;
            }
            return true;
        }
    }
}
