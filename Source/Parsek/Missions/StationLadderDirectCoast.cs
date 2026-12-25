using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Parsek.Reaim;

namespace Parsek
{
    // The direct hop of the station ladder's rung 2 (docs/dev/plans/plan-route-destination-lock.md
    // step 5): a transfer whose recorded coast is under one lap still gets extra whole laps. The
    // ship is held at one recorded instant inside the coast (StationLadderCoast.HoldUT) while it
    // flies n whole laps of the coast's own orbit, then the recording runs on: same burns, same
    // approach. Unlike step 4's repeat of a recorded lap, most of the extra lap was never flown, so
    // the finder checks that the whole orbit can be. Every drawing places the held ship by the
    // coast lead (GhostPlaybackLogic.CoastLead.cs); the switch is StationLadder.DirectHopLapsEnabled.
    //
    // Pure: no Unity, no live reads (the body facts come in as BodyOrbitLimits).

    /// <summary>Why a direct hop gets no extra laps: one named reason per rejected coast.</summary>
    internal enum DirectCoastRefusal : byte
    {
        /// <summary>A coast was found.</summary>
        None = 0,
        /// <summary>A time, a period or the body's facts are missing or unusable.</summary>
        UnusableInput,
        /// <summary>No on-rails, recorded orbit segment between the undock and the meeting (a
        /// coast flown at 1x or in physics warp has none).</summary>
        NoRailsCoast,
        /// <summary>The coast's orbit is not closed.</summary>
        OpenOrbit,
        /// <summary>Its periapsis is inside the atmosphere or below the surface.</summary>
        PeriapsisTooLow,
        /// <summary>Its apoapsis is at or past the body's sphere of influence.</summary>
        ApoapsisLeavesSphere,
        /// <summary>Its radius band reaches a moon's sphere of influence.</summary>
        CrossesMoon,
        /// <summary>It is round another body than the two stations', or they share none.</summary>
        OtherBody,
        /// <summary>The most extra laps move the arrival by less than the destination's
        /// tolerance (a coast beside the destination on its own orbit).</summary>
        LapsDoNotHelp,
        /// <summary>It starts before the ship left the start station.</summary>
        StartsBeforeUndock,
        /// <summary>It ends after the meeting with the destination.</summary>
        EndsAfterMeeting,
        /// <summary>The ship docks or undocks inside it.</summary>
        DockInside,
        /// <summary>It holds a whole recorded lap (the recorded-lap coast's case).</summary>
        WholeLapRecorded,
        /// <summary>Another ship of the launch would not be back in its place after the laps
        /// (<see cref="LapsBesideOtherShips"/>).</summary>
        AnotherShipMoves,
    }

    /// <summary>The radii one moon's sphere of influence sweeps round its parent.</summary>
    internal struct MoonBand
    {
        public string Name;
        public double PeriapsisRadius;
        public double ApoapsisRadius;
        public double SoiRadius;
    }

    /// <summary>What bounds an orbit that is flown for whole laps round one body.</summary>
    internal struct BodyOrbitLimits
    {
        public string BodyName;
        public double Radius;
        public double GravParameter;
        public bool HasAtmosphere;
        public double AtmosphereDepth;
        /// <summary>Infinite for the root body.</summary>
        public double SoiRadius;
        public MoonBand[] Moons;
    }

    /// <summary>The live side of <see cref="BodyOrbitLimits"/>, an optional seam beside
    /// <see cref="IBodyInfo"/>: a source without it gives no direct coast.</summary>
    internal interface IBodyOrbitLimitsSource
    {
        /// <summary>False when the body is unknown.</summary>
        bool TryGetOrbitLimits(string bodyName, out BodyOrbitLimits limits);
    }

    /// <summary>What the direct coast finder reads.</summary>
    internal struct DirectCoastQuery
    {
        /// <summary>The docking ship's own orbit segments, sorted by start.</summary>
        public IReadOnlyList<OrbitSegment> Segments;
        public double UndockUT;
        public double MeetingUT;
        /// <summary>The ship's dock and undock instants (any order; null for none).</summary>
        public IReadOnlyList<double> DockEventUTs;
        /// <summary>The body both stations orbit; null when they do not share one.</summary>
        public string StationBody;
        /// <summary>Null when the body's facts could not be read.</summary>
        public BodyOrbitLimits? Limits;
        public double OriginPeriodSeconds;
        public double OriginToleranceSeconds;
        public double DestinationPeriodSeconds;
        public double DestinationToleranceSeconds;
        public double SpanSeconds;
        /// <summary>The coast lap a running launch counts its laps in
        /// (<see cref="StationLadder.RunningCoastLapSeconds"/>): that coast is taken although a
        /// fresh reading of the stations finds its laps of no help, NaN = any coast, 0 = none is
        /// flown.</summary>
        public double RunningLapSeconds;
        /// <summary>The other ships the launch draws, null for none.</summary>
        public LapsBesideOtherShips Beside;
    }

    internal sealed partial class StationLadderCoast
    {
        /// <summary>
        /// The coast of a direct hop: the ship's latest on-rails coast between the undock and the
        /// meeting that is under one lap, whose whole orbit can be flown and whose laps change
        /// the arrival against the destination. A coast on the start station's own orbit (its laps
        /// do what waiting at that station does) is taken only when there is no other. Null with
        /// the reason of the latest rejected coast in <paramref name="refusal"/>;
        /// <paramref name="detail"/> names every rejected coast. Pure.
        /// </summary>
        internal static StationLadderCoast FromDirect(
            in DirectCoastQuery q, out DirectCoastRefusal refusal, out string detail)
        {
            detail = "";
            if (string.IsNullOrEmpty(q.StationBody))
            {
                refusal = DirectCoastRefusal.OtherBody;
                return null;
            }
            if (!Finite(q.UndockUT) || !Finite(q.MeetingUT) || q.MeetingUT <= q.UndockUT
                || !Finite(q.SpanSeconds) || q.SpanSeconds <= 0.0
                || !Finite(q.DestinationPeriodSeconds) || q.DestinationPeriodSeconds <= 0.0
                || !Finite(q.DestinationToleranceSeconds) || !q.Limits.HasValue
                || !Finite(q.Limits.Value.GravParameter) || q.Limits.Value.GravParameter <= 0.0)
            {
                refusal = DirectCoastRefusal.UnusableInput;
                return null;
            }
            BodyOrbitLimits limits = q.Limits.Value;
            refusal = DirectCoastRefusal.NoRailsCoast;
            StationLadderCoast best = null;
            bool bestIsTransfer = false, bestIsRunning = false;
            var rejected = new StringBuilder();
            int count = q.Segments?.Count ?? 0;
            for (int first = 0; first < count;)
            {
                int last = LastSegmentOfOneOrbit(q, first);
                int runFirst = first;
                first = last + 1;
                OrbitSegment orbit = q.Segments[runFirst];
                double start = orbit.startUT, end = q.Segments[last].endUT;
                if (orbit.isPredicted || !(end > start) || end <= q.UndockUT || start >= q.MeetingUT)
                    continue; // not a coast of the hop

                OrbitSegment held = ChooseHeldSegment(q.Segments, runFirst, last, out double holdUT);
                double lap = ReaimLoiterCompressor.OrbitalPeriod(held.semiMajorAxis, limits.GravParameter);
                DirectCoastRefusal why = JudgeDirectCoast(q, limits, held, start, end, lap);
                if (why == DirectCoastRefusal.None && q.Beside != null)
                {
                    held = ChooseBesideOthers(q, limits, runFirst, last, ref holdUT);
                    lap = ReaimLoiterCompressor.OrbitalPeriod(held.semiMajorAxis, limits.GravParameter);
                    why = double.IsNaN(holdUT) ? DirectCoastRefusal.AnotherShipMoves
                        : JudgeDirectCoast(q, limits, held, start, end, lap);
                }
                if (why != DirectCoastRefusal.None)
                {
                    refusal = why;
                    if (rejected.Length > 0)
                        rejected.Append(", ");
                    rejected.Append(start.ToString("F2", CultureInfo.InvariantCulture)).Append("..")
                        .Append(end.ToString("F2", CultureInfo.InvariantCulture)).Append(' ').Append(why);
                    continue;
                }
                bool transfer = StationLadder.LapsMoveTheArrival(
                    lap, q.OriginPeriodSeconds, q.OriginToleranceSeconds);
                bool running = StationLadder.IsSameCoastLap(lap, q.RunningLapSeconds);
                if (best != null && (bestIsRunning != running ? bestIsRunning : bestIsTransfer && !transfer))
                    continue;
                bestIsTransfer = transfer;
                bestIsRunning = running;
                best = new StationLadderCoast
                {
                    StartUT = start,
                    EndUT = end,
                    PeriodSeconds = lap,
                    RecordedLaps = 0,
                    SpanSeconds = q.SpanSeconds,
                    HoldUT = holdUT,
                };
            }
            detail = rejected.ToString();
            if (best != null)
                refusal = DirectCoastRefusal.None;
            return best;
        }

        // The last segment of the unbroken stretch of one orbit that starts at `first`: the
        // recorder cuts one coast at warp changes, so its pieces have the same orbit
        // (DetectRuns' same-orbit tolerance) and may stand apart, but never across the hop's own
        // start or end, a dock or an undock.
        private static int LastSegmentOfOneOrbit(in DirectCoastQuery q, int first)
        {
            OrbitSegment anchor = q.Segments[first];
            int last = first;
            if (anchor.isPredicted || !(anchor.semiMajorAxis > 0.0))
                return last;
            while (last + 1 < q.Segments.Count)
            {
                OrbitSegment next = q.Segments[last + 1];
                if (next.isPredicted || next.bodyName != anchor.bodyName
                    || !(Math.Abs(next.semiMajorAxis - anchor.semiMajorAxis)
                        <= ReaimLoiterCompressor.DefaultSameOrbitRelThreshold * anchor.semiMajorAxis)
                    || !(Math.Abs(next.eccentricity - anchor.eccentricity)
                        <= ReaimLoiterCompressor.DefaultSameOrbitRelThreshold)
                    || IsBetween(q.UndockUT, q.Segments[last].endUT, next.startUT)
                    || IsBetween(q.MeetingUT, q.Segments[last].endUT, next.startUT)
                    || HasDockEvent(q.DockEventUTs, q.Segments[last].endUT, next.startUT))
                    break;
                last++;
            }
            return last;
        }

        // Where the clock is held: the middle of the coast, far from the burns and the approach,
        // when a segment covers it, else the middle of the longest segment. The held segment's own
        // orbit gives the lap, so the ship is back at the same place after each one.
        private static OrbitSegment ChooseHeldSegment(
            IReadOnlyList<OrbitSegment> segments, int first, int last, out double holdUT)
        {
            holdUT = 0.5 * (segments[first].startUT + segments[last].endUT);
            int longest = first;
            for (int i = first; i <= last; i++)
            {
                if (segments[i].startUT < holdUT && holdUT < segments[i].endUT)
                    return segments[i];
                if (segments[i].endUT - segments[i].startUT > segments[longest].endUT - segments[longest].startUT)
                    longest = i;
            }
            holdUT = 0.5 * (segments[longest].startUT + segments[longest].endUT);
            return segments[longest];
        }

        // The same beside other ships: the instant nearest to the middle at which each of them goes on
        // with what it does, NaN when there is none.
        private static OrbitSegment ChooseBesideOthers(
            in DirectCoastQuery q, in BodyOrbitLimits limits, int first, int last, ref double holdUT)
        {
            // Inside the piece: at its very end the ship is on physics again and would stand still for all its laps.
            const double insideSeconds = 1.0;
            double middle = holdUT;
            holdUT = double.NaN;
            OrbitSegment held = q.Segments[first];
            for (int i = first; i <= last; i++)
            {
                OrbitSegment piece = q.Segments[i];
                double near = q.Beside.WaitNear(middle, piece.startUT + insideSeconds, piece.endUT - insideSeconds,
                    ReaimLoiterCompressor.OrbitalPeriod(piece.semiMajorAxis, limits.GravParameter), StationLadder.MaxExtraLaps);
                if (double.IsNaN(near) || (!double.IsNaN(holdUT) && Math.Abs(near - middle) >= Math.Abs(holdUT - middle)))
                    continue;
                holdUT = near;
                held = piece;
            }
            return held;
        }

        private static DirectCoastRefusal JudgeDirectCoast(
            in DirectCoastQuery q, in BodyOrbitLimits limits, in OrbitSegment orbit,
            double start, double end, double lap)
        {
            if (start < q.UndockUT - 1e-6)
                return DirectCoastRefusal.StartsBeforeUndock;
            if (end > q.MeetingUT + 1e-6)
                return DirectCoastRefusal.EndsAfterMeeting;
            if (HasDockEvent(q.DockEventUTs, start + 2e-6, end - 2e-6))
                return DirectCoastRefusal.DockInside;
            if (orbit.bodyName != q.StationBody || limits.BodyName != q.StationBody)
                return DirectCoastRefusal.OtherBody;
            DirectCoastRefusal wholeOrbit = JudgeWholeOrbit(limits, orbit.semiMajorAxis, orbit.eccentricity);
            if (wholeOrbit != DirectCoastRefusal.None)
                return wholeOrbit;
            if (end - start >= lap * (1.0 - 1e-6))
                return DirectCoastRefusal.WholeLapRecorded;
            return double.IsNaN(q.RunningLapSeconds) || StationLadder.IsSameCoastLap(lap, q.RunningLapSeconds)
                || StationLadder.LapsMoveTheArrival(lap, q.DestinationPeriodSeconds, q.DestinationToleranceSeconds)
                ? DirectCoastRefusal.None : DirectCoastRefusal.LapsDoNotHelp;
        }

        /// <summary>
        /// Whether a ship can fly a whole lap of the orbit: closed, its periapsis clear of the
        /// atmosphere or the surface (<see cref="MissionPeriodicity.IsPhaseAnchorEligible"/>), its
        /// apoapsis inside the sphere of influence and its radius band outside every moon's. The
        /// recorded part was safe; the rest of the lap was never flown. Unknown facts refuse.
        /// Pure.
        /// </summary>
        internal static DirectCoastRefusal JudgeWholeOrbit(
            in BodyOrbitLimits limits, double semiMajorAxis, double eccentricity)
        {
            if (!Finite(semiMajorAxis) || !Finite(eccentricity) || semiMajorAxis <= 0.0
                || eccentricity < 0.0 || eccentricity >= 1.0)
                return DirectCoastRefusal.OpenOrbit;
            double periapsis = semiMajorAxis * (1.0 - eccentricity);
            double apoapsis = semiMajorAxis * (1.0 + eccentricity);
            if (!MissionPeriodicity.IsPhaseAnchorEligible(
                    periapsis - limits.Radius, limits.HasAtmosphere, limits.AtmosphereDepth))
                return DirectCoastRefusal.PeriapsisTooLow;
            if (!(apoapsis < limits.SoiRadius))
                return DirectCoastRefusal.ApoapsisLeavesSphere;
            for (int i = 0; i < (limits.Moons?.Length ?? 0); i++)
            {
                MoonBand m = limits.Moons[i];
                bool clear = apoapsis < m.PeriapsisRadius - m.SoiRadius
                    || periapsis > m.ApoapsisRadius + m.SoiRadius;
                if (!clear)
                    return DirectCoastRefusal.CrossesMoon;
            }
            return DirectCoastRefusal.None;
        }

        private static bool HasDockEvent(IReadOnlyList<double> events, double fromUT, double toUT)
        {
            for (int i = 0; i < (events?.Count ?? 0); i++)
                if (IsBetween(events[i], fromUT, toUT))
                    return true;
            return false;
        }

        // The recorder stamps an event and a segment bound within a rounding step of each other.
        private static bool IsBetween(double ut, double fromUT, double toUT)
            => ut >= fromUT - 1e-6 && ut <= toUT + 1e-6;
    }
}
