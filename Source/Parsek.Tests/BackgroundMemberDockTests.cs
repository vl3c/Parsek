using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using Kind = Parsek.BackgroundRecorder.MemberDockKind;

namespace Parsek.Tests
{
    /// <summary>
    /// Two ships of the live flight dock with nobody flying either (todo
    /// BACKGROUND-SHIP-ABSORBED-KEEPS-NO-ENDING): the real OnPartCouple with stub ships, then
    /// the background recorder's own Update pass, read back from the tree.
    /// </summary>
    [Collection("Sequential")]
    public class BackgroundMemberDockTests : IDisposable
    {
        private const uint KerbalPid = 6001u;
        private const uint TugPid = 6002u;
        private const uint StationPid = 6003u;
        private const uint ThirdPid = 6004u;
        private const uint OutsidePid = 6009u;
        private const double CoupleUT = 500.0;
        private readonly Planetarium savedPlanetarium;
        private readonly List<string> logLines = new List<string>();

        public BackgroundMemberDockTests()
        {
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            savedPlanetarium = InstallPlanetarium(CoupleUT);
            ClawGrabScope.ResetForTesting();
            ShipyardBuilds.Forget();
        }

        public void Dispose()
        {
            ShipyardBuilds.Forget();
            Planetarium.fetch = savedPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        // ------------------------------------------------------------ fixture

        private static ParsekFlight Host(RecordingTree tree)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            // The collection fields the constructor would have made.
            foreach (FieldInfo f in typeof(ParsekFlight).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.FieldType.IsGenericType && !f.FieldType.IsAbstract && f.GetValue(host) == null
                    && (f.FieldType.GetGenericTypeDefinition() == typeof(HashSet<>)
                        || f.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                        || f.FieldType.GetGenericTypeDefinition() == typeof(List<>)))
                    f.SetValue(host, Activator.CreateInstance(f.FieldType));
            }
            host.activeTree = tree;
            host.backgroundRecorder = new BackgroundRecorder(tree)
            {
                MemberDockBranched = host.SurfaceCapture.LinkShipyardsOfMemberDock
            };
            return host;
        }

        private static void Member(RecordingTree tree, string id, uint pid, bool debris = false)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = tree.Id, VesselName = id, VesselPersistentId = pid,
                ExplicitStartUT = 400.0, IsDebris = debris,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 400.0, bodyName = "Kerbin", altitude = 80000 });
            rec.Points.Add(new TrajectoryPoint { ut = 490.0, bodyName = "Kerbin", altitude = 80000 });
            tree.AddOrReplaceRecording(rec);
            tree.BackgroundMap[pid] = id;
        }

        private static RecordingTree Tree()
        {
            var tree = new RecordingTree { Id = "dock-tree", ActiveRecordingId = "kerbal", RootRecordingId = "kerbal" };
            Member(tree, "kerbal", KerbalPid);
            tree.BackgroundMap.Remove(KerbalPid);
            Member(tree, "tug", TugPid);
            Member(tree, "station", StationPid);
            return tree;
        }

        private static ParsekFlight RecordingKerbalHost(RecordingTree tree)
        {
            ParsekFlight host = Host(tree);
            host.recorder = new FlightRecorder();
            typeof(FlightRecorder).GetProperty("RecordingVesselId").SetValue(host.recorder, KerbalPid);
            host.recorder.IsRecording = true;
            return host;
        }

        private static Part Port(uint partPid, Vessel vessel)
        {
            Part p = Alive<Part>();
            p.persistentId = partPid;
            p.vessel = vessel;
            var modules = (PartModuleList)FormatterServices.GetUninitializedObject(typeof(PartModuleList));
            typeof(PartModuleList).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(modules, new List<PartModule>());
            typeof(Part).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, modules);
            return p;
        }

        // Stock names the absorbed ship "from" and the ship that stays "to".
        private static void Couple(ParsekFlight host, uint absorbed, uint survivor)
        {
            CelestialBody body = Body("Kerbin", true, 70000.0);
            Vessel from = Vessel(absorbed, true, body);
            Vessel to = Vessel(survivor, true, body);
            from.id = LaunchGuid(absorbed);
            to.id = LaunchGuid(survivor);
            host.SplitBrancher.OnPartCouple(
                new GameEvents.FromToAction<Part, Part>(Port(1u, from), Port(2u, to)));
        }

        private static Guid LaunchGuid(uint pid) => new Guid((int)pid, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);

        private string Log() => string.Join("\n", logLines);

        // -------------------------------------------------------------- shape

        private void AssertBothMembersMerged(RecordingTree tree)
        {
            BranchPoint bp = Assert.Single(tree.BranchPoints);
            Assert.Equal(BranchPointType.Dock, bp.Type);
            Assert.Equal(CoupleUT, bp.UT);
            Assert.Equal(new[] { "station", "tug" }, bp.ParentRecordingIds);
            Assert.Equal(TugPid, bp.TargetVesselPersistentId);

            foreach (string id in new[] { "station", "tug" })
            {
                Recording parent = tree.Recordings[id];
                Assert.Equal(TerminalState.Docked, parent.TerminalStateValue);
                Assert.Equal(bp.Id, parent.ChildBranchPointId);
                Assert.Equal(CoupleUT, parent.ExplicitEndUT);
            }

            Recording child = tree.Recordings[Assert.Single(bp.ChildRecordingIds)];
            Assert.Equal(bp.Id, child.ParentBranchPointId);
            Assert.Equal(StationPid, child.VesselPersistentId);
            Assert.Equal(CoupleUT, child.ExplicitStartUT);
            Assert.Null(child.TerminalStateValue);
            Assert.False(child.IsDebris);
            // No second copy after a rewind: an ended parent places no ship at its end.
            foreach (string id in bp.ParentRecordingIds)
            {
                tree.Recordings[id].VesselSnapshot = new ConfigNode("VESSEL");
                Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                    tree.Recordings[id], false, tree).needsSpawn, id);
            }
            // Recorded on in the background, and the absorbed ship no longer is.
            Assert.Equal(child.RecordingId, tree.BackgroundMap[StationPid]);
            Assert.False(tree.BackgroundMap.ContainsKey(TugPid));
        }

        [UnityEntryFact]
        public void TwoMembersDock_BothEndDocked_OneMergedChildRecordsOn()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);
            FlightRecorder recorder = host.recorder;

            Couple(host, TugPid, StationPid);
            // Stock has not merged the ships yet when the event comes.
            Assert.Empty(tree.BranchPoints);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            AssertBothMembersMerged(tree);
            // The flown kerbal is no part of it.
            Assert.Same(recorder, host.recorder);
            Assert.True(recorder.IsRecording);
            Assert.False(host.pendingTreeDockMerge);
            Assert.Equal("kerbal", tree.ActiveRecordingId);
            Assert.Null(tree.Recordings["kerbal"].TerminalStateValue);
            Assert.Null(tree.Recordings["kerbal"].ChildBranchPointId);
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("Background tree merge created: type=Dock kind=BothMembers")
                && l.Contains("parents=[station,tug]") && l.Contains("target=6002"));
        }

        [UnityEntryFact]
        public void TwoMembersDock_NoRecorderRunning_IsBranchedToo()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = Host(tree);

            Couple(host, TugPid, StationPid);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            AssertBothMembersMerged(tree);
        }

        // F5, a scene exit and a commit all flush the background recorder first.
        [UnityEntryFact]
        public void SaveInTheFrameOfTheDock_WritesTheMergedTree()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, TugPid, StationPid);
            host.SplitBrancher.FlushPendingSplits("OnSave");

            AssertBothMembersMerged(tree);
            host.backgroundRecorder.ProcessPendingSplitChecks();
            Assert.Single(tree.BranchPoints);
        }

        [UnityEntryFact]
        public void MergedShipLostInTheSameFrame_TheMergedRecordingTakesTheLoss()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, TugPid, StationPid);
            // What is read off the live ship afterwards needs a game.
            Record.Exception(() => host.backgroundRecorder.OnBackgroundVesselWillDestroy(
                Vessel(StationPid, true, Body("Kerbin", true, 70000.0))));

            BranchPoint bp = Assert.Single(tree.BranchPoints);
            Assert.Equal(TerminalState.Docked, tree.Recordings["station"].TerminalStateValue);
            Assert.False(tree.Recordings["station"].VesselDestroyed);
            Assert.Equal(StationPid, tree.Recordings[bp.ChildRecordingIds[0]].VesselPersistentId);
        }

        [UnityEntryFact]
        public void TwoCouplesInOneFrame_TheSecondTakesTheMergedShip()
        {
            RecordingTree tree = Tree();
            Member(tree, "third", ThirdPid);
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, TugPid, StationPid);
            Couple(host, StationPid, ThirdPid);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            Assert.Equal(2, tree.BranchPoints.Count);
            string firstMerged = tree.BranchPoints[0].ChildRecordingIds[0];
            Assert.Equal(new[] { "third", firstMerged }, tree.BranchPoints[1].ParentRecordingIds);
            Assert.Equal(TerminalState.Docked, tree.Recordings[firstMerged].TerminalStateValue);
            Assert.Equal(new[] { ThirdPid }, tree.BackgroundMap.Keys);
        }

        // --------------------------------------------- a ship outside the flight

        [UnityEntryFact]
        public void MemberAbsorbedByAnOutsideShip_EndsDocked_AndClaimsIt()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, TugPid, OutsidePid);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            BranchPoint bp = Assert.Single(tree.BranchPoints);
            Assert.Equal(new[] { "tug" }, bp.ParentRecordingIds);
            Assert.Equal(OutsidePid, bp.TargetVesselPersistentId);
            Assert.Equal(LaunchGuid(OutsidePid).ToString("N"), bp.TargetVesselGuid);
            Assert.Equal(TerminalState.Docked, tree.Recordings["tug"].TerminalStateValue);
            Assert.Null(tree.Recordings["station"].TerminalStateValue);
            Assert.Equal(bp.ChildRecordingIds[0], tree.BackgroundMap[OutsidePid]);
            Assert.False(tree.BackgroundMap.ContainsKey(TugPid));
            // The existing claim reader takes the outside ship from the timeline at the dock.
            Dictionary<uint, GhostChain> chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 450.0);
            Assert.Equal(CoupleUT, chains[OutsidePid].GhostStartUT);
        }

        [UnityEntryFact]
        public void MemberAbsorbsAnOutsideShip_TheMergedShipIsTheMembers()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, OutsidePid, StationPid);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            BranchPoint bp = Assert.Single(tree.BranchPoints);
            Assert.Equal(new[] { "station" }, bp.ParentRecordingIds);
            Assert.Equal(OutsidePid, bp.TargetVesselPersistentId);
            Assert.Equal(TerminalState.Docked, tree.Recordings["station"].TerminalStateValue);
            Assert.Null(tree.Recordings["tug"].TerminalStateValue);
            Assert.Equal(bp.ChildRecordingIds[0], tree.BackgroundMap[StationPid]);
        }

        // catches: a ship a base built that gets on record through such a dock, without its base (design
        // 4.12): only one guid survives a dock, so both sides have to be asked. No vessel lives here, so
        // the base answers "gone"; the link itself is flown (ShipyardLateLinkInGameTests).
        [UnityEntryFact]
        public void MemberAbsorbedByABuiltShip_AsksForItsBase() => DockWithABuiltShip(TugPid, OutsidePid);

        [UnityEntryFact]
        public void MemberAbsorbsABuiltShip_AsksForItsBase() => DockWithABuiltShip(OutsidePid, StationPid);

        private void DockWithABuiltShip(uint absorbed, uint survivor)
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);
            ShipyardBuilds.Note(new ShipyardBuild
            {
                ShipPid = OutsidePid, ShipGuid = LaunchGuid(OutsidePid).ToString("N"),
                YardPid = 7001u, YardGuid = LaunchGuid(7001u).ToString("N"), YardName = "Yard", Mod = "test", UT = 300.0,
            });

            Couple(host, absorbed, survivor);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            string child = Assert.Single(tree.BranchPoints).ChildRecordingIds[0];
            string asked = Assert.Single(logLines, l => l.Contains("Base not linked: "));
            Assert.Contains("the base is gone shipPid=" + OutsidePid + " ", asked);
            Assert.EndsWith("rec=" + child, asked);
        }

        [UnityEntryFact]
        public void TwoOutsideShipsDock_NothingIsWritten()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, OutsidePid, 6010u);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            Assert.Empty(tree.BranchPoints);
            Assert.Equal(3, tree.Recordings.Count);
            Assert.Equal(2, tree.BackgroundMap.Count);
        }

        // ------------------------------------------------------------ what is written later

        // The merged ship keeps the station's pid: its later samples and its later undock belong
        // to the merged recording, never to the row that ended at the dock.
        [UnityEntryFact]
        public void SamplesTakenAfterTheCouple_AreNotOnTheEndedRows()
        {
            RecordingTree tree = Tree();
            ParsekFlight host = RecordingKerbalHost(tree);

            Couple(host, TugPid, StationPid);
            // Tracked in physics (from here on: a stub ship has no pose for the couple sample).
            host.backgroundRecorder.InjectLoadedStateForTesting(StationPid, "station");
            host.backgroundRecorder.InjectLoadedStateForTesting(TugPid, "tug");
            foreach (string id in new[] { "station", "tug" })
                tree.Recordings[id].Points.Add(new TrajectoryPoint
                { ut = CoupleUT + 0.02, bodyName = "Kerbin", altitude = 80001 });
            SetPlanetariumUT(CoupleUT + 0.02);
            host.backgroundRecorder.ProcessPendingSplitChecks();

            AssertBothMembersMerged(tree);
            foreach (string id in new[] { "station", "tug" })
                Assert.True(tree.Recordings[id].Points.All(p => p.ut <= CoupleUT), id + "\n" + Log());
        }

        // ----------------------------------------------------------- decision

        [Theory]
        // absorbed, survivor, recorded, merge pending, absorbed member/debris, survivor member/debris
        [InlineData(2u, 3u, 1u, false, true, false, true, false, Kind.BothMembers, null)]
        [InlineData(2u, 3u, 0u, false, true, false, true, false, Kind.BothMembers, null)]
        [InlineData(2u, 3u, 1u, false, true, false, false, false, Kind.AbsorbedMember, null)]
        [InlineData(2u, 3u, 1u, false, false, false, true, false, Kind.SurvivorMember, null)]
        [InlineData(2u, 3u, 1u, false, true, true, true, false, Kind.BothMembers, null)]
        [InlineData(2u, 3u, 1u, false, true, false, true, true, Kind.BothMembers, null)]
        [InlineData(2u, 3u, 1u, false, true, true, true, true, Kind.None, "debris-only")]
        [InlineData(2u, 3u, 1u, false, true, true, false, false, Kind.None, "debris-only")]
        [InlineData(2u, 3u, 1u, false, false, false, true, true, Kind.None, "debris-only")]
        [InlineData(2u, 3u, 1u, false, false, false, false, false, Kind.None, "no-member")]
        [InlineData(1u, 3u, 1u, false, true, false, true, false, Kind.None, "recorded-ship")]
        [InlineData(2u, 1u, 1u, false, true, false, true, false, Kind.None, "recorded-ship")]
        [InlineData(2u, 3u, 1u, true, true, false, true, false, Kind.None, "dock-merge-pending")]
        [InlineData(3u, 3u, 1u, false, true, false, true, false, Kind.None, "one-ship")]
        [InlineData(0u, 3u, 1u, false, false, false, true, false, Kind.None, "unknown-ship")]
        [InlineData(2u, 0u, 1u, false, true, false, false, false, Kind.None, "unknown-ship")]
        public void DecideMemberDock_Table(
            uint absorbed, uint survivor, uint recorded, bool mergePending,
            bool absorbedMember, bool absorbedDebris, bool survivorMember, bool survivorDebris,
            object expected, string expectedReason)
        {
            string reason;
            Kind kind = BackgroundRecorder.DecideMemberDock(
                absorbed, survivor, recorded, mergePending,
                absorbedMember, absorbedDebris, survivorMember, survivorDebris, out reason);
            Assert.Equal(expected, kind);
            Assert.Equal(expectedReason, reason);
        }
    }
}
