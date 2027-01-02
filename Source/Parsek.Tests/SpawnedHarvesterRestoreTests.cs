using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A spawned miner whose snapshot had its drills running gets them back on once it has
    /// settled landed (MINE-7 / MINE-8: stock's ground-contact check switched all four off
    /// while the spawn waited for ground contact).
    /// </summary>
    [Collection("Sequential")]
    public class SpawnedHarvesterRestoreTests : IDisposable
    {
        public SpawnedHarvesterRestoreTests()
        {
            ParsekLog.TestSinkForTesting = line => { };
            SpawnedHarvesterRestore.ResetForTesting();
        }

        public void Dispose()
        {
            SpawnedHarvesterRestore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Part(ConfigNode vessel, uint pid, params (string name, string active)[] modules)
        {
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("persistentId", pid.ToString());
            foreach (var m in modules)
            {
                ConfigNode node = part.AddNode("MODULE");
                node.AddValue("name", m.name);
                if (m.active != null) node.AddValue("IsActivated", m.active);
            }
            return part;
        }

        [Fact]
        public void CollectActiveHarvesters_FindsOnlyRunningHarvesters()
        {
            var vessel = new ConfigNode("VESSEL");
            Part(vessel, 100u, ("ModuleCommand", null));
            Part(vessel, 200u, ("ModuleAnimationGroup", null), ("ModuleResourceHarvester", "True"));
            Part(vessel, 300u, ("ModuleResourceHarvester", "False"));
            Part(vessel, 400u, ("ModuleResourceConverter", "True"));
            Part(vessel, 500u, ("ModuleResourceHarvester", "False"), ("ModuleResourceHarvester", "True"));

            List<SpawnedHarvesterRestore.HarvesterKey> keys =
                SpawnedHarvesterRestore.CollectActiveHarvesters(vessel, IsHarvester);

            Assert.Equal(2, keys.Count);
            Assert.Equal(1, keys[0].PartIndex);
            Assert.Equal(200u, keys[0].PartPersistentId);
            Assert.Equal(0, keys[0].HarvesterOrdinal);
            Assert.Equal(4, keys[1].PartIndex);
            Assert.Equal(500u, keys[1].PartPersistentId);
            Assert.Equal(1, keys[1].HarvesterOrdinal);
        }

        [Fact]
        public void CollectActiveHarvesters_NothingRunning_IsEmpty()
        {
            var vessel = new ConfigNode("VESSEL");
            Part(vessel, 200u, ("ModuleResourceHarvester", "False"));
            Assert.Empty(SpawnedHarvesterRestore.CollectActiveHarvesters(vessel, IsHarvester));
            Assert.Empty(SpawnedHarvesterRestore.CollectActiveHarvesters(null, IsHarvester));
        }

        [Fact]
        public void Decide_WaitsUntilLandedOffRailsForTheSettleTime()
        {
            double settled = double.NaN;
            // Waiting for ground contact: on rails.
            Assert.Equal(SpawnedHarvesterRestore.Step.Wait,
                SpawnedHarvesterRestore.Decide(true, true, true, true, 10.0, 10.0, ref settled));
            Assert.True(double.IsNaN(settled));
            // Off rails and landed: the settle clock starts.
            Assert.Equal(SpawnedHarvesterRestore.Step.Wait,
                SpawnedHarvesterRestore.Decide(true, true, false, true, 11.0, 10.0, ref settled));
            Assert.Equal(11.0, settled);
            // A bounce off the ground restarts it.
            Assert.Equal(SpawnedHarvesterRestore.Step.Wait,
                SpawnedHarvesterRestore.Decide(true, true, false, false, 12.0, 10.0, ref settled));
            Assert.True(double.IsNaN(settled));
            Assert.Equal(SpawnedHarvesterRestore.Step.Wait,
                SpawnedHarvesterRestore.Decide(true, true, false, true, 12.5, 10.0, ref settled));
            Assert.Equal(SpawnedHarvesterRestore.Step.Wait,
                SpawnedHarvesterRestore.Decide(true, true, false, true, 14.0, 10.0, ref settled));
            Assert.Equal(SpawnedHarvesterRestore.Step.Restore,
                SpawnedHarvesterRestore.Decide(true, true, false, true,
                    12.5 + SpawnedHarvesterRestore.SettleSeconds, 10.0, ref settled));
        }

        [Fact]
        public void Decide_GivesUpWhenTheVesselIsGoneOrNeverSettles()
        {
            double settled = double.NaN;
            Assert.Equal(SpawnedHarvesterRestore.Step.GiveUp,
                SpawnedHarvesterRestore.Decide(false, false, false, false, 11.0, 10.0, ref settled));
            Assert.Equal(SpawnedHarvesterRestore.Step.GiveUp,
                SpawnedHarvesterRestore.Decide(true, true, true, true,
                    10.0 + SpawnedHarvesterRestore.GiveUpSeconds + 1.0, 10.0, ref settled));
        }

        // catches: a jump right after the spawn, while stock has the drills off, losing its work
        // (MINE-9 2026-12-31_1558).
        [Fact]
        public void AJump_StartsTheDrillsOfALoadedSpawn()
        {
            Assert.True(SpawnedHarvesterRestore.RestartsForJump(true, true));
            Assert.False(SpawnedHarvesterRestore.RestartsForJump(true, false));
            Assert.False(SpawnedHarvesterRestore.RestartsForJump(false, false));
        }

        // catches: stock warp pressed in the first seconds after the spawn losing the ore of the warp.
        // Stock moves the clock of a drill that is off on without working (BaseConverter.GetDeltaTime).
        [Fact]
        public void WarpBeforeTheRestore_IsWorkedOffFromWhereTheDrillStopped()
        {
            double stopped = SpawnedHarvesterRestore.NoteStopped(double.NaN, running: true, clock: 99.98);
            Assert.True(double.IsNaN(stopped));
            stopped = SpawnedHarvesterRestore.NoteStopped(stopped, running: false, clock: 100.0);
            stopped = SpawnedHarvesterRestore.NoteStopped(stopped, running: false, clock: 2000.0);
            stopped = SpawnedHarvesterRestore.NoteStopped(stopped, running: false, clock: 3700.0);
            Assert.Equal(100.0, SpawnedHarvesterRestore.ClockForRestart(stopped, 3700.0));

            // On in between (a time jump started it): what it did then is not done twice.
            stopped = SpawnedHarvesterRestore.NoteStopped(stopped, running: true, clock: 3700.0);
            stopped = SpawnedHarvesterRestore.NoteStopped(stopped, running: false, clock: 3701.0);
            Assert.Equal(3701.0, SpawnedHarvesterRestore.ClockForRestart(stopped, 3702.0));
        }

        [Theory]
        [InlineData(double.NaN, 500.0, 500.0)]  // never seen off
        [InlineData(0.0, 500.0, 500.0)]         // stock's "never ran"
        [InlineData(600.0, 500.0, 500.0)]       // never forward
        [InlineData(400.0, 500.0, 400.0)]
        public void ClockForRestart_OnlyGoesBack(double stoppedAt, double clock, double expected)
        {
            Assert.Equal(expected, SpawnedHarvesterRestore.ClockForRestart(stoppedAt, clock));
        }

        [Theory]
        [InlineData(true, true, true, 300.0)]   // warp on rails: the wait starts again after it
        [InlineData(true, true, false, 10.0)]   // packed without warp still gives up
        [InlineData(true, false, true, 10.0)]   // physics warp: the ship can settle
        [InlineData(false, true, true, 10.0)]   // out of range
        public void ArmedAt_AWarpOnRailsDoesNotUseUpTheWait(bool loaded, bool packed, bool warping, double expected)
        {
            Assert.Equal(expected, SpawnedHarvesterRestore.ArmedAtAfterFrame(10.0, 300.0, loaded, packed, warping));
        }

        [Fact]
        public void StockClockField_IsTheOneTheRestoreWrites()
        {
            FieldInfo clock = HarmonyLib.AccessTools.Field(typeof(BaseConverter), SpawnedHarvesterRestore.StockClockKey);
            Assert.Equal(ConverterJumpPolicy.TimestampKey, SpawnedHarvesterRestore.StockClockKey);
            Assert.NotNull(clock);
            Assert.Equal(typeof(double), clock.FieldType);
        }

        [Fact]
        public void MarkSavedHarvestersActive_PutsTheSavedClockBackToWhereTheDrillStopped()
        {
            var parts = new List<List<SpawnedHarvesterRestore.SavedModule>>
            {
                Modules(("ModuleResourceHarvester", "False"), ("ModuleResourceHarvester", "False")),
            };
            parts[0][0].Values.AddValue("lastUpdateTime", "3700.5");
            parts[0][1].Values.AddValue("lastUpdateTime", "3700.5");
            var keys = new List<SpawnedHarvesterRestore.HarvesterKey>
            {
                new SpawnedHarvesterRestore.HarvesterKey { PartIndex = 0, PartPersistentId = 100u, HarvesterOrdinal = 0 },
                new SpawnedHarvesterRestore.HarvesterKey { PartIndex = 0, PartPersistentId = 100u, HarvesterOrdinal = 1 },
            };

            SpawnedHarvesterRestore.MarkSavedHarvestersActive(new List<uint> { 100u }, parts, keys, IsHarvester,
                out int marked, out _, out _, new[] { 100.25, double.NaN });

            Assert.Equal(2, marked);
            Assert.Equal("100.25", parts[0][0].Values.GetValue("lastUpdateTime"));
            Assert.Equal("3700.5", parts[0][1].Values.GetValue("lastUpdateTime"));
        }

        private class ModDrill : ModuleResourceHarvester { }

        private class ModDrillVariant : ModDrill { }

        // The class lookup needs a loaded game; the type rule behind it is the real one.
        private static bool IsHarvester(string moduleName)
        {
            switch (moduleName)
            {
                case "ModuleResourceHarvester": return SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleResourceHarvester));
                case "ModDrillVariant": return SpawnedHarvesterRestore.IsHarvesterType(typeof(ModDrillVariant));
                case "ModuleResourceConverter": return SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleResourceConverter));
                case "ModuleAsteroidDrill": return SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleAsteroidDrill));
                default: return false;
            }
        }

        [Fact]
        public void IsHarvesterType_TakesSubclassesAndNoOtherDrill()
        {
            Assert.True(SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleResourceHarvester)));
            Assert.True(SpawnedHarvesterRestore.IsHarvesterType(typeof(ModDrill)));
            Assert.True(SpawnedHarvesterRestore.IsHarvesterType(typeof(ModDrillVariant)));
            Assert.False(SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleAsteroidDrill)));
            Assert.False(SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleCometDrill)));
            Assert.False(SpawnedHarvesterRestore.IsHarvesterType(typeof(ModuleResourceConverter)));
            Assert.False(SpawnedHarvesterRestore.IsHarvesterType(null));
            Assert.True(SpawnedHarvesterRestore.IsHarvesterModuleName("ModuleResourceHarvester"));
            Assert.False(SpawnedHarvesterRestore.IsHarvesterModuleName(null));
        }

        [Fact]
        public void AModsOwnDrill_IsCollectedAndMarkedBesideAStockOne()
        {
            var vessel = new ConfigNode("VESSEL");
            Part(vessel, 200u, ("ModDrillVariant", "True"));
            Part(vessel, 300u, ("ModuleAsteroidDrill", "True"));
            Part(vessel, 500u, ("ModuleResourceHarvester", "False"), ("ModuleResourceConverter", "True"),
                ("ModDrillVariant", "True"));

            List<SpawnedHarvesterRestore.HarvesterKey> keys =
                SpawnedHarvesterRestore.CollectActiveHarvesters(vessel, IsHarvester);

            Assert.Equal(2, keys.Count);
            Assert.Equal(200u, keys[0].PartPersistentId);
            Assert.Equal(0, keys[0].HarvesterOrdinal);
            Assert.Equal(500u, keys[1].PartPersistentId);
            Assert.Equal(1, keys[1].HarvesterOrdinal);

            var parts = new List<List<SpawnedHarvesterRestore.SavedModule>>
            {
                Modules(("ModDrillVariant", "False")),
                Modules(("ModuleAsteroidDrill", "False")),
                Modules(("ModuleResourceHarvester", "False"), ("ModuleResourceConverter", "False"),
                    ("ModDrillVariant", "False")),
            };
            SpawnedHarvesterRestore.MarkSavedHarvestersActive(new List<uint> { 200u, 300u, 500u }, parts, keys,
                IsHarvester, out int marked, out int alreadyOn, out int missing);

            Assert.Equal(2, marked);
            Assert.Equal(0, alreadyOn);
            Assert.Equal(0, missing);
            Assert.Equal("True", parts[0][0].Values.GetValue("IsActivated"));
            Assert.Equal("False", parts[1][0].Values.GetValue("IsActivated"));
            Assert.Equal("False", parts[2][0].Values.GetValue("IsActivated"));
            Assert.Equal("False", parts[2][1].Values.GetValue("IsActivated"));
            Assert.Equal("True", parts[2][2].Values.GetValue("IsActivated"));
        }

        private static List<SpawnedHarvesterRestore.SavedModule> Modules(params (string name, string active)[] modules)
        {
            var list = new List<SpawnedHarvesterRestore.SavedModule>();
            foreach (var m in modules)
            {
                var values = new ConfigNode("MODULE");
                values.AddValue("name", m.name);
                if (m.active != null) values.AddValue("IsActivated", m.active);
                list.Add(new SpawnedHarvesterRestore.SavedModule { Name = m.name, Values = values });
            }
            return list;
        }

        [Fact]
        public void MarkSavedHarvestersActive_TurnsNotedDrillsOnInTheSave()
        {
            // MINE-8: the scene left 0.2 s after the spawn, so the save held all four drills off.
            var pids = new List<uint> { 100u, 200u, 500u };
            var parts = new List<List<SpawnedHarvesterRestore.SavedModule>>
            {
                Modules(("ModuleCommand", null)),
                Modules(("ModuleAnimationGroup", null), ("ModuleResourceHarvester", "False")),
                Modules(("ModuleResourceHarvester", "False"), ("ModuleResourceHarvester", "True")),
            };
            var keys = new List<SpawnedHarvesterRestore.HarvesterKey>
            {
                new SpawnedHarvesterRestore.HarvesterKey { PartIndex = 1, PartPersistentId = 200u, HarvesterOrdinal = 0 },
                new SpawnedHarvesterRestore.HarvesterKey { PartIndex = 2, PartPersistentId = 500u, HarvesterOrdinal = 1 },
                new SpawnedHarvesterRestore.HarvesterKey { PartIndex = 9, PartPersistentId = 900u, HarvesterOrdinal = 0 },
            };

            SpawnedHarvesterRestore.MarkSavedHarvestersActive(pids, parts, keys, IsHarvester,
                out int marked, out int alreadyOn, out int missing);

            Assert.Equal(1, marked);
            Assert.Equal(1, alreadyOn);
            Assert.Equal(1, missing);
            Assert.Equal("True", parts[1][1].Values.GetValue("IsActivated"));
            Assert.Equal("False", parts[2][0].Values.GetValue("IsActivated"));
            Assert.Equal("True", parts[2][1].Values.GetValue("IsActivated"));
        }

        [Fact]
        public void MarkSavedHarvestersActive_FallsBackToPartIndexWhenPidChanged()
        {
            var pids = new List<uint> { 111u, 222u };
            var parts = new List<List<SpawnedHarvesterRestore.SavedModule>>
            {
                Modules(("ModuleCommand", null)),
                Modules(("ModuleResourceHarvester", null)),
            };
            var keys = new List<SpawnedHarvesterRestore.HarvesterKey>
            {
                new SpawnedHarvesterRestore.HarvesterKey { PartIndex = 1, PartPersistentId = 999u, HarvesterOrdinal = 0 },
            };

            SpawnedHarvesterRestore.MarkSavedHarvestersActive(pids, parts, keys, IsHarvester,
                out int marked, out int alreadyOn, out int missing);

            Assert.Equal(1, marked);
            Assert.Equal(0, alreadyOn);
            Assert.Equal(0, missing);
            Assert.Equal("True", parts[1][0].Values.GetValue("IsActivated"));
        }

        // Far watch (todo FAR-WATCH-STOPS-THE-DRILLS): the player's own ship is put away and loaded again.

        [Theory]
        [InlineData(true, true, false, false, false, true)]    // stock: no ground contact, the reload's fault
        [InlineData(true, true, false, true, false, true)]     // the same while the ship is still being put away
        [InlineData(true, false, false, false, false, false)]  // stock: too hot, no power, no ore
        [InlineData(true, false, false, true, true, false)]
        [InlineData(false, false, false, true, false, true)]   // a mod's own step: nobody else was there
        [InlineData(false, false, false, false, true, true)]   // off since then
        [InlineData(false, false, false, false, false, false)] // the player stopped it after the watch
        [InlineData(true, false, true, true, false, true)]    // no ore at the planet the focus is at already
        public void StartsAgainAfterFarWatch_OnlyWhatTheWatchStopped(bool itself, bool noGround, bool elsewhere,
            bool away, bool offAlready, bool expected)
        {
            Assert.Equal(expected, SpawnedHarvesterRestore.StartsAgainAfterFarWatch(itself, noGround, elsewhere, away, offAlready));
        }

        [Theory]
        [InlineData(true, true, true, false, true)]
        [InlineData(true, false, false, false, true)]
        [InlineData(true, false, true, true, true)]    // the ground hold after the watch
        [InlineData(true, false, true, false, false)]
        [InlineData(false, false, false, false, false)] // a spawn keeps its own limit
        public void FarWatchWaits_UntilTheShipIsOffRailsAgain(bool farWatch, bool away, bool loaded, bool packed, bool expected)
        {
            Assert.Equal(expected, SpawnedHarvesterRestore.FarWatchWaits(farWatch, away, loaded, packed));
        }

        [Fact]
        public void FarWatch_NotesTheDrillsBeforeTheFocusLeavesTheShip_AndLetsGoAtEveryEnd()
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "FarWatchController.cs"));
            int arm = code.IndexOf("SpawnedHarvesterRestore.ArmForFarWatch(ship);", StringComparison.Ordinal);
            int leave = code.IndexOf("ForceSwitch(drone, \"drone\")", StringComparison.Ordinal);
            Assert.True(arm > 0 && leave > arm, $"arm={arm} leave={leave}");
            int clear = code.IndexOf("private void ClearRefs()", StringComparison.Ordinal);
            int over = code.IndexOf("SpawnedHarvesterRestore.FarWatchOver();", StringComparison.Ordinal);
            int drop = code.IndexOf("ship = null;", clear, StringComparison.Ordinal);
            Assert.True(over > clear && over < drop, $"clear={clear} over={over} drop={drop}");
        }

        [Fact]
        public void CarryIntoSavedFlightState_NothingPending_IsANoOp()
        {
            SpawnedHarvesterRestore.CarryIntoSavedFlightState("OnSave");
            Assert.Equal(0, SpawnedHarvesterRestore.PendingCount);
        }
    }
}
