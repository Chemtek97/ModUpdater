using System;
using System.Collections.Generic;
using System.Linq;

namespace ModUpdater.Core
{
    /// <summary>Eine harte Unverträglichkeit (Fabric würde das Spiel nicht starten).</summary>
    public sealed class CompatProblem
    {
        /// <summary>"breaks" oder "depends".</summary>
        public string Kind;
        public FabricModInfo Source;
        /// <summary>Index des Jars (in der übergebenen Liste), aus dem die Bedingung stammt.</summary>
        public int SourceGroup;
        public string TargetId;
        public object Predicate;
        public List<CompatProvider> Targets = new List<CompatProvider>();

        public override string ToString()
        {
            return Source.DisplayName + " " + Source.Version + " " + Kind + " " + TargetId + " " + VersionPredicate.Describe(Predicate) +
                   " (vorhanden: " + string.Join(", ", Targets.Select(t => t.Version)) + ")";
        }
    }

    /// <summary>Eine Mod-ID, die im Ordner vorhanden ist (direkt, per "provides" oder als mitgeliefertes Jar).</summary>
    public sealed class CompatProvider
    {
        public string Id;
        public string Version;
        public FabricModInfo Mod;
        /// <summary>Index des Jars in der übergebenen Liste, -1 = Minecraft selbst.</summary>
        public int Group;
    }

    public sealed class CompatReport
    {
        public List<CompatProblem> Problems = new List<CompatProblem>();
        /// <summary>Nicht blockierende Hinweise (recommends/suggests/conflicts, nicht auswertbare Bedingungen) – nur fürs Log.</summary>
        public List<string> Hints = new List<string>();
    }

    /// <summary>
    /// Prüft fabric.mod.json-Abhängigkeiten der Jars, die nach einer Installation im Mod-Ordner liegen würden.
    /// Berücksichtigt nur Mods, die tatsächlich vorhanden sind; "java" und der Fabric Loader werden ignoriert,
    /// "minecraft" wird gegen die Minecraft-Version der Instanz geprüft (falls bekannt).
    /// </summary>
    public static class CompatChecker
    {
        private static readonly HashSet<string> IgnoredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "java", "fabricloader", "fabric-loader", "quilt_loader"
        };

        /// <summary>
        /// Prüft, ob <paramref name="candidate"/> zu den übrigen Jars passt. <paramref name="others"/> sind die Jars,
        /// die danach noch im Ordner liegen (also ohne die alten Jars derselben Mod).
        /// </summary>
        public static CompatReport CheckCandidate(IList<FabricModInfo> others, FabricModInfo candidate, string minecraftVersion)
        {
            var all = new List<FabricModInfo>(others) { candidate };
            int cand = all.Count - 1;
            return Evaluate(all, g => g == cand, minecraftVersion);
        }

        /// <summary>Alle Probleme, an denen mindestens ein Jar beteiligt ist, für das <paramref name="focus"/> true liefert.</summary>
        public static CompatReport Evaluate(IList<FabricModInfo> jars, Func<int, bool> focus, string minecraftVersion)
        {
            var report = new CompatReport();
            var providers = new Dictionary<string, List<CompatProvider>>(StringComparer.OrdinalIgnoreCase);
            var mods = new List<KeyValuePair<int, FabricModInfo>>();

            for (int g = 0; g < jars.Count; g++)
            {
                if (jars[g] == null) continue;
                foreach (var m in Flatten(jars[g], 0))
                {
                    mods.Add(new KeyValuePair<int, FabricModInfo>(g, m));
                    AddProvider(providers, m.Id, m.Version, m, g);
                    foreach (var p in m.Provides) AddProvider(providers, p, m.Version, m, g);
                }
            }
            if (!string.IsNullOrEmpty(minecraftVersion))
                AddProvider(providers, "minecraft", minecraftVersion, new FabricModInfo { Id = "minecraft", Name = "Minecraft", Version = minecraftVersion }, -1);

            foreach (var kv in mods)
            {
                int g = kv.Key;
                var m = kv.Value;
                Check(report, providers, focus, g, m, m.Depends, "depends", true);
                Check(report, providers, focus, g, m, m.Breaks, "breaks", true);
                Check(report, providers, focus, g, m, m.Recommends, "recommends", false);
                Check(report, providers, focus, g, m, m.Suggests, "suggests", false);
                Check(report, providers, focus, g, m, m.Conflicts, "conflicts", false);
            }
            return report;
        }

        private static IEnumerable<FabricModInfo> Flatten(FabricModInfo m, int depth)
        {
            yield return m;
            if (depth > 8) yield break;
            foreach (var n in m.Nested)
                foreach (var x in Flatten(n, depth + 1))
                    yield return x;
        }

        private static void AddProvider(Dictionary<string, List<CompatProvider>> map, string id, string version, FabricModInfo mod, int group)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!map.TryGetValue(id, out var list)) map[id] = list = new List<CompatProvider>();
            list.Add(new CompatProvider { Id = id, Version = version, Mod = mod, Group = group });
        }

        private static void Check(CompatReport report, Dictionary<string, List<CompatProvider>> providers, Func<int, bool> focus,
                                  int group, FabricModInfo m, Dictionary<string, object> relations, string kind, bool hard)
        {
            if (relations == null) return;
            bool negative = kind == "breaks" || kind == "conflicts";
            foreach (var rel in relations)
            {
                if (IgnoredIds.Contains(rel.Key)) continue;
                if (string.Equals(rel.Key, m.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (!providers.TryGetValue(rel.Key, out var all)) continue; // nicht vorhanden -> egal

                // "breaks"/"conflicts" gegen das eigene Jar (mitgelieferte Mods) ergeben keinen Sinn
                var targets = negative ? all.Where(p => p.Group != group).ToList() : all;
                if (targets.Count == 0) continue;
                if (!focus(group) && !targets.Any(t => t.Group >= 0 && focus(t.Group))) continue;

                var results = targets.Select(t => VersionPredicate.TestValue(rel.Value, t.Version)).ToList();
                bool problem;
                bool unknown = results.Contains(PredicateResult.Unknown);
                if (negative)
                {
                    // Fabric wählt pro ID eine Version – nur wenn ALLE vorhandenen Versionen betroffen sind, ist es sicher ein Konflikt
                    problem = results.All(r => r == PredicateResult.Match);
                }
                else
                {
                    problem = !results.Contains(PredicateResult.Match) && !unknown;
                }

                string text = m.DisplayName + " " + m.Version + " " + kind + " " + rel.Key + " „" + PredicateText(rel.Value) + "“" +
                              " (vorhanden: " + string.Join(", ", targets.Select(t => t.Version ?? "?")) + ")";
                if (problem)
                {
                    if (hard)
                        report.Problems.Add(new CompatProblem { Kind = kind, Source = m, SourceGroup = group, TargetId = rel.Key, Predicate = rel.Value, Targets = targets });
                    else
                        report.Hints.Add("Hinweis (blockiert nicht): " + text);
                }
                else if (unknown)
                {
                    report.Hints.Add("Bedingung nicht auswertbar (Version ist kein SemVer) – wird als erfüllt gewertet: " + text);
                }
            }
        }

        private static string PredicateText(object v)
        {
            if (v is string s) return s;
            if (v is System.Collections.IEnumerable e) return "[" + string.Join(", ", e.Cast<object>().Select(o => o?.ToString())) + "]";
            return v?.ToString() ?? "";
        }

        /// <summary>
        /// Deutsche Kurzbeschreibung aus Sicht der Jars, für die <paramref name="isSelf"/> true ist, z. B.
        /// "benötigt Litematica ≥ 0.29.2, MiniHUD ≥ 0.41.3".
        /// </summary>
        public static string Describe(IEnumerable<CompatProblem> problems, Func<int, bool> isSelf)
        {
            var needs = new List<string>();
            var other = new List<string>();
            foreach (var p in problems)
            {
                var target = p.Targets.FirstOrDefault(t => !isSelf(t.Group)) ?? p.Targets.FirstOrDefault();
                string targetName = target?.Mod?.DisplayName ?? p.TargetId;
                string targetVer = target?.Version ?? "?";
                if (isSelf(p.SourceGroup))
                {
                    if (p.Kind == "breaks")
                    {
                        string inv = VersionPredicate.InverseOfUpperBound(p.Predicate);
                        if (inv != null) Add(needs, targetName + " " + inv);
                        else Add(other, "nicht kompatibel mit " + targetName + " " + targetVer);
                    }
                    else
                    {
                        Add(needs, targetName + " " + VersionPredicate.Describe(p.Predicate) + " (vorhanden: " + targetVer + ")");
                    }
                }
                else
                {
                    var self = p.Targets.FirstOrDefault(t => isSelf(t.Group)) ?? target;
                    string selfName = self?.Mod?.DisplayName ?? p.TargetId;
                    if (p.Kind == "breaks")
                        Add(other, p.Source.DisplayName + " " + p.Source.Version + " ist nicht kompatibel mit " + selfName + " " + (self?.Version ?? "?"));
                    else
                        Add(other, p.Source.DisplayName + " " + p.Source.Version + " verlangt " + selfName + " " + VersionPredicate.Describe(p.Predicate));
                }
            }
            var parts = new List<string>();
            if (needs.Count > 0) parts.Add("benötigt " + string.Join(", ", needs));
            parts.AddRange(other);
            return string.Join("; ", parts);
        }

        private static void Add(List<string> list, string s)
        {
            if (!list.Contains(s)) list.Add(s);
        }
    }
}
