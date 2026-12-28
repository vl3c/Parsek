using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Background Resource Processing: the tanks of an unloaded ship are settled before a route
    /// touches them, a time jump produces nothing, and a ship put back keeps a state that is its own
    /// (docs/dev/mod-compatibility-notes.md, "Background Resource Processing").
    /// </summary>
    [Collection("Sequential")]
    public class BackgroundResourceBridgeTests : IDisposable
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        public BackgroundResourceBridgeTests()
        {
            ConverterJumpPolicy.ResetForTesting();
        }

        public void Dispose()
        {
            BackgroundResourceBridge.ResetForTesting();
            ConverterJumpPolicy.ResetForTesting();
        }

        /// <summary>One tank with a rate, stepped the way the mod's ResourceProcessor steps it: from
        /// the saved amount, by rate times the time since lastUpdate, a negative time included.</summary>
        private sealed class FakeProcessor
        {
            public double lastUpdate = 100.0;
            public double nextChangepoint = double.PositiveInfinity;
            public double Amount = 10.0;
            public double Rate = 0.5;
            public int Links;

            public void RecordProtoInventories(Vessel vessel) { Links++; }

            public bool UpdateState(double currentTime, bool updateSnapshots)
            {
                Assert.True(updateSnapshots);
                Amount += Rate * (currentTime - lastUpdate);
                lastUpdate = currentTime;
                return false;
            }
        }

        private sealed class FakeModule
        {
            private readonly FakeProcessor processor = new FakeProcessor();
            public readonly List<string> Calls = new List<string>();
            public double RateOfPendingSolve = double.NaN;

            public FakeProcessor P => processor;
            public void MarkDirty() { Calls.Add("dirty"); }
            internal void OnDirtyLateUpdate() { Calls.Add("queue"); }
            internal void DebugRecordVesselState() { Calls.Add("record"); }
            private void CompletePendingWork()
            {
                if (double.IsNaN(RateOfPendingSolve)) return;
                processor.Rate = RateOfPendingSolve;
                RateOfPendingSolve = double.NaN;
            }
        }

        private static BackgroundResourceBridge.Members Fake()
            => BackgroundResourceBridge.Members.Read(typeof(FakeModule), typeof(FakeProcessor));

        [Fact]
        public void Members_AreAllFound_AndAMissingOneTurnsTheBridgeOff()
        {
            Assert.True(Fake().Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeModule), null).Complete);
            Assert.False(BackgroundResourceBridge.Members.Read(typeof(FakeProcessor), typeof(FakeProcessor)).Complete);
        }

        [Fact]
        public void WithoutTheMod_NothingIsAvailable()
        {
            BackgroundResourceBridge.ResetForTesting();
            Assert.False(BackgroundResourceBridge.Available);
            BackgroundResourceBridge.Settle(null, "test");
            BackgroundResourceBridge.NoteTanksChanged(null, "test");
        }

        [Fact]
        public void Settle_BringsTheTankUpToNow_OncePerMoment()
        {
            var module = new FakeModule();
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.Settled,
                BackgroundResourceBridge.SettleModule(Fake(), module, null, 140.0, false));
            Assert.Equal(30.0, module.P.Amount, 9);
            Assert.Equal(1, module.P.Links);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.UpToDate,
                BackgroundResourceBridge.SettleModule(Fake(), module, null, 140.0, false));
            Assert.Equal(30.0, module.P.Amount, 9);
        }

        [Fact]
        public void Settle_NeverStepsBack_AndLeavesAShipTheModHasNotStarted()
        {
            var module = new FakeModule();
            BackgroundResourceBridge.SettleModule(Fake(), module, null, 90.0, false);
            Assert.Equal(10.0, module.P.Amount, 9);

            module.P.lastUpdate = 0.0;
            BackgroundResourceBridge.SettleModule(Fake(), module, null, 5000.0, false);
            Assert.Equal(10.0, module.P.Amount, 9);
        }

        [Fact]
        public void Settle_WaitsForAChangeOfRatesThatIsDue()
        {
            var module = new FakeModule();
            module.P.nextChangepoint = 120.0;
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.ChangeDue,
                BackgroundResourceBridge.SettleModule(Fake(), module, null, 140.0, false));
            Assert.Equal(10.0, module.P.Amount, 9);
            Assert.Equal(BackgroundResourceBridge.SettleOutcome.Settled,
                BackgroundResourceBridge.SettleModule(Fake(), module, null, 119.0, false));
        }

        [Fact]
        public void Settle_FinishesASolveInFlightFirst()
        {
            var module = new FakeModule { RateOfPendingSolve = 0.0 };
            BackgroundResourceBridge.SettleModule(Fake(), module, null, 140.0, false);
            Assert.Equal(10.0, module.P.Amount, 9);
        }

        [Fact]
        public void SkipSpan_ProducesUpToTheJump_AndNothingOverIt()
        {
            var module = new FakeModule();
            module.P.nextChangepoint = 500.0;
            Assert.True(BackgroundResourceBridge.SkipSpan(Fake(), module, null, 120.0, 100000.0));
            Assert.Equal(20.0, module.P.Amount, 9);
            Assert.Equal(100000.0, module.P.lastUpdate, 9);
            // The old change at 500 must leave the mod's queue, or its next step goes back in time.
            Assert.Equal(new[] { "dirty", "queue" }, module.Calls);

            BackgroundResourceBridge.SettleModule(Fake(), module, null, 100010.0, true);
            Assert.Equal(25.0, module.P.Amount, 9);
        }

        [Fact]
        public void SkipSpan_BackwardsOrNotStarted_DoesNothing()
        {
            var module = new FakeModule();
            Assert.False(BackgroundResourceBridge.SkipSpan(Fake(), module, null, 200.0, 150.0));
            module.P.lastUpdate = 0.0;
            Assert.False(BackgroundResourceBridge.SkipSpan(Fake(), module, null, 200.0, 300.0));
            Assert.Empty(module.Calls);
        }

        // ------------------------------------------------------------ vessel nodes

        /// <summary>A vessel node as the mod 0.3.4 saves it (ResourceProcessor.Save,
        /// ResourceInventory.Save, ResourceConverter.Save).</summary>
        private static ConfigNode VesselNode(double lastUpdate, double next = 900.0, double converterNext = 950.0)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddNode("PART").AddValue("uid", "11");
            ConfigNode modules = vessel.AddNode("VESSELMODULES");
            modules.AddNode("FlightIntegrator");
            ConfigNode state = modules.AddNode("BackgroundResourceProcessor");
            state.AddValue("Initialized", "True");
            state.AddValue("lastUpdate", lastUpdate.ToString("R", ic));
            state.AddValue("nextChangepoint", next.ToString("R", ic));
            ConfigNode tank = state.AddNode("INVENTORY");
            tank.AddValue("flightId", "11");
            tank.AddValue("resourceName", "Ore");
            tank.AddValue("rate", "0.5");
            ConfigNode drill = state.AddNode("CONVERTER");
            drill.AddValue("nextChangepoint", converterNext.ToString("R", ic));
            drill.AddValue("flightId", "12");
            state.AddNode("SHADOW_STATE").AddValue("NextTerminatorEstimate", "910");
            return vessel;
        }

        private static ConfigNode State(ConfigNode vessel)
            => vessel.GetNode("VESSELMODULES").GetNode("BackgroundResourceProcessor");

        [Fact]
        public void Strip_DropsTheStateOfAnOlderSave_AndKeepsItsOwn()
        {
            ConfigNode own = VesselNode(400.0);
            Assert.False(BackgroundResourceBridge.StripStaleState(own, 400.0));
            Assert.NotNull(State(own));

            ConfigNode old = VesselNode(400.0);
            Assert.True(BackgroundResourceBridge.StripStaleState(old, 460.0));
            Assert.Null(State(old));
            Assert.NotNull(old.GetNode("VESSELMODULES").GetNode("FlightIntegrator"));

            ConfigNode empty = VesselNode(400.0);
            State(empty).ClearNodes();
            Assert.False(BackgroundResourceBridge.StripStaleState(empty, 460.0));
            Assert.False(BackgroundResourceBridge.StripStaleState(new ConfigNode("VESSEL"), 460.0));
        }

        [Fact]
        public void Remap_CarriesNewPartIdsIntoTanksAndConverters()
        {
            ConfigNode vessel = VesselNode(400.0);
            int n = BackgroundResourceBridge.RemapFlightIds(vessel,
                new Dictionary<uint, uint> { { 11u, 1011u }, { 12u, 1012u } });
            Assert.Equal(2, n);
            Assert.Equal("1011", State(vessel).GetNode("INVENTORY").GetValue("flightId"));
            Assert.Equal("1012", State(vessel).GetNode("CONVERTER").GetValue("flightId"));
            Assert.Equal(0, BackgroundResourceBridge.RemapFlightIds(vessel, new Dictionary<uint, uint>()));
            Assert.Equal(0, BackgroundResourceBridge.RemapFlightIds(new ConfigNode("VESSEL"),
                new Dictionary<uint, uint> { { 11u, 1u } }));
        }

        [Fact]
        public void ShiftSpawnState_MovesEveryClockByTheJumpedTime()
        {
            ConfigNode vessel = VesselNode(400.0, double.PositiveInfinity);
            double removed = BackgroundResourceBridge.ShiftSpawnState(vessel, last => last == 400.0 ? 5000.0 : -1.0);
            Assert.Equal(5000.0, removed);
            Assert.Equal("5400", State(vessel).GetValue("lastUpdate"));
            Assert.Equal(double.PositiveInfinity.ToString("R", ic), State(vessel).GetValue("nextChangepoint"));
            Assert.Equal("5950", State(vessel).GetNode("CONVERTER").GetValue("nextChangepoint"));
            Assert.Null(State(vessel).GetNode("SHADOW_STATE"));
        }

        [Fact]
        public void ShiftSpawnState_NoJump_LeavesTheNodeAlone()
        {
            ConfigNode vessel = VesselNode(400.0);
            string before = vessel.ToString();
            Assert.Equal(0.0, BackgroundResourceBridge.ShiftSpawnState(vessel, last => 0.0));
            Assert.Equal(before, vessel.ToString());
        }

        [Fact]
        public void Drone_AcceptsTheModsVesselModule()
        {
            var vesselModules = new List<string>(CameraDrone.ExpectedVesselModules) { "BackgroundResourceProcessor" };
            Assert.Empty(CameraDrone.DescribeModuleProblems(CameraDrone.ExpectedStockPartModules, vesselModules));
            vesselModules.Add("SomethingElse");
            Assert.Equal(new[] { "unexpected-vessel-module=SomethingElse" },
                CameraDrone.DescribeModuleProblems(CameraDrone.ExpectedStockPartModules, vesselModules));
        }
    }
}
