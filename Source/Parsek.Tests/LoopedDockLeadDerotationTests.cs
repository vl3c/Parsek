using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using L = Parsek.Tests.LoopedDockFlightFixTests;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The LSD-1 flight's lead stretch drifting to about 1064 km from the live station and the
    /// hand-over then jumping about 1065 km onto it (todo LOOPED-DOCK-LIVE-STATION, the seam
    /// jump follow-up). The carrier's foreign-anchored Relative sections (14 to 17 of
    /// be48cb1e) were drawn in that flight's lead (the plan then met at piece 17) from their
    /// body-fixed frames through the engine's body-fixed-primary route, and are now the
    /// hand-over's base pose (the plan meets at piece 14); under the phasing knob's loiter extension those samples are
    /// replayed d * T_park (5747.62 s) after the rotation-aligned instant, so they must be
    /// derotated by the knob's shift, as the Absolute points and the hand-over already are.
    /// The cell walks the real fixture's cycle and places the carrier where each surface draws
    /// it (conics inertially at the drawn UT; body-fixed samples at the drawn UT's longitude
    /// less the frame's shift), against the live station's own orbit at the live UT.
    /// </summary>
    [Collection("Sequential")]
    public class LoopedDockLeadDerotationTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        private const string Lsd1Tree = "55111233ca554938af70def7a82db7a5";
        private const uint PiecePid = 3221171894u;

        public LoopedDockLeadDerotationTests(ITestOutputHelper output)
        {
            this.output = output;
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            // These cells are about the launch windows and the laps the phasing knob adds, which a
            // launch from the ground that turns onto the station's pass has no use for.
            StationLadder.GroundLaunchesTurnForTesting = false;
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            StationLadder.GroundLaunchesTurnForTesting = null;
            StationLaunchCommitment.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private static readonly BodyRotation Kerbin = StationMeetingPointTests.Kerbin;

        private static GhostPlaybackLogic.LoopUnit BuildUnit(L.LoadedFixture f)
        {
            var mission = new Mission("fx", Lsd1Tree, "BDock Loop")
            {
                LoopPlayback = true,
                LoopTimeUnit = LoopTimeUnit.Auto,
                LoopAnchorUT = f.SaveUT,
            };
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.Equal(1, set.Count);
            foreach (var kv in set.UnitsByOwner)
                return kv.Value;
            return default(GhostPlaybackLogic.LoopUnit);
        }

        private static GhostPlaybackLogic.SpanLoopFrame Clock(in GhostPlaybackLogic.LoopUnit unit, double ut)
            => GhostPlaybackLogic.ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts, unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT,
                unit.ArrivalAlignPeriodSeconds, unit.LaunchBodyRotationPeriodSeconds, unit.LaunchHoldEngaged,
                unit.RecordedSoiExitUT, unit.ArrivalJointSecondaryPeriodSeconds,
                unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods);

        private static Vector3d BodyFixed(double lat, double lon, double alt)
            => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(lat, lon, alt, Kerbin.Radius);

        // A stored-frame (inertial) position as body-fixed Cartesian at the live instant.
        internal static bool InertialToBodyFixedAt(Vector3d rel, double liveUT, out Vector3d bf)
        {
            bf = Vector3d.zero;
            if (!TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    rel, Kerbin, liveUT, out double lat, out double lon, out double alt))
                return false;
            bf = BodyFixed(lat, lon, alt);
            return true;
        }

        // A body-fixed sample list interpolated at `ut` (the positioner lerps the two bracket
        // samples' world positions), each sample's longitude shifted by `shiftSeconds` as
        // TrajectoryMath.FrameTransform.ShiftLongitudeDegrees does (lon - shift * 360 / T_rot).
        internal static bool SampleBodyFixed(List<TrajectoryPoint> frames, double ut, double shiftSeconds,
            double clampSeconds, out Vector3d bf)
        {
            bf = Vector3d.zero;
            if (frames == null || frames.Count < 2
                || ut < frames[0].ut - clampSeconds || ut > frames[frames.Count - 1].ut + clampSeconds)
                return false;
            ut = Math.Max(frames[0].ut, Math.Min(frames[frames.Count - 1].ut, ut));
            int i = 0;
            while (i < frames.Count - 2 && frames[i + 1].ut < ut)
                i++;
            TrajectoryPoint a = frames[i], b = frames[i + 1];
            double t = b.ut > a.ut ? (ut - a.ut) / (b.ut - a.ut) : 0.0;
            double turn = shiftSeconds * 360.0 / Kerbin.RotationPeriod;
            Vector3d pa = BodyFixed(a.latitude, a.longitude - turn, a.altitude);
            Vector3d pb = BodyFixed(b.latitude, b.longitude - turn, b.altitude);
            bf = pa + (pb - pa) * t;
            return true;
        }

        private enum Surface { None, Conic, AbsolutePoints, ForeignBodyFixed }

        // Where the flight engine draws the carrier at drawn UT `positionUT` and live UT `liveUT`,
        // body-fixed at the live instant. `foreignShift` is the shift the body-fixed-primary
        // route of a foreign-anchored section applies, `absoluteShift` the one an Absolute
        // section's points apply (both the engine's stamped frame shift in production).
        private static Surface Drawn(Recording carrier, double positionUT, double liveUT,
            double absoluteShift, double foreignShift, double turnSeconds, out Vector3d bf)
        {
            bf = Vector3d.zero;
            int idx = TrajectoryMath.FindTrackSectionForUT(carrier.TrackSections, positionUT);
            if (idx < 0)
                return Surface.None;
            TrackSection s = carrier.TrackSections[idx];
            switch (s.referenceFrame)
            {
                case ReferenceFrame.OrbitalCheckpoint:
                {
                    if (s.checkpoints == null || s.checkpoints.Count == 0)
                        return Surface.None;
                    OrbitSegment seg = s.checkpoints.FirstOrDefault(
                        c => positionUT >= c.startUT && positionUT <= c.endUT);
                    if (seg.bodyName == null)
                        seg = s.checkpoints[0];
                    if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, Kerbin.GravParameter, out TwoBodyOrbit o))
                        return Surface.None;
                    return InertialToBodyFixedAt(StationOverheadTests.TurnedBy(o.GetPositionAtUT(positionUT), turnSeconds), liveUT, out bf)
                        ? Surface.Conic : Surface.None;
                }
                case ReferenceFrame.Absolute:
                    // An Absolute section's boundary can fall a sample interval past its own
                    // points; the positioner bridges it from the neighbour (clamped within 1 s).
                    return SampleBodyFixed(s.frames, positionUT, absoluteShift, 1.0, out bf)
                        ? Surface.AbsolutePoints : Surface.None;
                case ReferenceFrame.Relative:
                {
                    Assert.True(ForeignAnchorSection.IsForeignAnchored(s, carrier.LoopAnchorVesselId));
                    // The engine's foreign-anchored route: the section whose shadow covers the UT.
                    int drawn = GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex(carrier, idx, positionUT);
                    return SampleBodyFixed(carrier.TrackSections[drawn].bodyFixedFrames, positionUT, foreignShift,
                            0.0, out bf)
                        ? Surface.ForeignBodyFixed : Surface.None;
                }
                default:
                    return Surface.None;
            }
        }

        private struct LeadWalk
        {
            internal double LeadStartDistance;
            internal double LeadEndDistance;
            internal double MaxLateLeadDistance;
            internal double MaxSeamJump;
            internal double SeamJumpAtHandOver;
            internal double HandOverStartDistance;
            internal int ForeignFrames;
            internal int Frames;
            internal double ForeignShiftSeconds;
            internal double MaxHandOverShadowDistance;
            internal int HandOverFrames;
        }

        // Walks the lead and the hand-over in `step` second frames (the 10x warp's frame step
        // is about 0.2 s of game time), reads the seam witness the engine keeps
        // (LoopStationAnchor.ExtrapolationJumpMeters over the last two samples) at the lead's
        // end, and through the hand-over the distance of the foreign sections' body-fixed shadow
        // (the pose the blend starts from, and the recorded track the engine's body-fixed-primary
        // route draws wherever the approach does not hold) from the live station.
        // `derotateForeign` selects whether that shadow is drawn with the stamped frame shift.
        private LeadWalk Walk(L.LoadedFixture f, in GhostPlaybackLogic.LoopUnit unit, Recording carrier,
            TwoBodyOrbit station, double launch, bool derotateForeign, double step)
        {
            LoopStationApproachPlan plan = unit.StationApproach;
            // A turned launch adds no lap, and its recorded orbits turn with the ground.
            bool turned = (unit.RelaunchSchedule.PathTurn != null);
            Assert.Equal(!turned, unit.RelaunchSchedule.TryGetLaunchTiming(0, out LaunchTimingEntry timing));
            double ext = turned ? 0.0 : GhostPlaybackLogic.TotalInsertLength(timing.Inserts);
            double turnSeconds = turned ? launch - unit.SpanStartUT : 0.0;
            double spanStart = unit.SpanStartUT;
            double Rel(double recorded) => recorded - spanStart + ext;
            double from = Rel(plan.RampStartUT) - 2.0;
            double to = Rel(plan.HandOverEndUT) + 2.0;

            var w = new LeadWalk
            {
                LeadStartDistance = double.NaN,
                LeadEndDistance = double.NaN,
                SeamJumpAtHandOver = double.NaN,
                HandOverStartDistance = double.NaN,
                ForeignShiftSeconds = double.NaN,
            };
            StationApproachStretch prev = StationApproachStretch.None;
            int samples = 0;
            Vector3d r0 = Vector3d.zero, r1 = Vector3d.zero;
            double t0 = 0.0, t1 = 0.0;
            double lateFrom = Rel(plan.MeetingUT) - 150.0;
            for (double rel = from; rel <= to; rel += step)
            {
                double live = launch + rel;
                GhostPlaybackLogic.SpanLoopFrame clock = Clock(unit, live);
                Assert.True(clock.Resolved);
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                    unit, plan.CarrierIndex, live, clock.LoopUT);
                if (frame.Stretch == StationApproachStretch.None)
                    continue;
                // The engine's stamp (GhostPlaybackEngine.UpdateUnitMemberPlayback (5c) / (5d)).
                frame.KnobShiftSeconds = GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(
                    live, launch, clock.LoopUT, unit.SpanStartUT);
                if (frame.Stretch == StationApproachStretch.Final)
                    break;
                double shift = frame.BodyFixedShiftSeconds;
                Surface surface = Drawn(carrier, frame.PositionUT, live, shift,
                    derotateForeign ? shift : 0.0, turnSeconds, out Vector3d ghost);
                Assert.True(surface != Surface.None,
                    "no surface at positionUT " + frame.PositionUT.ToString("R", CultureInfo.InvariantCulture));
                Assert.True(InertialToBodyFixedAt(station.GetPositionAtUT(live), live, out Vector3d st));
                Vector3d r = ghost - st;
                double d = r.magnitude;
                w.Frames++;
                if (surface == Surface.ForeignBodyFixed)
                {
                    w.ForeignFrames++;
                    w.ForeignShiftSeconds = shift;
                }

                if (frame.Stretch == StationApproachStretch.HandOver)
                {
                    // The hand-over blends from this body-fixed sample toward the live-anchored
                    // pose by the frame weight; the station attitude that pose needs is not in
                    // the save, so the blend's share is bounded by weight * (distance + offset).
                    double bound = frame.Weight * (d + 2500.0);
                    if (prev == StationApproachStretch.Lead && samples >= 2)
                    {
                        double jump = LoopStationAnchor.ExtrapolationJumpMeters(r0, t0, r1, t1, r, live) + bound;
                        w.SeamJumpAtHandOver = jump;
                        w.MaxSeamJump = Math.Max(w.MaxSeamJump, jump);
                        w.HandOverStartDistance = d;
                    }
                    w.HandOverFrames++;
                    w.MaxHandOverShadowDistance = Math.Max(w.MaxHandOverShadowDistance, d);
                    prev = frame.Stretch;
                    continue;
                }

                if (prev == StationApproachStretch.None && double.IsNaN(w.LeadStartDistance))
                    w.LeadStartDistance = d;
                w.LeadEndDistance = d;
                if (rel >= lateFrom)
                    w.MaxLateLeadDistance = Math.Max(w.MaxLateLeadDistance, d);
                r0 = r1; t0 = t1;
                r1 = r; t1 = live;
                if (samples < 2) samples++;
                prev = frame.Stretch;
            }
            return w;
        }

        private static string Km(double m) => (m / 1000.0).ToString("F2", CultureInfo.InvariantCulture) + " km";

        // catches: the foreign-anchored body-fixed frames drawn without the knob's frame shift
        // (the body-fixed-primary route not opening the shift the engine stamped), which turns
        // the recorded orbit with Kerbin by 5753 s (96 deg): the flight's 1064 km drift. Also a
        // frame shift that drops the skew, and (fable review R1) a plan anchored on the run's
        // LAST piece (8648.61): the meeting is the first station-relative piece's start, 8486.43,
        // so the lead is all Absolute points and every foreign piece (14 to 17) is in the
        // hand-over / final, read across the pieces.
        [Fact]
        public void Lsd1_LeadDrawsTheForeignSectionsAtTheirInertialPositions_AndTheHandOverSeamIsSmall()
        {
            L.LoadedFixture f = L.Load("bdock-relative-recorded", Lsd1Tree);
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            LoopStationApproachPlan plan = unit.StationApproach;
            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            double launch = unit.RelaunchSchedule.NextLaunchAfter(f.SaveUT);
            Assert.Equal(86587.75, launch, 2);
            // A mission loop has no station ladder: its carrier reads the live station as it is.
            Assert.False(GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, plan.CarrierIndex).IsSet);
            Recording carrier = f.Committed.First(r => r.RecordingId == plan.CarrierRecordingId);
            Assert.True(f.Source.Live.TryGetValue(PiecePid, out StationLiveOrbit stationOrbit));
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                stationOrbit.Elements, Kerbin.GravParameter, out TwoBodyOrbit station));

            // The approach run: pieces 14 to 17 of the carrier, met at the first one's start.
            Assert.Equal(14, plan.SectionIndex);
            Assert.Equal(17, plan.LastSectionIndex);
            Assert.Equal(8486.43, plan.MeetingUT, 2);
            Assert.Equal(8486.43, plan.SectionStartUT, 2);
            Assert.Equal(8851.55, plan.SectionEndUT, 2);
            Assert.Equal(8851.55, plan.DockUT, 2);
            // The hand-over ends at the first frame under 200 m, which is in piece 14 (2250 m at
            // the meeting, 108 m at its end, 8638.75).
            Assert.InRange(plan.HandOverEndUT, plan.MeetingUT + 20.0, 8638.75);

            LeadWalk fixedWalk = Walk(f, unit, carrier, station, launch, derotateForeign: true, step: 0.2);
            LeadWalk bugWalk = Walk(f, unit, carrier, station, launch, derotateForeign: false, step: 0.2);
            string Describe(string name, LeadWalk w)
                => name + ": frames=" + w.Frames + " foreign=" + w.ForeignFrames
                    + " handOverFrames=" + w.HandOverFrames
                    + " shift=" + w.ForeignShiftSeconds.ToString("F2", CultureInfo.InvariantCulture)
                    + " leadStart=" + Km(w.LeadStartDistance)
                    + " lateMax=" + Km(w.MaxLateLeadDistance)
                    + " leadEnd=" + Km(w.LeadEndDistance)
                    + " handOverStart=" + Km(w.HandOverStartDistance)
                    + " handOverMax=" + Km(w.MaxHandOverShadowDistance)
                    + " seamJump=" + Km(w.SeamJumpAtHandOver);
            output.WriteLine(Describe("derotated", fixedWalk));
            output.WriteLine(Describe("unshifted", bugWalk));

            // The foreign pieces are drawn from the meeting on under the knob's extension plus
            // the skew: 3 x 1915.87 s + 5.73 s.
            Assert.True(fixedWalk.ForeignFrames > 100, Describe("derotated", fixedWalk));
            Assert.True(fixedWalk.HandOverFrames > 100, Describe("derotated", fixedWalk));
            Assert.Equal(5753.35, fixedWalk.ForeignShiftSeconds, 0);

            // The flight's numbers, reproduced by the unshifted draw: about 1064 km from the
            // station where the foreign shadow is drawn.
            Assert.InRange(bugWalk.MaxHandOverShadowDistance, 1000000.0, 1130000.0);

            // Derotated: the lead closes on the station, the hand-over starts where it ended (the
            // recorded 2.25 km range at the meeting) and the shadow stays within it.
            Assert.True(fixedWalk.LeadStartDistance > fixedWalk.LeadEndDistance, Describe("derotated", fixedWalk));
            Assert.True(fixedWalk.MaxLateLeadDistance < 5000.0, Describe("derotated", fixedWalk));
            Assert.True(fixedWalk.LeadEndDistance < 3000.0, Describe("derotated", fixedWalk));
            Assert.True(fixedWalk.HandOverStartDistance < 3000.0, Describe("derotated", fixedWalk));
            Assert.True(fixedWalk.MaxHandOverShadowDistance < 3000.0, Describe("derotated", fixedWalk));
            Assert.True(fixedWalk.MaxSeamJump < 20.0, Describe("derotated", fixedWalk));
        }

        // The same flight as the game flies it, turned onto the station's pass: nothing recorded over
        // the ground turns, the lead closes on the live station from the turned orbits, and the
        // hand-over takes up what the station's own orbit leaves (it is 15 km higher at one end).
        [Fact]
        public void Lsd1_TurnedLaunch_LeadsToTheLiveStation()
        {
            StationLadder.GroundLaunchesTurnForTesting = null;
            L.LoadedFixture f = L.Load("bdock-relative-recorded", Lsd1Tree);
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            Assert.True((unit.RelaunchSchedule.PathTurn != null));
            double launch = unit.RelaunchSchedule.NextLaunchAfter(f.SaveUT);
            Recording carrier = f.Committed.First(r => r.RecordingId == unit.StationApproach.CarrierRecordingId);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                f.Source.Live[PiecePid].Elements, Kerbin.GravParameter, out TwoBodyOrbit station));
            if (GhostPlaybackLogic.TryGetAimedLaunch(unit, launch + 1.0, GhostPlaybackLogic.PrimaryCopyCycle,
                    out IAimedLaunch aim, out double offsetSeconds, out _))
                carrier = aim.DrawnRecording(carrier, offsetSeconds);
            LeadWalk w = Walk(f, unit, carrier, station, launch, derotateForeign: true, step: 0.2);
            output.WriteLine("launch=" + launch.ToString("F2", CultureInfo.InvariantCulture) + " shift="
                + w.ForeignShiftSeconds.ToString("F2", CultureInfo.InvariantCulture) + " leadStart=" + Km(w.LeadStartDistance)
                + " lateMax=" + Km(w.MaxLateLeadDistance) + " leadEnd=" + Km(w.LeadEndDistance) + " handOverStart="
                + Km(w.HandOverStartDistance) + " handOverMax=" + Km(w.MaxHandOverShadowDistance) + " seamJump=" + Km(w.SeamJumpAtHandOver));
            Assert.InRange(w.ForeignShiftSeconds, -25.0, 25.0);
            Assert.True(w.LeadStartDistance > w.LeadEndDistance);
            Assert.InRange(w.MaxHandOverShadowDistance, 0.0, 20000.0);
            Assert.InRange(w.MaxSeamJump, 0.0, 100.0);
        }

        private static MockTrajectory ForeignTrajectory()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 130.0);
            traj.RecordingId = "carrier";
            TrackSection Foreign(double start, double end, double firstShadow, double lastShadow)
                => new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative,
                    startUT = start,
                    endUT = end,
                    anchorVesselId = 77u,
                    frames = new List<TrajectoryPoint>(),
                    bodyFixedFrames = new List<TrajectoryPoint>
                    {
                        new TrajectoryPoint { ut = firstShadow, bodyName = "Kerbin" },
                        new TrajectoryPoint { ut = lastShadow, bodyName = "Kerbin" },
                    },
                };
            // Section 0's shadow stops 0.12 s short of its end; section 1's starts there.
            traj.TrackSections.Add(Foreign(100.0, 110.0, 100.0, 109.88));
            traj.TrackSections.Add(Foreign(110.0, 130.0, 109.88, 130.0));
            return traj;
        }

        // catches: the 0.12 s gap at the end of the carrier's section 16 (right before the
        // meeting) drawn from no shadow (the ghost retired for that frame), and a neighbour
        // taken across a different anchor or a non-foreign section.
        [Fact]
        public void ForeignShadowSection_GapAtASectionEnd_IsDrawnFromTheNextSectionsShadow()
        {
            MockTrajectory traj = ForeignTrajectory();
            Assert.Equal(0, GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex(traj, 0, 105.0));
            Assert.Equal(1, GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex(traj, 0, 109.95));
            Assert.Equal(1, GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex(traj, 1, 120.0));

            TrackSection other = traj.TrackSections[1];
            other.anchorVesselId = 78u;
            traj.TrackSections[1] = other;
            Assert.Equal(0, GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex(traj, 0, 109.95));

            other.anchorVesselId = 77u;
            other.anchorRecordingId = "in-tree";
            traj.TrackSections[1] = other;
            Assert.Equal(0, GhostPlaybackEngine.ResolveForeignAnchoredShadowSectionIndex(traj, 0, 109.95));
        }

        // catches: the per-frame `RELATIVE section missing anchorRecordingId` Warn on a
        // foreign-anchored section (pid only by design; LSD-1 logged 4 lines and 584
        // suppressed), while a pid-less legacy section still warns.
        [Fact]
        public void TryGetRelativeSectionAtUT_ForeignAnchoredSection_DoesNotWarnMissingAnchorRecording()
        {
            MockTrajectory traj = ForeignTrajectory();
            Assert.True(GhostPlaybackEngine.TryGetRelativeSectionAtUT(traj, 105.0, out _));
            Assert.DoesNotContain(logLines, l => l.Contains("RELATIVE section missing anchorRecordingId"));

            TrackSection legacy = traj.TrackSections[0];
            legacy.anchorVesselId = 0u;
            traj.TrackSections[0] = legacy;
            Assert.True(GhostPlaybackEngine.TryGetRelativeSectionAtUT(traj, 105.0, out _));
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains("RELATIVE section missing anchorRecordingId"));
        }

        private static string RepoRoot()
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));

        private static string MethodBody(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "signature not found: " + signature);
            int open = text.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0)
                    return text.Substring(open, i - open + 1);
            }
            return text.Substring(open);
        }

        // catches: the flight positioner's body-fixed-primary entry (the engine's
        // foreign-anchored, parent-anchored and anchor-retired routes) placing the shadow
        // without the frame shift the engine stamped, the LSD-1 lead's 1064 km drift; and an
        // entry that leaves the shift open for the next caller.
        [Fact]
        public void BodyFixedPrimaryEntry_OpensTheStampedFrameShiftAndRestoresIt()
        {
            string path = Path.Combine(RepoRoot(), "Source", "Parsek", "Controllers",
                "ParsekFlightGhostPositioner.BodyFixedPrimary.cs");
            string body = MethodBody(SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)),
                "bool IGhostPositioner.TryPositionFromBodyFixedPrimary(");
            int open = body.IndexOf("activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;", StringComparison.Ordinal);
            int place = body.IndexOf("InterpolateAndPosition(", StringComparison.Ordinal);
            int restore = body.IndexOf("activeBodyFixedShiftSeconds = savedBodyFixedShiftSeconds;", StringComparison.Ordinal);
            Assert.True(open >= 0, "the entry does not open the stamped frame shift");
            Assert.True(place > open, "the shadow is placed before the shift is opened");
            Assert.True(restore > place, "the entry does not restore the caller's shift after placing");
            int restoring = body.IndexOf("finally", StringComparison.Ordinal);
            Assert.True(restoring >= 0 && restoring < restore,
                "the shift is not restored in the finally block");
        }
    }
}
