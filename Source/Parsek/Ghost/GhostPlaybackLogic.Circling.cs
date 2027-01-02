using System;
using System.Collections.Generic;
using System.Globalization;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    // [ERS-exempt] reason: a loop unit's member index is a place in the raw committed list, the list
    // every scene plays from; the vessel of that member is read there and nothing else.
    //
    // A route ship that circles between the two parts of its departure burn (LoopInsert.Circling,
    // docs/dev/plans/plan-route-catch-up-hop.md section 4). The clock stands at P, in the middle of a
    // recorded burn, so the ship is on physics points there and MemberFliesOrbitAt does not hold for it.
    // Every scene draws the member where it stands at P and carries it round (LoopCirclingCarry).
    internal static partial class GhostPlaybackLogic
    {
        // How near the circling orbit's start a member's recorded place at P must be to be the ship: the
        // least, and per second squared of the sample gap it is read across, what a burn of 3 g bends a
        // flight off the straight line between two samples.
        private const double CirclingShipNearMeters = 10.0;
        private const double CirclingBurnAcceleration = 30.0;

        /// <summary>
        /// Whether member <paramref name="committedIndex"/> flies the circling orbit now: the one
        /// question every scene asks beside the coast lead. True only while the launch active at
        /// <paramref name="currentUT"/> holds its clock in a <see cref="LoopInsert.Circling"/> wait at
        /// <paramref name="loopUT"/>, for the ship (<see cref="IsCirclingShip"/>) and the debris on its
        /// clock. Its place is <see cref="LoopCircling.Orbit"/> at <see cref="LoopCircling.OrbitUT"/>.
        /// A station approach's carrier takes the lead of the instant <paramref name="clock"/> draws
        /// it at, as the coast lead does.
        /// </summary>
        internal static bool TryGetCirclingOrbit(
            int committedIndex, IPlaybackTrajectory traj, double currentUT, double loopUT, LoopUnitSet units,
            out LoopCircling circling, CoastLeadClock clock = CoastLeadClock.Map)
        {
            circling = null;
            if (!TryGetUnitOrParentUnit(committedIndex, traj, units, out LoopUnit unit)
                || !TryFindCirclingWait(unit, currentUT, loopUT, out LoopInsert insert)
                || !RidesCirclingOrbit(unit, traj, insert))
                return false;
            if (!TryGetApproachCarrierCoastLead(unit, committedIndex, currentUT, loopUT, clock, out double lead))
                lead = ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT);
            return TryCircle(unit, traj, insert, currentUT, loopUT, lead, units, committedIndex, out circling);
        }

        /// <summary>The same for member <paramref name="memberIndex"/> of <paramref name="unit"/> drawn on its plain clock, or with
        /// the lead <paramref name="approachLeadSeconds"/> its station approach gives it.</summary>
        internal static bool TryGetCirclingOrbit(
            in LoopUnit unit, IPlaybackTrajectory traj, double currentUT, double loopUT, LoopUnitSet units, int memberIndex,
            out LoopCircling circling, double approachLeadSeconds = double.NaN)
        {
            circling = null;
            return TryFindCirclingWait(unit, currentUT, loopUT, out LoopInsert insert)
                && RidesCirclingOrbit(unit, traj, insert)
                && TryCircle(unit, traj, insert, currentUT, loopUT, double.IsNaN(approachLeadSeconds)
                    ? ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT) : approachLeadSeconds, units, memberIndex, out circling);
        }

        // A clock that stands a rounding step before the wait still reads the orbit flown up to it, not the way down.
        private static bool TryCircle(
            in LoopUnit unit, IPlaybackTrajectory traj, in LoopInsert insert, double currentUT, double loopUT, double leadSeconds,
            LoopUnitSet units, int memberIndex, out LoopCircling circling)
        {
            circling = null;
            if (leadSeconds == 0.0)
                return false;
            OrbitSegment? leftOn = unit.Launches.AimsItsWaysDown && loopUT >= insert.AtUT
                && TryGetAimedLaunch(unit, currentUT, PrimaryCopyCycle, out IAimedLaunch aim, out _, out _)
                ? aim.OrbitLeftOn(traj.RecordingId, insert.AtUT) : null;
            OrbitSegment circles = insert.Orbit, from = leftOn ?? insert.Orbit;
            bool aside = PathChangeOf(units, memberIndex, currentUT)?.TryCircleAside(insert.AtUT, ref circles, ref from) == true;
            circling = new LoopCircling(insert, leadSeconds,
                unit.DrawsEachLaunch ? unit.LaunchCutAt(currentUT)?.TurnAt(insert.AtUT) : null, aside ? from : leftOn, aside ? circles : (OrbitSegment?)null,
                // Debris goes round beside the ship it came off.
                units?.BesideStations?.AsideAtWait(units, traj.LoopSyncParentIdx >= 0 ? traj.LoopSyncParentIdx : memberIndex, unit,
                    currentUT, insert.AtUT) ?? Vector3d.zero, aside || leftOn.HasValue);
            return true;
        }

        private static bool TryGetUnitOrParentUnit(
            int committedIndex, IPlaybackTrajectory traj, LoopUnitSet units, out LoopUnit unit)
        {
            unit = default(LoopUnit);
            return units != null && traj != null
                && (units.TryGetUnitForMember(committedIndex, out unit)
                    || (traj.LoopSyncParentIdx >= 0
                        && units.TryGetUnitForMember(traj.LoopSyncParentIdx, out unit)));
        }

        /// <summary>Whether the launch active now has a circling wait that member
        /// <paramref name="memberIndex"/> could ride: the cheap gate in front of
        /// <see cref="TryGetCirclingOrbit(int, IPlaybackTrajectory, double, double, LoopUnitSet, out LoopCircling, CoastLeadClock)"/>
        /// for a reader with no sample yet. The copies of an overlapping loop have clocks of their own
        /// and never ride one. Pure.</summary>
        internal static bool MayCircleNow(int memberIndex, double currentUT, LoopUnitSet units)
            => units != null && units.TryGetUnitForMember(memberIndex, out LoopUnit unit)
                && !UnitMemberOverlaps(unit)
                && TryFindCirclingWait(unit, currentUT, double.NegativeInfinity, double.PositiveInfinity, out _);

        /// <summary>True while the unit's clock stands at <paramref name="loopUT"/> and its ship circles.</summary>
        internal static bool CirclesNow(in LoopUnit unit, double currentUT, double loopUT)
            => TryFindCirclingWait(unit, currentUT, loopUT, out _);

        /// <summary>The same, with the wait.</summary>
        internal static bool CirclesNow(in LoopUnit unit, double currentUT, double loopUT, out LoopInsert insert)
            => TryFindCirclingWait(unit, currentUT, loopUT, out insert);

        private static bool TryFindCirclingWait(
            in LoopUnit unit, double currentUT, double loopUT, out LoopInsert insert)
            => TryFindCirclingWait(
                unit, currentUT, loopUT - CoastLeadAgreeSeconds, loopUT + CoastLeadAgreeSeconds, out insert);

        // The first circling wait of the launch active now that lies between the two recorded instants
        // (a NaN end bounds nothing).
        private static bool TryFindCirclingWait(
            in LoopUnit unit, double currentUT, double fromUT, double untilUT, out LoopInsert insert)
        {
            insert = default(LoopInsert);
            if (!TryGetActiveCoastHolds(unit, currentUT, out IReadOnlyList<LoopInsert> inserts))
                return false;
            for (int i = 0; i < inserts.Count; i++)
                if (inserts[i].Circling && inserts[i].Holds && inserts[i].Applies
                    && !(inserts[i].AtUT < fromUT) && !(inserts[i].AtUT > untilUT))
                {
                    insert = inserts[i];
                    return true;
                }
            return false;
        }

        // Debris on the ship's clock left the ship before P and is carried round with it: it has no
        // orbit of its own in the wait. A ship that goes on alone there keeps its own orbit, however near; one
        // that does so at another wait of the launch (before a landing) rides this one.
        private static bool RidesCirclingOrbit(in LoopUnit unit, IPlaybackTrajectory traj, in LoopInsert insert)
            => traj != null && (traj.LoopSyncParentIdx >= 0
                || (!(unit.Launches.PlaysOnAfterWait(traj.RecordingId, out double waitUT) && waitUT == insert.AtUT)
                    && IsCirclingShip(traj, insert)));

        /// <summary>
        /// Tells the ship from the other members of its unit that are recorded at P (the start
        /// station's and the destination's own pieces, a second ship): the circling orbit starts at the
        /// ship's recorded place, so the ship is the member recorded there. Only the start station's
        /// piece can stand that near, right after the undock, and it is not drawn
        /// (<see cref="IsStartStationPieceHiddenByCircling"/>). False when the member has no place in
        /// space at P.
        /// </summary>
        internal static bool IsCirclingShip(IPlaybackTrajectory traj, in LoopInsert insert)
        {
            string bodyName = insert.Orbit.bodyName;
            UnrecordedCoastBridge.BridgeBody? body = CirclingBody(bodyName);
            if (!body.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(body.Value.Rotation)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    insert.Orbit, body.Value.Rotation.GravParameter,
                    out BallisticExtrapolator.TwoBodyOrbit orbit)
                || !TryRecordedPlaceAt(LoopTurnBackBodies.Unwrap(traj), insert.AtUT, bodyName, body.Value.Rotation,
                    out Vector3d place, out double gapSeconds))
                return false;
            double gravity = body.Value.Rotation.GravParameter / place.sqrMagnitude;
            orbit.GetStateAtUT(insert.AtUT, out Vector3d begins, out Vector3d along);
            if (insert.BeginsAside != Vector3d.zero)
                begins += OrbitPointJoin.ToFrame(insert.BeginsAside, begins, along);
            return (begins - place).magnitude
                <= CirclingShipNearMeters + (gravity + CirclingBurnAcceleration) * gapSeconds * gapSeconds / 8.0;
        }

        /// <summary>
        /// Where the recording has the vessel at <paramref name="ut"/>, in the stored element frame:
        /// its orbit where it stood on one or flies on along it (<see cref="OrbitAcrossShortHole"/>), else its
        /// body-fixed samples (a Relative section's shadow).
        /// <paramref name="gapSeconds"/> is the time between the two samples read, 0 on an orbit. Pure.
        /// </summary>
        private static bool TryRecordedPlaceAt(
            IPlaybackTrajectory traj, double ut, string bodyName, in BodyRotation body,
            out Vector3d place, out double gapSeconds)
        {
            place = Vector3d.zero;
            gapSeconds = 0.0;
            if (traj == null)
                return false;
            List<TrackSection> sections = traj.TrackSections;
            int index = sections != null ? TrajectoryMath.FindTrackSectionForUT(sections, ut) : -1;
            List<TrajectoryPoint> samples = traj.Points;
            if (index >= 0 && sections[index].referenceFrame == ReferenceFrame.Relative)
                samples = sections[index].bodyFixedFrames;
            else if (index >= 0 && sections[index].frames != null && sections[index].frames.Count > 0)
                samples = sections[index].frames;
            // A wait can stand where the orbit ends, and the recording go on a moment later.
            if (TryFindFlownOrbitAt(traj, ut, out OrbitSegment flown)
                || OrbitAcrossShortHole.TryFind(traj, ut, out flown, out _, out _))
            {
                if (!string.Equals(flown.bodyName, bodyName, StringComparison.Ordinal)
                    || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                        flown, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                    return false;
                place = orbit.GetPositionAtUT(ut);
                return true;
            }
            int cached = 0;
            if (samples == null || samples.Count == 0
                || ut < samples[0].ut - CoastLeadAgreeSeconds
                || ut > samples[samples.Count - 1].ut + CoastLeadAgreeSeconds)
                return false;
            TrajectoryMath.InterpolatePoints(
                samples, ref cached, ut, out TrajectoryPoint before, out TrajectoryPoint after, out float t);
            if (!string.Equals(before.bodyName, bodyName, StringComparison.Ordinal))
                return false;
            // The straight line between the two body-fixed samples, as every scene draws it.
            place = Vector3d.Lerp(CirclingBodyFixed(before, body, ut), CirclingBodyFixed(after, body, ut), t);
            gapSeconds = Math.Max(0.0, after.ut - before.ut);
            return !double.IsNaN(place.sqrMagnitude) && place.sqrMagnitude > 0.0;
        }

        private static Vector3d CirclingBodyFixed(in TrajectoryPoint p, in BodyRotation body, double ut)
            => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut),
                p.altitude, body.Radius);

        /// <summary>Test seam: a body's constants in place of the live game's.</summary>
        internal static Func<string, UnrecordedCoastBridge.BridgeBody?> CirclingBodyForTesting;

        private static UnrecordedCoastBridge.BridgeBody? CirclingBody(string bodyName)
            => (CirclingBodyForTesting ?? CoastBridgePlayback.LiveBodies)(bodyName);

        /// <summary>
        /// True from the first moment a launch circles on the leg drawn at <paramref name="loopUT"/> up
        /// to that leg's station approach: the ship is no longer beside the station it left, which is
        /// laps on by now, so a section recorded relative to it is drawn from its body-fixed shadow,
        /// turned like the rest of the flight (<see cref="LoopTurnBack.ShadowSections"/>), and the start
        /// station's own recorded piece is not drawn. A leg starts at the undock before it: a circling
        /// on the way out says nothing about the way back, and one that waits docked goes round with the station.
        /// </summary>
        internal static bool HasCircledAwayFromStation(in LoopUnit unit, double currentUT, double loopUT)
        {
            double legStart = double.NegativeInfinity;
            LoopStationApproachPlan plan = unit.StationApproach;
            // A loop's list may begin with the station the flight left, which has no dock.
            while (plan != null && (double.IsNaN(plan.DockUT) || loopUT >= plan.DockUT))
            {
                legStart = double.IsNaN(plan.DockUT) ? legStart : double.IsNaN(plan.DockedHoldEndUT) ? plan.DockUT : plan.DockedHoldEndUT;
                plan = plan.Next;
            }
            double until = plan == null ? double.NaN
                : double.IsNaN(plan.SectionStartUT) ? plan.DockUT : plan.SectionStartUT;
            return !(loopUT >= until) && HasBegunCircling(unit, currentUT, legStart, until);
        }

        // Whether the launch has begun a circling that lies between the two recorded instants. Read from
        // the launch's own clock, never from the drawn instant: a station approach draws its ship a few
        // seconds beside the clock.
        private static bool HasBegunCircling(in LoopUnit unit, double currentUT, double fromUT, double untilUT)
        {
            if (!TryFindCirclingWait(unit, currentUT, fromUT, untilUT, out LoopInsert insert))
                return false;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            return frame.Resolved
                && (frame.LoopUT > insert.AtUT
                    || (frame.LoopUT >= insert.AtUT - CoastLeadAgreeSeconds && frame.CoastLeadSeconds != 0.0));
        }

        /// <summary>
        /// True where a stretch recorded relative to a station is drawn from the ship's own body-fixed samples, turned
        /// like the rest of the flight (<see cref="LoopTurnBack.ShadowSections"/>): the ship circled away from that
        /// station (<see cref="HasCircledAwayFromStation"/>), came to it on an arrival timed to another one, or flies to or
        /// from one that was moved or lost, so the real one stands somewhere else; or it is beside another ship of a tour
        /// or of a flight turned to its moon. One of <paramref name="units"/> (null for none) that goes over to another path
        /// has it in its own samples alone (<see cref="PathCrossOver"/>).
        /// Pure over the unit.
        /// </summary>
        internal static bool DrawsFromOwnSamples(
            in LoopUnit unit, IPlaybackTrajectory traj, double currentUT, double loopUT, LoopUnitSet units = null)
            => HasCircledAwayFromStation(unit, currentUT, loopUT) || IsBesideAnUntimedStation(unit, traj, currentUT, loopUT)
                || IsBesideAShipOfItsTour(unit, traj, loopUT)
                || units?.BesideStations?.GoesOverAt(traj?.RecordingId, unit, currentUT, loopUT) == true;

        /// <summary><see cref="DrawsFromOwnSamples(in LoopUnit, IPlaybackTrajectory, double, double, LoopUnitSet)"/> for a member or
        /// the debris on its clock.</summary>
        internal static bool DrawsFromOwnSamples(
            int committedIndex, IPlaybackTrajectory traj, double currentUT, double loopUT, LoopUnitSet units)
            => TryGetUnitOrParentUnit(committedIndex, traj, units, out LoopUnit unit)
                && DrawsFromOwnSamples(unit, traj, currentUT, loopUT, units);

        private static bool IsBesideAnUntimedStation(
            in LoopUnit unit, IPlaybackTrajectory traj, double currentUT, double loopUT)
        {
            if (!unit.ReaimPlan.HasValue)
                return false;
            bool arrived = loopUT >= unit.ReaimPlan.Value.RecordedArrivalUT;
            if (arrived ? !unit.ReaimPlan.Value.ArrivesAtStations
                : unit.MoonLaunch?.Station?.AsRecorded != true || !(loopUT < unit.ReaimPlan.Value.RecordedDepartureUT))
                return false;
            List<TrackSection> sections = LoopTurnBackBodies.Unwrap(traj)?.TrackSections;
            int s = TrajectoryMath.FindTrackSectionForUT(sections, loopUT);
            return s >= 0 && sections[s].referenceFrame == ReferenceFrame.Relative
                && !(arrived && unit.ReaimPlan.Value.IsBesideTheArrivalStation(sections[s], ResolveReaimWindow(unit, currentUT),
                    unit.Launches.TryGetActive(currentUT, out long launch)
                        && unit.ArrivalTurnSource?.SecondWait?.MissesTheNextStation(launch) == true));
        }

        // A launch of a tour turns every part of the flight by a turn of its own, and one turned to its moon the whole path. The
        // pose of another ship of it, such as the mother ship a lander comes back to, is its recorded one where that ship was
        // recorded as an orbit, which no launch flies; the ship's own samples take the turn, and so does the moment between two
        // such stretches that the second of them would draw. A real station stands where it is: off a tour only a vessel known
        // to have come with the flight counts.
        private static bool IsBesideAShipOfItsTour(in LoopUnit unit, IPlaybackTrajectory traj, double loopUT)
        {
            bool tour = unit.DrawsEachLaunch;
            if (!tour && (unit.OwnShips == null || (unit.Launches.PathTurn == null && !AimsEachLaunch(unit))))
                return false;
            List<TrackSection> sections = LoopTurnBackBodies.Unwrap(traj)?.TrackSections;
            int s = StationLeaveBlend.DrawnSectionAt(sections, loopUT);
            // The predicted orbit after the last section starts with a fade from its last sample, which takes the turn it was drawn with.
            if (s < 0 && sections?.Count > 0 && loopUT >= sections[sections.Count - 1].endUT)
                s = sections.Count - 1;
            return s >= 0 && sections[s].referenceFrame == ReferenceFrame.Relative
                && !string.IsNullOrEmpty(sections[s].anchorRecordingId)
                && (tour ? !unit.MeetsTheStationOf(sections[s].anchorRecordingId)
                    : unit.OwnShips.Has(sections[s].anchorRecordingId, 0u, null));
        }

        /// <summary>
        /// True when member <paramref name="memberIndex"/> is the start station's own recorded piece
        /// and the launch active now has begun to circle: the real station is there, laps past where
        /// this piece would still stand, so the piece is not drawn for the rest of the launch. The
        /// piece is known by the start station's recorded pid; the docking ship itself never is one.
        /// </summary>
        internal static bool IsStartStationPieceHiddenByCircling(
            in LoopUnit unit, int memberIndex, double currentUT, double loopUT)
        {
            if (!HasBegunCircling(unit, currentUT, double.NegativeInfinity, double.PositiveInfinity)
                || unit.StationApproachOf(memberIndex) != null
                || !unit.Launches.TryGetStartStation(out uint pid, out _, out _)
                || (CirclingMemberPidForTesting ?? CommittedVesselPid)(memberIndex) != pid)
                return false;
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag,
                    "circling-start-station-hide-" + memberIndex.ToString(CultureInfo.InvariantCulture),
                    "circling: member=#" + memberIndex.ToString(CultureInfo.InvariantCulture)
                        + " is start station pid=" + pid.ToString(CultureInfo.InvariantCulture)
                        + ", not drawn at loopUT=" + loopUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " (the real one is there)", 5.0);
            return true;
        }

        /// <summary>
        /// The way from the held instant to now on the circling orbit, turned by <paramref name="turn"/>
        /// (<see cref="LoopTurnBack.CirclingOrbitTurn"/> about the body's axis). False when the orbit
        /// cannot be propagated. <paramref name="drawsTheRecording"/>: the scene draws the recording itself and not
        /// the launch's own path, whose place there may be another one (<see cref="LoopCircling.DrawnFrom"/>). Pure
        /// apart from the Zup read of <see cref="BallisticExtrapolator.TryPropagate"/>.
        /// </summary>
        internal static bool TryCreateCirclingCarry(
            LoopCircling circling, double gravParameter, in TailPlanetTurn turn, out LoopCirclingCarry carry,
            bool drawsTheRecording = false)
        {
            carry = default(LoopCirclingCarry);
            if (circling == null
                || !TryComputeTailWorldOffset(
                    drawsTheRecording ? circling.PlannedOrbit : circling.DrawnFrom, gravParameter, circling.HoldUT, out Vector3d from, out Vector3d along)
                || !TryComputeTailWorldOffset(
                    drawsTheRecording ? circling.PlannedOrbit : circling.Orbit, gravParameter, circling.OrbitUT, out Vector3d to, out Vector3d velocity))
                return false;
            from += circling.PathAside(from.xzy, along.xzy, drawsTheRecording).xzy;
            // Such a scene draws no ship beside the real station.
            to += circling.AsideAt(circling.OrbitUT, to.xzy, velocity.xzy, drawsTheRecording).xzy;
            return LoopCirclingCarry.TryCreate(
                    turn.Apply(Vector3d.zero, from), turn.Apply(Vector3d.zero, along),
                    turn.Apply(Vector3d.zero, to), turn.Apply(Vector3d.zero, velocity), out carry);
        }

        /// <summary>
        /// Brings the stamps of <paramref name="state"/> to <paramref name="liveUT"/> when the ship has flown on from
        /// its wait since the frame that stamped them: a read between two frames would else take the turn of the
        /// wait, a planet's turn of the whole wait off (310 km after 1,536 s in a low orbit of Kerbin).
        /// <paramref name="playbackUT"/> is the member's clock at that time. The next frame stamps it again. True when
        /// it did. Pure.
        /// </summary>
        internal static bool LeaveWaitBetweenFrames(
            GhostPlaybackState state, int index, IPlaybackTrajectory traj, double liveUT, double playbackUT, LoopUnitSet units)
        {
            if (state == null || (state.circling == null && state.coastLeadSeconds == 0.0)
                || units == null || !units.TryGetUnitForMember(index, out LoopUnit unit) || unit.TakesLaunchCut
                || TryGetCirclingOrbit(index, traj, liveUT, playbackUT, units, out _, CoastLeadClock.Flight)
                || ComputeUnitMemberCoastLeadSeconds(index, liveUT, playbackUT, units, traj, CoastLeadClock.Flight) != 0.0)
                return false;
            state.circling = null;
            state.coastLeadSeconds = 0.0;
            state.loopTurnBackLiveUT = liveUT;
            state.bodyFixedShiftSeconds = ComputeUnitMemberBodyFixedShiftSeconds(index, liveUT, playbackUT, units);
            return true;
        }

        /// <summary>
        /// Brings the loop stamps of <paramref name="state"/> to a physics tick at <paramref name="liveUT"/>, for a read of
        /// the ghost between two frames. The replay offset is the live time less <paramref name="playbackUT"/>, so with the
        /// last frame's stamp a body-fixed place comes out short by the turn of its body since that frame: 435 m a tick in a
        /// low orbit of Kerbin at 100x, 1,791 km at 30.7 Mm at 10,000x. In a wait the knob shift grows with the offset and is
        /// taken anew with it. It is left as stamped where the clock does not give the drawn one: on a launch cut's unit,
        /// whose shift is asked at the recorded time read (<see cref="ResolveReadKnobShiftSeconds"/>), and for a station
        /// approach's carrier outside a wait, whose shift carries its skew. The next frame stamps it again. Nothing to do
        /// for a ghost that is in no loop. True when it stamped. Pure.
        /// </summary>
        internal static bool StampForTick(
            GhostPlaybackState state, int index, IPlaybackTrajectory traj, double liveUT, double playbackUT, LoopUnitSet units)
        {
            if (state?.loopTurnBackBodies == null || double.IsNaN(liveUT))
                return false;
            state.loopTurnBackLiveUT = liveUT;
            if (state.landingTurnRiderBody != null)
                state.landingTurnRiderLiveUT = liveUT;
            bool member = units != null && units.IsMember(index);
            int owner = member || traj == null ? index : traj.LoopSyncParentIdx;
            if (units == null || double.IsNaN(playbackUT) || !units.TryGetUnitForMember(owner, out LoopUnit unit)
                || unit.TakesLaunchCut
                || (member && unit.StationApproachOf(index) != null
                    && !TryGetCirclingOrbit(index, traj, liveUT, playbackUT, units, out _, CoastLeadClock.Flight)
                    && ComputeUnitMemberCoastLeadSeconds(index, liveUT, playbackUT, units, traj, CoastLeadClock.Flight) == 0.0))
                return true;
            state.bodyFixedShiftSeconds = ComputeUnitMemberBodyFixedShiftSeconds(
                owner, liveUT, playbackUT, units, member ? -1 : index);
            return true;
        }

        /// <summary>Test seam: a member's recorded vessel pid in place of the committed list's.</summary>
        internal static Func<int, uint> CirclingMemberPidForTesting;

        private static uint CommittedVesselPid(int index)
        {
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            return rows != null && index >= 0 && index < rows.Count && rows[index] != null
                ? rows[index].VesselPersistentId : 0u;
        }
    }
}
