using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // A loop that begins in a level orbit and lands comes down on the first pass over its landing place (owner ruling
    // 2026-12-23; rules file section 5): the whole laps it flew before that are left out. The loop simply begins that many
    // laps into the recording, so whatever it plays is as recorded: the place on the ground, the ships beside it, the clock.
    // Routes need no such rule: none starts free in orbit, and one from a station waits docked (StationToGround).
    internal static partial class MissionLoopUnitBuilder
    {
        // An orbit cut off where the recording begins is still flown from there.
        private const double OrbitBeginsWithinSeconds = 1.0;

        /// <summary>
        /// Where in its recording a loop that comes down on the first pass begins, a whole number of laps after
        /// the span of <paramref name="request"/> does; NaN with the reason when it plays every lap. Reads the
        /// recording alone. Pure apart from the log.
        /// </summary>
        private static double FirstPassLandingStartUT(in LaunchPlanRequest request, in UnitTiming timing, out string reason)
        {
            reason = null;
            if (timing.FliesEveryLap || !request.Settings.CountsFromItsAnchor)
                return double.NaN;
            ConstraintExtraction extraction = request.Extraction;
            if (request.Trip != null || request.ReadTrip?.StartFocus.IsSet == true || extraction.Support != Support.Supported
                || extraction.Constraints?.Count != 1 || extraction.Constraints[0].Kind != ConstraintKind.Rotation
                || extraction.Constraints[0].BodyName != extraction.LaunchBodyName)
                return double.NaN;

            double startUT = request.SpanStartUT;
            int owner = request.MemberIndices[0];
            List<OrbitSegment> line = GatherSelfLineSegments(
                request.Committed, request.MemberIndices, owner, out _, out HashSet<string> shipIds);
            // The laps flown from here on: a player may have left out some of them himself.
            line.RemoveAll(orbit => orbit.isPredicted || orbit.endUT <= startUT);
            if (line.Count > 0 && line[0].startUT < startUT)
            {
                OrbitSegment first = line[0];
                first.startUT = startUT;
                line[0] = first;
            }
            List<ReaimLoiterCompressor.LoiterRun> runs = ReaimLoiterCompressor.DetectRuns(line, request.Bodies.GravParameter);
            if (runs.Count == 0 || runs[0].BodyName != extraction.LaunchBodyName)
                return double.NaN;
            ReaimLoiterCompressor.LoiterRun laps = runs[0];
            double leaveUT = CoastsUntil(request, shipIds, startUT, laps.StartUT, laps.EndUT);
            if (!(laps.StartUT - startUT < laps.PeriodSeconds) || !(leaveUT > laps.StartUT))
                return double.NaN;
            if (!TryFindLanding(request, shipIds, laps.BodyName, leaveUT, out double landsUT))
                return double.NaN;
            if (runs.Count > 1 && runs[1].StartUT < landsUT)
                return Refuse(out reason, "it goes round in another orbit before it lands");
            foreach (OrbitSegment orbit in line)
                if (orbit.startUT < laps.EndUT && !LowOrbitWait.IsLevel(orbit))
                    return Refuse(out reason, "its orbit is tilted");

            // At most one lap is left: the first pass over the place is then the recorded one.
            double lastUT = LapsFreeUntil(request, owner, line, laps, leaveUT);
            double lapsLeftOut = Math.Min(
                Math.Ceiling((leaveUT - startUT) / laps.PeriodSeconds - 1.0 - 1e-9),
                Math.Floor((lastUT - startUT) / laps.PeriodSeconds));
            return lapsLeftOut >= 1.0 ? startUT + lapsLeftOut * laps.PeriodSeconds
                : Refuse(out reason, "every lap is needed");
        }

        private static double Refuse(out string reason, string why)
        {
            reason = why;
            return double.NaN;
        }

        // The loop kept on the clock it had before the hand-over.
        private delegate bool EarlierBuild(out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray);

        /// <summary>
        /// The hand-over of a loop whose flight lasts longer than the time between two launches, so that several of its ships
        /// are under way at <paramref name="fromUT"/>: each of them flies on, and none launches on the old laps again.
        ///
        /// <para>Both clocks wait for the same turn of the ground, so a ship of <paramref name="earlier"/> that has the laps
        /// left out behind it IS a ship of today's clock, launched those laps after it. The earlier clock therefore runs until
        /// the last ship that launched on it has come that far, and today's takes all of them over by their numbers. Where the
        /// laps last longer than the time to the next launch, the earlier clock leaves out more and more of them on the way
        /// (<see cref="GhostPlaybackLogic.LoopUnit.BeginningLater"/>), always behind its last ship.</para>
        ///
        /// <para>Where the two clocks do not fit like that the loop keeps the earlier one until it is switched on again: a
        /// ship is never dropped.</para>
        /// </summary>
        private static bool TryFinishSeveralRuns(
            Mission mission, UnitBuild Build, EarlierBuild TryKeepEarlier, in GhostPlaybackLogic.LoopUnit earlier, double fromUT,
            ref GhostPlaybackLogic.LoopUnit unit, ref int[] memberArray)
        {
            double step = earlier.OverlapCadenceSeconds, laps = unit.LapsLeftOutSeconds;
            double lastLaunchUT = earlier.PhaseAnchorUT + Math.Floor((fromUT - earlier.PhaseAnchorUT) / step) * step;
            double stepsPerStep = step / GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit);
            bool fits = GhostPlaybackLogic.UnitHasUniformCycles(earlier) && GhostPlaybackLogic.UnitHasUniformCycles(unit)
                && stepsPerStep > 0.5 && Math.Abs(stepsPerStep - Math.Round(stepsPerStep)) < 1e-6;
            // Just past the pass itself, which is not one more launch.
            double untilUT = Math.Max(fromUT, lastLaunchUT + laps + SameLaunchSeconds);
            if (fits)
            {
                GhostPlaybackLogic.LoopUnit flying = earlier;
                double begunSeconds = 0.0;
                while (laps > begunSeconds + 0.95 * step)
                {
                    begunSeconds += 0.9 * step;
                    double pastUT = lastLaunchUT + begunSeconds + 0.05 * step;
                    flying = earlier.BeginningLater(
                        begunSeconds, new GhostPlaybackLogic.EarlierLoopRun(flying, pastUT, pastUT, keepsItsShips: true));
                }
                double firstUT = earlier.PhaseAnchorUT + laps;
                fits = Build(
                        UnitTiming.From(firstUT - SameClockSeconds, new GhostPlaybackLogic.EarlierLoopRun(
                            flying, untilUT, untilUT, keepsItsShips: Math.Round(stepsPerStep) == 1.0)),
                        out unit, out memberArray)
                    && Math.Abs(unit.PhaseAnchorUT - firstUT) <= SameLaunchSeconds;
            }
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' timing hand-over from={fromUT.ToString("F1", ic)} " +
                    (fits ? "finishes=runs-under-way" : "finishes=never (the clocks do not fit, it keeps the earlier one)") +
                    $" lastEarlierLaunch={lastLaunchUT.ToString("F1", ic)} until={untilUT.ToString("F1", ic)} " +
                    $"laps={laps.ToString("F1", ic)}s earlierStep={step.ToString("F1", ic)}s " +
                    $"earlierAnchor={earlier.PhaseAnchorUT.ToString("F1", ic)}");
            }
            return fits || TryKeepEarlier(out unit, out memberArray);
        }

        // Until when the ship only coasts on the orbit of its laps, which are recorded from lapsStartUT until lapsEndUT. Low
        // over an airless body a burn looks like a coast, and so does a climb to that orbit: there the orbit is all of the coast.
        private static double CoastsUntil(
            in LaunchPlanRequest request, HashSet<string> shipIds, double startUT, double lapsStartUT, double lapsEndUT)
        {
            double untilUT = double.PositiveInfinity, readUntilUT = double.NegativeInfinity;
            foreach (int m in request.MemberIndices)
            {
                Recording rec = request.Committed[m];
                if (rec?.TrackSections == null || !shipIds.Contains(rec.RecordingId ?? ""))
                    continue;
                GhostPlaybackLogic.LoopUnit.MemberWindow window = request.MemberWindowByIndex[m];
                foreach (TrackSection part in rec.TrackSections)
                {
                    if (part.endUT <= Math.Max(startUT, window.StartUT) || part.startUT >= window.EndUT)
                        continue;
                    double fromUT = Math.Max(part.startUT, startUT);
                    readUntilUT = Math.Max(readUntilUT, part.endUT);
                    bool low = part.environment == SegmentEnvironment.Approach && fromUT >= lapsStartUT - OrbitBeginsWithinSeconds;
                    if (part.environment == SegmentEnvironment.ExoBallistic || (low && part.endUT <= lapsEndUT + OrbitBeginsWithinSeconds))
                        continue;
                    untilUT = Math.Min(untilUT, low ? Math.Max(fromUT, lapsEndUT) : fromUT);
                }
            }
            return Math.Min(untilUT, readUntilUT);
        }

        // When a drawn piece of the ship first comes to the ground of the body it went round.
        private static bool TryFindLanding(
            in LaunchPlanRequest request, HashSet<string> shipIds, string body, double afterUT, out double landsUT)
        {
            landsUT = double.PositiveInfinity;
            foreach (int m in request.MemberIndices)
                if (request.Committed[m] != null && shipIds.Contains(request.Committed[m].RecordingId ?? "")
                    && TryFindContact(
                        request.Committed[m], request.MemberWindowByIndex[m], new PhasingKnobInput { BodyName = body },
                        afterUT, body, out double contactUT, out _))
                    landsUT = Math.Min(landsUT, contactUT);
            return landsUT < double.PositiveInfinity;
        }

        // How far into the laps the loop may begin: nothing parts, meets or gets out before it, and no other ship of the
        // mission does anything then that would no longer be seen (LapsBesideOtherShips).
        private static double LapsFreeUntil(
            in LaunchPlanRequest request, int owner, List<OrbitSegment> line, in ReaimLoiterCompressor.LoiterRun laps, double leaveUT)
        {
            double untilUT = leaveUT;
            foreach (BranchPoint bp in request.Tree.BranchPoints)
                if (bp != null && bp.UT > request.SpanStartUT + OrbitBeginsWithinSeconds && bp.UT < untilUT)
                    untilUT = bp.UT;
            LapsBesideOtherShips beside = ShipsBeside(request, owner);
            if (beside == null)
                return untilUT;
            List<ReaimLoiterCompressor.LoiterRun> free = beside.FreeParts(
                new List<ReaimLoiterCompressor.LoiterRun> { laps }, line);
            return free.Count > 0 && free[0].StartUT <= laps.StartUT + OrbitBeginsWithinSeconds
                ? Math.Min(untilUT, free[0].EndUT) : double.NegativeInfinity;
        }

        private static void LogFirstPassLanding(Mission mission, double spanStartUT, double startUT, string reason)
        {
            if (SuppressLogging || (double.IsNaN(startUT) && reason == null))
                return;
            var ic = CultureInfo.InvariantCulture;
            if (double.IsNaN(startUT))
                ParsekLog.VerboseRateLimited("Mission", "first-pass-landing|" + mission.Id + "|" + reason,
                    $"MissionLoopUnit: mission='{mission.Name}' begins in orbit and flies every lap again: {reason}", 60.0);
            else
                ParsekLog.Info("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' lands on the first pass: begins " +
                    $"{(startUT - spanStartUT).ToString("F1", ic)}s of whole laps later, at {startUT.ToString("F1", ic)}");
        }
    }
}
