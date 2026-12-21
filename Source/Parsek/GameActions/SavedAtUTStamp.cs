using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The <c>savedAtUT</c> stamp: the clock of the save Parsek last wrote, kept in the PARSEK
    /// node beside FLIGHTSTATE/UT. A cold load that finds the save's clock past it read a save
    /// stock wrote without Parsek (<c>UninstallGapDetector</c>; design
    /// <c>docs/dev/design-uninstall-gap-takeover.md</c> section 1). Every writer that raises a
    /// file's clock must move the stamp with it; a writer that lowers the clock moves it too so
    /// the stamp keeps describing the file's world.
    /// </summary>
    internal static class SavedAtUTStamp
    {
        internal const string Key = "savedAtUT";

        // The uninstall gap log tag, spelled here so the stamp stays a leaf the rewind writers
        // can call without reaching the takeover.
        private const string Tag = "UninstallGap";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Writes the stamp (round-trip invariant) into a PARSEK node.</summary>
        internal static void Write(ConfigNode parsekNode, double ut)
        {
            if (parsekNode == null || double.IsNaN(ut) || double.IsInfinity(ut))
                return;
            parsekNode.SetValue(Key, ut.ToString("R", IC), true);
        }

        /// <summary>
        /// Moves an existing stamp to a clock Parsek itself wrote into the same file's
        /// FLIGHTSTATE (a rewind's wound-back clock), so the stamp keeps describing the file's
        /// world. A node without a stamp stays without one. Returns true when it wrote.
        /// </summary>
        internal static bool Restamp(ConfigNode parsekNode, double ut, string reason)
        {
            if (parsekNode == null || !parsekNode.HasValue(Key)
                || double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            string before = parsekNode.GetValue(Key);
            parsekNode.SetValue(Key, ut.ToString("R", IC), true);
            ParsekLog.Verbose(Tag,
                "savedAtUT restamped " + (before ?? "(none)") + " -> " + ut.ToString("R", IC)
                + " (" + (reason ?? "(unnamed)") + ")");
            return true;
        }

        /// <summary>The ParsekScenario SCENARIO node of a save's GAME node, or null.</summary>
        internal static ConfigNode FindParsekScenarioNode(ConfigNode gameNode)
        {
            if (gameNode == null)
                return null;
            ConfigNode[] scenarios = gameNode.GetNodes("SCENARIO");
            for (int i = 0; i < scenarios.Length; i++)
                if (string.Equals(scenarios[i].GetValue("name"), "ParsekScenario", StringComparison.Ordinal))
                    return scenarios[i];
            return null;
        }
    }
}
