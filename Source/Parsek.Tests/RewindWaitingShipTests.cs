using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REWIND-BETWEEN-TWO-FLIGHTS-OF-A-SHIP-SHOWS-NOTHING: a plain rewind to between two committed
    /// flights of one ship leaves the ship in the rewind save for the vessel hold, which takes it out
    /// of the world and draws it until its next flight starts. The strip took it one step earlier, so
    /// nothing was drawn. Numbers of the seen case: lane TSD-2, ship 'Jumping Flea' pid 2905720181,
    /// flights [185835..185849.8] and [185960.3..186010], a mission between them rewound to 185900.6.
    /// </summary>
    [Collection("Sequential")]
    public class RewindWaitingShipTests : IDisposable
    {
        private const uint ShipPid = 2905720181u;
        private const string ShipGuid = "41cefb38829946cb86c33341b7c8555e";
        private const string OtherGuid = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        private const uint PadPid = 1310464284u;
        private const string PadGuid = "d7c7968d91e6439a826a490a48666942";
        private const uint SpawnPid = 897206243u;
        private const string SpawnGuid = "0f1e2d3c4b5a69788796a5b4c3d2e1f0";
        private const double SaveUT = 185900.6;
        private const double AdjustedUT = SaveUT - RecordingStore.RewindToLaunchLeadTimeSeconds;

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RewindWaitingShipTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rws_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        // ---- Fixture ----

        /// <summary>
        /// One flight of the ship. A flight that ended without a rewind is adoption-stamped: its
        /// ship stands in the world under the pid it flew.
        /// </summary>
        private static Recording Flight(
            string id, double startUT, double endUT, string treeId = null,
            uint pid = ShipPid, string guid = ShipGuid, uint spawnedPid = ShipPid,
            TerminalState terminal = TerminalState.Orbiting)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Jumping Flea",
                TreeId = treeId ?? "tree-" + id,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                SpawnedVesselPersistentId = spawnedPid,
                VesselSpawned = spawnedPid != 0,
                TerminalStateValue = terminal,
            };
        }

        /// <summary>A later flight of the ship marks the end spawn of the flight it took over.</summary>
        private static void TakeOver(Recording earlier, Recording later)
        {
            earlier.TerminalSpawnSupersededByRecordingId = later.RecordingId;
        }

        private static void Commit(params Recording[] recs)
        {
            var trees = new Dictionary<string, RecordingTree>();
            foreach (var r in recs)
            {
                if (!trees.TryGetValue(r.TreeId, out var tree))
                    trees[r.TreeId] = tree = new RecordingTree
                    { Id = r.TreeId, TreeName = r.VesselName, RootRecordingId = r.RecordingId };
                tree.AddOrReplaceRecording(r);
            }
            foreach (var tree in trees.Values)
                RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (var r in recs)
                RecordingStore.AddRecordingWithTreeForTesting(r);
        }

        private static string VesselNode(string name, uint pid, string guid)
        {
            return "  VESSEL\n  {\n" + (guid != null ? "    pid = " + guid + "\n" : "") +
                "    name = " + name + "\n    persistentId = " + pid + "\n  }\n";
        }

        private string WriteSave(string shipGuid = ShipGuid, uint shipPid = ShipPid, double saveUT = SaveUT)
        {
            string path = Path.Combine(tempDir, "parsek_rw_waiting.sfs");
            File.WriteAllText(path,
                "FLIGHTSTATE\n{\n  UT = " + saveUT.ToString("R", CultureInfo.InvariantCulture) + "\n" +
                VesselNode("Jumping Flea", shipPid, shipGuid) +
                VesselNode("Pad Ship", PadPid, PadGuid) + "}\n");
            return path;
        }

        /// <summary>The plain rewind's own save pass, with the resolvers the launcher gives it.</summary>
        private static List<string> Rewind(string sfs)
        {
            RewindLauncher.PreProcessRewindSave(
                sfs, RewindSpawnScope.RewindOwnerStrip.FromNames(new HashSet<string> { "Pad Ship" }),
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds,
                RewindSpawnScope.ResolveRewindClaimedVesselPids);
            var pids = new List<string>();
            foreach (var v in ConfigNode.Load(sfs).GetNode("FLIGHTSTATE").GetNodes("VESSEL"))
                pids.Add(v.GetValue("persistentId"));
            return pids;
        }

        /// <summary>The hold's own question over the ships the save keeps.</summary>
        private static List<ReFlyHoldEntry> HoldFinds(double rewindUT, params (uint, string)[] survivors)
        {
            return ReFlyInvokeHold.Classify(
                new List<(uint, string)>(survivors), null, RecordingStore.CommittedRecordings,
                new List<GameAction>(), new List<ReFlyInvokeHold.ChangeClaim>(), rewindUT,
                rec => RewindSpawnScope.WillReplayAfterRewind(rec, rewindUT), out _, out _);
        }

        private void AssertStripped(List<string> pidsInSave, uint pid = ShipPid)
        {
            Assert.DoesNotContain(pid.ToString(), pidsInSave);
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
            Assert.True(RewindContext.RewindQuicksaveVesselPids == null
                || !RewindContext.RewindQuicksaveVesselPids.Contains(pid));
            Assert.DoesNotContain(logLines, l => l.Contains("in the rewind save for the vessel hold"));
        }

        private void AssertLeftForTheHold(List<string> pidsInSave, uint pid = ShipPid, string guid = ShipGuid)
        {
            Assert.Contains(pid.ToString(), pidsInSave);
            Assert.Contains(pid, RewindContext.RewindQuicksaveVesselPids);
            var left = Assert.Single(RewindContext.RewindSaveInventory.LeftForHold);
            Assert.Equal(pid, left.Key);
            Assert.Equal(guid, left.Value);
            Assert.NotNull(ClaimedVesselHoldGhost.TryGetRewindSaveVessel(pid, guid));
        }

        // ---- The seen case ----

        [Fact]
        public void RewindBetweenTwoFlights_LeavesTheShipToTheHold_WhichFindsItsNextFlight()
        {
            var first = Flight("first", 185835.0, 185849.8);
            var second = Flight("second", 185960.34, 186010.0);
            TakeOver(first, second);
            Commit(first, second);

            AssertLeftForTheHold(Rewind(WriteSave()));

            // The load's launch-identity strip leaves it alone, so it reaches the hold.
            Assert.False(ParsekScenario.ShouldStripVesselForRecordings(
                ShipPid, ShipGuid, Vessel.Situations.ORBITING, new List<Recording> { first, second },
                matchSource: true, skipPrelaunch: false, requireWhitelist: false,
                preExistingWhitelist: RewindContext.RewindQuicksaveVesselPids, out _, out _));
            var hold = Assert.Single(HoldFinds(AdjustedUT, (ShipPid, ShipGuid)));
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, hold.Evidence);
            Assert.Equal(185960.34, hold.FirstClaimUT, 6);

            // Both flights' spawn state resets as after the strip, so the second flight's end
            // spawns the ship and the first one's stays handed over to it.
            Assert.Null(RewindContext.RewindHistoricalSpawnKeepRecordingIds);
            RewindLauncher.ResetAllPlaybackState(RewindContext.RewindHistoricalSpawnKeepRecordingIds);
            Assert.False(first.VesselSpawned);
            Assert.False(second.VesselSpawned);
            Assert.Equal(0u, second.SpawnedVesselPersistentId);
            Assert.Equal("second", first.TerminalSpawnSupersededByRecordingId);
            Assert.Null(second.TerminalSpawnSupersededByRecordingId);

            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("leave spawned pid=2905720181 of 'Jumping Flea' (id=first) in the rewind save for the vessel hold")
                && l.Contains("its flight first is over (endUT=185849.8)")
                && l.Contains("its next one second is still ahead (startUT=185960.3)"));
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope: adjustedUT=")
                && l.Contains("stripPids=0") && l.Contains("leftForHoldPids=1"));
        }

        [Fact]
        public void LaterFlightOfTheSameMissionTree_LeavesTheShipToo()
        {
            var first = Flight("first", 185835.0, 185849.8, "treeA");
            var second = Flight("second", 185960.34, 186010.0, "treeA");
            TakeOver(first, second);
            Commit(first, second);
            AssertLeftForTheHold(Rewind(WriteSave()));
        }

        [Fact]
        public void ThreeFlights_TheNextOneIsTheFirstClaim()
        {
            var first = Flight("first", 185835.0, 185849.8);
            var second = Flight("second", 185960.34, 186010.0);
            var third = Flight("third", 186100.0, 186200.0);
            TakeOver(first, second);
            TakeOver(second, third);
            Commit(first, second, third);

            AssertLeftForTheHold(Rewind(WriteSave()));
            var hold = Assert.Single(HoldFinds(AdjustedUT, (ShipPid, ShipGuid)));
            Assert.Equal(185960.34, hold.FirstClaimUT, 6);
        }

        [Theory]
        [InlineData(TerminalState.Recovered)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Landed)]
        public void HoweverTheLaterFlightEnds_TheShipIsLeft(TerminalState ending)
        {
            var first = Flight("first", 185835.0, 185849.8);
            var second = Flight("second", 185960.34, 186010.0, terminal: ending,
                spawnedPid: ending == TerminalState.Landed ? ShipPid : 0u);
            TakeOver(first, second);
            Commit(first, second);
            AssertLeftForTheHold(Rewind(WriteSave()));
        }

        [Fact]
        public void ShipSpawnedAtItsFirstFlightsEndUnderANewPid_ThenFlown_IsLeft()
        {
            // An earlier rewind: the first flight's end spawned the ship with a pid of its own,
            // and that vessel was flown on.
            var first = Flight("first", 185835.0, 185849.8, spawnedPid: SpawnPid);
            var second = Flight("second", 185960.34, 186010.0, pid: SpawnPid, guid: SpawnGuid, spawnedPid: SpawnPid);
            TakeOver(first, second);
            Commit(first, second);
            AssertLeftForTheHold(Rewind(WriteSave(SpawnGuid, SpawnPid)), SpawnPid, SpawnGuid);
        }

        [Fact]
        public void FirstFlightThatEndedInsideTheLeadTime_IsOverInTheSavesWorld()
        {
            // Its end lies between the landing and the save's own clock: the save holds the ship
            // as that flight left it.
            var first = Flight("first", 185835.0, SaveUT - 5.0);
            var second = Flight("second", 185960.34, 186010.0);
            TakeOver(first, second);
            Commit(first, second);
            AssertLeftForTheHold(Rewind(WriteSave()));
        }

        // A ship flown there without a recording, so that no flight of it is over at the rewind.
        [Theory]
        [InlineData(ShipPid)]  // its flight ended with the ship standing in the world
        [InlineData(0u)]       // its flight ended with the ship gone
        public void ShipWhoseFirstRecordedFlightIsAhead_IsLeftAndHeldUntilThatFlight(uint spawnedPid)
        {
            var only = Flight("only", 185960.34, 186010.0, spawnedPid: spawnedPid);
            Commit(only);
            List<string> pids = Rewind(WriteSave());

            Assert.Contains(ShipPid.ToString(), pids);
            Assert.Contains(ShipPid, RewindContext.RewindQuicksaveVesselPids);
            var hold = Assert.Single(HoldFinds(AdjustedUT, (ShipPid, ShipGuid)));
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, hold.Evidence);
            Assert.Equal(185960.34, hold.FirstClaimUT, 6);

            RewindLauncher.ResetAllPlaybackState(RewindContext.RewindHistoricalSpawnKeepRecordingIds);
            Assert.False(only.VesselSpawned);
            Assert.Equal(0u, only.SpawnedVesselPersistentId);
            if (spawnedPid == 0)
                return; // no strip route names it, so there is nothing to leave
            AssertLeftForTheHold(pids);
            Assert.Contains(logLines, l => l.Contains("in the rewind save for the vessel hold: "
                + "it was there with no flight of it recorded yet and its next one only is still ahead (startUT=185960.3)"));
        }

        [Fact]
        public void RewindToBeforeTheFirstOfTwoFlights_LeavesTheShipForTheFirst()
        {
            var first = Flight("first", 185950.0, 185955.0);
            var second = Flight("second", 185960.34, 186010.0);
            TakeOver(first, second);
            Commit(first, second);
            AssertLeftForTheHold(Rewind(WriteSave()));
            var hold = Assert.Single(HoldFinds(AdjustedUT, (ShipPid, ShipGuid)));
            Assert.Equal(185950.0, hold.FirstClaimUT, 6);
        }

        // ---- The mirror cases: the strip stays ----

        [Fact]
        public void FirstFlightThatEndedInsideTheLeadTime_AndReplaysAfterAnEarlierRewind_StaysStripped()
        {
            var first = Flight("first", 185835.0, SaveUT - 5.0);
            var second = Flight("second", 185960.34, 186010.0);
            TakeOver(first, second);
            Commit(first, second);
            PlaybackScopeTracker.NotePlayhead("first", 185800.0, 185835.0);

            AssertStripped(Rewind(WriteSave()));
            Assert.Contains(logLines, l => l.Contains("is not left to the vessel hold")
                && l.Contains("its ghost goes on from there: first"));
        }

        [Fact]
        public void FirstRecordedFlightThatBeganInTheSavesWorld_StaysStripped()
        {
            // It starts in the lead time, before the save's own clock: that flight may have made the
            // ship, which then must not stand there before its launch.
            var only = Flight("only", SaveUT - 5.0, 186010.0);
            Commit(only);
            AssertStripped(Rewind(WriteSave()));
            Assert.Contains(logLines, l => l.Contains(
                "is not left to the vessel hold: no flight of it is over and its first one has begun in the save's world"));
        }

        [Fact]
        public void RewindIntoTheFirstFlight_StaysStripped()
        {
            var first = Flight("first", 185835.0, 185920.0);
            var second = Flight("second", 185960.34, 186010.0);
            TakeOver(first, second);
            Commit(first, second);
            AssertStripped(Rewind(WriteSave()));
            Assert.Contains(logLines, l => l.Contains("a flight of it is under way: first"));
        }

        [Fact]
        public void RewindIntoTheSecondFlight_IsNeverLeftForTheHold()
        {
            var first = Flight("first", 185835.0, 185849.8);
            var second = Flight("second", 185860.0, 186010.0);
            TakeOver(first, second);
            Commit(first, second);
            Rewind(WriteSave());
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
        }

        [Fact]
        public void RewindToAfterBothFlights_KeepsTheShipAsHistory()
        {
            var first = Flight("first", 185735.0, 185749.8);
            var second = Flight("second", 185760.0, 185800.0);
            TakeOver(first, second);
            Commit(first, second);
            List<string> pids = Rewind(WriteSave());
            Assert.Contains(ShipPid.ToString(), pids);
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
            Assert.Empty(HoldFinds(AdjustedUT, (ShipPid, ShipGuid)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(OtherGuid)]
        public void ShipOfUnknownOrOtherLaunch_IsNeverLeftForTheHold(string saveGuid)
        {
            // The hold matches by launch id, so a ship it could not match is not handed to it.
            var first = Flight("first", 185835.0, 185849.8);
            var second = Flight("second", 185960.34, 186010.0);
            TakeOver(first, second);
            Commit(first, second);
            Rewind(WriteSave(saveGuid));
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
        }

        [Fact]
        public void EarlyCopyWhoseSpawningFlightIsStillAhead_StaysStripped()
        {
            // The save holds a copy spawned by a flight that lies after the landing.
            var first = Flight("first", 185950.0, 185955.0, spawnedPid: SpawnPid);
            var second = Flight("second", 185960.34, 186010.0, pid: SpawnPid, guid: SpawnGuid, spawnedPid: SpawnPid);
            TakeOver(first, second);
            Commit(first, second);
            AssertStripped(Rewind(WriteSave(SpawnGuid, SpawnPid)), SpawnPid);
            Assert.Contains(logLines, l => l.Contains("the flight that spawns it is still ahead: first"));
        }

        [Fact]
        public void TheOwnersOwnLaterFlight_DoesNotLeaveTheOwner()
        {
            // The rewind takes back the launch itself, whatever else of that ship is still ahead.
            var padFlight = Flight("pad", 185960.34, 186010.0, pid: PadPid, guid: PadGuid, spawnedPid: PadPid);
            Commit(padFlight);
            Assert.DoesNotContain(PadPid.ToString(), Rewind(WriteSave()));
        }

        // ---- The question itself ----

        private static RewindSpawnScope.RewindSaveInventory Inventory(string guid = ShipGuid)
        {
            var game = new ConfigNode("GAME");
            var flightState = game.AddNode("FLIGHTSTATE");
            var v = flightState.AddNode("VESSEL");
            v.AddValue("pid", guid);
            v.AddValue("name", "Jumping Flea");
            v.AddValue("persistentId", ShipPid.ToString(CultureInfo.InvariantCulture));
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, flightState);
            inventory.ClockUT = SaveUT;
            return inventory;
        }

        [Fact]
        public void AFlightAReFlyReplaced_NeitherEndsNorContinuesTheShip()
        {
            var first = Flight("first", 185835.0, 185849.8);
            var second = Flight("second", 185960.34, 186010.0);
            var both = new List<Recording> { first, second };
            Assert.True(RewindSpawnScope.TryFindShipWaitingForLaterFlight(
                ShipPid, Inventory(), both, AdjustedUT, out var ship, out _));
            Assert.Same(first, ship.Ended);
            Assert.Same(second, ship.Ahead);

            // The effective set lacks a replaced flight.
            Assert.False(RewindSpawnScope.TryFindShipWaitingForLaterFlight(
                ShipPid, Inventory(), new List<Recording> { first }, AdjustedUT, out _, out _));
            Assert.True(RewindSpawnScope.TryFindShipWaitingForLaterFlight(
                ShipPid, Inventory(), new List<Recording> { second }, AdjustedUT, out ship, out _));
            Assert.Null(ship.Ended);
            Assert.Same(second, ship.Ahead);
        }

        [Fact]
        public void UnknownLandingOrShipNotInTheSave_AnswersNo()
        {
            var both = new List<Recording> { Flight("first", 185835.0, 185849.8), Flight("second", 185960.34, 186010.0) };
            Assert.False(RewindSpawnScope.TryFindShipWaitingForLaterFlight(
                ShipPid, Inventory(), both, double.NaN, out _, out _));
            Assert.False(RewindSpawnScope.TryFindShipWaitingForLaterFlight(
                PadPid, Inventory(), both, AdjustedUT, out _, out _));
            Assert.False(RewindSpawnScope.TryFindShipWaitingForLaterFlight(
                ShipPid, null, both, AdjustedUT, out _, out _));
        }

        // ---- The load's backstop ----

        private static ProtoVessel Proto(uint pid, string guid, string name)
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.persistentId = pid;
            pv.vesselID = new Guid(guid);
            pv.vesselName = name;
            return pv;
        }

        [Fact]
        public void Backstop_RemovesOnlyALeftShipTheHoldDidNotTake()
        {
            RewindSpawnScope.RewindSaveInventory inventory = Inventory();
            inventory.NoteLeftForHold(new[]
            {
                new RewindSpawnScope.WaitingShip { Pid = ShipPid, LaunchGuid = ShipGuid },
            });
            ProtoVessel pad = Proto(PadPid, PadGuid, "Pad Ship");

            // The hold took it: nothing to do, no warning.
            var world = new List<ProtoVessel> { pad };
            Assert.Equal(0, ParsekScenario.RemoveWaitingShipsTheHoldMissed(world, inventory));
            Assert.Single(world);
            Assert.DoesNotContain(logLines, l => l.Contains("was not held, removed"));

            // The hold missed it: removed, named in a warning, the other ship stays.
            world = new List<ProtoVessel> { Proto(ShipPid, ShipGuid, "Jumping Flea"), pad };
            Assert.Equal(1, ParsekScenario.RemoveWaitingShipsTheHoldMissed(world, inventory));
            Assert.Same(pad, Assert.Single(world));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("[RewindHold]")
                && l.Contains("was not held, removed: pid=2905720181 name='Jumping Flea'"));

            // Another launch of the craft under the same pid is not that ship.
            world = new List<ProtoVessel> { Proto(ShipPid, OtherGuid, "Jumping Flea") };
            Assert.Equal(0, ParsekScenario.RemoveWaitingShipsTheHoldMissed(world, inventory));
            Assert.Single(world);
            Assert.Equal(0, ParsekScenario.RemoveWaitingShipsTheHoldMissed(world, null));
        }
    }
}
