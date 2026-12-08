using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// A group of scripts that are tested together, stored in settings.json, e.g.
    /// { "code": "MSL", "name": "Missile System", "members": ["MS", "MG", "TC"] }.
    /// Group blueprints are named TEST-&lt;group code&gt;-&lt;setup&gt;; a group push writes every member into the PBs carrying its pbTag.
    /// </summary>
    [DataContract]
    public class GroupDef
    {
        [DataMember(Name = "code", Order = 1)] public string Code;
        [DataMember(Name = "name", Order = 2)] public string Name;
        [DataMember(Name = "members", Order = 3)] public List<string> Members;
        [DataMember(Name = "notes", Order = 4, EmitDefaultValue = false)] public string Notes;
        /// <summary>Optional group recipe file (absolute, or relative to settings.json). Without one, the members' recipe.json setups are combined.</summary>
        [DataMember(Name = "recipe", Order = 5, EmitDefaultValue = false)] public string Recipe;

        public GroupDef() { Members = new List<string>(); }

        [OnDeserialized]
        void OnDeserialized(StreamingContext c) { if (Members == null) Members = new List<string>(); }

        public string CodeU { get { return (Code ?? "").Trim().ToUpperInvariant(); } }
        public string DisplayName { get { return string.IsNullOrWhiteSpace(Name) ? CodeU : Name.Trim(); } }

        public string Validate()
        {
            if (string.IsNullOrWhiteSpace(Code)) return "group code is missing";
            if (!Regex.IsMatch(Code.Trim(), @"^[A-Za-z0-9]{1,6}$")) return "group code must be 1-6 letters or digits";
            var m = (Members ?? new List<string>()).Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (m.Count < 2) return "a group needs at least two member codes";
            if (m.Any(x => string.Equals(x, Code.Trim(), StringComparison.OrdinalIgnoreCase))) return "a group cannot list itself as a member";
            return null;
        }

        public string RecipePath(AppSettings s)
        {
            if (string.IsNullOrWhiteSpace(Recipe)) return null;
            var r = AppSettings.Expand(Recipe.Trim());
            return Path.GetFullPath(Path.IsPathRooted(r) ? r : Path.Combine(s.SettingsDir, r));
        }

        public override string ToString() { return CodeU + " · " + DisplayName; }
    }
}
