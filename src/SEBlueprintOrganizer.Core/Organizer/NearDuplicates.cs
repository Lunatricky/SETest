using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// Compact per-blueprint fingerprint of the block EntityIds (bp.sbc CubeBlocks): a bottom-k sketch. Every EntityId is hashed to 32 bits and
    /// the K smallest distinct hashes are kept (sorted, stored as base64 in bpindex.json, at most 4 x K bytes). A blueprint with at most K blocks
    /// keeps every id (exact); a bigger one keeps all ids whose hash is below a threshold (tau, its K-th smallest hash), so two sketches can be
    /// compared on the part of the hash space both of them cover and the share of ids they have in common is estimated from it.
    /// </summary>
    public static class BlockIdSketch
    {
        public const int K = 256;

        /// <summary>32-bit hash of an EntityId (numeric ids are mixed with splitmix64, anything else with FNV-1a).</summary>
        public static uint HashId(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            long v;
            if (long.TryParse(id.Trim(), out v))
            {
                ulong z = unchecked((ulong)v + 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                return (uint)(z >> 32);
            }
            uint h = 2166136261;
            foreach (var c in id.Trim()) h = unchecked((h ^ c) * 16777619);
            return h;
        }

        /// <summary>Sketch of a set of id hashes: the K smallest distinct ones, sorted. count = number of distinct ids.</summary>
        public static uint[] Build(IEnumerable<uint> hashes, out int count)
        {
            var all = hashes.Distinct().ToList();
            all.Sort();
            count = all.Count;
            return (all.Count > K ? all.GetRange(0, K) : all).ToArray();
        }

        public static string Encode(uint[] v)
        {
            if (v == null || v.Length == 0) return null;
            var b = new byte[v.Length * 4];
            for (int i = 0; i < v.Length; i++) { b[i * 4] = (byte)v[i]; b[i * 4 + 1] = (byte)(v[i] >> 8); b[i * 4 + 2] = (byte)(v[i] >> 16); b[i * 4 + 3] = (byte)(v[i] >> 24); }
            return Convert.ToBase64String(b);
        }

        public static uint[] Decode(string s)
        {
            if (string.IsNullOrEmpty(s)) return new uint[0];
            try
            {
                var b = Convert.FromBase64String(s);
                var v = new uint[b.Length / 4];
                for (int i = 0; i < v.Length; i++) v[i] = (uint)(b[i * 4] | (b[i * 4 + 1] << 8) | (b[i * 4 + 2] << 16) | (b[i * 4 + 3] << 24));
                return v;
            }
            catch { return new uint[0]; }
        }

        /// <summary>
        /// Estimated share of the smaller blueprint's ids that the other one has too (0..1), and the estimated number of shared ids.
        /// exact is true when both sketches hold every id (then the numbers are exact).
        /// </summary>
        public static double Containment(uint[] a, int aCount, uint[] b, int bCount, out double sharedIds, out bool exact, out int samples)
        {
            sharedIds = 0; exact = false; samples = 0;
            if (a == null || b == null || a.Length == 0 || b.Length == 0 || aCount <= 0 || bCount <= 0) return 0;
            bool aFull = aCount <= a.Length, bFull = bCount <= b.Length;
            exact = aFull && bFull;
            uint tau = uint.MaxValue;
            if (!aFull) tau = Math.Min(tau, a[a.Length - 1]);
            if (!bFull) tau = Math.Min(tau, b[b.Length - 1]);
            var small = aCount <= bCount ? a : b; var big = aCount <= bCount ? b : a;
            int smallCount = Math.Min(aCount, bCount);
            int i = 0, j = 0, m = 0, shared = 0;
            while (i < small.Length && small[i] <= tau)
            {
                m++;
                while (j < big.Length && big[j] < small[i]) j++;
                if (j < big.Length && big[j] == small[i]) shared++;
                i++;
            }
            samples = m;
            if (m == 0) return 0;
            var c = shared / (double)m;
            sharedIds = exact ? shared : c * smallCount;
            return c;
        }
    }

    /// <summary>The verdict of a near-duplicate matcher for one pair of blueprints.</summary>
    public class NearMatch
    {
        public bool IsNear;
        /// <summary>0..1: how strong the match is (the share of the smaller blueprint's block ids, or 1 for a shared grid id).</summary>
        public double Score;
        public int SharedGridIds;
        public double SharedBlockIds;
        public string Why;
    }

    /// <summary>
    /// How two blueprints are judged to be versions of the same grid. Pluggable: the library only asks for a verdict per pair and for blocking
    /// keys (two blueprints can only match when they share a key; null = compare everything with everything).
    /// </summary>
    public interface IDuplicateMatcher
    {
        string Name { get; }
        NearMatch Compare(BpEntry a, BpEntry b);
        IEnumerable<ulong> BlockingKeys(BpEntry e);
    }

    /// <summary>
    /// Option C: two blueprints are near-duplicates when they share a grid EntityId, or when at least <see cref="MinSharedBlockFraction"/> (30 %)
    /// of the smaller blueprint's block EntityIds (CubeBlocks) are also in the other one. Names and block counts play no part. A game
    /// copy/paste or "save as" keeps the ids, a rebuild from scratch does not.
    /// </summary>
    public class EntityIdMatcher : IDuplicateMatcher
    {
        /// <summary>The share of the smaller blueprint's block ids the other one must have for a near-duplicate.</summary>
        public const double MinSharedBlockFraction = 0.30;
        /// <summary>At least this many ids must be shared (or all of them, for a blueprint with fewer blocks).</summary>
        public const int MinSharedBlockIds = 3;
        /// <summary>Any shared grid EntityId makes two blueprints near-duplicates.</summary>
        public const int MinSharedGridIds = 1;
        /// <summary>
        /// Half-size cut: a pair only counts when the smaller blueprint has at least this share of the larger one's blocks. A small blueprint
        /// whose ids are inside a much bigger build is a part of it, not another version of it.
        /// </summary>
        public const double MinBlockCountRatio = 0.50;

        public string Name { get { return "shared EntityIds (grid ids, or " + (int)Math.Round(MinSharedBlockFraction * 100) + " % of the smaller blueprint's block ids) and the smaller has >= " + (int)Math.Round(MinBlockCountRatio * 100) + " % of the larger one's blocks"; } }

        public NearMatch Compare(BpEntry a, BpEntry b)
        {
            var r = new NearMatch();
            if (a == null || b == null) return r;
            int sg = SharedGrid(a, b);
            r.SharedGridIds = sg;
            double shared; bool exact; int samples;
            var c = BlockIdSketch.Containment(a.IdValues, a.IdCount, b.IdValues, b.IdCount, out shared, out exact, out samples);
            r.SharedBlockIds = shared;
            int smaller = Math.Min(a.IdCount, b.IdCount);
            bool blocks = c >= MinSharedBlockFraction && shared >= Math.Min(MinSharedBlockIds, smaller) && (exact || samples >= 2);
            r.Score = sg >= MinSharedGridIds ? Math.Max(c, 1.0) : c;
            r.IsNear = (sg >= MinSharedGridIds || blocks) && SizeClose(a, b);
            if (r.IsNear)
            {
                var parts = new List<string>();
                if (blocks) parts.Add("shares " + Math.Round(c * 100) + " % of the smaller blueprint's block ids (" + (exact ? "" : "about ") + Math.Round(shared).ToString("N0") + " of " + smaller.ToString("N0") + ")");
                if (sg >= MinSharedGridIds) parts.Add(sg == 1 ? "same grid EntityId" : sg + " same grid EntityIds");
                r.Why = string.Join("; ", parts);
            }
            return r;
        }

        /// <summary>True when the smaller blueprint has at least <see cref="MinBlockCountRatio"/> of the larger one's blocks (Blocks; the id count when Blocks is not set).</summary>
        public static bool SizeClose(BpEntry a, BpEntry b)
        {
            int x = a.Blocks > 0 ? a.Blocks : a.IdCount, y = b.Blocks > 0 ? b.Blocks : b.IdCount;
            if (x <= 0 || y <= 0) return false;
            return Math.Min(x, y) / (double)Math.Max(x, y) >= MinBlockCountRatio;
        }

        public IEnumerable<ulong> BlockingKeys(BpEntry e)
        {
            foreach (var v in e.IdValues) yield return v;
            foreach (var g in e.GridIdSet) yield return (1UL << 40) | BlockIdSketch.HashId(g);
        }

        static int SharedGrid(BpEntry a, BpEntry b)
        {
            var x = a.GridIdSet; var y = b.GridIdSet;
            if (x.Count == 0 || y.Count == 0) return 0;
            var s = x.Count <= y.Count ? x : y; var t = x.Count <= y.Count ? y : x;
            int n = 0;
            foreach (var g in s) if (t.Contains(g)) n++;
            return n;
        }
    }
}
