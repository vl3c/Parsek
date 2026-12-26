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
        /// <summary>The bodies of the running game; none until the host sets it.</summary>
        internal Func<string, ReachedBody?> ReachedBody = name => null;

        /// <summary>
        /// A fly-by with the date the ship crossed the border at, and with the flight of the ship it happened to. When
        /// nobody was flying that ship its last flight shows it, if the orbit it ended on leads there; if not, a ship
        /// of the same mission can, and else no flight does, also not one that was being flown at the time.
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
            IReadOnlyList<Recording> flights = EffectiveState.ComputeERS();
            bool isItsFlight, isFlownAgain;
            Recording owner = OwnerOf(flights, fact, out isItsFlight, out isFlownAgain);
            string how;
            bool isShown = true;
            if (owner != null && isItsFlight && IsDuring(owner, fact.CrossedUT))
            {
                how = "during-its-flight";
                row.RecordingId = owner.RecordingId;
            }
            else
            {
                HashSet<string> missions = MissionsOf(flights, owner, fact.MissionId);
                Recording other;
                if (TryPutOnACoast(ref row, owner, missions, fact.CrossedUT))
                    how = owner != null && row.RecordingId == owner.RecordingId ? "on-its-orbit" : "on-the-orbit-of-its-mission";
                // The rest says when the mission was there, and the flight that got there then may be gone.
                else if (!isFlownAgain && !row.NeverShown && (other = FlightDuring(flights, missions, row.RecordingId, fact.CrossedUT)) != null)
                {
                    how = "during-its-mission";
                    row.RecordingId = other.RecordingId;
                }
                else if (!isFlownAgain && TryPutOnAnArrival(ref row, flights, missions))
                    how = "its-mission-came-later";
                else
                {
                    isShown = false;
                    how = isFlownAgain && owner != null ? "its-flight-was-flown-again" : missions.Count == 0 && owner == null ? "no-flight-of-the-ship" : "its-orbit-does-not-lead-there";
                }
            }
            row.NeverShown = !isShown;
            var ic = CultureInfo.InvariantCulture;
            // harness/lib/raceboard.py reads the date out of this line.
            ParsekLog.VerboseRateLimited("RaceExport", "flyby-shown|" + row.MilestoneId + "|" + reported.ToString("R", ic) + "|" + how + "|" + row.RecordingId,
                "Fly-by of a ship nobody was flying: id=" + row.MilestoneId + " reported=" + reported.ToString("F2", ic)
                + " date=" + row.UT.ToString("F2", ic) + " flight=" + (isShown ? row.RecordingId : "<none>") + " how=" + how);
            return row;
        }

        /// <summary>
        /// The flight of the ship a fact is about: the noted one, or the piece of it that has the date when it was cut
        /// since; without a noted one the ship's own by its launch.
        ///
        /// <para>A Re-Fly has the ship and the launch of the flight it replaces, but it is another way: it does not show
        /// the date by being flown then, only by an orbit. The replaced flight stays in the store, so one that is not
        /// there any more went into the piece before it.</para>
        /// </summary>
        /// <param name="isItsFlight">The date can be a moment of the flight.</param>
        /// <param name="isFlownAgain">The noted flight, or its end, was replaced.</param>
        private static Recording OwnerOf(IReadOnlyList<Recording> flights, FlybyFact fact, out bool isItsFlight, out bool isFlownAgain)
        {
            isItsFlight = true;
            isFlownAgain = false;
            Recording noted = EffectiveState.FindCommittedRecordingByIdRaw(fact.RecordingId);
            if (noted != null)
            {
                // A Re-Fly cuts it at the rewind and keeps the piece before.
                isFlownAgain = EffectiveState.CollectChainMembersInTree(noted, EffectiveState.ResolveOwningTree(noted, null))
                    .Exists(rec => rec.StartUT <= fact.CrossedUT && FindById(flights, rec.RecordingId) == null);
                Recording piece = AtOrBefore(flights, fact.CrossedUT, rec => rec.RecordingId == noted.RecordingId
                    || !string.IsNullOrEmpty(noted.ChainId) && rec.ChainId == noted.ChainId && rec.ChainBranch == noted.ChainBranch);
                if (piece != null)
                    return piece;
                isFlownAgain = true;
            }
            Recording owner = FlightOf(flights, fact.Pid, fact.LaunchGuid, fact.CrossedUT);
            if (string.IsNullOrEmpty(fact.RecordingId))
                return owner;
            isItsFlight = noted == null && owner != null && !string.IsNullOrEmpty(owner.ChainId) && string.IsNullOrEmpty(owner.CreatingSessionId);
            isFlownAgain |= !isItsFlight;
            return owner;
        }

        /// <summary>The mission of a flight; of a piece with no flight, each with a ship that was launched with it.</summary>
        private static HashSet<string> MissionsOf(IReadOnlyList<Recording> flights, Recording owner, uint missionId)
        {
            var missions = new HashSet<string>(StringComparer.Ordinal);
            if (owner == null && missionId == 0)
                return missions;
            string launched = missionId.ToString(CultureInfo.InvariantCulture);
            foreach (Recording rec in owner != null ? new[] { owner } : flights)
            {
                if (string.IsNullOrEmpty(rec.TreeId) || missions.Contains(rec.TreeId))
                    continue;
                ConfigNode[] parts = owner != null ? null : (rec.VesselSnapshot ?? rec.GhostVisualSnapshot)?.GetNodes("PART");
                if (owner != null || parts != null && Array.Exists(parts, part => part.GetValue("mid") == launched))
                    missions.Add(rec.TreeId);
            }
            return missions;
        }

        /// <summary>
        /// Dates the row by the orbit the ship was left on, or another ship of the mission: a stage that was dropped on
        /// the way can cross first, and the ship it came from is on the same way.
        /// </summary>
        private bool TryPutOnACoast(ref PublicMilestone row, Recording owner, HashSet<string> missions, double crossedUT)
        {
            bool isFound = false;
            foreach (StandWindow left in StandWindowQuery.Live())
            {
                bool isOwn = left.Flight == owner;
                if (!isOwn && !missions.Contains(left.Flight.TreeId ?? ""))
                    continue;
                double entry;
                CoastToBody coast = WayTo(row.MilestoneId, left, crossedUT, out entry);
                if (coast == null || !isOwn && isFound && Math.Abs(entry - crossedUT) >= Math.Abs(row.UT - crossedUT))
                    continue;
                isFound = true;
                row.UT = entry;
                row.Coast = coast;
                row.RecordingId = left.Flight.RecordingId;
                if (isOwn)
                    break;
            }
            return isFound;
        }

        /// <summary>
        /// The flight of these missions that was being flown at a date, the one the ledger names before others. A Re-Fly only
        /// when the ledger names it: the date may be of the flights it replaced.
        /// </summary>
        private static Recording FlightDuring(IReadOnlyList<Recording> flights, HashSet<string> missions, string named, double ut)
        {
            Recording best = null, namedFlight = FindById(flights, named);
            foreach (Recording rec in flights)
            {
                if (!missions.Contains(rec.TreeId ?? "") || !IsDuring(rec, ut))
                    continue;
                // The optimizer may have cut the named one since.
                bool isNamed = namedFlight != null && (rec == namedFlight
                    || !string.IsNullOrEmpty(namedFlight.ChainId) && rec.ChainId == namedFlight.ChainId && rec.ChainBranch == namedFlight.ChainBranch);
                if (isNamed || best == null && string.IsNullOrEmpty(rec.CreatingSessionId))
                    best = rec;
            }
            return best;
        }

        /// <summary>Dates the row by the first ship of these missions that was flown in over the border after the date.</summary>
        private static bool TryPutOnAnArrival(ref PublicMilestone row, IReadOnlyList<Recording> flights, HashSet<string> missions)
        {
            string body = RaceLadder.BodyOf(row.MilestoneId);
            double after = row.UT, first = double.PositiveInfinity;
            foreach (Recording rec in flights)
            {
                if (rec.IsDebris || !missions.Contains(rec.TreeId ?? "") || rec.EndUT < after)
                    continue;
                double at, elsewhere;
                FirstDates(rec, body, out at, out elsewhere);
                if (at < after || at >= first)
                    continue;
                bool isArrival = elsewhere < at;
                foreach (Recording before in flights)
                {
                    if (isArrival)
                        break;
                    // The optimizer cuts a flight at the border.
                    if (before == rec || before.TreeId != rec.TreeId || before.StartUT >= at || Math.Abs(before.EndUT - at) > FlightCover.SlackSeconds
                        || !VesselLaunchIdentity.RecordingsShareLaunch(before, rec))
                        continue;
                    double there;
                    FirstDates(before, body, out there, out elsewhere);
                    isArrival = double.IsPositiveInfinity(there) && elsewhere < at;
                }
                if (!isArrival)
                    continue;
                first = at;
                row.UT = at;
                row.RecordingId = rec.RecordingId;
            }
            return !double.IsPositiveInfinity(first);
        }

        /// <summary>When a flight was first at a body and first at another one; without end when it never was.</summary>
        private static void FirstDates(Recording rec, string body, out double there, out double elsewhere)
        {
            there = elsewhere = double.PositiveInfinity;
            foreach (TrajectoryPoint point in rec.Points)
            {
                if (point.bodyName == body)
                    there = Math.Min(there, point.ut);
                else
                    elsewhere = Math.Min(elsewhere, point.ut);
            }
            foreach (OrbitSegment orbit in rec.OrbitSegments)
            {
                if (orbit.isPredicted)
                    continue;
                if (orbit.bodyName == body)
                    there = Math.Min(there, orbit.startUT);
                else
                    elsewhere = Math.Min(elsewhere, orbit.startUT);
            }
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
            double within = CoastToBody.DateWithin(near - left.FromUT);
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
            return AtOrBefore(flights, ut, rec => CrewRecoveryReservationClose.IsRecoveredVesselRecording(rec, pid, launchGuid));
        }

        private static Recording AtOrBefore(IReadOnlyList<Recording> flights, double ut, Func<Recording, bool> isOne)
        {
            Recording best = null;
            foreach (Recording rec in flights)
            {
                if (rec.StartUT > ut + FlightCover.SlackSeconds || !isOne(rec))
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
