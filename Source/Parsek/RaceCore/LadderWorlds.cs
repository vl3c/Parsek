using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The ladder's rows for the planets a planet mod adds (design 7.9, R7-17): the steps KSP's own planets have, each worth
    /// what stock's formula pays there, one point for each 1,000 funds, rounded. No row of <see cref="LadderStandard1"/>
    /// changes, also where the mod moves a planet of KSP's, and there are no extra entries (<see cref="LadderAchievements"/>).
    /// <para>
    /// Stock pays by the planet's recovery value (<c>ProgressUtilities.WorldFirstStandardReward</c>), which the game's
    /// content table has from its creator (the last cell of a <c>body</c> line).
    /// </para>
    /// </summary>
    internal static class LadderWorlds
    {
        // What stock pays in thousands where the recovery value is 1, and what each more of it adds (its Contracts.cfg, Progression).
        private const decimal Flyby = 20m, Orbit = 19.2m, Landing = 24m, Kerbal = 9.6m, WithAir = 1.5m, PerRecovery = 0.3m;

        // Behind it a number is some float's tail.
        private const int RecoveryDigits = 4;
        // Far above any pack's (the highest is 12.5), and the points stay whole numbers of ordinary size.
        private const double MostRecovery = 1000;

        /// <summary>Outward from the sun, each planet before its moons. A sun has no steps.</summary>
        internal static List<LadderMilestone> Rows(RaceContentTable table)
        {
            var rows = new List<LadderMilestone>();
            foreach (string planet in Outward(table.World))
            {
                RacePlanetPlace place = table.World.Places[planet];
                if (place.Parent.Length == 0 || RacePlanetPlace.Stock.ContainsKey(planet))
                    continue;
                decimal more = 1 + PerRecovery * (RecoveryOf(table.Bodies[planet]) - 1);
                bool hasAir = HasAir(table.World, planet);
                LadderStandard1.AddBody(rows, planet, Points(Flyby * more), Points(Orbit * more), place.HasGround ? Points(Landing * more) : 0,
                    place.HasGround ? Points(Kerbal * more) : 0, Points(Orbit * more),
                    place.HasGround ? Points(Landing * more * (hasAir ? WithAir : 1)) : 0);
            }
            return rows;
        }

        private static readonly int AirHeight = Array.IndexOf(RaceWorldValues.PlanetValues, "air height"),
            OrbitSize = Array.IndexOf(RaceWorldValues.PlanetValues, "orbit");

        internal static bool HasAir(RaceWorldReading world, string planet) => world.Planets[planet][AirHeight] > 0;

        private static int Points(decimal thousands) => Math.Max(1, (int)Math.Round(thousands, MidpointRounding.AwayFromZero));

        private static decimal RecoveryOf(string bodyLine)
        {
            double value;
            if (!double.TryParse(bodyLine.Substring(bodyLine.LastIndexOf('|') + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || !(value >= 0))
                return 1;
            return Math.Round((decimal)Math.Min(value, MostRecovery), RecoveryDigits);
        }

        /// <summary>Every world, each planet before its moons and those nearest to what they go around first.</summary>
        internal static List<string> Outward(RaceWorldReading world)
        {
            var order = new List<string>();
            foreach (string sun in world.Places.Where(p => p.Value.Parent.Length == 0).Select(p => p.Key).OrderBy(p => p, StringComparer.Ordinal))
                AddWithMoons(sun, world, order);
            // Those around a planet that is not there, or around each other: a table comes from another player.
            order.AddRange(world.Places.Keys.Where(p => !order.Contains(p)).OrderBy(p => p, StringComparer.Ordinal).ToList());
            return order;
        }

        private static void AddWithMoons(string planet, RaceWorldReading world, List<string> order)
        {
            order.Add(planet);
            foreach (string moon in world.Places.Where(p => p.Value.Parent == planet).Select(p => p.Key)
                .OrderBy(p => world.Planets[p][OrbitSize]).ThenBy(p => p, StringComparer.Ordinal))
                AddWithMoons(moon, world, order);
        }
    }
}
