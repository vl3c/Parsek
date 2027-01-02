using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The ladder's extra entries (design 7.9; owner, 2026-12-28: "with points, but there are extra entries in the scoring
    /// table"): 23 rows, 683 points, each listed with its world by <see cref="LadderStandard1"/>.
    /// <para>
    /// The ids are stock's own (decompiled <c>KSPAchievements</c>, 1.12.5): <c>PointOfInterest</c> is <c>POI</c>, the
    /// world and the object's name; <c>TargetedLanding</c> is the landed-at tag and <c>Landing</c>, and completes when a ship whose log
    /// has the home world's sub-orbit, orbit or fly-by comes down there from flight. Both are once-ever nodes.
    /// </para>
    /// <para>
    /// An anomaly is worth what stock's formula gives for a point of interest there, also where stock hands out a technology in the
    /// place of funds, and a landing what it gives for a stunt at Kerbin. Stock has nothing like the sets.
    /// </para>
    /// </summary>
    internal static class LadderAchievements
    {
        /// <summary>The steps of the row ids: the rows have names of their own, so that no anomaly's id is ever a row's.</summary>
        internal const string Anomaly = "Anomaly", AtHome = "KSCLanding", OnRunway = "RunwayLanding", OnPad = "LaunchPadLanding",
            AllMoons = "AllMoons", Flags = "Flags";

        private const string Home = "Kerbin";

        private static readonly string[] MoonsOfKerbin = { "Mun", "Minmus" }, MoonsOfJool = { "Laythe", "Vall", "Tylo", "Bop", "Pol" };

        private static readonly string[] FlagWorlds =
        {
            "Mun", "Minmus", "Moho", "Eve", "Gilly", "Duna", "Ike", "Dres", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo",
        };

        /// <summary>
        /// Without the seven stock points of interest that are launch sites: IslandAirfield, Desert_Airfield,
        /// Woomerang_Launch_Site, Crater_Launch_Site, MahiMahi_Launch_Site, Cove_Launch_Site and GlacierLake_Launch_Site; and without Kerbin's Monolith00, two kilometres
        /// from the stock launch pad, which one player of four would have at the door.
        /// </summary>
        /// <remarks><see cref="RaceLadder"/> is made from these rows, so nothing here may ask it: it is not there yet.</remarks>
        private static readonly Dictionary<string, LadderMilestone> Anomalies = new[]
        {
            Find(Home, 5, "KSC2", "UFO", "Pyramids", "Monolith01", "Monolith02", "Randolith", "Anniversary1", "Anniversary2"),
            Find("Mun", 17, "ArmstrongMemorial", "UFO", "RockArch00", "RockArch01", "RockArch02", "Monolith00", "Monolith01", "Monolith02", "Randolith"),
            Find("Minmus", 19, "Monolith00", "Randolith"),
            Find("Moho", 36, "Randolith"),
            Find("Eve", 28, "Randolith"),
            Find("Gilly", 32, "Randolith"),
            Find("Duna", 28, "Pyramid", "MSL", "Face", "Randolith", "Anniversary4"),
            Find("Ike", 28, "Randolith", "Anniversary5"),
            Find("Dres", 32, "Randolith", "Anniversary6"),
            Find("Laythe", 40, "Randolith", "Anniversary7"),
            Find("Vall", 40, "Icehenge", "Randolith"),
            Find("Tylo", 40, "Cave", "Randolith"),
            Find("Bop", 40, "DeadKraken", "Randolith"),
            Find("Pol", 40, "Randolith"),
            Find("Eeloo", 47, "Randolith", "Anniversary3"),
        }.ToDictionary(row => row.Id.Substring(0, row.Id.IndexOf('/')), StringComparer.Ordinal);

        private static readonly HashSet<string> AnomalyIds = new HashSet<string>(Anomalies.Values.SelectMany(row => row.StockIds), StringComparer.Ordinal);

        /// <summary>A stock milestone that is the find of an anomaly, as the rows of the ladder count them.</summary>
        internal static bool IsAnomaly(string stockId) => AnomalyIds.Contains(stockId);

        /// <summary>How many anomalies the ladder knows on a world.</summary>
        internal static int AnomaliesOn(string world)
        {
            LadderMilestone row;
            return Anomalies.TryGetValue(world, out row) ? row.StockIds.Count() : 0;
        }

        /// <summary>The rows listed under a world, behind its steps.</summary>
        internal static IEnumerable<LadderMilestone> Of(string world)
        {
            LadderMilestone anomaly;
            if (Anomalies.TryGetValue(world, out anomaly))
                yield return anomaly;
            if (world == "Jool")
                yield return LadderMilestone.Set("Jool/" + AllMoons, 74, MoonsOfJool.Length, MoonsOfJool.Select(Landed));
            if (world != Home)
                yield break;
            yield return LadderMilestone.Named(Home + "/" + AtHome, 5, "KSCLanding");
            yield return LadderMilestone.Named(Home + "/" + OnRunway, 5, "RunwayLanding");
            yield return LadderMilestone.Named(Home + "/" + OnPad, 5, "LaunchPadLanding");
            yield return LadderMilestone.Set(Home + "/" + AllMoons, 35, MoonsOfKerbin.Length, MoonsOfKerbin.Select(Landed));
            yield return FlagsOn(5, 21);
            yield return FlagsOn(10, 30);
            yield return FlagsOn(14, 36);
        }

        private static LadderMilestone Find(string world, int points, params string[] names)
        {
            return LadderMilestone.Named(world + "/" + Anomaly, points, Array.ConvertAll(names, name => "POI" + world + name));
        }

        private static string[] Landed(string world)
        {
            return new[] { world + "/Landing", world + "/Splashdown" };
        }

        /// <summary>Of the flags alone: the row "surface EVA or flag" also takes a walk.</summary>
        private static LadderMilestone FlagsOn(int worlds, int points)
        {
            return LadderMilestone.Set(Home + "/" + Flags + worlds.ToString(System.Globalization.CultureInfo.InvariantCulture), points, worlds,
                FlagWorlds.Select(world => new[] { world + "/FlagPlant" }));
        }
    }
}
