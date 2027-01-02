using System.Collections.Generic;

namespace Parsek
{
    // The launches of a loop or route whose ships are aimed again at a moon on the way
    // (LaunchTimings.TryGetAimedLaunch), at the place their station has now (StationApproachCoast) or, from beside it,
    // at the ground they land on (WayDownCoast):
    // each has orbits of its own on the coasts there, as every window of a re-aimed transfer does. Flight and map ask here, so both draw the same ones.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The launch a copy of <paramref name="unit"/> flies at <paramref name="liveUT"/>:
        /// <paramref name="copyCycle"/>, or the primary's. False when that one is flown as recorded. Pure.
        /// </summary>
        internal static bool TryGetAimedLaunch(
            in LoopUnit unit, double liveUT, long copyCycle, out IAimedLaunch aim, out double offsetSeconds, out long cycle)
        {
            aim = null;
            offsetSeconds = double.NaN;
            cycle = copyCycle;
            if (!AimsEachLaunch(unit))
                return false;
            if (copyCycle == PrimaryCopyCycle && !TryComputeUnitLoopUT(unit, liveUT, out double _, out cycle))
                return false;
            if (unit.Launches.TryGetAimedLaunch(cycle, out MoonTurn moon, out MoonLaunch launch))
                aim = moon.Of(launch);
            IAimedLaunch atTheMoon = aim;
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (StationCoastLaunch(unit, plan, cycle, atTheMoon, out double offset) is IStationCoastLaunch toDock)
                {
                    aim = toDock.After(aim);
                    if (double.IsNaN(offsetSeconds))
                        offsetSeconds = offset;
                }
            if (atTheMoon != null)
                offsetSeconds = launch.OffsetSeconds;
            aim = unit.Launches.WithWaysDown(cycle, aim, ref offsetSeconds);
            return aim != null;
        }

        // The coasts of launch `cycle` to the dock of `plan`; null when it flies there as recorded.
        private static IStationCoastLaunch StationCoastLaunch(
            in LoopUnit unit, LoopStationApproachPlan plan, long cycle, IAimedLaunch atTheMoon, out double offsetSeconds)
        {
            offsetSeconds = double.NaN;
            IStationCoast toStation = plan.AsRecorded ? null : plan.Coast;
            if (toStation == null)
                return null;
            if (plan.ReadsItsOwnTurn)
                return unit.Launches.TryGetTurnAtLaterDock(
                        cycle, plan.LaterDock, plan.DockUT, toStation.BodyName, out offsetSeconds, out double turned, out double changedUntilUT)
                    ? toStation.ForLaunchAtLaterDock(offsetSeconds, turned, changedUntilUT, atTheMoon) : null;
            return unit.Launches.TryGetStationTurn(cycle, out offsetSeconds, out double turnedSeconds, out double leftover)
                ? toStation.ForLaunch(offsetSeconds, turnedSeconds, leftover, atTheMoon) : null;
        }

        /// <summary>Whether the aimed coasts of launch <paramref name="cycle"/> bring the ship to
        /// <paramref name="plan"/>'s station on time, so that its approach runs on the loop's own clock. Pure.</summary>
        internal static bool CoastArrivesOnTime(in LoopUnit unit, LoopStationApproachPlan plan, long cycle)
        {
            return plan.Coast != null && !plan.AsRecorded && StationCoastLaunch(
                unit, plan, cycle, unit.Launches.TryGetAimedLaunch(cycle, out MoonTurn moon, out MoonLaunch launch) ? moon.Of(launch) : null,
                out _)?.OnTime == true;
        }

        private static bool AimsACoast(in LoopUnit unit)
        {
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.Coast != null && !plan.AsRecorded)
                    return true;
            return false;
        }

        /// <summary>The orbits of <paramref name="rec"/> on the launch in the air, about the unturned planet:
        /// the recorded list itself where nothing is aimed again. Pure.</summary>
        internal static List<OrbitSegment> AimedOrRecordedSegments(in LoopUnit unit, Recording rec, double liveUT)
            => TryGetAimedLaunch(unit, liveUT, PrimaryCopyCycle, out IAimedLaunch aim, out double offsetSeconds, out _)
                && aim.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, offsetSeconds, out List<OrbitSegment> aimed, out _)
                    ? aimed : rec.OrbitSegments;

        /// <summary>
        /// Recording <paramref name="rec"/> as the map draws it for the launch in the air at
        /// <paramref name="liveUT"/>, or for the copy <paramref name="copyCycle"/>: with that launch's own burns
        /// and approach where they are not the recorded ones (<see cref="IAimedLaunch.DrawnRecording"/>), or
        /// itself, and its stretches beside a real station there (<see cref="BesideStationPaths"/>).
        /// <paramref name="headUT"/> is the recorded time a copy is drawn at. A view is made for each call and
        /// holds for that frame.
        /// </summary>
        internal static Recording DrawnRecording(
            LoopUnitSet units, int memberIndex, Recording rec, double liveUT, long copyCycle = PrimaryCopyCycle,
            double headUT = double.NaN)
        {
            if (rec == null || rec.ViewPathKey != 0 || units == null || !units.TryGetUnitForMember(memberIndex, out LoopUnit unit))
                return rec;
            Recording aimed = TryGetAimedLaunch(unit, liveUT, copyCycle, out IAimedLaunch aim, out double offsetSeconds, out _)
                ? aim.DrawnRecording(rec, offsetSeconds) : rec;
            aimed = PathChangeOf(units, memberIndex, liveUT, copyCycle)?.ViewOf(rec, aimed) ?? aimed;
            return units.BesideStations?.Drawn(units, memberIndex, unit, rec, aimed, liveUT, copyCycle, headUT) ?? aimed;
        }

        /// <summary>The orbits the launch of a copy begins its ways down on beside the recorded ones, for the recording
        /// <paramref name="rec"/> (<see cref="OrbitAcrossShortHole.LeftOnOf"/>); null for every other launch. Pure.</summary>
        internal static List<OrbitSegment> OrbitsLeftOnOf(LoopUnitSet units, int memberIndex, Recording rec, double liveUT, long copyCycle)
            => units != null && units.TryGetUnitForMember(memberIndex, out LoopUnit unit) && unit.Launches.AimsItsWaysDown
                && TryGetAimedLaunch(unit, liveUT, copyCycle, out IAimedLaunch aim, out double offsetSeconds, out _)
                ? OrbitAcrossShortHole.LeftOnOf(aim.AimedTrajectory(rec, offsetSeconds)) : null;

        /// <summary>The recording behind <paramref name="slotTrajectory"/> where the unit's launches are aimed one
        /// by one: what a reader may keep from launch to launch. Any other trajectory as it is. Pure.</summary>
        internal static IPlaybackTrajectory RecordedOfAimedLaunch(
            LoopUnitSet units, int memberIndex, IPlaybackTrajectory slotTrajectory)
            => units != null && units.TryGetUnitForMember(memberIndex, out LoopUnit unit) && AimsEachLaunch(unit)
                ? Parsek.Reaim.ReaimedTrajectory.UnwrapRecorded(slotTrajectory) : LaunchPathChange.Without(slotTrajectory);

        /// <summary>True when the unit's launches have orbits of their own: what is drawn is not measured
        /// against the recorded ones.</summary>
        internal static bool DrawsOwnOrbits(in LoopUnit unit)
            => unit.FliesAimedOrbits || AimsEachLaunch(unit);

        /// <summary>True when a launch of the unit may be aimed again (<see cref="TryGetAimedLaunch"/>).</summary>
        internal static bool AimsEachLaunch(in LoopUnit unit)
            => unit.Launches.AimsItsCoasts || unit.Launches.AimsItsWaysDown || AimsACoast(unit);

        internal static bool DrawsOwnOrbits(LoopUnitSet units, int memberIndex)
            => units != null && units.TryGetUnitForMember(memberIndex, out LoopUnit unit)
                && (DrawsOwnOrbits(unit) || units.BesideStations?.LeavesAStation(unit, memberIndex) == true || units.BesideStations?.GoesOver(memberIndex) == true
                    || units.BesideStations?.ArrivesAtAStation(unit, memberIndex) == true);

        /// <summary>
        /// Puts the aimed coasts of the launch in the air into <paramref name="trajectories"/>, for the
        /// members of <paramref name="unit"/> and whatever else of the flight is drawn on its clock.
        /// Returns how many changed.
        /// </summary>
        internal static int SubstituteAimedLaunch(
            in LoopUnit unit, double liveUT, IList<IPlaybackTrajectory> trajectories)
        {
            if (trajectories == null
                || !TryGetAimedLaunch(unit, liveUT, PrimaryCopyCycle, out IAimedLaunch aim, out double offsetSeconds, out _))
                return 0;
            int substituted = 0;
            for (int i = 0; i < trajectories.Count; i++)
            {
                IPlaybackTrajectory aimed = aim.AimedTrajectory(trajectories[i], offsetSeconds);
                if (ReferenceEquals(aimed, trajectories[i]))
                    continue;
                trajectories[i] = aimed;
                substituted++;
            }
            return substituted;
        }

        /// <summary>The trajectory of the copy <paramref name="copyCycle"/> of a slot that draws
        /// <paramref name="slotTrajectory"/>. Pure.</summary>
        internal static IPlaybackTrajectory AimedCopyTrajectory(
            in LoopUnit unit, IPlaybackTrajectory slotTrajectory, double liveUT, long copyCycle)
        {
            IPlaybackTrajectory recorded = Parsek.Reaim.ReaimedTrajectory.UnwrapRecorded(slotTrajectory);
            return TryGetAimedLaunch(unit, liveUT, copyCycle, out IAimedLaunch aim, out double offsetSeconds, out _)
                ? aim.AimedTrajectory(recorded, offsetSeconds) : recorded;
        }
    }
}
