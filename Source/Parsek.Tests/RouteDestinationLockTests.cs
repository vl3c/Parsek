using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using D = Parsek.Tests.StationMeetingDiagnosticTests;
using SaveStations = Parsek.Tests.LoopedDockFlightFixTests.SaveStations;

namespace Parsek.Tests
{
    /// <summary>
    /// Step 0 of the route destination lock (todo ROUTES-FINISH-1-0-6 C3,
    /// docs/dev/plans/plan-route-destination-lock.md section 7): characterization cells that pin
    /// TODAY's behaviour of the station lock for a two-station route, before any change. Each
    /// cell names what a later step is expected to change, so a flip is a deliberate edit of the
    /// cell, never a silent drift. Pure and headless: the committed RDK-0 flight
    /// (bdock-redock-transfer-recorded: the tug undocks from Station A at 471.57, docks with
    /// Station B at 633.95, undocks at 640.41 and docks with B again at 958.55) loaded through
    /// FixtureCorpus, and synthetic trees from the StationMeetingDiagnosticTests helpers.
    /// </summary>
    [Collection("Sequential")]
    public class RouteDestinationLockTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        private const string Fixture = "bdock-redock-transfer-recorded";
        private const string TreeId = "78573ea3346d4deea0750c6db983ed67";
        private const uint StationAPid = 2710512000u;
        private const uint StationBPid = 2710513000u;
        private const string TugToB = "1902b5ead92b41f38d67f75aae94e4ee"; // 471.57 .. 633.95
        private const string TugBackToB = "7377d37224ef4c5c8e2ccf53568d9649"; // 640.41 .. 958.55
        private const string StationAPiece = "4d13592ffc0c48978029999056e44069";
        private const string FirstBDock = "fea94d8cf31448db849c46a6805a4ff3"; // 633.95, single parent
        private const string SecondBDock = "5b9fcfc52458458fbe494ae40773b39f"; // 958.55, two parents
        private const double FirstBDockUT = 633.95153320279144;
        private const double SecondBDockUT = 958.55153320249622;

        public RouteDestinationLockTests(ITestOutputHelper output)
        {
            this.output = output;
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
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
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        // ---- Fixture loading (FixtureCorpus only) ------------------------------------------

        private sealed class Loaded
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public SaveStations Source;
        }

        private static Loaded Load()
        {
            string saveDir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), Fixture);
            Assert.True(Directory.Exists(saveDir), "fixture missing: " + saveDir);
            ConfigNode scenario = FixtureCorpus.ScenarioNode(saveDir);
            Assert.NotNull(scenario);
            ConfigNode treeNode = scenario.GetNodes("RECORDING_TREE")
                .Single(n => n.GetValue("id") == TreeId);
            RecordingTree tree = RecordingTree.Load(treeNode);
            foreach (Recording rec in tree.Recordings.Values)
            {
                string precTxt = Path.Combine(saveDir, "Parsek", "Recordings", rec.RecordingId + ".prec.txt");
                ConfigNode node = FixtureCorpus.LoadTextNode(precTxt);
                if (node != null)
                    TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, rec);
            }
            ConfigNode names = scenario.GetNode(VesselNameStore.NodeName);
            if (names != null)
                VesselNameStore.Load(names);

            // The live stations: the save's own vessels, read the LoopedDockFlightFixTests way.
            var src = new SaveStations();
            LoopedDockFlightFixTests.CollectVessels(
                FixtureCorpus.LoadTextNode(Path.Combine(saveDir, "persistent.sfs")), src);

            return new Loaded
            {
                Tree = tree,
                Committed = tree.Recordings.Values.OrderBy(r => r.StartUT)
                    .ThenBy(r => r.RecordingId, StringComparer.Ordinal).ToList(),
                Source = src,
            };
        }

        private static int IndexOf(Loaded f, string recordingId)
        {
            int i = f.Committed.FindIndex(r => r.RecordingId == recordingId);
            Assert.True(i >= 0, "recording not loaded: " + recordingId);
            return i;
        }

        // The route's timing window: one member, the tug's leg from start to end.
        private static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> LegWindow(Loaded f, string recordingId)
        {
            int i = IndexOf(f, recordingId);
            Recording r = f.Committed[i];
            return D.Windows((i, r.StartUT, r.EndUT));
        }

        private void Dump(Loaded f, string recordingId)
        {
            Recording r = f.Committed[IndexOf(f, recordingId)];
            foreach (TrackSection s in r.TrackSections)
                output.WriteLine(r.RecordingId.Substring(0, 8) + " " + s.referenceFrame + " " + s.environment
                    + " " + s.startUT.ToString("F2") + ".." + s.endUT.ToString("F2")
                    + " anchorPid=" + s.anchorVesselId + " anchorRec=" + (s.anchorRecordingId ?? "-"));
        }

        private static List<PhaseConstraint> VesselOrbitals(ConstraintExtraction x)
            => x.Constraints.Where(c => c.Kind == ConstraintKind.VesselOrbital).ToList();

        // ---- LSD-5 shape `_1933`: anchors on the start station only -------------------------

        // Today: the tug's approach is anchored in-tree to Station A's piece all the way to the B
        // dock, so the extraction emits one period-only VesselOrbital on A; the lock finds A from
        // that section, then the foreign B dock makes it MultipleStations with no live read, and
        // the extraction is left as it was. Plan step 1a flips this cell (route mode: Locked on B,
        // dock-sourced, A anchors ignored).
        [Fact]
        public void Lsd5StartStationAnchorsOnly_MultipleStations_PeriodOnlyLockOnTheStartStation()
        {
            Loaded f = Load();
            Dump(f, TugToB);
            var windows = LegWindow(f, TugToB);

            ConstraintExtraction x = MissionPeriodicity.ExtractConstraints(null, windows, f.Committed, f.Source);

            Assert.Equal(Support.Supported, x.Support);
            Assert.Equal("Kerbin", x.LaunchBodyName);
            PhaseConstraint onA = Assert.Single(VesselOrbitals(x));
            Assert.Equal(StationAPid, onA.AnchorVesselPid);
            Assert.False(onA.StationLocked);
            Assert.Equal(0.0, onA.LivePhaseBiasSeconds);
            // An orbit start: no pad, so the station constraint is the only one.
            Assert.Single(x.Constraints);

            List<StationMeetingCandidate> docks =
                StationMeetingDiagnostic.FindForeignDocks(f.Tree, windows, f.Committed);
            StationMeetingCandidate bDock = Assert.Single(docks);
            Assert.Equal(FirstBDock, bDock.BranchPointId);
            Assert.Equal(StationBPid, bDock.StationPid);

            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source);

            Assert.Equal(StationLockState.MultipleStations, r.State);
            Assert.True(r.HaveCandidate);
            Assert.Equal(StationMeetingOrigin.RelativeSection, r.Candidate.Origin);
            Assert.Equal(StationAPid, r.Candidate.StationPid);
            Assert.False(r.LiveRead);
            Assert.False(r.HaveMeeting);
            // The extraction is untouched: still the unlocked A constraint.
            PhaseConstraint after = Assert.Single(VesselOrbitals(x));
            Assert.Equal(StationAPid, after.AnchorVesselPid);
            Assert.False(after.StationLocked);

            // One constraint: no relaunch schedule, so no approach plan (the fixed cadence).
            Assert.False(MissionPeriodicity.TryBuildRelaunchSchedule(
                x.Constraints, x.Support, x.UT0, x.UT0, f.Source, out MissionRelaunchSchedule schedule,
                launchBodyName: x.LaunchBodyName));
            Assert.Null(schedule);
        }

        // ---- LSD-5 shape `_1815`: anchors on both stations ---------------------------------

        // The same flight with the tug's long approach section anchored to Station B instead (the
        // shape of a flight whose approach left A's range): two distinct foreign identities, the
        // extraction rejects the rendezvous, the lock falls to the B dock, reads it live, and
        // refuses the dock-sourced constraint for the rejected rendezvous. Plan step 1a flips
        // this cell (route mode: A ignored, Locked on B).
        [Fact]
        public void Lsd5AnchorsOnBothStations_UnsupportedRendezvous_DestinationReadButNotLocked()
        {
            Loaded f = Load();
            Recording tug = f.Committed[IndexOf(f, TugToB)];
            int last = tug.TrackSections.FindLastIndex(s => s.referenceFrame == ReferenceFrame.Relative);
            Assert.True(last > 0, "the tug has no Relative approach section");
            TrackSection approach = tug.TrackSections[last];
            Assert.True(approach.endUT >= FirstBDockUT - 1e-3);
            Assert.Equal(StationAPiece, approach.anchorRecordingId);
            // A still anchors an earlier section; the approach now names B (foreign, by pid).
            Assert.Contains(tug.TrackSections.Take(last), s => s.referenceFrame == ReferenceFrame.Relative
                && s.anchorRecordingId == StationAPiece);
            approach.anchorRecordingId = null;
            approach.anchorVesselId = StationBPid;
            tug.TrackSections[last] = approach;
            var windows = LegWindow(f, TugToB);

            ConstraintExtraction x = MissionPeriodicity.ExtractConstraints(null, windows, f.Committed, f.Source);

            Assert.Equal(Support.UnsupportedRendezvous, x.Support);
            Assert.Contains("multi-rendezvous", x.UnsupportedReason);
            Assert.Empty(VesselOrbitals(x));

            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source);

            Assert.Equal(StationLockState.NoConstraint, r.State);
            Assert.Contains("rendezvous was rejected", r.Reason);
            Assert.Equal(StationMeetingOrigin.DockBranchPoint, r.Candidate.Origin);
            Assert.Equal(StationBPid, r.Candidate.StationPid);
            Assert.Equal(FirstBDock, r.Candidate.BranchPointId);
            Assert.True(r.LiveRead);
            Assert.Equal(StationOrbitClass.Match, r.Match.Class);
            Assert.Empty(VesselOrbitals(x));
            Assert.Equal(Support.UnsupportedRendezvous, x.Support);
        }

        // ---- Review P1: a destination the tree docked with earlier is not foreign ----------

        // The tug's second visit to B (640.41 .. 958.55) ends at a dock with two parents (the tug
        // and B's own in-tree recording, since the first visit put B in the tree): FindForeignDocks
        // drops it, so no lock or approach plan can find the destination dock today. Plan step 1a
        // picks the Dock branch point by the stop's dock UT in route mode, same-tree or not.
        [Fact]
        public void DestinationDockedEarlierInTheTree_TwoParentDock_NotForeign()
        {
            Loaded f = Load();
            BranchPoint second = f.Tree.BranchPoints.Single(b => b.Id == SecondBDock);
            Assert.Equal(BranchPointType.Dock, second.Type);
            Assert.Equal(StationBPid, second.TargetVesselPersistentId);
            Assert.Equal(2, second.ParentRecordingIds.Count);
            Assert.Equal(SecondBDockUT, second.UT, 6);
            var windows = LegWindow(f, TugBackToB);

            Assert.Empty(StationMeetingDiagnostic.FindForeignDocks(f.Tree, windows, f.Committed));
            Assert.False(StationMeetingDiagnostic.TryFindStation(f.Tree, windows, f.Committed, 0, out _));

            // This leg's approach is anchored in-tree to B's own recording (1533a138), so today
            // the relative source still locks B, but meets it at the first anchored instant
            // (640.43, just after the undock), not at the dock; the dock itself is invisible to
            // the lock, the lead clip and the approach plan (all three read FindForeignDocks).
            ConstraintExtraction x = MissionPeriodicity.ExtractConstraints(null, windows, f.Committed, f.Source);
            Assert.Equal(Support.Supported, x.Support);
            Assert.Equal(StationBPid, Assert.Single(VesselOrbitals(x)).AnchorVesselPid);
            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source);
            Assert.Equal(StationLockState.Locked, r.State);
            Assert.Equal(StationMeetingOrigin.RelativeSection, r.Candidate.Origin);
            Assert.Equal(StationBPid, r.Candidate.StationPid);
            Assert.Null(r.Candidate.BranchPointId);
            Assert.Equal(0, r.Candidate.ForeignDockCount);
            Assert.InRange(r.Candidate.UT, 640.42, 640.44);
            Assert.True(r.Candidate.UT < SecondBDockUT - 300.0);
            // The route's whole run (both visits): only the first, foreign, B dock is found.
            int a = IndexOf(f, TugToB), b = IndexOf(f, TugBackToB);
            var both = D.Windows(
                (a, f.Committed[a].StartUT, f.Committed[a].EndUT),
                (b, f.Committed[b].StartUT, f.Committed[b].EndUT));
            StationMeetingCandidate only = Assert.Single(
                StationMeetingDiagnostic.FindForeignDocks(f.Tree, both, f.Committed));
            Assert.Equal(FirstBDock, only.BranchPointId);
        }

        // The single-parent form of the same thing: the station flies as a recording of the tree
        // before the dock, so the same-tree claim (MissionCrossTreeDock.FindSameTreeDockClaims)
        // owns the dock and FindForeignDocks drops it.
        [Fact]
        public void DestinationDockedEarlierInTheTree_ClaimedSingleParentDock_NotForeign()
        {
            RecordingTree tree = D.DockTree(D.StationElements(), out List<Recording> committed);
            Recording s = D.Leg("s", D.StationPid, 50.0, 150.0, D.StationGuid);
            s.ChainId = "S";
            tree.Recordings["s"] = s;
            committed.Add(s);
            var windows = D.Windows((0, 100.0, D.DockUT));

            List<SameTreeDockClaim> claims = MissionCrossTreeDock.FindSameTreeDockClaims(tree);
            SameTreeDockClaim claim = Assert.Single(claims);
            Assert.Equal("bp1", claim.BranchPointId);
            Assert.Equal("s", claim.ClaimedRecordingId);
            Assert.Single(tree.BranchPoints[0].ParentRecordingIds);

            Assert.Empty(StationMeetingDiagnostic.FindForeignDocks(tree, windows, committed));
            ConstraintExtraction x = new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint>(),
                Support = Support.Supported,
                LaunchBodyName = "Kerbin",
                UT0 = 100.0,
            };
            var src = new D.StationBodies { Station = D.LiveStation(D.StationElements()) };
            StationLockResult r = StationPhaseLock.Apply(ref x, tree, windows, committed, src, src);
            Assert.Equal(StationLockState.NoStation, r.State);
            Assert.Equal(0, src.StationReads);
        }

        // ---- Review P2: an anchor that fails to resolve rejects the rendezvous --------------

        private sealed class OneStationBodies : IBodyInfo
        {
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => b == "Kerbin" ? StationMeetingPointTests.KerbinMu : double.NaN;
            public double Radius(string b) => StationMeetingPointTests.KerbinRadius;
            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body)
            {
                bool found = pid == StationBPid;
                p = found ? 2000.0 : double.NaN;
                body = found ? "Kerbin" : null;
                return found;
            }
        }

        private static MissionPeriodicity.VesselAnchorInfo ForeignB(double ut) => new MissionPeriodicity.VesselAnchorInfo
        {
            SectionPid = StationBPid,
            EarliestUT = ut,
            OwnerPid = 111,
            OwnerRecordingId = "tug",
        };

        private static MissionPeriodicity.VesselAnchorInfo Unresolvable(double ut) => new MissionPeriodicity.VesselAnchorInfo
        {
            SectionPid = 0,
            AnchorRecordingId = "gone-recording",
            EarliestUT = ut,
            OwnerPid = 111,
            OwnerRecordingId = "tug",
        };

        private static MissionPeriodicity.VesselOrbitalClassification Classify(
            Dictionary<string, MissionPeriodicity.VesselAnchorInfo> anchors, out string reason)
        {
            return MissionPeriodicity.ClassifyVesselOrbitalConstraint(
                anchors, "Kerbin", 100.0, 111, null, new OneStationBodies(), new List<Recording>(),
                new List<PhaseConstraint>(), out _, out reason, out _);
        }

        // Today an anchor whose recording is not in the committed set rejects the whole
        // rendezvous inside the resolve loop, whichever order it comes in, before any test of
        // which vessel it is. Plan step 1a: in route mode such an anchor is ignored and counted.
        [Fact]
        public void AnchorThatFailsToResolve_RejectsTheRendezvous_BeforeAnyIdentityTest()
        {
            var alone = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo> { ["o:tug|pid:b"] = ForeignB(300.0) };
            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Emitted, Classify(alone, out _));

            var after = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>
            {
                ["o:tug|pid:b"] = ForeignB(300.0),
                ["o:tug|rec:gone"] = Unresolvable(200.0),
            };
            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Rejected, Classify(after, out string r1));
            Assert.Contains("not in the committed set", r1);

            var before = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>
            {
                ["o:tug|rec:gone"] = Unresolvable(200.0),
                ["o:tug|pid:b"] = ForeignB(300.0),
            };
            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Rejected, Classify(before, out string r2));
            Assert.Contains("not in the committed set", r2);

            // The other per-entry reject: a self-anchored section on a partner member with no pid.
            var pidless = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>
            {
                ["o:tug|pid:b"] = ForeignB(300.0),
                ["o:p|pid:self"] = new MissionPeriodicity.VesselAnchorInfo
                {
                    SectionPid = 111, EarliestUT = 250.0, OwnerPid = 0, OwnerRecordingId = "p",
                },
            };
            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Rejected, Classify(pidless, out string r3));
            Assert.Contains("carries no vessel pid", r3);
        }

        // Through the extraction: a member's Relative section anchored only by a recording id the
        // committed set does not hold turns a mission with a good B anchor UnsupportedRendezvous.
        [Fact]
        public void AnchorThatFailsToResolve_ThroughTheExtraction_UnsupportedRendezvous()
        {
            Loaded f = Load();
            Recording tug = f.Committed[IndexOf(f, TugToB)];
            for (int i = 0; i < tug.TrackSections.Count; i++)
            {
                TrackSection s = tug.TrackSections[i];
                if (s.referenceFrame != ReferenceFrame.Relative)
                    continue;
                // Every A section now names B by pid, except the first, which names a recording
                // that is gone.
                s.anchorRecordingId = i == tug.TrackSections.FindIndex(t => t.referenceFrame == ReferenceFrame.Relative)
                    ? "gone-recording"
                    : null;
                s.anchorVesselId = s.anchorRecordingId == null ? StationBPid : 0u;
                tug.TrackSections[i] = s;
            }
            var windows = LegWindow(f, TugToB);

            ConstraintExtraction x = MissionPeriodicity.ExtractConstraints(null, windows, f.Committed, f.Source);

            Assert.Equal(Support.UnsupportedRendezvous, x.Support);
            Assert.Contains("not in the committed set", x.UnsupportedReason);
            Assert.Empty(VesselOrbitals(x));
        }

        // ---- A lone orbit-start constraint builds no relaunch schedule ---------------------

        // An orbit-start route has no pad constraint, so even a correct destination lock is its
        // only constraint, and TryBuildRelaunchSchedule needs two: no schedule, locked or not, so
        // no station approach plan. Plan step 2 adds the lone-locked-station branch and flips the
        // locked half of this cell; the unlocked half stays.
        [Fact]
        public void OneOrbitStartConstraint_BuildsNoRelaunchSchedule()
        {
            var unlocked = new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = 2000.0,
                PhaseOffsetSeconds = 160.0, AnchorVesselPid = StationBPid,
            };
            var locked = unlocked;
            locked.StationLocked = true;
            locked.LivePhaseBiasSeconds = 37.5;
            locked.StationToleranceSeconds = 5.0;
            var bodies = new OneStationBodies();

            foreach (PhaseConstraint c in new[] { unlocked, locked })
            {
                Assert.False(MissionPeriodicity.TryBuildRelaunchSchedule(
                    new List<PhaseConstraint> { c }, Support.Supported, 100.0, 100.0, bodies,
                    out MissionRelaunchSchedule schedule, minSpacingSeconds: 600.0, launchBodyName: "Kerbin"));
                Assert.Null(schedule);
            }

            // Without a station-locked schedule the approach plan refuses, whatever the lock says.
            var lockResult = new StationLockResult
            {
                State = StationLockState.Locked,
                HaveCandidate = true,
                Candidate = new StationMeetingCandidate { StationPid = StationBPid },
            };
            RecordingTree tree = D.DockTree(D.StationElements(), out List<Recording> committed);
            Assert.Null(StationApproachPlanBuilder.TryBuild(
                lockResult, tree, D.Windows((0, 100.0, D.DockUT)), committed, null, out string reason));
            Assert.Equal("no station-locked schedule", reason);
        }
    }
}
