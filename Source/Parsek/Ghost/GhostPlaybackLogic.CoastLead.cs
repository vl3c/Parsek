using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>The clock a caller samples a station approach's carrier on, which tells its coast
    /// lead at a held instant: every instant of a hold reads the same recorded UT.</summary>
    internal enum CoastLeadClock
    {
        /// <summary>The map's and the Tracking Station's: the approach correction in steps
        /// (<see cref="GhostPlaybackLogic.ResolveStationApproachMapUT"/>).</summary>
        Map,
        /// <summary>The flight ghost's own drawn instant.</summary>
        Flight,
        /// <summary>The loop clock without the approach correction (the Space Center).</summary>
        Plain,
    }

    // The coast lead of a direct hop's extra laps (StationLadderCoast.HoldUT): while the loop
    // clock waits at one recorded instant of the coast, the ship goes on round its orbit. The
    // clock's own number is SpanLoopFrame.CoastLeadSeconds; this file is what every drawing asks,
    // so the flight scene, the map, the Tracking Station and the Space Center agree. Which
    // segment, section, event or window applies is always asked at the held loop time; only the
    // place on that orbit is read at loop time + lead. Pure.
    internal static partial class GhostPlaybackLogic
    {
        // How far a caller's loop time may sit from the clock's before the caller is taken to be
        // drawing another instant (a descent head, another launch's copy, a live-clock sample).
        private const double CoastLeadAgreeSeconds = 1e-3;

        /// <summary>
        /// The coast lead of the launch of <paramref name="unit"/> that is active at
        /// <paramref name="currentUT"/>, for a draw at <paramref name="loopUT"/>: 0 unless that
        /// launch holds its clock now and the clock reads <paramref name="loopUT"/>. Pure.
        /// </summary>
        internal static double ComputeUnitCoastLeadSeconds(
            in LoopUnit unit, double currentUT, double loopUT)
        {
            if (StandsForAimedArrival(unit, loopUT) || StandsForSecondWait(unit, loopUT))
            {
                SpanLoopFrame arriving = ComputeUnitLoopFrame(unit, currentUT);
                return arriving.Resolved && Math.Abs(arriving.LoopUT - loopUT) <= CoastLeadAgreeSeconds
                    ? arriving.CoastLeadSeconds : 0.0;
            }
            if (!TryGetActiveCoastHolds(unit, currentUT, out _))
                return 0.0;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            return frame.Resolved && Math.Abs(frame.LoopUT - loopUT) <= CoastLeadAgreeSeconds
                ? frame.CoastLeadSeconds : 0.0;
        }

        /// <summary>
        /// The coast lead of a station approach's carrier sampled at <paramref name="sampleUT"/> on
        /// <paramref name="clock"/>. The approach moves the carrier along its flight against the loop
        /// clock, inside the hold too, so its lead is the corrected instant's, not the clock's.
        /// False (the unit's own lead applies) for every other member, on the plain clock, and when
        /// that clock does not read <paramref name="sampleUT"/> now. Asks for the live station only
        /// in the hand-over and final stretches.
        /// </summary>
        private static bool TryGetApproachCarrierCoastLead(
            in LoopUnit unit, int memberIndex, double currentUT, double sampleUT, CoastLeadClock clock,
            out double leadSeconds)
        {
            leadSeconds = 0.0;
            if (clock == CoastLeadClock.Plain || unit.StationApproachOf(memberIndex) == null
                || UnitMemberOverlaps(unit)
                || !TryGetActiveCoastHolds(unit, currentUT, out _))
                return false;
            SpanLoopFrame span = ComputeUnitLoopFrame(unit, currentUT);
            if (!span.Resolved)
                return false;
            double drawnUT;
            if (clock == CoastLeadClock.Flight)
            {
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                    unit, memberIndex, currentUT, span.LoopUT);
                if (!frame.IsActive)
                    return false;
                drawnUT = frame.PositionUT;
                leadSeconds = frame.CoastLeadSeconds;
            }
            else
            {
                drawnUT = ResolveStationApproachMapUT(
                    unit, memberIndex, currentUT, span.LoopUT, SceneStationApproachLiveQuery,
                    out _, out leadSeconds);
            }
            if (Math.Abs(drawnUT - sampleUT) <= CoastLeadAgreeSeconds)
                return true;
            leadSeconds = 0.0;
            return false;
        }

        /// <summary>
        /// The coast lead member <paramref name="committedIndex"/> is drawn with at
        /// <paramref name="loopUT"/>: the unit's (<see cref="ComputeUnitCoastLeadSeconds"/>) for a
        /// member that flies an orbit there (<see cref="MemberFliesOrbitAt"/>), else 0: a member
        /// on a surface or point section stays where it is. Debris that rides a
        /// member's clock counts as one; 0 for everything else. A station approach's carrier takes
        /// the lead of the instant <paramref name="clock"/> draws it at
        /// (<see cref="TryGetApproachCarrierCoastLead"/>). The companion of
        /// <see cref="ComputeUnitMemberBodyFixedShiftSeconds"/>.
        /// </summary>
        internal static double ComputeUnitMemberCoastLeadSeconds(
            int committedIndex, double currentUT, double loopUT, LoopUnitSet units,
            IPlaybackTrajectory traj, CoastLeadClock clock = CoastLeadClock.Map)
        {
            if (units == null || traj == null
                || !(units.TryGetUnitForMember(committedIndex, out LoopUnit unit)
                    || (traj.LoopSyncParentIdx >= 0
                        && units.TryGetUnitForMember(traj.LoopSyncParentIdx, out unit))))
                return 0.0;
            if (TryGetApproachCarrierCoastLead(unit, committedIndex, currentUT, loopUT, clock, out double lead))
                return MemberTakesCoastLead(unit, currentUT, loopUT, traj, lead) ? lead : 0.0;
            return ComputeUnitMemberCoastLeadSeconds(unit, currentUT, loopUT, traj);
        }

        /// <summary>The same for a member drawn on the unit's plain clock. Pure.</summary>
        internal static double ComputeUnitMemberCoastLeadSeconds(
            in LoopUnit unit, double currentUT, double loopUT, IPlaybackTrajectory traj)
        {
            if (GoesOnAtHome(unit, traj.RecordingId, loopUT))
                return FliesOneOrbitAtHome(traj, loopUT) ? LeftAtHomeLeadSeconds(unit, currentUT, loopUT, traj.RecordingId) : 0.0;
            double lead = ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT)
                + PlayOnLeadSeconds(unit, currentUT, loopUT, traj);
            if (lead == 0.0)
                lead = ClimbLeadSeconds(unit, currentUT, loopUT, traj);
            return MemberTakesCoastLead(unit, currentUT, loopUT, traj, lead) ? lead : 0.0;
        }

        /// <summary>
        /// The lead of a ship or stage left in orbit after the wait before another ship's landing
        /// (<see cref="LandingAfterLaps.PlaysOn"/>): the whole wait and every change of the clock since, so it goes
        /// on from where the wait's own lead left it. 0 up to the wait's end, for everything else, and when the clock does not
        /// read <paramref name="loopUT"/> now. Pure.
        /// </summary>
        internal static double PlayOnLeadSeconds(
            in LoopUnit unit, double currentUT, double loopUT, IPlaybackTrajectory traj)
        {
            if (!unit.Launches.PlaysOnAfterWait(traj.RecordingId, out double waitUT) || !(loopUT > waitUT)
                || !unit.Launches.TryGetActiveTiming(currentUT, out _, out LaunchTimingEntry timing))
                return 0.0;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            if (!frame.Resolved || Math.Abs(frame.LoopUT - loopUT) > CoastLeadAgreeSeconds)
                return 0.0;
            return ChangedSecondsBetween(timing, waitUT, loopUT);
        }

        // How much longer than recorded the clock takes from `fromUT` to `untilUT`, that one not counted.
        private static double ChangedSecondsBetween(in LaunchTimingEntry timing, double fromUT, double untilUT)
        {
            double seconds = 0.0;
            for (int i = 0; i < (timing.Inserts?.Count ?? 0); i++)
                if (timing.Inserts[i].Holds && timing.Inserts[i].Applies && timing.Inserts[i].AtUT >= fromUT && timing.Inserts[i].AtUT < untilUT)
                    seconds += timing.Inserts[i].Seconds;
            for (int i = 0; i < (timing.Cuts?.Count ?? 0); i++)
                if (timing.Cuts[i].StartUT >= fromUT && timing.Cuts[i].StartUT < untilUT)
                    seconds -= timing.Cuts[i].LengthSeconds;
            return seconds;
        }

        /// <summary>True when a member drawn at <paramref name="loopUT"/> reads its own recorded orbit
        /// <paramref name="leadSeconds"/> ahead: it stands on one there, and it does not leave it for a
        /// circling orbit (<see cref="TryGetCirclingOrbit(int, IPlaybackTrajectory, double, double, LoopUnitSet, out LoopCircling, CoastLeadClock)"/>). Pure.</summary>
        internal static bool MemberTakesCoastLead(
            in LoopUnit unit, double currentUT, double loopUT, IPlaybackTrajectory traj, double leadSeconds)
            => leadSeconds != 0.0
                && (unit.DrawsEachLaunch ? FliesAnArcAt(unit, currentUT, traj, loopUT)
                    : StandsForSecondWait(unit, loopUT)
                    ? traj.RecordingId == unit.ArrivalTurnSource.SecondWait.ShipId
                    : StandsForAimedArrival(unit, loopUT)
                    ? traj.RecordingId == unit.ShipThatFliesOnAt(loopUT)
                    : TryFindFlownOrbitAt(traj, loopUT, out _, unit.Launches.AimsItsCoasts) || unit.MoonLaunch?.Climb?.PutsOnTheStayOrbit(traj, loopUT) == true)
                && !(TryFindCirclingWait(unit, currentUT, loopUT, out LoopInsert circling)
                    && RidesCirclingOrbit(unit, traj, circling));

        /// <summary>True when the launch of a tour active at <paramref name="currentUT"/> has the recording on one of its
        /// own orbits between two planets at <paramref name="loopUT"/>, open or closed. False on every other unit.
        /// Pure.</summary>
        internal static bool FliesAnArcAt(in LoopUnit unit, double currentUT, IPlaybackTrajectory traj, double loopUT)
            => unit.PathOf(ResolveReaimWindow(unit, currentUT))?.FliesAnArcAt(traj.RecordingId, loopUT) ?? false;

        /// <summary>
        /// True when a recording stands on a recorded closed orbit at <paramref name="ut"/>: an
        /// unpredicted elliptic segment covers it and no recorded track section other than an
        /// on-rails one does. Only such a member goes round while the clock waits. Pure.
        /// </summary>
        internal static bool MemberFliesOrbitAt(IPlaybackTrajectory traj, double ut)
            => TryFindFlownOrbitAt(traj, ut, out _);

        /// <summary>The orbit <see cref="MemberFliesOrbitAt"/> finds the recording on; with
        /// <paramref name="openToo"/> an open one counts, as on a coast to a far moon that a loop flies longer. Pure.</summary>
        internal static bool TryFindFlownOrbitAt(IPlaybackTrajectory traj, double ut, out OrbitSegment orbit, bool openToo = false)
        {
            orbit = default(OrbitSegment);
            return traj != null && TrajectoryMath.TryFindFlownOrbitAt(traj.TrackSections, traj.OrbitSegments, ut, out orbit, openToo);
        }

        /// <summary>
        /// The waits of the launch of <paramref name="unit"/> active at
        /// <paramref name="currentUT"/> when at least one of them holds the clock
        /// (<see cref="LoopInsert.Holds"/>). False for every launch that does not hold its clock. Pure.
        /// </summary>
        internal static bool TryGetActiveCoastHolds(
            in LoopUnit unit, double currentUT, out IReadOnlyList<LoopInsert> inserts)
        {
            inserts = null;
            if (!unit.Launches.TryGetActiveTiming(currentUT, out _, out LaunchTimingEntry timing)
                || !AnyInsertHolds(timing.Inserts))
                return false;
            inserts = timing.Inserts;
            return true;
        }

        /// <summary>The log line of a ghost drawn during a direct hop's extra laps, one form for
        /// the flight ghost and the map orbit. <paramref name="mapGapMeters"/> is NaN when the
        /// recording has no map vessel. Pure.</summary>
        internal static string FormatCoastExtraLap(
            string recordingId, double holdUT, double leadSeconds, double lapSeconds,
            double altitudeMeters, double mapGapMeters)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "coast extra lap: rec={0} holdUT={1:F2} leadS={2:F2} lap={3:F3} alt={4:F0} mapGapKm={5}",
                recordingId, holdUT, leadSeconds, lapSeconds > 0.0 ? leadSeconds / lapSeconds : 0.0,
                altitudeMeters,
                double.IsNaN(mapGapMeters)
                    ? "n/a" : (mapGapMeters / 1000.0).ToString("F3", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The live window a map line and icon of <paramref name="segment"/> stay up for, in a
        /// launch that holds its clock inside it: the segment's recorded window with every whole
        /// hold inside it in it, so the line does not go after half the coast.
        /// <paramref name="startUT"/> and <paramref name="endUT"/> are the segment's bounds moved
        /// to the live clock by the map's epoch shift (live - loop time - lead, one value up to
        /// the hold's end and one hold longer after it); they come back as the two live instants
        /// the coast starts and ends at, the same before, in and after a hold (a repeated lap or a cut in
        /// the same segment shifts both, never past the present). The wait of a later arrival counts for the
        /// recording <paramref name="recordingId"/> only when it is the ship that arrives: whatever stays
        /// behind stands with the clock (<see cref="MemberTakesCoastLead"/>), and a wait shorter than its lap
        /// would end the arc beside its icon. False (bounds
        /// untouched) for every other launch, member or segment. Pure.
        /// </summary>
        internal static bool TryWidenCoastHoldBounds(
            int committedIndex, in OrbitSegment segment, double currentUT, double loopUT,
            LoopUnitSet units, ref double startUT, ref double endUT, string recordingId)
        {
            if (units == null || !units.TryGetUnitForMember(committedIndex, out LoopUnit unit)
                || !(TrajectoryMath.IsClosedRecordedOrbit(segment) || GoesOnAtHome(unit, recordingId, loopUT) || unit.DrawsEachLaunch
                    || (unit.Launches.AimsItsCoasts && TrajectoryMath.IsOpenRecordedOrbit(segment))))
                return false;
            if (GoesOnAtHome(unit, recordingId, loopUT))
                return WidenBoundsAtHome(LeftAtHomeLeadSeconds(unit, currentUT, loopUT, recordingId), ref startUT, ref endUT);
            if (TryGetHoldFlownOnIn(unit, unit.AimedArrivalUT, segment, currentUT, recordingId, out LoopInsert arrival)
                || TryGetHoldFlownOnIn(unit, unit.OrbitWaitUT, segment, currentUT, recordingId, out arrival))
                return WidenBoundsByHolds(
                    new[] { arrival }, segment.startUT, segment.endUT, loopUT, ref startUT, ref endUT);
            if (recordingId != null && recordingId == unit.ArrivalTurnSource?.SecondWait?.ShipId
                && unit.ArrivalTurnSource.SecondWait.StandUT <= segment.endUT
                && unit.ArrivalTurnSource.SecondWait.StandUT >= segment.startUT
                && TryGetSecondWait(unit, currentUT, out LoopInsert docked))
                return WidenBoundsByHolds(
                    new[] { docked }, segment.startUT, segment.endUT, loopUT, ref startUT, ref endUT);
            if (TryGetClimbBounds(unit, segment, currentUT, loopUT, ref startUT, ref endUT))
                return true;
            if (unit.Launches.PlaysOnAfterWait(recordingId, out double waitUT))
                return unit.Launches.TryGetActiveTiming(currentUT, out _, out LaunchTimingEntry timing)
                    && WidenBoundsByPlayOn(
                        timing, waitUT, segment.startUT, segment.endUT, loopUT, ref startUT, ref endUT);
            if (TryWidenStretchedCoast(unit, segment, currentUT, loopUT, recordingId, ref startUT, ref endUT))
                return true;
            if (!TryGetActiveCoastHolds(unit, currentUT, out IReadOnlyList<LoopInsert> inserts))
                return false;
            return WidenBoundsByHolds(inserts, segment.startUT, segment.endUT, loopUT, ref startUT, ref endUT);
        }

        // A coast to or from a moon that is flown longer or shorter (MoonWay) is one orbit in two pieces, with the
        // clock's change between them: each piece shows all of it.
        private static bool TryWidenStretchedCoast(
            in LoopUnit unit, in OrbitSegment segment, double currentUT, double loopUT, string recordingId,
            ref double startUT, ref double endUT)
        {
            if (!(loopUT >= segment.startUT && loopUT <= segment.endUT)
                || !unit.Launches.AimsItsCoasts || !TryComputeUnitLoopUT(unit, currentUT, out double _, out long launch)
                || !unit.Launches.TryGetAimedLaunch(launch, out MoonTurn moon, out MoonLaunch aim)
                || !moon.TryGetStretchAt(recordingId, aim, segment, out double beforeSeconds, out double afterSeconds))
                return false;
            startUT -= beforeSeconds;
            endUT += afterSeconds;
            return true;
        }

        // The wait inside `segment` whose ship flies on to `arrivesUT`, when `recordingId` is that ship.
        private static bool TryGetHoldFlownOnIn(in LoopUnit unit, double arrivesUT, in OrbitSegment segment,
            double currentUT, string recordingId, out LoopInsert hold)
        {
            hold = default(LoopInsert);
            double standsAtUT = arrivesUT - AimedArrivalStandSeconds;
            return standsAtUT <= segment.endUT && standsAtUT >= segment.startUT
                && recordingId != null && recordingId == unit.ShipThatFliesOnAt(standsAtUT)
                && TryGetHoldFlownOnTo(unit, currentUT, arrivesUT, out hold);
        }

        /// <summary>The bounds of <see cref="TryWidenCoastHoldBounds"/> for a ship that plays on after the
        /// wait at <paramref name="holdUT"/>: its epoch shift stays the one from before the wait, so
        /// whatever ends or starts after a change of the clock does so later by it. Pure.</summary>
        internal static bool WidenBoundsByPlayOn(
            in LaunchTimingEntry timing, double holdUT, double segmentStartUT, double segmentEndUT,
            double loopUT, ref double startUT, ref double endUT)
        {
            if (!(loopUT >= segmentStartUT && loopUT <= segmentEndUT) || !(segmentEndUT > holdUT))
                return false;
            double before = ChangedSecondsBetween(timing, holdUT, segmentStartUT);
            double all = ChangedSecondsBetween(timing, holdUT, segmentEndUT);
            startUT += before;
            endUT += all;
            return before != 0.0 || all != 0.0;
        }

        /// <summary>The bounds of <see cref="TryWidenCoastHoldBounds"/> over a launch's waits: a hold
        /// the clock has passed moves the start back, one still ahead or running moves the end on.
        /// Pure.</summary>
        internal static bool WidenBoundsByHolds(
            IReadOnlyList<LoopInsert> inserts, double segmentStartUT, double segmentEndUT, double loopUT,
            ref double startUT, ref double endUT)
        {
            if (!(loopUT >= segmentStartUT && loopUT <= segmentEndUT))
                return false;
            bool widened = false;
            for (int i = 0; i < inserts.Count; i++)
            {
                LoopInsert hold = inserts[i];
                if (!hold.Holds || !hold.Applies || !(hold.AtUT >= segmentStartUT && hold.AtUT <= segmentEndUT))
                    continue;
                // The circling orbit's own map segment spans its wait already.
                if (hold.Circling && Math.Abs(segmentEndUT - (hold.AtUT + hold.Seconds)) <= CoastLeadAgreeSeconds)
                    continue;
                if (loopUT > hold.AtUT + CoastLeadAgreeSeconds)
                    startUT -= hold.Seconds;
                else
                    endUT += hold.Seconds;
                widened = true;
            }
            return widened;
        }
    }
}
