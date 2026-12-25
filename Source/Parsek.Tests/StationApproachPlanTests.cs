using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security;
using Parsek.Reaim;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // Looped station dock step 5 (todo LOOPED-DOCK-LIVE-STATION): the plan a station-locked mission
    // unit carries for the ship that docks with the station outside the mission
    // (StationApproachPlanBuilder), and the flight engine driving it through a loop cycle (the
    // stretch sequence, the dock end rule, the after-dock hide and the no-plan identity).
    [Collection("Sequential")]
    public partial class StationApproachPlanTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public StationApproachPlanTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // The plan builder
        // ------------------------------------------------------------------

        private static StationLockResult Locked(double lead = 50.0, string guid = StationMeetingDiagnosticTests.StationGuid)
            => new StationLockResult
            {
                State = StationLockState.Locked,
                HaveCandidate = true,
                Candidate = new StationMeetingCandidate
                {
                    StationPid = StationMeetingDiagnosticTests.StationPid,
                    StationGuid = guid,
                },
                LeadSeconds = lead,
                ToleranceSeconds = 16.0,
                BiasSeconds = 0.0,
            };

        private static MissionRelaunchSchedule StationLockedSchedule()
            => new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0, null,
                new StationLockScheduleInput { StationGroup = StationScheduleGroup.Anchor, StationIndex = -1 });

        private static TrajectoryPoint Offset(double ut, double x, double z)
            => new TrajectoryPoint
            {
                ut = ut, latitude = x, longitude = 0.0, altitude = z,
                rotation = new Quaternion(0f, 0f, 0f, 1f), bodyName = "Kerbin",
            };

        // A foreign-anchored Relative section of the chaser, anchored to the station, 180..200.
        private static void AddApproachSection(Recording chaser, string anchorGuid)
        {
            chaser.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                anchorVesselId = StationMeetingDiagnosticTests.StationPid,
                startUT = 180.0,
                endUT = StationMeetingDiagnosticTests.DockUT,
                frames = new List<TrajectoryPoint>
                {
                    Offset(180.0, 3000.0, 4000.0), Offset(190.0, 1500.0, 2000.0), Offset(200.0, 600.0, 800.0),
                },
                bodyFixedFrames = new List<TrajectoryPoint> { Offset(180.0, 0.1, 80000.0), Offset(200.0, 0.2, 80000.0) },
            });
            chaser.ForeignAnchors = new List<ForeignAnchorRecord>
            {
                new ForeignAnchorRecord
                {
                    Pid = StationMeetingDiagnosticTests.StationPid, Guid = anchorGuid, Name = "Station", FirstUT = 180.0,
                },
            };
        }

        [Fact]
        public void Plan_DockWithoutStationSection_IsTimingOnly()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));

            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, StationLockedSchedule(), out string reason);

            Assert.NotNull(plan);
            Assert.Null(reason);
            Assert.Equal(StationApproachMode.TimingOnly, plan.Mode);
            Assert.Equal(0, plan.CarrierIndex);
            Assert.Equal("a", plan.CarrierRecordingId);
            Assert.Equal(StationMeetingDiagnosticTests.StationPid, plan.StationPid);
            Assert.Equal(StationMeetingDiagnosticTests.StationGuid, plan.StationGuid);
            Assert.Equal(200.0, plan.DockUT, 9);
            Assert.Equal(200.0, plan.MeetingUT, 9);
            Assert.Equal(150.0, plan.RampStartUT, 9);
            Assert.Equal("bp1", plan.DockBranchPointId);
            Assert.Equal(new[] { 1 }, plan.HiddenAfterDockMembers);
            Assert.True(plan.IsHiddenAfterDock(1));
            Assert.False(plan.IsHiddenAfterDock(0));

            // A lead longer than the window: the ramp starts at the window's start.
            LoopStationApproachPlan longLead = StationApproachPlanBuilder.TryBuild(
                Locked(lead: 500.0), tree, windows, committed, StationLockedSchedule(), out _);
            Assert.Equal(100.0, longLead.RampStartUT, 9);
        }

        [Fact]
        public void Plan_StationSection_IsLiveApproach()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            AddApproachSection(committed[0], StationMeetingDiagnosticTests.StationGuid);
            var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));

            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, StationLockedSchedule(), out _);

            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.Equal(1, plan.SectionIndex);
            Assert.Equal(180.0, plan.MeetingUT, 9);
            Assert.Equal(180.0, plan.SectionStartUT, 9);
            Assert.Equal(200.0, plan.SectionEndUT, 9);
            Assert.Equal(130.0, plan.RampStartUT, 9);
            Assert.Equal("Station", plan.StationName);
            // No frame comes within 200 m: the hand-over runs to the section end, capped at the dock.
            Assert.Equal(200.0, plan.HandOverEndUT, 9);
        }

        [Fact]
        public void Plan_SectionAnchoredToADifferentLaunch_IsTimingOnly()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            AddApproachSection(committed[0], "ffff0000ffff0000ffff0000ffff0000");
            var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));

            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, StationLockedSchedule(), out _);

            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.TimingOnly, plan.Mode);
            Assert.Equal(-1, StationApproachPlanBuilder.FindApproachSection(
                committed[0], windows[0], StationMeetingDiagnosticTests.StationPid,
                StationMeetingDiagnosticTests.StationGuid, 200.0));
        }

        [Fact]
        public void Plan_NotLockedOrNoStationSchedule_IsNull()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            var windows = StationMeetingDiagnosticTests.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));

            StationLockResult notMatched = Locked();
            notMatched.State = StationLockState.NotMatched;
            Assert.Null(StationApproachPlanBuilder.TryBuild(
                notMatched, tree, windows, committed, StationLockedSchedule(), out string r1));
            Assert.Contains("NotMatched", r1);

            var plain = new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0);
            Assert.False(plain.IsStationLocked);
            Assert.Null(StationApproachPlanBuilder.TryBuild(
                Locked(), tree, windows, committed, plain, out string r2));
            Assert.Equal("no station-locked schedule", r2);

            // A lock on another station: no dock with it in a member window.
            StationLockResult other = Locked();
            other.Candidate.StationPid = 5u;
            other.Candidate.StationGuid = "ffff0000ffff0000ffff0000ffff0000";
            Assert.Null(StationApproachPlanBuilder.TryBuild(
                other, tree, windows, committed, StationLockedSchedule(), out string r3));
            Assert.Contains("no Dock branch point", r3);

            // The dock at the very start of the window leaves no lead stretch.
            var noLead = StationMeetingDiagnosticTests.Windows((0, 200.0, 200.0), (1, 200.0, 300.0));
            Assert.Null(StationApproachPlanBuilder.TryBuild(
                Locked(), tree, noLead, committed, StationLockedSchedule(), out string r4));
            Assert.Equal("no lead stretch before the meeting instant", r4);
        }

        [Fact]
        public void Plan_AfterDockMembers_FollowChainsAndBranches()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            // "c": the merged ship's next chain piece; "d": a child of "c"'s own branch point;
            // "e": an unrelated member that is not drawn from the dock.
            Recording c = StationMeetingDiagnosticTests.Leg("c", StationMeetingDiagnosticTests.StationPid, 300.0, 400.0);
            c.ChainIndex = 1;
            c.ChildBranchPointId = "bp2";
            Recording d = StationMeetingDiagnosticTests.Leg("d", 222u, 400.0, 500.0);
            d.ChainId = "D";
            Recording e = StationMeetingDiagnosticTests.Leg("e", 333u, 100.0, 500.0);
            e.ChainId = "E";
            tree.Recordings["c"] = c;
            tree.Recordings["d"] = d;
            tree.Recordings["e"] = e;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp2", Type = BranchPointType.Undock, UT = 400.0,
                ParentRecordingIds = new List<string> { "c" },
                ChildRecordingIds = new List<string> { "d" },
            });
            committed.Add(c);
            committed.Add(d);
            committed.Add(e);
            var windows = StationMeetingDiagnosticTests.Windows(
                (0, 100.0, 200.0), (1, 200.0, 300.0), (2, 300.0, 400.0), (3, 400.0, 500.0), (4, 100.0, 500.0));

            // catches: a ship that stays invisible after its undock from the live station it is
            // timed to. Only the docked stretch is left undrawn.
            Assert.Equal(new[] { 1, 2 }, StationApproachPlanBuilder.CollectAfterDockMembers(
                tree, "bp1", windows, committed, 0, StationMeetingDiagnosticTests.StationPid));
            Assert.Empty(StationApproachPlanBuilder.CollectAfterDockMembers(
                tree, "nope", windows, committed, 0, StationMeetingDiagnosticTests.StationPid));
        }

        // catches: the docked pair drawn beside the live station from the moment a kerbal goes out of
        // it or another ship joins it, when the pair kept the ship's identity.
        [Theory]
        [InlineData(BranchPointType.EVA, true)]
        [InlineData(BranchPointType.Board, true)]
        [InlineData(BranchPointType.Dock, true)]
        [InlineData(BranchPointType.Undock, false)]
        [InlineData(BranchPointType.JointBreak, false)]
        public void Plan_AfterDockMembers_ADockedPairSplitByAKerbal_StaysHidden(BranchPointType type, bool hidden)
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(
                StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            Recording pair = tree.Recordings["b"];
            pair.VesselPersistentId = 77;
            pair.ChildBranchPointId = "bp2";
            var on = new Recording { RecordingId = "on", TreeId = tree.Id, VesselPersistentId = 77 };
            var kerbal = new Recording { RecordingId = "kerbal", TreeId = tree.Id, VesselPersistentId = 78 };
            tree.Recordings["on"] = on;
            tree.Recordings["kerbal"] = kerbal;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp2", Type = type, UT = 300.0,
                ParentRecordingIds = new List<string> { "b" },
                ChildRecordingIds = new List<string> { "on", "kerbal" },
            });
            committed.Add(on);
            committed.Add(kerbal);
            var windows = StationMeetingDiagnosticTests.Windows(
                (0, 100.0, 200.0), (1, 200.0, 300.0), (2, 300.0, 400.0), (3, 300.0, 400.0));

            int[] members = StationApproachPlanBuilder.CollectAfterDockMembers(
                tree, "bp1", windows, committed, 0, StationMeetingDiagnosticTests.StationPid);

            Assert.Contains(1, members);
            Assert.Equal(hidden, members.Contains(2));
            Assert.Equal(type == BranchPointType.Board || type == BranchPointType.Dock, members.Contains(3));
        }

        // catches: the station drawn beside the live one between two docks at it, or in the second
        // docked stretch (both kept its identity), or the ship left out on its own legs.
        [Fact]
        public void Plan_AfterDockMembers_TwoDocksAtTheStation_OnlyTheShipsOwnLegsAreDrawn()
        {
            RecordingTree tree = Logistics.RouteIntermediateStopRenderTests.BuildTwoDocksAtBThenCTree("t-after-redock");
            var committed = new List<Recording>(tree.Recordings.Values);
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < committed.Count; i++)
                windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(committed[i].StartUT, committed[i].EndUT);

            var hidden = new HashSet<string>();
            foreach (int i in StationApproachPlanBuilder.CollectAfterDockMembers(
                         tree, "bp-dock1", windows, committed, 0, stationPid: 2))
                hidden.Add(committed[i].RecordingId);

            Assert.Equal(new HashSet<string> { "stack1", "stationB", "stack2", "stationB2" }, hidden);
        }

        // ------------------------------------------------------------------
        // The engine: one cycle of a live-approach carrier
        // ------------------------------------------------------------------

        private const double PadPeriod = 21600.0;
        private const double StationPeriod = 2000.0;
        private const double StationTol = StationPeriod * 3.0 / 360.0;

        private sealed class PadBodies : IBodyInfo
        {
            public double RotationPeriod(string bodyName) => bodyName == "Kerbin" ? PadPeriod : double.NaN;
            public double OrbitPeriod(string bodyName) => double.NaN;
            public string ReferenceBodyName(string bodyName) => null;
            public double SoiRadius(string bodyName) => 8.4e7;
            public double Radius(string bodyName) => 6.0e5;
            public double OrbitalVelocity(string bodyName) => 9285.0;
            public double GravParameter(string bodyName) => bodyName == "Kerbin" ? 3.5316e12 : double.NaN;
            public bool TryGetVesselOrbit(
                uint vesselPid, string recordedVesselGuid,
                out double periodSeconds, out string orbitBodyName)
            {
                periodSeconds = double.NaN;
                orbitBodyName = null;
                return false;
            }
        }

        // The StationPhaseBiasTests pad + 2000 s station locked with bias 405: first launch at UT
        // 21600 with a +5 s leftover (the ghost is 5 s late).
        private static MissionRelaunchSchedule BiasedSchedule()
        {
            var constraints = new List<PhaseConstraint>
            {
                new PhaseConstraint
                {
                    Kind = ConstraintKind.Rotation, BodyName = "Kerbin",
                    PeriodSeconds = PadPeriod, PhaseOffsetSeconds = 0.0,
                },
                new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                    PeriodSeconds = StationPeriod, PhaseOffsetSeconds = 1500.0,
                    AnchorVesselPid = 42,
                    StationLocked = true,
                    LivePhaseBiasSeconds = 405.0,
                    StationToleranceSeconds = StationTol,
                },
            };
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new PadBodies(),
                out MissionRelaunchSchedule sched, 0.0, "Kerbin",
                TransitedBodyRotationMode.Tight, null));
            Assert.Equal(PadPeriod, sched.FirstLaunchUT, 6);
            Assert.True(sched.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(5.0, leftover, 6);
            return sched;
        }

        private sealed class FakeStationPositioner : IGhostPositioner, IStationApproachPositioner
        {
            internal bool StationLive = true;
            internal int LiveQueries;

            internal int OwnPathDraws;
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => OwnPathDraws++;
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = double.NaN;
                bracketAfterUT = double.NaN;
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

            // A straight world with the recorded station at the origin: the section's body-fixed
            // shadow and its anchor-local offsets are the same vectors there, and the live station
            // sits at LiveStationPosition (no rotation).
            internal readonly List<LoopStationApproachFrame> Draws = new List<LoopStationApproachFrame>();
            internal readonly List<int> DrawSections = new List<int>();
            internal readonly List<int> ShadowSections = new List<int>();
            internal Vector3d LiveStationPosition;
            internal Vector3d DrawnPosition;

            public bool TryPositionStationApproach(int index, IPlaybackTrajectory traj, GhostPlaybackState state,
                in LoopStationApproachFrame frame, int sectionIndex, TrackSection section, out StationApproachMeasure measure)
            {
                Draws.Add(frame);
                DrawSections.Add(sectionIndex);
                measure = new StationApproachMeasure
                {
                    DistanceMeters = double.NaN, RecordedOffsetMeters = double.NaN, HandOverGapMeters = double.NaN,
                };
                // The production positioner's reads: the shadow sample and the recorded offset
                // across the approach run, never only the piece the dispatch handed over.
                if (!LoopStationAnchor.TryResolveRunBodyFixedSample(
                        traj.TrackSections, frame.SectionIndex, frame.RunLastSectionIndex, frame.PositionUT,
                        out int shadowIndex, out double sampleUT))
                    return false;
                ShadowSections.Add(shadowIndex);
                if (!LoopStationAnchor.TryInterpolateRelativeOffset(
                        traj.TrackSections[shadowIndex].bodyFixedFrames, sampleUT, out Vector3d bodyFixed, out _)
                    || !LoopStationAnchor.TryInterpolateRunOffset(
                        traj.TrackSections, frame.SectionIndex, frame.RunLastSectionIndex, frame.PositionUT,
                        out Vector3d offset, out _))
                    return false;
                measure.HasRecordedOffset = true;
                measure.RecordedOffset = offset;
                measure.RecordedOffsetMeters = offset.magnitude;
                if (!StationLive)
                {
                    DrawnPosition = bodyFixed;
                    return true;
                }
                DrawnPosition = LoopStationAnchor.BlendPosition(bodyFixed, LiveStationPosition + offset, frame.Weight);
                measure.StationLive = true;
                measure.RelativeToStation = DrawnPosition - LiveStationPosition;
                measure.DistanceMeters = measure.RelativeToStation.magnitude;
                return true;
            }
            public bool TryMeasureStation(uint stationPid, string stationGuid, GhostPlaybackState state, out StationApproachMeasure measure)
            {
                measure = default;
                return false;
            }

            // A re-anchored frame: the ordinary draw stands at OrdinaryPosition; the blend moves
            // it toward the live station plus the re-anchored offset (no rotation in this world).
            internal readonly List<LoopStationApproachFrame> ReanchoredDraws = new List<LoopStationApproachFrame>();
            internal Vector3d OrdinaryPosition;
            // The station is there, its pose could not be read this frame.
            internal bool PoseNotReadYet;

            public bool TryBlendReanchoredStationApproach(int index, IPlaybackTrajectory traj, GhostPlaybackState state,
                in LoopStationApproachFrame frame, out StationApproachMeasure measure)
            {
                ReanchoredDraws.Add(frame);
                measure = new StationApproachMeasure
                {
                    DistanceMeters = double.NaN, RecordedOffsetMeters = double.NaN, HandOverGapMeters = double.NaN,
                };
                if (!frame.IsReanchored)
                    return false;
                if (!StationLive || PoseNotReadYet)
                {
                    DrawnPosition = OrdinaryPosition;
                    return true;
                }
                if (!LoopStationAnchor.TryInterpolateRelativeOffset(
                        frame.ReanchoredFrames, frame.PositionUT, out Vector3d offset, out _))
                    return false;
                measure.HasRecordedOffset = true;
                measure.RecordedOffset = offset;
                measure.RecordedOffsetMeters = offset.magnitude;
                DrawnPosition = LoopStationAnchor.BlendPosition(OrdinaryPosition, LiveStationPosition + offset, frame.Weight);
                measure.StationLive = true;
                measure.RelativeToStation = DrawnPosition - LiveStationPosition;
                measure.DistanceMeters = measure.RelativeToStation.magnitude;
                return true;
            }
            // When set, the station's liveness is resolved the production way: LiveStationIdentity
            // over these live vessels (guid, link row, pid).
            internal List<TestLiveVessel> LiveVessels;
            private readonly LiveStationIdentityCache identities =
                new LiveStationIdentityCache(LoopStationAnchor.Tag, "test");

            public bool IsStationLive(uint stationPid, string stationGuid)
            {
                LiveQueries++;
                if (LiveVessels != null)
                    return TestLiveVesselSet.Resolve(
                        identities.For(stationPid, stationGuid),
                        LiveVessels, out _, out _) != LiveStationMatch.None;
                return StationLive;
            }
        }

        private static LoopStationApproachPlan EnginePlan() => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.LiveApproach,
            StationPid = 3620499050u,
            StationGuid = "97813bb6fd9b462288d98258fcff0bbd",
            StationName = "Station",
            CarrierIndex = 0,
            CarrierRecordingId = "carrier",
            RampStartUT = 1000.0,
            MeetingUT = 1100.0,
            HandOverEndUT = 1150.0,
            DockUT = 1200.0,
            SectionIndex = 0,
            SectionStartUT = 1100.0,
            SectionEndUT = 1200.0,
            DockBranchPointId = "bp1",
            HiddenAfterDockMembers = new[] { 1 },
        };

        private static GhostPlaybackLogic.LoopUnitSet UnitSet(MissionRelaunchSchedule schedule, LoopStationApproachPlan plan)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1000.0, 1200.0) },
                { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(1200.0, 1300.0) },
            };
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1 }, 1000.0, 1300.0, 1.0e5, 1000.0, 1.0e5, windows, schedule,
                null, null, stationApproach: plan);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 } });
        }

        private static MockTrajectory Traj(string id, double start, double end)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            t.VesselName = "V-" + id;
            return t;
        }

        private static GhostPlaybackEngine NewEngine(FakeStationPositioner positioner, GhostPlaybackLogic.LoopUnitSet set)
        {
            var engine = new GhostPlaybackEngine(positioner);
            engine.SetLoopUnits(set);
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            // The frame's spawn budget is spent, so a render defers its ghost build (no Unity).
            while (engine.FrameSpawnCountForTesting < GhostPlayback.MaxSpawnsPerFrame)
                engine.IncrementFrameSpawnCountForTesting();
            return engine;
        }

        private static bool IsHeadlessUnityRefusal(Exception ex)
            => ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException;

        // The schedule's first launch is UT 21600 at span start 1000: loopUT L is UT 21600 + (L - 1000).
        private void Drive(GhostPlaybackEngine engine, int i, IPlaybackTrajectory traj,
            IReadOnlyList<IPlaybackTrajectory> trajs, double loopUT)
            => DriveAt(engine, i, traj, trajs, PadPeriod + (loopUT - 1000.0));

        private void DriveAt(GhostPlaybackEngine engine, int i, IPlaybackTrajectory traj,
            IReadOnlyList<IPlaybackTrajectory> trajs, double currentUT)
        {
            ParsekLog.ResetRateLimitsForTesting();
            var ctx = new FrameContext { currentUT = currentUT, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 };
            GhostPlaybackState state = null;
            bool ghostActive = false;
            bool hasPoints = traj.Points != null && traj.Points.Count > 0;
            try
            {
                engine.UpdateUnitMemberPlaybackForTesting(
                    i, traj, new TrajectoryPlaybackFlags { recordingId = traj.RecordingId, chainEndUT = traj.EndUT },
                    ctx, trajs, false, true, hasPoints,
                    ref state, ref ghostActive);
            }
            catch (Exception ex) when (IsHeadlessUnityRefusal(ex))
            {
            }
        }

        private List<string> ApproachLines()
            => logLines.FindAll(l => l.Contains("[" + LoopStationAnchor.Tag + "]"));

        [UnityEntryFact]
        public void Engine_LiveApproachCycle_WalksTheStretchesAndEndsAtTheDock()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1050.0);
            Drive(engine, 0, carrier, trajs, 1099.0);
            Drive(engine, 0, carrier, trajs, 1160.0);
            Drive(engine, 0, carrier, trajs, 1250.0);

            List<string> lines = ApproachLines();
            string all = string.Join("\n", lines);
            // The +5 s leftover is clamped to the lead's rate limit (0.05 * 100 / 1.55 = 3.226 s).
            Assert.True(lines.Exists(l => l.Contains("stretch None->Lead member=#0") && l.Contains("cycle=0")
                && l.Contains("mode=LiveApproach") && l.Contains("leftover=5.000")
                && l.Contains("applied=3.226") && l.Contains(" clamped")), all);
            Assert.True(lines.Exists(l => l.Contains("stretch Lead->HandOver member=#0") && l.Contains("loopUT=1099.00")
                && l.Contains("positionUT=1102.23")), all);
            Assert.True(lines.Exists(l => l.Contains("stretch HandOver->Final member=#0")), all);
            Assert.True(lines.Exists(l => l.Contains("dock reached: member=#0") && l.Contains("origin=window-end")
                && l.Contains("dockUT=1200.00") && l.Contains("mode=LiveApproach")), all);
            Assert.True(lines.Exists(l => l.Contains("frame member=#0 stretch=Lead loopUT=1050.00")), all);
            Assert.DoesNotContain(lines, l => l.Contains("station lost mid-cycle"));

            StationApproachRuntimeAssert(engine);
        }

        private static void StationApproachRuntimeAssert(GhostPlaybackEngine engine)
        {
            Assert.True(engine.StationApproachRuntimeForTesting.TryGetValue("carrier", out GhostPlaybackEngine.StationApproachRuntime rt));
            Assert.True(rt.DockLogged);
            Assert.Equal(0L, rt.Cycle);
        }

        [UnityEntryFact]
        public void Engine_AfterDockMember_HiddenOnlyWhileTheStationIsLive()
        {
            var positioner = new FakeStationPositioner { StationLive = true };
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 1, merged, trajs, 1250.0);
            Assert.Contains(ApproachLines(), l => l.Contains("after-dock hide: member=#1")
                && l.Contains("station pid=3620499050 is live"));
            Assert.Equal(1, positioner.LiveQueries);

            logLines.Clear();
            positioner.StationLive = false;
            Drive(engine, 1, merged, trajs, 1260.0);
            Assert.DoesNotContain(ApproachLines(), l => l.Contains("after-dock hide"));
            Assert.Equal(2, positioner.LiveQueries);
        }

        [UnityEntryFact]
        public void Engine_AfterDockMember_HiddenWhileTheStationReturnedByAnUndockIsLive()
        {
            // The LSD-1 host: the plan names the recorded station (pid 3620499050, guid 97813bb6),
            // the live station is pid 3221171894, guid 85ee72cc, linked by an UndockReturn row.
            VesselNameStore.ResetForTesting();
            try
            {
                var positioner = new FakeStationPositioner
                {
                    LiveVessels = new List<TestLiveVessel>
                    {
                        TestLiveVessel.Of(LiveStationIdentityTests.LivePid, LiveStationIdentityTests.LiveGuid),
                    },
                };
                GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
                var carrier = Traj("carrier", 1000.0, 1200.0);
                var merged = Traj("merged", 1200.0, 1300.0);
                var trajs = new List<IPlaybackTrajectory> { carrier, merged };

                // No link row: the plan's station is not live, the merged ship draws.
                Drive(engine, 1, merged, trajs, 1250.0);
                Assert.DoesNotContain(ApproachLines(), l => l.Contains("after-dock hide"));
                Assert.Contains(ApproachLines(), l => l.Contains("Live station identity: rule=None"));

                LiveStationIdentityTests.AddFixtureUndockLink();
                logLines.Clear();
                Drive(engine, 1, merged, trajs, 1260.0);
                Assert.Contains(ApproachLines(), l => l.Contains("after-dock hide: member=#1")
                    && l.Contains("station pid=3620499050 is live"));
                Assert.Contains(ApproachLines(), l => l.Contains("Live station identity: rule=Link")
                    && l.Contains("livePid=3221171894"));
            }
            finally
            {
                VesselNameStore.ResetForTesting();
            }
        }

        // catches: a ghost built in this frame placed without the shift of its member. One that takes over from the
        // piece before it is seen in that very frame, where the planet had not turned it yet.
        [UnityEntryFact]
        public void Engine_AGhostBuiltInTheFrame_HasItsShiftBeforeItIsPlaced()
        {
            var positioner = new FakeStationPositioner();
            var engine = new GhostPlaybackEngine(positioner) { DestroyGhostResourcesOverrideForTesting = s => { } };
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(BiasedSchedule(), EnginePlan());
            engine.SetLoopUnits(set);
            var carrier = Traj("carrier", 1000.0, 1200.0);
            // The build ends at the first Unity call, so what the state holds is what it was built with.
            Drive(engine, 0, carrier, new List<IPlaybackTrajectory> { carrier, Traj("merged", 1200.0, 1300.0) }, 1050.0);

            Assert.True(set.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(
                unit, 0, PadPeriod + 50.0, 1050.0);
            Assert.True(frame.SkewSeconds > 0.0);
            Assert.True(engine.ghostStates.TryGetValue(0, out GhostPlaybackState built));
            Assert.Equal(frame.BodyFixedShiftSeconds, built.bodyFixedShiftSeconds, 9);
        }

        // A ship that is early stands at the port, its effects off, until its clock gets to the dock.
        [Theory]
        [InlineData(StationApproachStretch.Final, 99.9, false)]
        [InlineData(StationApproachStretch.Final, 100.0, true)]
        [InlineData(StationApproachStretch.Lead, 100.0, false)]
        [InlineData(StationApproachStretch.None, 100.0, false)]
        internal void AFrame_StandsAtDock_FromTheShipsArrival(StationApproachStretch stretch, double positionUT, bool stands)
            => Assert.Equal(stands,
                new LoopStationApproachFrame { Stretch = stretch, PositionUT = positionUT, DockUT = 100.0 }.StandsAtDock);

        [UnityEntryFact]
        public void Engine_NoPlan_LogsNothingAndAsksNothing()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), null));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1050.0);
            Drive(engine, 0, carrier, trajs, 1160.0);
            Drive(engine, 1, merged, trajs, 1250.0);

            Assert.Empty(ApproachLines());
            Assert.Equal(0, positioner.LiveQueries);
            Assert.Empty(engine.StationApproachRuntimeForTesting);
        }

        // catches: the station loop cancel (step 6) dropping a unit in the middle of a live
        // approach cycle throwing, or leaving the approach state behind for a unit that is gone
        // (a later unit with the same carrier id would resume a stale stretch).
        [UnityEntryFact]
        public void Engine_UnitDroppedMidCycle_ForgetsTheApproachAndDoesNotThrow()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1050.0);
            Assert.NotEmpty(engine.StationApproachRuntimeForTesting);

            // The cancel: the next build has no unit for the mission.
            engine.SetLoopUnits(GhostPlaybackLogic.LoopUnitSet.Empty);
            Assert.Empty(engine.StationApproachRuntimeForTesting);
            Assert.False(engine.IsLoopUnitMember(0));
            Assert.False(engine.IsLoopUnitMember(1));
            GhostPlaybackState state = null;
            bool active = false;
            Assert.False(engine.UpdateUnitMemberPlaybackForTesting(
                0, carrier, new TrajectoryPlaybackFlags { recordingId = "carrier", chainEndUT = carrier.EndUT },
                new FrameContext { currentUT = PadPeriod + 60.0, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 },
                trajs, false, true, false, ref state, ref active));

            // The resume: a fresh unit starts its approach from the beginning.
            engine.SetLoopUnits(UnitSet(BiasedSchedule(), EnginePlan()));
            logLines.Clear();
            Drive(engine, 0, carrier, trajs, 1050.0);
            Assert.Contains(ApproachLines(), l => l.Contains("stretch None->Lead member=#0"));
        }

        [Fact]
        public void ResolveFrame_OnlyTheCarrierOfAPlannedUnitIsSkewed()
        {
            MissionRelaunchSchedule sched = BiasedSchedule();
            GhostPlaybackLogic.LoopUnitSet set = UnitSet(sched, EnginePlan());
            Assert.True(set.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));

            LoopStationApproachFrame carrier = GhostPlaybackEngine.ResolveStationApproachFrame(
                unit, 0, PadPeriod + 50.0, 1050.0);
            Assert.Equal(StationApproachStretch.Lead, carrier.Stretch);
            Assert.True(carrier.SkewSeconds > 0.0);
            Assert.Equal(1050.0 + carrier.SkewSeconds, carrier.PositionUT, 9);

            LoopStationApproachFrame other = GhostPlaybackEngine.ResolveStationApproachFrame(
                unit, 1, PadPeriod + 50.0, 1050.0);
            Assert.Equal(StationApproachStretch.None, other.Stretch);
            Assert.Equal(BitConverter.DoubleToInt64Bits(1050.0), BitConverter.DoubleToInt64Bits(other.PositionUT));
            Assert.Equal(0.0, other.SkewSeconds);
        }

        private static void After(RecordingTree tree, List<Recording> committed, string id, uint pid, string child)
        {
            var rec = new Recording { RecordingId = id, TreeId = tree.Id, VesselPersistentId = pid, ChildBranchPointId = child };
            tree.Recordings[id] = rec;
            committed.Add(rec);
        }

        // Dock (pair keeps the ship's identity), a kerbal goes out, and comes back in.
        [Fact]
        public void KerbalOutAndBackIn_ThePairStaysHidden()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            Recording pair = tree.Recordings["b"];
            pair.VesselPersistentId = 77; pair.ChildBranchPointId = "eva";
            After(tree, committed, "on", 77, "board"); After(tree, committed, "kerbal", 78, "board"); After(tree, committed, "pair2", 77, null);
            tree.BranchPoints.Add(new BranchPoint { Id = "eva", Type = BranchPointType.EVA, UT = 300, ParentRecordingIds = new List<string> { "b" }, ChildRecordingIds = new List<string> { "on", "kerbal" } });
            tree.BranchPoints.Add(new BranchPoint { Id = "board", Type = BranchPointType.Board, UT = 320, ParentRecordingIds = new List<string> { "kerbal", "on" }, ChildRecordingIds = new List<string> { "pair2" } });
            var windows = StationMeetingDiagnosticTests.Windows((0, 100, 200), (1, 200, 300), (2, 300, 320), (3, 300, 320), (4, 320, 400));
            int[] hidden = StationApproachPlanBuilder.CollectAfterDockMembers(tree, "bp1", windows, committed, 0, StationMeetingDiagnosticTests.StationPid);
            Assert.Contains(2, hidden);
            Assert.Contains(4, hidden);
        }

        // Dock, undock, dock again at the same station; both pairs keep the ship's identity.
        [Fact]
        public void SecondDockAtTheSameStation_ThePairStaysHidden()
        {
            RecordingTree tree = StationMeetingDiagnosticTests.DockTree(StationMeetingDiagnosticTests.StationElements(), out List<Recording> committed);
            Recording pair = tree.Recordings["b"];
            pair.VesselPersistentId = 77; pair.ChildBranchPointId = "undock";
            After(tree, committed, "ship", 77, "dock2"); After(tree, committed, "station", StationMeetingDiagnosticTests.StationPid, "dock2"); After(tree, committed, "pair2", 77, null);
            tree.BranchPoints.Add(new BranchPoint { Id = "undock", Type = BranchPointType.Undock, UT = 300, ParentRecordingIds = new List<string> { "b" }, ChildRecordingIds = new List<string> { "ship", "station" } });
            tree.BranchPoints.Add(new BranchPoint { Id = "dock2", Type = BranchPointType.Dock, UT = 320, TargetVesselPersistentId = StationMeetingDiagnosticTests.StationPid, ParentRecordingIds = new List<string> { "ship", "station" }, ChildRecordingIds = new List<string> { "pair2" } });
            var windows = StationMeetingDiagnosticTests.Windows((0, 100, 200), (1, 200, 300), (2, 300, 320), (3, 300, 320), (4, 320, 400));
            int[] hidden = StationApproachPlanBuilder.CollectAfterDockMembers(tree, "bp1", windows, committed, 0, StationMeetingDiagnosticTests.StationPid);
            Assert.Contains(3, hidden);
            Assert.Contains(4, hidden);
        }
    }
}
