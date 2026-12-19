using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Core
{
    /// <summary>
    /// Test switch: the environment variable KKMCP_SIMULATE_MISSING (comma separated: abmx, ksox, kcox, materialeditor, sliderunlocker,
    /// sideloader, moreaccessories) makes the plugin behave as if those optional mods were not installed, so the "dependency missing"
    /// code paths can be exercised in a real game without uninstalling anything. Read once, at plugin start.
    /// </summary>
    internal static class SimulatedMissing
    {
        private static HashSet<string> names;

        internal static HashSet<string> Parse(string value)
        {
            HashSet<string> set = new HashSet<string>();
            if (value == null) return set;
            foreach (string part in value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                set.Add(part.Trim().ToLowerInvariant());
            return set;
        }

        public static bool Has(string name)
        {
            if (names == null) names = Parse(Environment.GetEnvironmentVariable("KKMCP_SIMULATE_MISSING"));
            return names.Contains(name);
        }

        /// <summary>Names currently simulated as missing (for sys.info), sorted.</summary>
        public static List<string> List()
        {
            Has("");
            List<string> l = new List<string>(names);
            l.Sort(StringComparer.Ordinal);
            return l;
        }
    }
}
