using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // How flights ended, and what is left of them.
    internal static partial class FlightRules
    {
        /// <summary>What is lost within this time of the first part is one crash.</summary>
        private const double CrashSeconds = 2;

        internal static StatValue? ShipsRecovered(OwnFacts facts) => StatValue.Total(Ships(facts).Count(s => EndedAs(s, FlightEnding.Recovered)));

        internal static StatValue? ShipsCrashed(OwnFacts facts) => StatValue.Total(Crashed(facts).Count());

        internal static StatValue? DebrisLeft(OwnFacts facts) => StatValue.Total(DebrisInOrbit(facts).Count());

        internal static StatValue? FleetInSpace(OwnFacts facts) => StatValue.Total(Fleet(facts).Count(isDown => !isDown));

        internal static StatValue? FleetOnGround(OwnFacts facts) => StatValue.Total(Fleet(facts).Count(isDown => isDown));

        internal static StatValue? MostStagesHome(OwnFacts facts) => Best(facts.Ships.Where(s => s.CraftKind != FlightKind.Kerbal && s.LaunchId != null)
            .GroupBy(s => s.LaunchId, StringComparer.Ordinal).Select(StagesHome));

        internal static StatValue? BiggestCrash(OwnFacts facts) => Best(facts.Ships.Where(s => s.CraftKind != FlightKind.Kerbal)
            .GroupBy(s => s.LaunchId ?? s.Key, StringComparer.Ordinal).Select(BiggestCrashOf));

        internal static StatValue? MostCrashed(OwnFacts facts) => Counted(Crashed(facts));

        internal static StatValue? MostDebris(OwnFacts facts) => Counted(DebrisInOrbit(facts));

        /// <summary>A stage that was dropped with nobody aboard and that nobody flew on is no crash of the player's.</summary>
        private static IEnumerable<ShipFacts> Crashed(OwnFacts facts) => Ships(facts).Where(s => s.WasFlown && EndedAs(s, FlightEnding.Destroyed));

        private static bool EndedAs(ShipFacts ship, FlightEnding ending) => ship.Last.Facts.Ending == ending && ship.Last.Counts(ship.Last.Facts.EndUT);

        private static IEnumerable<ShipFacts> DebrisInOrbit(OwnFacts facts)
        {
            return Of(facts, FlightKind.Debris).Where(d => d.Last.Facts.EndsInStableOrbit && d.Last.Counts(d.Last.Facts.EndUT));
        }

        /// <summary>How many, with the date of the last one, which made the number.</summary>
        private static StatValue? Counted(IEnumerable<ShipFacts> ended)
        {
            List<FlightFacts> ends = ended.Select(s => s.Last.Facts).OrderBy(e => e.EndUT).ThenBy(e => e.RecordingId, StringComparer.Ordinal).ToList();
            return ends.Count == 0 ? null : (StatValue?)StatValue.Of(ends.Count, ends[ends.Count - 1].EndUT, ends[ends.Count - 1].RecordingId);
        }

        /// <summary>For each ship that stands in the world now: whether it is on the ground or on water.</summary>
        private static IEnumerable<bool> Fleet(OwnFacts facts)
        {
            var left = new HashSet<string>(facts.Leftovers.Where(l => l.UntilUT == null).Select(l => l.RecordingId), StringComparer.Ordinal);
            foreach (ShipFacts ship in Ships(facts))
            {
                ShipFlight last = ship.Flights.LastOrDefault(f => left.Contains(f.Facts.RecordingId));
                if (last != null && last.Counts(last.Facts.EndUT))
                    yield return last.Facts.Ending == FlightEnding.Landed || last.Facts.Ending == FlightEnding.Splashed
                        || last.Facts.Ending == FlightEnding.Open && last.Facts.Stretches.Count > 0 && last.Facts.Stretches[last.Facts.Stretches.Count - 1].On != Footing.Off;
            }
        }

        /// <summary>
        /// The parts that a ship and what broke off it lost within two seconds. A dropped booster that hits the ground by itself is no
        /// crash of the ship.
        /// </summary>
        private static StatValue? BiggestCrashOf(IEnumerable<ShipFacts> launchedTogether)
        {
            var losses = launchedTogether.SelectMany(s => s.Flights.SelectMany(f => f.Facts.Losses.Where(l => f.Counts(l.UT))
                .Select(l => new { l.UT, l.Parts, f.Facts.RecordingId, IsShip = s.IsShip && s.WasFlown }))).OrderBy(l => l.UT).ThenBy(l => l.RecordingId, StringComparer.Ordinal).ToList();
            StatValue? best = null;
            for (int first = 0, next; first < losses.Count; first = next)
            {
                int parts = 0;
                string ofShip = null;
                double ut = losses[first].UT;
                for (next = first; next < losses.Count && losses[next].UT - losses[first].UT <= CrashSeconds; next++)
                {
                    parts += losses[next].Parts;
                    if (ofShip != null || !losses[next].IsShip)
                        continue;
                    ofShip = losses[next].RecordingId;
                    ut = losses[next].UT;
                }
                if (ofShip != null)
                    best = ShipFacts.Better(best, StatValue.Of(parts, ut, ofShip));
            }
            return best;
        }

        /// <summary>How many pieces of one launch came down whole on the world they were launched from, the last capsule too.</summary>
        private static StatValue? StagesHome(IGrouping<string, ShipFacts> launchedTogether)
        {
            string home = launchedTogether.Select(LaunchWorld).FirstOrDefault(w => w != null);
            List<ShipStay> landed = launchedTogether.Select(s => s.Stays.LastOrDefault(l => l.IsLanding && l.World == home
                && l.Spells.Contains(s.Spells[s.Spells.Count - 1]) && s.Last.Facts.Ending != FlightEnding.Destroyed)).Where(l => l != null)
                .OrderBy(l => l.UT).ThenBy(l => l.RecordingId, StringComparer.Ordinal).ToList();
            return home == null || landed.Count == 0 ? null : Of(landed.Count, landed[landed.Count - 1]);
        }
    }
}
