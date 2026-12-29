using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

// Stand-ins for the mods' save-wide managers, found by their full name.
namespace WBIResources
{
    // The mod's own pass over the ships out of range: once an hour of the clock, all of it at once.
    internal sealed class WBIOmniScenario
    {
        internal double Now, Worked;
        internal bool Broken;
        public double cycleStartTime;

        public void FixedUpdate()
        {
            if (Broken) throw new System.InvalidOperationException("no ship");
            if (Now - cycleStartTime < 3600.0) return;
            Worked += Now - cycleStartTime;
            cycleStartTime = Now;
        }
    }
}

namespace WildBlueIndustries
{
    internal sealed class WBIOmniManager
    {
        internal int Passes;
        public void FixedUpdate() { Passes++; }
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// The laboratories and converters of Wild Blue Industries (MOLE, Pathfinder, Psi Wedge): what a
    /// laboratory pays carries a reason that names its part, also after Parsek put the ship back, so
    /// a repeat after a rewind is counted once; and a time jump is working time for the ships that
    /// were there, not for one put back. Todo WILD-BLUE-LAB-SCIENCE-TWICE, WILD-BLUE-LAB-PAID-FOR-A-TIME-JUMP.
    /// </summary>
    [Collection("Sequential")]
    public class WildBlueTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public WildBlueTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            ModMoneyScope.ResetForTesting();
            SpawnIdentityMap.Clear();
        }

        public void Dispose()
        {
            ModMoneyScope.ResetForTesting();
            SpawnIdentityMap.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable IDE0051, IDE0060, CS0649
        private class Converter
        {
            protected virtual void produceYieldResources(double yieldMultiplier, string message) { }
        }

        private class Helper
        {
            public Part part;
            public void OnTransmitComplete() { }
        }

        private class GeoLab
        {
            protected virtual bool perfomBiomeAnalysys() { return true; }
        }

        private class RenamedGeoLab
        {
            protected virtual bool PerformBiomeAnalysis() { return true; }
        }
#pragma warning restore IDE0051, IDE0060, CS0649

        private static Func<string, Type> Types(params (string name, Type type)[] known)
            => name => known.Where(k => k.name == name).Select(k => k.type).FirstOrDefault();

        // ---------------- finding the methods ----------------

        // catches: only one of the two plugin families hooked.
        [Fact]
        public void PayingMethods_AreFound_InBothPluginFamilies()
        {
            var missing = new List<string>();
            List<MethodBase> found = WildBlueCompat.FindMethods(Types(
                ("WBIResources.WBIOmniConverter", typeof(Converter)), ("WBIScience.TransmitHelper", typeof(Helper)),
                ("WBIResources.WBIGeoLab", typeof(GeoLab))), missing);
            Assert.Equal(new[] { "produceYieldResources", "OnTransmitComplete", "perfomBiomeAnalysys" },
                found.Select(m => m.Name));

            found = WildBlueCompat.FindMethods(Types(
                ("WildBlueIndustries.WBIOmniConverter", typeof(Converter)),
                ("WildBlueIndustries.TransmitHelper", typeof(Helper)),
                ("WildBlueIndustries.WBIGeoLab", typeof(GeoLab))), missing);
            Assert.Equal(3, found.Count);
            Assert.Empty(missing);
        }

        [Fact]
        public void ARenamedMethod_IsReported_AndAnAbsentModIsNot()
        {
            var missing = new List<string>();
            Assert.Empty(WildBlueCompat.FindMethods(Types(), missing));
            Assert.Empty(missing);
            Assert.Empty(WildBlueCompat.FindMethods(Types(("WBIResources.WBIGeoLab", typeof(RenamedGeoLab))), missing));
            Assert.Equal("WBIResources.WBIGeoLab.perfomBiomeAnalysys", Assert.Single(missing));
        }

        [Fact]
        public void WithoutTheMods_NothingIsHooked_AndNothingIsWarned()
        {
            Assert.Empty(WildBlueCompat.ResolveTargets());
            Assert.Contains(logLines, l => l.Contains("[WildBlue]") && l.Contains("its hook is skipped"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void APayerWithoutAPart_OpensNoScope()
        {
            MethodInfo method = typeof(Helper).GetMethod("OnTransmitComplete");
            Assert.Equal(0, WildBlueCompat.Open(new Helper(), method));
            Assert.Equal(0, WildBlueCompat.Open(new object(), method));
            Assert.Equal(0, WildBlueCompat.Open(null, method));
            WildBlueCompat.Close(0);
            Assert.Null(ModMoneyScope.CurrentReason);
        }

        // ---------------- the reason ----------------

        [Fact]
        public void TwoLaboratories_AreToldApart_AndReadTheSame()
        {
            string first = WildBlueCompat.LaboratoryReason(11u);
            string second = WildBlueCompat.LaboratoryReason(22u);
            Assert.NotEqual(first, second);
            Assert.Equal("Wild Blue: laboratory science", ModMoneyScope.DisplayReason(first));
            Assert.Equal("Wild Blue: laboratory science", ModMoneyScope.DisplayReason(second));
            Assert.Null(WildBlueCompat.LaboratoryReason(0u));
        }

        [Fact]
        public void ABiomeAnalysis_IsNamedByPlanetAndBiome()
        {
            string highlands = WildBlueCompat.BiomeReason("Duna", "Highlands");
            Assert.NotEqual(highlands, WildBlueCompat.BiomeReason("Mun", "Highlands"));
            Assert.NotEqual(highlands, WildBlueCompat.BiomeReason("Duna", "Midlands"));
            Assert.Equal("Wild Blue: biome analysis", ModMoneyScope.DisplayReason(highlands));
            Assert.Null(WildBlueCompat.BiomeReason(null, "Highlands"));
        }

        private static void Spawn(uint from, uint to)
        {
            SpawnIdentityMap.Add(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), 1u,
                new Dictionary<uint, uint> { { from, to } }, null);
        }

        // catches: the laboratory of a ship Parsek put back being taken for another one, so what it
        // earns again counts twice.
        [Fact]
        public void ALaboratoryPutBackAgain_KeepsItsReason()
        {
            string flown = WildBlueCompat.LaboratoryReason(100u);
            Spawn(100u, 200u);       // put back at the end of its recording
            Spawn(100u, 300u);       // and again after a rewind
            Spawn(300u, 400u);       // recorded further, and that part put back
            foreach (uint part in new[] { 100u, 200u, 300u, 400u })
                Assert.Equal(flown, WildBlueCompat.LaboratoryReason(part));
            Assert.Equal(500u, SpawnIdentityMap.OriginalPartUid(500u));
            Assert.NotEqual(flown, WildBlueCompat.LaboratoryReason(500u));
        }

        [Fact]
        public void ALoopInADamagedSave_Ends()
        {
            Spawn(1u, 2u);
            Spawn(2u, 1u);
            Assert.NotEqual(0u, SpawnIdentityMap.OriginalPartUid(1u));
        }

        // The whole rule: 10 science before a rewind, 12 again from the ship Parsek put back.
        [Fact]
        public void ScienceEarnedAgainAfterARewind_CountsOnce_AndAnotherLaboratoryInFull()
        {
            GameAction kept = LiveOnlyIncome.BuildChangeRow(StockPool.Science, 10.0, 500.0, WildBlueCompat.LaboratoryReason(100u));
            kept.CaptureSequence = 1;
            Spawn(100u, 200u);
            GameAction again = LiveOnlyIncome.BuildChangeRow(StockPool.Science, 12.0, 480.0, WildBlueCompat.LaboratoryReason(200u));
            again.CaptureSequence = 11;
            GameAction other = LiveOnlyIncome.BuildChangeRow(StockPool.Science, 3.0, 490.0, WildBlueCompat.LaboratoryReason(777u));
            other.CaptureSequence = 12;
            var rewind = new List<TimelineBreak>
            {
                new TimelineBreak { CaptureHighWater = 10, UT = 100.0, Kind = "PlainRewind" },
            };

            List<LiveOnlyAbsorbDecision> decisions = LiveOnlyIncome.DecideAbsorb(
                new List<GameAction> { again, other, kept }, rewind, 0);

            LiveOnlyAbsorbDecision only = Assert.Single(decisions);
            Assert.Same(kept, only.Row);
            Assert.Equal(10.0, only.Absorbed, 6);
        }

        // ---------------- time jumps ----------------

        [Theory]
        [InlineData("WBIOmniConverter")]
        [InlineData("WBIResourceConverter")]
        [InlineData("WBIBasicScienceLab")]
        [InlineData("WBIExperimentLab")]
        [InlineData("GeoSurveyCamera")]
        [InlineData("WBIModuleGreenhouse")]
        [InlineData("WBIGreenhouse")]
        [InlineData("WBIBreakableResourceConverter")]
        [InlineData("WBIPowerGenerator")]
        [InlineData("WBIModuleResourceConverterExtended")]
        public void AConverterPutBackAfterAJump_KeepsOnlyTheCyclesItOwed(string moduleName)
        {
            var ship = new ConfigNode("VESSEL");
            ConfigNode part = ship.AddNode("PART");
            ConfigNode working = part.AddNode("MODULE");
            working.AddValue("name", moduleName);
            working.AddValue("lastUpdateTime", "990");
            working.AddValue("cycleStartTime", "900.5");
            ConfigNode neverRan = part.AddNode("MODULE");
            neverRan.AddValue("name", moduleName);
            neverRan.AddValue("lastUpdateTime", "0");
            neverRan.AddValue("cycleStartTime", "0");

            int shifted = ConverterJumpPolicy.ShiftSpawnSnapshotModules(ship,
                new List<KeyValuePair<double, double>> { new KeyValuePair<double, double>(1000.0, 51000.0) },
                51000.0, 990.0, name => true, out _);

            Assert.Equal(1, shifted);
            Assert.Equal("50990", working.GetValue("lastUpdateTime"));
            Assert.Equal("50900.5", working.GetValue("cycleStartTime"));
            Assert.Equal("0", neverRan.GetValue("lastUpdateTime"));
            Assert.Equal("0", neverRan.GetValue("cycleStartTime"));
        }

        // catches: a cycle that began before the jump starting over when the ship is put back, so the
        // work of the recording's last hours is lost. Recorded to 910, rewound to 340, jumped to 50000.
        [Fact]
        public void AShipPutBackAfterAJump_KeepsTheProgressOfItsCycle()
        {
            var ship = new ConfigNode("VESSEL");
            ConfigNode module = ship.AddNode("PART").AddNode("MODULE");
            module.AddValue("name", "WBIExperimentLab");
            module.AddValue("lastUpdateTime", "910");
            module.AddValue("cycleStartTime", "355.5");

            int shifted = ConverterJumpPolicy.ShiftSpawnSnapshotModules(ship,
                new List<KeyValuePair<double, double>> { new KeyValuePair<double, double>(340.0, 50000.0) },
                50000.0, 910.0, name => true, out double removed);

            Assert.Equal(1, shifted);
            Assert.Equal(49090.0, removed);
            Assert.Equal("50000", module.GetValue("lastUpdateTime"));
            Assert.Equal("49445.5", module.GetValue("cycleStartTime"));
        }

        // catches: the jump taken out of the ships out of range (the clock moved, nothing worked), and
        // the pass left to the mod's next fixed update, which would count a ship put back by then too.
        [Fact]
        public void ShipsOutOfRange_WorkTheWholeJump_BeforeAShipIsPutBack()
        {
            var current = new WBIResources.WBIOmniScenario { cycleStartTime = 900.0, Now = 51000.0 };
            var older = new WildBlueIndustries.WBIOmniManager();

            int ran = ConverterJumpPolicy.RunModScenarios(new object[] { null, new GeoLab(), current, older });

            Assert.Equal(1, ran);
            Assert.Equal(50100.0, current.Worked);
            Assert.Equal(51000.0, current.cycleStartTime);
            // The older plugin counts every pass as one hour, so an extra one would be extra work.
            Assert.Equal(0, older.Passes);
            Assert.Equal(0, ConverterJumpPolicy.RunModScenarios(null));
        }

        [Fact]
        public void AFaultInTheModsPass_DoesNotStopTheJump()
        {
            var broken = new WBIResources.WBIOmniScenario { Broken = true };

            Assert.Equal(0, ConverterJumpPolicy.RunModScenarios(new object[] { broken }));
            Assert.Contains(logLines, l => l.Contains("[TimeJump]") && l.Contains("WBIOmniScenario threw InvalidOperationException: no ship"));
        }
    }
}
