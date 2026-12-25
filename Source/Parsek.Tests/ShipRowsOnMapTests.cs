using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The further ships of a looped flight (<see cref="PlaybackRows"/>) on the map, in the Tracking
    /// Station, at the Space Center and in the Missions window's times.
    /// </summary>
    [Collection("Sequential")]
    public class ShipRowsOnMapTests : IDisposable
    {
        private List<Recording> committed;
        private GhostPlaybackLogic.LoopUnitSet units;
        private GhostPlaybackLogic.LoopUnit recorded;
        private GhostPlaybackLogic.FlightShips ships;

        public ShipRowsOnMapTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private void LoadAndPublish(string fixture)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.RunOptimizationPass();
            committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            foreach (RecordingTree candidate in RecordingStore.CommittedTrees)
            {
                var mission = new Mission("m-" + candidate.Id, candidate.Id, "m")
                {
                    LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
                    LoopAnchorUT = 1.0, LoopTrueWindowsFromUT = 1.0,
                };
                units = MissionLoopUnitBuilder.Build(
                    new[] { mission }, RecordingStore.CommittedTrees.ToList(), committed, 30.0,
                    new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true), TransitedBodyRotationMode.Loose);
                if (units.Ships == null)
                    continue;
                recorded = units.UnitsByOwner.Values.First(u => u.OwnerIndex < committed.Count);
                Assert.True(units.Ships.TryGet(recorded.OwnerIndex, out ships));
                PlaybackRows.Publish(units.Ships.Rows);
                return;
            }
            Assert.True(false, fixture + " has no flight with several ships");
        }

        private static double Sample(int index, double liveUT, GhostPlaybackLogic.LoopUnitSet units, out bool hidden)
            => GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                index, PlaybackRows.All[index].StartUT, PlaybackRows.All[index].EndUT, liveUT, units, out hidden);

        [Fact]
        public void SampleSeam_ShipThatHasNotLeft_IsHidden_WhereARecordingShowsItsFirstRun()
        {
            using (new StockReaimBodies())
            {
                LoadAndPublish("jool-orbit-recorded");
                foreach (GhostPlaybackLogic.LoopUnitSet none in new[] { null, GhostPlaybackLogic.LoopUnitSet.Empty })
                    for (int i = 0; i < PlaybackRows.All.Count; i++)
                    {
                        double ut = Sample(i, PlaybackRows.All[i].StartUT + 1.0, none, out bool hidden);
                        Assert.Equal(PlaybackRows.IsShipRow(i), hidden);
                        Assert.Equal(PlaybackRows.All[i].StartUT + 1.0, ut);
                    }

                // The sets the scenes hand out carry a unit only from its first launch on.
                double beforeLast = ships[ships.Count - 1].Launches.LaunchUT(0) - 10.0;
                GhostPlaybackLogic.LoopUnitSet live = units.LiveAt(beforeLast);
                foreach (int m in ships[ships.Count - 1].MemberIndices)
                {
                    Sample(m, beforeLast, live, out bool hidden);
                    Assert.True(hidden, PlaybackRows.All[m].RecordingId);
                }
            }
        }

        [Fact]
        public void SampleSeam_EveryShipUnderWay_ShowsItsOwnPlaceOfTheFlight()
        {
            using (new StockReaimBodies())
            {
                LoadAndPublish("jool-orbit-recorded");
                double now = ships[ships.Count - 1].Launches.LaunchUT(0) + 86400.0;
                GhostPlaybackLogic.LoopUnitSet live = units.LiveAt(now);
                var places = new List<double>();
                for (int ship = 0; ship < ships.Count; ship++)
                {
                    var shown = new List<double>();
                    foreach (int m in ships[ship].MemberIndices)
                    {
                        double ut = Sample(m, now, live, out bool hidden);
                        if (!hidden && ut >= PlaybackRows.All[m].StartUT && ut <= PlaybackRows.All[m].EndUT)
                            shown.Add(ut);
                    }
                    Assert.True(shown.Count > 0, "ship " + ship + " is not drawn");
                    places.Add(shown[0]);
                }
                // The one that left last is behind all the others.
                for (int ship = 1; ship < places.Count; ship++)
                    Assert.True(places[ship] < places[ship - 1] - 86400.0, string.Join(" ", places));
            }
        }

        [Fact]
        public void NextRecordingOfVessel_StaysOnItsShip()
        {
            using (new StockReaimBodies())
            {
                LoadAndPublish("jool-orbit-recorded");
                int followed = 0;
                for (int i = committed.Count; i < PlaybackRows.All.Count; i++)
                {
                    Recording row = PlaybackRows.All[i];
                    bool has = GhostMapPresence.TryResolveNextRecordingOfVessel(row.ShipRowOf, out Recording next);
                    if (!has)
                    {
                        Assert.False(GhostMapPresence.TryResolveNextRecordingOfVessel(row, out _));
                        continue;
                    }
                    Assert.Null(next.ShipRowOf);
                    bool carried = PlaybackRows.All.Any(
                        r => r.RecordingId == ShipRowId.Of(next.RecordingId, ShipRowId.ShipOf(row.RecordingId)));
                    Assert.Equal(carried, GhostMapPresence.TryResolveNextRecordingOfVessel(row, out Recording own));
                    if (!carried)
                        continue;
                    Assert.Same(next, own.ShipRowOf);
                    Assert.Equal(ShipRowId.ShipOf(row.RecordingId), ShipRowId.ShipOf(own.RecordingId));
                    followed++;
                }
                Assert.True(followed > 0);
            }
        }

        [Fact]
        public void KscShipRow_IsDrawnOnlyWhileUnderWay_AndWhereItsRecordingIs()
        {
            using (new StockReaimBodies())
            {
                LoadAndPublish("jool-orbit-recorded");
                int drawn = 0;
                for (int i = committed.Count; i < PlaybackRows.All.Count; i++)
                {
                    Recording row = PlaybackRows.All[i];
                    bool eligible = ParsekKSC.IsKscDrawEligible(row.ShipRowOf) && row.ShipRowOf.GhostVisible;
                    Assert.Equal(eligible, ParsekKSC.DrawsKscShipRow(row, true, null));
                    Assert.False(ParsekKSC.DrawsKscShipRow(row, false, null));
                    Assert.False(ParsekKSC.DrawsKscShipRow(row.ShipRowOf, true, null));
                    // Which recordings the timeline leaves out is known by recorded id.
                    var inactive = new Dictionary<string, TimelineInactiveReason>
                    {
                        { row.ShipRowOf.RecordingId, TimelineInactiveReason.SupersededByRelation },
                    };
                    Assert.False(ParsekKSC.DrawsKscShipRow(row, true, inactive));
                    if (!eligible)
                        continue;
                    drawn++;
                    row.PlaybackEnabled = false;
                    Assert.False(ParsekKSC.DrawsKscShipRow(row, true, null));
                    row.PlaybackEnabled = true;
                }
                Assert.True(drawn > 0);
            }
        }

        [Fact]
        public void ShipRow_NeverTakesTheRecordedVesselsStandInWithIt()
        {
            var rec = new Recording { RecordingId = "r", VesselPersistentId = 77u };
            Assert.Equal(77u, GhostMapPresence.ChainStandInPidOf(rec));
            Assert.Equal(0u, GhostMapPresence.ChainStandInPidOf(rec.CreateShipRow(1)));
            Assert.Equal(0u, GhostMapPresence.ChainStandInPidOf(null));
        }

        [Fact]
        public void TrajectoryLine_LeavesAShipOutWithItsRecording_AndAsksGroupsByRecordedId()
        {
            var rec = new Recording { RecordingId = "r", TreeId = "t" };
            rec.Points.Add(new TrajectoryPoint { ut = 10.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 20.0, bodyName = "Kerbin" });
            Recording row = rec.CreateShipRow(2);
            Assert.Equal(GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.None,
                GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(row, new HashSet<string> { "other" }));
            Assert.Equal(GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.SuppressedByChainFilter,
                GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(row, new HashSet<string> { "r" }));

            var ofRecording = new List<MapGroupCandidate>();
            var ofShip = new List<MapGroupCandidate>();
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(new[] { (0, rec) }, 15.0, ofRecording);
            GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(new[] { (1, row) }, 15.0, ofShip);
            Assert.Single(ofShip);
            Assert.Equal(ofRecording, ofShip);
        }

        // Two ships of one flight on their way down at once: each shows exactly one icon, its own.
        [Fact]
        public void DescentIcon_OnePerShip()
        {
            GhostPlaybackLogic.LoopUnitSet one = DescentTriggerTests.BuildDescentUnit(engage: true);
            GhostPlaybackLogic.LoopUnit unit = one.UnitsByOwner[0];
            var rows = new List<Recording>();
            for (int i = 0; i <= 51; i++)
                rows.Add(null);
            foreach (int m in new[] { 49, 50, 51 })
            {
                var rec = new Recording { RecordingId = "d" + m };
                rec.Points.Add(new TrajectoryPoint { ut = unit.MemberStartUT(m, double.NaN), bodyName = "Duna" });
                rec.Points.Add(new TrajectoryPoint { ut = unit.MemberEndUT(m, double.NaN), bodyName = "Duna" });
                rows[m] = rec;
            }

            int seen = 0;
            double step = (unit.DescentEndUT - unit.RecordedDeorbitUT) / 7.0;
            for (double ut = unit.PhaseAnchorUT; ut < unit.PhaseAnchorUT + unit.CadenceSeconds; ut += step)
            {
                int expected = GhostPlaybackLogic.ResolveFlightDescentIconCarrier(rows, ut, one);
                for (int i = 0; i < rows.Count; i++)
                    Assert.Equal(i == expected, GhostPlaybackLogic.IsDescentIconCarrierOfItsShip(rows, i, ut, one));
                if (expected >= 0 && ++seen > 20)
                    break;
            }
            Assert.True(seen > 0);
            Assert.False(GhostPlaybackLogic.IsDescentIconCarrierOfItsShip(rows, 99, 0.0, one));
            Assert.False(GhostPlaybackLogic.IsDescentIconCarrierOfItsShip(null, 49, 0.0, one));

            // Rows 60 and 61 are ship 1's, 70 and 71 ship 2's; 49 is the recorded flight's own carrier.
            var members = new List<GhostIconCarrier.Member>
            {
                Icon(1, 49, 0, false), Icon(2, 50, 0, false),
                Icon(3, 60, 60, true), Icon(4, 61, 60, false),
                Icon(5, 70, 70, false), Icon(6, 71, 70, true),
            };
            var shown = new Dictionary<uint, GhostIconGroupVisibility>();
            GhostIconCarrier.Decide(members, 49, shown,
                new Dictionary<GhostIconCarrier.GroupKey, uint>(GhostIconCarrier.GroupKeyComparer.Instance),
                new Dictionary<GhostIconCarrier.GroupKey, GhostIconCarrier.GroupTally>(GhostIconCarrier.GroupKeyComparer.Instance));
            Assert.Equal(new uint[] { 1, 3, 6 }, shown.Where(kv => kv.Value == GhostIconGroupVisibility.Shown)
                .Select(kv => kv.Key).OrderBy(pid => pid));
        }

        private static GhostIconCarrier.Member Icon(uint pid, int index, int owner, bool carries)
            => new GhostIconCarrier.Member
            {
                Pid = pid, RecordingIndex = index, GroupKey = GhostIconCarrier.GroupKey.Descent(owner),
                InWindow = true, CarriesShipDescent = carries,
            };

        // The Missions window's countdown and period are the flight's: any ship's launch counts.
        [Theory]
        [InlineData("jool-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        public void MissionsWindow_CountsTheLaunchesOfEveryShip(string fixture)
        {
            using (new StockReaimBodies())
            {
                LoadAndPublish(fixture);
                double window = recorded.ReaimSchedule.Value.SynodicPeriodSeconds;
                double every = MissionsWindowUI.LaunchIntervalSeconds(units, recorded);
                Assert.Equal(window, every, 0);
                Assert.Equal(recorded.CadenceSeconds, every * ships.Count, 3);

                for (long launch = 0; launch < 2 * ships.Count; launch++)
                {
                    Assert.True(ships.TryGetShip(launch, out int ship, out long cycle));
                    double ut = ships[ship].Launches.LaunchUT(cycle);
                    Assert.Equal(ut, MissionsWindowUI.ComputeNextRelaunchUT(units, recorded, ut - 0.5 * window), 3);
                }

                // The unit alone, as a set without ships has it.
                GhostPlaybackLogic.LoopUnitSet alone = GhostPlaybackLogic.LoopUnitSet.Empty;
                double now = recorded.PhaseAnchorUT + 0.5 * window;
                Assert.Equal(MissionsWindowUI.ComputeNextRelaunchUT(recorded, now),
                    MissionsWindowUI.ComputeNextRelaunchUT(alone, recorded, now));
                Assert.Equal(recorded.CadenceSeconds, MissionsWindowUI.LaunchIntervalSeconds(alone, recorded));
                Assert.Equal(recorded.CadenceSeconds, MissionsWindowUI.LaunchIntervalSeconds(null, recorded));
            }
        }
    }
}
