using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Strategia's direct payments (todo STRATEGIA-SUPPORT, part 2): the paying methods are found
    /// by name in either mod, each payment gets a reason that survives a level change and keeps
    /// two ships apart, and what its effects take off a gross stock price is a leg of that row.
    /// The stand-ins carry the method names of ReStrategia 2.0.0, the same as the original's.
    /// </summary>
    [Collection("Sequential")]
    public class StrategiaPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public StrategiaPatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            ModMoneyScope.ResetForTesting();
            ConversionCauseScope.ResetForTesting();
        }

        public void Dispose()
        {
            ModMoneyScope.ResetForTesting();
            ConversionCauseScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable IDE0051, IDE0060
        private class Ticker
        {
            public void DoCheck() { }
            protected void OnUnregister() { }
        }

        private class Program
        {
            public void OnDeactivate() { }
            protected void OnUnregister() { }
        }

        private class OrbitBonus
        {
            private void HandleVessel(Vessel vessel) { }
        }
#pragma warning restore IDE0051, IDE0060

        private static Func<string, Type> Types(params (string name, Type type)[] known)
            => name => known.Where(k => k.name == name).Select(k => k.type).FirstOrDefault();

        // ------------------------------------------------------------------
        // Finding the methods
        // ------------------------------------------------------------------

        [Fact]
        public void ModAbsent_HooksAreSkipped()
        {
            Assert.False(StrategiaCompat.IsLoaded("a"));
            Assert.False(StrategiaCompat.IsLoaded("b"));
            Assert.Single(logLines, l => l.Contains("[Strategia]") && l.Contains("not loaded"));
            Assert.Empty(StrategiaCompat.FindMethods(StrategiaCompat.PlainMethods, Types(), null));
        }

        // catches: only one of the two mods found, or a renamed method passing in silence.
        [Theory]
        [InlineData("ReStrategia")]
        [InlineData("Strategia")]
        public void Methods_AreFound_InEitherMod(string space)
        {
            Func<string, Type> resolve = Types((space + ".ReputationTicker", typeof(Ticker)),
                (space + ".ContractEffect", typeof(Program)), (space + ".OrbitWeightBonus", typeof(OrbitBonus)));
            var missing = new List<string>();
            List<MethodBase> plain = StrategiaCompat.FindMethods(StrategiaCompat.PlainMethods, resolve, missing);
            Assert.Equal(new[] { "DoCheck", "OnUnregister", "OnDeactivate" }, plain.Select(m => m.Name));
            // The program's own OnUnregister cancels its contract, which stock charges itself.
            Assert.DoesNotContain(plain, m => m.DeclaringType == typeof(Program) && m.Name == "OnUnregister");
            Assert.Empty(missing);
            Assert.Single(StrategiaCompat.FindMethods(StrategiaCompat.SubjectMethods, resolve, missing));
            Assert.Equal(new[] { space + ".CurrencyOperationKerbalRecovery.OnKerbalStatusChange",
                space + ".CurrencyOperationFacilityDestruction.OnKSCStructureCollapsing" }, missing);
        }

        // ------------------------------------------------------------------
        // The reason
        // ------------------------------------------------------------------

        [Theory]
        [InlineData("Massive Launches I", "Massive Launches")]
        [InlineData("Massive Launches II", "Massive Launches")]
        [InlineData("Massive Launches III", "Massive Launches")]
        [InlineData("Mun Program", "Mun Program")]
        [InlineData("III", "III")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void FamilyTitle_LeavesOutTheLevel(string title, string family)
        {
            Assert.Equal(family, StrategiaCompat.FamilyTitle(title));
        }

        // catches: an upgrade between two repeats making the second one a new payment, or two
        // ships (kerbals, biomes) sharing one.
        [Fact]
        public void Reason_IsTheStrategyAndWhatItPaidFor()
        {
            string one = StrategiaCompat.ReasonFor("Massive Launches I", "HandleVessel", "ship a");
            Assert.Equal(one, StrategiaCompat.ReasonFor("Massive Launches III", "HandleVessel", "ship a"));
            Assert.NotEqual(one, StrategiaCompat.ReasonFor("Massive Launches I", "HandleVessel", "ship b"));
            Assert.Equal("Strategia: Massive Launches", ModMoneyScope.DisplayReason(one));
            Assert.Equal("Strategia: Mun Program, cancelled",
                StrategiaCompat.ReasonFor("Mun Program", StrategiaCompat.CancelMethod, null));
            Assert.Null(StrategiaCompat.ReasonFor(null, "DoCheck", null));
        }

        // catches: another experiment in the same biome paying a second time.
        [Fact]
        public void ExplorationSubject_IsThePlaceNotTheExperiment()
        {
            Assert.Equal("biome Mun Midlands", StrategiaCompat.ExplorationSubject(false, "Mun", "Midlands"));
            Assert.Equal("body Mun", StrategiaCompat.ExplorationSubject(true, "Mun", "Midlands"));
            Assert.Null(StrategiaCompat.ExplorationSubject(true, null, "Midlands"));
        }

        [Fact]
        public void NoStrategy_OpensNoScope()
        {
            MethodBase method = typeof(Ticker).GetMethod("DoCheck");
            Assert.Equal(0, StrategiaCompat.OpenPlain(new Ticker(), method));
            Assert.Equal(0, StrategiaCompat.OpenFor(null, method, "x"));
            StrategiaCompat.Close(0);
            Assert.Null(ModMoneyScope.CurrentReason);
        }

        // ------------------------------------------------------------------
        // Prices another strategy changes
        // ------------------------------------------------------------------

        // catches: the level discount or the cheaper hire left out of the ledger (the walk then
        // charges the full price and the next update takes the difference from the player).
        [Theory]
        [InlineData("StrategySetup")]
        [InlineData("CrewRecruited")]
        public void DiscountOnAGrossPrice_IsALeg(string reason)
        {
            List<StrategyConversionLeg> legs = StrategyConversionCapture.EvaluateLegs(
                new StrategyConversionQuery { Reason = reason, InputFunds = -100000f, DeltaFunds = 75000f });
            Assert.Single(legs);
            Assert.Equal(75000.0, legs[0].Delta, 3);
        }

        // catches: Media Circus' extra loss on a kerbal's death counted in the death's own row
        // (which copies what stock applied) and again as a leg.
        [Theory]
        [InlineData("VesselLoss", 0)]
        [InlineData("ContractDecline", 0)]
        [InlineData("StrategyInput", 0)]
        [InlineData("Progression", 1)]
        public void ReputationLeg_OnlyWhereTheRowIsNotWhatStockApplied(string reason, int expected)
        {
            List<StrategyConversionLeg> legs = StrategyConversionCapture.EvaluateLegs(
                new StrategyConversionQuery { Reason = reason, InputReputation = -10f, DeltaReputation = -25f });
            Assert.Equal(expected, legs.Count);
        }

        [Fact]
        public void SetupHireAndTech_AreCauses_KeyedLikeTheirRows()
        {
            var setup = new GameAction { Type = GameActionType.StrategyActivate, StrategyId = "IceCream2", SetupCost = 50000f };
            var hire = new GameAction { Type = GameActionType.KerbalHire, KerbalName = "Bob Kerman", HireCost = 20000f };
            var tech = new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 5f };
            var modCost = LiveOnlyIncome.BuildChangeRow(StockPool.Science, -5, 1, "ResearchBodies: Duna");
            Assert.Equal("IceCream2", ConversionCause.KeyOf(setup));
            Assert.Equal("Bob Kerman", ConversionCause.KeyOf(hire));
            Assert.Equal("basicRocketry", ConversionCause.KeyOf(tech));
            Assert.Null(ConversionCause.KeyOf(modCost));
            foreach (GameAction row in new[] { setup, hire, tech })
                Assert.True(ConversionCause.IsCauseType(row.Type));
            setup.Effective = false;
            Assert.Equal(0f, ConversionLegBinding.CauseShare(setup, StockPool.Funds));
            Assert.Equal(1f, ConversionLegBinding.CauseShare(hire, StockPool.Funds));
        }

        // catches: a correct discounted setup, hire or tech node warned about as a mismatch.
        [Fact]
        public void Reconcile_AddsTheLegsOfItsOwnRowAndPool()
        {
            GameAction Leg(GameActionType cause, StockPool source, string key, GameAction row)
            {
                row.ConversionCause = new ConversionCause { Type = cause, SourcePool = source, Key = key }.Format();
                row.UT = 100;
                return row;
            }
            var rows = new List<GameAction>
            {
                Leg(GameActionType.StrategyActivate, StockPool.Funds, "IceCream2", new GameAction {
                    Type = GameActionType.FundsEarning, FundsSource = FundsEarningSource.Strategy, FundsAwarded = 50000f }),
                Leg(GameActionType.KerbalHire, StockPool.Funds, "Bob Kerman", new GameAction {
                    Type = GameActionType.FundsEarning, FundsSource = FundsEarningSource.Strategy, FundsAwarded = 15000f }),
                Leg(GameActionType.ScienceSpending, StockPool.Science, "basicRocketry", new GameAction {
                    Type = GameActionType.StrategyScienceDebit, ConversionSource = StrategyConversionSource.Converter, Cost = 5f }),
            };
            Assert.Equal(50000.0, KscActionReconciler.SumCausedStrategyLegs(rows, 100, "StrategySetup", StockPool.Funds), 3);
            Assert.Equal(0.0, KscActionReconciler.SumCausedStrategyLegs(rows, 100, "StrategySetup", StockPool.Reputation), 3);
            Assert.Equal(15000.0, KscActionReconciler.SumCausedStrategyLegs(rows, 100, "CrewRecruited", StockPool.Funds), 3);
            Assert.Equal(-5.0, KscActionReconciler.SumCausedStrategyLegs(
                rows, 100, LedgerOrchestrator.TechResearchScienceReasonKey, StockPool.Science), 3);
        }
    }
}
