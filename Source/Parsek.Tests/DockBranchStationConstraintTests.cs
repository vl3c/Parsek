using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using D = Parsek.Tests.StationMeetingDiagnosticTests;

namespace Parsek.Tests
{
    // Step 3 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION): the Dock branch point is
    // a second source of the station constraint (StationPhaseLock.Apply). A foreign dock inside
    // the included windows adds a locked VesselOrbital constraint when the live station matches;
    // the mission's own vessels and its own debris never count as a station; a relative section
    // and a dock naming the same vessel give one constraint; two or more different vessels lock
    // nothing and leave the extraction as today's.
    [Collection("Sequential")]
    public class DockBranchStationConstraintTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        public DockBranchStationConstraintTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        // A geometry source with any number of live vessels, keyed by pid.
        internal sealed class Stations : IBodyInfo, IStationGeometrySource
        {
            public readonly Dictionary<uint, StationLiveOrbit> Live = new Dictionary<uint, StationLiveOrbit>();
            public int Reads;

            public double RotationPeriod(string b) => b == "Kerbin" ? 21549.425 : double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => 8.4e7;
            public double OrbitalVelocity(string b) => 9285.0;
            public double GravParameter(string b) => b == "Kerbin" ? StationMeetingPointTests.KerbinMu : double.NaN;
            public double Radius(string b) => StationMeetingPointTests.KerbinRadius;
            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body)
            { p = double.NaN; body = null; return false; }

            public BodyRotation? BodyRotationOf(string bodyName) => StationMeetingPointTests.Bodies(bodyName);

            // When set, the station is found the production way: LiveStationIdentity over these
            // vessels, and the orbit is read from the vessel it found (keyed by its live pid).
            public List<TestLiveVessel> Vessels;
            private readonly LiveStationIdentityCache identities = new LiveStationIdentityCache("Test", "test");
            public LiveStationMatch LastMatch;

            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
            {
                Reads++;
                if (Vessels == null)
                    return Live.TryGetValue(vesselPid, out StationLiveOrbit o) ? o : default(StationLiveOrbit);
                LiveStationIdentity station = identities.For(vesselPid, recordedGuid);
                LastMatch = TestLiveVesselSet.Resolve(station, Vessels, out int index, out _);
                if (LastMatch == LiveStationMatch.None
                    || !Live.TryGetValue(Vessels[index].Pid, out StationLiveOrbit found))
                    return default(StationLiveOrbit);
                found.Match = LastMatch;
                return found;
            }
        }

        private static Stations StationAt(OrbitSegment e)
        {
            var s = new Stations();
            s.Live[D.StationPid] = D.LiveStation(e);
            return s;
        }

        private static ConstraintExtraction PadExtraction(double ut0 = 100.0)
        {
            return new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint>
                {
                    new PhaseConstraint
                    {
                        Kind = ConstraintKind.Rotation, BodyName = "Kerbin",
                        PeriodSeconds = 21549.425, PhaseOffsetSeconds = 0.0,
                    },
                },
                Support = Support.Supported,
                LaunchBodyName = "Kerbin",
                UT0 = ut0,
            };
        }

        private static int CountVesselOrbital(ConstraintExtraction x)
            => x.Constraints.Count(c => c.Kind == ConstraintKind.VesselOrbital);

        // --- The dock source ---

        [Fact]
        public void ForeignDockInWindow_EmitsVesselOrbital()
        {
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            var windows = D.Windows((0, 100.0, 200.0), (1, 200.0, 300.0));
            ConstraintExtraction x = PadExtraction();
            Stations src = StationAt(e);

            StationLockResult r = StationPhaseLock.Apply(ref x, tree, windows, committed, src, src);

            Assert.Equal(StationLockState.Locked, r.State);
            Assert.True(r.DockSourced);
            Assert.Equal(1, src.Reads);
            Assert.Equal(StationOrbitClass.Match, r.Match.Class);
            Assert.Equal(1, CountVesselOrbital(x));
            PhaseConstraint c = x.Constraints.Single(k => k.Kind == ConstraintKind.VesselOrbital);
            Assert.Equal(D.StationPid, c.AnchorVesselPid);
            Assert.Equal("Kerbin", c.BodyName);
            Assert.Equal(D.DockUT - 100.0, c.PhaseOffsetSeconds, 9);
            Assert.Equal(r.Match.PeriodSeconds, c.PeriodSeconds, 9);
            Assert.True(c.StationLocked);
            Assert.Equal(r.BiasSeconds, c.LivePhaseBiasSeconds);
            Assert.Equal(0.0, c.LivePhaseBiasSeconds, 3); // the live station sits where it was recorded
            // The chaser's only section is atmospheric by default: no lead, the 3-degree bound.
            Assert.True(double.IsNaN(r.LeadSeconds));
            Assert.Equal(c.PeriodSeconds * 3.0 / 360.0, c.StationToleranceSeconds, 9);
            Assert.Equal(Support.Supported, x.Support);

            // The live station moved along its orbit: same lock, the bias carries the shift.
            ConstraintExtraction y = PadExtraction();
            Stations moved = StationAt(D.StationElements(0.6));
            StationLockResult m = StationPhaseLock.Apply(ref y, tree, windows, committed, moved, moved);
            Assert.Equal(StationLockState.Locked, m.State);
            PhaseConstraint cm = y.Constraints.Single(k => k.Kind == ConstraintKind.VesselOrbital);
            Assert.True(Math.Abs(cm.LivePhaseBiasSeconds) > 1.0);
            Assert.Equal(m.BiasSeconds, cm.LivePhaseBiasSeconds);
        }

        [Fact]
        public void ForeignDock_SpaceApproach_ToleranceFromLead()
        {
            // The chaser coasts in space for the last 10 s before the dock: the approach absorbs
            // 5% of that (0.5 s), floored at 1 s.
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            TrackSection sec = committed[0].TrackSections[0];
            sec.environment = SegmentEnvironment.ExoBallistic;
            committed[0].TrackSections[0] = sec;
            ConstraintExtraction x = PadExtraction();
            Stations src = StationAt(e);

            StationLockResult r = StationPhaseLock.Apply(
                ref x, tree, D.Windows((0, 100.0, 200.0)), committed, src, src);

            Assert.Equal(StationLockState.Locked, r.State);
            Assert.Equal(10.0, r.LeadSeconds, 9);
            Assert.Equal(1.0, r.ToleranceSeconds, 9);
            Assert.Equal(1.0, x.Constraints.Single(k => k.Kind == ConstraintKind.VesselOrbital).StationToleranceSeconds, 9);
        }

        [Fact]
        public void ForeignDock_StationGone_UnitAsToday()
        {
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            ConstraintExtraction x = PadExtraction();
            var src = new Stations(); // nothing live

            StationLockResult r = StationPhaseLock.Apply(
                ref x, tree, D.Windows((0, 100.0, 200.0)), committed, src, src);

            Assert.Equal(StationLockState.NotMatched, r.State);
            Assert.Equal(StationOrbitClass.Gone, r.Match.Class);
            Assert.Equal(0, CountVesselOrbital(x));
            Assert.Single(x.Constraints);
        }

        [Fact]
        public void NoGeometrySource_NothingRead()
        {
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            ConstraintExtraction x = PadExtraction();
            StationLockResult r = StationPhaseLock.Apply(
                ref x, tree, D.Windows((0, 100.0, 200.0)), committed, new Stations(), null);
            Assert.Equal(StationLockState.NotEvaluated, r.State);
            Assert.Single(x.Constraints);
        }

        // --- The mission's own vessels never count ---

        [Fact]
        public void OwnVesselDock_NoConstraint()
        {
            // A second vessel of the same tree flew as the "station" before the dock: the dock is
            // with the mission's own vessel (the same-tree claim), never a foreign station.
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            Recording own = D.Leg("s", D.StationPid, 50.0, D.DockUT, D.StationGuid);
            own.ChainId = "S";
            tree.Recordings["s"] = own;
            committed.Add(own);
            ConstraintExtraction x = PadExtraction();
            Stations src = StationAt(e);

            StationLockResult r = StationPhaseLock.Apply(
                ref x, tree, D.Windows((0, 100.0, 200.0), (2, 50.0, 200.0)), committed, src, src);

            Assert.Equal(StationLockState.NoStation, r.State);
            Assert.Equal(0, src.Reads);
            Assert.Equal(0, CountVesselOrbital(x));

            // The docking vessel itself as target: never a partner either.
            RecordingTree self = D.DockTree(e, out List<Recording> selfCommitted);
            self.BranchPoints[0].TargetVesselPersistentId = D.ChaserPid;
            ConstraintExtraction y = PadExtraction();
            Assert.Equal(StationLockState.NoStation, StationPhaseLock.Apply(
                ref y, self, D.Windows((0, 100.0, 200.0)), selfCommitted, src, src).State);
        }

        [Fact]
        public void DebrisPidCollision_NoConstraint()
        {
            // The mission's own debris carries the dock target's pid (the same craft-baked pid, or
            // a dock with its own spent stage): debris never claims a dock, so the dock is
            // ambiguous and fails closed.
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            Recording debris = D.Leg("d", D.StationPid, 120.0, 400.0);
            debris.ChainId = "D";
            debris.IsDebris = true;
            tree.Recordings["d"] = debris;
            committed.Add(debris);
            ConstraintExtraction x = PadExtraction();
            Stations src = StationAt(e);

            StationLockResult r = StationPhaseLock.Apply(
                ref x, tree, D.Windows((0, 100.0, 200.0)), committed, src, src);

            Assert.Equal(StationLockState.NoStation, r.State);
            Assert.Equal(0, CountVesselOrbital(x));
            Assert.Empty(StationMeetingDiagnostic.FindForeignDocks(tree, D.Windows((0, 100.0, 200.0)), committed));

            // Mirror: debris from a conclusively different launch does not hide a real station.
            debris.RecordedVesselGuid = "ffff0000ffff0000ffff0000ffff0000";
            ConstraintExtraction y = PadExtraction();
            Assert.Equal(StationLockState.Locked, StationPhaseLock.Apply(
                ref y, tree, D.Windows((0, 100.0, 200.0)), committed, src, src).State);

            // Debris that only appears after the dock is a post-dock piece, not the partner.
            debris.RecordedVesselGuid = null;
            debris.ExplicitStartUT = D.DockUT + 10.0;
            ConstraintExtraction z = PadExtraction();
            Assert.Equal(StationLockState.Locked, StationPhaseLock.Apply(
                ref z, tree, D.Windows((0, 100.0, 200.0)), committed, src, src).State);
        }

        // --- One vessel, two sources ---

        private static void AddRelativeApproach(Recording chaser, OrbitSegment e, double ut)
        {
            chaser.TrackSections.Insert(0, new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = ut,
                endUT = ut + 30.0,
                anchorVesselId = D.StationPid,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = ut, latitude = 0.0, longitude = 0.0, altitude = 0.0,
                        rotation = new Quaternion(0f, 0f, 0f, 1f), bodyName = "Kerbin",
                    },
                },
                bodyFixedFrames = new List<TrajectoryPoint> { D.OnStation(e, ut) },
            });
        }

        private static ConstraintExtraction RelativeExtraction(uint pid, double period)
        {
            ConstraintExtraction x = PadExtraction();
            x.Constraints.Add(new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = 50.0, AnchorVesselPid = pid,
            });
            return x;
        }

        [Fact]
        public void RelativeSectionAndDock_SameVessel_OneConstraint()
        {
            OrbitSegment e = D.StationElements();
            RecordingTree tree = D.DockTree(e, out List<Recording> committed);
            AddRelativeApproach(committed[0], e, 150.0);
            ConstraintExtraction x = RelativeExtraction(D.StationPid, 1958.0);
            Stations src = StationAt(e);

            StationLockResult r = StationPhaseLock.Apply(
                ref x, tree, D.Windows((0, 100.0, 200.0)), committed, src, src);

            Assert.Equal(StationLockState.Locked, r.State);
            Assert.False(r.DockSourced);
            Assert.Equal(StationMeetingOrigin.RelativeSection, r.Candidate.Origin);
            Assert.Equal(1, CountVesselOrbital(x));
            PhaseConstraint c = x.Constraints.Single(k => k.Kind == ConstraintKind.VesselOrbital);
            Assert.True(c.StationLocked);
            // The extraction's own period and offset stay; only the lock is added.
            Assert.Equal(1958.0, c.PeriodSeconds);
            Assert.Equal(50.0, c.PhaseOffsetSeconds);
            Assert.Equal(" lock=Locked lockSource=relative", StationPhaseLock.FormatLockTokens(r).Substring(0, 32));
        }

        private static void AssertUnchanged(
            ConstraintExtraction before, List<PhaseConstraint> beforeConstraints, ConstraintExtraction after)
        {
            Assert.Equal(before.Support, after.Support);
            Assert.Equal(before.UnsupportedReason, after.UnsupportedReason);
            Assert.Equal(beforeConstraints, after.Constraints);
            Assert.DoesNotContain(after.Constraints, c => c.StationLocked);
        }

        private static RecordingTree TwoDockTree(OrbitSegment e, out List<Recording> committed)
        {
            // The chaser docks with the station, then a second vessel (pid 555) with another.
            RecordingTree two = D.DockTree(e, out committed);
            Recording c = D.Leg("c", D.StationPid, 250.0, 300.0, D.StationGuid);
            two.Recordings["c"] = c;
            committed.Add(c);
            two.Recordings["b"].ExplicitEndUT = 250.0;
            two.BranchPoints.Add(D.Dock("bp2", "b", "c", 250.0, 555, "5555aaaa5555aaaa5555aaaa5555aaaa"));
            return two;
        }

        [Fact]
        public void TwoForeignDockStations_NoLock_BuildsAsToday()
        {
            // Today's extraction sees no Dock branch point, so a mission docking with two outside
            // vessels phase-locks (or not) on its other constraints alone. The lock leaves it so:
            // no rejection, no constraint added, no live read, whatever the live stations do.
            OrbitSegment e = D.StationElements();
            var windows = D.Windows((0, 100.0, 200.0), (1, 200.0, 250.0));

            // (1) Both stations live and the first matching.
            RecordingTree two = TwoDockTree(e, out List<Recording> twoCommitted);
            Assert.Equal(2, StationMeetingDiagnostic.FindForeignDocks(two, windows, twoCommitted).Count);
            Stations src = StationAt(e);
            src.Live[555] = D.LiveStation(e);
            ConstraintExtraction x = PadExtraction();
            ConstraintExtraction xBefore = x;
            var xConstraints = new List<PhaseConstraint>(x.Constraints);
            StationLockResult r = StationPhaseLock.Apply(ref x, two, windows, twoCommitted, src, src);
            Assert.Equal(StationLockState.MultipleStations, r.State);
            Assert.Contains("no lock", r.Reason);
            Assert.Equal(0, src.Reads);
            Assert.False(r.LiveRead);
            AssertUnchanged(xBefore, xConstraints, x);
            Assert.Equal(Support.Supported, x.Support);
            Assert.Equal(0, CountVesselOrbital(x));

            // (2) Both stations gone: the same, untouched extraction.
            var gone = new Stations();
            ConstraintExtraction y = PadExtraction();
            ConstraintExtraction yBefore = y;
            var yConstraints = new List<PhaseConstraint>(y.Constraints);
            StationLockResult rg = StationPhaseLock.Apply(ref y, two, windows, twoCommitted, gone, gone);
            Assert.Equal(StationLockState.MultipleStations, rg.State);
            Assert.Equal(0, gone.Reads);
            AssertUnchanged(yBefore, yConstraints, y);

            // (3) A relative section names one vessel (today's extraction emitted its
            // VesselOrbital) and a dock another: the emitted constraint stays as today, unlocked,
            // matched or gone.
            RecordingTree mixed = D.DockTree(e, out List<Recording> mixedCommitted);
            AddRelativeApproach(mixedCommitted[0], e, 150.0);
            mixed.BranchPoints[0].TargetVesselPersistentId = 555;
            mixed.BranchPoints[0].TargetVesselGuid = "5555aaaa5555aaaa5555aaaa5555aaaa";
            foreach (Stations s in new[] { StationAt(e), new Stations() })
            {
                ConstraintExtraction z = RelativeExtraction(D.StationPid, 1958.0);
                ConstraintExtraction zBefore = z;
                var zConstraints = new List<PhaseConstraint>(z.Constraints);
                StationLockResult rm = StationPhaseLock.Apply(
                    ref z, mixed, D.Windows((0, 100.0, 200.0)), mixedCommitted, s, s);
                Assert.Equal(StationLockState.MultipleStations, rm.State);
                Assert.Equal(StationMeetingOrigin.RelativeSection, rm.Candidate.Origin);
                Assert.Equal(0, s.Reads);
                AssertUnchanged(zBefore, zConstraints, z);
                Assert.Equal(1, CountVesselOrbital(z));
            }

            // (4) The same two docks with the SAME vessel (undock and redock): one station, locked.
            two.BranchPoints[1].TargetVesselPersistentId = D.StationPid;
            two.BranchPoints[1].TargetVesselGuid = D.StationGuid;
            ConstraintExtraction w = PadExtraction();
            Assert.Equal(StationLockState.Locked, StationPhaseLock.Apply(
                ref w, two, windows, twoCommitted, src, src).State);
            Assert.Equal(1, CountVesselOrbital(w));
        }

        // --- The recorded bdock fixture ---

        internal static string FixtureDir(string leaf = "bdock-recorded")
        {
            string full = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "fixtures", "saves", leaf));
            return File.Exists(Path.Combine(full, "persistent.sfs")) ? full : null;
        }

        internal static ConfigNode FindTreeNode(ConfigNode node, string treeId)
        {
            if (node == null)
                return null;
            if (node.name == "RECORDING_TREE" && node.GetValue("id") == treeId)
                return node;
            foreach (ConfigNode child in node.nodes)
            {
                ConfigNode found = FindTreeNode(child, treeId);
                if (found != null)
                    return found;
            }
            return null;
        }

        [Fact]
        public void BdockRecorded_DockBranchPointNamesTheStation()
        {
            const string treeId = "8c677bba0ec04e558c6ebec4ad8c3c9f";
            const uint stationPid = 3620499050u;
            string dir = FixtureDir();
            if (dir == null) { output.WriteLine("SKIP: bdock-recorded fixture not found"); return; }
            output.WriteLine("fixture=" + dir);

            var model = Parsek.Tests.Analyzer.SaveDirectoryLoader.Load(dir, _ => null);
            RecordingTree tree = model.Trees.FirstOrDefault(t => t != null && t.Id == treeId);
            Assert.NotNull(tree);
            // The analyzer loader reads recordings only; the branch points come from the same
            // tree node through the production reader.
            ConfigNode treeNode = FindTreeNode(ConfigNode.Load(Path.Combine(dir, "persistent.sfs")), treeId);
            Assert.NotNull(treeNode);
            foreach (ConfigNode bpNode in treeNode.GetNodes("BRANCH_POINT"))
                tree.BranchPoints.Add(RecordingTree.LoadBranchPointFrom(bpNode));
            Assert.NotEmpty(tree.BranchPoints);
            var committed = new List<Recording>(model.Recordings);
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec != null && tree.Recordings.ContainsKey(rec.RecordingId))
                    windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(rec.StartUT, rec.EndUT);
            }
            Assert.NotEmpty(windows);
            List<StationMeetingCandidate> docks = StationMeetingDiagnostic.FindForeignDocks(tree, windows, committed);
            Assert.Single(docks);
            Assert.Equal(stationPid, docks[0].StationPid);
            Assert.Equal(8949.268, docks[0].UT, 2);
            output.WriteLine("dock bp=" + docks[0].BranchPointId + " guid=" + (docks[0].StationGuid ?? "-"));

            // Station gone: the unit stays as today and nothing is added.
            ConstraintExtraction x = PadExtraction(committed.Where((r, i) => windows.ContainsKey(i)).Min(r => r.StartUT));
            var gone = new Stations();
            StationLockResult r0 = StationPhaseLock.Apply(ref x, tree, windows, committed, gone, gone);
            output.WriteLine("gone: state=" + r0.State + " meeting=" + r0.HaveMeeting);
            Assert.True(r0.HaveMeeting, "the dock's meeting point did not resolve from the recorded chaser");
            Assert.Equal(StationLockState.NotMatched, r0.State);
            Assert.Equal(0, CountVesselOrbital(x));

            // The station as the save holds it (the docked stack's orbit, 2.5 s after the dock):
            // it still passes the recorded meeting point, so the dock adds a locked constraint.
            ConfigNode orbit = FindVesselOrbit(ConfigNode.Load(Path.Combine(dir, "persistent.sfs")), stationPid);
            Assert.NotNull(orbit);
            var live = new Stations();
            live.Live[stationPid] = new StationLiveOrbit
            {
                Found = true,
                Packed = true,
                LaunchGuid = docks[0].StationGuid,
                Elements = new OrbitSegment
                {
                    bodyName = "Kerbin",
                    semiMajorAxis = Num(orbit, "SMA"),
                    eccentricity = Num(orbit, "ECC"),
                    inclination = Num(orbit, "INC"),
                    longitudeOfAscendingNode = Num(orbit, "LAN"),
                    argumentOfPeriapsis = Num(orbit, "LPE"),
                    meanAnomalyAtEpoch = Num(orbit, "MNA"),
                    epoch = Num(orbit, "EPH"),
                },
                BodyGravParameter = StationMeetingPointTests.KerbinMu,
                BodyRadius = StationMeetingPointTests.KerbinRadius,
                BodyHasAtmosphere = true,
                BodyAtmosphereDepth = 70000.0,
            };
            ConstraintExtraction y = PadExtraction(x.UT0);
            StationLockResult r1 = StationPhaseLock.Apply(ref y, tree, windows, committed, live, live);
            output.WriteLine("live: state=" + r1.State + " class=" + r1.Match.Class + " bias=" + r1.BiasSeconds +
                " period=" + r1.Match.PeriodSeconds + " lead=" + r1.LeadSeconds + " tol=" + r1.ToleranceSeconds +
                " reason=" + (r1.Reason ?? r1.Match.Reason ?? "-"));
            Assert.Equal(StationLockState.Locked, r1.State);
            Assert.True(r1.DockSourced);
            // The station's velocity at the dock is the docked stack's (its first coasting
            // samples after the dock), not the docking ship's contact velocity (0.93 m/s off).
            // Measured 0.087 m/s (the docking ship itself read 0.93 m/s: its closing speed).
            AssertSpeedReading(output, "LSD-2 dock source", r1.Match.SpeedDeltaMetersPerSecond,
                r1.Meeting.VelocitySource, StationVelocitySource.DockedStack, 0.0, 0.3);
            Assert.Equal("f049901e1f4641ffae490b2f52b1d55e", docks[0].DockedStack?.RecordingId);
            Assert.Null(docks[0].StationRecording);
            Assert.True(StationMeetingPointMath.TryFromDockBranchPoint(docks[0].Carrier, docks[0].UT,
                StationMeetingPointTests.Bodies, out StationMeetingPoint chaserOnly));
            Assert.False(chaserOnly.HasVelocity, "the docking ship's own samples must never give the station's velocity");
            Assert.Equal(1, CountVesselOrbital(y));
            Assert.True(Math.Abs(r1.BiasSeconds) < 0.05 * r1.Match.PeriodSeconds,
                "the live stack 2.5 s after the dock should sit close to the recorded meeting point");
        }

        // The speed check's reading over a real fixture (owner ruling 2026-12-12, fable review
        // E1): where the station's recorded velocity came from and how far the live station's
        // differs, written to the test output and bounded under the speed limit.
        internal static void AssertSpeedReading(ITestOutputHelper output, string label,
            double speedDelta, StationVelocitySource from, StationVelocitySource expectedFrom,
            double atLeast, double atMost)
        {
            output.WriteLine(label + ": speedDelta=" + speedDelta.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                + " m/s speedFrom=" + from + " limit=" + StationOrbitMatch.StationMoveToleranceSpeedMetersPerSecond.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(expectedFrom, from);
            Assert.InRange(speedDelta, atLeast, atMost);
            Assert.True(atMost < StationOrbitMatch.StationMoveToleranceSpeedMetersPerSecond);
        }

        /// <summary>The speedDelta= / speedFrom= tokens of a StationMeeting or Station loop line.</summary>
        internal static double ParseSpeedDelta(string line, out StationVelocitySource from)
        {
            var d = System.Text.RegularExpressions.Regex.Match(line, @" speedDelta=([0-9.]+)m/s");
            var f = System.Text.RegularExpressions.Regex.Match(line, @" speedFrom=([A-Za-z]+)");
            Assert.True(d.Success, "no speedDelta in: " + line);
            Assert.True(f.Success, "no speedFrom in: " + line);
            from = (StationVelocitySource)Enum.Parse(typeof(StationVelocitySource), f.Groups[1].Value);
            return double.Parse(d.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        internal static ConfigNode FindNodeWithChild(ConfigNode node, string childName)
        {
            if (node == null)
                return null;
            if (node.GetNode(childName) != null)
                return node;
            foreach (ConfigNode child in node.nodes)
            {
                ConfigNode found = FindNodeWithChild(child, childName);
                if (found != null)
                    return found;
            }
            return null;
        }

        internal static StationLiveOrbit SavedOrbit(ConfigNode root, uint pid, string guid)
        {
            ConfigNode orbit = FindVesselOrbit(root, pid);
            Assert.NotNull(orbit);
            return new StationLiveOrbit
            {
                Found = true,
                Packed = true,
                LaunchGuid = guid,
                Elements = new OrbitSegment
                {
                    bodyName = "Kerbin",
                    semiMajorAxis = Num(orbit, "SMA"),
                    eccentricity = Num(orbit, "ECC"),
                    inclination = Num(orbit, "INC"),
                    longitudeOfAscendingNode = Num(orbit, "LAN"),
                    argumentOfPeriapsis = Num(orbit, "LPE"),
                    meanAnomalyAtEpoch = Num(orbit, "MNA"),
                    epoch = Num(orbit, "EPH"),
                },
                BodyGravParameter = StationMeetingPointTests.KerbinMu,
                BodyRadius = StationMeetingPointTests.KerbinRadius,
                BodyHasAtmosphere = true,
                BodyAtmosphereDepth = 70000.0,
            };
        }

        // The LSD-1 host: the recorded station (pid 3620499050, guid 97813bb6) undocked after
        // BDOCK-1's dock and is live as pid 3221171894, guid 85ee72cc, joined to the recorded
        // identity only by the save's VESSEL_NAMES UndockReturn link row. The lock finds it
        // through the link; without the row it reads the station Gone, as before the fix.
        [Fact]
        public void BdockRelativeRecorded_UndockReturnedStation_LocksThroughTheLink()
        {
            const string treeId = "55111233ca554938af70def7a82db7a5";
            const uint recordedPid = 3620499050u;
            const uint livePid = 3221171894u;
            const string liveGuid = "85ee72ccb9e04e6cb39113fd6f1b5bac";
            string dir = FixtureDir("bdock-relative-recorded");
            if (dir == null) { output.WriteLine("SKIP: bdock-relative-recorded fixture not found"); return; }

            ConfigNode root = ConfigNode.Load(Path.Combine(dir, "persistent.sfs"));
            var model = Parsek.Tests.Analyzer.SaveDirectoryLoader.Load(dir, _ => null);
            RecordingTree tree = model.Trees.FirstOrDefault(t => t != null && t.Id == treeId);
            Assert.NotNull(tree);
            ConfigNode treeNode = FindTreeNode(root, treeId);
            Assert.NotNull(treeNode);
            foreach (ConfigNode bpNode in treeNode.GetNodes("BRANCH_POINT"))
                tree.BranchPoints.Add(RecordingTree.LoadBranchPointFrom(bpNode));
            var committed = new List<Recording>(model.Recordings);
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec != null && tree.Recordings.ContainsKey(rec.RecordingId))
                    windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(rec.StartUT, rec.EndUT);
            }
            Assert.NotEmpty(windows);
            Assert.Null(FindVesselOrbit(root, recordedPid)); // the recorded pid is gone from the save

            var live = new Stations
            {
                Vessels = new List<TestLiveVessel> { TestLiveVessel.Of(livePid, liveGuid) },
            };
            live.Live[livePid] = SavedOrbit(root, livePid, liveGuid);
            double ut0 = committed.Where((r, i) => windows.ContainsKey(i)).Min(r => r.StartUT);

            // No link rows: the live station is a stranger, the lock reads it Gone.
            ConstraintExtraction x = PadExtraction(ut0);
            StationLockResult before = StationPhaseLock.Apply(ref x, tree, windows, committed, live, live);
            output.WriteLine("no link: state=" + before.State + " class=" + before.Match.Class +
                " reason=" + (before.Reason ?? "-"));
            Assert.True(before.HaveCandidate);
            Assert.Equal(recordedPid, before.Candidate.StationPid);
            Assert.Equal(StationLockState.NotMatched, before.State);
            Assert.Equal(StationOrbitClass.Gone, before.Match.Class);
            Assert.Equal(0, CountVesselOrbital(x));

            // The save's VESSEL_NAMES node: the UndockReturn row 85ee72cc -> 97813bb6.
            VesselNameStore.Load(FindNodeWithChild(root, VesselNameStore.NodeName));
            Assert.True(VesselNameStore.TryGetLink(liveGuid, out VesselIdentityLink link));
            Assert.Equal(VesselIdentityLinkKind.UndockReturn, link.Kind);
            Assert.Equal(before.Candidate.StationGuid, link.ToGuid);

            ConstraintExtraction y = PadExtraction(ut0);
            StationLockResult after = StationPhaseLock.Apply(ref y, tree, windows, committed, live, live);
            output.WriteLine("link: state=" + after.State + " class=" + after.Match.Class + " bias=" + after.BiasSeconds +
                " miss=" + after.Match.MissDistanceMeters + " limit=" + after.Match.MoveLimitMeters +
                " reason=" + (after.Reason ?? after.Match.Reason ?? "-"));
            Assert.Equal(LiveStationMatch.Link, live.LastMatch);
            Assert.Equal(StationOrbitClass.Match, after.Match.Class);
            Assert.Equal(StationLockState.Locked, after.State);
            // The dock's meeting point: the docked stack (be48cb1e + the station, its first
            // samples 0.04 s and 3.04 s after the dock) against the undock-returned piece,
            // measured 0.152 m/s.
            Assert.True(after.DockSourced);
            AssertSpeedReading(output, "LSD-1 dock source", after.Match.SpeedDeltaMetersPerSecond,
                after.Meeting.VelocitySource, StationVelocitySource.DockedStack, 0.0, 0.4);
            Assert.Equal(1, CountVesselOrbital(y));
            Assert.Equal(recordedPid, y.Constraints.Single(k => k.Kind == ConstraintKind.VesselOrbital).AnchorVesselPid);
        }

        private static double Num(ConfigNode node, string key)
            => double.Parse(node.GetValue(key), System.Globalization.CultureInfo.InvariantCulture);

        internal static ConfigNode FindVesselOrbit(ConfigNode node, uint pid)
        {
            if (node == null)
                return null;
            if (node.name == "VESSEL"
                && node.GetValue("persistentId") == pid.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return node.GetNode("ORBIT");
            foreach (ConfigNode child in node.nodes)
            {
                ConfigNode found = FindVesselOrbit(child, pid);
                if (found != null)
                    return found;
            }
            return null;
        }
    }
}
