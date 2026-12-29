using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-29, "Keep all my alarms" (flight recorder design 14.1): after a
    /// Rewind, a Warp back or a Re-Fly the alarm list holds the alarms of the save it lands in
    /// and those the player has now, and an alarm whose ship is not back yet waits for it.
    /// </summary>
    [Collection("Sequential")]
    public class AlarmCarryTests : IDisposable
    {
        private const uint CraftPid = 2708531065u;
        private const string LaunchA = "e8ba5ea6570c4b7f99b444c9dee51030";
        private const string LaunchB = "0c1d2e3f4a5b4c6d8e7f901234567890";
        private const string Respawn = "11112222333344445555666677778888";
        private readonly List<string> logLines = new List<string>();

        public AlarmCarryTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            AlarmShipLinks.ResetForTesting();
            SpawnIdentityMap.Clear();
        }

        public void Dispose()
        {
            AlarmShipLinks.ResetForTesting();
            SpawnIdentityMap.Clear();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Alarm(uint id, double ut, uint vesselPid = 0u, string title = "alarm",
            bool rang = false, string type = "AlarmTypeRaw")
        {
            var n = new ConfigNode("ALARM");
            n.AddValue("type", type);
            n.AddValue("id", id);
            n.AddValue("title", title);
            n.AddValue("ut", ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            n.AddValue("triggered", rang);
            n.AddValue("actioned", rang);
            n.AddValue("vesselId", vesselPid);
            return n;
        }

        private static ConfigNode Clock(params ConfigNode[] alarms)
        {
            var clock = new ConfigNode("SCENARIO");
            clock.AddValue("name", "AlarmClockScenario");
            ConfigNode list = clock.AddNode("ALARMS");
            foreach (ConfigNode a in alarms)
                list.AddNode(a);
            clock.AddNode("SETTINGS").AddValue("defaultMapNodeMargin", "60");
            return clock;
        }

        private static AlarmWorld World(params (uint pid, string guid)[] ships)
        {
            var world = new AlarmWorld();
            foreach ((uint pid, string guid) in ships)
                world.Add(pid, guid);
            return world;
        }

        private static ConfigNode[] AlarmsOf(ConfigNode clock) => clock.GetNode("ALARMS").GetNodes("ALARM");

        private static ConfigNode AlarmOf(ConfigNode clock, uint id) =>
            AlarmsOf(clock).Single(a => a.GetValue("id") == id.ToString());

        private static AlarmCarry.MergeResult Merge(ConfigNode clock, AlarmCapture live, AlarmWorld landed,
            double landingUT = 1000.0, IReadOnlyList<AlarmShip> rows = null, IDictionary<uint, string> savedShips = null)
        {
            return AlarmCarry.Merge(clock, live, rows ?? new List<AlarmShip>(),
                savedShips ?? landed.GuidByPid, landed, landingUT);
        }

        private static AlarmCapture Capture(AlarmWorld world, params ConfigNode[] alarms) =>
            AlarmCarry.Capture(alarms, world, pid => null);

        // ---------------------------------------------------------------- the list

        [Fact]
        public void TheListIsTheSavesAndTheLiveOnes_EachOnce_AsItIsNow()
        {
            ConfigNode clock = Clock(Alarm(1, 2000, title: "deleted since"), Alarm(2, 3000, title: "old words"));
            AlarmCapture live = Capture(World(), Alarm(2, 3500, title: "new words"), Alarm(3, 9000, title: "set later"));

            AlarmCarry.MergeResult r = Merge(clock, live, World());

            Assert.Equal(new[] { "1", "2", "3" }, AlarmsOf(clock).Select(a => a.GetValue("id")));
            Assert.Equal("deleted since", AlarmOf(clock, 1).GetValue("title"));
            Assert.Equal("new words", AlarmOf(clock, 2).GetValue("title"));
            Assert.Equal("3500", AlarmOf(clock, 2).GetValue("ut"));
            Assert.Equal("set later", AlarmOf(clock, 3).GetValue("title"));
            Assert.Equal((1, 1, 1), (r.FromSave, r.Both, r.FromNow));
            // The alarm clock's settings and the rest of its node stay the save's.
            Assert.Equal("60", clock.GetNode("SETTINGS").GetValue("defaultMapNodeMargin"));
            Assert.Single(clock.GetNodes("ALARMS"));
        }

        [Fact]
        public void ASaveOlderThanTheAlarmClock_TakesTheLiveList()
        {
            var clock = new ConfigNode("SCENARIO");
            Merge(clock, Capture(World(), Alarm(3, 9000)), World());
            Assert.Equal("3", AlarmsOf(clock).Single().GetValue("id"));
        }

        [Fact]
        public void AnAlarmThatRang_IsArmedAgain_WhenItsTimeIsAheadOfTheLanding()
        {
            ConfigNode clock = Clock(Alarm(1, 500, rang: true), Alarm(4, 1010, rang: true));
            AlarmCapture live = Capture(World(), Alarm(2, 2000, rang: true), Alarm(3, 900, rang: true));

            AlarmCarry.MergeResult r = Merge(clock, live, World(), landingUT: 1000.0);

            Assert.Equal("True", AlarmOf(clock, 1).GetValue("triggered"));
            Assert.Equal("True", AlarmOf(clock, 3).GetValue("triggered"));
            Assert.Equal("False", AlarmOf(clock, 2).GetValue("triggered"));
            Assert.Equal("False", AlarmOf(clock, 2).GetValue("actioned"));
            // Rang in the lead time the rewind winds back: its moment comes again too.
            Assert.Equal("False", AlarmOf(clock, 4).GetValue("triggered"));
            Assert.Equal(2, r.ArmedAgain);
        }

        // ---------------------------------------------------------------- the ships

        [Fact]
        public void AnAlarmWhoseShipIsInTheLandedWorld_KeepsIt_UnderItsNumberThere()
        {
            ConfigNode clock = Clock();
            AlarmCapture live = Capture(World((77u, LaunchA)), Alarm(5, 5000, 77u));
            // The landed world holds the ship under another number.
            AlarmCarry.MergeResult r = Merge(clock, live, World((78u, LaunchA)));
            Assert.Equal("78", AlarmOf(clock, 5).GetValue("vesselId"));
            Assert.Equal(1, r.OnShip);
            Assert.Equal(LaunchA, r.Ships.Single().Guid);
        }

        [Fact]
        public void AnAlarmForAShipNotBackYet_Waits_AndNeverTakesAnotherLaunchOfTheCraft()
        {
            ConfigNode clock = Clock();
            AlarmCapture live = Capture(World((CraftPid, LaunchA)), Alarm(5, 5000, CraftPid, type: "AlarmTypeApoapsis"));
            // An older launch of the same craft stands in the landed world: same craft number.
            AlarmCarry.MergeResult r = Merge(clock, live, World((CraftPid, LaunchB)));

            Assert.Equal("0", AlarmOf(clock, 5).GetValue("vesselId"));
            Assert.Equal(1, r.Waiting);
            AlarmShip row = r.Ships.Single();
            Assert.Equal((5u, LaunchA, CraftPid), (row.AlarmId, row.Guid, row.Pid));
        }

        [Fact]
        public void AnAlarmOfTheSave_WhoseShipTheRewindTookOut_WaitsByTheShipTheSaveHeld()
        {
            ConfigNode clock = Clock(Alarm(6, 5000, CraftPid));
            AlarmCarry.MergeResult r = Merge(clock, new AlarmCapture(), World(),
                savedShips: new Dictionary<uint, string> { { CraftPid, LaunchA } });
            Assert.Equal("0", AlarmOf(clock, 6).GetValue("vesselId"));
            Assert.Equal(LaunchA, r.Ships.Single().Guid);
        }

        [Fact]
        public void ASecondRewind_KeepsAWaitingAlarmWaitingForTheSameShip()
        {
            // The save's own row, and the live list's row, both name the ship while vesselId is 0.
            var row = new AlarmShip { AlarmId = 6, Guid = LaunchA, Pid = CraftPid };
            ConfigNode clock = Clock(Alarm(6, 5000));
            AlarmCarry.MergeResult r = Merge(clock, new AlarmCapture(), World((9u, LaunchA)), rows: new[] { row });
            Assert.Equal("9", AlarmOf(clock, 6).GetValue("vesselId"));
            Assert.Equal(LaunchA, r.Ships.Single().Guid);

            AlarmShipLinks.Replace(new List<AlarmShip> { row }, "test");
            AlarmCapture live = Capture(World(), Alarm(6, 5000));
            Assert.Equal(LaunchA, live.Ships[6].Guid);
        }

        [Fact]
        public void AnAlarmWithNoShip_HasNoRow()
        {
            ConfigNode clock = Clock(Alarm(1, 5000));
            AlarmCarry.MergeResult r = Merge(clock, Capture(World(), Alarm(2, 6000)), World());
            Assert.Empty(r.Ships);
            Assert.Equal((0, 0), (r.OnShip, r.Waiting));
        }

        [Fact]
        public void AShipNoLongerLive_IsKnownByTheRecordingsOfItsNumber()
        {
            Recording a = new Recording { RecordingId = "a", VesselPersistentId = CraftPid, RecordedVesselGuid = LaunchA };
            Recording a2 = new Recording { RecordingId = "a2", VesselPersistentId = CraftPid, RecordedVesselGuid = LaunchA };
            Recording b = new Recording { RecordingId = "b", VesselPersistentId = CraftPid, RecordedVesselGuid = LaunchB };
            Recording other = new Recording { RecordingId = "c", VesselPersistentId = 5u, RecordedVesselGuid = LaunchB };

            Assert.Equal(LaunchA, AlarmCarry.RecordedShipGuid(CraftPid, null, new[] { a, a2, other }));
            // Two launches of one craft: nothing says which.
            Assert.Null(AlarmCarry.RecordedShipGuid(CraftPid, null, new[] { a, b }));
            // An alarm set on a replay in the Tracking Station names the ship it replays.
            Assert.Equal(LaunchB, AlarmCarry.RecordedShipGuid(999u, "b", new[] { a, b }));
        }

        [Fact]
        public void WithNoGuidKnown_OnlyANumberASpawnJoinsIsBelieved()
        {
            var ship = new AlarmShip { AlarmId = 1, Pid = CraftPid };
            Assert.Equal(CraftPid, AlarmShipLinks.FindShip(ship, CraftPid, World((CraftPid, LaunchA))));
            Assert.Equal(0u, AlarmShipLinks.FindShip(ship, 0u, World((CraftPid, LaunchA))));
            SpawnIdentityMap.Add(Respawn, LaunchA, CraftPid, null, null);
            SpawnIdentityMap.NoteVesselPid(Respawn, 4242u);
            Assert.Equal(4242u, AlarmShipLinks.FindShip(ship, 0u, World((4242u, Respawn))));
        }

        // ---------------------------------------------------------------- the return

        [Fact]
        public void WhenTheShipReturnsUnderNewIds_ItsAlarmPointsAtItAgain()
        {
            AlarmShipLinks.Replace(new List<AlarmShip>
            {
                new AlarmShip { AlarmId = 5, Guid = LaunchA, Pid = CraftPid },
                new AlarmShip { AlarmId = 6, Guid = LaunchB, Pid = 7u },
            }, "test");
            SpawnIdentityMap.Add(Respawn, LaunchA, CraftPid, null, null);
            var alarms = new Dictionary<uint, uint> { { 5, 0u }, { 6, 0u }, { 7, 123u } };

            Dictionary<uint, uint> changes = AlarmShipLinks.Relink(
                alarms, World((4242u, Respawn)), "spawn RespawnVessel", letGo: false);

            Assert.Equal(new Dictionary<uint, uint> { { 5, 4242u } }, changes);
            Assert.Contains(logLines, l => l.Contains("[Alarms]") && l.Contains("points at its ship again")
                && l.Contains("alarmId=5") && l.Contains("0 -> 4242"));
        }

        [Fact]
        public void WhenTheShipLeavesTheWorld_TheAlarmLetsGo_AfterTwoTicks()
        {
            AlarmShipLinks.Replace(new List<AlarmShip> { new AlarmShip { AlarmId = 5, Guid = LaunchA, Pid = 7u } }, "test");
            var alarms = new Dictionary<uint, uint> { { 5, 7u } };
            // A scene start fills the vessel list over more than one frame.
            Assert.Empty(AlarmShipLinks.Relink(alarms, World(), "tick", letGo: true));
            Assert.Empty(AlarmShipLinks.Relink(alarms, World((7u, LaunchA)), "tick", letGo: true));
            Assert.Empty(AlarmShipLinks.Relink(alarms, World(), "tick", letGo: true));
            Assert.Equal(0u, AlarmShipLinks.Relink(alarms, World(), "tick", letGo: true)[5]);
            // Another launch under the same number is let go of at once.
            Assert.Equal(0u, AlarmShipLinks.Relink(alarms, World((7u, LaunchB)), "tick", letGo: true)[5]);
            Assert.Empty(AlarmShipLinks.Relink(alarms, World((7u, LaunchB)), "spawn", letGo: false));
        }

        [Fact]
        public void ARowGoesWithItsAlarm()
        {
            AlarmShipLinks.Replace(new List<AlarmShip> { new AlarmShip { AlarmId = 5, Guid = LaunchA, Pid = 7u } }, "test");
            Assert.Empty(AlarmShipLinks.Relink(new Dictionary<uint, uint>(), World(), "tick", letGo: true));
            Assert.Equal(0, AlarmShipLinks.Count);
        }

        // ---------------------------------------------------------------- save and load

        private static ConfigNode ParsekNode(params AlarmShip[] rows)
        {
            var n = new ConfigNode("SCENARIO");
            n.AddValue("name", "ParsekScenario");
            AlarmShipLinks.Write(n, rows);
            return n;
        }

        [Fact]
        public void TheSpliceKeepsTheLandedFilesAlarmShips()
        {
            ConfigNode landed = ParsekNode(new AlarmShip { AlarmId = 5, Guid = LaunchA, Pid = 7u });
            ConfigNode session = ParsekNode(new AlarmShip { AlarmId = 8, Guid = LaunchB, Pid = 9u });
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(landed, session));
            Assert.Equal(5u, AlarmShipLinks.LoadFrom(landed).Single().AlarmId);

            ConfigNode bare = ParsekNode();
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(bare, session));
            Assert.Empty(AlarmShipLinks.LoadFrom(bare));
        }

        [Fact]
        public void EveryLoadTakesTheSavesAlarmShips()
        {
            foreach (LoadKind kind in Enum.GetValues(typeof(LoadKind)))
                Assert.Equal(LoadReconcileAction.Save,
                    LoadReconcilePolicy.Decide(kind, LoadStateCategory.AlarmShips).Action);
        }

        [Fact]
        public void AnUnreadableRow_IsSkipped()
        {
            ConfigNode n = ParsekNode(new AlarmShip { AlarmId = 5, Guid = LaunchA, Pid = 7u });
            n.GetNode(AlarmShipLinks.NodeName).AddNode(AlarmShipLinks.RowName).AddValue("alarmId", "x");
            Assert.Single(AlarmShipLinks.LoadFrom(n));
            Assert.Contains(logLines, l => l.Contains("skipped 1 unreadable"));
        }

        // ---------------------------------------------------------------- wiring

        // Each of Parsek's own time-travel loads captures the live alarms before its LoadGame and
        // merges them once the save's missing modules are there, before the game is used.
        [Theory]
        [InlineData("RewindLauncher.cs", "WriteRewindGameAsPersistent(game, messageLabel, out bool saveFileInUse);")]
        [InlineData("RewindInvoker.cs", "FlightDriver.StartAndFocusVessel(game, activeIdx);")]
        [InlineData("RevertInterceptor.cs", "HighLogic.CurrentGame = game;")]
        public void EveryParsekTimeTravelLoad_KeepsTheAlarms(string file, string consumer)
        {
            string text = Code("Rewind", file);
            int capture = text.IndexOf("AlarmCarry.CaptureLive(", StringComparison.Ordinal);
            int load = text.IndexOf("GamePersistence.LoadGame(", StringComparison.Ordinal);
            int modules = text.IndexOf("RewindMissingScenarios.AddTo(game,", StringComparison.Ordinal);
            int apply = text.IndexOf("AlarmCarry.ApplyTo(game,", StringComparison.Ordinal);
            int use = text.IndexOf(consumer, apply < 0 ? 0 : apply, StringComparison.Ordinal);
            Assert.True(capture >= 0 && load > capture && modules > load && apply > modules && use > apply,
                $"{file}: capture={capture} load={load} modules={modules} apply={apply} use={use}");
        }

        [Theory]
        [InlineData("VesselSpawner.cs")]
        [InlineData("VesselSpawner.Respawn.cs")]
        public void EverySpawn_RelinksItsAlarms_AfterTheSpawnIsJoined(string file)
        {
            string text = Code("Controllers", file);
            int joined = text.IndexOf("ContractVesselIdentity.OnVesselSpawned(", StringComparison.Ordinal);
            int relink = text.IndexOf("AlarmShipLinks.OnVesselSpawned(", StringComparison.Ordinal);
            Assert.True(joined >= 0 && relink > joined, $"{file}: joined={joined} relink={relink}");
        }

        private static string Code(string module, string file)
        {
            string repo = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.ReadCode(Path.Combine(repo, "Source", "Parsek", module, file));
        }
    }
}
