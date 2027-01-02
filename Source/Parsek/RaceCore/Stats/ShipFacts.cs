using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>One flight of a ship, and up to which date it counts.</summary>
    internal sealed class ShipFlight
    {
        internal readonly FlightFacts Facts;
        internal readonly bool IsLaunch;
        /// <summary><see cref="FlightLink.IsDropped"/>.</summary>
        internal readonly bool IsDropped;
        internal readonly double CountsUntil;

        internal ShipFlight(FlightFacts facts, FlightLink link, double countsUntil)
        {
            Facts = facts;
            IsLaunch = link.IsLaunch;
            IsDropped = link.IsDropped;
            CountsUntil = countsUntil;
        }

        internal bool Counts(double ut) => ut < CountsUntil;

        /// <summary>What goes on in it, as it begins: the ship's own flight before it, and what docked, undocked or went aboard.</summary>
        internal readonly List<ShipArrival> Arrivals = new List<ShipArrival>();
        /// <summary>Something went on in it of which nobody knows where it came from.</summary>
        internal bool HasUnknownArrival;
    }

    internal struct ShipArrival
    {
        internal double UT;
        internal ShipFlight From;
    }

    /// <summary>A stretch of one flight, as far as it counts.</summary>
    internal struct SpellPart
    {
        internal ShipFlight Flight;
        internal FlightStretch Stretch;
        internal double UntilUT;
    }

    /// <summary>A time on the ground, on water or off both, over all the flights it goes on in.</summary>
    internal sealed class ShipSpell
    {
        internal readonly List<SpellPart> Parts = new List<SpellPart>();
        /// <summary>Nobody knows what was right before it.</summary>
        internal bool AfterGap;
        /// <summary>It was cut off at the date from which on nothing counts.</summary>
        internal bool IsCut;

        internal FlightStretch First => Parts[0].Stretch;
        internal FlightStretch Last => Parts[Parts.Count - 1].Stretch;
        internal Footing On => First.On;
        internal bool IsOff => On == Footing.Off;
        internal double FromUT => First.FromUT;
        internal double UntilUT => Parts[Parts.Count - 1].UntilUT;
        internal double Seconds => UntilUT - FromUT;
        internal bool StoodStill => Parts.Exists(p => p.Stretch.StoodStill);
    }

    /// <summary>The time from one flight to the next one: on the ground or on water, hops and bounces within it.</summary>
    internal sealed class ShipStay
    {
        internal readonly List<ShipSpell> Spells = new List<ShipSpell>();
        /// <summary>The flight before it; null when it did not come down.</summary>
        internal ShipSpell CameFrom;
        /// <summary>It held for the time that makes it a stay, or the ship was left or recovered there.</summary>
        internal bool Holds;

        internal ShipSpell Touchdown => Spells[0];
        internal double UT => Touchdown.FromUT;
        internal string World => Touchdown.First.World;
        internal string RecordingId => Touchdown.Parts[0].Flight.Facts.RecordingId;
        internal FlightPlace Place => Touchdown.First.From;
        /// <summary>In metres a second; NaN when nobody knows.</summary>
        internal double TouchdownSpeed => double.IsNaN(Touchdown.First.TouchdownSpeed) && CameFrom != null ? CameFrom.Last.LastSinkSpeed : Touchdown.First.TouchdownSpeed;
        internal bool IsLanding => Holds && CameFrom != null;
    }

    /// <summary>
    /// What the flights of one ship, kerbal or piece say together. Every flight belongs to one of them, so a total may add them up: of
    /// two docked ships the time after the dock is the one's. Nothing in it is later than the date its flight counts up to.
    /// </summary>
    internal sealed partial class ShipFacts
    {
        internal const double HoldSeconds = 10;
        /// <summary>Between two flights of one ship in a row.</summary>
        internal const double SeamSeconds = 1;
        /// <summary>The same where it was off the ground on both sides: no ship lands and starts again in that time.</summary>
        internal const double FlightSeamSeconds = 5;
        /// <summary>An undocking on the ground saves about a second off the ground that was none.</summary>
        internal const double GlitchSeconds = 2;

        internal string Key;
        internal FlightKind CraftKind;
        /// <summary>In order of date.</summary>
        internal IReadOnlyList<ShipFlight> Flights;
        internal IReadOnlyList<ShipSpell> Spells;
        internal IReadOnlyList<ShipStay> Stays;
        /// <summary>The flight its launch began with, in one piece with others perhaps; null when none is known.</summary>
        internal string LaunchId;
        /// <summary>One of its flights could not be read, so what it did not do is not known.</summary>
        internal bool HasUnread;
        /// <summary>Docks with the other ship's too; only one of the two has <see cref="ShipDock.IsMine"/>.</summary>
        internal readonly List<ShipDock> Docks = new List<ShipDock>();
        internal readonly List<ShipHandover> Handovers = new List<ShipHandover>();
        /// <summary>Kerbals who left it.</summary>
        internal readonly List<FlightExit> Exits = new List<FlightExit>();

        internal bool IsShip => CraftKind == FlightKind.Craft;
        /// <summary>The player flew it, or kerbals were aboard: no stage that was dropped and left to itself.</summary>
        internal bool WasFlown => Flights.Any(f => !f.IsDropped || f.Facts.Stretches.Exists(s => s.Kerbals > 0));
        internal ShipFlight Last => Flights[Flights.Count - 1];

        /// <summary>The flight that began at its own launch; null for a ship that came up as a part of another.</summary>
        internal ShipFlight OwnLaunch => Flights.FirstOrDefault(f => f.IsLaunch && f.Counts(f.Facts.StartUT));

        internal IEnumerable<ShipStay> Landings => Stays.Where(s => s.IsLanding);

        /// <summary>Seconds off the ground up to its last flight, the coasts too that nobody flew.</summary>
        internal double TimeOffGround => Spells.Where(s => s.IsOff && !IsGlitch(s)).Sum(s => s.Seconds) + Enumerable.Range(1, Math.Max(0, Spells.Count - 1)).Sum(CoastBefore);

        /// <summary>
        /// Seconds between two times off the ground with no flight between them, when it was left in space: nothing lands by itself. Up to the
        /// dock of another ship, from which on the two count as one.
        /// </summary>
        private double CoastBefore(int at)
        {
            ShipSpell left = Spells[at - 1], next = Spells[at];
            FlightEnding ending = left.Parts[left.Parts.Count - 1].Flight.Facts.Ending;
            if (!left.IsOff || !next.IsOff || left.IsCut || ending != FlightEnding.Orbiting && ending != FlightEnding.SubOrbital)
                return 0;
            double until = Docks.Where(d => d.UT >= left.UntilUT && d.UT < next.FromUT).Select(d => d.UT).DefaultIfEmpty(next.FromUT).Min();
            return Math.Max(0, until - left.UntilUT);
        }

        private bool IsGlitch(ShipSpell spell)
        {
            if (spell.Seconds >= GlitchSeconds)
                return false;
            int at = IndexOf(spell);
            return !(at > 0 && Spells[at - 1].IsOff) && at + 1 < Spells.Count && !Spells[at + 1].IsOff && !Spells[at + 1].AfterGap;
        }

        private int IndexOf(ShipSpell spell)
        {
            for (int i = 0; i < Spells.Count; i++)
            {
                if (ReferenceEquals(Spells[i], spell))
                    return i;
            }
            return -1;
        }

        /// <summary>The spell right after this one; null when nobody knows, or nothing came.</summary>
        internal ShipSpell After(ShipSpell spell)
        {
            int next = IndexOf(spell) + 1;
            return next < Spells.Count && !Spells[next].AfterGap ? Spells[next] : null;
        }

        /// <summary>The spell right before this one; null when nobody knows.</summary>
        internal ShipSpell BeforeIt(ShipSpell spell)
        {
            int at = IndexOf(spell);
            return at > 0 && !spell.AfterGap ? Spells[at - 1] : null;
        }

        /// <summary>The best of one number over all its flights, each up to the date it counts to.</summary>
        internal StatValue? Best(Func<FlightFacts, StatSteps> measure, bool least = false)
        {
            StatValue? best = null;
            foreach (ShipFlight flight in Flights)
            {
                StatStep? step = measure(flight.Facts)?.Before(flight.CountsUntil);
                if (step != null)
                    best = Better(best, StatValue.Of(step.Value.Value, step.Value.UT, flight.Facts.RecordingId), least);
            }
            return best;
        }

        /// <summary>As <see cref="Best(Func{FlightFacts, StatSteps}, bool)"/>, of the ground or water it stayed on at a world.</summary>
        internal StatValue? BestOfStays(string world, Func<FlightStretch, StatSteps> measure, bool least = false)
        {
            StatValue? best = null;
            foreach (ShipStay stay in Stays)
            {
                if (!stay.Holds || stay.World != world)
                    continue;
                foreach (SpellPart part in stay.Spells.SelectMany(s => s.Parts))
                {
                    StatStep? step = measure(part.Stretch)?.Before(part.Flight.CountsUntil);
                    if (step != null)
                        best = Better(best, StatValue.Of(step.Value.Value, step.Value.UT, part.Flight.Facts.RecordingId), least);
                }
            }
            return best;
        }

        /// <summary>The better of two values; of equal ones the earlier, and then the lower id, so that no order of reading matters.</summary>
        internal static StatValue? Better(StatValue? a, StatValue? b, bool least = false)
        {
            if (a == null || b == null)
                return a ?? b;
            int order = least ? a.Value.Value.CompareTo(b.Value.Value) : b.Value.Value.CompareTo(a.Value.Value);
            order = order != 0 ? order : a.Value.UT.CompareTo(b.Value.UT);
            order = order != 0 ? order : string.CompareOrdinal(a.Value.RecordingId, b.Value.RecordingId);
            return order <= 0 ? a : b;
        }

        /// <summary>The first date it was in a stable orbit round a world, or round any; null for never.</summary>
        internal StatValue? FirstOrbit(string world = null) => FirstSpan(f => f.Orbits, world);

        internal StatValue? FirstSpan(Func<FlightFacts, List<FlightSpan>> spans, string world)
        {
            foreach (ShipFlight flight in Flights)
            {
                foreach (FlightSpan span in spans(flight.Facts))
                {
                    if ((world == null || span.World == world) && flight.Counts(span.FromUT))
                        return StatValue.Of(span.FromUT, span.FromUT, flight.Facts.RecordingId);
                }
            }
            return null;
        }

        /// <summary>The flight of it that was under way at a date, or that ended last before it.</summary>
        internal ShipFlight FlightAt(double ut) => Flights.LastOrDefault(f => f.Facts.StartUT <= ut);

        /// <summary>It was in space at some time in between.</summary>
        internal bool WasInSpace(double fromUT, double untilUT) => Meets(f => f.InSpace, fromUT, untilUT);

        internal bool Burned(double fromUT, double untilUT) => Meets(f => f.Burns, fromUT, untilUT);

        private bool Meets(Func<FlightFacts, List<FlightSpan>> spans, double fromUT, double untilUT)
        {
            return Flights.Any(f => f.Facts.StartUT <= untilUT && f.Facts.EndUT >= fromUT
                && spans(f.Facts).Exists(s => s.FromUT <= untilUT && s.UntilUT >= fromUT));
        }

        /// <summary>It stood or drove within so many metres of a place before the date; null when it did not. Places are kept every 50 m.</summary>
        internal StatValue? StoodNear(string world, double latitude, double longitude, double metres, double fromUT, double untilUT)
        {
            var there = new FlightPlace { Latitude = latitude, Longitude = longitude };
            foreach (ShipSpell spell in Spells)
            {
                if (spell.IsOff || spell.First.World != world)
                    continue;
                foreach (SpellPart part in spell.Parts)
                {
                    FlightStretch on = part.Stretch;
                    if (part.UntilUT < fromUT || on.FromUT > untilUT)
                        continue;
                    for (int i = 0; i < on.Places.Count; i++)
                    {
                        // It was there until it was at the next place.
                        double left = i + 1 < on.Places.Count ? on.Places[i + 1].UT : part.UntilUT;
                        double at = Math.Max(on.Places[i].UT, fromUT);
                        if (at <= Math.Min(left, untilUT) && at < part.Flight.CountsUntil && FlightPlace.Between(on.Places[i], there, on.WorldRadius) <= metres)
                            return StatValue.Of(at, at, part.Flight.Facts.RecordingId);
                    }
                }
            }
            return null;
        }
    }

    internal struct ShipDock
    {
        internal double UT;
        internal string RecordingId;
        internal string OtherKey;
        internal bool IsSameLaunch;
        /// <summary>The one of the two ships that the dock is counted for.</summary>
        internal bool IsMine;
    }

    internal struct ShipHandover
    {
        internal FlightHandover What;
        internal string RecordingId;
        internal string TakerKey;
        internal bool IsSameLaunch;
    }
}
