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
            double leaveUT = CoastsUntil(request, shipIds, startUT, laps.EndUT);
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

        // Until when the ship only coasts on the orbit of its laps, which are recorded until lapsEndUT. Low over an airless
        // body a burn looks like a coast: there the end of the orbit is the end of the coast.
        private static double CoastsUntil(in LaunchPlanRequest request, HashSet<string> shipIds, double startUT, double lapsEndUT)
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
                    if (part.environment == SegmentEnvironment.ExoBallistic
                        || (part.environment == SegmentEnvironment.Approach && part.endUT <= lapsEndUT + OrbitBeginsWithinSeconds))
                        continue;
                    untilUT = Math.Min(untilUT, part.environment == SegmentEnvironment.Approach ? Math.Max(fromUT, lapsEndUT) : fromUT);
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
