using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A Re-Fly from the last undock of a supply route's flight, through the production steps that
    /// load the rewind point's tree and merge it back: the route stays as it is, whatever changed
    /// in the committed flight after the rewind point was saved (owner ruling 2026-12-27, todo
    /// ROUTE-NOT-OFFERED-OPEN-REFLY). The supersede row and the marker are put in by hand; the
    /// merge journal is not run.
    /// </summary>
    [Collection("Sequential")]
    public class ReFlyAfterRouteUndockRestoreTests : IDisposable
    {
        private const double UndockUT = 17400;
        private readonly string dir;

        public ReFlyAfterRouteUndockRestoreTests()
        {
            ParsekLog.ResetTestOverrides();
            Reset();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            dir = Path.Combine(Path.GetTempPath(), "parsek_refly_route_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            RecordingPaths.SaveRootOverrideForTesting = dir;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            Reset();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            try { Directory.Delete(dir, true); }
            catch (IOException) { }
        }

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RouteStore.ResetForTesting();
            MissionStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ClearPendingQuickloadResumeContext();
            ParsekScenario.ClearRestoredQuicksaveTreeFactsForTesting();
        }

        private static Recording Leg(string id, double from, double to)
        {
            var rec = new Recording { RecordingId = id, VesselName = "Tanker", VesselPersistentId = 4242 };
            for (int i = 0; i <= 4; i++)
                rec.Points.Add(new TrajectoryPoint { ut = from + (to - from) * i / 4, altitude = 50000, bodyName = "Mun" });
            rec.MarkFilesDirty();
            return rec;
        }

        private static TrackSection Section(SegmentEnvironment environment, List<TrajectoryPoint> points, int first, int last)
        {
            return new TrackSection
            {
                environment = environment,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = points[first].ut,
                endUT = points[last].ut,
                frames = points.GetRange(first, last - first + 1),
                checkpoints = new List<OrbitSegment>(),
                source = TrackSectionSource.Active,
            };
        }

        private static BranchPoint Branch(string id, double ut, BranchPointType type, string parent, string child)
        {
            return new BranchPoint
            {
                Id = id,
                UT = ut,
                Type = type,
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = new List<string> { child },
            };
        }

        private static void Save(IEnumerable<Recording> recordings, string kind)
        {
            foreach (Recording rec in recordings.ToList())
                Assert.True(ParsekScenario.EnsureRecordingFilesCurrentForSave(rec, kind), "save " + rec.RecordingId);
        }

        private static Route MakeActiveRoute(List<Recording> sources)
        {
            var builder = new RouteFixtureBuilder().WithId("r1").WithName("r1").WithStatus(RouteStatus.Active)
                .WithBackingMissionTreeId("tree-run")
                .WithOrigin(new RouteEndpoint { BodyName = "Kerbin", IsSurface = true })
                .WithStop(new RouteStop
                {
                    Endpoint = new RouteEndpoint { BodyName = "Mun", VesselPersistentId = 9, IsSurface = true },
                    ConnectionKind = RouteConnectionKind.DockingPort,
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100 } },
                });
            foreach (Recording rec in sources)
            {
                builder.WithRecordingId(rec.RecordingId);
                builder.WithSourceRef(new RouteSourceRef
                {
                    RecordingId = rec.RecordingId,
                    TreeId = rec.TreeId,
                    TreeOrder = rec.TreeOrder,
                    RecordingFormatVersion = rec.RecordingFormatVersion,
                    RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                    SidecarEpoch = RouteSourceRef.EffectiveSidecarEpoch(rec.SidecarEpoch, rec.SidecarEpochAdvancePending),
                    StartUT = rec.StartUT,
                    EndUT = rec.EndUT,
                    RouteProofHash = RouteProofHasher.ComputeRouteProofHashFromRecording(rec),
                });
            }
            RouteStore.AddRoute(builder.Build());
            Assert.True(RouteStore.TryGetRoute("r1", out Route route));
            route.LastUsedUndockUT = UndockUT;
            Revalidate();
            Assert.Equal(RouteStatus.Active, route.Status);
            return route;
        }

        private static void Revalidate()
        {
            EffectiveState.ResetCachesForTesting();
            RouteStore.RevalidateSources("OnLoad");
        }

        /// <param name="shape">What changed after the rewind point: nothing; the launch cut where it
        /// left the air; a dropped booster, open, sealed, or ended only later.</param>
        [Theory]
        [InlineData("plain", false, false)]
        [InlineData("plain", true, false)]
        [InlineData("split", false, false)]
        [InlineData("split", true, false)]
        [InlineData("split", true, true)]
        [InlineData("openBooster", false, false)]
        [InlineData("openBooster", true, false)]
        [InlineData("openBooster", true, true)]
        [InlineData("sealedBooster", false, false)]
        [InlineData("lateTerminal", false, false)]
        [InlineData("lateTerminal", true, true)]
        public void ReFlyFromTheLastUndock_LeavesTheRouteActive(string shape, bool saveDuringReFly, bool discard)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);

            // The flight up to the undock.
            var live = new RecordingTree { Id = "tree-run", TreeName = "Tanker", RootRecordingId = "launch", ActiveRecordingId = "tail" };
            Recording launch = Leg("launch", 17000, 17100);
            Recording dock = Leg("dock", 17100, UndockUT);
            Recording tail = Leg("tail", UndockUT, UndockUT + 0.5);
            launch.ChildBranchPointId = "bp1";
            dock.ParentBranchPointId = "bp1";
            dock.ChildBranchPointId = "bp2";
            tail.ParentBranchPointId = "bp2";
            var members = new List<Recording> { launch, dock, tail };
            if (shape == "split")
            {
                launch.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, launch.Points, 0, 2));
                launch.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, launch.Points, 2, 4));
            }
            Recording booster = null;
            if (shape == "openBooster" || shape == "sealedBooster" || shape == "lateTerminal")
            {
                booster = Leg("booster", 17050, 17090);
                booster.VesselPersistentId = 77;
                booster.VesselName = "Booster";
                booster.ParentBranchPointId = "bpB";
                members.Add(booster);
                BranchPoint drop = Branch("bpB", 17050, BranchPointType.JointBreak, "launch", "booster");
                drop.RewindPointId = "rpB";
                live.BranchPoints.Add(drop);
                if (shape != "lateTerminal")
                {
                    booster.TerminalStateValue = TerminalState.Destroyed;
                    scenario.RewindPoints.Add(new RewindPoint
                    {
                        RewindPointId = "rpB",
                        BranchPointId = "bpB",
                        UT = 17050,
                        ChildSlots = new List<ChildSlot> { new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "booster", Controllable = true } },
                    });
                }
            }
            for (int i = 0; i < members.Count; i++)
            {
                members[i].TreeId = live.Id;
                members[i].TreeOrder = i;
                live.AddOrReplaceRecording(members[i]);
            }
            live.BranchPoints.Add(Branch("bp1", 17100, BranchPointType.Dock, "launch", "dock"));
            live.BranchPoints.Add(Branch("bp2", UndockUT, BranchPointType.Undock, "dock", "tail"));

            // The save of the rewind point made at the undock.
            Save(live.Recordings.Values, "active");
            var scenarioNode = new ConfigNode("SCENARIO");
            ConfigNode treeNode = scenarioNode.AddNode("RECORDING_TREE");
            live.Save(treeNode);
            treeNode.AddValue("isActive", "True");

            // The rest of the flight, its commit, and what the shape changes after the rewind point.
            tail.Points.Clear();
            tail.Points.AddRange(Leg("x", UndockUT, 17900).Points);
            tail.TerminalStateValue = TerminalState.Orbiting;
            tail.MarkFilesDirty();
            if (shape == "lateTerminal")
            {
                booster.TerminalStateValue = TerminalState.Orbiting;
                booster.MarkFilesDirty();
            }
            Assert.True(TreeCommitService.CommitTree(live));
            if (shape == "split")
            {
                CommittedListOptimizer.RunOptimizationPass();
                Assert.Equal(4, RecordingStore.CommittedRecordings.Count);
            }
            if (shape == "sealedBooster")
                Assert.True(UnfinishedFlightSealHandler.TrySeal(booster, out string sealReason), sealReason);
            Save(RecordingStore.CommittedRecordings, "committed");

            List<Recording> sources = RecordingStore.CommittedRecordings.Where(r => r.RecordingId != "tail").ToList();
            Route route = MakeActiveRoute(sources);

            // The gate lets it start.
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "tail", Controllable = true };
            var rp = new RewindPoint { RewindPointId = "rp1", BranchPointId = "bp2", UT = UndockUT, ChildSlots = new List<ChildSlot> { slot } };
            scenario.RewindPoints.Add(rp);
            Assert.False(RewindInvoker.SlotChangesRouteSource(
                rp, slot, RecordingStore.CommittedTrees, RouteStore.CommittedRoutes, RouteStore.DormantRoutes, out _, out _));

            // Its load.
            ReconciliationBundle bundle = ReconciliationBundle.Capture();
            var root = new ConfigNode("GAME");
            root.AddNode(scenarioNode);
            RewindInvoker.RefreshRecordingSidecarEpochsForTempSave(root, Path.Combine(dir, "temp.sfs"), out _);
            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(
                root.GetNodes()[0], EarlyLoadKind.ReFlyStart, loadedSceneIsFlight: true));
            ReconciliationBundle.Restore(bundle);
            RecordingTree flown = PendingTreeSlot.PendingTree;
            scenario.ActiveReFlySessionMarker = new ReFlySessionMarker
            {
                SessionId = "s1",
                TreeId = "tree-run",
                ActiveReFlyRecordingId = "fork",
                OriginChildRecordingId = "tail",
                SupersedeTargetId = "tail",
                RewindPointId = "rp1",
                InvokedUT = UndockUT,
                RewindPointUT = UndockUT,
            };
            Recording fork = Leg("fork", UndockUT, 18300);
            fork.TreeId = "tree-run";
            fork.TreeOrder = members.Count;
            fork.ParentBranchPointId = "bp2";
            fork.CreatingSessionId = "s1";
            fork.SupersedeTargetId = "tail";
            fork.ProvisionalForRpId = "rp1";
            fork.TerminalStateValue = TerminalState.Orbiting;
            flown.AddOrReplaceRecording(fork);
            flown.ActiveRecordingId = "fork";
            if (saveDuringReFly)
                Save(flown.Recordings.Values, "active");

            if (discard)
            {
                PendingTreeSlot.PopPendingTree();
                scenario.ActiveReFlySessionMarker = null;
                Save(RecordingStore.CommittedRecordings, "committed");
            }
            else
            {
                Assert.True(TreeCommitService.CommitTree(flown));
                scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
                {
                    RelationId = "x",
                    OldRecordingId = "tail",
                    NewRecordingId = "fork",
                    UT = 18300,
                });
                scenario.ActiveReFlySessionMarker = null;
                scenario.BumpSupersedeStateVersion();
                Save(RecordingStore.CommittedRecordings, "committed");
            }

            Revalidate();
            Assert.Equal(RouteStatus.Active, route.Status);
            foreach (Recording source in sources)
            {
                Recording now = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == source.RecordingId);
                Assert.Equal(source.StartUT, now.StartUT);
                Assert.Equal(source.EndUT, now.EndUT);
                Assert.False(now.FilesDirty);
            }
        }

        [Theory]
        [InlineData(3, false, false, false, true)]
        [InlineData(0, false, false, false, false)]
        [InlineData(3, true, false, false, false)]
        [InlineData(3, false, true, false, false)]
        [InlineData(3, false, false, true, false)]
        public void CommittedCopyIsOnDisk_OnlyWhenSavedAndNothingWaits(
            int epoch, bool dirty, bool advancePending, bool loadFailed, bool expected)
        {
            var rec = new Recording
            {
                RecordingId = "r",
                SidecarEpoch = epoch,
                FilesDirty = dirty,
                SidecarEpochAdvancePending = advancePending,
                SidecarLoadFailed = loadFailed,
            };
            Assert.Equal(expected, ParsekScenario.CommittedCopyIsOnDisk(rec));
            Assert.False(ParsekScenario.CommittedCopyIsOnDisk(null));
        }
    }
}
