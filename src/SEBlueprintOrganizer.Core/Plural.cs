namespace SEBlueprintOrganizer.Core
{
    /// <summary>Real plurals for messages: "1 blueprint", "3 blueprints", "2 PBs".</summary>
    public static class Plural
    {
        /// <summary>"1 blueprint" / "3 blueprints" (plural = singular + "s" unless given).</summary>
        public static string N(int n, string singular, string plural = null) { return n + " " + Word(n, singular, plural); }
        public static string N(long n, string singular, string plural = null) { return n + " " + Word(n, singular, plural); }
        public static string Word(long n, string singular, string plural = null) { return n == 1 ? singular : (plural ?? singular + "s"); }
    }
}
