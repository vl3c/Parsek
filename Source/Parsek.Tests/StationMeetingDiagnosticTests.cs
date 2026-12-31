using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // Step 1 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, lane LSD-0): the read-only
    // StationMeeting line a mission loop unit build writes for a mission that docks with a vessel
    // outside it. The line is a measurement only: the unit is the same with or without it.
    [Collection("Sequential")]
    public class StationMeetingDiagnosticTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        internal const uint ChaserPid = 111;
        internal const uint StationPid = 999;
        internal const string StationGuid = "aaaa1111bbbb2222cccc3333dddd4444";
        internal const double DockUT = 200.0;

        public StationMeetingDiagnosticTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        // --- Fakes and helpers ---

        internal sealed class PlainBodies : IBodyInfo
        {
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => b == "Kerbin" ? StationMeetingPointTests.KerbinMu : double.NaN;
            public double Radius(string b) => StationMeetingPointTests.KerbinRadius;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        internal sealed class StationBodies : IBodyInfo, IStationGeometrySource
        {
            private readonly PlainBodies plain = new PlainBodies();
            public StationLiveOrbit Station;
            public int StationReads;
            public uint LastPid;

            public double RotationPeriod(string b) => plain.RotationPeriod(b);
            public double OrbitPeriod(string b) => plain.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => plain.ReferenceBodyName(b);
            public double SoiRadius(string b) => plain.SoiRadius(b);
            public double OrbitalVelocity(string b) => plain.OrbitalVelocity(b);
            public double GravParameter(string b) => plain.GravParameter(b);
            public double Radius(string b) => plain.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body)
                => plain.TryGetVesselOrbit(pid, g, out p, out body);

            public BodyRotation? BodyRotationOf(string bodyName) => StationMeetingPointTests.Bodies(bodyName);

            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
            {
                StationReads++;
                LastPid = vesselPid;
                return vesselPid == StationPid ? Station : default(StationLiveOrbit);
            }
        }

        internal static OrbitSegment StationElements(double mEp = 0.5) => new OrbitSegment
        {
            bodyName = "Kerbin",
            semiMajorAxis = 700000.0,
            eccentricity = 0.001,
            inclination = 5.0,
            longitudeOfAscendingNode = 30.0,
            argumentOfPeriapsis = 40.0,
            meanAnomalyAtEpoch = mEp,
            epoch = 0.0,
        };

        internal static StationLiveOrbit LiveStation(OrbitSegment e, string guid = StationGuid) => new StationLiveOrbit
        {
            Found = true,
            LaunchGuid = guid,
            Elements = e,
            BodyGravParameter = StationMeetingPointTests.KerbinMu,
            BodyRadius = StationMeetingPointTests.KerbinRadius,
            BodyHasAtmosphere = true,
            BodyAtmosphereDepth = 70000.0,
        };

        // A body-fixed sample of the station orbit at ut (the chaser sits on the station at the dock).
        internal static TrajectoryPoint OnStation(OrbitSegment e, double ut)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, StationMeetingPointTests.KerbinMu, out TwoBodyOrbit o));
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                o.GetPositionAtUT(ut), StationMeetingPointTests.Kerbin, ut,
                out double lat, out double lon, out double alt));
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                rotation = TrajectoryMath.PureNormalize(new Quaternion(0f, 0f, 0f, 1f)), bodyName = "Kerbin"
            };
        }

        internal static Recording Leg(string id, uint pid, double start, double end, string guid = null)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "V",
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ChainId = "C",
                ChainIndex = 0,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
            };
        }

        internal static BranchPoint Dock(string id, string parent, string child, double ut, uint target, string targetGuid = null)
        {
            return new BranchPoint
            {
                Id = id,
                Type = BranchPointType.Dock,
                UT = ut,
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = new List<string> { child },
                TargetVesselPersistentId = target,
                TargetVesselGuid = targetGuid,
            };
        }

        // The bdock-recorded shape: chaser "a" (100..200) docks at 200 with a station no recording of
        // the tree claims; the merged child "b" (200..300) carries the station's pid and guid.
        internal static RecordingTree DockTree(OrbitSegment stationAtDock, out List<Recording> committed)
        {
            Recording a = Leg("a", ChaserPid, 100.0, DockUT);
            a.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 190.0,
                endUT = DockUT,
                frames = new List<TrajectoryPoint> { OnStation(stationAtDock, 190.0), OnStation(stationAtDock, DockUT) },
            });
            Recording b = Leg("b", StationPid, DockUT, 300.0, StationGuid);
            var tree = new RecordingTree { Id = "t1", RootRecordingId = "a" };
            tree.Recordings["a"] = a;
            tree.Recordings["b"] = b;
            tree.BranchPoints.Add(Dock("bp1", "a", "b", DockUT, StationPid));
            committed = new List<Recording> { a, b };
            return tree;
        }

        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> Windows(params (int idx, double s, double e)[] w)
        {
            var d = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            foreach (var x in w)
                d[x.idx] = new GhostPlaybackLogic.LoopUnit.MemberWindow(x.s, x.e);
            return d;
        }

        private static Mission LoopMission(string treeId) => new Mission("m1", treeId, "Loopy")
        {
            LoopPlayback = true,
            LoopTimeUnit = LoopTimeUnit.Auto,
        };

        // --- TryFindStation ---

        [Fact]
        public void TryFindStation_ForeignDock_FoundWithMergedChildGuid()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            Assert.True(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0), (1, 200.0, 300.0)), committed, 0, out StationMeetingCandidate c));
            Assert.Equal(StationMeetingOrigin.DockBranchPoint, c.Origin);
            Assert.Equal(StationPid, c.StationPid);
            Assert.Equal(StationGuid, c.StationGuid); // the BP has no guid; the merged child carries it
            Assert.Equal("bp1", c.BranchPointId);
            Assert.Equal(DockUT, c.UT);
            Assert.Same(committed[0], c.Carrier);
            Assert.Equal(1, c.ForeignDockCount);
        }

        [Fact]
        public void TryFindStation_StampedTargetGuid_Wins()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            tree.BranchPoints[0].TargetVesselGuid = "ffff0000ffff0000ffff0000ffff0000";
            Assert.True(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0)), committed, 0, out StationMeetingCandidate c));
            Assert.Equal("ffff0000ffff0000ffff0000ffff0000", c.StationGuid);
        }

        [Fact]
        public void TryFindStation_DockOutsideTheIncludedWindow_Ignored()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            // The chaser is trimmed to end well before its dock.
            Assert.False(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 150.0)), committed, 0, out _));
            // The chaser is not a member at all.
            Assert.False(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((1, 200.0, 300.0)), committed, 0, out _));
        }

        [Fact]
        public void TryFindStation_DockWithTheVesselItself_Ignored()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            tree.BranchPoints[0].TargetVesselPersistentId = ChaserPid;
            Assert.False(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0)), committed, 0, out _));
        }

        [Fact]
        public void TryFindStation_PartnerClaimedByTheTree_Ignored()
        {
            // A second vessel of the same tree flies as the station before the dock: the walker's
            // same-tree claim owns the dock, so the partner is not foreign.
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            Recording s = Leg("s", StationPid, 50.0, DockUT, StationGuid);
            s.ChainId = "S";
            tree.Recordings["s"] = s;
            committed.Add(s);
            tree.BranchPoints[0].ParentRecordingIds.Add("s");
            // Two parents: not a single-parent foreign dock either way.
            Assert.False(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0)), committed, 0, out _));
        }

        [Fact]
        public void TryFindStation_NoDockAndNoEmittedStation_False()
        {
            var a = Leg("a", ChaserPid, 100.0, 200.0);
            var tree = new RecordingTree { Id = "t1", RootRecordingId = "a" };
            tree.Recordings["a"] = a;
            Assert.False(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0)), new List<Recording> { a }, 0, out _));
        }

        [Fact]
        public void TryFindStation_RelativeSectionBehindEmittedPid_WinsOverDock()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            Recording a = committed[0];
            a.TrackSections.Insert(0, new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 150.0,
                endUT = 180.0,
                anchorVesselId = StationPid,
            });
            Assert.True(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0)), committed, StationPid, out StationMeetingCandidate c));
            Assert.Equal(StationMeetingOrigin.RelativeSection, c.Origin);
            Assert.Equal(150.0, c.UT);
            Assert.False(c.OwnerIsStation);
            Assert.Equal(1, c.ForeignDockCount);

            // An emitted pid that no section names falls back to the dock.
            Assert.True(StationMeetingDiagnostic.TryFindStation(
                tree, Windows((0, 100.0, 200.0)), committed, 4242, out StationMeetingCandidate d));
            Assert.Equal(StationMeetingOrigin.DockBranchPoint, d.Origin);
        }

        // --- ClassifyStationConstraintState / FirstLaunchResidualSeconds ---

        [Fact]
        public void ClassifyStationConstraintState_EmittedRejectedNone()
        {
            var emitted = new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint>
                {
                    new PhaseConstraint { Kind = ConstraintKind.Rotation },
                    new PhaseConstraint { Kind = ConstraintKind.VesselOrbital, AnchorVesselPid = 77 },
                },
            };
            Assert.Equal("emitted", MissionLoopUnitBuilder.ClassifyStationConstraintState(emitted, out uint pid));
            Assert.Equal(77u, pid);

            var rejected = new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint>(),
                Support = Support.UnsupportedRendezvous,
            };
            Assert.Equal("rejected", MissionLoopUnitBuilder.ClassifyStationConstraintState(rejected, out pid));
            Assert.Equal(0u, pid);

            Assert.Equal("none", MissionLoopUnitBuilder.ClassifyStationConstraintState(
                new ConstraintExtraction { Constraints = new List<PhaseConstraint>() }, out pid));
            Assert.Equal("none", MissionLoopUnitBuilder.ClassifyStationConstraintState(
                default(ConstraintExtraction), out pid));
        }

        [Fact]
        public void FirstLaunchResidual_WrapsOnThePeriod()
        {
            // offset + shift + bias, wrapped to the nearest whole period.
            Assert.Equal(0.0, StationMeetingDiagnostic.FirstLaunchResidualSeconds(0.0, 0.0, 0.0, 2000.0), 9);
            Assert.Equal(300.0, StationMeetingDiagnostic.FirstLaunchResidualSeconds(0.0, 0.0, 300.0, 2000.0), 9);
            Assert.Equal(100.0, StationMeetingDiagnostic.FirstLaunchResidualSeconds(1500.0, 200.0, 200.0, 2000.0), 9);
            Assert.Equal(0.0, StationMeetingDiagnostic.FirstLaunchResidualSeconds(4000.0, 0.0, 0.0, 2000.0), 6);
            Assert.True(double.IsNaN(StationMeetingDiagnostic.FirstLaunchResidualSeconds(0.0, 0.0, double.NaN, 2000.0)));
            Assert.True(double.IsNaN(StationMeetingDiagnostic.FirstLaunchResidualSeconds(0.0, 0.0, 0.0, double.NaN)));
        }

        // --- Measure ---

        [Fact]
        public void Measure_StationStillThere_MatchLine()
        {
            OrbitSegment e = StationElements();
            RecordingTree tree = DockTree(e, out List<Recording> committed);
            var src = new StationBodies { Station = LiveStation(e) };

            string line = StationMeetingDiagnostic.Measure(
                "Loopy", tree, Windows((0, 100.0, 200.0), (1, 200.0, 300.0)), committed,
                "none", 0, false, 100.0, 100.0, null, src);

            Assert.NotNull(line);
            Assert.StartsWith("StationMeeting: mission='Loopy' tree=t1 source=dock station=999 guid=" + StationGuid
                + " bp=bp1 foreignDocks=1 meeting=Kerbin@200.00 ", line);
            Assert.Contains(" class=Match ", line);
            Assert.Contains(" passUT=200.00 ", line);
            Assert.Contains(" bias=0.00s ", line);
            Assert.Contains(" constraint=none phaseLocked=False firstLaunchUT=100.00 offset=0.00s shift=0.00s ", line);
            Assert.Contains(" residualAccepted=0.00s residualLive=0.00s", line);
            Assert.DoesNotContain("reason=", line);
            Assert.Equal(1, src.StationReads);
            Assert.Equal(StationPid, src.LastPid);
        }

        [Fact]
        public void Measure_StationShiftedInPhase_ReportsBiasAndLiveResidual()
        {
            OrbitSegment recorded = StationElements();
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(recorded, StationMeetingPointTests.KerbinMu, out TwoBodyOrbit o));
            OrbitSegment live = StationElements(mEp: 0.5 + o.GetMeanMotion() * 300.0);
            RecordingTree tree = DockTree(recorded, out List<Recording> committed);
            var src = new StationBodies { Station = LiveStation(live) };

            string line = StationMeetingDiagnostic.Measure(
                "Loopy", tree, Windows((0, 100.0, 200.0)), committed,
                "none", 0, false, 100.0, 100.0, null, src);

            Assert.Contains(" class=Match ", line);
            Assert.Contains(" bias=300.0", line);
            Assert.Contains(" residualAccepted=0.00s residualLive=300.0", line);
        }

        [Fact]
        public void Measure_StationGone_GoneLineWithReason()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            var src = new StationBodies(); // nothing found

            string line = StationMeetingDiagnostic.Measure(
                "Loopy", tree, Windows((0, 100.0, 200.0)), committed,
                "skipped", 0, false, 100.0, 100.0, null, src);

            Assert.Contains(" class=Gone ", line);
            Assert.Contains(" miss=n/a", line);
            Assert.Contains(" constraint=skipped ", line);
            Assert.Contains(" reason='", line);
        }

        [Fact]
        public void Measure_MeetingPointUnresolved_SaysSoAndReadsNoStation()
        {
            RecordingTree tree = DockTree(StationElements(), out List<Recording> committed);
            committed[0].TrackSections.Clear();
            var src = new StationBodies { Station = LiveStation(StationElements()) };

            string line = StationMeetingDiagnostic.Measure(
                "Loopy", tree, Windows((0, 100.0, 200.0)), committed,
                "none", 0, false, 100.0, 100.0, null, src);

            Assert.Contains(" meeting=unresolved class=n/a passUT=n/a ", line);
            Assert.Contains(" residualLive=n/as", line);
            Assert.Equal(0, src.StationReads);
        }

        [Fact]
        public void Measure_NoForeignStation_Null()
        {
            var a = Leg("a", ChaserPid, 100.0, 200.0);
            var tree = new RecordingTree { Id = "t1", RootRecordingId = "a" };
            tree.Recordings["a"] = a;
            var src = new StationBodies();
            Assert.Null(StationMeetingDiagnostic.Measure(
                "Loopy", tree, Windows((0, 100.0, 200.0)), new List<Recording> { a },
                "none", 0, false, 100.0, 100.0, null, src));
            Assert.Equal(0, src.StationReads);
        }

        // --- The unit build: step 3 locks the dock-sourced station; the line reports the lock ---

        [Fact]
        public void Build_LoopedDockMission_LocksToStationAndLogsTheLock()
        {
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            OrbitSegment e = StationElements();
            RecordingTree tree = DockTree(e, out List<Recording> committed);
            var missions = new List<Mission> { LoopMission("t1") };
            var src = new StationBodies { Station = LiveStation(e) };

            GhostPlaybackLogic.LoopUnitSet locked = MissionLoopUnitBuilder.Build(
                missions, new[] { tree }, committed, 30.0, src);

            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("StationMeeting: mission='Loopy' tree=t1 source=dock station=999 ")
                && l.Contains(" class=Match ")
                && l.Contains(" lock=Locked lockSource=dock "));
            // Two live reads: the lock's, which the line reuses, and the place of the station the loop is kept with, so that
            // the run under way is known once the station is pushed.
            Assert.Equal(2, src.StationReads);

            // The same build without the station seam: no line, and no station lock.
            int before = logLines.Count;
            GhostPlaybackLogic.LoopUnitSet plain = MissionLoopUnitBuilder.Build(
                missions, new[] { tree }, committed, 30.0, new PlainBodies());
            Assert.DoesNotContain(logLines.GetRange(before, logLines.Count - before),
                l => l.Contains("StationMeeting:"));

            Assert.Equal(1, locked.Count);
            Assert.Equal(1, plain.Count);
            GhostPlaybackLogic.LoopUnit ul = SingleUnit(locked);
            GhostPlaybackLogic.LoopUnit up = SingleUnit(plain);
            Assert.Equal(up.SpanStartUT, ul.SpanStartUT);
            Assert.Equal(up.SpanEndUT, ul.SpanEndUT);
            // The dock-sourced station constraint phase-locks the cadence to the live station period.
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, StationMeetingPointTests.KerbinMu, out TwoBodyOrbit o));
            double periods = ul.CadenceSeconds / o.Period;
            Assert.True(Math.Abs(periods - Math.Round(periods)) < 1e-6,
                "cadence " + ul.CadenceSeconds + " is not a whole number of station periods " + o.Period);
            Assert.NotEqual(up.CadenceSeconds, ul.CadenceSeconds);
        }

        // catches: the recording of a half with no command part the ship let go, or its undock, moving
        // anything of the loop: the same flight without it is timed the same, line for line.
        [Theory]
        [InlineData(150.0, false)]   // on the way to the station
        [InlineData(150.0, true)]    // the half is the station: the ship docks with it again
        [InlineData(250.0, false)]   // while docked
        public void Build_AnUndockedHalfWithNoCommandPart_ChangesNothing(double undockUT, bool redocked)
        {
            string Build(bool half)
            {
                StationLockMemo.ResetForTesting();
                StationLaunchCommitment.ResetForTesting();
                OrbitSegment e = StationElements();
                RecordingTree tree = DockTree(e, out List<Recording> committed);
                if (half)
                {
                    string from = undockUT < DockUT ? "a" : "b";
                    Recording depot = redocked
                        ? Leg("depot", StationPid, undockUT, DockUT, StationGuid) : Leg("depot", 555u, undockUT, undockUT + 60.0);
                    if (redocked)
                        tree.BranchPoints[0].ParentRecordingIds.Add("depot");
                    depot.TreeId = "t1";
                    depot.IsDebris = depot.UndockedHalf = true;
                    depot.ParentAnchorRecordingId = from;
                    depot.ParentBranchPointId = "undock";
                    tree.Recordings["depot"] = depot;
                    committed.Add(depot);
                    tree.Recordings[from].ChildBranchPointId = "undock";
                    var bp = new BranchPoint
                    {
                        Id = "undock", UT = undockUT, Type = BranchPointType.JointBreak, SplitCause = "UNDOCK", ParentContinues = true,
                    };
                    bp.ParentRecordingIds.Add(from);
                    bp.ChildRecordingIds.Add("depot");
                    tree.BranchPoints.Add(bp);
                    CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                }
                logLines.Clear();
                GhostPlaybackLogic.LoopUnit unit = SingleUnit(MissionLoopUnitBuilder.Build(
                    new List<Mission> { LoopMission("t1") }, new[] { tree }, committed, 30.0,
                    new StationBodies { Station = LiveStation(e) }));
                return string.Join(",", unit.MemberIndices) + " " + unit.SpanStartUT + ".." + unit.SpanEndUT + " " + unit.CadenceSeconds
                    + "\n" + string.Join("\n", logLines.FindAll(l => l.Contains("MissionLoopUnit") || l.Contains("StationMeeting:")));
            }
            Build(false); // the lines said once or rate-limited
            Assert.Equal(Build(false), Build(true));
        }

        [Fact]
        public void Build_SuppressLogging_NoLineButTheSameLock()
        {
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            OrbitSegment e = StationElements();
            RecordingTree tree = DockTree(e, out List<Recording> committed);
            var missions = new List<Mission> { LoopMission("t1") };
            var src = new StationBodies { Station = LiveStation(e) };
            GhostPlaybackLogic.LoopUnitSet logged = MissionLoopUnitBuilder.Build(
                missions, new[] { tree }, committed, 30.0, src);
            logLines.Clear();
            src.StationReads = 0;
            MissionLoopUnitBuilder.SuppressLogging = true;

            GhostPlaybackLogic.LoopUnitSet quiet = MissionLoopUnitBuilder.Build(
                missions, new[] { tree }, committed, 30.0, src);

            // The lock reads the live station in every build (the Missions window and the scene
            // drivers must build the same unit); only the line is suppressed.
            int quietReads = src.StationReads;
            Assert.InRange(quietReads, 1, 3);
            Assert.DoesNotContain(logLines, l => l.Contains("StationMeeting:"));
            Assert.Equal(SingleUnit(logged).CadenceSeconds, SingleUnit(quiet).CadenceSeconds);
            Assert.Equal(SingleUnit(logged).PhaseAnchorUT, SingleUnit(quiet).PhaseAnchorUT);

            // The line asks the station nothing of its own.
            MissionLoopUnitBuilder.SuppressLogging = false;
            src.StationReads = 0;
            MissionLoopUnitBuilder.Build(missions, new[] { tree }, committed, 30.0, src);
            Assert.Contains(logLines, l => l.Contains("StationMeeting:"));
            Assert.Equal(quietReads, src.StationReads);
        }

        private static GhostPlaybackLogic.LoopUnit SingleUnit(GhostPlaybackLogic.LoopUnitSet set)
        {
            foreach (var kv in set.UnitsByOwner)
                return kv.Value;
            throw new InvalidOperationException("no unit");
        }
    }
}
