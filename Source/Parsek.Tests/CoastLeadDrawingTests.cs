using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using UnityEngine;
using Xunit;
using D = Parsek.Tests.StationLadderDirectCoastTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Where a ghost is drawn during a direct hop's extra laps (docs/dev/plans/
    /// plan-route-destination-lock.md step 5): the loop clock waits at one recorded instant and
    /// every orbit is read at loop time plus the coast lead. The pure part of each place that
    /// draws one: the flight engine, the station approach, the attitude seams, the map's icon
    /// and line, the plain markers and the Space Center. Lane LSD-12's numbers: launch 8885.12,
    /// the clock held at 1607 from 9435.5 to 11361.2, dock 12447.19.
    /// </summary>
    [Collection("Sequential")]
    public class CoastLeadDrawingTests : IDisposable
    {
        private const double Lap = 1925.67, HoldUT = 1607.0;
        private const double Before = 9400.0, Held = 10400.0, HeldLate = 11300.0, After = 11400.0;
        private readonly List<string> logLines = new List<string>();
        private readonly MissionRelaunchSchedule schedule;
        private readonly double launch;

        public CoastLeadDrawingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ResetForTesting();
            schedule = D.Build(D.Pair(-53.0 / 360.0 * D.TB), D.Direct());
            LadderLaunch l = D.Get(schedule, 0);
            launch = l.LaunchUT;
            Assert.Equal(1, l.Laps);
            Assert.Equal(8885.12, launch, 1);
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- rigs ----------------

        /// <summary>A tug on its transfer orbit from 1171 to 2043, with the given surface.</summary>
        private static MockTrajectory Tug(string id = "tug", ReferenceFrame? section = ReferenceFrame.OrbitalCheckpoint,
            double ecc = D.TransferEcc, bool predicted = false, bool flatSegment = true)
        {
            OrbitSegment seg = D.Seg(1171.0, 2043.0, ecc: ecc, predicted: predicted);
            var t = new MockTrajectory().WithTimeRange(D.UndockUT, D.DockUT);
            t.RecordingId = id;
            t.VesselName = "V-" + id;
            if (flatSegment)
                t.OrbitSegments.Add(seg);
            if (section.HasValue)
                t.TrackSections.Add(new TrackSection
                {
                    startUT = 1171.0, endUT = 2043.0, referenceFrame = section.Value,
                    environment = SegmentEnvironment.ExoBallistic,
                    checkpoints = section == ReferenceFrame.OrbitalCheckpoint
                        ? new List<OrbitSegment> { seg } : null,
                });
            return t;
        }

        private GhostPlaybackLogic.LoopUnit Unit(MissionRelaunchSchedule s = null, LoopStationApproachPlan plan = null)
        {
            s = s ?? schedule;
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, D.UndockUT, D.DockUT, D.SpanS, s.FirstLaunchUT, D.SpanS, null, s,
                null, null, stationApproach: plan);
        }

        private static GhostPlaybackLogic.LoopUnitSet Set(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 } });

        private double LoopUT(double liveUT)
        {
            GhostPlaybackLogic.LoopUnit u = Unit();
            return GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                liveUT, u.PhaseAnchorUT, D.UndockUT, D.SpanS, schedule, null, 0.0).LoopUT;
        }

        private static double Flown(double liveUT, double launchUT) => D.UndockUT + (liveUT - launchUT);

        // ---------------- the lead ----------------

        [Fact]
        public void TheUnitsLead_IsTheHoldsElapsedTime_ForADrawAtTheHeldInstantOnly()
        {
            GhostPlaybackLogic.LoopUnit unit = Unit();
            double Lead(double live, double loop) => GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, live, loop);
            Assert.Equal(Held - (launch + HoldUT - D.UndockUT), Lead(Held, HoldUT), 6);
            Assert.Equal(964.5, Lead(Held, HoldUT), 1);
            Assert.Equal(0.0, Lead(Before, LoopUT(Before)));
            Assert.Equal(0.0, Lead(After, LoopUT(After)));
            // Another instant than the clock's: a descent head, a live-clock sample, another copy.
            Assert.Equal(0.0, Lead(Held, HoldUT + 0.01));
            Assert.Equal(0.0, Lead(Held, Held));
        }

        [Fact]
        public void EveryLaunchWithoutAHold_HasNoLead()
        {
            // Step 4's repeat of a recorded lap: the clock itself plays the lap again.
            var wholeLap = D.Direct();
            wholeLap.HoldUT = double.NaN;
            wholeLap.RecordedLaps = 1;
            wholeLap.StartUT = 1171.0;
            wholeLap.EndUT = 1171.0 + 1.2 * Lap;
            GhostPlaybackLogic.LoopUnit repeated = Unit(D.Build(D.Pair(-53.0 / 360.0 * D.TB), wholeLap));
            GhostPlaybackLogic.LoopUnit plain = Unit(D.Build(D.Pair(-53.0 / 360.0 * D.TB), null));
            var loop = new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1 }, D.UndockUT, D.DockUT, D.SpanS, D.UndockUT);
            int repeats = 0;
            foreach (GhostPlaybackLogic.LoopUnit unit in new[] { repeated, plain, loop })
            {
                for (double live = 7400.0; live < 60000.0; live += 487.0)
                {
                    double loopUT = unit.RelaunchSchedule == null ? live
                        : GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                            live, unit.PhaseAnchorUT, D.UndockUT, D.SpanS, unit.RelaunchSchedule, null, 0.0).LoopUT;
                    if (unit.RelaunchSchedule != null && unit.RelaunchSchedule.LadderExtraSeconds(0) > 0.0)
                        repeats++;
                    Assert.False(GhostPlaybackLogic.TryGetActiveCoastHolds(unit, live, out _));
                    Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, live, loopUT));
                }
            }
            Assert.True(repeats > 0, "the repeated-lap unit never flew an extra lap");
        }

        [Fact]
        public void AMemberTakesTheLead_OnlyOnARecordedClosedOrbit()
        {
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            double Lead(int index, IPlaybackTrajectory traj)
                => GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(index, Held, HoldUT, units, traj);
            foreach (IPlaybackTrajectory rides in new IPlaybackTrajectory[]
                { Tug(), Tug(section: null), Tug(flatSegment: false) })
            {
                Assert.Equal(964.5, Lead(1, rides), 1);
                Assert.Equal(964.5, Lead(0, rides), 1); // the start station's own left-over piece
            }
            Assert.Equal(0.0, Lead(1, Tug(section: ReferenceFrame.Absolute)));
            Assert.Equal(0.0, Lead(1, Tug(section: ReferenceFrame.Relative)));
            Assert.Equal(0.0, Lead(1, Tug(predicted: true)));
            Assert.Equal(0.0, Lead(1, Tug(ecc: 1.2)));
            Assert.Equal(0.0, Lead(1, new MockTrajectory().WithTimeRange(D.UndockUT, D.DockUT)));
            Assert.Equal(0.0, Lead(1, null));
            Assert.Equal(0.0, Lead(7, Tug())); // not in the unit
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(1, Held, HoldUT, null, Tug()));

            MockTrajectory debris = Tug("debris");
            debris.IsDebris = true;
            debris.LoopSyncParentIdx = 1;
            Assert.Equal(964.5, Lead(7, debris), 1);
        }

        // ---------------- the flight engine ----------------

        private sealed class InertPositioner : IGhostPositioner
        {
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = bracketAfterUT = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                worldPosition = default(Vector3);
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }

        private static double EngineLead(GhostPlaybackLogic.LoopUnitSet units, IPlaybackTrajectory traj, double liveUT)
        {
            var engine = new GhostPlaybackEngine(new InertPositioner());
            engine.SetLoopUnits(units);
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            while (engine.FrameSpawnCountForTesting < GhostPlayback.MaxSpawnsPerFrame)
                engine.IncrementFrameSpawnCountForTesting();
            // A stale lead of an earlier frame: the entry must replace it.
            var state = new GhostPlaybackState { coastLeadSeconds = 77.0 };
            engine.ghostStates[1] = state;
            GhostPlaybackState slot = state;
            bool active = false;
            try
            {
                engine.UpdateUnitMemberPlaybackForTesting(
                    1, traj, new TrajectoryPlaybackFlags { recordingId = traj.RecordingId, chainEndUT = traj.EndUT },
                    new FrameContext { currentUT = liveUT, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 },
                    new List<IPlaybackTrajectory> { traj, traj }, false, true, true, true, false, false,
                    ref slot, ref active);
            }
            catch (Exception ex) when (ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException)
            {
            }
            return state.coastLeadSeconds;
        }

        [UnityEntryFact]
        public void TheEngine_StampsTheLeadOfThisFrame()
        {
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            Assert.Equal(964.5, EngineLead(units, Tug(), Held), 1);
            Assert.Equal(0.0, EngineLead(units, Tug(), Before));
            Assert.Equal(0.0, EngineLead(units, Tug(), After));
            Assert.Equal(0.0, EngineLead(units, Tug(section: ReferenceFrame.Absolute), Held));

            // The approach carrier reads its approach on the launch's own time line, hold and all.
            // Without the lead that line is refused and the ship stands still.
            GhostPlaybackLogic.LoopUnitSet closing = Set(Unit(plan: Approach(1200.0)));
            Assert.InRange(EngineLead(closing, Tug(), Held), 955.0, 975.0);
            Assert.InRange(EngineLead(closing, Tug(), HeldLate), 1855.0, 1875.0);
            Assert.Equal(0.0, EngineLead(closing, Tug(), After));
        }

        [Fact]
        public void APlacement_CarriesTheStatesLead_AndANewStampDropsIt()
        {
            var state = new GhostPlaybackState { coastLeadSeconds = 964.5 };
            Assert.Equal(964.5, GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, HoldUT).CoastLeadSeconds);
            Assert.Equal(HoldUT + 964.5, GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, HoldUT).OrbitUT(HoldUT));
            Assert.Equal(964.5, GhostPlaybackLogic.StateLoopTurnBack(state).CoastLeadSeconds);
            GhostPlaybackLogic.StampLoopTurnBack(state, null, Held);
            Assert.Equal(0.0, state.coastLeadSeconds);
            Assert.Equal(HoldUT, default(LoopTurnBack).OrbitUT(HoldUT));
        }

        // The placements a unit test cannot run (they need a live Orbit) read it at the drawn UT plus
        // the lead: flight place, checkpoint, distance queries, the late re-apply, the plain marker.
        [Fact]
        public void TheLivePlacements_ReadTheOrbitAtTheLead()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers");
            void Reads(string file, int count, string text)
                => Assert.True(count == SourceTextCache.ReadAllText(Path.Combine(dir, file))
                    .Split(new[] { text }, StringSplitOptions.None).Length - 1, file + ": " + text);
            Reads("ParsekFlightGhostPositioner.Orbit.cs", 1, "double drawUT = activeLoopTurnBack.OrbitUT(ut);");
            Reads("ParsekFlightGhostPositioner.Orbit.cs", 1, "orbit.getPositionAtUT(drawUT)");
            Reads("ParsekFlightGhostPositioner.Orbit.cs", 2, "orbit.getPositionAtUT(targetUT + coastLeadSeconds)");
            Reads("ParsekFlightGhostPositioner.Orbit.cs", 0, "orbit.getPositionAtUT(targetUT)");
            Reads("ParsekFlightGhostPositioner.Checkpoint.cs", 1, "orbit.getPositionAtUT(turnBack.OrbitUT(playbackUT))");
            Reads("ParsekFlightGhostPositioner.Checkpoint.cs", 0, "orbit.getPositionAtUT(playbackUT)");
            Reads("ParsekFlightPlaybackHost.cs", 1, "orbit.getPositionAtUT(e.OrbitDrawUT)");
            Reads("ParsekFlightPlaybackHost.cs", 0, "orbit.getPositionAtUT(e.orbitUT)");
            Reads("GhostMapPlacementResolver.cs", 1, "turnBack.OrbitUT(ut)");
            // Neither samples the map's stepped approach clock, so each names the clock it does.
            Reads("ParsekKSC.cs", 1, "CoastLeadClock.Plain)");
            Reads("ParsekFlightGhostPositioner.WorldPosition.cs", 1, "CoastLeadClock.Flight)");
        }

        // ---------------- the station approach ----------------

        private static LoopStationApproachPlan Approach(double rampStartUT) => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.TimingOnly, StationPid = 200u, CarrierIndex = 1,
            RampStartUT = rampStartUT, MeetingUT = D.MeetingUT, DockUT = D.DockUT,
        };

        private LoopStationApproachFrame ApproachAt(LoopStationApproachPlan plan, double liveUT, double leftover)
        {
            GhostPlaybackLogic.LoopUnit unit = Unit(plan: plan);
            double loopUT = LoopUT(liveUT);
            GhostPlaybackLogic.LoopApproachTimeline t = GhostPlaybackLogic.ResolveLaunchApproachTimeline(
                schedule, 0, liveUT, launch, D.UndockUT, D.DockUT, loopUT,
                GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, liveUT, loopUT));
            Assert.True(t.Active, "the approach fell back to the recorded axis at " + liveUT);
            return GhostPlaybackLogic.ComputeStationApproachFrame(plan, loopUT, leftover, t);
        }

        // The recorded ramp runs from 1200 to the meeting at 2214 (1014 s). With an extra lap the
        // meeting is one lap later: the ramp keeps its length, so the first half of the hold is
        // flown without a correction and the second half with a growing one.
        [Fact]
        public void TheApproachsRamp_KeepsItsLength_AndCarriesItsOwnLeadInsideTheHold()
        {
            LoopStationApproachPlan plan = Approach(1200.0);
            LoopStationApproachFrame early = ApproachAt(plan, Held, 2.0);
            Assert.Equal(StationApproachStretch.None, early.Stretch);
            Assert.Equal(HoldUT, early.PositionUT, 6);
            Assert.Equal(964.5, early.CoastLeadSeconds, 1);
            Assert.Equal(0.0, early.SkewSeconds);

            LoopStationApproachFrame late = ApproachAt(plan, HeldLate, 2.0);
            Assert.Equal(StationApproachStretch.Lead, late.Stretch);
            Assert.True(late.SkewSeconds > 0.0);
            Assert.Equal(HoldUT, late.PositionUT, 6);
            // The ship is where a flight without the hold and with the correction would be.
            Assert.Equal(Flown(HeldLate, launch) + late.SkewSeconds, late.PositionUT + late.CoastLeadSeconds, 6);

            LoopStationApproachFrame after = ApproachAt(plan, After, 2.0);
            Assert.Equal(0.0, after.CoastLeadSeconds);
            Assert.Equal(LoopUT(After) + after.SkewSeconds, after.PositionUT, 6);

            // Second by second through the hold's end nothing jumps: the drawn instant moves with
            // the clock, one lap less once the recording runs on.
            double last = double.NaN;
            for (double live = Held; live < 12000.0; live += 1.0)
            {
                LoopStationApproachFrame f = ApproachAt(plan, live, 2.0);
                double place = f.PositionUT + f.CoastLeadSeconds + (f.PositionUT > HoldUT ? Lap : 0.0);
                if (!double.IsNaN(last))
                    Assert.InRange(place - last, 0.98, 1.02);
                last = place;
            }
        }

        [Fact]
        public void ARampStartingAfterTheHold_IsNotMoved()
        {
            LoopStationApproachPlan plan = Approach(2100.0);
            Assert.Equal(0.0, ApproachAt(plan, launch + (2099.0 - D.UndockUT) + Lap, 2.0).SkewSeconds);
            Assert.True(ApproachAt(plan, launch + (2150.0 - D.UndockUT) + Lap, 2.0).SkewSeconds > 0.0);
        }

        /// <summary>Where the flight ghost stands, as a distance along the flown hop: a lap is added
        /// once the recording runs on past the hold.</summary>
        private static double Place(double sampleUT, double leadSeconds)
            => sampleUT + leadSeconds + (leadSeconds == 0.0 && sampleUT > HoldUT ? Lap : 0.0);

        private void ForEverySecondOfTheHold(GhostPlaybackLogic.LoopUnit unit,
            Action<double, LoopStationApproachFrame> check)
        {
            var times = new List<double>();
            for (double live = Before; live <= 11700.0; live += 1.0)
                times.Add(live);
            // Both edges in steps finer than the map's.
            double holdStart = launch + HoldUT - D.UndockUT;
            foreach (double edge in new[] { holdStart, holdStart + Lap })
                for (double d = -3.0; d <= 3.0; d += 0.05)
                    times.Add(edge + d);
            times.Sort();
            foreach (double live in times)
                check(live, GhostPlaybackEngine.ResolveStationApproachFrame(unit, 1, live, LoopUT(live)));
        }

        // The approach's correction starts inside the hold (1200, 200), before it (-600, -2000),
        // after it (2100), or the unit has no approach at all. The ramp keeps its length and ends
        // at the meeting one lap later, so a start before the hold needs one this early.
        [Theory]
        [InlineData(1200.0)]
        [InlineData(200.0)]
        [InlineData(-600.0)]
        [InlineData(-2000.0)]
        [InlineData(2100.0)]
        [InlineData(double.NaN)]
        public void EverySurfaceDrawsTheShipWhereTheFlightGhostIs_ThroughTheWholeHold(double rampStartUT)
        {
            GhostPlaybackLogic.LoopUnit unit = Unit(plan: double.IsNaN(rampStartUT) ? null : Approach(rampStartUT));
            GhostPlaybackLogic.LoopUnitSet units = Set(unit);
            var trajectories = new List<IPlaybackTrajectory> { Tug("station"), Tug() };
            const double half = 0.5 * GhostPlaybackLogic.StationApproachMapStepSeconds + 1e-6;
            var cache = new LoopTurnBackBodiesCache();
            double lastShift = double.NaN, lastPlain = double.NaN, lastLive = double.NaN, maxSkew = 0.0;
            int shifts = 0, frames = 0;
            ForEverySecondOfTheHold(unit, (live, f) =>
            {
                frames++;
                double loopUT = LoopUT(live);
                double flightLead = f.IsActive ? f.CoastLeadSeconds
                    : GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT, trajectories[1]);
                double flight = Place(f.PositionUT, flightLead);
                maxSkew = Math.Max(maxSkew, Math.Abs(f.SkewSeconds));
                string at = $"ramp {rampStartUT} live {live:F2} flight {f.PositionUT:F3}+{flightLead:F3}";

                // The clock the map vessel, the Tracking Station, the markers and the lines sample.
                double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    1, D.UndockUT, D.DockUT, live, units, out bool hidden);
                Assert.False(hidden, at);

                // Plain markers, icon poses and the polyline.
                LoopTurnBack marker = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    1, live, effUT, trajectories, units, cache);
                double drawn = Place(effUT, marker.CoastLeadSeconds);
                Assert.True(Math.Abs(drawn - flight) <= half, $"{at} marker {effUT:F3}+{marker.CoastLeadSeconds:F3}");

                // The flight map's and the Tracking Station's vessel, whose icon runs on by itself:
                // its shift is one value from step to step, so nothing is seeded again each frame.
                double shift = GhostMapPresence.ResolveMapLoopEpochShift(
                    1, trajectories[1], GhostMapPresence.TrackingStationGhostSource.Segment, live, effUT, units);
                Assert.Equal(effUT + marker.CoastLeadSeconds, live - shift, 6);
                if (!double.IsNaN(lastShift) && Math.Abs(shift - lastShift) > 1e-6)
                    shifts++;
                lastShift = shift;

                // Its line and icon stay up for the coast the ship flies.
                OrbitSegment seg = D.Seg(1171.0, 2043.0);
                double start = seg.startUT + shift, end = seg.endUT + shift;
                Assert.True(GhostPlaybackLogic.TryWidenCoastHoldBounds(1, seg, live, effUT, units, ref start, ref end, null), at);
                Assert.InRange(start - (launch + 1171.0 - D.UndockUT), -maxSkew - half, maxSkew + half);
                Assert.InRange(end - (launch + 2043.0 - D.UndockUT + Lap), -maxSkew - half, maxSkew + half);

                // The Space Center draws the plain clock (no approach correction), so its ship is
                // within the correction of the flight ghost and moves with the live clock.
                LoopTurnBack plain = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    1, live, loopUT, trajectories, units, cache, CoastLeadClock.Plain);
                double plainPlace = Place(loopUT, plain.CoastLeadSeconds);
                Assert.True(Math.Abs(plainPlace - flight) <= Math.Abs(f.SkewSeconds) + 1e-3, $"{at} plain {plainPlace:F3}");
                if (!double.IsNaN(lastPlain))
                    Assert.Equal(live - lastLive, plainPlace - lastPlain, 3);
                lastPlain = plainPlace;
                lastLive = live;

                // The flight scene's position query, at the instant the ghost is drawn at.
                Assert.Equal(flight, Place(f.PositionUT, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(
                    1, live, f.PositionUT, units, trajectories[1], CoastLeadClock.Flight)), 2);
            });
            // The correction's steps, and the whole laps once at the hold's end.
            Assert.True(shifts <= maxSkew / GhostPlaybackLogic.StationApproachMapStepSeconds + 2.0,
                $"{shifts} shifts in {frames} frames for a correction of {maxSkew:F2} s");
            if (rampStartUT < 2000.0)
                Assert.True(maxSkew > 0.5, "the approach never corrected the ship inside the hold: " + maxSkew);
        }

        // ---------------- the attitude seams ----------------

        // At high warp the held ship moves a long way between two frames while its loop time
        // stands still: motion along the orbit, not a teleport.
        [Theory]
        [InlineData(500.0, false)]
        [InlineData(0.0, true)]
        public void TheLeadsAdvance_CountsAsMotion(double leadAdvance, bool teleport)
        {
            var seams = new GhostAttitudeSeams();
            GhostAttitudeFrame At(int frame, double lead, Vector3d pos, bool aligned) => new GhostAttitudeFrame
            {
                GhostId = 7, RecordingId = "tug", Aligned = aligned,
                Target = aligned ? TrajectoryMath.PureAngleAxis(90f, Vector3.right) : Quaternion.identity,
                BodyRotation = Quaternion.identity, BodyName = "Kerbin", BodyRelativePosition = pos,
                PlaybackUT = HoldUT, OrbitLeadSeconds = lead, RealTime = frame * 0.1f, FrameCount = frame,
            };
            for (int frame = 1; frame < 4; frame++)
            {
                seams.BeginFrame(0, frame * 0.1f);
                seams.Resolve(At(frame, 0.0, new Vector3d(700000.0, 0.0, 0.0), false));
            }
            seams.BeginFrame(0, 0.4f);
            seams.Resolve(At(4, leadAdvance, new Vector3d(-700000.0, 0.0, 0.0), true));
            Assert.Equal(teleport, logLines.Any(l => l.Contains("Attitude seam skipped: rec=tug reason=teleport")));
            Assert.Equal(!teleport, logLines.Any(l => l.Contains("Attitude seam: rec=tug from=Recorded to=Aligned")));
        }

        // ---------------- the map ----------------

        [Fact]
        public void TheMapsEpochShift_StandsThroughTheHold_AndGrowsByTheHoldAfterIt()
        {
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            double Shift(double live, GhostMapPresence.TrackingStationGhostSource source, MockTrajectory traj = null)
                => GhostMapPresence.ResolveMapLoopEpochShift(1, traj ?? Tug(), source, live, LoopUT(live), units);
            foreach (GhostMapPresence.TrackingStationGhostSource source in new[]
                { GhostMapPresence.TrackingStationGhostSource.Segment, GhostMapPresence.TrackingStationGhostSource.EndpointTail })
            {
                double flown = launch - D.UndockUT;
                Assert.Equal(flown, Shift(Before, source), 6);
                Assert.Equal(flown, Shift(Held, source), 6);
                Assert.Equal(flown, Shift(HeldLate, source), 6);
                Assert.Equal(flown + Lap, Shift(After, source), 6);
            }
            // A pose of one sample stays the plain replay offset.
            foreach (GhostMapPresence.TrackingStationGhostSource source in Enum.GetValues(typeof(GhostMapPresence.TrackingStationGhostSource)))
                if (source != GhostMapPresence.TrackingStationGhostSource.Segment && source != GhostMapPresence.TrackingStationGhostSource.EndpointTail)
                    Assert.Equal(Held - HoldUT, Shift(Held, source));
            Assert.Equal(Held - HoldUT, Shift(Held, GhostMapPresence.TrackingStationGhostSource.Segment, Tug(section: ReferenceFrame.Absolute)));
        }

        // The coast lies on the live clock from 8999.5 to 11797.2 (872 s plus the lap). Its line and
        // icon must stay up for all of it, whichever refresh pass stored the bounds.
        [Fact]
        public void TheMapsBounds_HoldTheWholeCoast_TheSameBeforeInAndAfterTheHold()
        {
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            OrbitSegment seg = D.Seg(1171.0, 2043.0);
            foreach (double live in new[] { Before, 9436.0, Held, HeldLate, After, 11700.0 })
            {
                double loopUT = LoopUT(live);
                double shift = GhostMapPresence.ResolveMapLoopEpochShift(
                    1, Tug(), GhostMapPresence.TrackingStationGhostSource.Segment, live, loopUT, units);
                double start = seg.startUT + shift, end = seg.endUT + shift;
                Assert.True(GhostPlaybackLogic.TryWidenCoastHoldBounds(1, seg, live, loopUT, units, ref start, ref end, null));
                Assert.Equal(launch + 1171.0 - D.UndockUT, start, 5);
                Assert.Equal(launch + 2043.0 - D.UndockUT + Lap, end, 5);
                Assert.InRange(live, start, end);
                Assert.True(end - start >= Lap, "a window of a lap or more draws the whole orbit");
            }

            bool Widens(OrbitSegment s, double live, double loopUT, int index = 1, GhostPlaybackLogic.LoopUnitSet set = null)
            {
                double a = 10.0, b = 20.0;
                bool widened = GhostPlaybackLogic.TryWidenCoastHoldBounds(index, s, live, loopUT, set ?? units, ref a, ref b, null);
                Assert.Equal(!widened, a == 10.0 && b == 20.0);
                return widened;
            }
            Assert.True(Widens(seg, Held, HoldUT));
            Assert.False(Widens(D.Seg(2050.0, 2690.0), After, 2100.0)); // the orbit after the second burn
            Assert.False(Widens(seg, Before, 2100.0));                  // another instant
            Assert.False(Widens(D.Seg(1171.0, 2043.0, predicted: true), Held, HoldUT));
            Assert.False(Widens(seg, Held, HoldUT, index: 7));
            Assert.False(Widens(seg, Held, HoldUT, set: Set(Unit(D.Build(D.Pair(-53.0 / 360.0 * D.TB), null)))));
        }

        [Fact]
        public void TheMapIcon_IsReadInTheFrameItsOrbitIsStoredIn()
        {
            Assert.Equal(HoldUT + 964.5, GhostMapPresence.MapIconReadUT(1171.0, 1171.0, 7828.4, HoldUT + 964.5 + 7828.4), 6);
            Assert.Equal(10400.0, GhostMapPresence.MapIconReadUT(1171.0 + 7828.4, 1171.0, 7828.4, 10400.0), 6);
            Assert.Equal(500.0, GhostMapPresence.MapIconReadUT(1171.0, 1171.0, 0.0, 500.0));
        }

        [Fact]
        public void TheExtraLapLine_IsInvariant()
        {
            System.Globalization.CultureInfo prev = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("coast extra lap: rec=tug holdUT=1607.00 leadS=964.50 lap=0.501 alt=92345 mapGapKm=0.012",
                    GhostPlaybackLogic.FormatCoastExtraLap("tug", HoldUT, 964.5, Lap, 92345.2, 12.4));
                Assert.EndsWith("mapGapKm=n/a", GhostPlaybackLogic.FormatCoastExtraLap("tug", HoldUT, 964.5, Lap, 0.0, double.NaN));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        // Every refresh of a Mission loop member's recorded segment goes through
        // DriveGhostOrbitForLoopSample, so none can leave the lead out. The direct calls left are
        // the creation re-seeds, which are handed the resolved shift, and three orbits no hold is
        // ever inside: the loop-synthesis fallback on a terminal orbit and the two coast bridges.
        [Fact]
        public void EveryMapRefreshOfASegment_GoesThroughTheOneHelper()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek");
            var direct = new List<string>();
            foreach (string path in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains("InGameTests"))
                    continue;
                int calls = SourceTextCache.ReadAllLines(path).Count(l =>
                    l.Contains("UpdateGhostOrbitForRecording(") && !l.TrimStart().StartsWith("//")
                    && !l.Contains("static void"));
                if (calls > 0)
                    direct.Add(Path.GetFileName(path) + "=" + calls);
            }
            direct.Sort(StringComparer.Ordinal);
            Assert.Equal(new[]
            {
                "GhostMapPresence.CoastHold.cs=1", "GhostMapPresence.FlightMapLifecycle.cs=2",
                "GhostMapPresence.ProtoVesselLifecycle.cs=2", "GhostMapPresence.TrackingStationLifecycle.cs=1",
            }, direct);
        }

        // ---------------- markers, icon poses and the Space Center ----------------

        [Fact]
        public void AMarkersSample_CarriesTheLead()
        {
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            var trajectories = new List<IPlaybackTrajectory> { Tug("station"), Tug() };
            LoopTurnBack At(double live) => GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                1, live, LoopUT(live), trajectories, units, new LoopTurnBackBodiesCache());
            Assert.Equal(964.5, At(Held).CoastLeadSeconds, 1);
            Assert.Equal(Flown(Held, launch), At(Held).OrbitUT(HoldUT), 6);
            Assert.Equal(0.0, At(Before).CoastLeadSeconds);
            Assert.Equal(0.0, At(After).CoastLeadSeconds);
        }

        /// <summary>A member launched from the pad, so its launch body is coupled to the ground for
        /// the whole replayed set and body-fixed points there take the added laps' shift.</summary>
        private static MockTrajectory PadLaunched()
        {
            MockTrajectory t = Tug("pad", section: null, flatSegment: false);
            t.TrackSections.Add(new TrackSection
            {
                startUT = D.UndockUT, endUT = D.DockUT, referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.Atmospheric,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = D.UndockUT, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = D.DockUT, bodyName = "Kerbin" },
                },
                checkpoints = new List<OrbitSegment>(),
            });
            return t;
        }

        [Theory]
        [InlineData(Before, 0.0, 0.0)]
        [InlineData(Held, 964.5, 964.5)]
        [InlineData(HeldLate, 1864.5, 1864.5)]
        [InlineData(After, 0.0, Lap)]
        public void EveryPlacement_TakesTheLeadOnItsOrbit_AndTheLapsShiftOnItsPoints_OnceEach(
            double liveUT, double wantLead, double wantShift)
        {
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            var trajectories = new List<IPlaybackTrajectory> { PadLaunched(), Tug() };
            double loopUT = LoopUT(liveUT);
            LoopTurnBack sample = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                1, liveUT, loopUT, trajectories, units, new LoopTurnBackBodiesCache());

            // The flight ghost's stamps, and the placement and the position query made from them.
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state, GhostPlaybackLogic.ResolveLoopTurnBackBodies(
                new LoopTurnBackBodiesCache(), 1, trajectories, units), liveUT);
            state.coastLeadSeconds = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(
                1, liveUT, loopUT, units, trajectories[1]);
            state.bodyFixedShiftSeconds = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                1, liveUT, loopUT, units);
            LoopTurnBack placed = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, loopUT);
            LoopTurnBack read = ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(
                state, loopUT, state.coastLeadSeconds);

            foreach (LoopTurnBack turnBack in new[] { sample, placed, read })
            {
                Assert.True(turnBack.IsActive);
                Assert.Equal(wantLead, turnBack.OrbitUT(loopUT) - loopUT, 1);
                Assert.Equal(wantShift, turnBack.BodyFixedShiftFor("Kerbin").Seconds, 1);
                // A coast section's conic turns by the launch's own share of the planet's spin, one
                // value before, in and after the hold.
                Assert.Equal(D.UndockUT - launch, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(
                    turnBack, "Kerbin").Seconds, 3);
            }
        }

        [Fact]
        public void TheSpaceCentersOrbitPose_IsReadAtTheLead_AndIsTheOldPoseWithoutOne()
        {
            string home = HomeWorld.StockHomeBodyName;
            OrbitSegment seg = D.Seg(1171.0, 2043.0, body: home);
            var rec = new Recording { RecordingId = "tug", VesselName = "tug" };
            rec.Points.Add(new TrajectoryPoint { ut = 1100.0, bodyName = home, rotation = Quaternion.identity });
            bool Surface(string body, double lat, double lon, double alt, out Vector3d pos, out Quaternion rot)
            {
                pos = new Vector3d(600000.0, 0.0, 0.0);
                rot = Quaternion.identity;
                return true;
            }
            bool Body(string name, out Vector3d pos, out double mu)
            {
                pos = Vector3d.zero;
                mu = StationMeetingPointTests.KerbinMu;
                return true;
            }
            Vector3d Pose(double ut, double lead)
            {
                Assert.True(ParsekKSC.TryResolveKscTailPose(rec, seg, ut, Surface, Body, out ParsekKSC.KscPoseResolution pose,
                    loopTurnBack: new LoopTurnBack { CoastLeadSeconds = lead }));
                return pose.WorldPos;
            }
            Assert.True((Pose(HoldUT, 200.0) - Pose(HoldUT + 200.0, 0.0)).magnitude < 1e-3);
            Assert.True((Pose(HoldUT, 0.5 * Lap) - Pose(HoldUT, 0.0)).magnitude > 1000000.0);
            Assert.True((Pose(HoldUT, D.LapOf(D.TransferSma)) - Pose(HoldUT, 0.0)).magnitude < 1.0);
        }

        // The coast lies between recorded points (the hop flew on): the Space Center's pose goes
        // round its orbit during the hold instead of standing between the two points, and is the
        // old point pose before and after it.
        [Fact]
        public void TheSpaceCentersPose_GoesRoundDuringTheHold_WithRecordedPointsAfterTheCoast()
        {
            string home = HomeWorld.StockHomeBodyName;
            OrbitSegment seg = D.Seg(1171.0, 2043.0, body: home);
            var rec = new Recording { RecordingId = "tug", VesselName = "tug" };
            foreach (double ut in new[] { 1100.0, 1171.0, 2043.0, D.DockUT })
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = home, longitude = ut, rotation = Quaternion.identity });
            rec.OrbitSegments.Add(seg);
            rec.TrackSections.Add(new TrackSection
            {
                startUT = 1171.0, endUT = 2043.0, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                environment = SegmentEnvironment.ExoBallistic, checkpoints = new List<OrbitSegment> { seg },
            });
            bool Surface(string body, double lat, double lon, double alt, out Vector3d pos, out Quaternion rot)
            {
                pos = new Vector3d(lon, 0.0, 0.0);
                rot = Quaternion.identity;
                return true;
            }
            bool Body(string name, out Vector3d pos, out double mu)
            {
                pos = Vector3d.zero;
                mu = StationMeetingPointTests.KerbinMu;
                return true;
            }
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            var trajectories = new List<IPlaybackTrajectory> { Tug("station"), rec };
            ParsekKSC.KscPoseResolution Pose(double live)
            {
                int index = 0, source = 0;
                Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(rec, ref index, ref source, LoopUT(live), Surface, null,
                    out ParsekKSC.KscPoseResolution pose, Body, loopTurnBack: GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                        1, live, LoopUT(live), trajectories, units, new LoopTurnBackBodiesCache())));
                return pose;
            }
            foreach (double live in new[] { Held, HeldLate })
            {
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                    seg, StationMeetingPointTests.KerbinMu, Flown(live, launch), out Vector3d expected, out _));
                Assert.True((Pose(live).WorldPos - expected).magnitude < 1.0);
            }
            Assert.True((Pose(Held).WorldPos - Pose(HeldLate).WorldPos).magnitude > 100000.0);
            foreach (double live in new[] { Before, After })
                Assert.Equal(LoopUT(live), Pose(live).WorldPos.x, 1);
        }

        // The render trace's large-delta check expects the motion the ghost really made: the
        // recorded clock's step, the live one's while the hop holds it, and at the hold's end no
        // whole laps.
        [Theory]
        [InlineData(0.5, 0.5, 0.0, 0.0, 0.5)]
        [InlineData(-3.0, 0.5, 0.0, 0.0, 3.0)]
        [InlineData(0.0, 50.0, 150.0, 100.0, 50.0)]
        [InlineData(10.0, 50.0, 40.0, 0.0, 50.0)]
        [InlineData(20.0, 50.0, 0.0, 1895.67, 50.0)]
        public void TheRenderTrace_ExpectsTheMotionOfTheHeldShip(
            double playbackStep, double liveStep, double lead, double lastLead, double seconds)
        {
            Assert.Equal(seconds, GhostRenderTrace.ResolveMotionSeconds(playbackStep, liveStep, lead, lastLead), 6);
        }
    }
}
