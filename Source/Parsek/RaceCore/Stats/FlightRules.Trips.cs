using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // What needs several flights: trips there and back, the way round a world over its ground, and ships that fly at the same time.
    internal static partial class FlightRules
    {
        /// <summary>A longer time off the ground is a flight.</summary>
        private const double LongestHopSeconds = 30;
        /// <summary>Farther from where it was left nobody drove it: another ship carried it.</summary>
        private const double CarriedMetres = 1000;
        private const double AroundEndMetres = 50000;
        /// <summary>On a small world, where 50 km is half of it or more.</summary>
        private const double AroundEndDegrees = 10;
        private const double FormationSeconds = 10;
        /// <summary>One look each second: a cut between two flights can cost one.</summary>
        private const double MeetingSeamSeconds = 2;

        internal static readonly IReadOnlyList<string> OneMoon = Array.AsReadOnly(new[] { "Mun" }), TwoMoons = Array.AsReadOnly(new[] { "Mun", "Minmus" }),
            MoonsOfJool = Array.AsReadOnly(new[] { "Laythe", "Vall", "Tylo", "Bop", "Pol" });

        // ------------------------------------------------------------------ trips

        internal static StatValue? FastestLanding(OwnFacts facts, string world)
        {
            return Best(facts.Trips.SelectMany(t => t.Landings).Where(l => l.Down.World == world && !l.IsHome).Select(SinceFirstLaunch), least: true);
        }

        internal static StatValue? MunAndBack(OwnFacts facts) => ThereAndBack(facts, OneMoon, withKerbal: false);

        internal static StatValue? MunAndMinmus(OwnFacts facts) => ThereAndBack(facts, TwoMoons, withKerbal: true);

        internal static StatValue? JoolFive(OwnFacts facts) => ThereAndBack(facts, MoonsOfJool, withKerbal: true);

        internal static StatValue? WorldsInOneTrip(OwnFacts facts)
        {
            return Best(facts.Trips.Select(trip => LastOf(trip.AllLandings.Where(l => l.World != facts.StartWorld), l => l.World, l => Of(0, l))));
        }

        internal static StatValue? AnomaliesInOneTrip(OwnFacts facts)
        {
            List<StandingMilestone> finds = StatRules.FirstFinds(facts);
            return finds.Count == 0 ? null : Best(facts.Trips.Select(trip => LastOf(finds.Where(m => trip.Has(m.RecordingId, m.UT)), m => m.MilestoneId,
                m => StatValue.Of(0, m.UT, m.RecordingId))));
        }

        private static StatValue? SinceFirstLaunch(TripLanding landing)
        {
            return double.IsNaN(landing.FirstLaunchUT) ? null : (StatValue?)Of(landing.Down.UT - landing.FirstLaunchUT, landing.Down);
        }

        private static StatValue? ThereAndBack(OwnFacts facts, IReadOnlyList<string> worlds, bool withKerbal)
        {
            return Best(ComesHome(facts, worlds, withKerbal).Select(SinceFirstLaunch), least: true);
        }

        private static IEnumerable<TripLanding> ComesHome(OwnFacts facts, IReadOnlyList<string> worlds, bool withKerbal)
        {
            Func<ShipStay, bool> counts = l => !withKerbal || l.Touchdown.First.Kerbals > 0;
            return facts.Trips.SelectMany(t => t.Landings).Where(home => home.IsHome && counts(home.Down)
                && worlds.All(w => home.Before.Any(l => l.World == w && counts(l))));
        }

        internal static StatValue? CheapestMunTrip(OwnFacts facts)
        {
            return Best(ComesHome(facts, OneMoon, withKerbal: false).Select(home => OfLaunches(facts, home, f => f.ValueAtLaunch)), least: true);
        }

        /// <summary>Alone, because what a ship docks with on the way did part of the lifting.</summary>
        internal static StatValue? LightestThereAndBack(OwnFacts facts)
        {
            return Best(facts.Trips.SelectMany(t => t.Landings).Where(home => home.IsHome && home.Launches.Count == 1 && home.Before.Any(l => l.World != facts.StartWorld))
                .Select(home => OfLaunches(facts, home, f => f.WeightAtLaunch)), least: true);
        }

        /// <summary>Of all launches that led to a landing, added up; null where one of them is not known, or was not noted.</summary>
        private static StatValue? OfLaunches(OwnFacts facts, TripLanding home, Func<FlightFacts, double> atLaunch)
        {
            if (double.IsNaN(home.FirstLaunchUT))
                return null;
            double sum = Ships(facts).SelectMany(s => s.Flights).Where(f => home.Launches.Contains(f.Facts.RecordingId)).Sum(f => atLaunch(f.Facts));
            return sum > 0 ? (StatValue?)Of(sum, home.Down) : null;
        }

        /// <summary>How many there are, each name once, with the date of the last new one; null for none.</summary>
        private static StatValue? LastOf<T>(IEnumerable<T> inOrder, Func<T, string> name, Func<T, StatValue?> date)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            StatValue? last = null;
            foreach (T one in inOrder)
            {
                if (names.Add(name(one)))
                    last = date(one);
            }
            return last == null ? null : (StatValue?)StatValue.Of(names.Count, last.Value.UT, last.Value.RecordingId);
        }

        // ------------------------------------------------------------------ around a world

        internal static StatValue? AroundByLand(OwnFacts facts, string world) => Best(Ships(facts).Select(s => AroundByLandOf(s, world)), least: true);

        /// <summary>On wheels, sliding or afloat, all in one way. It stands where it was left until it is flown on.</summary>
        private static StatValue? AroundByLandOf(ShipFacts ship, string world)
        {
            StatValue? best = null;
            WayAround way = null;
            ShipSpell before = null, hop = null;
            foreach (ShipSpell spell in ship.Spells)
            {
                if (spell.IsOff)
                {
                    hop = spell;
                    continue;
                }
                bool isHere = spell.First.World == world;
                if (way != null && !(isHere && GoesOnOver(before, hop, spell)))
                    best = ShipFacts.Better(best, way.Close(), least: true);
                before = spell;
                hop = null;
                if (!isHere)
                    continue;
                for (int i = 0; i < spell.Parts.Count; i++)
                {
                    SpellPart part = spell.Parts[i];
                    if (i > 0 && IsCarried(spell.Parts[i - 1].Stretch, part.Stretch))
                        best = ShipFacts.Better(best, way.Close(), least: true);
                    way = way ?? new WayAround(Math.Min(AroundEndDegrees, AroundEndMetres / part.Stretch.WorldRadius * 180 / Math.PI));
                    foreach (FlightPlace place in part.Stretch.Places)
                    {
                        if (part.Flight.Counts(place.UT))
                            way.Add(place, part.Flight.Facts.RecordingId);
                    }
                }
            }
            return way == null ? best : ShipFacts.Better(best, way.Close(), least: true);
        }

        /// <param name="hop">The time off the ground between the two; null for none.</param>
        private static bool GoesOnOver(ShipSpell before, ShipSpell hop, ShipSpell next)
        {
            return hop == null ? !before.IsCut && !IsCarried(before.Last, next.First)
                : hop.Seconds <= LongestHopSeconds && !hop.AfterGap && !next.AfterGap;
        }

        private static bool IsCarried(FlightStretch left, FlightStretch next) => FlightPlace.Between(left.Until, next.From, next.WorldRadius) > CarriedMetres;

        // ------------------------------------------------------------------ at the same time

        private struct ShipAscent
        {
            internal double FromUT, UntilUT;
            internal string RecordingId;
        }

        /// <summary>Ships that were on their way from the ground into space, each from its own launch.</summary>
        internal static StatValue? LaunchesAtOnce(OwnFacts facts)
        {
            List<ShipAscent> ascents = Ships(facts).Where(s => facts.StartWorld != null && LaunchWorld(s) == facts.StartWorld).Select(AscentOf).Where(a => a != null)
                .Select(a => a.Value).OrderBy(a => a.FromUT).ThenBy(a => a.RecordingId, StringComparer.Ordinal).ToList();
            StatValue? best = null;
            for (int i = 0; i < ascents.Count; i++)
            {
                double ut = ascents[i].FromUT;
                int under = 0;
                for (int j = 0; j < ascents.Count && ascents[j].FromUT <= ut; j++)
                    under += ut < ascents[j].UntilUT ? 1 : 0;
                best = ShipFacts.Better(best, StatValue.Of(under, ut, ascents[i].RecordingId));
            }
            return AtLeast(2, best);
        }

        /// <summary>From leaving the ground to space, in one flight; null for a ship that never came there.</summary>
        private static ShipAscent? AscentOf(ShipFacts ship)
        {
            foreach (ShipSpell up in ship.Spells.Where(s => s.IsOff))
            {
                ShipSpell from = ship.BeforeIt(up);
                foreach (SpellPart part in up.Parts)
                {
                    foreach (FlightSpan space in part.Flight.Facts.InSpace)
                    {
                        if (space.FromUT < up.FromUT || space.FromUT >= part.UntilUT || !part.Flight.Counts(space.FromUT))
                            continue;
                        return from == null ? null : (ShipAscent?)new ShipAscent { FromUT = up.FromUT, UntilUT = space.FromUT, RecordingId = up.Parts[0].Flight.Facts.RecordingId };
                    }
                }
            }
            return null;
        }

        /// <summary>The most ships of other launches beside one for the same 10 seconds, and that one.</summary>
        internal static StatValue? BiggestFormation(OwnFacts facts)
        {
            var flightOf = new Dictionary<string, KeyValuePair<ShipFacts, ShipFlight>>(StringComparer.Ordinal);
            if (facts.Meetings.Count == 0)
                return null;
            foreach (ShipFacts ship in Ships(facts))
            {
                foreach (ShipFlight flight in ship.Flights)
                    flightOf[flight.Facts.RecordingId] = new KeyValuePair<ShipFacts, ShipFlight>(ship, flight);
            }
            // By the ship in the middle, and by the launch of each one beside it.
            var beside = new Dictionary<ShipFacts, SortedDictionary<string, List<FlightSpan>>>();
            foreach (FlightMeeting meeting in facts.Meetings.OrderBy(m => m.FromUT))
            {
                KeyValuePair<ShipFacts, ShipFlight> a, b;
                if (!flightOf.TryGetValue(meeting.RecordingId, out a) || !flightOf.TryGetValue(meeting.OtherId, out b))
                    continue;
                double until = Math.Min(a.Value.CountsUntil, b.Value.CountsUntil);
                AddBeside(beside, a.Key, b.Key, meeting, until);
                AddBeside(beside, b.Key, a.Key, meeting, until);
            }
            return Best(beside.Select(ship => FormationOf(ship.Key, ship.Value)));
        }

        private static void AddBeside(Dictionary<ShipFacts, SortedDictionary<string, List<FlightSpan>>> beside, ShipFacts ship, ShipFacts other, FlightMeeting meeting, double countsUntil)
        {
            double until = Math.Min(meeting.UntilUT, Math.Ceiling(countsUntil) - 1);
            if (ship.LaunchId == null || other.LaunchId == null || ship.LaunchId == other.LaunchId || until < meeting.FromUT)
                return;
            SortedDictionary<string, List<FlightSpan>> launches;
            if (!beside.TryGetValue(ship, out launches))
                beside[ship] = launches = new SortedDictionary<string, List<FlightSpan>>(StringComparer.Ordinal);
            List<FlightSpan> spans;
            if (!launches.TryGetValue(other.LaunchId, out spans))
                launches[other.LaunchId] = spans = new List<FlightSpan>();
            int last = spans.Count - 1;
            if (last < 0 || meeting.FromUT - spans[last].UntilUT > MeetingSeamSeconds)
                spans.Add(new FlightSpan { FromUT = meeting.FromUT, UntilUT = until });
            else
                spans[last] = new FlightSpan { FromUT = spans[last].FromUT, UntilUT = Math.Max(spans[last].UntilUT, until) };
        }

        private static StatValue? FormationOf(ShipFacts ship, SortedDictionary<string, List<FlightSpan>> launches)
        {
            StatValue? best = null;
            // The most are together from the moment one of them came.
            foreach (double from in launches.Values.SelectMany(spans => spans).Select(s => s.FromUT).Distinct())
            {
                double held = from + FormationSeconds;
                int others = launches.Values.Count(spans => spans.Exists(s => s.FromUT <= from && s.UntilUT >= held));
                if (others > 0)
                    best = ShipFacts.Better(best, StatValue.Of(others + 1, held, ship.FlightAt(held).Facts.RecordingId));
            }
            return best;
        }
    }
}
