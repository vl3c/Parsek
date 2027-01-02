using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>A drive that is neither the roll before a flight nor the one after it.</summary>
    internal struct ShipDrive
    {
        internal ShipStay Stay;
        internal ShipFlight Flight;
        internal FlightDrive Drive;
    }

    // The ways of a ship over the ground and low through the air.
    internal sealed partial class ShipFacts
    {
        private const double ShortestGlide = 1000;
        private const double GlideRatio = 2;
        /// <summary>Between the last sample of a glide and the touch.</summary>
        private const double ContactSeconds = 5;
        /// <summary>A ship that stands shakes by centimetres.</summary>
        private const double ShortestDrive = 10;
        private const double AroundEndMetres = 50000;
        private const double OppositeDegrees = 170;
        /// <summary>A start of the way round is tried at each so many-th place: one a degree.</summary>
        private const int AroundStartEvery = 4;

        internal IEnumerable<ShipDrive> Drives()
        {
            foreach (ShipStay stay in Stays)
            {
                for (int i = 0; i < stay.Spells.Count; i++)
                {
                    List<SpellPart> parts = stay.Spells[i].Parts;
                    bool comesIn = RollsIn(stay, i), goesOut = RollsOut(stay, i);
                    for (int p = 0; p < parts.Count; p++)
                    {
                        foreach (FlightDrive drive in parts[p].Stretch.Drives ?? NoDrives)
                        {
                            bool isLandingRoll = comesIn && drive.RollsIn && !parts.Take(p).Any(e => e.Stretch.StoodStill);
                            bool isTakeoffRoll = goesOut && drive.RollsOut && !parts.Skip(p + 1).Any(e => e.Stretch.StoodStill);
                            if (!isLandingRoll && !isTakeoffRoll)
                                yield return new ShipDrive { Stay = stay, Flight = parts[p].Flight, Drive = drive };
                        }
                    }
                }
            }
        }

        private static readonly List<FlightDrive> NoDrives = new List<FlightDrive>();

        /// <summary>It came down and has not stood since, bounces within the roll.</summary>
        private static bool RollsIn(ShipStay stay, int spell)
        {
            return stay.CameFrom != null && !stay.Spells.Take(spell).Any(s => s.StoodStill);
        }

        /// <summary>It goes up without standing once more; a hop that the ship did not come down from was the start of a flight too.</summary>
        private bool RollsOut(ShipStay stay, int spell)
        {
            ShipSpell last = stay.Spells[stay.Spells.Count - 1];
            return !last.IsCut && After(last) != null && !stay.Spells.Skip(spell + 1).Any(s => s.StoodStill);
        }

        internal double WayDriven => Drives().Sum(d => d.Drive.Way.Before(d.Flight.CountsUntil)?.Value ?? 0);

        /// <summary>The most it drove between two flights, stops within it.</summary>
        internal StatValue? LongestDrive()
        {
            StatValue? best = null;
            foreach (IGrouping<ShipStay, ShipDrive> stay in Drives().GroupBy(d => d.Stay))
            {
                double way = 0;
                StatValue? sum = null;
                foreach (ShipDrive drive in stay)
                {
                    StatStep? step = drive.Drive.Way.Before(drive.Flight.CountsUntil);
                    if (step != null)
                        sum = StatValue.Of(way += step.Value.Value, step.Value.UT, drive.Flight.Facts.RecordingId);
                }
                if (way >= ShortestDrive)
                    best = Better(best, sum);
            }
            return best;
        }

        internal StatValue? FastestOnWheels()
        {
            StatValue? best = null;
            foreach (ShipDrive drive in Drives())
            {
                StatStep? step = drive.Drive.TopSpeed.Before(drive.Flight.CountsUntil);
                if (step != null && drive.Drive.Way.Before(drive.Flight.CountsUntil)?.Value >= ShortestDrive)
                    best = Better(best, StatValue.Of(step.Value.Value, step.Value.UT, drive.Flight.Facts.RecordingId));
            }
            return best;
        }

        /// <summary>The longest way through the air between two places on the ground of one world.</summary>
        /// <param name="world">Null for any.</param>
        internal StatValue? LongestHop(string world, Func<ShipSpell, ShipSpell, bool> isOne)
        {
            StatValue? best = null;
            for (int i = 1; i + 1 < Spells.Count; i++)
            {
                ShipSpell hop = Spells[i], from = Spells[i - 1], to = Spells[i + 1];
                if (!hop.IsOff || hop.AfterGap || to.AfterGap || from.On != Footing.Land || to.On != Footing.Land || hop.Seconds < GlitchSeconds
                    || to.First.World != from.Last.World || world != null && to.First.World != world || to.Seconds < GlitchSeconds || !isOne(from, hop))
                    continue;
                double way = FlightPlace.Between(from.Last.Until, to.First.From, to.First.WorldRadius);
                best = Better(best, StatValue.Of(way, to.FromUT, to.Parts[0].Flight.Facts.RecordingId));
            }
            return best;
        }

        /// <summary>
        /// The longest way low in the air with no engine and no parachute that goes twice as far as it sinks, down to the landing. What
        /// falls out of space can come as far, but it lands under a parachute or with an engine, or not at all.
        /// </summary>
        internal StatValue? LongestGlide()
        {
            StatValue? best = null, sum = null;
            double way = 0, untilUT = double.NaN, top = 0, bottom = 0;
            string world = null;
            foreach (ShipFlight flight in Flights)
            {
                foreach (FlightGlide glide in flight.Facts.Glides)
                {
                    if (!(glide.FromUT - untilUT <= SeamSeconds) || glide.World != world)
                    {
                        best = Better(best, GlideOf(sum, top - bottom, untilUT));
                        way = 0;
                        sum = null;
                        top = glide.FromAltitude;
                    }
                    world = glide.World;
                    untilUT = glide.UntilUT;
                    top = Math.Max(top, glide.FromAltitude);
                    bottom = glide.UntilAltitude;
                    StatStep? step = glide.Way.Before(flight.CountsUntil);
                    if (step != null)
                        sum = StatValue.Of(way += step.Value.Value, step.Value.UT, flight.Facts.RecordingId);
                }
            }
            return Better(best, GlideOf(sum, top - bottom, untilUT));
        }

        private StatValue? GlideOf(StatValue? way, double sunk, double endedUT)
        {
            return way?.Value >= ShortestGlide && way.Value.Value >= GlideRatio * sunk && EndsAsGlide(endedUT) ? way : null;
        }

        private bool EndsAsGlide(double endedUT)
        {
            ShipStay landed = Stays.FirstOrDefault(s => s.CameFrom != null && s.UT >= endedUT - SeamSeconds);
            return landed != null && landed.Holds && landed.UT - endedUT <= ContactSeconds && !Burned(endedUT, landed.UT)
                && !Flights.Any(f => f.Facts.Canopies.Exists(ut => ut >= endedUT - SeamSeconds && ut < landed.UT));
        }

        private struct AirPlace
        {
            internal FlightPlace Place;
            internal string RecordingId;
        }

        /// <summary>The least time round a world low in its air: past the opposite side and back to within 50 km.</summary>
        internal StatValue? AroundByAir(string world)
        {
            StatValue? best = null;
            var way = new List<AirPlace>();
            double untilUT = double.NaN, radius = 0;
            foreach (ShipFlight flight in Flights)
            {
                foreach (FlightTrack track in flight.Facts.LowTracks)
                {
                    if (track.World != world)
                        continue;
                    if (!(track.FromUT - untilUT <= SeamSeconds))
                    {
                        best = Better(best, Around(way, radius), least: true);
                        way.Clear();
                    }
                    untilUT = track.UntilUT;
                    radius = track.WorldRadius;
                    way.AddRange(track.Places.Where(p => flight.Counts(p.UT)).Select(p => new AirPlace { Place = p, RecordingId = flight.Facts.RecordingId }));
                }
            }
            return Better(best, Around(way, radius), least: true);
        }

        private static StatValue? Around(List<AirPlace> way, double radius)
        {
            StatValue? best = null;
            double flown = 0;
            for (int i = 1; i < way.Count; i++)
                flown += FlightPlace.DegreesBetween(way[i - 1].Place, way[i].Place);
            // Past the opposite side and back is never less.
            if (flown < 2 * OppositeDegrees - 10)
                return null;
            for (int start = 0; start < way.Count; start += AroundStartEvery)
            {
                int at = start + 1;
                while (at < way.Count && FlightPlace.DegreesBetween(way[start].Place, way[at].Place) < OppositeDegrees)
                    at++;
                while (at < way.Count && FlightPlace.Between(way[start].Place, way[at].Place, radius) > AroundEndMetres)
                    at++;
                if (at >= way.Count)
                    continue;
                best = Better(best, StatValue.Of(way[at].Place.UT - way[start].Place.UT, way[at].Place.UT, way[at].RecordingId), least: true);
            }
            return best;
        }
    }
}
