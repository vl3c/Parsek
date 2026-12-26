using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A body of the running game, as a ship coasts to it.</summary>
    internal struct ReachedBody
    {
        /// <summary>The body it goes around.</summary>
        internal string Around;
        internal double GravParameterAround;
        internal double SphereRadius;
        /// <summary>Its body is this one, not the one it goes around.</summary>
        internal OrbitSegment Orbit;
    }

    internal sealed partial class RaceExportSource
    {
        /// <summary>
        /// How far the date that the recorded orbit gives may be from the one stock saw: a minute, and a thousandth of
        /// the way there. The orbit is the one of a ship still in physics, whose last trembling grows with the way.
        /// </summary>
        internal const double NearSeconds = 60, NearPartOfTheWay = 0.001;

        /// <summary>The bodies of the running game; none until the host sets it.</summary>
        internal Func<string, ReachedBody?> ReachedBody = name => null;

        /// <summary>
        /// A fly-by with the date the ship crossed the border at, and with the flight of the ship it happened to. When
        /// nobody was flying that ship its last flight shows it, if the orbit it ended on leads there; if not, no
        /// flight does, also not one that was being flown at the time.
        /// </summary>
        private PublicMilestone OfItsShip(PublicMilestone row)
        {
            FlybyFact fact;
            if (!row.MilestoneId.EndsWith(CoastToBody.MilestoneStep, StringComparison.Ordinal) || !TryFindFlyby(row, out fact))
                return row;
            double reported = row.UT;
            row.UT = fact.CrossedUT;
            if (fact.RecordedNow)
                return row;
            string how = "no-flight-of-the-ship";
            IReadOnlyList<Recording> flights = EffectiveState.ComputeERS();
            Recording owner = FindById(flights, fact.RecordingId) ?? FlightOf(flights, fact.Pid, fact.LaunchGuid, fact.CrossedUT);
            bool isShown = false;
            if (owner != null && IsDuring(owner, fact.CrossedUT))
            {
                how = "during-its-flight";
                isShown = true;
                row.RecordingId = owner.RecordingId;
            }
            else if (owner != null)
            {
                how = "its-orbit-does-not-lead-there";
                StandWindow? ship = null;
                foreach (StandWindow left in StandWindowQuery.Live())
                {
                    // A stage that was dropped on the way can cross first. The ship it came from is on the same way, and
                    // is dated by its own orbit.
                    bool isOwn = left.Flight == owner;
                    if (!isOwn && (left.Flight.TreeId != owner.TreeId || string.IsNullOrEmpty(owner.TreeId)))
                        continue;
                    double entry;
                    CoastToBody coast = WayTo(row.MilestoneId, left, fact.CrossedUT, out entry);
                    if (coast == null || !isOwn && ship != null
                        && Math.Abs(entry - fact.CrossedUT) >= Math.Abs(row.UT - fact.CrossedUT))
                        continue;
                    ship = left;
                    row.UT = entry;
                    row.Coast = coast;
                    if (isOwn)
                        break;
                }
                isShown = ship != null;
                if (isShown)
                {
                    how = ship.Value.Flight == owner ? "on-its-orbit" : "on-the-orbit-of-its-mission";
                    row.RecordingId = ship.Value.Flight.RecordingId;
                }
                else if (row.RecordingId.Length > 0 && FindById(flights, row.RecordingId)?.TreeId == owner.TreeId)
                {
                    // Another ship of the same mission was being flown, and that one's flight shows the date.
                    how = "during-its-mission";
                    isShown = !row.NeverShown;
                }
            }
            row.NeverShown = !isShown;
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.VerboseRateLimited("RaceExport", "flyby-shown|" + row.MilestoneId + "|" + reported.ToString("R", ic) + "|" + how + "|" + row.RecordingId,
                "Fly-by of a ship nobody was flying: id=" + row.MilestoneId + " reported=" + reported.ToString("F2", ic)
                + " date=" + row.UT.ToString("F2", ic) + " flight=" + (isShown ? row.RecordingId : "<none>") + " how=" + how);
            return row;
        }

        private static bool TryFindFlyby(PublicMilestone row, out FlybyFact fact)
        {
            foreach (FlybyFact seen in KeptFlybys())
            {
                // Within the same tick. The ledger may have its date from a file.
                if (seen.MilestoneId == row.MilestoneId && Math.Abs(seen.UT - row.UT) < 0.001)
                {
                    fact = seen;
                    return true;
                }
            }
            fact = default(FlybyFact);
            return false;
        }

        /// <summary>The way of a ship a flight left behind to the body of a milestone, and when it came there; null when it did not.</summary>
        private CoastToBody WayTo(string milestoneId, StandWindow left, double near, out double entry)
        {
            entry = double.NaN;
            Recording flight = left.Flight;
            ReachedBody? body = ReachedBody(RaceLadder.BodyOf(milestoneId));
            if (body == null || body.Value.Around != flight.TerminalOrbitBody || left.FromUT > near + FlightCover.SlackSeconds)
                return null;
            var ship = new OrbitSegment
            {
                bodyName = flight.TerminalOrbitBody,
                semiMajorAxis = flight.TerminalOrbitSemiMajorAxis,
                eccentricity = flight.TerminalOrbitEccentricity,
                inclination = flight.TerminalOrbitInclination,
                longitudeOfAscendingNode = flight.TerminalOrbitLAN,
                argumentOfPeriapsis = flight.TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = flight.TerminalOrbitMeanAnomalyAtEpoch,
                epoch = flight.TerminalOrbitEpoch,
            };
            ReachedBody reached = body.Value;
            double within = NearSeconds + NearPartOfTheWay * Math.Max(0, near - left.FromUT);
            if (!SphereEntry.TryFind(ship, reached.Orbit, reached.GravParameterAround, reached.SphereRadius, near, within, out entry)
                || entry < left.FromUT - FlightCover.SlackSeconds || left.UntilUT < entry)
                return null;
            // The date is the same after every load of the save, whatever the last digits do.
            entry = Math.Floor(entry * 100) / 100;
            var coast = new CoastToBody(ship, reached.Orbit, reached.GravParameterAround, reached.SphereRadius);
            return coast.LeadsTo(milestoneId, entry, FlightCover.SlackSeconds) ? coast : null;
        }

        /// <summary>
        /// The flight of a ship that has a date in it, else its last one before; null with none. By the launch, and not by
        /// the craft's number alone, which every launch of a craft has.
        /// </summary>
        internal static Recording FlightOf(IReadOnlyList<Recording> flights, uint pid, string launchGuid, double ut)
        {
            Recording best = null;
            foreach (Recording rec in flights)
            {
                if (rec.StartUT > ut + FlightCover.SlackSeconds || !CrewRecoveryReservationClose.IsRecoveredVesselRecording(rec, pid, launchGuid))
                    continue;
                if (IsDuring(rec, ut))
                    return rec;
                if (best == null || rec.EndUT > best.EndUT || rec.EndUT == best.EndUT && string.CompareOrdinal(rec.RecordingId, best.RecordingId) > 0)
                    best = rec;
            }
            return best;
        }

        private static bool IsDuring(Recording flight, double ut)
        {
            return flight.StartUT - FlightCover.SlackSeconds <= ut && ut <= flight.EndUT + FlightCover.SlackSeconds;
        }

        private static Recording FindById(IReadOnlyList<Recording> flights, string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            foreach (Recording rec in flights)
            {
                if (rec.RecordingId == id)
                    return rec;
            }
            return null;
        }
    }
}
