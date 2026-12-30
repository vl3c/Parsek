using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The other ships of a turned landing (todos REAIM-LANDING-CONTROLLED-CHILD-TURN and
    /// REAIM-LANDING-ARRIVAL-TURN): a lander that leaves its mother ship in orbit, a probe or relay let go at
    /// the target, a kerbal outside, a later row of the ship itself that the line rule cannot follow. The clock
    /// waits the window's turn, so whatever is recorded over the ground needs nothing, and every orbit round the
    /// target has to turn by the same angle as the ship's. The per-window substitution of the later pieces does
    /// that for any recording of the unit (<see cref="LaterPieceSet"/>), as the launch pieces already do at the
    /// other end, on the map and in flight. This file says which recordings it can carry. Stored data only, pure.
    ///
    /// <para>A ship that stays in orbit at the target may have company there too, or fly on in a later recording. No
    /// clock waits for it, so what those recorded over the ground takes the window's turn as the ship's own samples
    /// do (<c>LoopTurnBack.LaunchTurn</c>), and their orbits turn like the ship's.</para>
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        internal const string CompanionLoopAnchor = "loop-anchor";
        /// <summary>It came to the target by itself (it left the ship before the arrival), so its way in is
        /// its own recorded one, which no window aims.</summary>
        internal const string CompanionReleasedBeforeArrival = "released-before-arrival";
        internal const string CompanionMoon = "moon";
        internal const string CompanionLeavesTarget = "leaves-target";
        internal const string CompanionRelativeAnchor = "relative-anchor";
        internal const string CompanionCoastHole = "coast-hole";
        /// <summary>Recorded over the ground before a cut of the parking orbit ends, on a clock that does not
        /// take the cut back for it (<see cref="LandingEligibilityInputs.CutIsTakenBackFor"/>).</summary>
        internal const string CompanionBeforeLoiterCut = "before-loiter-cut";
        internal const string CompanionOnTheGround = "on-the-ground";
        internal const string CompanionUnlinked = "unlinked";

        /// <summary>
        /// Why an arrival that stays in orbit cannot carry <paramref name="r"/>, another recording of the unit with data
        /// at the target; null when it turns with the ship. <paramref name="ridesTheClock"/>: it is no member, so it has to
        /// ride the clock of one. Pure.
        /// </summary>
        private static string ClassifyOrbitCompanion(Recording r, in EligibilityInputs i, bool ridesTheClock)
        {
            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            Func<string, string> refOf = i.ReferenceBodyOf;
            if (r.LoopAnchorVesselId != 0)
                return CompanionLoopAnchor;
            if (ridesTheClock && !RidesUnitClock(r, i.MemberIndices))
                return CompanionUnlinked;
            if (AnyBodyAfter(r, arr, b => IsMoonOf(b, target, refOf)))
                return CompanionMoon;
            double first = FirstDataUT(r);
            if (double.IsNaN(first) || first <= arr + RiderReleaseAfterArrivalSlackSeconds)
                return CompanionReleasedBeforeArrival;
            if (AnyBodyAfter(r, arr, b => !string.IsNullOrEmpty(b) && !InDestinationSystem(b, target, refOf),
                    untilUT: LeavesUnseenFrom(r, i.StagesMayLeaveFromUT)))
                return CompanionLeavesTarget;
            if (i.IsTiedToTheGround == null || i.IsTiedToTheGround(r))
                return CompanionOnTheGround;
            // Without its own samples over the ground it is drawn against another ship's recorded path.
            if (!RelativeSectionsAreBodyFixed(r, arr, null, null, false))
                return CompanionRelativeAnchor;
            return HasUnrecordedCoastAfter(r, target, arr, refOf) ? CompanionCoastHole : null;
        }

        // The playback retires a stage beyond its last orbit only when it is recorded against a parent.
        private static double LeavesUnseenFrom(Recording r, double? stagesMayLeaveFromUT)
            => r.IsDebris && r.ParentAnchorRecordingId != null && stagesMayLeaveFromUT.HasValue
                ? stagesMayLeaveFromUT.Value : double.PositiveInfinity;

        /// <summary>
        /// Whether a turned landing can carry <paramref name="r"/>, a member of the unit other than the transfer
        /// member: null when it can, else the first failing reason. <paramref name="turned"/>: it holds orbits
        /// (or anything drawn against another ship) at the target, so it has to be turned with the ship; false
        /// for one recorded over the ground alone, which the planet carries. Pure.
        /// </summary>
        internal static string ClassifyLandingCompanion(Recording r, in LandingEligibilityInputs i, out bool turned)
        {
            turned = false;
            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            Func<string, string> refOf = i.ReferenceBodyOf;
            if (r == null || !HoldsDestinationDataAfter(r, target, arr, refOf)
                && !HoldsInertialDataAfter(r, target, arr, refOf))
                return null;
            if (r.LoopAnchorVesselId != 0)
                return CompanionLoopAnchor;
            ICollection<string> arrivalMoons = i.ArrivalMoons;
            if (AnyBodyAfter(r, arr, b => IsMoonOf(b, target, refOf) && (arrivalMoons == null || !arrivalMoons.Contains(b))))
                return CompanionMoon;
            if (StartsBeforeDestinationCutEnds(FirstDataUT(r), arr, i.LoiterCutEndUTs)
                && HasSamplesBefore(r, LastCutEndAfter(i.LoiterCutEndUTs, arr))
                && (i.CutIsTakenBackFor == null || !i.CutIsTakenBackFor(r)))
                return CompanionBeforeLoiterCut;
            if (!HoldsInertialDataAfter(r, target, arr, refOf))
                return null;
            double first = FirstDataUT(r);
            if (double.IsNaN(first) || first <= arr + RiderReleaseAfterArrivalSlackSeconds)
                return CompanionReleasedBeforeArrival;
            if (AnyBodyAfter(r, arr, b => !string.IsNullOrEmpty(b) && !InDestinationSystem(b, target, refOf),
                    untilUT: LeavesUnseenFrom(r, i.StagesMayLeaveFromUT)))
                return CompanionLeavesTarget;
            if (!RelativeSectionsAreBodyFixed(r, arr, i.Members, i.LoopRiders, i.FollowsAnchorsThroughSplits, i.IsBesideItsStation))
                return CompanionRelativeAnchor;
            if (HasUnrecordedCoastAfter(r, target, arr, refOf))
                return CompanionCoastHole;
            turned = true;
            return null;
        }

        /// <summary>
        /// <paramref name="orbits"/> of a dropped stage without the predicted ones at the end that lie outside
        /// <paramref name="bodies"/>, the space a landing turns: they are the recorded ones round the Sun, and the stage would
        /// jump there from the turned way out. The same list where it does not leave. Pure.
        /// </summary>
        internal static List<OrbitSegment> EndsWhereItLeaves(List<OrbitSegment> orbits, TurnedBodies bodies)
        {
            int keep = orbits?.Count ?? 0;
            while (keep > 0 && orbits[keep - 1].isPredicted && !bodies.Covers(orbits[keep - 1].bodyName))
                keep--;
            return keep == (orbits?.Count ?? 0) ? orbits : orbits.GetRange(0, keep);
        }

        /// <summary>
        /// <paramref name="surface"/> with every Relative section its body-fixed frames cover handed out as the
        /// Absolute one those frames make, and the flat points of it likewise. A Relative section is drawn
        /// against its anchor's own recorded orbit, which does not turn, while the clock's wait stands the
        /// body-fixed samples where the turned ships are: a lander beside its ship just before it docks would
        /// be drawn on the ship's old orbit. A section <paramref name="isBesideALiveStation"/> says yes to stays as it is:
        /// the ship is drawn beside the real station there. Pure; the recording's own lists are left as they are.
        /// </summary>
        internal static void ReadRelativeOverTheGround(
            ref TurnedPieceSurface surface, List<TrackSection> recordedSections, List<TrajectoryPoint> recordedPoints,
            Func<TrackSection, bool> isBesideALiveStation = null)
        {
            List<TrackSection> from = surface.Sections ?? recordedSections;
            List<TrackSection> read = null;
            for (int t = 0; from != null && t < from.Count; t++)
            {
                TrackSection sec = from[t];
                if (sec.referenceFrame != ReferenceFrame.Relative || !BodyFixedFramesCoverSection(sec)
                    || isBesideALiveStation?.Invoke(sec) == true)
                    continue;
                if (read == null)
                    read = new List<TrackSection>(from);
                sec.referenceFrame = ReferenceFrame.Absolute;
                sec.frames = sec.bodyFixedFrames;
                sec.bodyFixedFrames = null;
                sec.anchorRecordingId = null;
                sec.anchorVesselId = 0;
                read[t] = sec;
            }
            if (read == null)
                return;
            List<TrajectoryPoint> flat = surface.Points ?? recordedPoints;
            if (flat != null)
            {
                var points = new List<TrajectoryPoint>(flat.Count);
                for (int p = 0; p < flat.Count; p++)
                {
                    FlatPointFrame frame = FlatPointFrameDispatch.Classify(from, flat[p], out TrajectoryPoint fixedPoint, out int s);
                    if (frame == FlatPointFrame.BodyFixed || read[s].referenceFrame == ReferenceFrame.Relative)
                        points.Add(flat[p]);
                    else if (frame == FlatPointFrame.RelativeWithShadow)
                        points.Add(fixedPoint);
                    // else: an offset with no sample over the ground at its time. The section's own samples cover it.
                }
                surface.Points = points;
            }
            surface.Sections = read;
        }

        // A sample drawn over the ground (a point, a section's own or body-fixed frame) before ut.
        private static bool HasSamplesBefore(Recording r, double ut)
        {
            if (r.Points != null && r.Points.Count > 0 && r.Points[0].ut < ut)
                return true;
            for (int t = 0; r.TrackSections != null && t < r.TrackSections.Count; t++)
            {
                TrackSection sec = r.TrackSections[t];
                if ((sec.frames != null && sec.frames.Count > 0 && sec.frames[0].ut < ut)
                    || (sec.bodyFixedFrames != null && sec.bodyFixedFrames.Count > 0 && sec.bodyFixedFrames[0].ut < ut))
                    return true;
            }
            return false;
        }

        private static double LastCutEndAfter(IReadOnlyList<double> cutEndUTs, double ut)
        {
            double last = double.NegativeInfinity;
            for (int c = 0; cutEndUTs != null && c < cutEndUTs.Count; c++)
                if (cutEndUTs[c] > ut)
                    last = Math.Max(last, cutEndUTs[c]);
            return last;
        }

        /// <summary>
        /// True when the unit has something to line up with the ground of the target: the ship ends on it, lands
        /// and lifts off again, brakes in the air and stays in orbit, or stays in orbit while another ship of the
        /// unit comes down. <paramref name="noCutAfterUT"/>: the turn is right only if no loiter cut ends after it
        /// (infinity: the cuts are asked about per recording, or have the ship's own rule). Pure.
        /// </summary>
        private static bool SomethingComesDown(
            in LandingEligibilityInputs i, IReadOnlyList<Recording> pieces, out double noCutAfterUT)
        {
            Recording tm = i.TransferMember;
            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            noCutAfterUT = double.PositiveInfinity;
            if (LineEndsOnTargetSurface(tm, pieces, target))
                return true;
            if (i.TurnsCompanions && LineLiftsOffAgain(tm, pieces, target, arr, out double groundUT))
            {
                noCutAfterUT = groundUT;
                return true;
            }
            if (i.TurnsCompanions && AnotherShipComesDown(tm, pieces, i.Members, target, arr))
                return true;
            noCutAfterUT = arr;
            return LineEndsInOrbitAfterAirPass(tm, pieces, target, arr, out _);
        }

        /// <summary>True when a member that is not part of the ship's own line flies through the air of
        /// <paramref name="target"/>, low over it or on its ground after <paramref name="arrivalUT"/>: the
        /// rotation hold serves that part, and the ship itself may stay in orbit. Pure.</summary>
        internal static bool AnotherShipComesDown(Recording tm, IReadOnlyList<Recording> line,
            IReadOnlyList<Recording> members, string target, double arrivalUT)
        {
            for (int m = 0; members != null && m < members.Count; m++)
            {
                Recording r = members[m];
                if (r == null || ReferenceEquals(r, tm) || ListHolds(line, r))
                    continue;
                if (!double.IsNaN(FirstPartOverTheGround(r, target, arrivalUT, false)))
                    return true;
            }
            return false;
        }

        /// <summary>The start of the first section of <paramref name="r"/> over the ground of
        /// <paramref name="target"/> that ends after <paramref name="arrivalUT"/> (in the air, low over it or on
        /// it; with <paramref name="standsOnly"/> on it alone), NaN when there is none. Pure.</summary>
        internal static double FirstPartOverTheGround(Recording r, string target, double arrivalUT, bool standsOnly)
        {
            double first = double.NaN;
            for (int t = 0; r?.TrackSections != null && t < r.TrackSections.Count; t++)
            {
                TrackSection sec = r.TrackSections[t];
                bool stands = sec.environment == SegmentEnvironment.SurfaceMobile
                    || sec.environment == SegmentEnvironment.SurfaceStationary;
                bool low = sec.environment == SegmentEnvironment.Atmospheric
                    || sec.environment == SegmentEnvironment.Approach;
                if (sec.endUT > arrivalUT && (stands || (low && !standsOnly)) && IsRecordedOver(sec, target)
                    && !(first <= sec.startUT))
                    first = sec.startUT;
            }
            return first;
        }

        /// <summary>True when the ship's line stands on the ground of <paramref name="target"/> and ends in orbit
        /// there: it landed and lifted off again. <paramref name="groundUT"/>: its first moment on the ground.
        /// The clock's wait stands the planet right for the whole stay as long as no time is cut after that
        /// moment. Pure.</summary>
        internal static bool LineLiftsOffAgain(Recording tm, IReadOnlyList<Recording> pieces,
            string target, double arrivalUT, out double groundUT)
        {
            groundUT = double.NaN;
            int count = 1 + (pieces?.Count ?? 0);
            for (int k = 0; k < count; k++)
            {
                double ut = FirstPartOverTheGround(LineRecording(tm, pieces, k), target, arrivalUT, true);
                if (!(groundUT <= ut) && !double.IsNaN(ut))
                    groundUT = ut;
            }
            if (double.IsNaN(groundUT))
                return false;
            Recording last = LastOfLine(tm, pieces);
            return TerminalOrbitIsFlown(last)
                && string.Equals(FlownEndBodyOf(last), target, StringComparison.Ordinal);
        }
    }
}
