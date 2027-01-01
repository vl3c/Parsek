using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch of a flight saved as several missions (docs/dev/design-mission-rewatch.md 17): the
    /// launch's mission is asked, entered and watched as the whole flight, and a later part says where its
    /// launch is.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchJoinedFlightTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionRewatchJoinedFlightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResetStores();
            MissionFlightTests.Commit(MissionFlightTests.Part("A", 0.0, 900.0, launched: true),
                MissionFlightTests.Part("B", 1000.0, 1100.0), MissionFlightTests.Part("C", 1100.0, 1200.0),
                OtherShip());
        }

        private static RecordingTree OtherShip()
        {
            RecordingTree tree = MissionFlightTests.Part("Other", 5000.0, 5100.0, launched: true);
            foreach (Recording rec in tree.Recordings.Values)
            {
                rec.VesselPersistentId = 701;
                rec.RecordedVesselGuid = "730a0309b6ae43f39f05d4485eaad4da";
            }
            return tree;
        }

        public void Dispose()
        {
            ResetStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetStores()
        {
            RewatchSession.ResetForTesting();
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            JoinedFlight.ResetForTesting();
        }

        private static RewatchEntryVerdict Evaluate(string treeId, out Recording root)
        {
            GameScenes scene = HighLogic.LoadedScene;
            string folder = HighLogic.SaveFolder;
            try
            {
                HighLogic.LoadedScene = GameScenes.SPACECENTER;
                HighLogic.SaveFolder = "";
                return RewatchSession.EvaluateEntryForTree(treeId, out root, isStart: true);
            }
            finally
            {
                HighLogic.LoadedScene = scene;
                HighLogic.SaveFolder = folder;
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheLaunchsMission_IsTheWholeFlight_OnOneRowAndOnSeparateRows(bool separateRows)
        {
            if (separateRows)
                MissionStore.FindOriginalMission("B").LoopPlayback = true;
            Assert.Equal(!separateRows, MissionFlight.TreeIdOf(MissionStore.FindOriginalMission("A")) == "A+B+C");
            Assert.Equal("A+B+C", MissionFlight.RewatchedTreeId("A"));
            Assert.Equal("Other", MissionFlight.RewatchedTreeId("Other"));
            Evaluate("A", out Recording root);
            Assert.Equal("A-rec", root.RecordingId);
        }

        [Fact]
        public void ALaterPart_SaysWhereItsLaunchIs_AndAShipParsekNeverSawLaunch_DoesNot()
        {
            MissionStore.FindOriginalMission("B").LoopPlayback = true;
            string name = MissionStore.FindOriginalMission("A").Name;
            foreach (string part in new[] { "B", "C" })
            {
                RewatchEntryVerdict verdict = Evaluate(part, out Recording root);
                Assert.False(verdict.Allowed);
                Assert.Equal(part + "-rec", root.RecordingId);
                Assert.Equal(RewindLauncher.LaterPartReason(name), verdict.Hover);
            }
            Recording other = RecordingStore.CommittedRecordings.Single(r => r.TreeId == "Other");
            other.LaunchSiteName = null;
            other.StartSituation = "Landed";
            Assert.Equal(RewindLauncher.FlewBeforeRecordingReason, RewindLauncher.WithoutLaunchReason(other));
        }

        [Fact]
        public void EveryPartsRecordings_AreMembersOfTheVisit_AndNoOtherMissions()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "A+B+C", "A-rec");
            foreach (string part in new[] { "A", "B", "C", "A+B+C" })
                Assert.True(RewatchSession.IsWatchingMission(part));
            Assert.False(RewatchSession.IsWatchingMission("Other"));
            Assert.Equal("A+B+C", RewatchHooks.CallVisitMissionTreeId());
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                Assert.Equal(rec.TreeId != "Other", RewatchMissionOnly.IsMember("A+B+C", rec.TreeId));
        }

        // The end approach counts down to this line's end, so the seam is no end.
        [Fact]
        public void TheShipsLine_EndsAtTheFlightsEnd_NotAtTheFirstPartsOne()
        {
            foreach (string id in new[] { "A-rec", "B-rec", "C-rec" })
                Assert.Equal(1200.0, RewatchSession.BuildWatchedLineEndCore("A+B+C", id).EndUT, 3);
            Assert.Equal(900.0, RewatchSession.BuildWatchedLineEndCore("A", "A-rec").EndUT, 3);
        }
    }
}
