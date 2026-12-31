using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // Looped station dock step 5, review fixes: a watch on the docking ship ends at the dock
    // (the members the station approach rule hides are not live for the camera), the final
    // frames past the approach section's end stay on the live station's port, and the
    // per-carrier runtime is keyed by recording id.
    public partial class StationApproachPlanTests
    {
        private const string ShipGuid = "11111111222233334444555555555555";
        private const string ProbeGuid = "99999999888877776666555555555555";

        // ------------------------------------------------------------------
        // Pure pieces
        // ------------------------------------------------------------------

        [Fact]
        public void LineOver_HiddenByStationApproach_IsOverInsideTheWindow()
        {
            var outside = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
            // Inside the window (1198 < 1200): over only when the station approach rule hid it.
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1198.0, 1200.0, false));
            Assert.True(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1198.0, 1200.0, false, true));
            // A later row of the vessel that goes on still wins.
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1198.0, 1200.0, true, true));
            // Rendered is never over.
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(
                GhostPlaybackLogic.UnitMemberRenderDecision.Render, false, 1198.0, 1200.0, false, true));
        }

        [Fact]
        public void LaterRow_AnExcludedMemberDoesNotCount()
        {
            GhostPlaybackLogic.LoopUnit unit = WatchUnit(EnginePlan());
            List<IPlaybackTrajectory> trajs = WatchTrajs();
            Assert.True(GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajs, 0, 1200.0));
            Assert.True(GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajs, 0, 1200.0, idx => idx == 2));
            Assert.False(GhostPlaybackLogic.HasLaterSameVesselRow(unit, trajs, 0, 1200.0, idx => idx == 1));
        }

        [Fact]
        public void LineEndLine_NamesTheStationDock_Invariant()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                string line = GhostPlaybackLogic.FormatWatchedLineEndLine(
                    0, 0, "carrier", 3, null, 1200.5, 1200.0, false, true, atStationDock: true);
                Assert.Equal(
                    "unit watch: the watched line ended, holding at its end owner=0 member #0 id=carrier cycle=3 terminal=none loopUT=1200.50 endUT=1200.00 wait=past-window anchor=unresolved end=station-dock",
                    line);
                Assert.DoesNotContain("station-dock", GhostPlaybackLogic.FormatWatchedLineEndLine(
                    0, 0, "carrier", 3, null, 1200.5, 1200.0, false, false));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("97813bb6fd9b462288d98258fcff0bbd")]
        [InlineData("97813BB6-FD9B-4622-88D9-8258FCFF0BBD")]
        [InlineData("{97813bb6-fd9b-4622-88d9-8258fcff0bbd}")]
        [InlineData("85ee72ccb9e04e6cb39113fd6f1b5bac")]
        [InlineData("not-a-guid")]
        public void StationIdentity_PidMatch_IsTheStringRule(string recorded)
        {
            // With no link rows, a vessel on the recorded pid is the station exactly when the
            // standing string rule says the guids do not conclusively differ (an empty live guid
            // is unknown to the identity, so it is left out here and pinned below).
            VesselNameStore.ResetForTesting();
            var lives = new[]
            {
                new Guid("97813bb6fd9b462288d98258fcff0bbd"),
                new Guid("85ee72ccb9e04e6cb39113fd6f1b5bac"),
            };
            var station = new LiveStationIdentity(3620499050u, recorded, "Test", "test");
            foreach (Guid live in lives)
                Assert.Equal(
                    !VesselLaunchIdentity.GuidsConclusivelyDiffer(recorded, live.ToString()),
                    ResolveOne(station, 3620499050u, live) != LiveStationMatch.None);
            // An unknown or empty live guid matches on the pid.
            Assert.Equal(LiveStationMatch.Pid, ResolveOne(station, 3620499050u, null));
            Assert.Equal(LiveStationMatch.Pid, ResolveOne(station, 3620499050u, Guid.Empty));
        }

        private static LiveStationMatch ResolveOne(LiveStationIdentity station, uint pid, Guid? guid)
        {
            var vessels = new List<TestLiveVessel> { new TestLiveVessel { Pid = pid, Guid = guid } };
            return TestLiveVesselSet.Resolve(station, vessels, out _, out _);
        }

        [Fact]
        public void BodyFixedSampleUT_ClampsIntoTheShadow()
        {
            TrackSection section = ApproachSection(1199.5);
            Assert.Equal(1199.5, LoopStationAnchor.ResolveBodyFixedSampleUT(section, 1199.9));
            Assert.Equal(1100.0, LoopStationAnchor.ResolveBodyFixedSampleUT(section, 1090.0));
            Assert.Equal(1150.0, LoopStationAnchor.ResolveBodyFixedSampleUT(section, 1150.0));
            section.bodyFixedFrames = new List<TrajectoryPoint> { Offset(1100.0, 1.0, 0.0) };
            Assert.Equal(1199.9, LoopStationAnchor.ResolveBodyFixedSampleUT(section, 1199.9));
        }

        [Fact]
        public void ApproachTarget_InTheSectionAndPastItsEndUpToTheDock()
        {
            MockTrajectory carrier = ApproachCarrier(1199.5);
            var frame = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.Final, SectionIndex = 0, DockUT = 1200.0, Weight = 1.0,
            };
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1150.0, false, out var t));
            Assert.Equal(0, t.SectionIndex);
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1199.9, false, out _));
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1200.0, false, out _));
            // Past the dock, past the end with the station lost, before the section, a lead frame.
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1200.5, false, out _));
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1199.9, true, out _));
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1150.0, true, out _));
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1090.0, false, out _));
            frame.Stretch = StationApproachStretch.Lead;
            Assert.False(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 1150.0, false, out _));
        }

        // ------------------------------------------------------------------
        // Finding 1: the watch through the dock
        // ------------------------------------------------------------------

        // Members: #0 the docking ship (the carrier, [1000,1200]), #1 the merged ship and station
        // after the dock, which kept the ship's launch guid ([1200,1300], hidden while the live
        // station exists), #2 another vessel of the mission ([1000,1300]).
        private static GhostPlaybackLogic.LoopUnit WatchUnit(LoopStationApproachPlan plan, double thirdFrom = 1000.0)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1000.0, 1200.0) },
                { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(1200.0, 1300.0) },
                { 2, new GhostPlaybackLogic.LoopUnit.MemberWindow(thirdFrom, 1300.0) },
            };
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1, 2 }, 1000.0, 1300.0, 1.0e5, 1000.0, 1.0e5, windows, BiasedSchedule(),
                null, null, stationApproach: plan);
        }

        private static List<IPlaybackTrajectory> WatchTrajs()
        {
            MockTrajectory ship = Traj("carrier", 1000.0, 1200.0);
            ship.RecordedVesselGuid = ShipGuid;
            MockTrajectory merged = Traj("merged", 1200.0, 1300.0);
            merged.RecordedVesselGuid = ShipGuid;
            MockTrajectory probe = Traj("probe", 1000.0, 1300.0);
            probe.RecordedVesselGuid = ProbeGuid;
            return new List<IPlaybackTrajectory> { ship, merged, probe };
        }

        private static LoopStationApproachPlan TimingOnlyPlan() => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.TimingOnly,
            StationPid = 3620499050u,
            StationGuid = "97813bb6fd9b462288d98258fcff0bbd",
            StationName = "Station",
            CarrierIndex = 0,
            CarrierRecordingId = "carrier",
            RampStartUT = 1100.0,
            MeetingUT = 1200.0,
            HandOverEndUT = 1200.0,
            DockUT = 1200.0,
            SectionIndex = -1,
            SectionStartUT = double.NaN,
            SectionEndUT = double.NaN,
            DockBranchPointId = "bp1",
            HiddenAfterDockMembers = new[] { 1 },
        };

        /// <summary>A watch on member #0 of a station-locked unit, driven frame by frame through
        /// the unit's own hand-off and the watched member's hide (the same engine path flight
        /// watch and far watch ride).</summary>
        private sealed class DockWatch
        {
            internal readonly List<CameraActionEvent> Events = new List<CameraActionEvent>();
            internal readonly FakeStationPositioner Positioner;
            internal readonly GhostPlaybackEngine Engine;
            internal readonly GhostPlaybackLogic.LoopUnit Unit;
            internal readonly List<IPlaybackTrajectory> Trajs = WatchTrajs();
            internal readonly GhostPlaybackState State = new GhostPlaybackState { loopCycleIndex = 0 };
            internal int Watched;

            internal DockWatch(
                LoopStationApproachPlan plan, bool stationLive, bool branchResolver, double thirdFrom = 1000.0)
            {
                Positioner = new FakeStationPositioner { StationLive = stationLive };
                Unit = WatchUnit(plan, thirdFrom);
                Engine = NewEngine(Positioner, new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, Unit } },
                    new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 } }));
                Engine.OnLoopCameraAction += e => Events.Add(e);
                // The host's dock answer: the merged member, when the engine says it is live.
                if (branchResolver)
                    Engine.ResolveWatchedBranchContinuation = (index, isLive) => isLive(1) ? 1 : -1;
            }

            internal static double UT(double loopUT) => PadPeriod + (loopUT - 1000.0);

            /// <summary>The unit's hand-off for one frame; the host lands a retarget at once.</summary>
            internal void HandOff(double loopUT)
            {
                ParsekLog.ResetRateLimitsForTesting();
                int before = Events.Count;
                Engine.LogUnitTransitionIfChanged(
                    Unit, "unit-0", Trajs, loopUT, 0, UT(loopUT), false, Watched, false);
                for (int k = before; k < Events.Count; k++)
                    if (Events[k].Action == CameraActionType.UnitHandoffRetarget)
                        Watched = Events[k].Index;
            }

            /// <summary>The watched member's hide for one frame (near watch pins the cycle, far
            /// watch follows any copy, -1).</summary>
            internal void HideWatched(double loopUT, long protectedCycle)
            {
                ParsekLog.ResetRateLimitsForTesting();
                var ctx = new FrameContext
                {
                    currentUT = UT(loopUT), warpRate = 1f,
                    protectedIndex = Watched, protectedLoopCycleIndex = protectedCycle,
                };
                IPlaybackTrajectory traj = Trajs[Watched];
                Engine.HideUnitMemberOutsideWindow(
                    Watched, traj, new TrajectoryPlaybackFlags { recordingId = traj.RecordingId, chainEndUT = traj.EndUT },
                    ctx, Unit, "unit-0", GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow,
                    loopUT, traj.StartUT, traj.EndUT,
                    hiddenForDescentHandoff: false, hiddenAfterLanding: false, boundarySecondaryLive: false, 0, 0,
                    suppressGhosts: false, suppressVisualFx: true, state: State, ghostActive: true,
                    unitCycle: 0, trajectories: Trajs);
            }

            internal bool Retargeted => Events.Exists(e => e.Action == CameraActionType.UnitHandoffRetarget);
            internal bool HoldAsked => Events.Exists(e => e.Action == CameraActionType.EndHoldStart && e.Index == 0);
        }

        // Fails if: the hand-off moves the camera to the merged member the station approach rule
        // hides (the camera then sits on an invisible ghost), or the end hold is not asked.
        [Theory]
        [InlineData(0L, true)]
        [InlineData(0L, false)]
        [InlineData(-1L, true)]
        [InlineData(-1L, false)]
        public void LiveApproach_WatchOnTheShip_EndsAtTheDock(long protectedCycle, bool branchResolver)
        {
            var w = new DockWatch(EnginePlan(), stationLive: true, branchResolver: branchResolver);
            w.HandOff(1150.0);
            w.HandOff(1201.0);
            Assert.False(w.Retargeted);
            Assert.Equal(0, w.Watched);

            w.HideWatched(1201.0, protectedCycle);
            Assert.True(w.HoldAsked);
            Assert.True(w.Engine.IsUnitLineEndHeld(0));
            // catches: the camera and the drone left at a spot in the air while the station flies on.
            Assert.True(w.Engine.TryGetStationDockLineEnd(0, out LoopStationApproachPlan dockedAt, out _));
            Assert.Same(w.Unit.StationApproachOf(0), dockedAt);
            Assert.False(w.Engine.TryGetStationDockLineEnd(1, out _, out _));
            Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                && l.Contains("the watched line ended, holding at its end owner=0 member #0 id=carrier")
                && l.Contains("wait=past-window") && l.Contains("end=station-dock"));

            // The next frames neither hand off nor ask again.
            w.Events.Clear();
            w.HandOff(1210.0);
            w.HideWatched(1210.0, GhostPlaybackEngine.WatchHoldCycleIndex);
            Assert.False(w.Retargeted);
            Assert.False(w.HoldAsked);
        }

        // Fails if: the ship is drawn again after its undock under the same launch guid, and the watch
        // stays on its hidden ghost through the whole docked stretch with no end to it.
        [Fact]
        public void LiveApproach_TheShipFliesOnAfterItsUndock_WatchEndsAtTheDock()
        {
            var w = new DockWatch(EnginePlan(), stationLive: true, branchResolver: true, thirdFrom: 1250.0);
            MockTrajectory on = Traj("ship-on", 1250.0, 1300.0);
            on.RecordedVesselGuid = ShipGuid;
            w.Trajs[2] = on;
            w.HandOff(1150.0);
            w.HandOff(1201.0);
            Assert.False(w.Retargeted);
            w.HideWatched(1201.0, 0L);
            Assert.True(w.HoldAsked);
        }

        // The control: with no live station nothing is hidden, so the watch follows the merged
        // member as before (the dock's ordinary hand-off) and no end hold is asked.
        [Theory]
        [InlineData(0L, true)]
        [InlineData(-1L, false)]
        public void LiveApproach_StationGone_WatchFollowsTheMergedShip(long protectedCycle, bool branchResolver)
        {
            var w = new DockWatch(EnginePlan(), stationLive: false, branchResolver: branchResolver);
            w.HandOff(1150.0);
            w.HandOff(1201.0);
            Assert.True(w.Retargeted);
            Assert.Equal(1, w.Watched);
            Assert.False(w.HoldAsked);

            // Had the hand-off not landed, the watched ship keeps alive (its line goes on).
            var w2 = new DockWatch(EnginePlan(), stationLive: false, branchResolver: branchResolver);
            w2.HideWatched(1201.0, protectedCycle);
            Assert.False(w2.HoldAsked);
            Assert.False(w2.Engine.IsUnitLineEndHeld(0));
        }

        // Fails if: a watched ship that docked with a replay of its station is lost at the undock, and the camera stays with the
        // station. A player who watched the station stays with it.
        [Theory]
        [InlineData(false, 2)]
        [InlineData(true, 3)]
        public void DockedWithARecordedStation_WatchGoesOnWithTheShipThatLeaves(bool watchedTheStation, int goesTo)
        {
            LoopStationApproachPlan plan = EnginePlan();
            plan.AsRecorded = true;
            plan.HiddenAfterDockMembers = new[] { 1, 3 };
            plan.DockedHoldNextIndex = 2;
            plan.DockedHoldEndUT = 1250.0;
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1000.0, 1200.0) },
                { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(1200.0, 1250.0) },
                { 2, new GhostPlaybackLogic.LoopUnit.MemberWindow(1250.0, 1300.0) },
                { 3, new GhostPlaybackLogic.LoopUnit.MemberWindow(1250.0, 1300.0) },
            };
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1, 2, 3 }, 1000.0, 1300.0, 1.0e5, 1000.0, 1.0e5, windows, BiasedSchedule(), null, null, stationApproach: plan);
            GhostPlaybackEngine engine = NewEngine(new FakeStationPositioner { StationLive = true }, new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 }, { 3, 0 } }));
            // The host goes on with the station: after an undock its guid is the one of the docked pair.
            engine.ResolveWatchedBranchContinuation = (index, isLive) => index == 1 && isLive(3) ? 3 : -1;
            engine.WatchesVessel = guid => watchedTheStation && guid == plan.StationGuid;
            var trajs = new List<IPlaybackTrajectory>
            {
                Traj("carrier", 1000.0, 1200.0), Traj("merged", 1200.0, 1250.0), Traj("ship-on", 1250.0, 1300.0), Traj("station-on", 1250.0, 1300.0),
            };
            int watched = 1;
            engine.OnLoopCameraAction += e => watched = e.Action == CameraActionType.UnitHandoffRetarget ? e.Index : watched;
            foreach (double ut in new[] { 1240.0, 1251.0 })
                engine.LogUnitTransitionIfChanged(unit, "unit-0", trajs, ut, 0, DockWatch.UT(ut), false, watched, false);
            Assert.Equal(goesTo, watched);
        }

        // Fails if: a timing-only ship that docked early (hidden inside its window) leaves the
        // camera on its hidden ghost until the window end, or the hand-off moves it to the hidden
        // merged member afterwards.
        [Theory]
        [InlineData(0L)]
        [InlineData(-1L)]
        public void TimingOnly_DockedEarly_WatchEndsAtTheDock(long protectedCycle)
        {
            var w = new DockWatch(TimingOnlyPlan(), stationLive: true, branchResolver: true);
            Assert.True(w.Engine.IsUnitMemberHiddenByStationApproach(w.Unit, 0, DockWatch.UT(1198.0), 1198.0));
            Assert.False(w.Engine.IsUnitMemberHiddenByStationApproach(w.Unit, 0, DockWatch.UT(1150.0), 1150.0));

            w.HandOff(1150.0);
            w.HandOff(1198.0);
            Assert.False(w.Retargeted);
            w.HideWatched(1198.0, protectedCycle);
            Assert.True(w.HoldAsked);
            Assert.Contains(logLines, l => l.Contains("end=station-dock") && l.Contains("loopUT=1198.00"));

            w.HandOff(1201.0);
            Assert.False(w.Retargeted);
        }

        // With the station gone a timing-only ship is not hidden early: it holds at its recorded
        // dock spot to its window end and the watch follows the merged ship as recorded.
        [Fact]
        public void TimingOnly_StationGone_NoEarlyHide_WatchFollowsTheMergedShip()
        {
            var w = new DockWatch(TimingOnlyPlan(), stationLive: false, branchResolver: true);
            Assert.False(w.Engine.IsUnitMemberHiddenByStationApproach(w.Unit, 0, DockWatch.UT(1198.0), 1198.0));
            w.HandOff(1150.0);
            w.HandOff(1198.0);
            Assert.False(w.Retargeted);
            w.HandOff(1201.0);
            Assert.True(w.Retargeted);
            Assert.Equal(1, w.Watched);
        }

        [UnityEntryFact]
        public void TimingOnly_EngineHidesTheDockedShipOnlyWhileTheStationIsLive()
        {
            foreach (bool live in new[] { true, false })
            {
                logLines.Clear();
                var positioner = new FakeStationPositioner { StationLive = live };
                GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), TimingOnlyPlan()));
                var carrier = Traj("carrier", 1000.0, 1200.0);
                var merged = Traj("merged", 1200.0, 1300.0);
                var trajs = new List<IPlaybackTrajectory> { carrier, merged };
                Drive(engine, 0, carrier, trajs, 1150.0);
                Drive(engine, 0, carrier, trajs, 1198.0);
                bool hid = ApproachLines().Exists(l => l.Contains("dock reached: member=#0")
                    && l.Contains("origin=skewed-clock"));
                Assert.Equal(live, hid);
            }
        }

        // ------------------------------------------------------------------
        // Finding 2 and the live-station draw through the engine
        // ------------------------------------------------------------------

        private static readonly Vector3d PortOffset = new Vector3d(2.0, 0.0, 0.0);

        // Recorded station at the origin: the ship closes from 600 m to the port, 2 m off.
        private static TrackSection ApproachSection(double endUT)
        {
            var frames = new List<TrajectoryPoint>();
            var shadow = new List<TrajectoryPoint>();
            for (int k = 0; k <= 10; k++)
            {
                double ut = 1100.0 + (endUT - 1100.0) * k / 10.0;
                double x = 600.0 + (PortOffset.x - 600.0) * k / 10.0;
                frames.Add(Offset(ut, x, 0.0));
                shadow.Add(Offset(ut, x, 0.0));
            }
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                anchorVesselId = 3620499050u,
                startUT = 1100.0,
                endUT = endUT,
                frames = frames,
                bodyFixedFrames = shadow,
            };
        }

        private static MockTrajectory ApproachCarrier(double sectionEndUT, string id = "carrier")
        {
            MockTrajectory t = Traj(id, 1000.0, 1200.0);
            t.TrackSections = new List<TrackSection> { ApproachSection(sectionEndUT) };
            return t;
        }

        private static GhostPlaybackLogic.LoopUnit ApproachUnit(double sectionEndUT)
        {
            LoopStationApproachPlan plan = EnginePlan();
            plan.SectionEndUT = sectionEndUT;
            Assert.True(UnitSet(BiasedSchedule(), plan).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            return unit;
        }

        private static bool DrawCarrier(GhostPlaybackEngine engine, IPlaybackTrajectory traj,
            in GhostPlaybackLogic.LoopUnit unit, double loopUT, out LoopStationApproachFrame frame)
        {
            ParsekLog.ResetRateLimitsForTesting();
            var ctx = new FrameContext
            {
                currentUT = PadPeriod + (loopUT - 1000.0), warpRate = 1f,
                protectedIndex = -1, protectedLoopCycleIndex = -1,
            };
            return engine.DrawStationApproachCarrierForTesting(
                0, traj, unit, ctx, 0, loopUT, new GhostPlaybackState { loopCycleIndex = 0 }, out frame);
        }

        // Fails if: a final frame past the section's end (the section ends 0.5 s before the dock)
        // leaves the live station and snaps to the recorded track 500 m away.
        [Fact]
        public void PastTheSectionEnd_FinalFrame_StaysOnTheLiveStationsPort()
        {
            var positioner = new FakeStationPositioner { LiveStationPosition = new Vector3d(500.0, 0.0, 0.0) };
            GhostPlaybackLogic.LoopUnit unit = ApproachUnit(1199.5);
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), unit.StationApproach));
            MockTrajectory carrier = ApproachCarrier(1199.5);

            Assert.True(DrawCarrier(engine, carrier, unit, 1199.9, out LoopStationApproachFrame frame));
            Assert.Equal(StationApproachStretch.Final, frame.Stretch);
            Assert.True(frame.PositionUT > 1199.5 && frame.PositionUT <= 1200.0, frame.PositionUT.ToString("R"));
            Assert.Single(positioner.Draws);
            Assert.Equal(0, positioner.DrawSections[0]);
            Vector3d port = positioner.LiveStationPosition + PortOffset;
            Assert.True((positioner.DrawnPosition - port).magnitude < 1e-6,
                "drawn " + positioner.DrawnPosition + " port " + port);
        }

        // Fails if: hand-over or final frames bypass the live-station positioning, or a station lost
        // mid-cycle keeps the blend (or keeps the past-end frames) instead of the recorded track.
        [Fact]
        public void HandOverAndFinal_GoThroughTheLiveStation_StationLostFallsBack()
        {
            var positioner = new FakeStationPositioner { LiveStationPosition = new Vector3d(500.0, 0.0, 0.0) };
            GhostPlaybackLogic.LoopUnit unit = ApproachUnit(1199.5);
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), unit.StationApproach));
            MockTrajectory carrier = ApproachCarrier(1199.5);

            // A lead frame never reaches the station positioning.
            Assert.False(DrawCarrier(engine, carrier, unit, 1050.0, out LoopStationApproachFrame lead));
            Assert.Equal(StationApproachStretch.Lead, lead.Stretch);
            Assert.Empty(positioner.Draws);

            Assert.True(DrawCarrier(engine, carrier, unit, 1120.0, out LoopStationApproachFrame handOver));
            Assert.Equal(StationApproachStretch.HandOver, handOver.Stretch);
            Assert.True(DrawCarrier(engine, carrier, unit, 1170.0, out LoopStationApproachFrame final));
            Assert.Equal(StationApproachStretch.Final, final.Stretch);
            Assert.Equal(2, positioner.Draws.Count);
            Assert.Equal(StationApproachStretch.HandOver, positioner.Draws[0].Stretch);
            Assert.True(positioner.Draws[0].Weight > 0.0 && positioner.Draws[0].Weight < 1.0);
            Assert.Equal(1.0, positioner.Draws[1].Weight);
            Assert.All(positioner.DrawSections, s => Assert.Equal(0, s));

            // The station goes: the positioner reports it not live on a live frame.
            positioner.StationLive = false;
            Assert.True(DrawCarrier(engine, carrier, unit, 1175.0, out _));
            Assert.True(engine.StationApproachRuntimeForTesting["carrier"].StationLost);
            Assert.Contains(ApproachLines(), l => l.Contains("station lost mid-cycle: member=#0"));

            // Back in view or not, the rest of this cycle draws the body-fixed shadow (weight 0),
            // and a frame past the section's end is left to the recorded track.
            positioner.StationLive = true;
            Assert.True(DrawCarrier(engine, carrier, unit, 1180.0, out _));
            Assert.Equal(0.0, positioner.Draws[positioner.Draws.Count - 1].Weight);
            int draws = positioner.Draws.Count;
            Assert.False(DrawCarrier(engine, carrier, unit, 1199.9, out _));
            Assert.Equal(draws, positioner.Draws.Count);
        }

        // Fails if: the runtime is keyed by committed index, so another recording shifted onto the
        // carrier's index inherits the carrier's lost station (and draws with weight 0).
        [Fact]
        public void Runtime_KeyedByRecordingId_AShiftedRecordingKeepsItsOwnState()
        {
            var positioner = new FakeStationPositioner { LiveStationPosition = new Vector3d(500.0, 0.0, 0.0) };
            GhostPlaybackLogic.LoopUnit unit = ApproachUnit(1199.5);
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), unit.StationApproach));
            MockTrajectory carrier = ApproachCarrier(1199.5);
            MockTrajectory other = ApproachCarrier(1199.5, "other");

            positioner.StationLive = false;
            Assert.True(DrawCarrier(engine, carrier, unit, 1170.0, out _));
            Assert.True(engine.StationApproachRuntimeForTesting["carrier"].StationLost);

            positioner.StationLive = true;
            Assert.True(DrawCarrier(engine, other, unit, 1171.0, out _));
            Assert.Equal(1.0, positioner.Draws[positioner.Draws.Count - 1].Weight);
            Assert.False(engine.StationApproachRuntimeForTesting["other"].StationLost);
            Assert.True(engine.StationApproachRuntimeForTesting["carrier"].StationLost);
        }
    }
}
