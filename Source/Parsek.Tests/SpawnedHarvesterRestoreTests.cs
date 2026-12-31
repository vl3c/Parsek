using System;
using System.Collections.Generic;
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
        public void AJump_StartsTheDrillsOfALoadedLandedSpawn()
        {
            Assert.True(SpawnedHarvesterRestore.RestartsForJump(true, true, true));
            Assert.False(SpawnedHarvesterRestore.RestartsForJump(true, false, true));
            Assert.False(SpawnedHarvesterRestore.RestartsForJump(true, true, false));
            Assert.False(SpawnedHarvesterRestore.RestartsForJump(false, false, false));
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

        [Fact]
        public void CarryIntoSavedFlightState_NothingPending_IsANoOp()
        {
            SpawnedHarvesterRestore.CarryIntoSavedFlightState("OnSave");
            Assert.Equal(0, SpawnedHarvesterRestore.PendingCount);
        }
    }
}
