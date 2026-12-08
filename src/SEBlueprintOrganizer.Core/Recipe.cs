using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    // ---------------- recipe.json (next to a project's setest.json, or a group recipe file) ----------------

    [DataContract]
    public class RecipeItemBase
    {
        /// <summary>Default true. false = optional (recommended): a warning, not a failure.</summary>
        [DataMember(Name = "required", Order = 90, EmitDefaultValue = false)] public bool? Required;
        [DataMember(Name = "note", Order = 91, EmitDefaultValue = false)] public string Note;
        /// <summary>Script the item belongs to. Defaults to the recipe's code (for a group recipe: set it on items that write Custom Data or tags).</summary>
        [DataMember(Name = "code", Order = 0, EmitDefaultValue = false)] public string Code;
        /// <summary>Also look inside projector projections (grids a projector would print). Default false: only built grids count.</summary>
        [DataMember(Name = "inProjection", Order = 92, EmitDefaultValue = false)] public bool? InProjection;
        public bool IsRequired { get { return Required ?? true; } }
        public bool LooksInProjection { get { return InProjection == true; } }
    }

    /// <summary>A block the grid must have: by type (Cockpit, ShipConnector, Camera, ...), subtype, name, a tag in its name, a group, a grid.</summary>
    [DataContract]
    public class RecipeBlock : RecipeItemBase
    {
        [DataMember(Name = "type", Order = 1, EmitDefaultValue = false)] public string Type;
        [DataMember(Name = "subtype", Order = 2, EmitDefaultValue = false)] public string Subtype;
        /// <summary>Exact block name (case-insensitive).</summary>
        [DataMember(Name = "name", Order = 3, EmitDefaultValue = false)] public string Name;
        [DataMember(Name = "nameContains", Order = 4, EmitDefaultValue = false)] public string NameContains;
        /// <summary>Text the block carries, e.g. [FS_home]. Where it is looked for is tagIn (default: the block name).</summary>
        [DataMember(Name = "tag", Order = 5, EmitDefaultValue = false)] public string Tag;
        /// <summary>
        /// Where the script reads the tag: "name" (default: text in the block name), "customData" (a whole line of the Custom Data, exact, like
        /// FS StaticConnectorStamp.HasExactLine), "either" (name or Custom Data passes) or "both" (both must pass). Match where the script reads it.
        /// When set, Apply setup writes a missing tag into the existing block (required items only; never creates a block).
        /// </summary>
        [DataMember(Name = "tagIn", Order = 9, EmitDefaultValue = false)] public string TagIn;
        /// <summary>For tagIn "either": where Apply setup writes a missing tag, "name" (default) or "customData".</summary>
        [DataMember(Name = "tagPrefer", Order = 10, EmitDefaultValue = false)] public string TagPrefer;
        /// <summary>How the Custom Data tag is matched: "line" (default, a whole line) or "contains" (text anywhere, for scripts that use string.Contains).</summary>
        [DataMember(Name = "cdMatch", Order = 11, EmitDefaultValue = false)] public string CdMatchMode;
        /// <summary>Block group the block must be in.</summary>
        [DataMember(Name = "group", Order = 6, EmitDefaultValue = false)] public string Group;
        /// <summary>Grid (DisplayName) the block must be on.</summary>
        [DataMember(Name = "grid", Order = 7, EmitDefaultValue = false)] public string Grid;
        /// <summary>How many must match (default 1).</summary>
        [DataMember(Name = "count", Order = 8, EmitDefaultValue = false)] public int Count;
    }

    [DataContract]
    public class RecipeGroup : RecipeItemBase
    {
        [DataMember(Name = "name", Order = 1)] public string Name;
        [DataMember(Name = "minBlocks", Order = 2, EmitDefaultValue = false)] public int MinBlocks;
    }

    [DataContract]
    public class RecipeGrid : RecipeItemBase
    {
        [DataMember(Name = "name", Order = 1)] public string Name;
        /// <summary>true = must be a station, false = must be a ship, missing = either.</summary>
        [DataMember(Name = "static", Order = 2, EmitDefaultValue = false)] public bool? Static;
    }

    /// <summary>A programmable block must carry the script's pbTag. pbName says which PB Apply setup tags when none carries it yet.</summary>
    [DataContract]
    public class RecipePbTag : RecipeItemBase
    {
        [DataMember(Name = "pbName", Order = 1, EmitDefaultValue = false)] public string PbName;
    }

    /// <summary>
    /// One INI section of Custom Data, written into the PB(s) carrying the script's tag (or the blocks named blockName).
    /// The section must be one the script owns in its setest.json.
    /// </summary>
    [DataContract]
    public class RecipeCustomData : RecipeItemBase
    {
        [DataMember(Name = "section", Order = 1)] public string Section;
        /// <summary>Section body (key=value lines, \n separated), without the [Section] header.</summary>
        [DataMember(Name = "text", Order = 2, EmitDefaultValue = false)] public string Text;
        [DataMember(Name = "blockName", Order = 3, EmitDefaultValue = false)] public string BlockName;
    }

    /// <summary>A section the script's PB must NOT have at the start of a test (e.g. [GPS Library]); push --clear-customdata removes it.</summary>
    [DataContract]
    public class RecipeAbsent : RecipeItemBase
    {
        [DataMember(Name = "section", Order = 1)] public string Section;
    }

    [DataContract]
    public class RecipeSidecar
    {
        [DataMember(Name = "family", Order = 1, EmitDefaultValue = false)] public string Family;
        [DataMember(Name = "tags", Order = 2, EmitDefaultValue = false)] public List<string> Tags;
    }

    [DataContract]
    public class RecipeSetup
    {
        [DataMember(Name = "description", Order = 1, EmitDefaultValue = false)] public string Description;
        [DataMember(Name = "blocks", Order = 2, EmitDefaultValue = false)] public List<RecipeBlock> Blocks;
        [DataMember(Name = "groups", Order = 3, EmitDefaultValue = false)] public List<RecipeGroup> Groups;
        [DataMember(Name = "grids", Order = 4, EmitDefaultValue = false)] public List<RecipeGrid> Grids;
        [DataMember(Name = "pbTags", Order = 5, EmitDefaultValue = false)] public List<RecipePbTag> PbTags;
        [DataMember(Name = "customData", Order = 6, EmitDefaultValue = false)] public List<RecipeCustomData> CustomData;
        [DataMember(Name = "absentSections", Order = 7, EmitDefaultValue = false)] public List<RecipeAbsent> AbsentSections;
        [DataMember(Name = "sidecar", Order = 8, EmitDefaultValue = false)] public RecipeSidecar Sidecar;
        [DataMember(Name = "notes", Order = 9, EmitDefaultValue = false)] public string Notes;

        [OnDeserialized] void OnDeserialized(StreamingContext c) { Fix(); }
        public void Fix()
        {
            if (Blocks == null) Blocks = new List<RecipeBlock>();
            if (Groups == null) Groups = new List<RecipeGroup>();
            if (Grids == null) Grids = new List<RecipeGrid>();
            if (PbTags == null) PbTags = new List<RecipePbTag>();
            if (CustomData == null) CustomData = new List<RecipeCustomData>();
            if (AbsentSections == null) AbsentSections = new List<RecipeAbsent>();
            Blocks.RemoveAll(x => x == null); Groups.RemoveAll(x => x == null); Grids.RemoveAll(x => x == null);
            PbTags.RemoveAll(x => x == null); CustomData.RemoveAll(x => x == null); AbsentSections.RemoveAll(x => x == null);
        }

        IEnumerable<RecipeItemBase> All
        {
            get { return Blocks.Cast<RecipeItemBase>().Concat(Groups).Concat(Grids).Concat(PbTags).Concat(CustomData).Concat(AbsentSections); }
        }

        public void DefaultCode(string code) { foreach (var i in All) if (string.IsNullOrWhiteSpace(i.Code)) i.Code = code; }

        public void AddFrom(RecipeSetup o)
        {
            Blocks.AddRange(o.Blocks); Groups.AddRange(o.Groups); Grids.AddRange(o.Grids); PbTags.AddRange(o.PbTags);
            CustomData.AddRange(o.CustomData); AbsentSections.AddRange(o.AbsentSections);
            if (o.Sidecar != null)
            {
                if (Sidecar == null) Sidecar = new RecipeSidecar();
                if (string.IsNullOrWhiteSpace(Sidecar.Family)) Sidecar.Family = o.Sidecar.Family;
                Sidecar.Tags = (Sidecar.Tags ?? new List<string>()).Concat(o.Sidecar.Tags ?? new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            if (string.IsNullOrWhiteSpace(Description)) Description = o.Description;
        }

        public HashSet<string> Codes
        {
            get { return new HashSet<string>(All.Select(i => (i.Code ?? "").Trim().ToUpperInvariant()).Where(c => c.Length > 0), StringComparer.OrdinalIgnoreCase); }
        }
    }

    [DataContract]
    public class Recipe
    {
        public const string FileName = "recipe.json";
        [DataMember(Name = "code", Order = 1, EmitDefaultValue = false)] public string Code;
        [DataMember(Name = "name", Order = 2, EmitDefaultValue = false)] public string Name;
        [DataMember(Name = "setups", Order = 3)] public Dictionary<string, RecipeSetup> Setups;
        public string Path;

        [OnDeserialized] void OnDeserialized(StreamingContext c) { Fix(); }
        void Fix()
        {
            var d = new Dictionary<string, RecipeSetup>(StringComparer.OrdinalIgnoreCase);
            if (Setups != null) foreach (var kv in Setups) if (kv.Value != null && !string.IsNullOrWhiteSpace(kv.Key)) { kv.Value.Fix(); d[kv.Key.Trim()] = kv.Value; }
            Setups = d;
        }

        static DataContractJsonSerializer Ser() { return new DataContractJsonSerializer(typeof(Recipe), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }); }

        public static Recipe Load(string path)
        {
            var json = File.ReadAllText(path); // drops a BOM
            Recipe r;
            using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json))) r = (Recipe)Ser().ReadObject(ms);
            if (r == null) throw new InvalidDataException("empty recipe");
            r.Path = path;
            if (r.Setups == null) r.Setups = new Dictionary<string, RecipeSetup>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(r.Code)) foreach (var s in r.Setups.Values) s.DefaultCode(r.Code.Trim().ToUpperInvariant());
            return r;
        }

        public string ToJson()
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    Ser().WriteObject(w, this);
                return Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/") + Environment.NewLine;
            }
        }

        /// <summary>Picks a setup: exact name, else "default", else the only one.</summary>
        public RecipeSetup Pick(string setup, out string chosen)
        {
            RecipeSetup s;
            chosen = null;
            if (!string.IsNullOrWhiteSpace(setup) && Setups.TryGetValue(setup.Trim(), out s)) { chosen = setup.Trim(); return s; }
            if (Setups.TryGetValue("default", out s)) { chosen = "default"; return s; }
            if (Setups.Count == 1 && string.IsNullOrWhiteSpace(setup)) { chosen = Setups.Keys.First(); return Setups.Values.First(); }
            return null;
        }
    }

    /// <summary>Where a recipe comes from and the setup chosen for a blueprint.</summary>
    public class ResolvedRecipe
    {
        public string Target;           // project or group code
        public bool IsGroup;
        public string SetupName;
        public RecipeSetup Setup;
        public List<string> Sources = new List<string>();   // recipe files used
        public List<string> Problems = new List<string>();  // recipe errors (bad section, unknown code)
        public List<string> SetupNames = new List<string>(); // available setups
    }

    public static class Recipes
    {
        public static string PathFor(Project p) { return Path.Combine(p.Folder, Recipe.FileName); }

        /// <summary>Code from TEST-&lt;code&gt;-&lt;setup&gt;, and the setup part.</summary>
        public static bool SplitTestName(string prefix, string name, out string code, out string setup)
        {
            code = setup = null;
            prefix = prefix ?? "TEST-";
            if (name == null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            var rest = name.Substring(prefix.Length);
            int i = rest.IndexOf('-');
            if (i <= 0) return false;
            code = rest.Substring(0, i).ToUpperInvariant(); setup = rest.Substring(i + 1);
            return setup.Length > 0;
        }

        /// <summary>
        /// Recipe for a project or group code. A group uses its own recipe file if settings.json names one,
        /// otherwise the members' recipe.json setups with the same name are combined.
        /// </summary>
        public static ResolvedRecipe Resolve(AppSettings s, string code, string setup)
        {
            var rr = new ResolvedRecipe { Target = (code ?? "").Trim().ToUpperInvariant() };
            var g = s.FindGroup(rr.Target);
            var p = g == null ? s.Find(rr.Target) : null;
            if (g == null && p == null) { rr.Problems.Add("'" + code + "' is not an open project or a group"); return rr; }
            var merged = new RecipeSetup(); merged.Fix();
            bool any = false;
            Action<Recipe, string> take = (rec, defCode) =>
            {
                rr.SetupNames.AddRange(rec.Setups.Keys.Where(k => !rr.SetupNames.Contains(k, StringComparer.OrdinalIgnoreCase)));
                string chosen;
                var st = rec.Pick(setup, out chosen);
                if (st == null) return;
                st.DefaultCode(defCode);
                merged.AddFrom(st);
                if (rr.SetupName == null) rr.SetupName = chosen;
                rr.Sources.Add(rec.Path + " (setup " + chosen + ")");
                any = true;
            };
            if (g != null)
            {
                rr.IsGroup = true;
                var gp = g.RecipePath(s);
                if (gp != null)
                {
                    if (!File.Exists(gp)) rr.Problems.Add("group recipe not found: " + gp);
                    else try { take(Recipe.Load(gp), null); } catch (Exception ex) { rr.Problems.Add(gp + ": " + ex.Message); }
                }
                else
                {
                    var missing = new List<string>();
                    foreach (var m in s.Members(g, missing))
                    {
                        var path = PathFor(m);
                        if (!File.Exists(path)) continue;
                        try { take(Recipe.Load(path), m.Code); } catch (Exception ex) { rr.Problems.Add(path + ": " + ex.Message); }
                    }
                    foreach (var m in missing) rr.Problems.Add("member " + m + " is not an open project");
                }
            }
            else
            {
                var path = PathFor(p);
                if (File.Exists(path)) { try { take(Recipe.Load(path), p.Code); } catch (Exception ex) { rr.Problems.Add(path + ": " + ex.Message); } }
                else rr.Problems.Add("no " + Recipe.FileName + " in " + p.Folder);
            }
            if (!any)
            {
                if (rr.SetupNames.Count > 0) rr.Problems.Add("no setup '" + (setup ?? "") + "' (available: " + string.Join(", ", rr.SetupNames) + "); use --setup NAME");
                return rr;
            }
            rr.Setup = merged;
            // validate: every code known; Custom Data only in sections the script owns
            foreach (var c in merged.Codes) if (s.Find(c) == null) rr.Problems.Add("recipe item for " + c + ", which is not an open project");
            foreach (var cd in merged.CustomData)
            {
                var proj = s.Find(cd.Code);
                if (proj == null) continue;
                if (string.IsNullOrWhiteSpace(cd.Section)) { rr.Problems.Add(proj.Code + ": a customData item has no section"); continue; }
                if (!proj.Owns(cd.Section)) rr.Problems.Add(proj.Code + " does not own Custom Data section [" + cd.Section + "] (not in its setest.json customData), so the recipe may not write it");
            }
            return rr;
        }
    }

    // ---------------- Check setup ----------------

    public enum CheckKind { Block, Group, Grid, PbTag, CustomData, Absent }

    public class CheckItem
    {
        public CheckKind Kind;
        public string Code;
        public bool Required;
        public bool Ok;
        /// <summary>Apply setup will make this OK (tag or Custom Data).</summary>
        public bool Fixable;
        public string What, Found, Note;
        public string Mark { get { return Ok ? "OK" : Fixable ? "WILL WRITE" : Required ? "MISSING" : "optional missing"; } }
        public override string ToString() { return (Ok ? "✓ " : Fixable ? "→ " : Required ? "✗ " : "○ ") + What + (string.IsNullOrEmpty(Found) ? "" : " — " + Found) + (Required ? "" : " (optional)"); }
    }

    public class PlannedTag { public string Code, Tag; public int PbIndex; public string PbName; }
    /// <summary>A tag Apply setup writes into one existing block (not a PB tag): into its name, its Custom Data, or both.</summary>
    public class PlannedBlockTag
    {
        public string Code, Tag, Label, BlockType, BlockName;
        public int Ordinal;               // BlockInfo.Ordinal = index in BlueprintFile.AllBlocks()
        public bool WriteName, WriteCd;
        public CdMatch Match;
        public string Where { get { return (WriteName ? "name" : "") + (WriteName && WriteCd ? " + " : "") + (WriteCd ? "Custom Data line" : ""); } }
    }

    public class PlannedCd
    {
        public string Code, Section, Body, Label;
        public int PbIndex = -1;     // PB target, or -1 when BlockName is used
        public string BlockName;
        public IniSections.MergeResult Result;
        public List<string> Keys = new List<string>();
    }

    public class SetupReport
    {
        public string Blueprint, Dir, Target, SetupName, Description, Error;
        public bool IsGroup;
        public List<string> Sources = new List<string>();
        public List<string> Problems = new List<string>();
        public List<CheckItem> Items = new List<CheckItem>();
        public List<PlannedTag> Tags = new List<PlannedTag>();
        public List<PlannedCd> CustomData = new List<PlannedCd>();
        public List<PlannedBlockTag> BlockTags = new List<PlannedBlockTag>();
        public Sidecar SidecarBefore, SidecarAfter;
        public bool SidecarChanges;
        public int RequiredMissing { get { return Items.Count(i => i.Required && !i.Ok && !i.Fixable); } }
        public int OptionalMissing { get { return Items.Count(i => !i.Required && !i.Ok && !i.Fixable); } }
        public bool WritesSbc { get { return Tags.Count > 0 || CustomData.Count > 0 || BlockTags.Count > 0; } }
        public bool HasWrites { get { return WritesSbc || SidecarChanges; } }
    }

    public class SetupOptions
    {
        public string Code;            // project or group; default from TEST-<code>-<setup>
        public string Setup;           // default from the blueprint name
        public bool ReplaceCustomData; // replace whole sections instead of adding missing keys
        /// <summary>code -> PB index to tag when no PB carries the code's tag (CLI --tag MS=#3, or the window's picker).</summary>
        public Dictionary<string, List<int>> TagPicks = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
    }

    public static class SetupChecker
    {
        static readonly Dictionary<string, string[]> Aliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "PB", new[] { "MyProgrammableBlock" } }, { "ProgrammableBlock", new[] { "MyProgrammableBlock" } },
            { "Connector", new[] { "ShipConnector" } }, { "Camera", new[] { "CameraBlock" } },
            { "LCD", new[] { "TextPanel", "LCDPanelsBlock" } }, { "TextPanel", new[] { "TextPanel" } },
            { "Timer", new[] { "TimerBlock" } }, { "Sensor", new[] { "SensorBlock" } }, { "Merge", new[] { "MergeBlock" } },
            { "Thruster", new[] { "Thrust" } }, { "Battery", new[] { "BatteryBlock" } }, { "Antenna", new[] { "RadioAntenna" } },
            { "Beacon", new[] { "Beacon" } }, { "Welder", new[] { "ShipWelder" } }, { "Grinder", new[] { "ShipGrinder" } },
            { "Remote", new[] { "RemoteControl" } }, { "RemoteControl", new[] { "RemoteControl" } },
            { "Cockpit", new[] { "Cockpit" } }, { "Seat", new[] { "Cockpit" } }, { "Gyro", new[] { "Gyro" } },
            { "Turret", new[] { "LargeGatlingTurret", "LargeMissileTurret", "InteriorTurret", "TurretControlBlock" } },
            { "Warhead", new[] { "Warhead" } }, { "Rotor", new[] { "MotorAdvancedStator", "MotorStator" } }, { "Hinge", new[] { "MotorAdvancedStator" } },
            { "Piston", new[] { "ExtendedPistonBase", "PistonBase" } }, { "LandingGear", new[] { "LandingGear" } }, { "Projector", new[] { "Projector" } },
            { "EventController", new[] { "EventControllerBlock" } }, { "AIFlight", new[] { "FlightMovementBlock" } }, { "AIOffensive", new[] { "OffensiveCombatBlock" } },
        };

        public static bool TypeMatches(string blockType, string want)
        {
            if (string.IsNullOrWhiteSpace(want)) return true;
            want = want.Trim();
            if (want.StartsWith("MyObjectBuilder_")) want = want.Substring("MyObjectBuilder_".Length);
            if (string.Equals(blockType, want, StringComparison.OrdinalIgnoreCase)) return true;
            string[] al;
            if (Aliases.TryGetValue(want, out al) && al.Any(a => string.Equals(blockType, a, StringComparison.OrdinalIgnoreCase))) return true;
            return blockType != null && blockType.EndsWith(want, StringComparison.OrdinalIgnoreCase);
        }

        static bool Has(string hay, string needle) { return hay != null && needle != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0; }

        static string Describe(RecipeBlock b)
        {
            var parts = new List<string>();
            parts.Add(string.IsNullOrWhiteSpace(b.Type) ? "Block" : b.Type.Trim());
            if (!string.IsNullOrWhiteSpace(b.Subtype)) parts.Add("subtype " + b.Subtype);
            if (!string.IsNullOrWhiteSpace(b.Name)) parts.Add("“" + b.Name + "”");
            if (!string.IsNullOrWhiteSpace(b.NameContains)) parts.Add("name containing “" + b.NameContains + "”");
            if (!string.IsNullOrWhiteSpace(b.Tag))
            {
                TagLocation l; CdTags.TryParseLocation(b.TagIn, out l);
                parts.Add("tagged " + b.Tag.Trim() + (b.TagIn == null || l == TagLocation.Name ? "" : l == TagLocation.CustomData ? " (in Custom Data)" : l == TagLocation.Either ? " (in name or Custom Data)" : " (in name and Custom Data)"));
            }
            if (!string.IsNullOrWhiteSpace(b.Group)) parts.Add("in group " + b.Group);
            if (!string.IsNullOrWhiteSpace(b.Grid)) parts.Add("on grid “" + b.Grid + "”");
            var n = b.Count > 1 ? b.Count + " × " : "";
            return n + string.Join(" ", parts);
        }

        /// <summary>
        /// Exact name match (case-insensitive). When the item has a tag, the name with that tag taken out also matches, so an item
        /// { name: "Foo", tag: "[X]" } still finds the block after Apply setup renamed it "Foo [X]".
        /// </summary>
        static bool NameIs(string blockName, string want, string tag)
        {
            var n = (blockName ?? "").Trim(); var w = want.Trim();
            if (string.Equals(n, w, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(tag)) return false;
            int i = n.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            var stripped = System.Text.RegularExpressions.Regex.Replace(n.Remove(i, tag.Length), @"\s+", " ").Trim();
            return string.Equals(stripped, System.Text.RegularExpressions.Regex.Replace(w, @"\s+", " "), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Which tag locations a block has, for the report: "tag in name: no; line in Custom Data: yes".</summary>
        static string TagState(BlockInfo b, TagLocation loc, CdMatch cdm, bool inName, bool inCd)
        {
            var cdWord = cdm == CdMatch.Contains ? "text in Custom Data" : "line in Custom Data";
            var cd = b.CustomDataNotScanned ? cdWord + ": not scanned (projector)" : cdWord + ": " + (inCd ? "yes" : "no");
            var nm = "tag in name: " + (inName ? "yes" : "no");
            return loc == TagLocation.Name ? nm : loc == TagLocation.CustomData ? cd : nm + "; " + cd;
        }

        static string Where(BlueprintScanResult scan, BlockInfo b) { var g = scan.Grids[b.Grid]; return b.Label + (b.PbIndex >= 0 ? " (#" + b.PbIndex + ")" : "") + " · " + (g.Label ?? g.Name); }

        /// <summary>Read-only. Finds what the recipe asks for and plans what Apply setup would write.</summary>
        public static SetupReport Check(AppSettings s, string dir, SetupOptions o, Sidecar sidecar = null, BlueprintScanResult scan = null)
        {
            dir = dir.TrimEnd('\\', '/');
            var name = Path.GetFileName(dir);
            var rep = new SetupReport { Blueprint = name, Dir = dir };
            o = o ?? new SetupOptions();
            string code = o.Code, setup = o.Setup, c2, s2;
            if (Recipes.SplitTestName(s.TestPrefix, name, out c2, out s2)) { if (code == null) code = c2; if (setup == null) setup = s2; }
            if (code == null && sidecar != null && sidecar.Scripts.Count > 0)
            {
                var grp = s.Groups.FirstOrDefault(g => g.Members.Count == sidecar.Scripts.Count && g.Members.All(m => sidecar.Scripts.Contains(m, StringComparer.OrdinalIgnoreCase)));
                code = grp != null ? grp.CodeU : sidecar.Scripts.Count == 1 ? sidecar.Scripts[0] : null;
            }
            if (code == null) { rep.Error = name + " is not named " + s.TestPrefix + "<code>-<setup>; pass the project or group code (--code FS or --group MSL)"; return rep; }
            var rr = Recipes.Resolve(s, code, setup);
            rep.Target = rr.Target; rep.IsGroup = rr.IsGroup; rep.SetupName = rr.SetupName; rep.Sources = rr.Sources; rep.Problems = rr.Problems;
            if (rr.Setup == null) { rep.Error = string.Join("; ", rr.Problems); return rep; }
            var st = rr.Setup;
            rep.Description = st.Description;
            scan = scan ?? BlueprintScan.Read(dir);
            if (scan.Error != null) { rep.Error = "could not read " + name + ": " + scan.Error; return rep; }
            if (sidecar == null) { string err; sidecar = Sidecar.TryLoad(dir, out err); if (err != null) rep.Problems.Add(err); }
            rep.SidecarBefore = sidecar;
            var blocks = scan.AllBlocks.ToList();
            var pbs = blocks.Where(b => b.PbIndex >= 0).OrderBy(b => b.PbIndex).ToList();

            // grids
            foreach (var g in st.Grids)
            {
                var hit = scan.Grids.FirstOrDefault(x => (!x.Projected || g.LooksInProjection) && string.Equals(x.Name, g.Name, StringComparison.OrdinalIgnoreCase));
                var ci = new CheckItem { Kind = CheckKind.Grid, Code = g.Code, Required = g.IsRequired, Note = g.Note, What = "Grid “" + g.Name + "”" + (g.Static == true ? " (station)" : g.Static == false ? " (ship)" : "") };
                if (hit == null) ci.Found = "not found (grids: " + string.Join(", ", scan.Grids.Where(x => !x.Projected || g.LooksInProjection).Select(x => x.Name).Distinct().Take(6)) + ")";
                else if (g.Static.HasValue && hit.IsStatic != g.Static.Value) ci.Found = "found, but it is a " + (hit.IsStatic ? "station" : "ship");
                else { ci.Ok = true; ci.Found = hit.IsStatic ? "station" : "ship"; }
                rep.Items.Add(ci);
            }
            // block groups
            var groupNames = scan.GroupNames;
            foreach (var g in st.Groups)
            {
                var ci = new CheckItem { Kind = CheckKind.Group, Code = g.Code, Required = g.IsRequired, Note = g.Note, What = "Group " + g.Name };
                var gl = g.LooksInProjection ? scan.Grids : scan.Grids.Where(x => !x.Projected).ToList();
                int n = gl.Sum(x => { List<int[]> p; return x.Groups.TryGetValue(g.Name ?? "", out p) ? p.Count : 0; });
                int need = Math.Max(1, g.MinBlocks);
                if (!gl.Any(x => x.Groups.ContainsKey(g.Name ?? ""))) ci.Found = "not found";
                else if (n < need) ci.Found = n + " block(s), needs " + need;
                else { ci.Ok = true; ci.Found = n + " block(s)"; }
                rep.Items.Add(ci);
            }
            // PB tags (and which PB Apply would tag)
            var plannedTagged = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in st.PbTags)
            {
                var proj = s.Find(t.Code);
                if (proj == null) continue;
                var tag = proj.PbTag;
                var ci = new CheckItem { Kind = CheckKind.PbTag, Code = proj.Code, Required = t.IsRequired, Note = t.Note, What = "PB tagged " + tag };
                var tagged = pbs.Where(b => Has(b.Name, tag)).ToList();
                if (tagged.Count > 0) { ci.Ok = true; ci.Found = string.Join(", ", tagged.Select(b => Where(scan, b))); plannedTagged[proj.Code] = tagged.Select(b => b.PbIndex).ToList(); }
                else
                {
                    List<int> picks;
                    var targets = new List<BlockInfo>();
                    if (o.TagPicks.TryGetValue(proj.Code, out picks))
                    {
                        targets = picks.Select(i => pbs.FirstOrDefault(b => b.PbIndex == i)).Where(b => b != null).ToList();
                        // a picked live PB brings its copies inside projector projections (same name), as push does
                        var names = new HashSet<string>(targets.Where(b => !scan.Grids[b.Grid].Projected).Select(b => (b.Name ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
                        targets.AddRange(pbs.Where(b => scan.Grids[b.Grid].Projected && !targets.Contains(b) && b.Name != null && names.Contains(b.Name.Trim())));
                    }
                    else if (!string.IsNullOrWhiteSpace(t.PbName))
                    {
                        var exact = pbs.Where(b => string.Equals(b.Name, t.PbName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                        targets = exact.Count > 0 ? exact : pbs.Where(b => Has(b.Name, t.PbName.Trim())).ToList();
                        // the live PB plus its copies inside projections is one target; two live matches is ambiguous: ask
                        int live = targets.Count(b => !scan.Grids[b.Grid].Projected);
                        if (live > 1 || (live == 0 && targets.Count > 1)) targets = new List<BlockInfo>();
                    }
                    if (targets.Count > 0)
                    {
                        ci.Fixable = true;
                        ci.Found = "will tag " + string.Join(", ", targets.Select(b => Where(scan, b)));
                        foreach (var b in targets) rep.Tags.Add(new PlannedTag { Code = proj.Code, Tag = tag, PbIndex = b.PbIndex, PbName = b.Name ?? b.Label });
                        plannedTagged[proj.Code] = targets.Select(b => b.PbIndex).ToList();
                    }
                    else ci.Found = "no PB carries " + tag + (pbs.Count == 0 ? " (no programmable blocks)" : "; choose one (--tag " + proj.Code + "=#N, PBs: " + string.Join(", ", pbs.Take(8).Select(b => "#" + b.PbIndex + " " + (b.Name ?? "Programmable Block"))) + (pbs.Count > 8 ? ", …" : "") + ")");
                }
                rep.Items.Add(ci);
            }
            // blocks
            foreach (var rb in st.Blocks)
            {
                var ci = new CheckItem { Kind = CheckKind.Block, Code = rb.Code, Required = rb.IsRequired, Note = rb.Note, What = Describe(rb) };
                var tagCode = string.IsNullOrWhiteSpace(rb.Tag) ? null : rb.Tag.Trim();
                TagLocation loc, prefer; CdMatch cdm; string bad = null;
                if (!CdTags.TryParseLocation(rb.TagIn, out loc)) bad = "tagIn “" + rb.TagIn + "” is not one of name, customData, either, both";
                else if (!CdTags.TryParseLocation(rb.TagPrefer, out prefer) || prefer == TagLocation.Either || prefer == TagLocation.Both) bad = "tagPrefer “" + rb.TagPrefer + "” is not name or customData";
                else if (!CdTags.TryParseMatch(rb.CdMatchMode, out cdm)) bad = "cdMatch “" + rb.CdMatchMode + "” is not line or contains";
                else if (tagCode == null && (rb.TagIn != null || rb.TagPrefer != null || rb.CdMatchMode != null)) bad = "tagIn / tagPrefer / cdMatch need a tag";
                if (bad != null) { ci.Found = bad; rep.Problems.Add((rb.Code ?? "?") + ": " + bad + " (" + ci.What + ")"); rep.Items.Add(ci); continue; }
                CdTags.TryParseLocation(rb.TagPrefer, out prefer); CdTags.TryParseMatch(rb.CdMatchMode, out cdm);
                var cands = blocks.Where(b =>
                    (rb.LooksInProjection || !scan.Grids[b.Grid].Projected)
                    && TypeMatches(b.Type, rb.Type)
                    && (string.IsNullOrWhiteSpace(rb.Subtype) || Has(b.Subtype, rb.Subtype.Trim()))
                    && (string.IsNullOrWhiteSpace(rb.Name) || NameIs(b.Name, rb.Name, tagCode))
                    && (string.IsNullOrWhiteSpace(rb.NameContains) || Has(b.Name, rb.NameContains.Trim()) || (b.PbIndex >= 0 && rep.Tags.Any(pt => pt.PbIndex == b.PbIndex && Has(pt.Tag, rb.NameContains.Trim()))))
                    && (string.IsNullOrWhiteSpace(rb.Group) || scan.InGroup(b, rb.Group.Trim()))
                    && (string.IsNullOrWhiteSpace(rb.Grid) || string.Equals(scan.Grids[b.Grid].Name, rb.Grid.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
                // where the tag is: the name (a PB that Apply will tag counts), the Custom Data (whole line, or text for cdMatch contains)
                Func<BlockInfo, bool> inName = b => tagCode != null && (Has(b.Name, tagCode) || (b.PbIndex >= 0 && rep.Tags.Any(pt => pt.PbIndex == b.PbIndex && string.Equals(pt.Tag, tagCode, StringComparison.OrdinalIgnoreCase))));
                Func<BlockInfo, bool> inCd = b => tagCode != null && !b.CustomDataNotScanned && CdTags.Has(b.CustomData, tagCode, cdm);
                Func<BlockInfo, bool> passes = b => tagCode == null
                    || (loc == TagLocation.Name ? inName(b) : loc == TagLocation.CustomData ? inCd(b) : loc == TagLocation.Either ? inName(b) || inCd(b) : inName(b) && inCd(b));
                var hits = cands.Where(passes).ToList();
                var misses = cands.Where(b => !passes(b)).ToList();
                int need = Math.Max(1, rb.Count);
                if (hits.Count >= need) { ci.Ok = true; ci.Found = string.Join(", ", hits.Take(3).Select(b => Where(scan, b))) + (hits.Count > 3 ? " +" + (hits.Count - 3) + " more" : ""); }
                else
                {
                    var found = hits.Count == 0 ? "" : "only " + hits.Count + " of " + need + ": " + string.Join(", ", hits.Select(b => Where(scan, b)));
                    if (tagCode != null && misses.Count > 0 && rb.TagIn != null && !rb.IsRequired && misses.Count > 3)
                        found += (found.Length > 0 ? "; " : "") + "none of the " + misses.Count + " candidate blocks has the tag (" + (loc == TagLocation.Name ? "name" : loc == TagLocation.CustomData ? (cdm == CdMatch.Contains ? "text in Custom Data" : "line in Custom Data") : loc == TagLocation.Either ? "name or Custom Data" : "name and Custom Data") + ")";
                    else if (tagCode != null && misses.Count > 0 && rb.TagIn != null)
                    {
                        var m = string.Join(", ", misses.Take(4).Select(b => Where(scan, b) + " [" + TagState(b, loc, cdm, inName(b), inCd(b)) + "]")) + (misses.Count > 4 ? " +" + (misses.Count - 4) + " more" : "");
                        found += (found.Length > 0 ? "; " : "") + "without the tag: " + m;
                    }
                    else if (hits.Count == 0) found = "not found";
                    ci.Found = found;
                    // plan the write: only for an item that says where its tag goes (tagIn), is required, and only into blocks that exist
                    if (rb.TagIn != null && rb.IsRequired && tagCode != null && misses.Count > 0)
                    {
                        int deficit = need - hits.Count;
                        var partial = misses.Where(b => inName(b) || inCd(b)).ToList();
                        List<BlockInfo> pick = misses.Count == deficit ? misses : partial.Count == deficit ? partial : null;
                        if (pick == null) ci.Found += "; " + (misses.Count < deficit ? "not enough blocks to tag (SE Blueprint Organizer never creates blocks)" : misses.Count + " blocks could take it, so SE Blueprint Organizer will not guess: tag " + deficit + " yourself (or narrow the item with name / group / grid)");
                        else
                        {
                            var plan = new List<PlannedBlockTag>(); string why = null;
                            foreach (var b in pick)
                            {
                                bool canName = !string.IsNullOrEmpty(b.Name), canCd = !b.CustomDataNotScanned;
                                bool wName = false, wCd = false;
                                if (loc == TagLocation.Name) { wName = !inName(b); if (wName && !canName) why = Where(scan, b) + " has no custom name (name it in the game once)"; }
                                else if (loc == TagLocation.CustomData) { wCd = !inCd(b); if (wCd && !canCd) why = Where(scan, b) + " is a projector (its Custom Data is not scanned)"; }
                                else if (loc == TagLocation.Both)
                                {
                                    wName = !inName(b); wCd = !inCd(b);
                                    if (wName && !canName) why = Where(scan, b) + " has no custom name (name it in the game once)";
                                    else if (wCd && !canCd) why = Where(scan, b) + " is a projector (its Custom Data is not scanned)";
                                }
                                else // either: the preferred place, else the name, else the other one
                                {
                                    var order = prefer == TagLocation.CustomData ? new[] { true, false } : new[] { false, true };
                                    bool done = false;
                                    foreach (var cdFirst in order)
                                    {
                                        if (cdFirst && canCd) { wCd = true; done = true; break; }
                                        if (!cdFirst && canName) { wName = true; done = true; break; }
                                    }
                                    if (!done) why = Where(scan, b) + " has no custom name and its Custom Data is not scanned";
                                }
                                plan.Add(new PlannedBlockTag { Code = rb.Code, Tag = tagCode, Label = Where(scan, b), BlockType = b.Type, BlockName = b.Name, Ordinal = b.Ordinal, WriteName = wName, WriteCd = wCd, Match = cdm });
                            }
                            if (why != null) ci.Found += "; cannot write: " + why;
                            else
                            {
                                ci.Fixable = true;
                                rep.BlockTags.AddRange(plan);
                                ci.Found += "; will write " + string.Join(", ", plan.Select(p => tagCode + " into the " + p.Where + " of " + p.Label));
                            }
                        }
                    }
                }
                rep.Items.Add(ci);
            }
            // Custom Data sections
            foreach (var cd in st.CustomData)
            {
                var proj = s.Find(cd.Code);
                if (proj == null || string.IsNullOrWhiteSpace(cd.Section)) continue;
                var allowed = proj.Owns(cd.Section);
                var ci = new CheckItem { Kind = CheckKind.CustomData, Code = proj.Code, Required = cd.IsRequired, Note = cd.Note, What = "Custom Data [" + cd.Section.Trim() + "] in " + (string.IsNullOrWhiteSpace(cd.BlockName) ? "PB " + proj.PbTag : "“" + cd.BlockName.Trim() + "”") };
                if (!allowed) { ci.Found = "not written: " + proj.Code + " does not own this section (setest.json customData)"; rep.Items.Add(ci); continue; }
                List<BlockInfo> targets;
                if (!string.IsNullOrWhiteSpace(cd.BlockName)) targets = blocks.Where(b => string.Equals((b.Name ?? "").Trim(), cd.BlockName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                else { List<int> idx; targets = plannedTagged.TryGetValue(proj.Code, out idx) ? pbs.Where(b => idx.Contains(b.PbIndex)).ToList() : pbs.Where(b => Has(b.Name, proj.PbTag)).ToList(); }
                if (targets.Count == 0) { ci.Found = string.IsNullOrWhiteSpace(cd.BlockName) ? "no PB tagged " + proj.PbTag + " to write it into" : "no block named “" + cd.BlockName + "”"; rep.Items.Add(ci); continue; }
                var found = new List<string>(); bool allOk = true;
                foreach (var b in targets)
                {
                    IniSections.MergeResult mr; var keys = new List<string>();
                    IniSections.Merge(b.CustomData ?? "", cd.Section, cd.Text ?? "", o.ReplaceCustomData, out mr, keys);
                    var present = IniSections.KeysOf(b.CustomData ?? "", cd.Section) != null;
                    if (mr == IniSections.MergeResult.Unchanged) { found.Add(b.Label + ": present"); continue; }
                    if (!present) allOk = false;
                    rep.CustomData.Add(new PlannedCd
                    {
                        Code = proj.Code, Section = cd.Section.Trim(), Body = cd.Text ?? "", Label = Where(scan, b), PbIndex = b.PbIndex,
                        BlockName = b.PbIndex >= 0 ? null : b.Name, Result = mr, Keys = keys,
                    });
                    found.Add(b.Label + ": " + (mr == IniSections.MergeResult.Added ? "will add" : mr == IniSections.MergeResult.KeysAdded ? "will add " + keys.Count + " key(s)" : "will replace"));
                }
                ci.Ok = allOk && !rep.CustomData.Any(p => p.Section == cd.Section.Trim() && p.Code == proj.Code && p.Result == IniSections.MergeResult.Added);
                ci.Fixable = !ci.Ok;
                if (ci.Ok && rep.CustomData.Any(p => p.Section == cd.Section.Trim() && p.Code == proj.Code)) ci.Fixable = true; // present, but keys will be added
                ci.Found = string.Join("; ", found);
                rep.Items.Add(ci);
            }
            // sections that must not be there
            foreach (var ab in st.AbsentSections)
            {
                var proj = s.Find(ab.Code);
                if (proj == null || string.IsNullOrWhiteSpace(ab.Section)) continue;
                var ci = new CheckItem { Kind = CheckKind.Absent, Code = proj.Code, Required = ab.IsRequired, Note = ab.Note, What = "No [" + ab.Section.Trim() + "] in PB " + proj.PbTag };
                var with = pbs.Where(b => Has(b.Name, proj.PbTag) && IniSections.KeysOf(b.CustomData ?? "", ab.Section.Trim()) != null).ToList();
                if (with.Count == 0) { ci.Ok = true; ci.Found = "not there"; }
                else ci.Found = "present in " + string.Join(", ", with.Select(b => b.Label)) + " (push " + proj.Code + " --clear-customdata removes it)";
                rep.Items.Add(ci);
            }
            // sidecar
            var after = sidecar != null ? Sidecar.Parse(sidecar.ToJson()) : Sidecar.New(name, null, null, null);
            var codes = rep.IsGroup ? s.Members(s.FindGroup(rep.Target)).Select(m => m.Code).ToList() : new List<string> { rep.Target };
            foreach (var c in st.Codes) if (!codes.Contains(c, StringComparer.OrdinalIgnoreCase)) codes.Add(c);
            foreach (var c in codes) after.AddScript(c);
            if (st.Sidecar != null)
            {
                if (!string.IsNullOrWhiteSpace(st.Sidecar.Family) && (sidecar == null || string.IsNullOrWhiteSpace(sidecar.Family))) after.Family = st.Sidecar.Family.Trim();
                foreach (var t in st.Sidecar.Tags ?? new List<string>()) after.AddTag(t);
            }
            rep.SidecarAfter = after;
            rep.SidecarChanges = sidecar == null || sidecar.ToJson() != after.ToJson();
            return rep;
        }
    }
}
