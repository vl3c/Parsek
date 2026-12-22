using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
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
            if (!TryGetActiveCoastHold(unit, currentUT, out _, out _))
                return 0.0;
            double span = unit.SpanEndUT - unit.SpanStartUT;
            if (!(span > 0.0))
                return 0.0;
            SpanLoopFrame frame = ComputeScheduledSpanLoopFrame(
                currentUT, unit.PhaseAnchorUT, unit.SpanStartUT, span, unit.RelaunchSchedule, null, 0.0);
            return frame.Resolved && Math.Abs(frame.LoopUT - loopUT) <= CoastLeadAgreeSeconds
                ? frame.CoastLeadSeconds : 0.0;
        }

        /// <summary>
        /// The coast lead member <paramref name="committedIndex"/> is drawn with at
        /// <paramref name="loopUT"/>: the unit's (<see cref="ComputeUnitCoastLeadSeconds"/>) for a
        /// member that flies an orbit there (<see cref="MemberFliesOrbitAt"/>), else 0: a member
        /// on a surface or point section stays where it is. Debris that rides a
        /// member's clock counts as one; 0 for everything else. The companion of
        /// <see cref="ComputeUnitMemberBodyFixedShiftSeconds"/>. Pure.
        /// </summary>
        internal static double ComputeUnitMemberCoastLeadSeconds(
            int committedIndex, double currentUT, double loopUT, LoopUnitSet units,
            IPlaybackTrajectory traj)
        {
            if (units == null || traj == null
                || !(units.TryGetUnitForMember(committedIndex, out LoopUnit unit)
                    || (traj.LoopSyncParentIdx >= 0
                        && units.TryGetUnitForMember(traj.LoopSyncParentIdx, out unit))))
                return 0.0;
            return ComputeUnitMemberCoastLeadSeconds(unit, currentUT, loopUT, traj);
        }

        /// <summary>The same for a member of a unit the caller already holds. Pure.</summary>
        internal static double ComputeUnitMemberCoastLeadSeconds(
            in LoopUnit unit, double currentUT, double loopUT, IPlaybackTrajectory traj)
        {
            double lead = ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT);
            return lead != 0.0 && MemberFliesOrbitAt(traj, loopUT) ? lead : 0.0;
        }

        /// <summary>
        /// True when a recording stands on a recorded closed orbit at <paramref name="ut"/>: an
        /// unpredicted elliptic segment covers it and no recorded track section other than an
        /// on-rails one does. Only such a member goes round while the clock waits. Pure.
        /// </summary>
        internal static bool MemberFliesOrbitAt(IPlaybackTrajectory traj, double ut)
            => TryFindFlownOrbitAt(traj, ut, out _);

        /// <summary>The orbit <see cref="MemberFliesOrbitAt"/> finds the recording on. Pure.</summary>
        internal static bool TryFindFlownOrbitAt(IPlaybackTrajectory traj, double ut, out OrbitSegment orbit)
        {
            orbit = default(OrbitSegment);
            if (traj == null || double.IsNaN(ut))
                return false;
            List<TrackSection> sections = traj.TrackSections;
            List<OrbitSegment> checkpoints = null;
            int sectionIdx = sections != null ? TrajectoryMath.FindTrackSectionForUT(sections, ut) : -1;
            if (sectionIdx >= 0)
            {
                if (sections[sectionIdx].referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                    return false;
                checkpoints = sections[sectionIdx].checkpoints;
            }
            return TryFindClosedOrbit(checkpoints, ut, out orbit)
                || TryFindClosedOrbit(traj.OrbitSegments, ut, out orbit);
        }

        private static bool TryFindClosedOrbit(List<OrbitSegment> segments, double ut, out OrbitSegment orbit)
        {
            OrbitSegment? found = segments != null ? TrajectoryMath.FindOrbitSegment(segments, ut) : null;
            orbit = found.GetValueOrDefault();
            return found.HasValue && IsClosedRecordedOrbit(orbit);
        }

        private static bool IsClosedRecordedOrbit(in OrbitSegment segment)
            => !segment.isPredicted && segment.eccentricity < 1.0 && segment.semiMajorAxis > 0.0;

        /// <summary>
        /// The hold of the launch of <paramref name="unit"/> active at
        /// <paramref name="currentUT"/>: the held recorded instant and the whole hold's length.
        /// False for every launch that does not hold its clock. Pure.
        /// </summary>
        internal static bool TryGetActiveCoastHold(
            in LoopUnit unit, double currentUT, out double holdUT, out double holdSeconds)
        {
            holdUT = double.NaN;
            holdSeconds = 0.0;
            MissionRelaunchSchedule schedule = unit.RelaunchSchedule;
            if (schedule == null
                || !schedule.TryResolveActiveLaunch(currentUT, out _, out long cycleIndex)
                || !schedule.TryGetLaunchTiming(cycleIndex, out LaunchTimingEntry timing)
                || !(timing.ExtensionSeconds > 0.0) || double.IsNaN(timing.HoldUT))
                return false;
            holdUT = timing.HoldUT;
            holdSeconds = timing.ExtensionSeconds;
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
        /// launch that holds its clock inside it: the segment's recorded window with the whole
        /// hold in it, so the line does not go after half the coast.
        /// <paramref name="startUT"/> and <paramref name="endUT"/> are the segment's bounds moved
        /// to the live clock by the map's epoch shift (live - loop time - lead, one value up to
        /// the hold's end and one hold longer after it); they come back as the two live instants
        /// the coast starts and ends at, the same before, in and after the hold. False (bounds
        /// untouched) for every other launch, member or segment. Pure.
        /// </summary>
        internal static bool TryWidenCoastHoldBounds(
            int committedIndex, in OrbitSegment segment, double currentUT, double loopUT,
            LoopUnitSet units, ref double startUT, ref double endUT)
        {
            if (units == null || !units.TryGetUnitForMember(committedIndex, out LoopUnit unit)
                || !TryGetActiveCoastHold(unit, currentUT, out double holdUT, out double holdSeconds)
                || !IsClosedRecordedOrbit(segment)
                || !(holdUT >= segment.startUT && holdUT <= segment.endUT)
                || !(loopUT >= segment.startUT && loopUT <= segment.endUT))
                return false;
            if (loopUT > holdUT + CoastLeadAgreeSeconds)
                startUT -= holdSeconds;
            else
                endUT += holdSeconds;
            return true;
        }
    }
}
