using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// Fingerprint of a script, cached per programmable block in the index (BpPb.ProgHash / ProgSig) so "Find grids using this script"
    /// does not re-read the library.
    /// - Exact: SHA-1 of the program with the build stamp line removed and every whitespace run collapsed to one space
    ///   (line endings, indentation and blank lines do not matter).
    /// - Similar (older or edited versions): three bottom-k sketches (k = 64) of the C# token stream with comments removed:
    ///   5-token shingles (how much of the code is the same), distinct identifiers of 4+ characters, and string literals.
    ///   Each estimates a Jaccard similarity. Score = the higher of: code, or the mean of identifiers and texts. A minifier
    ///   (MDK) renames the script's own names between builds, so code shingles of two builds hardly overlap; the long names
    ///   left are mostly the game API that unrelated scripts share too, so the string literals (INI keys, section names,
    ///   messages) must agree as well.
    /// </summary>
    public static class ScriptMatch
    {
        /// <summary>Bump when the fingerprint changes; index entries with programs and an older version are re-read.</summary>
        public const int Version = 3;   // 3: PB EntityId + position cached (v7 workshop links)
        public const int K = 64;
        const int ShingleLen = 5;
        /// <summary>Score at or above which a match is "likely" (ticked by default).</summary>
        public const double Likely = 0.5;
        /// <summary>Lowest score that is listed at all ("possible", not ticked by default).</summary>
        public const double Possible = 0.3;

        public class Sig
        {
            public string Hash;
            public uint[] Shingles = new uint[0], Idents = new uint[0], Strings = new uint[0];
            public int ShingleCount, IdentCount, StringCount, Chars;
            public bool Empty { get { return ShingleCount == 0 && IdentCount == 0; } }

            /// <summary>"N,IdN,StrN,base64(shingles),base64(idents),base64(strings)" for the index.</summary>
            public string Encode() { return ShingleCount + "," + IdentCount + "," + StringCount + "," + Pack(Shingles) + "," + Pack(Idents) + "," + Pack(Strings); }

            public static Sig Decode(string hash, string s)
            {
                if (string.IsNullOrEmpty(s)) return null;
                var p = s.Split(',');
                if (p.Length != 6) return null;
                try { return new Sig { Hash = hash, ShingleCount = int.Parse(p[0]), IdentCount = int.Parse(p[1]), StringCount = int.Parse(p[2]), Shingles = Unpack(p[3]), Idents = Unpack(p[4]), Strings = Unpack(p[5]) }; }
                catch { return null; }
            }
        }

        public enum Kind { None, Exact, Stamp, Similar }

        public class Result
        {
            public Kind Kind;
            /// <summary>0..1; 1 for Exact and Stamp.</summary>
            public double Score;
            public double CodeSim, IdentSim, StringSim;
            public bool IsLikely { get { return Kind == Kind.Exact || Kind == Kind.Stamp || Score >= Likely; } }
            public string Text
            {
                get
                {
                    switch (Kind)
                    {
                        case Kind.Exact: return "exact";
                        case Kind.Stamp: return "build stamp";
                        case Kind.Similar: return (Score >= Likely ? "likely " : "possible ") + Math.Round(Score * 100) + "% (code " + Math.Round(CodeSim * 100) + "%, names " + Math.Round(IdentSim * 100) + "%, texts " + Math.Round(StringSim * 100) + "%)";
                        default: return "no match";
                    }
                }
            }
        }

        // ---------- normalising ----------

        /// <summary>Drops a first line that is a build stamp ("// FS 45adcf1 main").</summary>
        public static string StripStamp(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            int i = text.IndexOf('\n');
            var first = (i < 0 ? text : text.Substring(0, i)).TrimEnd('\r');
            return PbBlock.StampRx.IsMatch(first) ? (i < 0 ? "" : text.Substring(i + 1)) : text;
        }

        /// <summary>Every whitespace run (spaces, tabs, line breaks) becomes one space; trimmed.</summary>
        public static string CollapseWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool ws = false;
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c)) { ws = true; continue; }
                if (ws && sb.Length > 0) sb.Append(' ');
                ws = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static string ExactHash(string program)
        {
            var n = CollapseWhitespace(StripStamp(program ?? ""));
            if (n.Length == 0) return null;
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(n));
                return BitConverter.ToString(h, 0, 10).Replace("-", "").ToLowerInvariant();
            }
        }

        // ---------- tokens ----------

        static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal","default","delegate","double",
            "else","enum","event","explicit","extern","false","finally","fixed","float","foreach","goto","implicit","interface","internal","lock","long",
            "namespace","null","object","operator","override","params","private","protected","public","readonly","return","sbyte","sealed","short",
            "sizeof","static","string","struct","switch","this","throw","true","typeof","uint","ulong","unchecked","unsafe","ushort","using","virtual",
            "void","volatile","while","yield","async","await","partial","where","get","set","value","var","dynamic","nameof","when","Main","Program",
            "Save","Echo","Runtime","Storage","List","Dictionary","String","Math","Vector3D","MatrixD","Count","Length","Add","Clear","Contains","ToString",
        };

        /// <summary>C# tokens with comments and whitespace removed. Strings and chars stay one token each.</summary>
        public static List<string> Tokens(string code)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(code)) return res;
            int i = 0, n = code.Length;
            while (i < n)
            {
                char c = code[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < n && code[i + 1] == '/') { while (i < n && code[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < n && code[i + 1] == '*') { var e = code.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? n : e + 2; continue; }
                int s = i;
                if (c == '@' && i + 1 < n && code[i + 1] == '"')
                {
                    i += 2;
                    while (i < n) { if (code[i] == '"') { if (i + 1 < n && code[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                }
                else if ((c == '$' && i + 1 < n && code[i + 1] == '"') || c == '"' || c == '\'')
                {
                    if (c == '$') i++;
                    char q = code[i]; i++;
                    while (i < n && code[i] != q && code[i] != '\n') { if (code[i] == '\\') i++; i++; }
                    i++;
                }
                else if (char.IsLetter(c) || c == '_')
                {
                    while (i < n && (char.IsLetterOrDigit(code[i]) || code[i] == '_')) i++;
                }
                else if (char.IsDigit(c))
                {
                    while (i < n && (char.IsLetterOrDigit(code[i]) || code[i] == '.' || code[i] == '_')) i++;
                }
                else i++;
                if (i > n) i = n;
                res.Add(code.Substring(s, i - s));
            }
            return res;
        }

        /// <summary>A string literal with at least 3 characters inside the quotes (INI keys, section names, messages survive minifying).</summary>
        static bool IsText(string t) { var u = t.TrimStart('@', '$'); return u.Length >= 5 && u[0] == '"'; }

        static bool IsIdent(string t) { return t.Length >= 4 && (char.IsLetter(t[0]) || t[0] == '_') && !Keywords.Contains(t); }

        // ---------- sketches ----------

        static ulong Fnv(ulong h, string s)
        {
            foreach (var ch in s) { h ^= ch; h *= 1099511628211UL; }
            h ^= 0x1f; h *= 1099511628211UL;
            return h;
        }

        static uint Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
            z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
            z ^= z >> 31;
            return (uint)(z >> 32);
        }

        public static Sig Compute(string program)
        {
            var body = StripStamp(program ?? "");
            var sig = new Sig { Hash = ExactHash(body), Chars = body.Length };
            var toks = Tokens(body);
            var sh = new HashSet<uint>();
            for (int i = 0; i + ShingleLen <= toks.Count; i++)
            {
                ulong h = 14695981039346656037UL;
                for (int j = 0; j < ShingleLen; j++) h = Fnv(h, toks[i + j]);
                sh.Add(Mix(h));
            }
            if (sh.Count == 0 && toks.Count > 0) { ulong h = 14695981039346656037UL; foreach (var t in toks) h = Fnv(h, t); sh.Add(Mix(h)); }
            var ids = new HashSet<uint>();
            var strs = new HashSet<uint>();
            foreach (var t in toks)
            {
                if (IsIdent(t)) ids.Add(Mix(Fnv(14695981039346656037UL, t)));
                else if (IsText(t)) strs.Add(Mix(Fnv(7809847782465536322UL, t.TrimStart('@', '$'))));
            }
            sig.ShingleCount = sh.Count; sig.IdentCount = ids.Count; sig.StringCount = strs.Count;
            sig.Shingles = BottomK(sh); sig.Idents = BottomK(ids); sig.Strings = BottomK(strs);
            return sig;
        }

        static uint[] BottomK(HashSet<uint> set)
        {
            var a = set.ToArray();
            Array.Sort(a);
            return a.Length <= K ? a : a.Take(K).ToArray();
        }

        /// <summary>Bottom-k Jaccard estimate: among the k smallest values of the union of both sketches, the share present in both.</summary>
        public static double Jaccard(uint[] a, uint[] b)
        {
            if (a == null || b == null || a.Length == 0 || b.Length == 0) return 0;
            int i = 0, j = 0, taken = 0, both = 0;
            // both sketches complete (fewer than k values): exact Jaccard over the whole union
            int k = a.Length < K && b.Length < K ? int.MaxValue : K;
            // a and b are sorted; walk the union in order
            while (taken < k && (i < a.Length || j < b.Length))
            {
                if (j >= b.Length || (i < a.Length && a[i] < b[j]))
                {
                    // a value beyond the end of a full sketch is unknown for the other set: stop there
                    if (b.Length == K && j >= b.Length) break;
                    i++;
                }
                else if (i >= a.Length || b[j] < a[i])
                {
                    if (a.Length == K && i >= a.Length) break;
                    j++;
                }
                else { i++; j++; both++; }
                taken++;
            }
            return taken == 0 ? 0 : (double)both / taken;
        }

        /// <summary>How well a programmable block's program matches a script. stampCode/scriptCode: a PB stamped with the project's
        /// code is a match even if the code is old.</summary>
        public static Result Compare(Sig script, Sig pb, string stampCode = null, string scriptCode = null)
        {
            var r = new Result();
            if (script == null || pb == null) return r;
            if (script.Hash != null && script.Hash == pb.Hash) { r.Kind = Kind.Exact; r.Score = 1; r.CodeSim = r.IdentSim = 1; return r; }
            r.CodeSim = Jaccard(script.Shingles, pb.Shingles);
            r.IdentSim = Jaccard(script.Idents, pb.Idents);
            r.StringSim = Jaccard(script.Strings, pb.Strings);
            // tiny programs (a few lines) share too much boilerplate to say anything
            var small = Math.Min(script.ShingleCount, pb.ShingleCount) < 25;
            // names and texts together: a minifier renames the script's own names between builds, but the long names left are the game
            // API (shared by unrelated scripts), so the string literals (INI keys, sections, messages) have to agree as well
            var named = Math.Min(script.StringCount, pb.StringCount) >= 5 ? (r.IdentSim + r.StringSim) / 2 : 0.6 * r.IdentSim;
            r.Score = small ? r.CodeSim : Math.Max(r.CodeSim, named);
            if (stampCode != null && scriptCode != null && string.Equals(stampCode, scriptCode, StringComparison.OrdinalIgnoreCase)) { r.Kind = Kind.Stamp; r.Score = 1; return r; }
            r.Kind = r.Score >= Possible ? Kind.Similar : Kind.None;
            return r;
        }

        static string Pack(uint[] a)
        {
            var b = new byte[a.Length * 4];
            Buffer.BlockCopy(a, 0, b, 0, b.Length);
            return Convert.ToBase64String(b);
        }

        static uint[] Unpack(string s)
        {
            var b = Convert.FromBase64String(s);
            var a = new uint[b.Length / 4];
            Buffer.BlockCopy(b, 0, a, 0, a.Length * 4);
            return a;
        }
    }
}
