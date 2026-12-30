using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One part of a vessel, or one stowed in it.</summary>
    internal struct FlownPart
    {
        /// <summary>As the game or a snapshot writes it (<see cref="UncountedParts.NameOf"/>).</summary>
        internal string Name;
        /// <summary>Null when the part has none.</summary>
        internal string VariantName;
        /// <summary>What a player calls it.</summary>
        internal string Title;
        /// <summary>It carries stock's <c>LaunchClamp</c>: it stays on the ground.</summary>
        internal bool IsClamp;
    }

    /// <summary>
    /// Which parts keep a flight from scoring (design 7.12): one whose values are not the race content table's, and, in a
    /// race made before all parts counted, one outside its part sets.
    /// </summary>
    internal static class UncountedParts
    {
        private const string FlagPart = "flag";

        /// <summary>
        /// The name the table has a part under: with dots, as the game writes it, and without the number
        /// that a snapshot may put behind it. The number is cut by the rule of
        /// <c>GhostVisualBuilder.TryExtractPartName</c>, which this module may not call.
        /// </summary>
        internal static string NameOf(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return null;
            int digits = raw.Length;
            while (digits > 0 && char.IsDigit(raw[digits - 1]))
                digits--;
            if (digits < raw.Length && digits > 0 && raw[digits - 1] == '_')
                raw = raw.Substring(0, digits - 1);
            return raw.Replace('_', '.');
        }

        /// <summary>
        /// A kerbal (one in a command seat is a part of the ship) or a flag. They count in every race and no
        /// table lists them: they have no part config, so the content dump leaves them out.
        /// </summary>
        private static bool IsBuiltIn(string name) => name == FlagPart || RaceLookTable.IsStockKerbalPart(name);

        /// <summary>
        /// The parts among <paramref name="parts"/> that keep the flight from scoring, each name once and
        /// in the order they come.
        /// </summary>
        /// <param name="changedNames"><see cref="RaceContentDiff.Changed"/>.</param>
        internal static void Classify(IEnumerable<FlownPart> parts, RaceContentTable table, ICollection<string> partSets,
            ICollection<string> changedNames, out List<FlownPart> uncounted, out List<FlownPart> changed)
        {
            uncounted = new List<FlownPart>();
            changed = new List<FlownPart>();
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlownPart flown in parts)
            {
                FlownPart part = flown;
                part.Name = NameOf(flown.Name);
                if (part.IsClamp || part.Name == null || IsBuiltIn(part.Name) || listed.Contains(part.Name))
                    continue;
                List<FlownPart> list =
                    !RacePartSets.CountsAll(partSets) && table.CountedPart(part.Name, partSets) == null ? uncounted
                    : changedNames.Contains(part.Name) || changedNames.Contains(RaceContentDiff.VariantKey(part.Name, part.VariantName)) ? changed
                    : null;
                if (list == null)
                    continue;
                listed.Add(part.Name);
                list.Add(part);
            }
        }
    }
}
