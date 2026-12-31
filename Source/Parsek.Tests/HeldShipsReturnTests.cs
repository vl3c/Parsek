using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A held ship that comes over a load comes back once and whole: its own old recording does not
    /// spawn a second one beside the hold, and a ship no saved flight uses any more has its kerbals.
    /// </summary>
    [Collection("Sequential")]
    public class HeldShipsReturnTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string CraftGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string SpawnGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string OtherGuid = "dddddddddddddddddddddddddddddddd";
        private const uint CraftPid = 100u;
        private const uint SpawnPid = 777u;
        private readonly HighLogic priorHighLogic = HighLogic.fetch;

        public HeldShipsReturnTests() { Reset(); }

        public void Dispose()
        {
            Reset();
            HighLogic.fetch = priorHighLogic;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RewindContext.SetRewindSaveInventory(null);
            RewindContext.SetHistoricalSpawnKeepRecordingIds(null);
            RewindContext.SetRewindMaterializeRecordingIds(null);
        }

        // ---- one ship, brought back once ----

        // The station's recording R1 (900 to 950) ended in a real ship Parsek spawned as 777. A rewind to
        // 1000 holds it for a dock at 5000. Then a rewind to a launch at 3000 whose save, written earlier
        // in real time, has never heard of R1.
        private static Recording CommitStation(double endUT = 950)
        {
            var tree = new RecordingTree { Id = "t1", TreeName = "Station", RootRecordingId = "R1" };
            var rec = new Recording
            {
                RecordingId = "R1", TreeId = "t1", VesselName = "Station",
                VesselPersistentId = CraftPid, RecordedVesselGuid = CraftGuid,
                ExplicitStartUT = 900, ExplicitEndUT = endUT, TerminalStateValue = TerminalState.Orbiting,
                SpawnedVesselPersistentId = SpawnPid, VesselSpawned = true,
            };
            tree.Recordings["R1"] = rec;
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddCommittedInternal(rec);
            return rec;
        }

        private static RewindVesselHold.Hold StationHold(
            uint pid = SpawnPid, string guid = SpawnGuid, double heldAtUT = 1000)
        {
            var copy = new ConfigNode("VESSEL");
            copy.AddValue("pid", guid);
            copy.AddValue("persistentId", pid.ToString());
            copy.AddValue("name", "Station");
            return new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry
                    { Pid = pid, LaunchGuid = guid, FirstClaimUT = 5000, Evidence = ReFlyInvokeHold.EvidenceChanges, RecordingId = "F" },
                VesselName = "Station", Snapshot = copy, HeldAtUT = heldAtUT,
            };
        }

        private static RewindSpawnScope.RewindSaveInventory SaveWithoutTheStation()
        {
            var inventory = new RewindSpawnScope.RewindSaveInventory { HasParsekScenario = true, ClockUT = 3000 };
            inventory.KnownRecordingIds.Add("another-flight");
            return inventory;
        }

        private static bool PlainRewindBringsItBackByItsRecording(params RewindVesselHold.Hold[] holds) =>
            PlainRewindBringsItBackByItsRecording(null, holds);

        private static bool PlainRewindBringsItBackByItsRecording(
            RewindVesselHold.Hold savesOwnHold, RewindVesselHold.Hold[] holds)
        {
            string savedHolds = "";
            if (savesOwnHold != null)
            {
                var node = new ConfigNode("SCENARIO");
                RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { savesOwnHold }, "test");
                RewindVesselHold.SaveInto(node);
                savedHolds = node.GetNode(RewindVesselHold.NodeName).ToString();
            }
            RewindVesselHold.Replace(holds.ToList(), "test");
            string save = Path.Combine(Path.GetTempPath(), "parsek_held_return_" + Guid.NewGuid().ToString("N") + ".sfs");
            try
            {
                File.WriteAllText(save,
                    "GAME\n{\n  SCENARIO\n  {\n    name = ParsekScenario\n    RECORDING_TREE\n    {\n      id = t9\n"
                    + "      RECORDING\n      {\n        recordingId = another-flight\n      }\n    }\n"
                    + savedHolds + "\n  }\n"
                    + "  FLIGHTSTATE\n  {\n    UT = 3000\n  }\n}\n");
                RewindLauncher.PreProcessRewindSave(
                    save, new HashSet<string>(), RewindSpawnScope.ResolveRewindStripSpawnedPids, 0);
            }
            finally { File.Delete(save); }
            bool latched = RewindContext.RewindMaterializeRecordingIds?.Contains("R1") == true;
            bool kept = RewindContext.RewindHistoricalSpawnKeepRecordingIds?.Contains("R1") == true;
            Assert.NotEqual(latched, kept);
            return latched;
        }

        [Fact]
        public void PlainRewind_AShipItsHoldBringsOver_IsNotSpawnedByItsRecordingToo()
        {
            CommitStation();
            Assert.False(PlainRewindBringsItBackByItsRecording(StationHold()));
        }

        // The save was written while the ship was held, and the session has no hold of it any more: the load takes
        // the save's. catches: the hold and the ship's own recording both bringing it.
        [Fact]
        public void PlainRewind_AShipHeldInTheRewindSaveItself_IsNotSpawnedByItsRecordingToo()
        {
            CommitStation();
            Assert.False(PlainRewindBringsItBackByItsRecording(StationHold(), new RewindVesselHold.Hold[0]));
        }

        [Fact]
        public void PlainRewind_WithNoHoldOfThatShip_ItsRecordingBringsItBackAsBefore()
        {
            CommitStation();
            Assert.True(PlainRewindBringsItBackByItsRecording());
            Assert.True(PlainRewindBringsItBackByItsRecording(StationHold(pid: CraftPid, guid: OtherGuid)));
            // Held after the landing: that hold stays behind.
            Assert.True(PlainRewindBringsItBackByItsRecording(StationHold(heldAtUT: 4000)));
        }

        [Theory]
        [InlineData(950.0, false)]
        // Still under way at the landing: its ghost plays on from there.
        [InlineData(4000.0, true)]
        public void ReFlyWorld_AShipItsHoldBringsOver_IsNotSpawnedByItsRecordingToo(double endUT, bool replays)
        {
            CommitStation(endUT);
            RewindVesselHold.Hold hold = StationHold();
            hold.Carried = true;
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
            RewindSpawnScope.RewindSaveInventory inventory = SaveWithoutTheStation();
            inventory.NoteHeldShips(RewindVesselHold.CarriedShips(), 3000);
            RewindSpawnScope.RewindMaterializePlan plan = RewindSpawnScope.ResolveRestoredWorldPlan(
                RecordingStore.CollectAllCommittedRecordings(), 3000, inventory, null, null, null, null, "test");
            Assert.Equal(replays, plan.LatchRecordingIds.Contains("R1"));
        }

        // ---- the kerbals of a ship that is put back ----

        // The station's own launch left Jeb aboard, so its recording reserves him with no end.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AReturnedStation_KeepsTheKerbalItsOwnFlightLeftAboard(bool heFliesAnotherShipLater)
        {
            var module = new KerbalsModule();
            LedgerOrchestrator.SetKerbalsForTesting(module);
            RetiredStandInTests.Flight("S", 900, 950, Jeb, null, KerbalEndState.Aboard);
            if (heFliesAnotherShipLater)
                RetiredStandInTests.Flight("L", 4000, 4100, Jeb, null, KerbalEndState.Aboard);
            Recording station = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "S");
            station.VesselPersistentId = CraftPid;
            station.RecordedVesselGuid = CraftGuid;
            KerbalRoster roster = RetiredStandInTests.StockRoster(Jeb);
            var rows = new List<GameAction>();
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                rows.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions(rec.RecordingId, rec.StartUT, rec.EndUT));
            module.Reset();
            module.PrePass(rows, 3200);
            foreach (GameAction row in rows) module.ProcessAction(row);
            module.PostWalk();
            Assert.Equal(UnrecordedWorldVessels.CrewFact.Reserved, ParsekScenario.ReadCrewFact(roster, Jeb, false, 3000));

            RewindVesselHold.Hold hold = StationHold(CraftPid, CraftGuid);
            hold.Snapshot.AddNode("PART").AddValue("crew", Jeb);
            UnrecordedWorldVessels.CopyDecision copy = UnrecordedWorldVessels.DecideReturn(
                CapturedWorldVessel.FromVesselNode(hold.Snapshot, false),
                name => ParsekScenario.ReadCrewFact(roster, name, false, 3000),
                _ => false,
                name => RewindVesselHold.FliesOnAnotherShipLater(
                    name, hold, 3000, rows, RecordingStore.CommittedRecordings));
            Assert.Equal(heFliesAnotherShipLater ? 1 : 0, copy.StrippedCrew.Count);
        }
    }
}
