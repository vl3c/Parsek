using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Parsek.Rendering;
using UnityEngine;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The flight engine draws a further ship of a looped flight (<see cref="PlaybackRows"/>) like the
    /// recorded flight's own ghost: whatever it looks up by a recording's id answers the same for the
    /// ship's row, and what one ship does at a real station hides no other ship.
    /// </summary>
    [Collection("Sequential")]
    public class LoopShipsEngineTests : IDisposable
    {
        private const string TreeId = "tree-ships";
        private const uint StationPid = 4200u;
        private readonly ITestOutputHelper output;

        public LoopShipsEngineTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            ResetAll();
            RelativeAnchorResolver.FrameProviderForTesting = () => 7;
        }

        public void Dispose()
        {
            ResetAll();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetAll()
        {
            OptimizerRepeatPassSweepTests.Reset();
            SectionAnnotationStore.ResetForTesting();
            RenderSessionState.ResetForTesting();
            RelativeAnchorResolver.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
        }

        private static Recording Commit(RecordingTree tree, string id)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = tree.Id, ExplicitStartUT = 100.0, ExplicitEndUT = 300.0,
            };
            tree.Recordings[id] = rec;
            RecordingStore.AddProvisional(rec);
            return rec;
        }

        private static RecordingTree NewTree()
        {
            var tree = new RecordingTree { Id = TreeId, TreeName = "t" };
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        private static void PublishShips(int ships, params Recording[] of)
            => PlaybackRows.Publish(new ShipRows(Enumerable.Range(1, ships)
                .SelectMany(ship => of.Select(r => r.CreateShipRow(ship))).ToList()));

        private static Recording Row(string id) => PlaybackRows.All.First(r => r.RecordingId == id);

        [Fact]
        public void IdOnShipOf_NamesTheSameShipsRow_ElseTheRecording()
        {
            RecordingTree tree = NewTree();
            Recording ship = Commit(tree, "ship"), station = Commit(tree, "station");
            Commit(tree, "other");
            Assert.Equal("station", PlaybackRows.IdOnShipOf("station", "ship"));
            PublishShips(2, ship, station);
            Assert.Equal("station#ship2", PlaybackRows.IdOnShipOf("station", "ship#ship2"));
            Assert.Equal("station", PlaybackRows.IdOnShipOf("station", "ship"));
            Assert.Equal("other", PlaybackRows.IdOnShipOf("other", "ship#ship2"));
            Assert.Equal("station", PlaybackRows.IdOnShipOf("station", "ship#ship3"));
            Assert.Null(PlaybackRows.IdOnShipOf(null, "ship#ship1"));
            Assert.Same(ship.RecordingId, ShipRowId.Recorded("ship#ship2"));
            Assert.Equal("gone", ShipRowId.Recorded("gone#ship9"));
        }

        [Fact]
        public void RecordedIndexOf_FollowsTheCommittedList()
        {
            RecordingTree tree = NewTree();
            Recording a = Commit(tree, "a"), b = Commit(tree, "b"), c = Commit(tree, "c");
            PublishShips(2, b, c);
            Assert.Equal(new[] { 0, 1, 2, 1, 2, 1, 2 }, Enumerable.Range(0, 7).Select(PlaybackRows.RecordedIndexOf));
            Commit(tree, "d");
            Assert.Equal(new[] { 0, 1, 2, 3, 1, 2, 1, 2 }, Enumerable.Range(0, 8).Select(PlaybackRows.RecordedIndexOf));
            RecordingStore.RemoveCommittedInternal(a);
            Assert.Equal(new[] { 0, 1, 2, 0, 1, 0, 1 }, Enumerable.Range(0, 7).Select(PlaybackRows.RecordedIndexOf));
            RecordingStore.RemoveCommittedInternal(b);
            Assert.Equal(new[] { 0, 1, -1, 0, -1, 0 }, Enumerable.Range(0, 6).Select(PlaybackRows.RecordedIndexOf));
        }

        // Splines, anchor candidates, kraken flags and anchor corrections are filled per recording.
        [Fact]
        public void SmoothingAndCorrections_AnswerForEveryShip()
        {
            SectionAnnotationStore.PutSmoothingSpline("ship", 3, new SmoothingSpline { SplineType = 0, IsValid = true });
            SectionAnnotationStore.PutAnchorCandidates("ship", 3,
                new[] { new AnchorCandidate(5.0, AnchorSource.LiveSeparation, AnchorSide.Start) });
            SectionAnnotationStore.PutOutlierFlags("ship", 3, new OutlierFlags { SectionIndex = 3 });
            RenderSessionState.PutAnchorForTesting(new AnchorCorrection(
                "ship", 3, AnchorSide.Start, 5.0, new Vector3d(1.0, 2.0, 3.0), AnchorSource.LiveSeparation));

            foreach (string id in new[] { "ship", "ship#ship1", "ship#ship17" })
            {
                Assert.True(SectionAnnotationStore.TryGetSmoothingSpline(id, 3, out SmoothingSpline spline) && spline.IsValid);
                Assert.True(SectionAnnotationStore.TryGetAnchorCandidates(id, 3, out AnchorCandidate[] found) && found.Length == 1);
                Assert.True(SectionAnnotationStore.TryGetOutlierFlags(id, 3, out OutlierFlags flags) && flags != null);
                Assert.True(RenderSessionState.TryLookup(id, 3, AnchorSide.Start, out AnchorCorrection ac));
                Assert.Equal(2.0, ac.Epsilon.y);
                Assert.True(RenderSessionState.LookupForSegmentInterval(id, 3).HasValue);
                Assert.True(RenderSessionState.HasAnchors(id));
                Assert.False(RenderSessionState.LookupForSegmentInterval(id, 4).HasValue);
            }
            Assert.False(SectionAnnotationStore.TryGetSmoothingSpline("ship2#ship1", 3, out _));
            Assert.False(RenderSessionState.HasAnchors("ship2"));
            Assert.False(RenderSessionState.HasAnchors(null));
        }

        // A Relative stretch is placed from the tree the recording lies in, whichever ship flies it.
        [Fact]
        public void RelativePlacement_FindsTheRecordedTree()
        {
            RecordingTree tree = NewTree();
            PublishShips(1, Commit(tree, "ship"));
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(null, out _);
            Assert.True(positioner.TryFindRelativeAnchorFocusTree("ship#ship1", out RecordingTree found));
            Assert.Same(tree, found);
            Assert.False(positioner.TryFindRelativeAnchorFocusTree("nobody#ship1", out _));
        }

        // The ship that docks at the real station hides its own copy of it; the recorded flight's copy and the
        // other ships' go on, and a station no ship has a row of is hidden as before.
        [Fact]
        public void RealStation_HidesOnlyTheDockingShipsCopy()
        {
            RecordingTree tree = NewTree();
            Recording ship = Commit(tree, "ship"), station = Commit(tree, "station");
            station.VesselPersistentId = StationPid;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == StationPid);
            PublishShips(2, ship, station);

            Bind(tree, "ship#ship1");
            Assert.True(GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(Row("station#ship1"), true));
            Assert.False(GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(Row("station#ship2"), true));
            Assert.False(GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(station, true));

            Bind(tree, "ship");
            Assert.True(GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(station, true));
            Assert.False(GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(Row("station#ship2"), true));

            RelativeAnchorResolver.ResetForTesting();
            RelativeAnchorResolver.FrameProviderForTesting = () => 8;
            PublishShips(2, ship);
            Bind(tree, "ship#ship2");
            Assert.True(GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(station, true));
        }

        // The map asks for the same row as the flight does.
        [Theory]
        [InlineData("ship", "station")]
        [InlineData("ship#ship2", "station#ship2")]
        public void RealStation_HidesOnTheMapWhatItHidesInFlight(string docks, string hidden)
        {
            RecordingTree tree = NewTree();
            Recording ship = Commit(tree, "ship"), station = Commit(tree, "station");
            station.VesselPersistentId = StationPid;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == StationPid);
            PublishShips(2, ship, station);
            Bind(tree, docks);
            foreach (string id in new[] { "station", "station#ship1", "station#ship2" })
                Assert.Equal(id != hidden, GhostMapPresence.MayMarkOverlapCopyOffLine(Row(id), 0, 0u, null, PlaybackRows.All, null, 1f));
        }

        // The six map and Tracking Station readers ask by the row's own id, not the recorded flight's.
        [Fact]
        public void NoReaderOfTheLiveStationBind_AsksByTheRecordedId()
        {
            string root = System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "Source", "Parsek");
            foreach (string file in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
                Assert.DoesNotMatch(@"WasLiveBoundThisOrLastFrame\(\s*ShipRowId\.Recorded", SourceTextCache.ReadAllText(file));
        }

        private static void Bind(RecordingTree tree, string focusId)
            => Assert.True(RelativeAnchorResolver.TryResolveAnchorPose(
                new RelativeAnchorResolverContext(
                    focusTree: tree, focusRecordingId: focusId, focusTreeId: tree.Id,
                    tryResolveLiveLaunchMatchedAnchorPose: (rec, ut) => (new Vector3d(1.0, 2.0, 3.0), Quaternion.identity)),
                "station", 200.0, null, out _, out _));

        [Theory]
        [InlineData(GhostPlaybackSkipReason.None, false, false, GhostPlaybackSkipReason.None)]
        [InlineData(GhostPlaybackSkipReason.None, true, false, GhostPlaybackSkipReason.BeforeActivation)]
        [InlineData(GhostPlaybackSkipReason.None, false, true, GhostPlaybackSkipReason.ExternalVesselSuppressed)]
        [InlineData(GhostPlaybackSkipReason.HistoricalNotReplayed, false, false, GhostPlaybackSkipReason.None)]
        // The recorded flight docks now; this ship does not.
        [InlineData(GhostPlaybackSkipReason.ExternalVesselSuppressed, false, false, GhostPlaybackSkipReason.None)]
        [InlineData(GhostPlaybackSkipReason.ExternalVesselSuppressed, false, true, GhostPlaybackSkipReason.ExternalVesselSuppressed)]
        [InlineData(GhostPlaybackSkipReason.PlaybackDisabled, false, true, GhostPlaybackSkipReason.PlaybackDisabled)]
        [InlineData(GhostPlaybackSkipReason.SupersededByRelation, false, false, GhostPlaybackSkipReason.SupersededByRelation)]
        internal void ShipRowFlags_KeepTheRecordingsReasons_ButNotItsOwnFlights(
            GhostPlaybackSkipReason recorded, bool idle, bool doubled, GhostPlaybackSkipReason expected)
        {
            var row = new Recording { RecordingId = "ship" }.CreateShipRow(2);
            TrajectoryPlaybackFlags flags = ParsekFlightPlaybackHost.ShipRowFlags(
                new TrajectoryPlaybackFlags
                {
                    recordingId = "ship", skipReason = recorded, skipGhost = recorded != GhostPlaybackSkipReason.None,
                    needsSpawn = true, isChainSeamSuccessor = true, isSeatDismountSuccessor = true, isMidChain = true,
                }, row, idle, doubled);
            Assert.Equal(expected, flags.skipReason);
            Assert.Equal(expected != GhostPlaybackSkipReason.None, flags.skipGhost);
            Assert.Equal("ship#ship2", flags.recordingId);
            Assert.False(flags.needsSpawn || flags.isChainSeamSuccessor || flags.isSeatDismountSuccessor);
            Assert.True(flags.isMidChain);
        }

        // The seat dismount is read from the tree's branch points, which name the recordings.
        [Fact]
        public void SeatDismount_IsHeldOnEveryShip()
        {
            RecordingTree tree = NewTree();
            Recording pod = Commit(tree, "pod"), eva = Commit(tree, "eva");
            pod.PartEvents.Add(new PartEvent
            {
                ut = 299.98, eventType = PartEventType.Decoupled, partPersistentId = 777u, partName = "kerbalEVA",
            });
            eva.EvaCrewName = "Jeb";
            pod.ChildBranchPointId = eva.ParentBranchPointId = "split";
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "split", Type = BranchPointType.EVA, UT = 300.0,
                ParentRecordingIds = new List<string> { "pod" }, ChildRecordingIds = new List<string> { "eva" },
            });
            PublishShips(1, pod, eva);
            foreach (string of in new[] { "", "#ship1" })
            {
                Assert.Equal(GhostPlaybackLogic.HeldDismountHeld, GhostPlaybackLogic.ClassifyHeldDismount(
                    Row("pod" + of), tree, out uint pid, out string child));
                Assert.Equal(777u, pid);
                Assert.Equal("eva", child);
                Assert.Same(pod, GhostPlaybackLogic.ResolveSeatDismountParent(Row("eva" + of), tree));
            }
            Assert.Same(pod, GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(Row("pod#ship1")));
            Assert.Same(pod, GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(pod));
        }

        // The recording a Re-Fly started from, and the one flying, stay hidden on every ship.
        [Fact]
        public void CompanionDebrisOfAReFly_IsDecidedByTheRecording()
        {
            var debris = new Recording
            {
                RecordingId = "debris", IsDebris = true, ParentAnchorRecordingId = "origin", ExplicitStartUT = 10.0, ExplicitEndUT = 20.0,
            };
            bool Drawn(string flying) => GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                debris.CreateShipRow(1),
                new ReFlySessionMarker { OriginChildRecordingId = "origin", ActiveReFlyRecordingId = flying, RewindPointUT = 50.0 },
                new TrajectoryPlaybackFlags { recordingId = "debris#ship1", sessionSuppressedRenderCarveOutEligible = true });
            Assert.True(Drawn("another"));
            Assert.False(Drawn("debris"));
        }

        [Fact]
        public void AnchorOfAShipsSection_IsFoundAmongItsOwnMembers()
        {
            Recording a = new Recording { RecordingId = "a" }, b = new Recording { RecordingId = "b" };
            Recording a2 = a.CreateShipRow(2), b2 = b.CreateShipRow(2);
            Assert.Same(b2, OrbitArrivalTurn.FindRecordingById(" b ", new[] { a2, b2 }, null));
            Assert.Same(b2, OrbitArrivalTurn.FindRecordingById("b", new[] { a2 }, new[] { b2 }));
            Assert.Same(b, OrbitArrivalTurn.FindRecordingById("b", new[] { a, b }, null));
            Assert.Null(OrbitArrivalTurn.FindRecordingById("c", new[] { a2 }, new[] { b2 }));
        }

        // On flights with real ships: every row turns with its loop as its recording does, for itself and for
        // every anchor its sections name, and reads the same recorded history.
        // Lane FFL-29's second further ship, Tracking Station, the frame its marker is placed in: the window turns the low
        // orbit by 153 degrees, and the faithful check has no seed yet to tell it so.
        [Fact]
        public void TheCheckOfADrawnOrbit_KnowsTheOrbitsOfTheShipsOwnWindow()
        {
            using (var m = new ReplayLaneModel("jool-tylo-recorded", "6ec68e87b782476f970a71df8c8b4685", 1000.0))
            {
                const double RecordedUT = 2676.1;
                ReplayLaneModel ship = m.FurtherShips[1];
                int row = ship.Unit.MemberIndices.First(i => ship.Committed[i].RecordingId == "a29bc72cff9b47538e49250ab3c8ae62#ship2");
                Recording rec = ship.Committed[row];
                double liveUT = ship.Unit.PhaseAnchorUT + RecordedUT - ship.Unit.SpanStartUT;
                OrbitSegment recorded = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, RecordedUT).Value;

                Assert.True(GhostMapPresence.TryGetOwnLegOfTheLaunch(row, rec, liveUT, RecordedUT, out OrbitSegment? own));
                Assert.Equal(recorded.semiMajorAxis, own.Value.semiMajorAxis, 0);
                Assert.Equal(152.9, own.Value.longitudeOfAscendingNode - recorded.longitudeOfAscendingNode, 1);

                // Outside a loop the map draws the recorded one, and a wrong draw still shows.
                GhostMapPresence.NoteMapLoopUnits(null);
                Assert.False(GhostMapPresence.TryGetOwnLegOfTheLaunch(row, rec, liveUT, RecordedUT, out own));
                Assert.Null(own);
            }
        }

        [Theory]
        [InlineData("moho2-landing-stock")]
        [InlineData("duna3-landing-stock")]
        [InlineData("eeloo-orbit-recorded")]
        [InlineData("jool-laythe-recorded")]
        public void EveryRowOfAShip_IsPlacedLikeItsRecording(string fixture)
        {
            using (new StockReaimBodies())
            {
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
                CommittedListOptimizer.RunOptimizationPass();
                CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
                GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(
                    RecordingStore.CommittedTrees.Select(t => new Mission("m-" + t.Id, t.Id, "m")
                    {
                        LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 1.0, LoopTrueWindowsFromUT = 1.0,
                    }).ToList(),
                    RecordingStore.CommittedTrees, RecordingStore.CommittedRecordings, 30.0,
                    new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true), TransitedBodyRotationMode.Loose);
                PlaybackRows.Publish(units.Ships.Rows);
                List<IPlaybackTrajectory> rows = PlaybackRows.All.Cast<IPlaybackTrajectory>().ToList();
                var cache = new LoopTurnBackBodiesCache();
                string[] bodies = { "Kerbin", "Mun", "Minmus", "Moho", "Duna", "Ike", "Jool", "Laythe", "Eeloo", "Sun" };
                ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(null, out _);
                int looping = 0, anchors = 0;
                for (int i = RecordingStore.CommittedRecordings.Count; i < rows.Count; i++)
                {
                    int recorded = PlaybackRows.RecordedIndexOf(i);
                    Recording row = PlaybackRows.All[i];
                    Assert.True(positioner.TryFindRelativeAnchorFocusTree(row.RecordingId, out RecordingTree tree));
                    Assert.Equal(row.TreeId, tree.Id);
                    Assert.Same(row.ShipRowOf, GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(row));
                    Assert.Equal(GhostPlaybackLogic.IsLoopDrawnIndex(recorded, rows, units), GhostPlaybackLogic.IsLoopDrawnIndex(i, rows, units));
                    if (!GhostPlaybackLogic.IsLoopDrawnIndex(i, rows, units))
                        continue;
                    looping++;
                    LoopTurnBackBodies of = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, i, rows, units);
                    LoopTurnBackBodies as0 = GhostPlaybackLogic.ResolveLoopTurnBackBodies(cache, recorded, rows, units);
                    Assert.NotSame(as0, of);
                    foreach (string body in bodies)
                        Assert.Equal(as0.IsOrbitOnly(body), of.IsOrbitOnly(body));
                    var named = new HashSet<string>(as0.MemberIds);
                    foreach (TrackSection s in row.TrackSections)
                        if (s.referenceFrame == ReferenceFrame.Relative && !string.IsNullOrEmpty(s.anchorRecordingId))
                            named.Add(s.anchorRecordingId.Trim());
                    if (row.ParentAnchorRecordingId != null)
                        named.Add(row.ParentAnchorRecordingId);
                    foreach (string id in named)
                    {
                        anchors++;
                        LoopTurnBackBodies drawn0 = as0.DrawnBodiesFor(id), drawn = of.DrawnBodiesFor(id);
                        Assert.True((drawn0 == null) == (drawn == null), row.RecordingId + " anchored to " + id);
                        Assert.Equal(ReferenceEquals(drawn0, as0), ReferenceEquals(drawn, of));
                    }
                }
                output.WriteLine(fixture + " rows=" + rows.Count + " looping=" + looping + " anchors=" + anchors);
                Assert.True(looping > 0 && anchors > looping);
            }
        }
    }
}
