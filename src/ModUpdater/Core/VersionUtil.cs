using System;
using System.Collections.Generic;
using System.Linq;

namespace ModUpdater.Core
{
    public static class VersionUtil
    {
        /// <summary>Entfernt Build-Metadaten ("+26.3") und ein führendes "v".</summary>
        public static string StripBuild(string v)
        {
            if (v == null) return null;
            v = v.Trim();
            int plus = v.IndexOf('+');
            if (plus >= 0) v = v.Substring(0, plus);
            if (v.Length > 1 && (v[0] == 'v' || v[0] == 'V') && char.IsDigit(v[1])) v = v.Substring(1);
            return v;
        }

        /// <summary>
        /// Vergleicht zwei Versionen (numerische Punkt-Segmente, Build-Metadaten ignoriert, Pre-Release nach SemVer).
        /// Liefert &lt;0, 0, &gt;0 oder null, wenn die Versionen nicht sinnvoll vergleichbar sind.
        /// </summary>
        public static int? Compare(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return null;
            a = StripBuild(a);
            b = StripBuild(b);
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 0;

            if (!TrySplit(a, out var coreA, out var preA) || !TrySplit(b, out var coreB, out var preB)) return null;

            int n = Math.Max(coreA.Count, coreB.Count);
            for (int i = 0; i < n; i++)
            {
                long x = i < coreA.Count ? coreA[i] : 0;
                long y = i < coreB.Count ? coreB[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }

            // Kern gleich: Version ohne Pre-Release ist neuer
            if (preA == null && preB == null) return 0;
            if (preA == null) return 1;
            if (preB == null) return -1;
            return ComparePre(preA, preB);
        }

        private static bool TrySplit(string v, out List<long> core, out string pre)
        {
            core = new List<long>();
            pre = null;
            int dash = v.IndexOf('-');
            string corePart = dash >= 0 ? v.Substring(0, dash) : v;
            if (dash >= 0) pre = v.Substring(dash + 1);
            if (corePart.Length == 0) return false;
            foreach (var seg in corePart.Split('.'))
            {
                if (seg.Length == 0 || !seg.All(char.IsDigit) || seg.Length > 18) return false;
                core.Add(long.Parse(seg));
            }
            return true;
        }

        private static int ComparePre(string a, string b)
        {
            var pa = a.Split('.');
            var pb = b.Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                if (i >= pa.Length) return -1;
                if (i >= pb.Length) return 1;
                bool na = long.TryParse(pa[i], out var xa);
                bool nb = long.TryParse(pb[i], out var xb);
                int c;
                if (na && nb) c = xa.CompareTo(xb);
                else if (na) c = -1;
                else if (nb) c = 1;
                else c = string.CompareOrdinal(pa[i].ToLowerInvariant(), pb[i].ToLowerInvariant());
                if (c != 0) return c < 0 ? -1 : 1;
            }
            return 0;
        }

        /// <summary>Fehlende Teile (-1) einer System.Version auf 0 setzen, damit 1.0.0 == 1.0.0.0.</summary>
        public static Version Normalize(Version v)
        {
            return new Version(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }

        public static Version TryParseSystemVersion(string s)
        {
            s = StripBuild(s);
            if (string.IsNullOrEmpty(s)) return null;
            if (!s.Contains(".")) s += ".0";
            return Version.TryParse(s, out var v) ? Normalize(v) : null;
        }
    }
}
