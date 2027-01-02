using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Where the drone's attitude comes from this tick (design-far-watch.md 6.3 step 5).</summary>
    internal enum FarWatchDroneAttitudeSource
    {
        /// <summary>No ghost attitude was ever read: the drone keeps its build attitude.</summary>
        None,
        /// <summary>The watched copy is drawn: its root attitude is written to the drone.</summary>
        Ghost,
        /// <summary>The ghost is not drawn this tick: the last written attitude stays.</summary>
        Held,
    }

    /// <summary>What the far follow reads as its target this tick (item 30, item 31).</summary>
    internal enum FarWatchFollowSource
    {
        /// <summary>The recording trajectory at the watch clock (the newest copy, or a plain ghost).</summary>
        Trajectory,
        /// <summary>An older loop copy the watch camera follows: its drawn position.</summary>
        DrawnCopy,
        /// <summary>A hold between copies, or an older copy not drawn: no write, the drone coasts.</summary>
        HoldLast,
    }

    /// <summary>Where an orbiting hold puts the drone (todo FAR-WATCH-PAST-END-DRONE-FALLS).</summary>
    internal enum FarWatchEndOrbitPlacement
    {
        /// <summary>A body-fixed hold: no orbit.</summary>
        NotOrbital,
        /// <summary>The drone is written onto the recording's end orbit.</summary>
        Place,
        /// <summary>No end orbit resolves: the drone keeps its last follow orbit.</summary>
        KeepNoOrbit,
        /// <summary>The end orbit names a body this game does not have.</summary>
        KeepNoBody,
        /// <summary>The end orbit's state at this UT failed the drone's state check.</summary>
        KeepInvalidState,
        /// <summary>The end orbit reaches the ground or the air: the drone holds body-fixed.</summary>
        KeepUnsafeOrbit,
    }

    /// <summary>The far watch's answer when a mission's next copy is not drawn after the end hold (item 31).</summary>
    internal enum FarWatchMissionCopyStep
    {
        NotFarWatch,
        NoCopyFlying,
        HandBackNear,
        FollowFar,
    }

    /// <summary>What a pending end spawn does (item 17, owner ruling 2026-11-28 17:38Z).</summary>
    internal enum FarWatchEndSpawnStep
    {
        /// <summary>No end spawn is pending.</summary>
        NotPending,
        /// <summary>The spawned vessel exists: the far watch ends by a switch to it.</summary>
        SwitchToSpawned,
        /// <summary>No spawned vessel: the far watch hands back to the ship.</summary>
        HandBackNoVessel,
    }

    /// <summary>How the drone holds while an end spawn is pending (item 17, todo FAR-WATCH-END-SPAWN-ORBIT-HOLD).</summary>
    internal enum FarWatchEndSpawnHold
    {
        /// <summary>A surface end: the drone holds its spot body-fixed, as every surface hold does.</summary>
        BodyFixed,
        /// <summary>An end off the surface: no write, the drone coasts on the orbit its last follow write gave it (the ghost's).</summary>
        Inertial,
    }

    /// <summary>Where a past-end hold of the followed recording starts (<see cref="FarWatchGapDecisions.ChoosePastEndHoldSpot"/>).</summary>
    internal enum FarWatchPastEndHoldSpot
    {
        /// <summary>An inertial hold: the end-orbit placement decides.</summary>
        EndOrbit,
        /// <summary>A body-fixed hold of a recording the drone followed to its end: the drone stands at the ghost.</summary>
        WhereTheDroneStands,
        /// <summary>A body-fixed hold of a recording the drone never followed: the drone is put above the ghost first.</summary>
        AtTheGhost,
    }

    /// <summary>
    /// What a rewatch's far watch does with the drone on a tick that has no follow target (its
    /// ghost is gone while the session counts down; design-mission-rewatch.md 11.21).
    /// </summary>
    internal enum FarWatchLostTargetHold
    {
        /// <summary>Not a rewatch, no drone, or an inertial past-end hold: no write (the orbit keeps it).</summary>
        None,
        /// <summary>A body-fixed hold is set: write it this tick, as the far watch's own hold does.</summary>
        WriteHold,
        /// <summary>No hold yet: set the hold point where the drone stands, then write it.</summary>
        SetAndWriteHold,
    }

    /// <summary>One frame of the switch from the drone to the end spawn's vessel (item 17).</summary>
    internal enum FarWatchEndSpawnSwitchStep
    {
        /// <summary>The vessel is not loaded or not settled yet.</summary>
        Wait,
        /// <summary>The vessel is loaded and settled and no gate refuses: switch to it.</summary>
        Switch,
        /// <summary>Gone, never loaded, or refused: hand back to the ship instead.</summary>
        FallBackToShip,
    }

    /// <summary>
    /// Pure decisions of the far-watch rules built after step 4: the ended ghost's spawn (item 17),
    /// the loop copies (items 30 and 31), the camera at the lost ship's place (7.6), the drone's
    /// attitude (6.3 step 5) and the stock panels (12.1).
    /// </summary>
    internal static class FarWatchGapDecisions
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>The overlap cycle value watch mode uses for a hold between copies.</summary>
        internal const int HoldCycle = -2;

        internal static FarWatchDroneAttitudeSource ChooseDroneAttitudeSource(bool ghostDrawn, bool attitudeWrittenBefore)
        {
            if (ghostDrawn)
                return FarWatchDroneAttitudeSource.Ghost;
            return attitudeWrittenBefore ? FarWatchDroneAttitudeSource.Held : FarWatchDroneAttitudeSource.None;
        }

        /// <summary>
        /// The follow target for a watch on cycle <paramref name="watchedCycle"/> of a recording
        /// whose engine slot draws cycle <paramref name="slotCycle"/>: the trajectory at the watch
        /// clock is the slot's copy, so an older copy is followed where it is drawn, and a hold
        /// writes nothing (the drone coasts, as over a trajectory gap).
        /// </summary>
        internal static FarWatchFollowSource ChooseFollowSource(long watchedCycle, long slotCycle, bool olderCopyDrawn,
            bool copyHasOwnClock)
        {
            if (watchedCycle == HoldCycle)
                return FarWatchFollowSource.HoldLast;
            if (watchedCycle < 0 || slotCycle < 0 || watchedCycle == slotCycle)
                return FarWatchFollowSource.Trajectory;
            // A per-recording overlap loop resolves each copy on its own cycle clock (the watch
            // clock is read with the watched copy's state). A mission loop-unit member's clock is
            // the watched copy's only while that copy flies and the newest one's after it, so an
            // older one is read where it is drawn.
            if (copyHasOwnClock)
                return FarWatchFollowSource.Trajectory;
            return olderCopyDrawn ? FarWatchFollowSource.DrawnCopy : FarWatchFollowSource.HoldLast;
        }

        /// <summary>
        /// After the end hold of a mission loop whose next copy is not drawn (the through-line
        /// root not spawned near the camera), in a far watch (ruling 2026-11-28 14:39Z): a copy
        /// flying within 150 km of the ship on its body hands back to the near watch on it, a
        /// farther one, or one low over the ground away from the ship (<paramref name="needsGround"/>,
        /// <see cref="FarWatchGroundView.Needs"/>), is followed by the far watch, and with no copy flying the watch hands
        /// back as the near watch does when no copy appears (its 3-frame no-target exit).
        /// </summary>
        internal static FarWatchMissionCopyStep DecideMissionCopyAfterHold(bool farWatchFollowing, bool copyFlying,
            bool positionResolved, bool onShipBody, double distanceToShip, bool needsGround = false)
        {
            if (!farWatchFollowing)
                return FarWatchMissionCopyStep.NotFarWatch;
            if (!copyFlying || !positionResolved || double.IsNaN(distanceToShip) || double.IsInfinity(distanceToShip))
                return FarWatchMissionCopyStep.NoCopyFlying;
            if (!needsGround && FarWatchDecisions.ShouldHandBackForDistance(FarWatchState.Following, onShipBody, distanceToShip))
                return FarWatchMissionCopyStep.HandBackNear;
            return FarWatchMissionCopyStep.FollowFar;
        }

        /// <summary>
        /// Whether a member's copy is flying: its loop UT lies inside its own window and the
        /// mission is not waiting for its next launch. Between launches the span clock is pinned at
        /// the span end, which is the last member's own end UT, so the window test alone reads a
        /// waiting mission as flying while the engine hides (and destroys) every member.
        /// </summary>
        internal static bool IsCopyFlying(double loopUT, double startUT, double endUT, bool missionBetweenLaunches)
        {
            return !missionBetweenLaunches
                && !double.IsNaN(loopUT) && endUT > startUT && loopUT >= startUT && loopUT <= endUT;
        }

        /// <summary>A drawn-copy sample is taken at most once per rendered frame.</summary>
        internal static bool TakeDrawnSample(int lastSampleFrame, int frame)
        {
            return frame != lastSampleFrame;
        }

        /// <summary>
        /// The cycle the follow is on, for the re-key test: the watched overlap cycle when one is
        /// set, else the slot's cycle (-1 for a ghost that does not loop).
        /// </summary>
        internal static long EffectiveFollowCycle(long watchedCycle, long slotCycle)
        {
            if (watchedCycle >= 0 || watchedCycle == HoldCycle)
                return watchedCycle;
            return slotCycle;
        }

        /// <summary>
        /// Whether the follow moved to another copy of the same recording this tick (a hold ended,
        /// a W to a newer copy): the finite-difference sample must restart, or the next velocity
        /// spans the jump (item 31). A hold start or end alone is not a copy change.
        /// </summary>
        internal static bool FollowCycleChanged(long previousCycle, long currentCycle)
        {
            if (previousCycle == long.MinValue || currentCycle == HoldCycle || previousCycle == HoldCycle)
                return false;
            return previousCycle != currentCycle;
        }

        /// <summary>
        /// W during a far watch on a self-overlapping mission (item 30, owner ruling 2026-11-28):
        /// a copy of the same mission newer than the watched one is next, at any distance. The
        /// far follow then hands back to the near watch when that copy is within 150 km of the ship.
        /// </summary>
        internal static bool IsNewerMissionCopyForW(bool farWatchFollowing, bool newestResolved,
            long newestCycle, long watchedCycle)
        {
            return farWatchFollowing && newestResolved && watchedCycle >= 0 && newestCycle > watchedCycle;
        }

        /// <summary>
        /// The watch exit that comes with the watched ghost's end spawn holds the far watch for
        /// the switch to the spawned vessel (item 17, owner ruling 2026-11-28 17:38Z): only for
        /// the ghost the drone follows, armed by the policy for that recording.
        /// </summary>
        internal static bool ShouldHoldForEndSpawn(FarWatchState state, bool followingGhost,
            string armedRecordingId, string followedRecordingId)
        {
            return state == FarWatchState.Following && followingGhost
                && !string.IsNullOrEmpty(armedRecordingId) && armedRecordingId == followedRecordingId;
        }

        /// <summary>
        /// The drone's hold while the end spawn is pending. A landed or splashed end spawns the
        /// vessel on the ground, so the drone holds body-fixed (a packed drone left on its last
        /// Kepler arc beside a landed ghost falls into the terrain, 6.3). Any other end spawns the
        /// vessel on its orbit, and a body-fixed hold there co-rotates with the body while the
        /// vessel keeps its orbital speed (about 1.4 km/s apart at 540 km above Kerbin, out of
        /// the load range in under 2 s), so the drone coasts on the ghost's last orbit instead.
        /// An unknown ending keeps the body-fixed hold: in orbit its worst case is the
        /// hand-back to the ship, near the ground the inertial one is a drone in the terrain.
        /// </summary>
        internal static FarWatchEndSpawnHold ChooseEndSpawnHold(TerminalState? terminal)
        {
            if (!terminal.HasValue)
                return FarWatchEndSpawnHold.BodyFixed;
            return terminal.Value == TerminalState.Landed || terminal.Value == TerminalState.Splashed
                ? FarWatchEndSpawnHold.BodyFixed
                : FarWatchEndSpawnHold.Inertial;
        }

        /// <summary>The one line naming the hold mode of a pending end spawn.</summary>
        internal static string FormatEndSpawnHoldLine(FarWatchEndSpawnHold hold, TerminalState? terminal,
            int index, string recordingId, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "end spawn pending: drone hold={0} terminal={1} rec=#{2} id={3} body={4}",
                hold, terminal.HasValue ? terminal.Value.ToString() : "none", index,
                recordingId ?? "(null)", bodyName ?? "(none)");
        }

        /// <summary>
        /// The watch clock is past the followed recording's last authored UT: nothing is left to
        /// follow. The positioner would clamp to the last flat point there, which for a descent on
        /// the predicted tail is the point where the tail starts, far from where the ghost ended
        /// (FW-15: 1,638 km). False for a recording with no span or an unknown clock.
        /// </summary>
        internal static bool IsPastRecordingEnd(double playbackUT, double startUT, double endUT)
        {
            return !double.IsNaN(playbackUT) && !double.IsNaN(endUT) && endUT > startUT
                && playbackUT > endUT;
        }

        /// <summary>
        /// The loop has launched again since the last frame and the clock has gone back with it: the
        /// replay UT <paramref name="playbackUT"/> is the next ship's, while the watch is still on the
        /// one of launch <paramref name="followedLaunch"/>, whose run is over. Read at that time the
        /// followed recording gives another ship's place, or, before its start, its own first point
        /// (11.7 km off). <paramref name="lastFollowedUT"/>: the replay UT of the last tick that
        /// followed it. Neither alone tells: a clock runs back inside a launch that flies its last
        /// orbit once more, and newer ships are under way beside one of overlapping copies.
        /// </summary>
        internal static bool IsClockOnTheNextLaunch(
            double playbackUT, double lastFollowedUT, long followedLaunch, long newestLaunch)
        {
            return followedLaunch >= 0 && newestLaunch > followedLaunch && playbackUT < lastFollowedUT;
        }

        /// <summary>A drone coasting over a seam is held only when it would meet the ground this soon: the
        /// coast is over within a second or two frames.</summary>
        internal const double SeamCoastFallSeconds = 3.0;

        /// <summary>How long past the end the next recording's ghost can take to be there
        /// (<see cref="SeamCarry"/>): the pause between the two and the wait for its build.</summary>
        internal const double SeamCoastMaxSeconds = SeamCarry.MaxGapSeconds + SeamCarry.MaxBuildWaitSeconds;

        /// <summary>
        /// Whether the drone coasts on past the end of the followed recording instead of being held:
        /// another recording takes the same ship over there (<paramref name="shipGoesOn"/>), and the
        /// watch has not had its chance to go over yet: it does so in a frame's update, which at a
        /// warp rate is more game time than the seam itself, so the frame of the first tick past
        /// the end and the next one always count (<paramref name="framesPastEnd"/>).
        /// </summary>
        internal static bool CoastsOverSeam(bool shipGoesOn, double playbackUT, double endUT, int framesPastEnd)
        {
            return shipGoesOn && (framesPastEnd <= 1 || playbackUT - endUT <= SeamCoastMaxSeconds);
        }

        /// <summary>
        /// The last UT the follow reads from the trajectory: the recording's end, or its last
        /// authored sample (the last flat point or the end of the last orbit segment) when that
        /// is earlier. Between the last sample and a later end the positioner clamps to the last
        /// point, so the target stands still body-fixed and the follow velocity reads only the
        /// body's rotation: the Mun watch of 2026-11-30 (#45, last point 60968.70, end 60969.18)
        /// wrote about 14 m/s to the drone at 102 km and the packed drone fell from rest into the
        /// Mun (todo FAR-WATCH-PAST-END-DRONE-FALLS). A recording with no sample keeps its end.
        /// </summary>
        internal static double ResolveFollowEndUT(double startUT, double endUT,
            double lastPointUT, double lastSegmentEndUT)
        {
            double authored = double.NaN;
            if (!double.IsNaN(lastPointUT) && !double.IsInfinity(lastPointUT))
                authored = lastPointUT;
            if (!double.IsNaN(lastSegmentEndUT) && !double.IsInfinity(lastSegmentEndUT)
                && (double.IsNaN(authored) || lastSegmentEndUT > authored))
                authored = lastSegmentEndUT;
            if (double.IsNaN(authored) || double.IsNaN(endUT) || authored <= startUT)
                return endUT;
            return authored < endUT ? authored : endUT;
        }

        /// <summary>
        /// Where the drone goes when an inertial (orbiting) hold starts past the followed
        /// recording's end or for its end spawn: onto the recording's end orbit (the orbit the
        /// coasting ghost, the held ghost, the CommNet node and the end spawn all use) when one
        /// resolves to a valid state, else it keeps the orbit its last follow write gave it. A
        /// body-fixed hold never takes an orbit.
        /// </summary>
        internal static FarWatchEndOrbitPlacement DecideEndOrbitPlacement(FarWatchEndSpawnHold hold,
            bool orbitChosen, bool bodyFound, bool stateValid, bool groundScanEndOrbit = false,
            bool periapsisInsideAtmosphere = false)
        {
            if (hold != FarWatchEndSpawnHold.Inertial)
                return FarWatchEndOrbitPlacement.NotOrbital;
            if (!orbitChosen)
                return FarWatchEndOrbitPlacement.KeepNoOrbit;
            if (!bodyFound)
                return FarWatchEndOrbitPlacement.KeepNoBody;
            if (!stateValid)
                return FarWatchEndOrbitPlacement.KeepInvalidState;
            // An orbit that reaches the ground (a ground-scan end) or the air: a packed drone on
            // it would leave the ghost's spot through the ground or the atmosphere.
            if (groundScanEndOrbit || periapsisInsideAtmosphere)
                return FarWatchEndOrbitPlacement.KeepUnsafeOrbit;
            return FarWatchEndOrbitPlacement.Place;
        }

        /// <summary>The one line naming where the drone was put when an orbiting hold started.</summary>
        internal static string FormatEndOrbitPlacementLine(FarWatchEndOrbitPlacement placement, string context,
            int index, string recordingId, string orbitSource, string bodyName, double altitudeM,
            double periapsisAltM, double apoapsisAltM, double jumpM)
        {
            if (placement == FarWatchEndOrbitPlacement.Place)
                return string.Format(CultureInfo.InvariantCulture,
                    "drone placed on the end orbit context={0} rec=#{1} id={2} source={3} body={4} altM={5:F0} peAltM={6:F0} apAltM={7:F0} jumpM={8:F1}",
                    context, index, recordingId ?? "(null)", orbitSource ?? "(none)", bodyName ?? "(none)",
                    altitudeM, periapsisAltM, apoapsisAltM, jumpM);
            if (placement == FarWatchEndOrbitPlacement.KeepUnsafeOrbit)
                return string.Format(CultureInfo.InvariantCulture,
                    "drone holds body-fixed, the end orbit is unsafe context={0} rec=#{1} id={2} source={3} body={4} peAltM={5:F0} apAltM={6:F0}",
                    context, index, recordingId ?? "(null)", orbitSource ?? "(none)", bodyName ?? "(none)",
                    periapsisAltM, apoapsisAltM);
            return string.Format(CultureInfo.InvariantCulture,
                "drone keeps its last follow orbit context={0} rec=#{1} id={2} placement={3} source={4} body={5}",
                context, index, recordingId ?? "(null)", placement, orbitSource ?? "(none)", bodyName ?? "(none)");
        }

        /// <summary>
        /// The predicted (scene-exit finalizer) orbit segment holding <paramref name="ut"/>, or -1:
        /// the follow is on a span no flight recorded, only the extrapolated tail
        /// (<c>OrbitSegment.isPredicted</c>, from <c>IncompleteBallisticSceneExitFinalizer</c>).
        /// </summary>
        internal static int FindPredictedSegmentIndex(IList<OrbitSegment> segments, double ut)
        {
            if (segments == null || double.IsNaN(ut))
                return -1;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment s = segments[i];
                if (s.isPredicted && ut >= s.startUT && ut <= s.endUT)
                    return i;
            }
            return -1;
        }

        /// <summary>The line when the follow enters a predicted segment of the followed recording.</summary>
        internal static string FormatPredictedTailEnterLine(int index, string recordingId, int segmentIndex,
            double startUT, double endUT, double playbackUT, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "follow on the predicted tail rec=#{0} id={1} segment={2} segUT={3:F1}-{4:F1} playbackUT={5:F2} body={6}",
                index, recordingId ?? "(null)", segmentIndex, startUT, endUT, playbackUT, bodyName ?? "(none)");
        }

        /// <summary>
        /// The summary of a stretch the follow spent on the predicted tail: the drone-to-ghost
        /// samples taken there, the frames the ghost was not drawn (mesh hidden or unloaded),
        /// and the largest deviation.
        /// </summary>
        internal static string FormatPredictedTailSummaryLine(string reason, int index, string recordingId,
            int samples, int notRendered, double maxDevM, double firstUT, double lastUT)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "predicted tail follow summary reason={0} rec=#{1} id={2} samples={3} notRendered={4} maxGhostDevM={5:F1} spanUT={6:F1}-{7:F1}",
                reason ?? "(none)", index, recordingId ?? "(null)", samples, notRendered,
                maxDevM, firstUT, lastUT);
        }

        /// <summary>The summary line of one past-end hold, with the lowest drone altitude seen in it.</summary>
        internal static string FormatPastEndHoldSummaryLine(string reason, int index, string recordingId,
            FarWatchEndSpawnHold hold, int ticks, double minAltitudeM, double lastAltitudeM, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "past-end hold ended reason={0} rec=#{1} id={2} hold={3} ticks={4} droneMinAltM={5:F0} droneAltM={6:F0} body={7}",
                reason ?? "(none)", index, recordingId ?? "(null)", hold, ticks,
                double.IsNaN(minAltitudeM) ? double.NaN : minAltitudeM,
                lastAltitudeM, bodyName ?? "(none)");
        }

        /// <summary>
        /// The drone's hold past the followed recording's end. The near watch keeps its camera on
        /// the ghost where playback ended until the watch hold expires, so the drone stays where
        /// it last followed the ghost: body-fixed for every ending but an orbit (a destroyed,
        /// landed or splashed end is on or near the ground, where a packed drone on its last
        /// Kepler arc falls into the terrain). An orbiting end keeps the ghost's last orbit, the
        /// same hold the end spawn takes (<see cref="ChooseEndSpawnHold"/>), so a past-end tick
        /// just before the end-spawn switch never overwrites that orbit with a surface write.
        /// </summary>
        /// <summary>
        /// A rewatch's far watch stays Following after its target is gone while the session
        /// counts down (design-mission-rewatch.md 4, 11.21): the follow tick returns before any
        /// write, so the free drone would fall. It keeps the hold it had (a body-fixed past-end
        /// hold is written on), takes one where it stands when it had none, and writes nothing
        /// under an inertial past-end hold (an orbit end: the drone coasts on the ghost's orbit,
        /// as that hold does) or while its own orbit clears the body. Outside a rewatch the far watch hands back and nothing is held here.
        /// </summary>
        internal static FarWatchLostTargetHold DecideRewatchLostTargetHold(bool rewatch, bool droneUsable,
            bool surfaceHeld, bool inertialPastEndHold, bool droneOnClearOrbit = false)
        {
            if (!rewatch || !droneUsable)
                return FarWatchLostTargetHold.None;
            if (surfaceHeld)
                return FarWatchLostTargetHold.WriteHold;
            if (inertialPastEndHold || droneOnClearOrbit)
                return FarWatchLostTargetHold.None;
            return FarWatchLostTargetHold.SetAndWriteHold;
        }

        /// <summary>A drone this close to the ground (seconds of free fall) is held when the follow writes nothing.</summary>
        internal const double UnwrittenFollowFallSeconds = 30.0;

        /// <summary>
        /// Whether a follow tick that wrote nothing holds the drone where it stands: its last arc
        /// comes down (the periapsis is not above the ground) and the ground is near, within
        /// <see cref="UnwrittenFollowFallSeconds"/> or two ticks at the current warp. A drone in
        /// an orbit, or high on an arc beside a coasting ghost, coasts on: stopping it there would
        /// take it away from the ghost. An unreadable orbit is held.
        /// </summary>
        internal static bool DecideUnwrittenFollowHold(double periapsisAboveGroundM, double fallSeconds,
            double tickGameSeconds, double minFallSeconds = UnwrittenFollowFallSeconds)
        {
            if (periapsisAboveGroundM > 0.0)
                return false;
            return !(fallSeconds > Math.Max(minFallSeconds, 2.0 * tickGameSeconds));
        }

        /// <summary>
        /// Whether a later physics tick of a frame whose drawn-copy sample is already taken
        /// (<see cref="TakeDrawnSample"/>) writes the last followed point again: only when the fall of
        /// this tick or the next reaches the ground. The next sample is one frame away, so any other
        /// drone stays on its arc, which carries it along with a ghost that flies.
        /// </summary>
        internal static bool DecideRepeatDrawnPoint(double periapsisAboveGroundM, double fallSeconds,
            double tickGameSeconds)
        {
            return DecideUnwrittenFollowHold(periapsisAboveGroundM, fallSeconds, tickGameSeconds, 0.0);
        }

        /// <summary>Seconds of free fall to the ground from a clearance and a vertical speed; 0 at or under it.</summary>
        internal static double SecondsToFall(double clearanceM, double verticalSpeed, double gravity)
        {
            if (!(clearanceM > 0.0))
                return 0.0;
            if (!(gravity > 0.0))
                return verticalSpeed < 0.0 ? clearanceM / -verticalSpeed : double.PositiveInfinity;
            return (verticalSpeed + Math.Sqrt(verticalSpeed * verticalSpeed + 2.0 * gravity * clearanceM)) / gravity;
        }

        /// <summary>
        /// Pure: the drone's hold while the watched loop copy is over, or not drawn
        /// (<see cref="FarWatchFollowSource.HoldLast"/>). It coasts on the orbit its last follow
        /// write gave it only when that orbit clears the body: any other one ends in the terrain.
        /// After a copy's end (<paramref name="betweenCopies"/>) the recording's ending must also be
        /// one that coasts (<see cref="ChoosePastEndHold"/>). At a mission line's end the engine keeps
        /// drawing the ended ghost and the drone does what the ghost does: it stays beside one kept at
        /// its end spot and coasts beside one that coasts (<paramref name="ghostCoasts"/>).
        /// </summary>
        internal static FarWatchEndSpawnHold ChooseLoopCopyHold(bool betweenCopies, TerminalState? terminal,
            bool unfinishedOnClearOrbit, bool ghostKeptAtEndSpot, bool droneOnClearOrbit, bool ghostCoasts = false)
        {
            if (!droneOnClearOrbit || ghostKeptAtEndSpot)
                return FarWatchEndSpawnHold.BodyFixed;
            if (ghostCoasts)
                return FarWatchEndSpawnHold.Inertial;
            return betweenCopies ? ChoosePastEndHold(terminal, unfinishedOnClearOrbit) : FarWatchEndSpawnHold.Inertial;
        }

        /// <summary>The one line per loop copy hold, when its kind is chosen.</summary>
        internal static string FormatLoopCopyHoldLine(FarWatchEndSpawnHold hold, bool betweenCopies,
            TerminalState? terminal, bool ghostKeptAtEndSpot, bool droneOnClearOrbit, int index, string recordingId,
            string bodyName, double altitudeM, bool ghostCoasts = false)
        {
            return string.Format(ic,
                "loop copy hold: drone hold={0} betweenCopies={1} terminal={2} ghostAtEndSpot={3} droneOnClearOrbit={4} " +
                "rec=#{5} id={6} body={7} altM={8:F0}" + (ghostCoasts ? " ghostCoasts=True" : ""),
                hold, betweenCopies, terminal.HasValue ? terminal.Value.ToString() : "(none)", ghostKeptAtEndSpot,
                droneOnClearOrbit, index, recordingId ?? "(null)", bodyName ?? "(none)", altitudeM);
        }

        /// <summary>
        /// A past-end hold that starts while a rewatch counts down to its leave (design-mission-rewatch.md
        /// 11.21, playtest 2026-12-02 ~21:30Z): the drone is not written onto the recording's end
        /// orbit. The countdown runs to about the end UT, so the followed recording's end comes in
        /// the frames of the leave, and the end-orbit write moved the drone (and the camera) by
        /// about 1.7 km under the restore message. The drone keeps the ghost's orbit its last follow
        /// write gave it, which it coasts on for the few frames left. Outside a rewatch's Ending,
        /// the placement runs as before.
        /// </summary>
        internal static bool KeepsDroneAtRewatchEnd(bool rewatch, bool sessionEnding)
        {
            return rewatch && sessionEnding;
        }

        /// <summary>
        /// Pure: a recording whose vessel flies on in another recording: no ending (an unfinished
        /// piece), or an ending that joins it to another vessel (Docked, Boarded).
        /// </summary>
        internal static bool EndsWithVesselFlyingOn(TerminalState? terminal)
        {
            return !terminal.HasValue || terminal.Value == TerminalState.Docked
                || terminal.Value == TerminalState.Boarded;
        }

        internal static FarWatchEndSpawnHold ChoosePastEndHold(TerminalState? terminal,
            bool unfinishedOnClearOrbit = false)
        {
            if (EndsWithVesselFlyingOn(terminal) && unfinishedOnClearOrbit)
                return FarWatchEndSpawnHold.Inertial;
            return terminal.HasValue && terminal.Value == TerminalState.Orbiting
                ? FarWatchEndSpawnHold.Inertial
                : FarWatchEndSpawnHold.BodyFixed;
        }

        /// <summary>
        /// Where a past-end hold of the followed recording starts. An inertial hold goes to the
        /// end-orbit placement as before. A body-fixed hold of a recording the drone followed to
        /// its end holds where the drone stands, which is at the ghost. A body-fixed hold of a
        /// recording the drone never followed (a re-key, a rewatch's [ ] step, a watch entry into
        /// a recording already past its end) first puts the drone above the ghost: the drone
        /// still stands at the previous target, and stock's camera frame and terrain clamp are
        /// the drone's (the Minmus rewatch of 2026-12-12 stepped to a landed solar panel with the
        /// drone held 130 km away and 20 km up: the ghost drew upside down and the camera went
        /// into the ground; todo REWATCH-STEP-LANDED-GHOST-CAMERA).
        /// </summary>
        internal static FarWatchPastEndHoldSpot ChoosePastEndHoldSpot(FarWatchEndSpawnHold hold,
            bool droneFollowedThisRecording)
        {
            if (hold == FarWatchEndSpawnHold.Inertial)
                return FarWatchPastEndHoldSpot.EndOrbit;
            return droneFollowedThisRecording
                ? FarWatchPastEndHoldSpot.WhereTheDroneStands
                : FarWatchPastEndHoldSpot.AtTheGhost;
        }

        /// <summary>The line when a looped ship's past-end hold leaves the drone on the orbit the ship is drawn on.</summary>
        internal static string FormatKeptOnDrawnOrbitLine(int index, string recordingId, double playbackUT,
            string bodyName, bool coasts, bool followedToTheEnd)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "drone kept on the drawn orbit past the end of a looped piece: rec=#{0} id={1} playbackUT={2:F2} body={3} hold={4} followed={5}",
                index, recordingId ?? "(null)", playbackUT, bodyName ?? "(none)", coasts ? "coast" : "body-fixed",
                followedToTheEnd);
        }

        /// <summary>
        /// The ghost a far watch goes over to was unloaded because it is far from the camera, which waits at the
        /// piece that ended: it is never loaded by itself, so the hand-over loads it. A ghost that is only being
        /// built is waited for.
        /// </summary>
        internal static bool LoadsHandOverTarget(bool farWatchRunning, bool hasState, bool hasVisuals, bool beyondRange)
            => farWatchRunning && hasState && !hasVisuals && beyondRange;

        /// <summary>The line when a past-end hold put the drone above a ghost it never followed.</summary>
        internal static string FormatPastEndGhostPlacementLine(int index, string recordingId, string poseSource,
            string bodyName, double jumpM, double offsetM)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "past-end hold placed the drone at the ghost (not followed to its end) rec=#{0} id={1} source={2} body={3} jumpM={4:F1} offsetM={5:F0}",
                index, recordingId ?? "(null)", poseSource ?? "(none)", bodyName ?? "(none)", jumpM, offsetM);
        }

        /// <summary>The one line naming the drone's hold past the followed recording's end.</summary>
        internal static string FormatPastEndHoldLine(FarWatchEndSpawnHold hold, TerminalState? terminal,
            int index, string recordingId, double playbackUT, double endUT, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "follow past the recording end: drone hold={0} terminal={1} rec=#{2} id={3} playbackUT={4:F2} endUT={5:F2} body={6}",
                hold, terminal.HasValue ? terminal.Value.ToString() : "none", index,
                recordingId ?? "(null)", playbackUT, endUT, bodyName ?? "(none)");
        }

        /// <summary>
        /// A pending end spawn ends by a switch to the spawned vessel when one exists, else by the
        /// hand-back to the ship (a failed or held spawn, or no pid).
        /// </summary>
        internal static FarWatchEndSpawnStep DecideEndSpawnStep(bool pending, uint spawnedPid, bool vesselFound)
        {
            if (!pending)
                return FarWatchEndSpawnStep.NotPending;
            return spawnedPid != 0 && vesselFound ? FarWatchEndSpawnStep.SwitchToSpawned
                : FarWatchEndSpawnStep.HandBackNoVessel;
        }

        /// <summary>
        /// Why the switch from the drone to the end spawn's vessel is refused, or null: a Re-Fly
        /// session that may not fly it (design section 2.12 Rule 3), a merge dialog or a pending
        /// tree waiting for one, a dock merge in flight, or the active tree's restore running.
        /// </summary>
        internal static string DescribeEndSpawnSwitchBlock(bool reFlyRefused, string reFlyReason,
            bool mergeDialogPending, bool pendingTree, bool dockMergePending, bool restoringActiveTree)
        {
            if (reFlyRefused)
                return "refly-" + (string.IsNullOrEmpty(reFlyReason) ? "refused" : reFlyReason);
            if (mergeDialogPending)
                return "merge-dialog-pending";
            if (pendingTree)
                return "pending-tree";
            if (dockMergePending)
                return "pending-dock-merge";
            if (restoringActiveTree)
                return "restoring-active-tree";
            return null;
        }

        /// <summary>
        /// One HandoverBack frame toward the end spawn's vessel: gone or refused falls back at
        /// once, an unloaded vessel waits up to <paramref name="maxFrames"/>, a loaded one switches
        /// after <paramref name="settleFrames"/> loaded frames (the ship's hand-back numbers).
        /// </summary>
        internal static FarWatchEndSpawnSwitchStep DecideEndSpawnSwitchStep(bool targetAlive, bool targetLoaded,
            string blockReason, int loadedFrames, int framesWaited, int settleFrames, int maxFrames)
        {
            if (!targetAlive || blockReason != null)
                return FarWatchEndSpawnSwitchStep.FallBackToShip;
            if (!targetLoaded)
                return framesWaited > maxFrames ? FarWatchEndSpawnSwitchStep.FallBackToShip : FarWatchEndSpawnSwitchStep.Wait;
            return loadedFrames >= settleFrames ? FarWatchEndSpawnSwitchStep.Switch : FarWatchEndSpawnSwitchStep.Wait;
        }

        /// <summary>The log reason of a fallback from <see cref="DecideEndSpawnSwitchStep"/>.</summary>
        internal static string EndSpawnSwitchFallbackReason(bool targetAlive, bool targetLoaded, string blockReason)
        {
            if (!targetAlive)
                return "vessel-gone";
            if (blockReason != null)
                return blockReason;
            return targetLoaded ? "none" : "never-loaded";
        }

        /// <summary>
        /// The ship was lost with the drone still active (7.6, ruling V2): the camera moves to
        /// the ship's last place once, while the watch waits in Aborted for stock's screen.
        /// </summary>
        internal static bool ShouldPlaceCameraAtShipLastPlace(FarWatchState state, bool pending,
            bool droneActive, bool haveLastPlace)
        {
            return pending && state == FarWatchState.Aborted && droneActive && haveLastPlace;
        }

        /// <summary>
        /// The ids of alarms bound to the drone (12.1): stock's alarm types store the vessel's
        /// persistentId, and the drone dies with the watch, so each is deleted at teardown.
        /// </summary>
        internal static List<uint> SelectDroneAlarmIds(IList<KeyValuePair<uint, uint>> alarmIdToVesselPid, uint dronePid)
        {
            var ids = new List<uint>();
            if (alarmIdToVesselPid == null || dronePid == 0)
                return ids;
            for (int i = 0; i < alarmIdToVesselPid.Count; i++)
                if (alarmIdToVesselPid[i].Value == dronePid)
                    ids.Add(alarmIdToVesselPid[i].Key);
            return ids;
        }

        /// <summary>
        /// Whether teardown shows the staging stack again: only when the far watch hid it, and
        /// only when it was shown before (a stack stock or the player had hidden stays hidden).
        /// </summary>
        internal static bool ShouldRestoreStageStack(bool hiddenByFarWatch, bool visibleBefore)
        {
            return hiddenByFarWatch && visibleBefore;
        }

        internal static string FormatAttitudeSourceLine(FarWatchDroneAttitudeSource from, FarWatchDroneAttitudeSource to,
            int recordingIndex, long cycle)
        {
            return string.Format(ic, "drone attitude source {0} -> {1} rec=#{2} cycle={3}",
                from, to, recordingIndex, cycle);
        }

        internal static string FormatFollowSourceLine(FarWatchFollowSource from, FarWatchFollowSource to,
            int recordingIndex, long watchedCycle, long slotCycle)
        {
            return string.Format(ic, "follow source {0} -> {1} rec=#{2} watchedCycle={3} slotCycle={4}",
                from, to, recordingIndex, watchedCycle, slotCycle);
        }
    }
}
