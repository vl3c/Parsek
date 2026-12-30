using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Contracts;
using Xunit;

// The members of the mod Kerbal Alarm Clock 3.14.2.7 that Parsek reads of its alarms, by the mod's
// names, kinds and access.
namespace KerbalAlarmClockListShape
{
    internal class Alarm
    {
        public enum Kind { Raw, Contract, ContractAuto, EarthTime, Crew }

        public string ID = "";
        public string Name = "";
        public string VesselID = "";
        public bool Enabled = true;
        internal bool Triggered;
        public Kind TypeOfAlarm;
        public Guid ContractGUID;
        internal bool halt, pause;
        public double AlarmTimeUT { get; set; }
        public bool HaltWarp => halt;
        public bool PauseGame => pause;
    }

    internal class AlarmList : List<Alarm>
    {
    }

    internal class Clock
    {
        public static AlarmList alarms = new AlarmList();
        internal List<Contract> lstContracts = null;
    }

    /// <summary>An update that keeps the alarms no longer in one list for every scene.</summary>
    internal class ChangedClock
    {
        public AlarmList alarms = new AlarmList();
        internal List<Contract> lstContracts = null;
    }

    internal class ChangedAlarm : Alarm
    {
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// The alarms of the mod Kerbal Alarm Clock follow the rules of the stock ones (owner,
    /// 2026-12-29; todo DESIGN-REVIEW-2026-12-23): a rewind keeps them all (flight recorder design
    /// 14.1) and a time jump stops at the first that would stop a warp (14.6.1).
    /// </summary>
    [Collection("Sequential")]
    public class KerbalAlarmClockAlarmsTests : IDisposable
    {
        private const string ShipA = "e8ba5ea6-570c-4b7f-99b4-44c9dee51030";
        private const string ShipB = "0c1d2e3f-4a5b-4c6d-8e7f-901234567890";
        private const string Respawn = "11112222-3333-4444-5555-666677778888";
        private const string ContractId = "aaaabbbb-cccc-4ddd-8eee-ffff00001111";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public KerbalAlarmClockAlarmsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            SpawnIdentityMap.Clear();
            KerbalAlarmClockListShape.Clock.alarms.Clear();
        }

        public void Dispose()
        {
            KerbalAlarmClockListShape.Clock.alarms.Clear();
            SpawnIdentityMap.Clear();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ helpers

        private static ConfigNode Alarm(string id, double ut, string type = "Raw", string ship = "", bool rang = false,
            string name = null, double repeat = 0.0, string contract = "00000000-0000-0000-0000-000000000000")
        {
            var n = new ConfigNode("item");
            n.AddValue("VesselID", ship);
            n.AddValue("ID", id);
            n.AddValue("Name", name ?? id);
            n.AddValue("NotesStorage", "");
            n.AddValue("TypeOfAlarm", type);
            n.AddValue("AlarmTimeStorage", ut.ToString("R", IC));
            n.AddValue("AlarmMarginSecs", "0");
            n.AddValue("Enabled", "True");
            n.AddValue("RepeatAlarm", repeat != 0.0 ? "True" : "False");
            n.AddValue("RepeatAlarmPeriodStorage", Math.Max(repeat, 0.0).ToString("R", IC));
            n.AddValue("ContractGUIDStorage", contract);
            n.AddValue("Triggered", rang ? "True" : "False");
            n.AddValue("Actioned", rang ? "True" : "False");
            n.AddValue("AlarmWindowClosed", rang ? "True" : "False");
            return n;
        }

        private static ConfigNode Storage(params ConfigNode[] alarms)
        {
            var storage = new ConfigNode("KACAlarmListStorage");
            if (alarms.Length > 0)
            {
                ConfigNode list = storage.AddNode("list");
                foreach (ConfigNode a in alarms)
                    list.AddNode(a);
            }
            return storage;
        }

        private static ConfigNode Module(params ConfigNode[] alarms)
        {
            var module = new ConfigNode("SCENARIO");
            module.AddValue("name", "KerbalAlarmClockScenario");
            module.AddNode(Storage(alarms));
            return module;
        }

        private static ConfigNode[] AlarmsIn(ConfigNode module)
        {
            ConfigNode list = module.GetNode("KACAlarmListStorage").GetNode("list");
            return list != null ? list.GetNodes("item") : new ConfigNode[0];
        }

        private static string[] Ids(ConfigNode module) => AlarmsIn(module).Select(a => a.GetValue("ID")).ToArray();

        private static AlarmWorld World(params string[] guids)
        {
            var world = new AlarmWorld();
            for (uint i = 0; i < guids.Length; i++)
                world.Add(i + 1u, guids[i]);
            return world;
        }

        private static KerbalAlarmClockAlarms.MergeResult Merge(
            ConfigNode module, ConfigNode live, double landingUT, params string[] shipsThere)
        {
            return KerbalAlarmClockAlarms.Merge(module, live, World(shipsThere), landingUT);
        }

        private static KerbalAlarmClockAlarms.Members Shape()
        {
            return KerbalAlarmClockAlarms.Resolve(
                typeof(KerbalAlarmClockListShape.Clock), typeof(KerbalAlarmClockListShape.Alarm));
        }

        private static KerbalAlarmClockListShape.Alarm Put(string id, double ut,
            KerbalAlarmClockListShape.Alarm.Kind kind = KerbalAlarmClockListShape.Alarm.Kind.Raw)
        {
            var a = new KerbalAlarmClockListShape.Alarm { ID = id, Name = id, AlarmTimeUT = ut, TypeOfAlarm = kind };
            KerbalAlarmClockListShape.Clock.alarms.Add(a);
            return a;
        }

        private static void JoinSpawn(string flown, string spawned)
        {
            SpawnIdentityMap.Add(spawned, flown, 100u, null, null);
        }

        // ------------------------------------------------------------------ the merge

        [Fact]
        public void ARewind_KeepsTheSavesAlarms_AndTheOnesOfNow_AtOnce()
        {
            ConfigNode module = Module(Alarm("deleted-since", 500), Alarm("both", 600));
            ConfigNode live = Storage(Alarm("both", 650, name: "renamed"), Alarm("new", 700));

            var r = Merge(module, live, 100);

            Assert.Equal(new[] { "deleted-since", "both", "new" }, Ids(module));
            Assert.Equal("renamed", AlarmsIn(module)[1].GetValue("Name"));
            Assert.Equal("650", AlarmsIn(module)[1].GetValue("AlarmTimeStorage"));
            Assert.Equal(new[] { 3, 1, 1, 1 }, new[] { r.Total, r.FromSave, r.Both, r.FromNow });
            Assert.Single(module.GetNodes("KACAlarmListStorage"));
        }

        [Fact]
        public void ASaveOlderThanTheMod_TakesTheLiveList()
        {
            // The module stock adds to such a save has a name and nothing else.
            var module = new ConfigNode("SCENARIO");
            module.AddValue("name", "KerbalAlarmClockScenario");
            Merge(module, Storage(Alarm("a", 500)), 100);
            Assert.Equal(new[] { "a" }, Ids(module));
        }

        [Fact]
        public void NoAlarmAnywhere_WritesAnEmptyList()
        {
            ConfigNode module = Module();
            Assert.Equal(0, Merge(module, Storage(), 100).Total);
            Assert.Empty(AlarmsIn(module));
        }

        [Fact]
        public void AnAlarmThatRang_IsArmedAgain_OnlyWhenItsTimeIsAheadOfTheLanding()
        {
            ConfigNode module = Module();
            var r = Merge(module, Storage(Alarm("ahead", 500, rang: true), Alarm("behind", 50, rang: true)), 100);

            Assert.Equal(1, r.ArmedAgain);
            foreach (string key in new[] { "Triggered", "Actioned", "AlarmWindowClosed" })
            {
                Assert.Equal("False", AlarmsIn(module)[0].GetValue(key));
                Assert.Equal("True", AlarmsIn(module)[1].GetValue(key));
            }
        }

        [Fact]
        public void AnAlarmOfTheRealClock_IsNotArmedAgain()
        {
            // Its time counts the seconds of the PC's clock, always far ahead of the game's.
            ConfigNode module = Module();
            var r = Merge(module, Storage(Alarm("tea", 4e8, type: "EarthTime", rang: true)), 100);
            Assert.Equal(0, r.ArmedAgain);
            Assert.Equal("True", AlarmsIn(module)[0].GetValue("Triggered"));
        }

        [Fact]
        public void AnAlarmOfAContract_IsPlain_UntilItsContractIsThere()
        {
            ConfigNode module = Module();
            var r = Merge(module, Storage(
                Alarm("mine", 500, type: "Contract", contract: ContractId),
                Alarm("auto", 600, type: "ContractAuto", contract: ContractId)), 100);

            Assert.Equal(2, r.OnContract);
            Assert.All(AlarmsIn(module), a =>
            {
                Assert.Equal("Raw", a.GetValue("TypeOfAlarm"));
                Assert.Equal(ContractId, a.GetValue("ContractGUIDStorage"));
            });
        }

        [Fact]
        public void AnAlarmNamesItsShipByTheGuidTheLandedWorldHas()
        {
            JoinSpawn(ShipA, Respawn);
            ConfigNode module = Module();
            var r = Merge(module, Storage(
                Alarm("respawned", 500, ship: Respawn), Alarm("there", 500, ship: ShipB),
                Alarm("crew", 500, type: "Crew", ship: "Jebediah Kerman"), Alarm("none", 500)), 100, ShipA, ShipB);

            Assert.Equal(1, r.ShipChanged);
            Assert.Equal(new[] { ShipA, ShipB, "Jebediah Kerman", "" },
                AlarmsIn(module).Select(a => a.GetValue("VesselID")).ToArray());
        }

        [Fact]
        public void AnAlarmForAShipNotBackYet_KeepsItsName()
        {
            JoinSpawn(ShipA, Respawn);
            ConfigNode module = Module();
            Assert.Equal(0, Merge(module, Storage(Alarm("a", 500, ship: Respawn)), 100, ShipB).ShipChanged);
            Assert.Equal(Respawn, AlarmsIn(module)[0].GetValue("VesselID"));
        }

        [Fact]
        public void ACopyOfARepeatingAlarmThatRingsAgain_IsLeftOut()
        {
            // The mod copies a repeating alarm to its next time when it rings: 200 rang and made
            // 300, which rang and made 400. After the rewind to 150 the one of 200 makes them again.
            ConfigNode module = Module();
            var r = Merge(module, Storage(
                Alarm("first", 200, rang: true, name: "daily", repeat: 100),
                Alarm("copy", 300, rang: true, name: "daily", repeat: 100),
                Alarm("copy2", 400, name: "daily", repeat: 100),
                Alarm("other", 400, name: "weekly", repeat: 100),
                Alarm("offbeat", 450, name: "daily", repeat: 100),
                Alarm("once", 400, name: "daily")), 150);

            Assert.Equal(new[] { "first", "other", "offbeat", "once" }, Ids(module));
            Assert.Equal(2, r.RepeatsLeftOut);
        }

        [Fact]
        public void TheLastCopyOfARepeatingAlarm_Stays_WhenTheEarlierOnesAreBehind()
        {
            ConfigNode module = Module();
            Merge(module, Storage(Alarm("first", 200, rang: true, name: "daily", repeat: 100),
                Alarm("copy", 300, name: "daily", repeat: 100)), 250);
            Assert.Equal(new[] { "first", "copy" }, Ids(module));
        }

        [Fact]
        public void TheApoapsisAlarmsOfAShip_AllRingAgain_AndOnlyTheLastRepeats()
        {
            // The ship is back only when its flight has replayed: an alarm that rings before that
            // makes no copy, and each that rings after it would start a row of its own.
            ConfigNode module = Module();
            var live = Storage(
                Alarm("ap2", 7000, type: "Apoapsis", ship: ShipA, name: "Ap", repeat: -1, rang: true),
                Alarm("ap3", 9000, type: "Apoapsis", ship: ShipA, name: "Ap", repeat: -1),
                Alarm("ap1", 5000, type: "Apoapsis", ship: ShipA, name: "Ap", repeat: -1, rang: true),
                Alarm("pe", 6000, type: "Periapsis", ship: ShipA, name: "Ap", repeat: -1),
                Alarm("ship B", 6000, type: "Apoapsis", ship: ShipB, name: "Ap", repeat: -1));
            var r = Merge(module, live, 150, ShipB);

            Assert.Equal(new[] { "ap2", "ap3", "ap1", "pe", "ship B" }, Ids(module));
            Assert.Equal(new[] { "ap3", "pe", "ship B" }, Repeating(module));
            Assert.Equal(2, r.RepeatsHandedOn);
            Assert.Equal(0, r.RepeatsLeftOut);

            // The next rewind: the last one has rung and made its copy, which goes on alone.
            ConfigNode again = Module();
            live = module.GetNode("KACAlarmListStorage").CreateCopy();
            live.GetNode("list").AddNode(Alarm("ap4", 11000, type: "Apoapsis", ship: ShipA, name: "Ap", repeat: -1));
            Merge(again, live, 150, ShipB);
            Assert.Equal(new[] { "pe", "ship B", "ap4" }, Repeating(again));
        }

        [Fact]
        public void TheNextWindowOfARepeatingTransferAlarm_IsLeftOut()
        {
            ConfigNode Window(string id, double ut, string target, bool rang = false)
            {
                ConfigNode n = Alarm(id, ut, type: "TransferModelled", rang: rang, name: "Transfer", repeat: -1);
                n.SetValue("AlarmMarginSecs", "60");
                n.AddValue("XferOriginBodyName", "Kerbin");
                n.AddValue("XferTargetBodyName", target);
                return n;
            }
            ConfigNode module = Module();
            var r = Merge(module, Storage(Window("w1", 940, "Duna", rang: true), Window("w2", 20000940, "Duna"),
                Window("eve", 5000, "Eve")), 150);
            Assert.Equal(new[] { "w1", "eve" }, Ids(module));
            Assert.Equal(1, r.RepeatsLeftOut);
        }

        private static string[] Repeating(ConfigNode module) => AlarmsIn(module)
            .Where(a => a.GetValue("RepeatAlarm") == "True").Select(a => a.GetValue("ID")).ToArray();

        [Fact]
        public void AnAlarmOnAReplayShip_IsKeptForTheShipItReplays()
        {
            ConfigNode live = Storage(Alarm("a", 500, ship: Respawn), Alarm("b", 500, ship: ShipB));
            var flown = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { new Guid(Respawn).ToString("N"), new Guid(ShipA).ToString("N") },
            };
            Assert.Equal(1, KerbalAlarmClockAlarms.PutReplayAlarmsOnTheirShips(live, flown));
            Assert.Equal(new[] { ShipA, ShipB },
                live.GetNode("list").GetNodes().Select(a => a.GetValue("VesselID")).ToArray());
        }

        // ------------------------------------------------------------------ the mod by name

        [Fact]
        public void Members_AreFoundByName_AndAnotherShapeIsNotRead()
        {
            Assert.NotNull(Shape());
            Assert.Null(KerbalAlarmClockAlarms.Resolve(null, null));
            Assert.Null(KerbalAlarmClockAlarms.Resolve(
                typeof(KerbalAlarmClockListShape.ChangedClock), typeof(KerbalAlarmClockListShape.Alarm)));
            Assert.Null(KerbalAlarmClockAlarms.Resolve(
                typeof(KerbalAlarmClockListShape.Clock), typeof(KerbalAlarmClockListShape.ChangedAlarm)));
        }

        [Fact]
        public void WithoutTheMod_NothingIsReadOrKept()
        {
            Assert.Null(KerbalAlarmClockAlarms.Clock);
            KerbalAlarmClockAlarms.ReadForJump((id, name, ut, rang, stops) => Assert.True(false, "no mod, no alarm"));
            Assert.Null(KerbalAlarmClockAlarms.CaptureLive("Rewind", pid => false, pid => null));
            KerbalAlarmClockAlarms.Tick(1f, pid => false);
            Assert.Empty(logLines);
        }

        // ------------------------------------------------------------------ the jump

        [Fact]
        public void AJump_StopsAtAnAlarmThatStopsWarpOrPauses_NotAtTheOthers()
        {
            Put("nothing", 150);
            Put("off", 160).halt = true;
            KerbalAlarmClockListShape.Clock.alarms[1].Enabled = false;
            Put("rang", 170).halt = true;
            KerbalAlarmClockListShape.Clock.alarms[2].Triggered = true;
            Put("pauses", 300).pause = true;
            Put("stops", 250).halt = true;
            Put("tea", 200, KerbalAlarmClockListShape.Alarm.Kind.EarthTime).halt = true;

            var alarms = new List<JumpAlarm>();
            KerbalAlarmClockAlarms.ReadForJump(Shape(), (id, name, ut, rang, stops) => alarms.Add(
                new JumpAlarm { Id = id, Title = name, UT = ut, Triggered = rang, StopsWarp = stops }));

            Assert.Equal(5, alarms.Count);
            Assert.Equal("stops", JumpAlarmStop.Resolve(100, 500, alarms).AlarmTitle);
            Assert.Equal("pauses", JumpAlarmStop.Resolve(260, 500, alarms).AlarmTitle);
        }

        [Fact]
        public void AClockThatCannotBeRead_CostsTheOtherNothing()
        {
            var alarms = new List<JumpAlarm>();
            JumpAlarmStop.AddFrom(into => into.Add(new JumpAlarm { Id = "1" }), "Stock's", "test-a", alarms);
            JumpAlarmStop.AddFrom(into =>
            {
                into.Add(new JumpAlarm { Id = "half" });
                throw new InvalidOperationException("changed");
            }, "The mod's", "test-b", alarms);

            Assert.Equal("1", Assert.Single(alarms).Id);
            Assert.Contains(logLines, l => l.Contains("[JumpAlarm]") && l.Contains("The mod's alarm list could not be read"));
        }

        // ------------------------------------------------------------------ the tick

        [Fact]
        public void WhenTheShipReturnsUnderANewGuid_ItsAlarmNamesItAgain()
        {
            KerbalAlarmClockListShape.Alarm alarm = Put("a", 500);
            alarm.VesselID = ShipA;
            KerbalAlarmClockAlarms.TickOver(Shape(), () => World(ShipB), () => new HashSet<Guid>());
            Assert.Equal(ShipA, alarm.VesselID);

            JoinSpawn(ShipA, Respawn);
            KerbalAlarmClockAlarms.TickOver(Shape(), () => World(ShipB), () => new HashSet<Guid>());
            Assert.Equal(ShipA, alarm.VesselID);

            KerbalAlarmClockAlarms.TickOver(Shape(), () => World(ShipB, Respawn), () => new HashSet<Guid>());
            Assert.Equal(Respawn, alarm.VesselID);
            Assert.Contains(logLines, l => l.Contains("[Alarms]") && l.Contains("points at its ship again: alarmId=a")
                && l.Contains(ShipA + " -> " + Respawn));
        }

        [Fact]
        public void WhenTheContractIsBack_ItsAlarmIsAContractAlarmAgain()
        {
            KerbalAlarmClockListShape.Alarm alarm = Put("a", 500);
            alarm.ContractGUID = new Guid(ContractId);
            KerbalAlarmClockAlarms.TickOver(Shape(), () => World(), () => new HashSet<Guid>());
            Assert.Equal(KerbalAlarmClockListShape.Alarm.Kind.Raw, alarm.TypeOfAlarm);

            KerbalAlarmClockAlarms.TickOver(Shape(), () => World(), () => new HashSet<Guid> { new Guid(ContractId) });
            Assert.Equal(KerbalAlarmClockListShape.Alarm.Kind.Contract, alarm.TypeOfAlarm);
            Assert.Contains(logLines, l => l.Contains("[Alarms]") && l.Contains("is on its contract again: alarmId=a"));
        }

        [Fact]
        public void PlainAlarms_AskForNoWorldAndNoContracts()
        {
            Put("a", 500).VesselID = ShipA;
            Put("b", 500);
            KerbalAlarmClockAlarms.TickOver(Shape(), () => throw new InvalidOperationException("world read"),
                () => throw new InvalidOperationException("contracts read"));
        }

        // ------------------------------------------------------------------ the wiring

        [Theory]
        [InlineData("ParsekFlight.cs")]
        [InlineData("ParsekKSC.cs")]
        [InlineData("ParsekTrackingStation.cs")]
        public void EveryHostTicksBothClocks(string file)
        {
            string code = Code("Controllers", file);
            Assert.Contains("AlarmShipLinks.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);", code);
            Assert.Contains("KerbalAlarmClockAlarms.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);", code);
        }

        [Fact]
        public void EveryLoadThatKeepsStocksAlarms_KeepsTheMods_AndARewatchKeepsNeither()
        {
            string code = Code("Rewind", "AlarmCarry.cs");
            int rewatch = code.IndexOf("RewatchHooks.CallVisitStampTicks()", StringComparison.Ordinal);
            int mod = code.IndexOf("KerbalAlarmClockAlarms.ApplyTo(", StringComparison.Ordinal);
            Assert.Contains("KerbalAlarmClockAlarms.CaptureLive(", code);
            Assert.True(rewatch >= 0 && mod > rewatch);
        }

        private static string Code(string folder, string file)
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.ReadCode(Path.Combine(root, "Source", "Parsek", folder, file));
        }
    }
}
