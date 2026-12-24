using System.Collections.Generic;

namespace Parsek
{
    // The launches of a loop or route whose ships are aimed again at a moon on the way
    // (MissionRelaunchSchedule.TryGetAimedLaunch): each has orbits of its own on the coasts there, as every
    // window of a re-aimed transfer does. Flight and map ask here, so both draw the same ones.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The launch a copy of <paramref name="unit"/> flies at <paramref name="liveUT"/>:
        /// <paramref name="copyCycle"/>, or the primary's. False when that one is flown as recorded. Pure.
        /// </summary>
        internal static bool TryGetAimedLaunch(
            in LoopUnit unit, double liveUT, long copyCycle, out MoonTurn moon, out double offsetSeconds, out long cycle)
        {
            moon = null;
            offsetSeconds = double.NaN;
            cycle = copyCycle;
            if (unit.RelaunchSchedule == null || !unit.RelaunchSchedule.AimsItsCoasts)
                return false;
            if (copyCycle == PrimaryCopyCycle && !TryComputeUnitLoopUT(unit, liveUT, out double _, out cycle))
                return false;
            return unit.RelaunchSchedule.TryGetAimedLaunch(cycle, out moon, out offsetSeconds);
        }

        /// <summary>The orbits of <paramref name="rec"/> on the launch in the air, about the unturned planet:
        /// the recorded list itself where nothing is aimed again. Pure.</summary>
        internal static List<OrbitSegment> AimedOrRecordedSegments(in LoopUnit unit, Recording rec, double liveUT)
            => TryGetAimedLaunch(unit, liveUT, PrimaryCopyCycle, out MoonTurn moon, out double offsetSeconds, out _)
                && moon.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, offsetSeconds, out List<OrbitSegment> aimed, out _)
                    ? aimed : rec.OrbitSegments;

        /// <summary>True when the unit's launches have orbits of their own: what is drawn is not measured
        /// against the recorded ones.</summary>
        internal static bool DrawsOwnOrbits(in LoopUnit unit)
            => unit.IsReaim || (unit.RelaunchSchedule != null && unit.RelaunchSchedule.AimsItsCoasts);

        /// <summary>True when the member's launches are aimed at a moon on the way. Pure.</summary>
        internal static bool AimsItsCoasts(LoopUnitSet units, int memberIndex)
            => units != null && units.TryGetUnitForMember(memberIndex, out LoopUnit unit)
                && !unit.IsReaim && DrawsOwnOrbits(unit);

        /// <summary>
        /// Puts the aimed coasts of the launch in the air into <paramref name="trajectories"/>, for the
        /// members of <paramref name="unit"/> and whatever else of the flight is drawn on its clock.
        /// Returns how many changed.
        /// </summary>
        internal static int SubstituteAimedLaunch(
            in LoopUnit unit, double liveUT, IList<IPlaybackTrajectory> trajectories)
        {
            if (trajectories == null
                || !TryGetAimedLaunch(unit, liveUT, PrimaryCopyCycle, out MoonTurn moon, out double offsetSeconds, out _))
                return 0;
            int substituted = 0;
            for (int i = 0; i < trajectories.Count; i++)
            {
                IPlaybackTrajectory aimed = moon.AimedTrajectory(trajectories[i], offsetSeconds);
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
            return TryGetAimedLaunch(unit, liveUT, copyCycle, out MoonTurn moon, out double offsetSeconds, out _)
                ? moon.AimedTrajectory(recorded, offsetSeconds) : recorded;
        }
    }
}
