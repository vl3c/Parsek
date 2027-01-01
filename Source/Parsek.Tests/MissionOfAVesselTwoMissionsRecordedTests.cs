using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which saved mission goes on when the player comes back to a vessel two saved missions
    /// recorded (finding F2): a tanker docked at a station is one vessel, recorded by the
    /// station's mission and by the tanker's. The mission whose recording of it ends latest goes
    /// on, and both lookups name the same one.
    /// </summary>
    [Collection("Sequential")]
    public class MissionOfAVesselTwoMissionsRecordedTests : IDisposable
    {
        private const uint Pid = 3620499050u;
        private const string Launch = "97813bf0a1b2c3d4e5f60718293a4b5c";
        private const string OtherLaunch = "11113bf0a1b2c3d4e5f60718293a4b5c";
        private const double Now = 100000.0;

        private readonly List<string> log = new List<string>();

        public MissionOfAVesselTwoMissionsRecordedTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Rec(string id, double start, double end, uint pid = Pid, string launch = Launch)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Station",
                VesselPersistentId = pid,
                RecordedVesselGuid = launch,
                TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = start,
            };
            if (!double.IsNaN(end))
            {
                rec.ExplicitEndUT = end;
                rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
                rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            }
            return rec;
        }

        private static RecordingTree Commit(string treeId, params Recording[] recs)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = recs[0].RecordingId,
                ActiveRecordingId = recs[recs.Length - 1].RecordingId,
            };
            foreach (Recording rec in recs)
            {
                rec.TreeId = treeId;
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        /// <summary>The mission that goes on, as the restore and as the switch consume see it.</summary>
        private static (string restore, string rec, string matcher) Goes(
            uint pid = Pid, string launch = Launch, double now = Now)
        {
            bool found = ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                RecordingStore.CommittedTrees, pid, out RecordingTree restored, out string recId, launch, now);
            Assert.Equal(found, restored != null);
            ParsekFlight.TryFindCommittedTreeMatchingVessel(pid, launch, () => now, out RecordingTree matched);
            return (restored?.Id, recId, matched?.Id);
        }

        private static ParsekScenario InstallScenario()
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            return scenario;
        }

        // catches: the docked pair goes on in the station's older mission because that one comes
        // later in the list, and the tanker's undock is recorded there.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DockedPair_GoesOnInTheMissionThatRecordedItLast_WhicheverWasSavedFirst(bool tankerFirst)
        {
            void Tanker() => Commit("tanker", Rec("tanker-way", 2000, 3000, 77u), Rec("docked", 3000, 3100));
            void Station() => Commit("station", Rec("station-up", 100, 900));
            if (tankerFirst) { Tanker(); Station(); }
            else { Station(); Tanker(); }

            Assert.Equal(("tanker", "docked", "tanker"), Goes());
        }

        // Mirror: the station flown alone after the tanker had docked and gone goes on in its own.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StationFlownAfterTheTankerLeft_GoesOnInItsOwnMission(bool tankerFirst)
        {
            void Tanker() => Commit("tanker", Rec("docked", 3000, 3100), Rec("tanker-home", 3100, 3500, 77u));
            void Station() => Commit("station", Rec("station-up", 100, 5000));
            if (tankerFirst) { Tanker(); Station(); }
            else { Station(); Tanker(); }

            Assert.Equal(("station", "station-up", "station"), Goes());
            // Owner rule (design 5.4): a vessel of one saved mission goes on in that mission.
            Assert.Equal(("tanker", "tanker-home", "tanker"), Goes(77u));
        }

        // catches: an undone docking (flown again or rewound) still deciding where the ship goes on.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARecordingThatNoLongerCounts_DoesNotWin(bool retired)
        {
            Commit("station", Rec("station-up", 100, 900));
            Commit("tanker", Rec("docked", 3000, 3100), Rec("other", 3100, 3200, 78u));
            Commit("late", Rec("again", 3000, 3050, 77u));
            ParsekScenario scenario = InstallScenario();
            Assert.Equal(("tanker", "docked", "tanker"), Goes());

            if (retired)
                scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "docked" });
            else
                scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
                    { OldRecordingId = "docked", NewRecordingId = "again" });
            scenario.BumpSupersedeStateVersion();
            Assert.Equal(("station", "station-up", "station"), Goes());
        }

        // Ranked, not refused: alone, it is found as before.
        [Fact]
        public void ARecordingThatNoLongerCounts_StillAnswersWhenItIsTheOnlyOne()
        {
            Commit("tanker", Rec("docked", 3000, 3100));
            InstallScenario().RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "docked" });
            Assert.Equal(("tanker", "docked", "tanker"), Goes());
        }

        // catches: a vessel put back before its latest recording going on in it, over its own future.
        [Fact]
        public void ARecordingAheadOfTheClock_IsPassedOver()
        {
            Commit("tanker", Rec("docked", 3000, 3100));
            Commit("station", Rec("station-up", 100, 900));
            Assert.Equal(("station", "station-up", "station"), Goes(now: 1000));
            Assert.Equal((null, null), (Goes(now: 50).restore, Goes(now: 50).rec));
            Assert.Equal("tanker", Goes(now: double.NaN).restore);
        }

        // catches: a forecast orbit counted as time the vessel was recorded.
        [Fact]
        public void APredictedTail_DoesNotCountAsRecorded()
        {
            Recording up = Rec("station-up", 100, 900);
            up.OrbitSegments.Add(new OrbitSegment { startUT = 900, endUT = 9000, bodyName = "Kerbin", isPredicted = true });
            up.ExplicitEndUT = 9000;
            Commit("tanker", Rec("docked", 3000, 3100));
            Commit("station", up);
            Assert.Equal(("tanker", "docked", "tanker"), Goes());
        }

        [Fact]
        public void SameEnd_OrNoEndAtAll_TheOneSavedLaterGoesOn()
        {
            Commit("first", Rec("a", 100, 900));
            Commit("second", Rec("b", 200, 900));
            Assert.Equal(("second", "b", "second"), Goes());

            RecordingStore.ResetForTesting();
            Commit("first", Rec("a", 100, double.NaN));
            Commit("second", Rec("b", 200, double.NaN));
            Assert.Equal(("second", "b", "second"), Goes());

            RecordingStore.ResetForTesting();
            Commit("first", Rec("a", 100, 900));
            Commit("second", Rec("b", 200, double.NaN));
            Assert.Equal(("first", "a", "first"), Goes());
        }

        // A relaunch of the same craft shares the pid: its mission is not the vessel's.
        [Fact]
        public void AnotherLaunchOfTheSameCraft_DoesNotCount()
        {
            Commit("mine", Rec("a", 100, 900));
            Commit("relaunch", Rec("b", 2000, 3000, Pid, OtherLaunch));
            Assert.Equal(("mine", "a", "mine"), Goes());
            Assert.Equal(("relaunch", "b", "relaunch"), Goes(launch: OtherLaunch));
        }

        // The switch consume asks a wider question than the restore (the ship may be on its way
        // to a recording no restore takes): it keeps its answer when the restore has none.
        [Fact]
        public void Matcher_KeepsItsAnswerWhereNoRecordingCanBeContinued()
        {
            Recording a = Rec("a", 100, 900), b = Rec("b", 200, 1900);
            a.TerminalStateValue = b.TerminalStateValue = TerminalState.Recovered;
            Commit("first", a).ActiveRecordingId = null;
            Commit("second", b).ActiveRecordingId = null;
            Assert.Equal((null, null, "first"), Goes());
        }

        // The save of lane RDK-8: its three missions all recorded the Station, the tanker docked last.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RealSave_TheTankersMissionGoesOn_InEitherOrderOfTheList(bool reversed)
        {
            List<RecordingTree> trees = FixtureCorpus.HarnessScenarioNode("bdock-second-dock-recorded")
                .GetNodes("RECORDING_TREE").Select(RecordingTree.Load).ToList();
            Assert.Equal(3, trees.Count);
            if (reversed)
                trees.Reverse();
            foreach (RecordingTree tree in trees)
            {
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            string launch = trees.Single(x => x.Recordings.ContainsKey("30b49a24c3214903aa9e1f61a1f3b258"))
                .Recordings["30b49a24c3214903aa9e1f61a1f3b258"].RecordedVesselGuid;
            Assert.Equal(("ac9641d6642c4853aaed10f8054995a5", "30b49a24c3214903aa9e1f61a1f3b258",
                "ac9641d6642c4853aaed10f8054995a5"), Goes(Pid, launch, double.NaN));
            Assert.Contains(log, l => l.Contains("3 saved missions recorded pid="));
        }

        [Fact]
        public void TwoMissions_AreNamedInTheLog_OneIsNot()
        {
            Commit("tanker", Rec("docked", 3000, 3100));
            Goes();
            Assert.DoesNotContain(log, l => l.Contains("saved missions recorded pid="));

            Commit("station", Rec("station-up", 100, 900));
            Goes();
            Assert.Contains(log, l => l.Contains("[Flight]") && l.Contains("2 saved missions recorded pid=3620499050")
                && l.Contains("tree=tanker rec=docked end=3100 goes on") && l.Contains("tree=station rec=station-up end=900"));
        }
    }
}
