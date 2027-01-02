using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Every number of the Statistics and Records tabs and the milestones without points, in the order the tabs show them (plan R9,
    /// sections 2 and 4). To take an entry out is to delete its row here and its test: nothing else names one. Not here, as no flight
    /// saves it: the most science in one transmission.
    /// </summary>
    internal static class StatTable
    {
        /// <summary>Between an entry's id and the world, or the name, in the id of a row.</summary>
        internal const char NameMark = '/';

        internal static readonly IReadOnlyList<StatEntry> Entries = Array.AsReadOnly(new[]
        {
            // Milestones without points: when it was done first.
            new StatEntry("splashdown", StatTab.Milestones, w => w.MayHaveSea, "First splashdown", StatUnit.Date, StatBest.Least, 1,
                "The first time a ship came down on the water of this world and stayed down for 10 s.",
                FlightRules.Splashdown, readsShips: true, needsSea: true),
            new StatEntry("supply-flight", StatTab.Milestones, null, "First supply flight", StatUnit.Date, StatBest.Least, 1,
                "The first time a ship gave cargo to a ship of another launch and undocked again. Only flights flown by hand count, no loops and no routes.",
                FlightRules.SupplyFlight, readsShips: true),
            new StatEntry("one-piece-orbit", StatTab.Milestones, null, "Into orbit in one piece", StatUnit.Date, StatBest.Least, 1,
                "The first time a ship went from its launch into a stable orbit with no part dropped or lost. Launch clamps may stay behind.",
                FlightRules.OnePieceOrbit, readsShips: true),
            new StatEntry("jetpack-orbit", StatTab.Milestones, w => w.HasGround, "Into orbit by jetpack", StatUnit.Date, StatBest.Least, 1,
                "The first time a kerbal left the ground and reached a stable orbit around this world with no ship.",
                FlightRules.JetpackOrbit, readsShips: true),

            // Statistics: how many times, or how much in all.
            new StatEntry("launches", StatTab.Statistics, null, "Launches", StatUnit.Count, StatBest.None, 1,
                "How many ships the player launched. A launch that does not score is not counted.",
                StatRules.Launches),
            new StatEntry("landings", StatTab.Statistics, null, "Landings", StatUnit.Count, StatBest.None, 1,
                "How often a ship came down and stayed down for 10 s, after at least 10 s in flight. A splashdown counts, a kerbal and debris do not.",
                FlightRules.Landings, readsShips: true),
            new StatEntry("dockings", StatTab.Statistics, null, "Dockings", StatUnit.Count, StatBest.None, 1,
                "How often two ships became one, in space or on the ground.",
                FlightRules.Dockings, readsShips: true),
            new StatEntry("kerbals-outside", StatTab.Statistics, null, "Kerbals outside", StatUnit.Count, StatBest.None, 1,
                "How often a kerbal left a ship.",
                FlightRules.KerbalsOutside, readsShips: true),
            new StatEntry("ships-recovered", StatTab.Statistics, null, "Ships recovered", StatUnit.Count, StatBest.None, 1,
                "How many ships were recovered. Kerbals and debris do not count.",
                FlightRules.ShipsRecovered, readsShips: true),
            new StatEntry("ships-crashed", StatTab.Statistics, null, "Ships crashed", StatUnit.Count, StatBest.None, 1,
                "How many ships were destroyed. Debris does not count, and neither does a stage that was dropped with nobody aboard and not flown afterwards.",
                FlightRules.ShipsCrashed, readsShips: true),
            new StatEntry("time-in-flight", StatTab.Statistics, null, "Time in flight", StatUnit.Duration, StatBest.None, 1,
                "The time that each ship was off the ground, in space too, up to its last flight, added up. Two docked ships count as one.",
                FlightRules.TimeInFlight, readsShips: true),
            new StatEntry("distance-driven", StatTab.Statistics, null, "Distance driven", StatUnit.Distance, StatBest.None, 1,
                "How far ships drove on their wheels. The roll before a takeoff and after a landing does not count.",
                FlightRules.DistanceDriven, readsShips: true),
            new StatEntry("debris-in-orbit", StatTab.Statistics, null, "Debris left in orbit", StatUnit.Count, StatBest.None, 1,
                "How many dropped stages and broken-off pieces were left in a stable orbit, those that were deleted later too.",
                FlightRules.DebrisLeft, readsShips: true),
            new StatEntry("worlds-visited", StatTab.Statistics, null, "Worlds visited", StatUnit.Count, StatBest.None, 1,
                "How many worlds a ship or a kerbal came to, the Sun too. Kerbin does not count.",
                FlightRules.WorldsVisited, readsShips: true),
            new StatEntry("worlds-landed", StatTab.Statistics, null, "Worlds landed on", StatUnit.Count, StatBest.None, 1,
                "On how many worlds a ship came down and stayed down for 10 s. Kerbin does not count.",
                FlightRules.WorldsLanded, readsShips: true),
            new StatEntry("flags", StatTab.Statistics, null, "Flags planted", StatUnit.Count, StatBest.None, 1,
                "How many flags the player's kerbals planted, those that were taken away again too.",
                StatRules.FlagsPlanted),
            new StatEntry("anomalies", StatTab.Statistics, null, "Anomalies discovered", StatUnit.Count, StatBest.None, 1,
                "How many anomalies the player found, each once. Nobody is told which ones.",
                StatRules.AnomaliesFound),
            new StatEntry("rival-flags", StatTab.Statistics, null, "Rivals' flags visited", StatUnit.Count, StatBest.None, 1,
                "Beside how many flags of the rivals a ship or a kerbal stood, within 100 m and while the flag was there. Flags on Kerbin do not count.",
                FlightRules.RivalFlagsVisited, readsShips: true, changesWithRivals: true),
            new StatEntry("fleet-space", StatTab.Statistics, null, "Fleet in space", StatUnit.Count, StatBest.None, 1,
                "How many ships of the player are in space now.",
                FlightRules.FleetInSpace, readsShips: true),
            new StatEntry("fleet-ground", StatTab.Statistics, null, "Fleet on the ground", StatUnit.Count, StatBest.None, 1,
                "How many ships of the player stand on a world or float on its water now.",
                FlightRules.FleetOnGround, readsShips: true),
            new StatEntry("supply-flights", StatTab.Statistics, null, "Supply flights flown", StatUnit.Count, StatBest.None, 1,
                "How many ships gave cargo to a ship of another launch and undocked again. Only flights flown by hand count, no loops and no routes.",
                FlightRules.SupplyFlights, readsShips: true),
            new StatEntry("routes", StatTab.Statistics, null, "Supply routes set up", StatUnit.Count, StatBest.None, 1,
                "How many supply routes the player has now.",
                StatRules.RoutesSetUp),

            // Records of a world.
            new StatEntry("around-by-air", StatTab.Records, w => w.HasAir && !w.IsSun, "Around by air", StatUnit.Duration, StatBest.Least, 1,
                "The fastest flight around this world: low, in the lowest third of its air all the way, past the opposite side and back to within 50 km of where it began.",
                FlightRules.AroundByAir, readsShips: true),
            new StatEntry("peak", StatTab.Records, w => w.HasGround, "Highest peak", StatUnit.Distance, StatBest.Most, 1,
                "The highest ground that a ship or a kerbal stood or drove on, in a stay of at least 10 s.",
                FlightRules.HighestPeak, readsShips: true),
            new StatEntry("lowest", StatTab.Records, w => w.HasGround, "Lowest point", StatUnit.Distance, StatBest.Least, 1,
                "The lowest ground that a ship or a kerbal stood or drove on, in a stay of at least 10 s. Water does not count.",
                FlightRules.LowestPoint, readsShips: true),
            new StatEntry("dive", StatTab.Records, w => w.MayHaveSea, "Deepest dive", StatUnit.Distance, StatBest.Most, 1,
                "How deep a ship went under water. Less than 10 m is no dive.",
                FlightRules.DeepestDive, readsShips: true, needsSea: true),
            new StatEntry("deep-in-air", StatTab.Records, w => w.HasAir && !w.HasGround && !w.IsSun, "Deepest in the air", StatUnit.Distance, StatBest.Least, 1,
                "The lowest height of a ship in the air of this world, which has no ground. The ship must fly on for 10 s after it.",
                FlightRules.DeepestInAir, readsShips: true),

            new StatEntry("fastest-landing", StatTab.Records, w => w.HasGround && !w.IsHome, "Fastest landing", StatUnit.Duration, StatBest.Least, 1,
                "The shortest time from a launch on Kerbin to a landing on this world that held for 10 s. Of ships that docked on the way the first launch counts.",
                FlightRules.FastestLanding, readsShips: true),
            new StatEntry("around-by-land", StatTab.Records, w => w.HasGround, "Around by land or water", StatUnit.Duration, StatBest.Least, 1,
                "The fastest way of a ship around this world on ground or water, never off it for more than 30 s: past the opposite side and back to within 50 km "
                + "of where it began, on a small world to within 10 degrees.",
                FlightRules.AroundByLand, readsShips: true),

            // Records by what is measured.
            new StatEntry("mun-and-back", StatTab.Records, StatGroups.Speed, "Mun and back", StatUnit.Duration, StatBest.Least, 1,
                "The shortest time from a launch to a landing back on Kerbin, with a landing on the Mun between, by the ship or by a lander that came back to it. "
                + "Of ships that docked on the way the first launch counts.",
                FlightRules.MunAndBack, readsShips: true, needsWorlds: FlightRules.OneMoon),
            new StatEntry("mun-and-minmus", StatTab.Records, StatGroups.Speed, "Mun and Minmus in one trip", StatUnit.Duration, StatBest.Least, 1,
                "The shortest time from a launch to a landing back on Kerbin, with landings on the Mun and on Minmus between, each with a kerbal aboard. "
                + "Of ships that docked on the way the first launch counts.",
                FlightRules.MunAndMinmus, readsShips: true, needsWorlds: FlightRules.TwoMoons),
            new StatEntry("jool-5", StatTab.Records, StatGroups.Speed, "Jool-5", StatUnit.Duration, StatBest.Least, 1,
                "The shortest time from a launch to a landing back on Kerbin, with landings on all five moons of Jool between, each with a kerbal aboard. "
                + "Of ships that docked on the way the first launch counts.",
                FlightRules.JoolFive, readsShips: true, needsWorlds: FlightRules.MoonsOfJool),
            new StatEntry("fastest-ship", StatTab.Records, StatGroups.Speed, "Fastest ship", StatUnit.Speed, StatBest.Most, 1,
                "The highest speed of a ship, as the navball shows it in orbit.",
                FlightRules.FastestShip, readsShips: true),
            new StatEntry("fastest-to-orbit", StatTab.Records, StatGroups.Speed, "Fastest to orbit", StatUnit.Duration, StatBest.Least, 1,
                "The shortest time from a launch to a stable orbit around the same world.",
                FlightRules.FastestToOrbit, readsShips: true),
            new StatEntry("fastest-docking", StatTab.Records, StatGroups.Speed, "Fastest docking", StatUnit.Duration, StatBest.Least, 1,
                "The shortest time from a launch to the first docking in flight with a ship of another launch.",
                FlightRules.FastestDocking, readsShips: true),
            new StatEntry("fastest-on-wheels", StatTab.Records, StatGroups.Speed, "Fastest on wheels", StatUnit.Speed, StatBest.Most, 1,
                "The highest speed of a ship that drove on its wheels for at least 10 m. The roll before a takeoff and after a landing does not count.",
                FlightRules.FastestOnWheels, readsShips: true),
            new StatEntry("farthest-from-sun", StatTab.Records, StatGroups.Distance, "Farthest from the Sun", StatUnit.Distance, StatBest.Most, 1,
                "How far from the middle of the Sun a ship came.",
                FlightRules.FarthestFromSun, readsShips: true),
            new StatEntry("closest-to-sun", StatTab.Records, StatGroups.Distance, "Closest to the Sun", StatUnit.Distance, StatBest.Least, 1,
                "How near to the middle of the Sun a ship came.",
                FlightRules.ClosestToSun, readsShips: true),
            new StatEntry("longest-drive", StatTab.Records, StatGroups.Distance, "Longest drive", StatUnit.Distance, StatBest.Most, 1,
                "The longest way that a ship drove on its wheels from one flight to the next, with stops. The roll before a takeoff and after a landing does not count.",
                FlightRules.LongestDrive, readsShips: true),
            new StatEntry("longest-glide", StatTab.Records, StatGroups.Distance, "Longest glide", StatUnit.Distance, StatBest.Most, 1,
                "The longest way of a ship through the air to its landing with no engine and no parachute, at least 1 km and twice as far as it came down. "
                + "It begins in the lowest third of the air.",
                FlightRules.LongestGlide, readsShips: true),
            new StatEntry("rover-jump", StatTab.Records, StatGroups.Distance, "Longest rover jump", StatUnit.Distance, StatBest.Most, 1,
                "The longest jump of a ship that rolled on its wheels before it, with no engine.",
                FlightRules.LongestRoverJump, readsShips: true),
            new StatEntry("jetpack-hop", StatTab.Records, StatGroups.Distance, "Longest jetpack hop on the Mun", StatUnit.Distance, StatBest.Most, 1,
                "The longest way of a kerbal over the Mun, from leaving the ground to the next touch of it.",
                FlightRules.LongestJetpackHop, readsShips: true),
            new StatEntry("longest-mission", StatTab.Records, StatGroups.Distance, "Longest mission", StatUnit.Duration, StatBest.Most, 1,
                "The longest time from a launch to a landing on the same world, for a ship that was in space.",
                FlightRules.LongestMission, readsShips: true),
            new StatEntry("solid-boosters", StatTab.Records, StatGroups.Ships, "Most solid boosters at once", StatUnit.Count, StatBest.Most, 1,
                "The most solid boosters that burned at the same time on one ship. Small motors that push a stage away do not count.",
                FlightRules.MostSolidBoosters, readsShips: true),
            new StatEntry("stages-home", StatTab.Records, StatGroups.Ships, "Most stages brought home", StatUnit.Count, StatBest.Most, 1,
                "The most pieces of one launch that landed whole on the world they came from, the last ship too.",
                FlightRules.MostStagesHome, readsShips: true),
            new StatEntry("formation", StatTab.Records, StatGroups.Ships, "Biggest formation", StatUnit.Count, StatBest.Most, 1,
                "The most ships, each from its own launch, that flew together: all of them within 200 m of one for 10 s, in the lowest third of the air of a world.",
                FlightRules.BiggestFormation, readsShips: true),
            new StatEntry("launches-at-once", StatTab.Records, StatGroups.Ships, "Most own launches at once", StatUnit.Count, StatBest.Most, 1,
                "The most ships, each from its own launch on Kerbin, that were between the ground and space at the same moment. Only ships that reached space count.",
                FlightRules.LaunchesAtOnce, readsShips: true),
            new StatEntry("worlds-one-trip", StatTab.Records, StatGroups.Explored, "Most worlds landed on in one trip", StatUnit.Count, StatBest.Most, 1,
                "On how many worlds the ships of one launch landed for 10 s before they were back on Kerbin, which does not count. A lander of another launch counts "
                + "when it came back to one of them that landed later.",
                FlightRules.WorldsInOneTrip, readsShips: true),
            new StatEntry("most-anomalies", StatTab.Records, StatGroups.Explored, "Most anomalies", StatUnit.Count, StatBest.Most, 1,
                "The player who found the most anomalies on all worlds together. Of two with the same number, the one who had it first.",
                StatRules.MostAnomalies, addsUp: true),
            new StatEntry("anomalies-one-trip", StatTab.Records, StatGroups.Explored, "Most anomalies in one trip", StatUnit.Count, StatBest.Most, 1,
                "The most anomalies that the ships and kerbals of one launch found before they were back on Kerbin from space. Only the first find of each anomaly counts.",
                FlightRules.AnomaliesInOneTrip, readsShips: true),
            new StatEntry("supply", StatTab.Records, StatGroups.Supply, FlightRules.Given, "Cargo", StatUnit.Count, StatBest.Most, 1,
                "The most of it that a ship gave to a ship of another launch at one docking. Only flights flown by hand count, no loops and no routes.",
                FlightRules.MostGiven, readsShips: true),
            new StatEntry("most-stops", StatTab.Records, StatGroups.Supply, "Most stops", StatUnit.Count, StatBest.Most, 1,
                "The most ships that one supply flight gave cargo to.",
                FlightRules.MostStops, readsShips: true),
            new StatEntry("closest-to-pad", StatTab.Records, StatGroups.Landings, "Closest to the own launch pad", StatUnit.Distance, StatBest.Least, 1,
                "How near to the place of its launch a ship landed after it was in space.",
                FlightRules.ClosestToPad, readsShips: true),
            new StatEntry("parachute-jump", StatTab.Records, StatGroups.Landings, "Highest parachute jump", StatUnit.Distance, StatBest.Most, 1,
                "How high above the ground a kerbal left a ship in the air who then landed by parachute.",
                FlightRules.HighestParachuteJump, readsShips: true),
            new StatEntry("kerbals-landed", StatTab.Records, StatGroups.Landings, "Most kerbals landed", StatUnit.Count, StatBest.Most, 1,
                "The most kerbals aboard one ship that came down and stayed down for 10 s.",
                FlightRules.MostKerbalsLanded, readsShips: true),
            new StatEntry("biggest-crash", StatTab.Records, StatGroups.HallOfShame, "Biggest crash", StatUnit.Count, StatBest.Most, 1,
                "The most parts that a ship lost within 2 s. A dropped stage that hits the ground by itself does not count.",
                FlightRules.BiggestCrash, readsShips: true),
            new StatEntry("most-crashed", StatTab.Records, StatGroups.HallOfShame, "Most ships crashed", StatUnit.Count, StatBest.Most, 1,
                "The player with the most ships destroyed. A stage that was dropped with nobody aboard and not flown afterwards does not count.",
                FlightRules.MostCrashed, readsShips: true, addsUp: true),
            new StatEntry("most-debris", StatTab.Records, StatGroups.HallOfShame, "Most debris left in orbit", StatUnit.Count, StatBest.Most, 1,
                "The player who left the most dropped stages and broken-off pieces in a stable orbit.",
                FlightRules.MostDebris, readsShips: true, addsUp: true),
        });

        private static readonly Dictionary<string, StatEntry> ById = Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);

        /// <summary>The entry of a row of a standing; null for one that this build does not know.</summary>
        internal static StatEntry Of(string rowId)
        {
            int end = rowId.IndexOf(NameMark);
            StatEntry entry;
            return ById.TryGetValue(end < 0 ? rowId : rowId.Substring(0, end), out entry) && end >= 0 == entry.HasMany ? entry : null;
        }

        /// <summary><see cref="StatEntry.ChangesWithRivals"/> of a row of a standing.</summary>
        internal static bool IsNoNews(string rowId) => Of(rowId)?.ChangesWithRivals == true;
    }
}
