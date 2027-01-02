using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// The rules of the entries that the saved flights answer (plan R9, section 4, source F), by subject: one named rule for each row of
    /// <see cref="StatTable"/>. Each reads <see cref="OwnFacts"/> alone, no other rule, and is asked only when its ships are there. What does
    /// not count is already out of them. Here is what the rules share.
    /// </summary>
    internal static partial class FlightRules
    {
        private static IEnumerable<ShipFacts> Of(OwnFacts facts, FlightKind kind) => facts.Ships.Where(s => s.CraftKind == kind);

        /// <summary>A kerbal outside too, and no debris.</summary>
        private static IEnumerable<ShipFacts> ShipsAndKerbals(OwnFacts facts) => facts.Ships.Where(s => s.CraftKind != FlightKind.Debris);

        private static IEnumerable<ShipFacts> Ships(OwnFacts facts) => Of(facts, FlightKind.Craft);

        private static StatValue? Of(double value, ShipStay stay) => StatValue.Of(value, stay.UT, stay.RecordingId);

        /// <summary>A landing as a milestone: its value is its date.</summary>
        private static StatValue? At(ShipStay stay) => Of(stay.UT, stay);

        private static StatValue? Best(IEnumerable<StatValue?> values, bool least = false)
        {
            StatValue? best = null;
            foreach (StatValue? value in values)
                best = ShipFacts.Better(best, value, least);
            return best;
        }

        private static StatValue? Earliest(IEnumerable<StatValue> dates) => Earliest(dates.Select(d => (StatValue?)d));

        private static StatValue? Earliest(IEnumerable<StatValue?> dates) => Best(dates, least: true);

        private static StatValue? AtLeast(double limit, StatValue? value) => value?.Value >= limit ? value : null;

        /// <summary>Null without an own launch, and for a flight that began in the air: that was no launch.</summary>
        private static string LaunchWorld(ShipFacts ship)
        {
            List<FlightStretch> stretches = ship.OwnLaunch?.Facts.Stretches;
            return stretches != null && stretches.Count > 0 && stretches[0].On != Footing.Off ? stretches[0].World : null;
        }

        /// <summary>The time from the ship's own launch to a date; null without one of them.</summary>
        private static StatValue? SinceLaunch(ShipFacts ship, StatValue? then)
        {
            ShipFlight launch = ship.OwnLaunch;
            return launch == null || then == null || LaunchWorld(ship) == null ? null : (StatValue?)StatValue.Of(then.Value.UT - launch.Facts.StartUT, then.Value.UT, then.Value.RecordingId);
        }
    }
}
