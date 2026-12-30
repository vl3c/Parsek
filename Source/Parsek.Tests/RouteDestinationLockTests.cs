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
        internal const string TreeId = "78573ea3346d4deea0750c6db983ed67";
        internal const uint StationAPid = 2710512000u;
        internal const uint StationBPid = 2710513000u;
        internal const string TugToB = "1902b5ead92b41f38d67f75aae94e4ee"; // 471.57 .. 633.95
        private const string TugBackToB = "7377d37224ef4c5c8e2ccf53568d9649"; // 640.41 .. 958.55
        private const string StationAPiece = "4d13592ffc0c48978029999056e44069";
        private const string FirstBDock = "fea94d8cf31448db849c46a6805a4ff3"; // 633.95, single parent
        private const string SecondBDock = "5b9fcfc52458458fbe494ae40773b39f"; // 958.55, two parents
        internal const double FirstBDockUT = 633.95153320279144;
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

        internal sealed class Loaded
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public SaveStations Source;
        }

        internal static Loaded Load(string fixture = Fixture, string treeId = TreeId)
        {
            string saveDir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            Assert.True(Directory.Exists(saveDir), "fixture missing: " + saveDir);
            ConfigNode scenario = FixtureCorpus.ScenarioNode(saveDir);
            Assert.NotNull(scenario);
            ConfigNode treeNode = scenario.GetNodes("RECORDING_TREE")
                .Single(n => n.GetValue("id") == treeId && n.GetValue("isActive") != "True"); // not the in-flight copy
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

        internal static int IndexOf(Loaded f, string recordingId)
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
        // the extraction is left as it was. Step 1a keeps this cell as it is: it is the rule of
        // every mission that is not a route (no focus). The route-mode flip (Locked on B,
        // dock-sourced, A anchors ignored) is RouteFocus_StartStationAnchorsOnly_LockedOnTheDestinationDock.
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
        // refuses the dock-sourced constraint for the rejected rendezvous. Step 1a keeps this
        // cell for a mission that is not a route; the route-mode flip (A ignored, Locked on B) is
        // RouteFocus_AnchorsOnBothStations_StartStationIgnored_LockedOnTheDestination.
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
        // drops it, so no lock or approach plan can find the destination dock today. Step 1a keeps
        // this cell for a mission that is not a route; in route mode the lock picks the Dock branch
        // point by the stop's dock UT, same-tree or not
        // (RouteFocus_DestinationDockedEarlierInTheTree_LockedAtTheDockFoundByUT).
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
        // which vessel it is. Step 1a keeps this for a mission that is not a route; in route mode
        // such an anchor is ignored and counted (RouteFocus_AnchorThatFailsToResolve_SkippedAndCounted).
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

        // ==== Step 1a: route mode (the backing mission names its destination) ================

        private static StationLockFocus FocusOnB(Loaded f, double dockUT)
        {
            BranchPoint bp = f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Dock
                && Math.Abs(b.UT - dockUT) < 1e-3);
            return new StationLockFocus { StationPid = StationBPid, StationGuid = bp.TargetVesselGuid, DockUT = dockUT };
        }

        private static ConstraintExtraction Extract(Loaded f,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, StationLockFocus focus)
            => MissionPeriodicity.ExtractConstraints(null, windows, f.Committed, f.Source, focus);

        internal static void MoveStation(Loaded f, uint pid, double dSmaMeters)
        {
            StationLiveOrbit o = f.Source.Live[pid];
            o.Elements.semiMajorAxis += dSmaMeters;
            f.Source.Live[pid] = o;
        }

        // catches (C3, the `_1933` shape): a route whose recording holds only start-station
        // anchors not locked to its destination. With the focus the A anchors are ignored (no
        // constraint from them), the lock finds the B dock by the stop's dock UT, reads it live and
        // adds a locked dock-sourced constraint on B whose phase reference is the dock.
        [Fact]
        public void RouteFocus_StartStationAnchorsOnly_LockedOnTheDestinationDock()
        {
            Loaded f = Load();
            var windows = LegWindow(f, TugToB);
            StationLockFocus focus = FocusOnB(f, FirstBDockUT);

            ConstraintExtraction x = Extract(f, windows, focus);

            Assert.True(x.RendezvousFocusApplied);
            Assert.Equal(Support.Supported, x.Support);
            Assert.Empty(VesselOrbitals(x));
            Assert.True(x.RendezvousFocusIgnoredAnchors >= 1, "the A anchors were not counted");
            Assert.Equal(0, x.RendezvousFocusUnresolvedAnchors);

            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source, focus);
            output.WriteLine("state=" + r.State + " reason=" + r.Reason + " miss=" + r.Match.MissDistanceMeters
                + " speedFrom=" + r.Meeting.VelocitySource);

            Assert.Equal(StationLockState.Locked, r.State);
            Assert.True(r.RouteFocus);
            Assert.True(r.DockSourced);
            Assert.Equal(StationMeetingOrigin.DockBranchPoint, r.Candidate.Origin);
            Assert.Equal(StationBPid, r.Candidate.StationPid);
            Assert.Equal(FirstBDock, r.Candidate.BranchPointId);
            Assert.True(r.LiveRead);
            Assert.Equal(StationOrbitClass.Match, r.Match.Class);
            Assert.Equal(0, r.IgnoredDockCount);
            PhaseConstraint onB = Assert.Single(VesselOrbitals(x));
            Assert.Equal(StationBPid, onB.AnchorVesselPid);
            Assert.True(onB.StationLocked);
            Assert.Equal(FirstBDockUT - x.UT0, onB.PhaseOffsetSeconds, 6);
        }

        // catches (C3, the `_1815` shape): anchors on both stations rejecting the rendezvous of a
        // route. With the focus A's anchor is ignored, B's emits the constraint, and the lock
        // meets B on the approach section anchored foreign to B that reaches the 633.95 dock.
        [Fact]
        public void RouteFocus_AnchorsOnBothStations_StartStationIgnored_LockedOnTheDestination()
        {
            Loaded f = Load();
            Recording tug = f.Committed[IndexOf(f, TugToB)];
            int last = tug.TrackSections.FindLastIndex(s => s.referenceFrame == ReferenceFrame.Relative);
            TrackSection approach = tug.TrackSections[last];
            approach.anchorRecordingId = null;
            approach.anchorVesselId = StationBPid;
            tug.TrackSections[last] = approach;
            var windows = LegWindow(f, TugToB);
            StationLockFocus focus = FocusOnB(f, FirstBDockUT);

            ConstraintExtraction x = Extract(f, windows, focus);

            Assert.Equal(Support.Supported, x.Support);
            Assert.True(x.RendezvousFocusIgnoredAnchors >= 1);
            Assert.Equal(StationBPid, Assert.Single(VesselOrbitals(x)).AnchorVesselPid);

            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source, focus);
            output.WriteLine("state=" + r.State + " origin=" + r.Candidate.Origin + " ut=" + r.Candidate.UT
                + " reason=" + r.Reason);

            // The focus meets B on the approach run that reaches the B dock (the run rule of the
            // approach plan), reads it live, and names the dock. The relabelled section's frames
            // are still the A-relative offsets the recorder wrote, so the live class depends on
            // geometry the relabel does not carry: the cell pins the decision, not the class (the
            // fixture's own dock-sourced lock is Locked, the cell above).
            Assert.True(r.RouteFocus);
            Assert.Equal(StationMeetingOrigin.RelativeSection, r.Candidate.Origin);
            Assert.Equal(approach.startUT, r.Candidate.UT, 6);
            Assert.Equal(StationBPid, r.Candidate.StationPid);
            Assert.Equal(FirstBDock, r.Candidate.BranchPointId);
            Assert.True(r.LiveRead);
            Assert.Contains(r.State, new[] { StationLockState.Locked, StationLockState.NotMatched });
            PhaseConstraint onB = Assert.Single(VesselOrbitals(x));
            Assert.Equal(StationBPid, onB.AnchorVesselPid);
            Assert.Equal(r.State == StationLockState.Locked, onB.StationLocked);
        }

        // catches (review P1): an in-tree destination dock invisible to a route's lock. The second
        // B visit ends at a two-parent dock; the focus finds it by the dock UT, reads the station's
        // velocity from the docked stack or B's own in-tree recording, and moves the emitted
        // constraint's phase reference from the first anchored instant (640.43) to the dock.
        [Fact]
        public void RouteFocus_DestinationDockedEarlierInTheTree_LockedAtTheDockFoundByUT()
        {
            Loaded f = Load();
            var windows = LegWindow(f, TugBackToB);
            BranchPoint second = f.Tree.BranchPoints.Single(b => b.Id == SecondBDock);
            string stationPiece = second.ParentRecordingIds.Single(id => id != TugBackToB);
            StationLockFocus focus = FocusOnB(f, SecondBDockUT);

            ConstraintExtraction x = Extract(f, windows, focus);
            PhaseConstraint before = Assert.Single(VesselOrbitals(x));
            Assert.InRange(before.PhaseOffsetSeconds + x.UT0, 640.42, 640.44);

            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source, focus);
            output.WriteLine("state=" + r.State + " miss=" + r.Match.MissDistanceMeters + " speedFrom="
                + r.Meeting.VelocitySource + " stationRec=" + r.Candidate.StationRecording?.RecordingId);

            Assert.Equal(StationLockState.Locked, r.State);
            Assert.True(r.DockSourced);
            Assert.Equal(StationMeetingOrigin.DockBranchPoint, r.Candidate.Origin);
            Assert.Equal(SecondBDock, r.Candidate.BranchPointId);
            Assert.Equal(SecondBDockUT, r.Candidate.UT, 6);
            Assert.Equal(TugBackToB, r.Candidate.Carrier.RecordingId);
            Assert.Equal(stationPiece, r.Candidate.StationRecording?.RecordingId);
            Assert.True(r.Meeting.HasVelocity, "no station velocity at the in-tree dock");
            Assert.Equal(StationOrbitClass.Match, r.Match.Class);
            PhaseConstraint after = Assert.Single(VesselOrbitals(x));
            Assert.True(after.StationLocked);
            Assert.Equal(SecondBDockUT - x.UT0, after.PhaseOffsetSeconds, 6);
        }

        // catches: a route that visits one station twice meeting it at the first dock with it. The
        // dock UT the route names chooses the visit, over the whole run's windows.
        [Fact]
        public void RouteFocus_StationVisitedTwice_TheDockUTChoosesTheVisit()
        {
            Loaded f = Load();
            int a = IndexOf(f, TugToB), b = IndexOf(f, TugBackToB);
            var both = D.Windows(
                (a, f.Committed[a].StartUT, f.Committed[a].EndUT),
                (b, f.Committed[b].StartUT, f.Committed[b].EndUT));

            foreach (var want in new[] { (FirstBDockUT, FirstBDock), (SecondBDockUT, SecondBDock) })
            {
                StationLockFocus focus = FocusOnB(f, want.Item1);
                Assert.True(StationMeetingDiagnostic.TryFindFocusedStation(
                    f.Tree, both, f.Committed, focus, out StationMeetingCandidate c, out StationMeetingCandidate dock,
                    out int ignored, out string reason), reason);
                Assert.Equal(want.Item2, dock.BranchPointId);
                Assert.Equal(want.Item2, c.BranchPointId);
                Assert.Equal(0, ignored);

                ConstraintExtraction x = Extract(f, both, focus);
                StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, both, f.Committed, f.Source, f.Source, focus);
                Assert.Equal(StationLockState.Locked, r.State);
                Assert.Equal(want.Item2, r.Candidate.BranchPointId);
                Assert.Equal(want.Item1 - x.UT0, Assert.Single(VesselOrbitals(x)).PhaseOffsetSeconds, 6);
            }

            // A dock UT more than a second from every dock finds none: no station, no reading.
            StationLockFocus off = FocusOnB(f, FirstBDockUT);
            off.DockUT = FirstBDockUT + 2.0;
            ConstraintExtraction xo = Extract(f, both, off);
            StationLockResult ro = StationPhaseLock.Apply(ref xo, f.Tree, both, f.Committed, f.Source, f.Source, off);
            Assert.Equal(StationLockState.NoStation, ro.State);
            Assert.False(ro.HaveCandidate);
            Assert.Contains("route destination dock not in the windows", ro.Reason);
        }

        // catches: the station approach plan docking at the first foreign dock with the station
        // instead of the dock the route's lock chose (lock plan gap 9): a second visit planned at
        // the first, and an in-tree dock (its other parent is the station's own recording, which
        // no foreign-dock walk returns) planned at none.
        [Fact]
        public void RouteFocus_ApproachPlan_DocksAtTheDockTheLockChose()
        {
            Loaded f = Load();
            var schedule = new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0, null,
                new StationLockScheduleInput { StationGroup = StationScheduleGroup.Anchor, StationIndex = -1 });
            int a = IndexOf(f, TugToB), b = IndexOf(f, TugBackToB);
            var both = D.Windows(
                (a, f.Committed[a].StartUT, f.Committed[a].EndUT),
                (b, f.Committed[b].StartUT, f.Committed[b].EndUT));

            foreach (var want in new[] { (FirstBDockUT, FirstBDock, TugToB), (SecondBDockUT, SecondBDock, TugBackToB) })
            {
                StationLockFocus focus = FocusOnB(f, want.Item1);
                ConstraintExtraction x = Extract(f, both, focus);
                StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, both, f.Committed, f.Source, f.Source, focus);
                Assert.Equal(StationLockState.Locked, r.State);
                Assert.True(r.HaveDock);
                Assert.Equal(want.Item2, r.Dock.BranchPointId);
                LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                    r, f.Tree, both, f.Committed, schedule, out string reason);
                Assert.True(plan != null, reason);
                output.WriteLine(plan.Describe());
                Assert.Equal(want.Item2, plan.DockBranchPointId);
                Assert.Equal(want.Item1, plan.DockUT, 6);
                Assert.Equal(want.Item3, plan.CarrierRecordingId);
                Assert.Equal(StationBPid, plan.StationPid);
                // Neither visit has a foreign-anchored run to B (the first leg's sections are
                // anchored to Station A's recording, the second's in-tree): both re-anchor their
                // run onto B from where the recording has B at the dock (todo
                // ROUTE-APPROACH-ANCHORED-TO-START-STATION), a live approach.
                Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
                Assert.True(plan.IsReanchored, plan.Describe());
            }

            // The second visit's leg alone: no foreign dock in its window, so before gap 9 the
            // route had no plan; the lock's dock gives it one.
            var second = LegWindow(f, TugBackToB);
            StationLockFocus onSecond = FocusOnB(f, SecondBDockUT);
            ConstraintExtraction xs = Extract(f, second, onSecond);
            StationLockResult rs = StationPhaseLock.Apply(ref xs, f.Tree, second, f.Committed, f.Source, f.Source, onSecond);
            Assert.Empty(StationMeetingDiagnostic.FindForeignDocks(f.Tree, second, f.Committed));
            LoopStationApproachPlan secondPlan = StationApproachPlanBuilder.TryBuild(
                rs, f.Tree, second, f.Committed, schedule, out string secondReason);
            Assert.True(secondPlan != null, secondReason);
            Assert.Equal(SecondBDock, secondPlan.DockBranchPointId);
            Assert.Equal(SecondBDockUT, secondPlan.DockUT, 6);

            // Without the lock's dock (no route focus, every other unit) the plan takes the first
            // foreign dock with the station: the second visit's lock then plans the first visit,
            // which is what the route did before gap 9.
            StationLockFocus focusSecond = FocusOnB(f, SecondBDockUT);
            ConstraintExtraction xn = Extract(f, both, focusSecond);
            StationLockResult rn = StationPhaseLock.Apply(ref xn, f.Tree, both, f.Committed, f.Source, f.Source, focusSecond);
            rn.HaveDock = false;
            LoopStationApproachPlan firstPlan = StationApproachPlanBuilder.TryBuild(
                rn, f.Tree, both, f.Committed, schedule, out _);
            Assert.NotNull(firstPlan);
            Assert.Equal(FirstBDock, firstPlan.DockBranchPointId);
            rn.HaveDock = true;
            rn.RouteFocus = false;
            firstPlan = StationApproachPlanBuilder.TryBuild(rn, f.Tree, both, f.Committed, schedule, out _);
            Assert.Equal(FirstBDock, firstPlan.DockBranchPointId);

            // A route dock with no carrier is refused with its reason, never a guess.
            rn.RouteFocus = true;
            StationMeetingCandidate noCarrier = rn.Dock;
            noCarrier.Carrier = null;
            rn.Dock = noCarrier;
            Assert.Null(StationApproachPlanBuilder.TryBuild(rn, f.Tree, both, f.Committed, schedule, out string why));
            Assert.Equal("the route's destination dock has no carrier", why);
        }

        // catches: the first B visit's approach (recorded against Station A's in-tree recording
        // 4d13592 from 475.01 to the dock) not carried onto B, so the ghost docks beside A's
        // recorded spot carried with live A, 330-410 m from live B (todo
        // ROUTE-APPROACH-ANCHORED-TO-START-STATION). The re-anchored frames come from where the
        // recording has B at the dock (the docked stack's first A-relative frame): the ship ends
        // within a metre of B's frame origin, and every frame is a rigid move of the recorded one.
        [Fact]
        public void FirstBVisit_ApproachAgainstStationA_ReanchoredOntoB()
        {
            Loaded f = Load();
            var schedule = new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0, null,
                new StationLockScheduleInput { StationGroup = StationScheduleGroup.Anchor, StationIndex = -1 });
            var leg = LegWindow(f, TugToB);
            StationLockFocus focus = FocusOnB(f, FirstBDockUT);
            ConstraintExtraction x = Extract(f, leg, focus);
            StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, leg, f.Committed, f.Source, f.Source, focus);
            Assert.True(r.HaveDock);
            LoopStationApproachPlan plan = StationApproachPlanBuilder.TryBuild(
                r, f.Tree, leg, f.Committed, schedule, out string reason);
            Assert.True(plan != null, reason);
            output.WriteLine(plan.Describe());
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.True(plan.IsReanchored);
            Assert.Contains("recording " + StationAPiece + " via docked stack ", plan.ReanchoredFrom);
            Assert.Contains(" reanchoredFrom=recording " + StationAPiece, plan.Describe());

            Recording carrier = f.Committed[IndexOf(f, TugToB)];
            TrackSection run = carrier.TrackSections[plan.SectionIndex];
            Assert.Equal(plan.SectionIndex, plan.LastSectionIndex);
            Assert.Equal(StationAPiece, run.anchorRecordingId);
            Assert.Equal(475.01, plan.SectionStartUT, 2);
            Assert.Equal(run.frames.Count, plan.ReanchoredFrames.Count);
            // The middle third of the run is the hand-over.
            double third = (FirstBDockUT - plan.SectionStartUT) / 3.0;
            Assert.Equal(plan.SectionStartUT + third, plan.MeetingUT, 6);
            Assert.Equal(plan.SectionStartUT + 2.0 * third, plan.HandOverEndUT, 6);

            TrajectoryPoint last = plan.ReanchoredFrames[plan.ReanchoredFrames.Count - 1];
            double atDock = new Vector3d(last.latitude, last.longitude, last.altitude).magnitude;
            Assert.InRange(atDock, 0.0, 2.0);
            TrajectoryPoint first = plan.ReanchoredFrames[0];
            Assert.InRange(new Vector3d(first.latitude, first.longitude, first.altitude).magnitude, 50.0, 400.0);
            for (int i = 1; i < run.frames.Count; i++)
            {
                Vector3d a0 = Pos(run.frames[i - 1]), a1 = Pos(run.frames[i]);
                Vector3d b0 = Pos(plan.ReanchoredFrames[i - 1]), b1 = Pos(plan.ReanchoredFrames[i]);
                // A float quaternion carries the station's turn: millimetre agreement.
                Assert.True(Math.Abs((a1 - a0).magnitude - (b1 - b0).magnitude) < 1e-3, "frame " + i);
                Assert.Equal(run.frames[i].ut, plan.ReanchoredFrames[i].ut);
            }

            // The station's pose needs a recording that IS the station on the run's anchor: none
            // for another pid, so that plan would stay timing only.
            Assert.True(StationApproachPlanBuilder.TryFindStationPoseOnAnchor(
                f.Tree, r.Dock, carrier, run, StationBPid, plan.StationGuid, FirstBDockUT,
                out _, out _, out string source));
            Assert.StartsWith("docked stack ", source);
            Assert.False(StationApproachPlanBuilder.TryFindStationPoseOnAnchor(
                f.Tree, r.Dock, carrier, run, 12345u, null, FirstBDockUT, out _, out _, out _));

            // A parent-anchored carrier draws its sections body-fixed and never blends: it keeps
            // the timing-only plan.
            carrier.ParentAnchorRecordingId = StationAPiece;
            try
            {
                LoopStationApproachPlan parented = StationApproachPlanBuilder.TryBuild(
                    r, f.Tree, leg, f.Committed, schedule, out string parentedReason);
                Assert.True(parented != null, parentedReason);
                Assert.Equal(StationApproachMode.TimingOnly, parented.Mode);
                Assert.False(parented.IsReanchored);
            }
            finally
            {
                carrier.ParentAnchorRecordingId = null;
            }
        }

        private static Vector3d Pos(TrajectoryPoint p) => new Vector3d(p.latitude, p.longitude, p.altitude);

        // catches (review P1, the single-parent form): the same-tree claim hiding the dock from a
        // route; the focus finds it and reads the station from the claimed recording.
        [Fact]
        public void RouteFocus_ClaimedSingleParentDock_FoundByUT()
        {
            RecordingTree tree = D.DockTree(D.StationElements(), out List<Recording> committed);
            Recording s = D.Leg("s", D.StationPid, 50.0, 150.0, D.StationGuid);
            s.ChainId = "S";
            tree.Recordings["s"] = s;
            committed.Add(s);
            var windows = D.Windows((0, 100.0, D.DockUT));
            var focus = new StationLockFocus { StationPid = D.StationPid, StationGuid = D.StationGuid, DockUT = D.DockUT };
            ConstraintExtraction x = new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint>(),
                Support = Support.Supported,
                LaunchBodyName = "Kerbin",
                UT0 = 100.0,
            };
            var src = new D.StationBodies { Station = D.LiveStation(D.StationElements()) };

            StationLockResult r = StationPhaseLock.Apply(ref x, tree, windows, committed, src, src, focus);

            Assert.Equal(StationLockState.Locked, r.State);
            Assert.Equal("bp1", r.Candidate.BranchPointId);
            Assert.Equal("s", r.Candidate.StationRecording?.RecordingId);
            Assert.Equal(1, src.StationReads);
            PhaseConstraint c = Assert.Single(x.Constraints);
            Assert.Equal(D.DockUT - 100.0, c.PhaseOffsetSeconds, 6);
        }

        // catches (review P2): an anchor that does not resolve rejecting a route's rendezvous. With
        // the focus it is skipped and counted, whichever order it comes in; an anchor of another
        // vessel is ignored; a focus on another vessel leaves no foreign anchor.
        [Fact]
        public void RouteFocus_AnchorThatFailsToResolve_SkippedAndCounted()
        {
            var focus = new StationLockFocus { StationPid = StationBPid, DockUT = 400.0 };
            MissionPeriodicity.VesselOrbitalClassification Run(
                Dictionary<string, MissionPeriodicity.VesselAnchorInfo> anchors, StationLockFocus fo,
                out MissionPeriodicity.RendezvousFocusTally tally, out PhaseConstraint c)
                => MissionPeriodicity.ClassifyVesselOrbitalConstraint(
                    anchors, "Kerbin", 100.0, 111, null, new OneStationBodies(), new List<Recording>(),
                    new List<PhaseConstraint>(), fo, out c, out _, out _, out tally);

            foreach (bool unresolvedFirst in new[] { false, true })
            {
                var anchors = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>();
                if (unresolvedFirst) anchors["o:tug|rec:gone"] = Unresolvable(200.0);
                anchors["o:tug|pid:b"] = ForeignB(300.0);
                if (!unresolvedFirst) anchors["o:tug|rec:gone"] = Unresolvable(200.0);
                Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Emitted,
                    Run(anchors, focus, out var tally, out PhaseConstraint c));
                Assert.Equal(1, tally.Unresolved);
                Assert.Equal(0, tally.Ignored);
                Assert.Equal(StationBPid, c.AnchorVesselPid);
                Assert.Equal(200.0, c.PhaseOffsetSeconds, 6);
            }

            var withA = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>
            {
                ["o:tug|pid:a"] = new MissionPeriodicity.VesselAnchorInfo
                {
                    SectionPid = StationAPid, EarliestUT = 150.0, OwnerPid = 111, OwnerRecordingId = "tug",
                },
                ["o:tug|pid:b"] = ForeignB(300.0),
                ["o:p|pid:self"] = new MissionPeriodicity.VesselAnchorInfo
                {
                    SectionPid = 111, EarliestUT = 250.0, OwnerPid = 0, OwnerRecordingId = "p",
                },
            };
            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Emitted, Run(withA, focus, out var t2, out PhaseConstraint c2));
            Assert.Equal(1, t2.Ignored);
            Assert.Equal(1, t2.Unresolved);
            Assert.Equal(new[] { StationAPid.ToString() }, t2.IgnoredPids);
            Assert.Equal(300.0 - 100.0, c2.PhaseOffsetSeconds, 6);

            var onA = new StationLockFocus { StationPid = StationAPid + 7, DockUT = 400.0 };
            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.NoForeignAnchor,
                Run(withA, onA, out var t3, out _));
            Assert.Equal(2, t3.Ignored);
        }

        // catches (review P2 through the extraction): the route with an unresolvable anchor stays
        // Supported with its destination constraint.
        [Fact]
        public void RouteFocus_AnchorThatFailsToResolve_ThroughTheExtraction_Supported()
        {
            Loaded f = Load();
            Recording tug = f.Committed[IndexOf(f, TugToB)];
            int firstRel = tug.TrackSections.FindIndex(t => t.referenceFrame == ReferenceFrame.Relative);
            for (int i = 0; i < tug.TrackSections.Count; i++)
            {
                TrackSection s = tug.TrackSections[i];
                if (s.referenceFrame != ReferenceFrame.Relative)
                    continue;
                s.anchorRecordingId = i == firstRel ? "gone-recording" : null;
                s.anchorVesselId = s.anchorRecordingId == null ? StationBPid : 0u;
                tug.TrackSections[i] = s;
            }
            var windows = LegWindow(f, TugToB);

            ConstraintExtraction x = Extract(f, windows, FocusOnB(f, FirstBDockUT));

            Assert.Equal(Support.Supported, x.Support);
            Assert.Equal(1, x.RendezvousFocusUnresolvedAnchors);
            Assert.Equal(0, x.RendezvousFocusIgnoredAnchors);
            Assert.Equal(StationBPid, Assert.Single(VesselOrbitals(x)).AnchorVesselPid);
        }

        // ---- The reading and the hold -----------------------------------------------------

        internal static Parsek.Logistics.Route TwoStationRoute()
        {
            return new Parsek.Logistics.Route
            {
                Id = "route-ab", Name = "A to B", Status = Parsek.Logistics.RouteStatus.Active,
                Origin = new RouteEndpoint { VesselPersistentId = StationAPid },
                BackingMissionTreeId = TreeId,
                RecordedOriginUndockUT = 471.57,
                RecordedDockUT = FirstBDockUT,
                Stops = new List<Parsek.Logistics.RouteStop>
                {
                    new Parsek.Logistics.RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = StationBPid } },
                },
            };
        }

        // catches (C3 hold): a moved destination not holding a two-station route. Today (no focus)
        // the `_1933` reading names the START station with no live read, so a moved B never holds
        // the route; with the route's backing mission (its destination named by BuildMission) the
        // reading names B with a live read, a moved B holds the route at stop 0, and B back
        // releases it. A moved A still holds it first, through the origin reading.
        [Fact]
        public void RouteFocus_DestinationMoved_ReadingNotMatched_RouteHoldsOnTheDestinationStop()
        {
            StationLoopCancel.ResetForTesting();
            try
            {
                Loaded f = Load();
                var windows = LegWindow(f, TugToB);
                Parsek.Logistics.Route route = TwoStationRoute();
                Mission mission = Parsek.Logistics.RouteBackingMission.BuildMission(route, 1000.0);
                StationLockFocus focus = MissionTripTestSupport.KnownDestination(mission);
                Assert.True(focus.IsSet);
                Assert.Equal(StationBPid, focus.StationPid);
                Assert.Equal(FirstBDockUT, focus.DockUT);
                Assert.Equal(StationAPid, mission.KnownTrip.StartFocus.StationPid);
                string mid = mission.Id;

                StationLockResult Read(StationLockFocus fo)
                {
                    ConstraintExtraction x = Extract(f, windows, fo);
                    StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source, fo);
                    StationLoopCancel.ObserveRouteBacking(mission, r, f.Committed);
                    return r;
                }

                // Today's rule (no focus), B moved: the reading names A and the route runs.
                MoveStation(f, StationBPid, 20000.0);
                StationLockResult today = Read(StationLockFocus.None);
                Assert.Equal(StationLockState.MultipleStations, today.State);
                Assert.True(StationLoopCancel.TryGetRouteBackingReading(mid, out StationLoopReading r0));
                Assert.Equal(StationAPid, r0.StationPid);
                Assert.False(r0.NotMatched);
                Assert.False(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out _, out _, out _));

                // Route mode, B moved: the reading names B, not matched; the route holds at stop 0.
                StationLockResult moved = Read(focus);
                Assert.Equal(StationLockState.NotMatched, moved.State);
                Assert.True(StationLoopCancel.TryGetRouteBackingReading(mid, out StationLoopReading r1));
                Assert.Equal(StationBPid, r1.StationPid);
                Assert.True(r1.NotMatched);
                Assert.Equal(StationOrbitClass.Moved, r1.Class);
                Assert.True(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out string detail, out int stop, out _));
                Assert.Equal(0, stop);
                Assert.StartsWith("stop-0-endpoint-station-off-orbit:Moved", detail);

                // B back: matched, the route runs.
                MoveStation(f, StationBPid, -20000.0);
                Assert.Equal(StationLockState.Locked, Read(focus).State);
                Assert.True(StationLoopCancel.TryGetRouteBackingReading(mid, out StationLoopReading r2));
                Assert.False(r2.NotMatched);
                Assert.False(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out _, out _, out _));

                // A moved: the origin reading holds the route first, the destination unchanged.
                MoveStation(f, StationAPid, 20000.0);
                StationLockResult origin = StationOriginLock.Read(mission.KnownTrip, f.Tree, null, f.Source);
                StationLoopCancel.ObserveRouteBackingOrigin(mission, origin, f.Committed);
                Assert.Equal(StationLockState.NotMatched, origin.State);
                Assert.Equal(StationLockState.Locked, Read(focus).State);
                Assert.True(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out string originDetail, out int originStop, out _));
                Assert.Equal(-1, originStop);
                Assert.True(Parsek.Logistics.RouteStationOrbitGate.IsOriginStationHold(originDetail));
            }
            finally
            {
                StationLoopCancel.ResetForTesting();
            }
        }

        // catches (lock plan R-4): a route A to B to C timed to its LAST station. The launch is
        // timed by the first leg (the open Q1's recommended answer, each leg on its own), so the
        // backing mission's destination is B (stop 0, its dock UT) and C is not focused. A moved
        // B holds the route at stop 0 and B back releases it; a moved A holds it first through
        // the origin reading; a not-matched reading that names C maps to C's stop 1. C itself
        // has no reading of its own until lock plan step 6 (one reading per station), so this
        // cell pins the stations that hold today.
        [Fact]
        public void RouteFocus_ThreeStations_TimedToTheFirstLegStation_StationsStillHold()
        {
            const uint StationCPid = 2710519999u;
            StationLoopCancel.ResetForTesting();
            try
            {
                Loaded f = Load();
                var windows = LegWindow(f, TugToB);
                Parsek.Logistics.Route route = TwoStationRoute();
                route.Id = "route-abc";
                route.Name = "A to B to C";
                route.Stops = new List<Parsek.Logistics.RouteStop>
                {
                    new Parsek.Logistics.RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = StationBPid },
                        RecordedDockUT = FirstBDockUT,
                    },
                    new Parsek.Logistics.RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = StationCPid },
                        RecordedDockUT = 900.0,
                    },
                };

                Assert.Equal(0, Parsek.Logistics.RouteBackingMission.ChooseDestinationStopIndex(route));
                Mission mission = Parsek.Logistics.RouteBackingMission.BuildMission(route, 1000.0);
                StationLockFocus focus = MissionTripTestSupport.KnownDestination(mission);
                Assert.Equal(StationBPid, focus.StationPid);
                Assert.Equal(FirstBDockUT, focus.DockUT);
                string mid = mission.Id;

                StationLockResult Read()
                {
                    ConstraintExtraction x = Extract(f, windows, focus);
                    StationLockResult r = StationPhaseLock.Apply(ref x, f.Tree, windows, f.Committed, f.Source, f.Source, focus);
                    StationLoopCancel.ObserveRouteBacking(mission, r, f.Committed);
                    return r;
                }

                Assert.Equal(StationLockState.Locked, Read().State);
                Assert.False(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out _, out _, out _));

                MoveStation(f, StationBPid, 20000.0);
                Assert.Equal(StationLockState.NotMatched, Read().State);
                Assert.True(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out string detail, out int stop, out _));
                Assert.Equal(0, stop);
                Assert.StartsWith("stop-0-endpoint-station-off-orbit:Moved", detail);

                MoveStation(f, StationBPid, -20000.0);
                Assert.Equal(StationLockState.Locked, Read().State);
                Assert.False(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out _, out _, out _));

                MoveStation(f, StationAPid, 20000.0);
                StationLockResult origin = StationOriginLock.Read(mission.KnownTrip, f.Tree, null, f.Source);
                StationLoopCancel.ObserveRouteBackingOrigin(mission, origin, f.Committed);
                Assert.Equal(StationLockState.NotMatched, origin.State);
                Assert.True(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(route, mid, out string originDetail, out int originStop, out _));
                Assert.Equal(-1, originStop);
                Assert.True(Parsek.Logistics.RouteStationOrbitGate.IsOriginStationHold(originDetail));

                Assert.Equal(1, Parsek.Logistics.RouteStationOrbitGate.FindHeldStop(route, StationCPid, null));
            }
            finally
            {
                StationLoopCancel.ResetForTesting();
            }
        }

        // ---- A cross-parent route keeps today's extraction and lock ------------------------

        private const uint KerbinStationPid = 5151u;
        private const uint DunaStationPid = 6262u;
        private const double DunaDockUT = 2200.0;

        // Kerbin and Duna around the Sun (Duna is not a child of Kerbin), the Kerbin station in
        // a closed Kerbin orbit, the Duna station in a closed Duna orbit, and no live station
        // geometry (a read finds no vessel).
        private sealed class CrossParentBodies : IBodyInfo, IStationGeometrySource
        {
            public double RotationPeriod(string b) => b == "Kerbin" ? 21549.425 : b == "Duna" ? 65517.86 : double.NaN;
            public double OrbitPeriod(string b) => b == "Kerbin" ? 9203544.6 : b == "Duna" ? 17315400.0 : double.NaN;
            public string ReferenceBodyName(string b) => b == "Kerbin" || b == "Duna" ? "Sun" : null;
            public double SoiRadius(string b) => b == "Kerbin" ? 84159286.0 : b == "Duna" ? 47921949.0 : double.NaN;
            public double OrbitalVelocity(string b) => b == "Kerbin" ? 9284.5 : b == "Duna" ? 7915.0 : double.NaN;
            public double GravParameter(string b) => b == "Kerbin" ? StationMeetingPointTests.KerbinMu : double.NaN;
            public double Radius(string b) => StationMeetingPointTests.KerbinRadius;

            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body)
            {
                p = pid == KerbinStationPid ? 2000.0 : pid == DunaStationPid ? 3000.0 : double.NaN;
                body = pid == KerbinStationPid ? "Kerbin" : pid == DunaStationPid ? "Duna" : null;
                return body != null;
            }

            public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string bodyName) => StationMeetingPointTests.Bodies(bodyName);
            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid) => default(StationLiveOrbit);
        }

        private static Recording CrossParentLeg(string id, double start, double end, string body,
            SegmentEnvironment env, ReferenceFrame frame)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Tug", IsDebris = false, ChainId = "C",
                ExplicitStartUT = start, ExplicitEndUT = end, StartBodyName = body, SegmentBodyName = body,
            };
            var seg = new OrbitSegment { startUT = start, endUT = end, bodyName = body, semiMajorAxis = 700000 };
            if (frame == ReferenceFrame.OrbitalCheckpoint)
                rec.OrbitSegments.Add(seg);
            rec.TrackSections.Add(new TrackSection
            {
                environment = env, referenceFrame = frame,
                source = frame == ReferenceFrame.OrbitalCheckpoint ? TrackSectionSource.Checkpoint : TrackSectionSource.Active,
                startUT = start, endUT = end,
                frames = frame == ReferenceFrame.OrbitalCheckpoint
                    ? new List<TrajectoryPoint>()
                    : new List<TrajectoryPoint>
                    {
                        new TrajectoryPoint { ut = start, bodyName = body, rotation = UnityEngine.Quaternion.identity },
                        new TrajectoryPoint { ut = end, bodyName = body, rotation = UnityEngine.Quaternion.identity },
                    },
                checkpoints = frame == ReferenceFrame.OrbitalCheckpoint
                    ? new List<OrbitSegment> { seg }
                    : new List<OrbitSegment>(),
            });
            return rec;
        }

        // A two-station route from a Kerbin station to a Duna station (the `_1933` shape across
        // parents): the tug's Kerbin leg is anchored to the Kerbin station only (it undocks from
        // it), the transfer reaches Duna, and the Duna leg docks with the Duna station at 2200,
        // which no recording of the tree claims (the merged child carries the station's pid).
        private static RecordingTree CrossParentRouteTree(out List<Recording> committed)
        {
            Recording ascent = CrossParentLeg("s", 1000, 1100, "Kerbin", SegmentEnvironment.Atmospheric, ReferenceFrame.Absolute);
            Recording kerbin = CrossParentLeg("o", 1100, 1600, "Kerbin", SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint);
            kerbin.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative,
                source = TrackSectionSource.Active, startUT = 1150, endUT = 1250, anchorVesselId = KerbinStationPid,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
            });
            Recording duna = CrossParentLeg("a", 1600, DunaDockUT, "Duna", SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint);
            Recording docked = CrossParentLeg("b", DunaDockUT, 2300, "Duna", SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint);
            docked.ChainId = null;
            docked.VesselPersistentId = DunaStationPid;
            ascent.ChainIndex = 0;
            kerbin.ChainIndex = 1;
            duna.ChainIndex = 2;
            var tree = new RecordingTree { Id = "t-cross-parent", RootRecordingId = "s" };
            foreach (Recording r in new[] { ascent, kerbin, duna, docked })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(D.Dock("bp-duna", "a", "b", DunaDockUT, DunaStationPid));
            committed = new List<Recording> { ascent, kerbin, duna, docked };
            return tree;
        }

        private static string DescribeExtraction(ConstraintExtraction x)
            => "support=" + x.Support + " reason=" + (x.UnsupportedReason ?? "-")
                + " applied=" + x.RendezvousFocusApplied
                + " ignored=" + x.RendezvousFocusIgnoredAnchors + " unresolved=" + x.RendezvousFocusUnresolvedAnchors
                + " constraints=[" + string.Join("; ", x.Constraints.Select(c => c.Kind + "(" + c.BodyName + ")"
                    + " P=" + c.PeriodSeconds.ToString("R") + " off=" + c.PhaseOffsetSeconds.ToString("R")
                    + " pid=" + c.AnchorVesselPid + " parent=" + c.RelativeToParent)) + "]";

        // catches (review of C3 step 1a): the destination focus reaching a cross-parent route. The
        // re-aim arrival hold owns a mission whose orbit body is not a child of the launch body,
        // so its extraction stays today's: the focus is not applied, the start station's anchor
        // still emits its constraint (no anchor ignored), and the extraction is the one built with
        // no focus.
        [Fact]
        public void RouteFocus_CrossParentDestination_ExtractionKeepsTodaysRules()
        {
            RecordingTree tree = CrossParentRouteTree(out List<Recording> committed);
            var structure = MissionStructureBuilder.Build(tree);
            var view = MissionThroughLineBuilder.Build(structure);
            var compRoots = MissionCompositionBuilder.Build(structure);
            var bodies = new CrossParentBodies();
            var focus = new StationLockFocus { StationPid = DunaStationPid, DockUT = DunaDockUT };

            ConstraintExtraction focused = MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), bodies, -1.0, focus);
            ConstraintExtraction plain = MissionLoopUnitBuilder.ExtractPeriodicityConstraints(
                view, compRoots, committed, new HashSet<string>(), bodies, -1.0, StationLockFocus.None);
            output.WriteLine("focused: " + DescribeExtraction(focused));
            output.WriteLine("plain:   " + DescribeExtraction(plain));

            Assert.Equal(Support.UnsupportedCrossParent, plain.Support);
            Assert.False(focused.RendezvousFocusApplied);
            Assert.Equal(0, focused.RendezvousFocusIgnoredAnchors);
            Assert.Equal(KerbinStationPid, Assert.Single(VesselOrbitals(focused)).AnchorVesselPid);
            Assert.Equal(DescribeExtraction(plain), DescribeExtraction(focused));
        }

        // catches (review of C3 step 1a): a cross-parent route's lock focused on its destination
        // while its extraction is not. Through the builder, a route backing mission (id suffix
        // `-backing`) naming the Duna station keeps today's lock: it meets the start station on
        // its anchored section (MultipleStations with the foreign Duna dock), so the route
        // reading names the start station, and the decision line says the focus was not applied.
        [Fact]
        public void RouteFocus_CrossParentDestination_BuilderLockUnfocused()
        {
            var lines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;
            StationLoopCancel.ResetForTesting();
            try
            {
                RecordingTree tree = CrossParentRouteTree(out List<Recording> committed);
                var mission = new Mission("route-duna" + StationLoopCancel.RouteBackingIdSuffix, tree.Id, "Kerbin to Duna")
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 1000.0,
                    KnownTrip = MissionTripTestSupport.Trip(0u, double.NaN, (DunaStationPid, DunaDockUT)),
                };
                Assert.True(MissionTripTestSupport.KnownDestination(mission).IsSet);

                MissionLoopUnitBuilder.Build(new List<Mission> { mission }, new[] { tree }, committed, 30.0,
                    new CrossParentBodies());
                foreach (string l in lines.Where(l => l.Contains("Route destination lock")))
                    output.WriteLine(l);

                Assert.True(StationLoopCancel.TryGetRouteBackingReading(mission.Id, out StationLoopReading reading));
                Assert.Equal(KerbinStationPid, reading.StationPid);
                string decision = Assert.Single(lines, l => l.Contains("Route destination lock:"));
                Assert.Contains("(not applied: cross-parent", decision);
                Assert.Contains("lock=MultipleStations", decision);
            }
            finally
            {
                StationLoopCancel.ResetForTesting();
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
                MissionLoopUnitBuilder.SuppressLogging = true;
            }
        }

        // ---- Which missions are focused ---------------------------------------------------

        // catches: the focus reaching a mission that is not a route's backing mission, or a route
        // mission without a finite dock UT, and the signature not naming a route's destination.
        [Fact]
        public void Focus_OnlyARouteBackingMissionWithADestination()
        {
            Parsek.Logistics.Route route = TwoStationRoute();
            Mission backing = Parsek.Logistics.RouteBackingMission.BuildMission(route, 1000.0);
            Assert.True(MissionTripTestSupport.KnownDestination(backing).IsSet);

            Mission player = new Mission("m1", TreeId, "Loopy")
            {
                KnownTrip = backing.KnownTrip,
            };
            Assert.False(MissionTripTestSupport.KnownDestination(player).IsSet);

            Mission noDock = Parsek.Logistics.RouteBackingMission.BuildMission(route, 1000.0);
            noDock.KnownTrip.Stops[0].DockUT = double.NaN;
            Assert.False(MissionTripTestSupport.KnownDestination(noDock).IsSet);
            Assert.False(MissionTripTestSupport.KnownDestination(null).IsSet);
        }

        // catches: a looped mission that is not a route changing at all. The whole fixture tree
        // looped as a player mission builds the same unit and signature with or without
        // a known trip (it is used only on a route's backing mission), and the route's
        // backing mission signature names its stations.
        [Fact]
        public void PlayerMission_KnownTripIgnored_UnitAndSignatureUnchanged()
        {
            Loaded f = Load();
            var trees = new[] { f.Tree };
            Mission Plain() => new Mission("m1", TreeId, "Loopy")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 1000.0,
            };
            Mission withFields = Plain();
            withFields.KnownTrip = MissionTripTestSupport.Trip(StationAPid, 471.57, (StationBPid, FirstBDockUT));

            string Describe(GhostPlaybackLogic.LoopUnitSet set) => string.Join(";", set.UnitsByOwner.Values.Select(u =>
                u.OwnerIndex + ":" + u.SpanStartUT.ToString("R") + "-" + u.SpanEndUT.ToString("R") + "/"
                + u.CadenceSeconds.ToString("R") + "@" + u.PhaseAnchorUT.ToString("R") + " sched="
                + (u.RelaunchSchedule != null) + " plan=" + (u.StationApproach != null)));

            string plain = Describe(MissionLoopUnitBuilder.Build(new List<Mission> { Plain() }, trees, f.Committed, 30.0, f.Source));
            StationLockMemo.ResetForTesting();
            string fields = Describe(MissionLoopUnitBuilder.Build(new List<Mission> { withFields }, trees, f.Committed, 30.0, f.Source));
            output.WriteLine(plain);
            Assert.Equal(plain, fields);
            Assert.Equal(
                MissionLoopUnitBuilder.BuildSignature(new List<Mission> { Plain() }, trees, f.Committed, 30.0, f.Source),
                MissionLoopUnitBuilder.BuildSignature(new List<Mission> { withFields }, trees, f.Committed, 30.0, f.Source));
            // A loop's token names no station: its trip is read from the recording, by the link rows.
            Assert.Contains("|KT:@", MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { withFields }, trees, f.Committed, 30.0, f.Source));

            Mission backing = Parsek.Logistics.RouteBackingMission.BuildMission(TwoStationRoute(), 1000.0);
            Assert.Contains("KT:s" + StationAPid + "//471.57,s" + StationBPid + "//" + FirstBDockUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "@", MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { backing }, trees, f.Committed, 30.0, f.Source));
        }

        // ---- The Q6 host (lock plan step 2a): one station leg of the fixture as a player mission --

        // Every selectable composition interval key of the fixture tree.
        private static List<string> AllIntervalKeys(RecordingTree tree)
        {
            var keys = new List<string>();
            void Walk(MissionCompositionNode n)
            {
                if (n.IsSelectable && !string.IsNullOrEmpty(n.HeadLegId) && !keys.Contains(n.HeadLegId))
                    keys.Add(n.HeadLegId);
                foreach (MissionCompositionNode c in n.Children)
                    Walk(c);
            }
            foreach (MissionCompositionNode root in MissionCompositionBuilder.Build(MissionStructureBuilder.Build(tree)))
                Walk(root);
            return keys;
        }

        private static Mission Q6Mission(Loaded f, string id = "q6")
        {
            var m = new Mission(id, TreeId, "Q6 tug")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 4000.0,
            };
            foreach (string key in AllIntervalKeys(f.Tree))
                if (key != TugBackToB)
                    m.ExcludedIntervalKeys.Add(key);
            return m;
        }

        // catches: a loop timed to one station spaced for the run without its docked waits while it
        // plays the recorded one, so a launch cuts the flight before it off.
        [Fact]
        public void ALoneStationLoop_WithDockedWaits_IsSpacedForTheRunItPlays()
        {
            Loaded f = Load();
            Mission q6 = Q6Mission(f);
            q6.DockedStayCuts = new List<GhostPlaybackLogic.LoopCut>
            {
                new GhostPlaybackLogic.LoopCut { StartUT = 650.0, LengthSeconds = 50.0 }
            };
            q6.DockedStayLeadCuts = 1;
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;

            GhostPlaybackLogic.LoopUnit unit = Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { q6 }, new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);
            Assert.True(unit.RelaunchSchedule.IsLoneStation);
            Assert.False(unit.RelaunchSchedule.CarriesStayCuts);
            Assert.Null(unit.LoiterCuts);
            Assert.Equal(unit.SpanEndUT - unit.SpanStartUT, unit.RelaunchSchedule.MinSpacingSeconds, 6);
            Assert.Contains(lines, l => l.Contains("stay cuts refused: " + MissionLoopUnitBuilder.StayCutRefusalScheduled));
        }

        // catches: the Q6 shape (a looped player mission that starts in orbit and meets one
        // station) not taking the lone station schedule, or a supply route's backing mission
        // taking it in step 2a. The fixture's tug leg 640.41 .. 958.55 (undock from Station B,
        // dock with B again) as the mission's one included interval locks Station B as its only
        // constraint (Match, the relative source of DestinationDockedEarlierInTheTree_TwoParentDock_NotForeign);
        // before step 2a the unit was the station-period lattice (cadence 1957.13, no schedule).
        // The route's backing mission over the same fixture takes the station ladder instead
        // (step 2b): two stations, not one.
        [Fact]
        public void Q6Host_OneStationLegAsAPlayerMission_TakesTheLoneStationSchedule_RouteTakesTheLadder()
        {
            Loaded f = Load();
            var trees = new[] { f.Tree };
            Mission q6 = Q6Mission(f);
            Assert.Equal(AllIntervalKeys(f.Tree).Count - 1, q6.ExcludedIntervalKeys.Count);
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;

            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { q6 }, trees, f.Committed, 30.0, f.Source);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(set.UnitsByOwner.Values);
            Assert.Equal(new[] { IndexOf(f, TugBackToB) }, unit.MemberIndices);
            Assert.Equal(640.41, unit.SpanStartUT, 2);
            Assert.Equal(958.55, unit.SpanEndUT, 2);
            MissionRelaunchSchedule sched = unit.RelaunchSchedule;
            Assert.NotNull(sched);
            Assert.True(sched.IsStationLocked);
            Assert.True(sched.IsLoneStation);
            Assert.False(sched.IsPendingNoLaunch);
            Assert.True(sched.FirstLaunchUT >= 4000.0);
            Assert.Equal(sched.FirstLaunchUT, unit.PhaseAnchorUT);
            for (long i = 0; i < 4; i++)
            {
                double next = sched.NextLaunchAfter(i == 0 ? double.NaN : sched.FirstLaunchUT + (i - 1) * 1957.0 + 1.0);
                Assert.False(double.IsNaN(next));
            }
            for (long i = 0; i < 4; i++)
            {
                Assert.True(sched.TryGetStationLeftoverSeconds(i, out double leftover));
                Assert.Equal(0.0, leftover);
            }
            Assert.Contains("SL:2710513000=Match@", MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { q6 }, trees, f.Committed, 30.0, f.Source));
            // The timing is the lattice's own (same first launch, one launch per station lap at
            // this span), now as a station-locked schedule with leftover 0.
            Assert.Equal(1957.13, unit.CadenceSeconds, 2);
            Assert.Equal(4554.84, sched.FirstLaunchUT, 2);
            Assert.Contains(lines, l => l.Contains("[INFO][Mission]")
                && l.Contains("tree=" + TreeId + " lone station schedule: station=2710513000 period=1957.13s")
                && l.Contains("firstLaunch=4554.84 leftover=0.00s source=relative"));
            // The leg's dock with B (958.55) has two parents (B was in the tree since the first
            // visit): found by its time, and drawn on the live B like the route's.
            Assert.NotNull(unit.StationApproach);
            Assert.Equal(958.55, unit.StationApproach.DockUT, 2);
            Assert.Contains(lines, l => l.Contains("[StationApproach]") && l.Contains("mission='Q6 tug'")
                && l.Contains("station approach plan: ") && l.Contains("station=2710513000"));
            MissionLoopUnitBuilder.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;

            // The route's backing mission over the same fixture: a route between two stations
            // takes the station ladder (step 2b), never the lone station schedule.
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            Mission backing = Parsek.Logistics.RouteBackingMission.BuildMission(
                RouteStationLadderFixtureTests.Lsd6Route(f), 4000.0);
            GhostPlaybackLogic.LoopUnitSet routeSet = MissionLoopUnitBuilder.Build(
                new List<Mission> { backing }, trees, f.Committed, 30.0, f.Source);
            GhostPlaybackLogic.LoopUnit routeUnit = Assert.Single(routeSet.UnitsByOwner.Values);
            Assert.NotNull(routeUnit.RelaunchSchedule);
            Assert.True(routeUnit.RelaunchSchedule.IsStationLadder);
            Assert.False(routeUnit.RelaunchSchedule.IsLoneStation);
            Assert.Equal(0L, routeUnit.RelaunchSchedule.LadderFirstCycle);
            Assert.Equal(routeUnit.RelaunchSchedule.FirstLaunchUT, routeUnit.PhaseAnchorUT);
        }

        // catches: lane LSD-9's two seam selects drifting from the Q6 mission the cell above
        // reads. The lane runs `UiAction op=select window=missions key=none` (every vessel row's
        // own interval keys excluded, `MissionVesselRowBuilder.ApplyVesselInclusion`) and then
        // `key=leg:<tug leg> include=true` (the interval checkbox's body); the leg must be one
        // row's interval key (the seam resolves the row by it), and the two writes must leave the
        // same excluded set the Q6 cell builds, so the lane's mission is that cell's mission.
        [Fact]
        public void LaneLsd9Keys_NoneThenTheTugLeg_LeaveTheQ6MissionsKeys()
        {
            Loaded f = Load();
            MissionStructure structure = MissionStructureBuilder.Build(f.Tree);
            var partnerSet = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, string> names = MissionVesselNaming.Build(
                f.Tree, structure, MissionVesselNaming.LaunchIndex.Build(new[] { f.Tree }),
                id => null, out MissionVesselNaming.Tally _, null, partnerSet);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            List<MissionVesselRow> rows = MissionVesselRowBuilder.BuildForMission(
                MissionCompositionBuilder.Build(structure), structure, view, names, partnerSet);

            var rowKeys = new List<string>();
            void Collect(List<MissionVesselRow> list)
            {
                foreach (MissionVesselRow row in list)
                {
                    rowKeys.AddRange(MissionVesselRowBuilder.IntervalKeys(row));
                    Collect(row.Children);
                }
            }
            Collect(rows);
            Assert.Contains(TugBackToB, rowKeys);

            var lane = new Mission("lsd9", TreeId, "Q6 tug");
            void ExcludeAll(List<MissionVesselRow> list)
            {
                foreach (MissionVesselRow row in list)
                {
                    MissionVesselRowBuilder.ApplyVesselInclusion(row, false, lane.ExcludedIntervalKeys);
                    ExcludeAll(row.Children);
                }
            }
            ExcludeAll(rows);
            Assert.True(MissionsWindowUI.ApplyIntervalInclusion(lane, TugBackToB, true));

            Mission q6 = Q6Mission(f);
            Assert.Equal(q6.ExcludedIntervalKeys.OrderBy(k => k, StringComparer.Ordinal),
                lane.ExcludedIntervalKeys.OrderBy(k => k, StringComparer.Ordinal));
        }

        // ---- A lone orbit-start constraint: the lone station schedule (lock plan step 2a) ------

        // An orbit-start mission has no pad constraint, so a locked station is its only
        // constraint. Before step 2a TryBuildRelaunchSchedule needed two constraints and built
        // nothing here; step 2a (plan gap 5, rung 4, owner ruling Q6) builds the lone station
        // schedule for it: anchored on the live station, leftover 0. The flag is the builder's
        // (a looped mission that is not a supply route); without it, and for an unlocked
        // station, there is still no schedule, today's rule.
        [Fact]
        public void OneOrbitStartConstraint_LockedBuildsTheLoneStationSchedule_UnlockedNone()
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

            foreach (bool flag in new[] { false, true })
            {
                Assert.False(MissionPeriodicity.TryBuildRelaunchSchedule(
                    new List<PhaseConstraint> { unlocked }, Support.Supported, 100.0, 100.0, bodies,
                    out MissionRelaunchSchedule none, minSpacingSeconds: 600.0, launchBodyName: "Kerbin",
                    loneStation: flag));
                Assert.Null(none);
            }
            Assert.False(MissionPeriodicity.TryBuildRelaunchSchedule(
                new List<PhaseConstraint> { locked }, Support.Supported, 100.0, 100.0, bodies,
                out MissionRelaunchSchedule routeShape, minSpacingSeconds: 600.0, launchBodyName: "Kerbin"));
            Assert.Null(routeShape);

            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                new List<PhaseConstraint> { locked }, Support.Supported, 100.0, 100.0, bodies,
                out MissionRelaunchSchedule schedule, minSpacingSeconds: 600.0, launchBodyName: "Kerbin",
                loneStation: true));
            Assert.True(schedule.IsStationLocked);
            Assert.True(schedule.IsLoneStation);
            Assert.Equal(100.0 - 37.5 + 2000.0, schedule.FirstLaunchUT, 9);
            Assert.True(schedule.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(0.0, leftover);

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
