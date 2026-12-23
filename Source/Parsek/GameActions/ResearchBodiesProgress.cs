using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What ResearchBodies knows about one planet, as the timeline keeps it (todo
    /// RESEARCHBODIES-SUPPORT): found or still hidden, and the research percentage. Absolute
    /// values, never a step, so two of them merge to the larger. Pure.
    /// </summary>
    internal struct ResearchBodiesProgress
    {
        internal bool Found;
        internal int Percent;

        /// <summary>Set by <see cref="Diff"/> alone, for the Timeline text; never saved.</summary>
        internal bool FirstFind;

        internal const int FullPercent = 100;

        private const string FoundKey = "found";
        private const string PercentKey = "percent";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// A value the mod can hold. The percentage is clamped to 0..100, and a planet with any
        /// research is found: the mod's <c>SetIndividualBodyDiscoveryLevel</c> calls itself
        /// without end for a hidden planet above 10%.
        /// </summary>
        internal static ResearchBodiesProgress Of(bool found, int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > FullPercent) percent = FullPercent;
            return new ResearchBodiesProgress { Found = found || percent > 0, Percent = percent };
        }

        internal bool IsNothing => !Found && Percent == 0;

        internal bool Covers(ResearchBodiesProgress other)
        {
            return (Found || !other.Found) && Percent >= other.Percent;
        }

        internal static ResearchBodiesProgress Merge(ResearchBodiesProgress a, ResearchBodiesProgress b)
        {
            return Of(a.Found || b.Found, a.Percent > b.Percent ? a.Percent : b.Percent);
        }

        /// <summary>The whole of <paramref name="live"/> when it holds more than
        /// <paramref name="known"/>, else null.</summary>
        internal static ResearchBodiesProgress? Diff(ResearchBodiesProgress known, ResearchBodiesProgress live)
        {
            if (known.Covers(live))
                return null;
            live.FirstFind = live.Found && !known.Found;
            return live;
        }

        /// <summary>The Timeline text: the find and the finished research. The monthly steps
        /// between them have none.</summary>
        internal string Label(string bodyName)
        {
            if (FirstFind)
                return "Discovered: " + bodyName;
            return Percent == FullPercent ? "Fully researched: " + bodyName : null;
        }

        /// <summary>The player stopped a plan: the mod sets the percentage back to 0 and keeps
        /// the planet found.</summary>
        internal static bool IsCleared(ResearchBodiesProgress known, ResearchBodiesProgress live)
        {
            return live.Percent < known.Percent;
        }

        internal string Encode()
        {
            return FoundKey + "=" + (Found ? "1" : "0") + "," + PercentKey + "=" + Percent.ToString(IC);
        }

        /// <summary>False for a text this build cannot read; unknown keys are skipped.</summary>
        internal static bool TryDecode(string text, out ResearchBodiesProgress value)
        {
            value = default(ResearchBodiesProgress);
            if (string.IsNullOrEmpty(text))
                return false;
            bool found = false;
            int percent = 0;
            bool any = false;
            foreach (string part in text.Split(','))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                string key = part.Substring(0, eq).Trim();
                int number;
                if (!int.TryParse(part.Substring(eq + 1).Trim(), NumberStyles.Integer, IC, out number))
                    continue;
                if (key == FoundKey) { found = number != 0; any = true; }
                else if (key == PercentKey) { percent = number; any = true; }
            }
            if (!any)
                return false;
            value = Of(found, percent);
            return true;
        }
    }
}
