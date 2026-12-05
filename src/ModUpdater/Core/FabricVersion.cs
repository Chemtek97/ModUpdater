using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModUpdater.Core
{
    /// <summary>
    /// Version nach den Regeln des Fabric Loaders (SemanticVersionImpl): Punkt-getrennte Zahlen, optional
    /// "-pre.release" und "+build". Build-Metadaten werden beim Vergleich ignoriert. Ein leerer Pre-Release-Teil
    /// ("0.29.2-") ist die kleinstmögliche Version von 0.29.2 (kleiner als jedes 0.29.2-xyz und als 0.29.2).
    /// Alles, was keine solche Version ist (z. B. "1.0.6_26.3"), gilt als Nicht-SemVer und ist nur per
    /// Text-Gleichheit vergleichbar.
    /// </summary>
    public sealed class FabricVersion
    {
        internal const int Wildcard = int.MinValue;
        private static readonly Regex DotSeparatedId = new Regex("^(|[-0-9A-Za-z]+(\\.[-0-9A-Za-z]+)*)$", RegexOptions.CultureInvariant);

        public string Raw { get; private set; }
        public bool IsSemantic { get; private set; }
        /// <summary>null = kein Pre-Release, "" = kleinstes Pre-Release ("1.2.3-").</summary>
        public string Prerelease { get; private set; }
        public string Build { get; private set; }
        internal int[] Components = new int[0];

        public bool HasWildcard => Components.Any(c => c == Wildcard);
        public int ComponentCount => Components.Length;

        public int Component(int i) => i < Components.Length ? Components[i] : 0;

        public override string ToString() => Raw;

        /// <summary>Wie Fabric: liefert immer eine Version, notfalls eine Nicht-SemVer-Version.</summary>
        public static FabricVersion Parse(string s) => Parse(s, false);

        internal static FabricVersion Parse(string s, bool allowWildcard)
        {
            s = s ?? "";
            return TryParseSemantic(s, allowWildcard) ?? new FabricVersion { Raw = s, IsSemantic = false };
        }

        private static FabricVersion TryParseSemantic(string raw, bool allowWildcard)
        {
            string version = raw;
            if (version.Length == 0) return null;

            string build = null, pre = null;
            int plus = version.IndexOf('+');
            if (plus >= 0)
            {
                build = version.Substring(plus + 1);
                version = version.Substring(0, plus);
            }
            int dash = version.IndexOf('-');
            if (dash > 0)
            {
                pre = version.Substring(dash + 1);
                version = version.Substring(0, dash);
            }
            if (pre != null && !DotSeparatedId.IsMatch(pre)) return null;
            if (build != null && !DotSeparatedId.IsMatch(build)) return null;
            if (version.EndsWith(".")) return null;

            var parts = version.Split('.');
            var comps = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (allowWildcard && (p == "x" || p == "X" || p == "*"))
                {
                    if (pre != null) return null; // Pre-Release mit x-Bereich ist ungültig
                    comps[i] = Wildcard;
                    continue;
                }
                if (i > 0 && comps[i - 1] == Wildcard) return null; // "1.x.2" ist ungültig
                if (p.Length == 0 || !p.All(c => c >= '0' && c <= '9')) return null;
                if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out comps[i])) return null;
            }
            if (comps.Length == 1 && comps[0] == Wildcard) return null; // "x" allein ist ungültig

            // überzählige Wildcards am Ende kürzen ("1.x.x" -> "1.x")
            int firstWild = Array.IndexOf(comps, Wildcard);
            if (firstWild >= 0 && firstWild < comps.Length - 1) comps = comps.Take(firstWild + 1).ToArray();

            return new FabricVersion { Raw = raw, IsSemantic = true, Prerelease = pre, Build = build, Components = comps };
        }

        /// <summary>Vergleich zweier SemVer-Versionen nach Fabric-Regeln (Build-Metadaten ignoriert).</summary>
        internal static int CompareSemantic(FabricVersion a, FabricVersion b)
        {
            int n = Math.Max(a.ComponentCount, b.ComponentCount);
            for (int i = 0; i < n; i++)
            {
                int x = a.Component(i), y = b.Component(i);
                if (x == Wildcard || y == Wildcard) continue;
                if (x != y) return x < y ? -1 : 1;
            }

            if (a.Prerelease == null && b.Prerelease == null) return 0;
            if (a.Prerelease != null && b.Prerelease != null)
            {
                var pa = a.Prerelease.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                var pb = b.Prerelease.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < pa.Length; i++)
                {
                    if (i >= pb.Length) return 1;
                    bool na = IsUnsigned(pa[i]), nb = IsUnsigned(pb[i]);
                    if (na && nb)
                    {
                        int byLen = pa[i].Length.CompareTo(pb[i].Length);
                        if (byLen != 0) return byLen < 0 ? -1 : 1;
                    }
                    else if (na) return -1;
                    else if (nb) return 1;
                    int c = string.CompareOrdinal(pa[i], pb[i]);
                    if (c != 0) return c < 0 ? -1 : 1;
                }
                return pb.Length > pa.Length ? -1 : 0;
            }
            if (a.Prerelease != null) return b.HasWildcard ? 0 : -1;
            return a.HasWildcard ? 0 : 1;
        }

        private static bool IsUnsigned(string s) => s.Length > 0 && s.All(c => c >= '0' && c <= '9');

        /// <summary>
        /// Vergleicht zwei Versionen nach Fabric-Regeln. null, wenn mindestens eine keine SemVer-Version ist
        /// und die Texte verschieden sind.
        /// </summary>
        public static int? Compare(string a, string b)
        {
            var va = Parse(a);
            var vb = Parse(b);
            if (va.IsSemantic && vb.IsSemantic) return CompareSemantic(va, vb);
            return string.Equals(a, b, StringComparison.Ordinal) ? 0 : (int?)null;
        }
    }

    public enum PredicateResult
    {
        Match,
        NoMatch,
        /// <summary>Nicht auswertbar (z. B. Bereich gegen Nicht-SemVer-Version) – wird nie als Konflikt gewertet.</summary>
        Unknown
    }

    /// <summary>
    /// Versions-Prädikate aus fabric.mod.json (depends/breaks/…): Wert ist ein String oder ein Array von Strings
    /// (Array = ODER). Ein String kann mehrere durch Leerzeichen getrennte Bedingungen enthalten (UND).
    /// Operatoren: =, &gt;=, &gt;, &lt;=, &lt;, ~ (gleiche Major.Minor, &gt;=), ^ (gleiche Major, &gt;=), *, x-Bereiche (1.2.x).
    /// </summary>
    public static class VersionPredicate
    {
        // Reihenfolge wie im Fabric Loader (VersionComparisonOperator): längere Operatoren zuerst
        private static readonly string[] Operators = { ">=", "<=", ">", "<", "=", "~", "^" };

        /// <summary>Prüft einen JSON-Wert (String oder Liste von Strings) gegen eine Version.</summary>
        public static PredicateResult TestValue(object value, string version)
        {
            if (value is string s) return Test(s, version);
            if (value is IEnumerable e && !(value is IDictionary))
            {
                bool any = false, unknown = false;
                foreach (var item in e)
                {
                    any = true;
                    var r = item is string si ? Test(si, version) : PredicateResult.Unknown;
                    if (r == PredicateResult.Match) return PredicateResult.Match;
                    if (r == PredicateResult.Unknown) unknown = true;
                }
                if (!any) return PredicateResult.Unknown; // leeres Array: nicht auswertbar
                return unknown ? PredicateResult.Unknown : PredicateResult.NoMatch;
            }
            return PredicateResult.Unknown;
        }

        /// <summary>Prüft einen Prädikat-String (UND-verknüpfte Bedingungen) gegen eine Version.</summary>
        public static PredicateResult Test(string predicate, string version)
        {
            if (predicate == null) return PredicateResult.Unknown;
            var v = FabricVersion.Parse(version ?? "");
            bool unknown = false;
            foreach (var raw in predicate.Split(' '))
            {
                string term = raw.Trim();
                if (term.Length == 0 || term == "*") continue;
                var r = TestTerm(term, v);
                if (r == PredicateResult.NoMatch) return PredicateResult.NoMatch;
                if (r == PredicateResult.Unknown) unknown = true;
            }
            return unknown ? PredicateResult.Unknown : PredicateResult.Match;
        }

        private static PredicateResult TestTerm(string term, FabricVersion v)
        {
            string op = "=";
            foreach (var o in Operators)
                if (term.StartsWith(o, StringComparison.Ordinal))
                {
                    op = o;
                    term = term.Substring(o.Length);
                    break;
                }
            if (term.Length == 0) return PredicateResult.Unknown;

            var refV = FabricVersion.Parse(term, true);
            if (!refV.IsSemantic)
            {
                // Nicht-SemVer: nur Gleichheit auswertbar
                if (op == "=") return string.Equals(v.Raw, refV.Raw, StringComparison.Ordinal) ? PredicateResult.Match : PredicateResult.NoMatch;
                return PredicateResult.Unknown;
            }

            if (refV.HasWildcard)
            {
                if (op != "=") return PredicateResult.Unknown; // ungültig in Fabric (">=1.x")
                if (!v.IsSemantic) return PredicateResult.Unknown;
                // "1.2.x" -> ~1.2, "1.x" -> ^1: v >= Basis und alle festen Stellen gleich
                int fixedCount = Array.IndexOf(refV.Components, FabricVersion.Wildcard);
                var baseV = FabricVersion.Parse(string.Join(".", refV.Components.Take(fixedCount)));
                if (FabricVersion.CompareSemantic(v, baseV) < 0) return PredicateResult.NoMatch;
                for (int i = 0; i < fixedCount; i++)
                    if (v.Component(i) != refV.Component(i)) return PredicateResult.NoMatch;
                return PredicateResult.Match;
            }

            if (!v.IsSemantic)
            {
                if (op == "=") return string.Equals(v.Raw, refV.Raw, StringComparison.Ordinal) ? PredicateResult.Match : PredicateResult.NoMatch;
                return PredicateResult.Unknown;
            }

            int c = FabricVersion.CompareSemantic(v, refV);
            bool ok;
            switch (op)
            {
                case ">=": ok = c >= 0; break;
                case "<=": ok = c <= 0; break;
                case ">": ok = c > 0; break;
                case "<": ok = c < 0; break;
                case "~": ok = c >= 0 && v.Component(0) == refV.Component(0) && v.Component(1) == refV.Component(1); break;
                case "^": ok = c >= 0 && v.Component(0) == refV.Component(0); break;
                default: ok = c == 0; break;
            }
            return ok ? PredicateResult.Match : PredicateResult.NoMatch;
        }

        /// <summary>Lesbare Darstellung eines Prädikat-Werts für Meldungen ("&gt;=0.30.2- &lt;0.31.0-" -> "≥ 0.30.2 und &lt; 0.31.0").</summary>
        public static string Describe(object value)
        {
            if (value is string s) return DescribeString(s);
            if (value is IEnumerable e && !(value is IDictionary))
            {
                var parts = e.Cast<object>().Select(o => o is string si ? DescribeString(si) : "?").ToList();
                return parts.Count == 0 ? "?" : string.Join(" oder ", parts);
            }
            return "?";
        }

        private static string DescribeString(string s)
        {
            var terms = s.Split(' ').Select(t => t.Trim()).Where(t => t.Length > 0 && t != "*").ToList();
            if (terms.Count == 0) return "beliebige Version";
            return string.Join(" und ", terms.Select(DescribeTerm));
        }

        private static string DescribeTerm(string term)
        {
            string op = "=";
            foreach (var o in Operators)
                if (term.StartsWith(o, StringComparison.Ordinal)) { op = o; term = term.Substring(o.Length); break; }
            string v = CleanVersion(term);
            switch (op)
            {
                case ">=": return "≥ " + v;
                case "<=": return "≤ " + v;
                case ">": return "> " + v;
                case "<": return "< " + v;
                case "~": return v + ".x";
                case "^": return "^" + v;
                default: return v;
            }
        }

        /// <summary>Entfernt das Fabric-Kürzel "-" (kleinstes Pre-Release) am Ende für die Anzeige.</summary>
        internal static string CleanVersion(string v) => v.Length > 1 && v.EndsWith("-") ? v.Substring(0, v.Length - 1) : v;

        /// <summary>
        /// Wenn das Prädikat genau "kleiner als X" (bzw. "≤ X") ist: die Bedingung, die eine Version stattdessen
        /// erfüllen muss ("≥ X" bzw. "&gt; X"). Sonst null.
        /// </summary>
        internal static string InverseOfUpperBound(object value)
        {
            if (!(value is string s)) return null;
            var terms = s.Split(' ').Select(t => t.Trim()).Where(t => t.Length > 0 && t != "*").ToList();
            if (terms.Count != 1) return null;
            string t0 = terms[0];
            if (t0.StartsWith("<=", StringComparison.Ordinal)) return "> " + CleanVersion(t0.Substring(2));
            if (t0.StartsWith("<", StringComparison.Ordinal)) return "≥ " + CleanVersion(t0.Substring(1));
            return null;
        }
    }
}
