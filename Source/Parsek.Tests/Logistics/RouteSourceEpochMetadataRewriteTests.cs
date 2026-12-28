using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// ROUTE-SOURCE-EPOCH-ON-METADATA-REWRITE. A route compares each source's sidecar epoch
    /// (<see cref="RouteStore.RevalidateSources"/>), and the epoch advances whenever a recording
    /// is marked <see cref="Recording.FilesDirty"/> and re-saved, whatever changed. These cells
    /// drive the sites that dirtied an already-committed route source without changing a byte
    /// of its sidecars: the re-commit of the source's tree
    /// (<see cref="TreeCommitService.CommitTree"/> marked every member dirty), the terminal-spawn
    /// supersede marks and the auto-group repair (both .sfs metadata only). Each cell commits,
    /// lets the commit's flush run against a temp save root (the flush is what sets the
    /// deferred epoch advance a route reads), revalidates as OnLoad does and reads the route's
    /// status. One cell pins the other direction: a real content change still reads as
    /// SourceChanged through the epoch.
    /// </summary>
    [Collection("Sequential")]
    public class RouteSourceEpochMetadataRewriteTests : IDisposable
    {
        private const string Mun = "Mun";

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RouteSourceEpochMetadataRewriteTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;

            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RouteStore.ResetForTesting();
            MissionStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;

            tempDir = Path.Combine(Path.GetTempPath(),
                "parsek_rsemr_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
            RecordingPaths.SaveRootOverrideForTesting = tempDir;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            ParsekLog.ResetTestOverrides();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            MissionStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
            catch { }
        }

        // -----------------------------------------------------------------
        // Fixtures
        // -----------------------------------------------------------------

        private static void InstallScenario()
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = null
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            scenario.BumpTombstoneStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        /// <summary>A committed leg as it sits after its own commit's save: clean, epoch 3.</summary>
        private static Recording Leg(string id, double startUT, double endUT, uint pid = 4242)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Tanker",
                VesselPersistentId = pid,
                MergeState = MergeState.Immutable,
                SidecarEpoch = 3,
                PrecHash = "prec-" + id,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 50000, bodyName = Mun });
            rec.Points.Add(new TrajectoryPoint { ut = (startUT + endUT) / 2, altitude = 50000, bodyName = Mun });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000, bodyName = Mun });
            return rec;
        }

        private static RecordingTree CommitRunTree(string treeId, params Recording[] members)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = members[0].RecordingId,
                ActiveRecordingId = members[members.Length - 1].RecordingId,
            };
            for (int i = 0; i < members.Length; i++)
            {
                members[i].TreeId = treeId;
                members[i].TreeOrder = i;
                tree.AddOrReplaceRecording(members[i]);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            for (int i = 0; i < members.Length; i++)
                RecordingStore.AddRecordingWithTreeForTesting(members[i]);
            return tree;
        }

        /// <summary>The ref <c>RouteBuilder.BuildRouteSourceRefs</c> captures for one member.</summary>
        private static RouteSourceRef CaptureSourceRef(Recording rec)
        {
            return new RouteSourceRef
            {
                RecordingId = rec.RecordingId,
                TreeId = rec.TreeId,
                TreeOrder = rec.TreeOrder,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = RouteSourceRef.EffectiveSidecarEpoch(
                    rec.SidecarEpoch, rec.SidecarEpochAdvancePending),
                StartUT = rec.StartUT,
                EndUT = rec.EndUT,
                RouteProofHash = RouteProofHasher.ComputeRouteProofHashFromRecording(rec)
            };
        }

        private static void AddRoute(string id, params Recording[] sources)
        {
            var builder = new RouteFixtureBuilder()
                .WithId(id)
                .WithName(id)
                .WithStatus(RouteStatus.Active)
                .WithOrigin(new RouteEndpoint
                {
                    BodyName = "Kerbin",
                    Latitude = -0.0972,
                    Longitude = -74.5577,
                    Altitude = 75.2,
                    IsSurface = true
                })
                .WithStop(new RouteStop
                {
                    Endpoint = new RouteEndpoint
                    {
                        BodyName = Mun,
                        Latitude = 3.2,
                        Longitude = -45.1,
                        Altitude = 612.5,
                        VesselPersistentId = 67890,
                        IsSurface = true
                    },
                    ConnectionKind = RouteConnectionKind.DockingPort,
                    SegmentIndexBefore = 0,
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } }
                });
            if (sources.Length > 0)
                builder.WithBackingMissionTreeId(sources[0].TreeId);
            for (int i = 0; i < sources.Length; i++)
            {
                builder.WithRecordingId(sources[i].RecordingId);
                builder.WithSourceRef(CaptureSourceRef(sources[i]));
            }
            RouteStore.AddRoute(builder.Build());
        }

        private static RouteStatus StatusOf(string routeId)
        {
            Assert.True(RouteStore.TryGetRoute(routeId, out Route route));
            return route.Status;
        }

        private static Recording Committed(string id)
            => RecordingStore.CommittedRecordings.FirstOrDefault(r => r.RecordingId == id);

        /// <summary>The next load's revalidation.</summary>
        private static void Revalidate()
        {
            EffectiveState.ResetCachesForTesting();
            RouteStore.RevalidateSources("OnLoad");
        }

        /// <summary>
        /// The resumed-vessel shape: a copy-on-write clone of the committed run tree with one
        /// new recording past its end (the transport flown again after the run), committed back.
        /// </summary>
        private static RecordingTree CloneWithContinuation(RecordingTree committed, string continuationId,
            double startUT, double endUT)
        {
            RecordingTree clone = RecordingTree.DeepClone(committed);
            Recording cont = Leg(continuationId, startUT, endUT);
            cont.TreeId = committed.Id;
            cont.TreeOrder = clone.Recordings.Count;
            cont.PrecHash = null;
            cont.SidecarEpoch = 0;
            cont.MarkFilesDirty();
            clone.AddOrReplaceRecording(cont);
            clone.ActiveRecordingId = continuationId;
            return clone;
        }

        // -----------------------------------------------------------------
        // The re-commit of a route's tree
        // -----------------------------------------------------------------

        // catches: CommitTree marking every member of a re-committed tree dirty. The flush then
        // rewrote the unchanged route sources with a deferred epoch advance, the route's
        // effective epoch read one higher and the next revalidation paused it as SourceChanged.
        [Fact]
        public void ReCommitOfRouteTree_WithAContinuation_LeavesSourcesClean_RouteStaysActive()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree committed = CommitRunTree("tree-run", launch, dock);
            AddRoute("route-run", launch, dock);
            logLines.Clear();

            TreeCommitService.CommitTree(CloneWithContinuation(committed, "after-run", 17400, 17900));

            Recording launchNow = Committed("src-launch");
            Recording dockNow = Committed("src-dock");
            Assert.NotNull(Committed("after-run"));
            Assert.False(launchNow.FilesDirty);
            Assert.False(dockNow.FilesDirty);
            Assert.False(launchNow.SidecarEpochAdvancePending);
            Assert.False(dockNow.SidecarEpochAdvancePending);
            Assert.Equal(3, launchNow.SidecarEpoch);
            Assert.Equal(3, dockNow.SidecarEpoch);
            // The new recording is written as before.
            Assert.True(Committed("after-run").SidecarEpoch > 0
                || Committed("after-run").SidecarEpochAdvancePending);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("route sources in tree 'tree-run'")
                && l.Contains("keptUnchanged=2"));

            Revalidate();

            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // catches: the kept sources must also skip the session merge, so memory keeps exactly
        // the bytes their sidecars hold (they are never rewritten).
        [Fact]
        public void ReCommitOfRouteTree_KeptSource_KeepsItsCommittedTrajectoryLists()
        {
            InstallScenario();
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree committed = CommitRunTree("tree-run", dock);
            AddRoute("route-run", dock);
            RecordingTree clone = CloneWithContinuation(committed, "after-run", 17400, 17900);
            List<TrajectoryPoint> clonePoints = clone.Recordings["src-dock"].Points;
            List<TrackSection> cloneSections = clone.Recordings["src-dock"].TrackSections;

            TreeCommitService.CommitTree(clone);

            Assert.Same(clonePoints, Committed("src-dock").Points);
            Assert.Same(cloneSections, Committed("src-dock").TrackSections);
        }

        // catches: the optimizer's normalization reporting a change over a source it left alone.
        // A checkpoint wider than its own section (a coast that began before the section opened)
        // is "covered" on every pass; counted as a change it flushed the source on every cold
        // load with a deferred epoch advance, and the route paused as SourceChanged for good.
        [Fact]
        public void OptimizationPass_OverAWideCheckpointSource_LeavesItClean_RouteStaysActive()
        {
            InstallScenario();
            Recording coast = Leg("src-coast", 17000, 18000);
            OrbitSegment lead = Coast(17000, 17200);
            OrbitSegment wide = Coast(17000, 18000);
            TrackSection tail = OrbitSegmentCheckpointBridge.BuildClosedCheckpointSection(wide);
            tail.startUT = 17200;
            coast.TrackSections = new List<TrackSection>
            {
                OrbitSegmentCheckpointBridge.BuildClosedCheckpointSection(lead),
                tail
            };
            coast.OrbitSegments = new List<OrbitSegment> { lead, wide };
            CommitRunTree("tree-run", coast);
            AddRoute("route-run", coast);

            CommittedListOptimizer.RunOptimizationPass();
            CommittedListOptimizer.RunOptimizationPass();

            Recording now = Committed("src-coast");
            Assert.False(now.FilesDirty);
            Assert.False(now.SidecarEpochAdvancePending);
            Assert.Equal(3, now.SidecarEpoch);
            Assert.DoesNotContain(logLines, l => l.Contains("normalization Ensure mutated"));
            Assert.DoesNotContain(logLines, l => l.Contains("FlushDirtyFiles: saved"));

            Revalidate();

            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        private static OrbitSegment Coast(double startUT, double endUT)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                eccentricity = 0.1,
                semiMajorAxis = 250000,
                epoch = startUT,
                bodyName = Mun
            };
        }

        // catches: the fix swallowing a real change. A re-committed source whose trajectory was
        // edited in flight (dirty) is still rewritten, its epoch moves, and the route reads
        // SourceChanged through the epoch field even though its span and proof hash held.
        [Fact]
        public void ReCommitOfRouteTree_WithAChangedSource_StillFlipsSourceChanged()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree committed = CommitRunTree("tree-run", launch, dock);
            AddRoute("route-run", launch, dock);
            RecordingTree clone = CloneWithContinuation(committed, "after-run", 17400, 17900);
            Recording edited = clone.Recordings["src-dock"];
            edited.Points[1] = new TrajectoryPoint { ut = 17250, altitude = 61000, bodyName = Mun };
            edited.MarkFilesDirty();
            logLines.Clear();

            TreeCommitService.CommitTree(clone);
            Revalidate();

            Assert.Equal(RouteStatus.SourceChanged, StatusOf("route-run"));
            Assert.Equal(17400.0, Committed("src-dock").EndUT);
            Assert.True(Committed("src-dock").SidecarEpochAdvancePending);
            Assert.False(Committed("src-launch").SidecarEpochAdvancePending);
            Assert.Contains(logLines, l => l.Contains("keptUnchanged=1") && l.Contains("changed=1"));
            Assert.Contains(logLines, l => l.Contains("sidecar-epoch"));
        }

        // catches: the exemption leaking past route sources. A member no route names is still
        // forced dirty by the re-commit, exactly as before.
        [Fact]
        public void ReCommitOfRouteTree_NonSourceMember_IsStillRewritten()
        {
            InstallScenario();
            Recording dock = Leg("src-dock", 17100, 17400);
            Recording debris = Leg("debris", 17100, 17200, pid: 7);
            RecordingTree committed = CommitRunTree("tree-run", dock, debris);
            AddRoute("route-run", dock);

            TreeCommitService.CommitTree(CloneWithContinuation(committed, "after-run", 17400, 17900));

            Assert.False(Committed("src-dock").SidecarEpochAdvancePending);
            Assert.True(Committed("debris").SidecarEpochAdvancePending);
        }

        // catches (GAP3-3 of PROJECT-REVIEW-2026-12-22, the "known remaining case"): the session
        // merge ran its checkpoint ensure (markDirty: true) on every member before the commit threw
        // the kept members' results away, so an orbital source that lacks checkpoint sections was
        // given one, marked dirty, rewritten with a new epoch and its route paused for good.
        [Fact]
        public void ReCommitOfRouteTree_KeptOrbitalSourceWithoutCheckpointSections_IsNotTouched()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording coast = Leg("src-coast", 17100, 17400);
            coast.OrbitSegments = new List<OrbitSegment> { Coast(17150, 17350) };
            Assert.Empty(coast.TrackSections);
            RecordingTree committed = CommitRunTree("tree-run", launch, coast);
            AddRoute("route-run", launch, coast);
            RecordingTree clone = CloneWithContinuation(committed, "after-run", 17400, 17900);
            List<TrajectoryPoint> clonePoints = clone.Recordings["src-coast"].Points;
            List<OrbitSegment> cloneSegments = clone.Recordings["src-coast"].OrbitSegments;
            logLines.Clear();

            Assert.True(TreeCommitService.CommitTree(clone));

            Recording coastNow = Committed("src-coast");
            Assert.NotNull(coastNow);
            Assert.NotNull(Committed("after-run"));
            Assert.False(coastNow.FilesDirty);
            Assert.False(coastNow.SidecarEpochAdvancePending);
            Assert.Equal(3, coastNow.SidecarEpoch);
            Assert.Empty(coastNow.TrackSections);
            Assert.Same(clonePoints, coastNow.Points);
            Assert.Same(cloneSegments, coastNow.OrbitSegments);
            Assert.Single(coastNow.OrbitSegments);
            Assert.Contains(logLines, l => l.Contains("[Merger]") && l.Contains("MergeTree: completed merge")
                && l.Contains("merged=1 recordings keptUnchanged=2"));
            Assert.DoesNotContain(logLines, l => l.Contains("MergeTree") && l.Contains("src-coast"));

            Revalidate();

            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // -----------------------------------------------------------------
        // The automation read-back (ListHandles kind=routes source keys)
        // -----------------------------------------------------------------

        // catches: the read-back the RSF-1 lane asserts on disagreeing with the revalidation.
        // After a clean re-commit the captured and live epochs are equal and no drift is named.
        [Fact]
        public void DescribeSourceState_AfterCleanReCommit_ReadsEqualEpochsAndNone()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree committed = CommitRunTree("tree-run", launch, dock);
            AddRoute("route-run", launch, dock);
            TreeCommitService.CommitTree(CloneWithContinuation(committed, "after-run", 17400, 17900));
            EffectiveState.ResetCachesForTesting();
            Assert.True(RouteStore.TryGetRoute("route-run", out Route route));
            var ids = new List<string>();
            var epochs = new List<string>();

            string drift = RouteStore.DescribeSourceState(route, ids, epochs);

            Assert.Equal(RouteStore.SourceStateNone, drift);
            Assert.Equal(new[] { "src-laun", "src-dock" }, ids.ToArray());
            Assert.Equal(new[] { "3/3", "3/3" }, epochs.ToArray());
            Assert.DoesNotContain("after-ru", ids);
            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // catches: the read-back hiding the pre-fix shape. A changed source reads captured/live
        // with the pending advance counted and names the field the revalidation would flip on,
        // while the read itself changes no status.
        [Fact]
        public void DescribeSourceState_ChangedSource_NamesSidecarEpochDrift_AndChangesNoStatus()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree committed = CommitRunTree("tree-run", launch, dock);
            AddRoute("route-run", launch, dock);
            RecordingTree clone = CloneWithContinuation(committed, "after-run", 17400, 17900);
            Recording edited = clone.Recordings["src-dock"];
            edited.Points[1] = new TrajectoryPoint { ut = 17250, altitude = 61000, bodyName = Mun };
            edited.MarkFilesDirty();
            TreeCommitService.CommitTree(clone);
            EffectiveState.ResetCachesForTesting();
            Assert.True(RouteStore.TryGetRoute("route-run", out Route route));
            var ids = new List<string>();
            var epochs = new List<string>();

            string drift = RouteStore.DescribeSourceState(route, ids, epochs);

            Assert.Equal("sidecar-epoch:src-dock", drift);
            Assert.Equal(new[] { "3/3", "3/4" }, epochs.ToArray());
            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // catches: a source outside ERS read as clean, or a route with no refs read as none.
        [Fact]
        public void DescribeSourceState_MissingSource_AndNoSources_AreNamed()
        {
            InstallScenario();
            Recording dock = Leg("src-dock", 17100, 17400);
            CommitRunTree("tree-run", dock);
            AddRoute("route-run", dock);
            Assert.True(RouteStore.TryGetRoute("route-run", out Route route));
            var ids = new List<string>();
            var epochs = new List<string>();

            string drift = RouteStore.DescribeSourceState(
                route, new Dictionary<string, Recording>(StringComparer.Ordinal), ids, epochs);

            Assert.Equal("missing:src-dock", drift);
            Assert.Equal(new[] { "3/" + RouteStore.SourceEpochMissing }, epochs.ToArray());
            Assert.Equal(RouteStore.SourceStateNoSources,
                RouteStore.DescribeSourceState(new Route(), null, null));
            Assert.Equal(RouteStore.SourceStateNoSources,
                RouteStore.DescribeSourceState(null, null, null));
        }

        // -----------------------------------------------------------------
        // The pure predicates
        // -----------------------------------------------------------------

        [Fact]
        public void IsUnchangedCommittedRecording_Table()
        {
            Recording committed = Leg("r", 0, 10);
            Func<Recording> clone = () => Recording.DeepClone(committed);

            Assert.True(TreeCommitService.IsUnchangedCommittedRecording(committed, committed));
            Assert.True(TreeCommitService.IsUnchangedCommittedRecording(clone(), committed));

            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(null, committed));
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(clone(), null));

            Recording dirty = clone();
            dirty.MarkFilesDirty();
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(dirty, committed));

            Recording pending = clone();
            pending.SidecarEpochAdvancePending = true;
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(pending, committed));

            Recording resaved = clone();
            resaved.SidecarEpoch = 4;
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(resaved, committed));

            Recording otherBytes = clone();
            otherBytes.PrecHash = "prec-other";
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(otherBytes, committed));

            Recording otherSnapshot = clone();
            otherSnapshot.VesselSnapshotHash = "vessel-other";
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(otherSnapshot, committed));

            Recording extended = clone();
            extended.Points.Add(new TrajectoryPoint { ut = 20, bodyName = Mun });
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(extended, committed));

            // The committed copy itself owing a write: the clone may not hold what disk holds.
            Recording dirtyCommitted = Leg("r2", 0, 10);
            Recording cloneOfDirty = Recording.DeepClone(dirtyCommitted);
            dirtyCommitted.FilesDirty = true;
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(cloneOfDirty, dirtyCommitted));
            dirtyCommitted.FilesDirty = false;
            dirtyCommitted.SidecarEpochAdvancePending = true;
            Assert.False(TreeCommitService.IsUnchangedCommittedRecording(cloneOfDirty, dirtyCommitted));
        }

        [Fact]
        public void CollectUnchangedRouteSourceIds_OnlyCommittedUnchangedRouteSources()
        {
            Recording kept = Leg("kept", 0, 10);
            Recording notNamed = Leg("not-named", 0, 10);
            Recording changed = Leg("changed", 0, 10);
            RecordingTree committed = CommitRunTree("tree", kept, notNamed, changed);
            RecordingTree clone = RecordingTree.DeepClone(committed);
            clone.Recordings["changed"].MarkFilesDirty();
            Recording fresh = Leg("fresh", 10, 20);
            fresh.TreeId = "tree";
            clone.AddOrReplaceRecording(fresh);

            HashSet<string> ids = TreeCommitService.CollectUnchangedRouteSourceIds(
                clone, new HashSet<string> { "kept", "changed", "fresh" });

            Assert.Equal(new[] { "kept" }, ids.ToArray());
            Assert.Contains(logLines, l => l.Contains("examined=3") && l.Contains("keptUnchanged=1")
                && l.Contains("changed=1") && l.Contains("notCommitted=1"));
            Assert.Empty(TreeCommitService.CollectUnchangedRouteSourceIds(clone, new HashSet<string>()));
            Assert.Empty(TreeCommitService.CollectUnchangedRouteSourceIds(null, new HashSet<string> { "kept" }));
        }

        // catches: a source with no committed copy kept on the predicate alone, or a dirty /
        // advance-pending one kept because a route still matches its stale fields.
        [Fact]
        public void CollectUnchangedRouteSourceIds_UncommittedSource_KeptOnlyWhenCleanAndAtCapture()
        {
            var tree = new RecordingTree { Id = "tree", TreeName = "tree", RootRecordingId = "at-capture" };
            Recording atCapture = Leg("at-capture", 0, 10);
            Recording dirty = Leg("dirty", 10, 20);
            dirty.MarkFilesDirty();
            Recording pending = Leg("pending", 20, 30);
            pending.SidecarEpochAdvancePending = true;
            Recording drifted = Leg("drifted", 30, 40);
            foreach (Recording rec in new[] { atCapture, dirty, pending, drifted })
            {
                rec.TreeId = "tree";
                tree.AddOrReplaceRecording(rec);
            }
            var names = new HashSet<string> { "at-capture", "dirty", "pending", "drifted" };
            Func<Recording, bool> match = r => r.RecordingId != "drifted";

            HashSet<string> ids = TreeCommitService.CollectUnchangedRouteSourceIds(tree, names, match);

            Assert.Equal(new[] { "at-capture" }, ids.ToArray());
            Assert.Contains(logLines, l => l.Contains("examined=4") && l.Contains("keptUnchanged=1")
                && l.Contains("notCommitted=3") && l.Contains("keptAtRouteCapture=1"));
            Assert.Empty(TreeCommitService.CollectUnchangedRouteSourceIds(tree, names));
            Assert.False(TreeCommitService.IsUncommittedSourceAtRouteCapture(atCapture, null));
            Assert.False(TreeCommitService.IsUncommittedSourceAtRouteCapture(null, match));
        }

        // catches: the captured-ref match reading a source as unchanged when any proof field
        // moved, or matching a recording no route names.
        [Fact]
        public void RecordingMatchesCapturedSourceRef_Table()
        {
            InstallScenario();
            Recording dock = Leg("src-dock", 17100, 17400);
            dock.TreeId = "tree-run";
            AddRoute("route-run", dock);

            Assert.True(RouteStore.RecordingMatchesCapturedSourceRef(Recording.DeepClone(dock)));
            Assert.False(RouteStore.RecordingMatchesCapturedSourceRef(null));
            Assert.False(RouteStore.RecordingMatchesCapturedSourceRef(Leg("unnamed", 17100, 17400)));

            Recording resaved = Recording.DeepClone(dock);
            resaved.SidecarEpoch = 4;
            Assert.False(RouteStore.RecordingMatchesCapturedSourceRef(resaved));

            Recording pending = Recording.DeepClone(dock);
            pending.SidecarEpochAdvancePending = true;
            Assert.False(RouteStore.RecordingMatchesCapturedSourceRef(pending));

            Recording extended = Recording.DeepClone(dock);
            extended.Points.Add(new TrajectoryPoint { ut = 17500, altitude = 50000, bodyName = Mun });
            Assert.False(RouteStore.RecordingMatchesCapturedSourceRef(extended));

            Recording otherTree = Recording.DeepClone(dock);
            otherTree.TreeId = "tree-other";
            Assert.False(RouteStore.RecordingMatchesCapturedSourceRef(otherTree));
        }

        /// <summary>
        /// The route's tree as a save holds it when the save wrote it only as the active tree
        /// (a resumed committed vessel saved mid-flight): the recordings as loaded from that
        /// save, with no committed copy in memory.
        /// </summary>
        private static RecordingTree UncommittedRouteTree(string treeId, out Recording[] members,
            params Recording[] sources)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = sources[0].RecordingId,
                ActiveRecordingId = sources[sources.Length - 1].RecordingId,
            };
            members = new Recording[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                sources[i].TreeId = treeId;
                sources[i].TreeOrder = i;
                members[i] = Recording.DeepClone(sources[i]);
                tree.AddOrReplaceRecording(members[i]);
            }
            return tree;
        }

        // catches: the commit of a route's tree that came back from a save as the active tree
        // only (no committed copy in memory: the cold-load restore of a vessel whose committed
        // leaf has no spawn stamp, then a load into the Space Center) re-merging and rewriting
        // the unchanged sources, so the route paused as SourceChanged (H59, 2026-11-17).
        [Fact]
        public void CommitOfUncommittedRouteTree_SourcesAtCapture_StayClean_RouteStaysActive()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree tree = UncommittedRouteTree("tree-run", out Recording[] members, launch, dock);
            AddRoute("route-run", launch, dock);
            List<TrajectoryPoint> dockPoints = members[1].Points;
            logLines.Clear();

            TreeCommitService.CommitTree(tree);

            Recording launchNow = Committed("src-launch");
            Recording dockNow = Committed("src-dock");
            Assert.Same(members[0], launchNow);
            Assert.Same(members[1], dockNow);
            Assert.Same(dockPoints, dockNow.Points);
            Assert.False(launchNow.FilesDirty);
            Assert.False(dockNow.FilesDirty);
            Assert.False(launchNow.SidecarEpochAdvancePending);
            Assert.False(dockNow.SidecarEpochAdvancePending);
            Assert.Equal(3, dockNow.SidecarEpoch);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("route sources in tree 'tree-run'")
                && l.Contains("examined=2 keptUnchanged=2 changed=0 notCommitted=0 keptAtRouteCapture=2 "));

            Revalidate();

            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // catches: the fix swallowing a real change on that path. A source the save holds
        // edited (dirty) is rewritten and the route still reads SourceChanged.
        [Fact]
        public void CommitOfUncommittedRouteTree_EditedSource_StillFlipsSourceChanged()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree tree = UncommittedRouteTree("tree-run", out Recording[] members, launch, dock);
            AddRoute("route-run", launch, dock);
            members[1].Points[1] = new TrajectoryPoint { ut = 17250, altitude = 61000, bodyName = Mun };
            members[1].MarkFilesDirty();
            logLines.Clear();

            TreeCommitService.CommitTree(tree);
            Revalidate();

            Assert.Equal(RouteStatus.SourceChanged, StatusOf("route-run"));
            Assert.False(Committed("src-launch").SidecarEpochAdvancePending);
            Assert.True(Committed("src-dock").SidecarEpochAdvancePending);
            Assert.Contains(logLines, l => l.Contains("notCommitted=1") && l.Contains("keptAtRouteCapture=1"));
        }

        // -----------------------------------------------------------------
        // .sfs-only marks on a committed route source
        // -----------------------------------------------------------------

        // catches: the continuation supersede mark (an .sfs field) setting FilesDirty, which
        // the next save turned into a sidecar rewrite and an epoch advance on the route source.
        [Fact]
        public void ContinuationSupersedeMark_OnRouteSource_DoesNotDirtyIt_RouteStaysActive()
        {
            InstallScenario();
            Recording dock = Leg("src-dock", 17100, 17400, pid: 555);
            dock.VesselSpawned = true;
            dock.SpawnedVesselPersistentId = 555;
            CommitRunTree("tree-run", dock);
            AddRoute("route-run", dock);

            Recording continued = Leg("continued", 17400, 17900, pid: 555);
            continued.TreeId = "tree-next";
            continued.TreeOrder = 0;
            var next = new RecordingTree { Id = "tree-next", TreeName = "next", RootRecordingId = "continued" };
            next.AddOrReplaceRecording(continued);

            int marked = TreeCommitService.MarkSupersededTerminalSpawnsForContinuedSources(next);
            RecordingStore.FlushDirtyCommittedFiles();
            Revalidate();

            Assert.Equal(1, marked);
            Assert.Equal("continued", dock.TerminalSpawnSupersededByRecordingId);
            Assert.False(dock.FilesDirty);
            Assert.False(dock.SidecarEpochAdvancePending);
            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // catches: the dock-merge supersede mark (.sfs fields only) setting FilesDirty.
        [Fact]
        public void DockMergeSupersedeMark_OnRouteSource_DoesNotDirtyIt_RouteStaysActive()
        {
            InstallScenario();
            Recording dock = Leg("src-dock", 17100, 17400, pid: 555);
            dock.VesselSpawned = true;
            dock.SpawnedVesselPersistentId = 90001;
            CommitRunTree("tree-run", dock);
            AddRoute("route-run", dock);

            int marked = TreeCommitService.MarkTerminalSpawnSupersededByDockMerge(
                90001, null, 777, "merged-continuation");
            RecordingStore.FlushDirtyCommittedFiles();
            Revalidate();

            Assert.Equal(1, marked);
            Assert.Equal("merged-continuation", dock.TerminalSpawnSupersededByRecordingId);
            Assert.Equal(0u, dock.SpawnedVesselPersistentId);
            Assert.False(dock.FilesDirty);
            Assert.False(dock.SidecarEpochAdvancePending);
            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // catches: the auto-group membership repair (group names live in the .sfs) dirtying
        // the recording it repaired.
        [Fact]
        public void AutoGroupRepair_RepairsMembershipWithoutDirtying()
        {
            Recording rec = Leg("src-dock", 17100, 17400);
            rec.TreeId = "tree-run";
            rec.RecordingGroups = new List<string> { "Stale Group" };
            var tree = new RecordingTree
            {
                Id = "tree-run",
                TreeName = "Tanker",
                RootRecordingId = "src-dock",
                AutoGeneratedRootGroupName = "Tanker"
            };
            tree.AddOrReplaceRecording(rec);

            int changes = RecordingGroupStore.RepairAutoGeneratedTreeGroups(tree);

            Assert.True(changes > 0);
            Assert.Contains("Tanker", rec.RecordingGroups);
            Assert.False(rec.FilesDirty);
        }

        // -----------------------------------------------------------------
        // Seal, and a Re-Fly of the part after the last undock
        // -----------------------------------------------------------------

        // catches: the slot open / closed flips dirtying the tip. A ship released before the
        // dock is a source of the route, and sealing its flight after the route was made then
        // advanced its epoch at the next save and paused the route as SourceChanged.
        [Fact]
        public void SealOfARouteSource_DoesNotDirtyIt_RouteStaysActive()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording booster = Leg("src-booster", 17050, 17400, pid: 77);
            booster.MergeState = MergeState.CommittedProvisional;
            CommitRunTree("tree-run", launch, booster);
            AddRoute("route-run", launch, booster);
            var rp = new RewindPoint
            {
                RewindPointId = "rp_booster", BranchPointId = "bp_booster", UT = 17050,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "src-booster", Controllable = true }
                }
            };
            booster.ParentBranchPointId = "bp_booster";
            ParsekScenario.Instance.RewindPoints.Add(rp);

            Assert.True(UnfinishedFlightSealHandler.TrySeal(booster, out string reason), reason);

            Assert.Equal(MergeState.Immutable, Committed("src-booster").MergeState);
            Assert.False(Committed("src-booster").FilesDirty);
            Revalidate();
            Assert.Equal(RouteStatus.Active, StatusOf("route-run"));
        }

        // The owner's rule (2026-12-27): what the ship does after the undock is not part of the
        // route. The merged Re-Fly of the tail leaves its fork in the tree and a supersede row.
        // catches: that merge moving the route off its sources.
        [Fact]
        public void MergedReFlyOfTheTailAfterTheUndock_LeavesTheRouteAsItWas()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            Recording tail = Leg("tail", 17400, 17900);
            RecordingTree committed = CommitRunTree("tree-run", launch, dock, tail);
            AddRoute("route-run", launch, dock);
            Assert.True(RouteStore.TryGetRoute("route-run", out Route before));
            string sources = string.Join(";", before.SourceRefs.Select(r => r.RecordingId + "|" + r.SidecarEpoch));

            TreeCommitService.CommitTree(CloneWithContinuation(committed, "tail-fork", 17400, 18300));
            ParsekScenario.Instance.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rsr_tail", OldRecordingId = "tail", NewRecordingId = "tail-fork", UT = 18300
            });
            ParsekScenario.Instance.BumpSupersedeStateVersion();
            Revalidate();
            CommittedListOptimizer.RunOptimizationPass();
            Revalidate();

            Assert.True(RouteStore.TryGetRoute("route-run", out Route after));
            Assert.Equal(RouteStatus.Active, after.Status);
            Assert.Equal(sources, string.Join(";", after.SourceRefs.Select(r => r.RecordingId + "|" + r.SidecarEpoch)));
        }

        // -----------------------------------------------------------------
        // The source set is fixed at creation
        // -----------------------------------------------------------------

        // catches: a route that grew its source set to follow the real vessel. The route is
        // limited to the recordings of its own run; a later flight of the same transport,
        // merged back into the route's tree (twice here), is an ordinary recording the route
        // never names, so the optimizer can still merge, split and trim it.
        [Fact]
        public void ContinuationsOfTheRouteTree_NeverJoinTheRouteSourceSet_AndStayOptimizable()
        {
            InstallScenario();
            Recording launch = Leg("src-launch", 17000, 17100);
            Recording dock = Leg("src-dock", 17100, 17400);
            RecordingTree committed = CommitRunTree("tree-run", launch, dock);
            AddRoute("route-run", launch, dock);
            Assert.True(RouteStore.TryGetRoute("route-run", out Route created));
            string[] creationIds = { "src-dock", "src-launch" };
            var creationRefs = created.SourceRefs
                .Select(r => r.RecordingId + "|" + r.SidecarEpoch + "|" + r.StartUT + "|" + r.EndUT
                    + "|" + r.RouteProofHash)
                .ToArray();

            TreeCommitService.CommitTree(CloneWithContinuation(committed, "after-run", 17400, 17900));
            RecordingTree second = RecordingStore.CommittedTrees.Single(t => t.Id == "tree-run");
            TreeCommitService.CommitTree(CloneWithContinuation(second, "after-run-2", 17900, 18300));
            Revalidate();
            CommittedListOptimizer.RunOptimizationPass();
            Revalidate();

            Assert.NotNull(Committed("after-run"));
            Assert.NotNull(Committed("after-run-2"));
            Assert.True(RouteStore.TryGetRoute("route-run", out Route route));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal(creationIds, route.RecordingIds.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.Equal(creationRefs, route.SourceRefs
                .Select(r => r.RecordingId + "|" + r.SidecarEpoch + "|" + r.StartUT + "|" + r.EndUT
                    + "|" + r.RouteProofHash)
                .ToArray());
            HashSet<string> sourceIds = RouteStore.CollectSourceRecordingIds();
            Assert.Equal(creationIds, sourceIds.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.DoesNotContain("after-run", sourceIds);
            Assert.DoesNotContain("after-run-2", sourceIds);

            // The continuations are ordinary optimizer input: a pair of them merges, either
            // one splits, and a pair with the route's dock leaf is held for the dock leaf only.
            var recs = new List<Recording>
            {
                Committed("src-dock"), Committed("after-run"), Committed("after-run-2")
            };
            HashSet<string> held = null;
            HashSet<string> foreignHeld = null;
            Assert.Equal(0, CommittedListOptimizer.ChooseMergeCandidateIndex(
                new List<(int, int)> { (1, 2) }, recs, sourceIds, ref held, ref foreignHeld));
            Assert.Null(held);
            Assert.Equal(1, CommittedListOptimizer.ChooseMergeCandidateIndex(
                new List<(int, int)> { (0, 1), (1, 2) }, recs, sourceIds, ref held, ref foreignHeld));
            Assert.Equal(new[] { "src-dock" }, held.ToArray());
            held = null;
            Assert.Equal(1, CommittedListOptimizer.ChooseSplitCandidateIndex(
                new List<(int, int)> { (0, 0), (1, 0), (2, 0) }, recs, null, sourceIds,
                ref held, out int deferred));
            Assert.Equal(0, deferred);
            Assert.Equal(new[] { "src-dock" }, held.ToArray());
        }
    }
}
