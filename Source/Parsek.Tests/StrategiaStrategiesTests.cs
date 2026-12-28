using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Strategia's own strategy rules (todo STRATEGIA-SUPPORT, part 3): the levels of one strategy
    /// are one strategy, its exclusions count like stock's conflict rule, one slot stays free, and
    /// a level the timeline switches on takes over what the level before it gave.
    /// </summary>
    [Collection("Sequential")]
    public class StrategiaStrategiesTests : IDisposable
    {
        private static readonly Func<double, string> Date = ut => "D" + ut.ToString("F0", CultureInfo.InvariantCulture);
        private const string Ice1 = "FreeIceCream1";
        private const string Ice2 = "FreeIceCream2";
        private const string Ice3 = "FreeIceCream3";
        private const string Pilot1 = "PilotFocus1";
        private const string Engineer1 = "EngineerFocus1";
        private const string Mun = "MoonProgram0";
        private const string Duna = "PlanetaryProgram1";

        public StrategiaStrategiesTests()
        {
            StrategiaStrategies.ResetForTesting();
            StrategySlotLimits.LiveLimitProviderForTesting = null;
        }

        public void Dispose()
        {
            StrategiaStrategies.ResetForTesting();
            StrategySlotLimits.LiveLimitProviderForTesting = null;
            StrategyStockCallScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static StrategyTagInfo Level(string id, string title)
        {
            string family = StrategiaStrategies.FamilyOf(id);
            return new StrategyTagInfo(id, new[] { family }) { Title = title, Family = family };
        }

        private static StrategyTagInfo Program(string id, string title)
        {
            return new StrategyTagInfo(id, new[] { "CelestialBodyProgram", id })
            {
                Title = title,
                IncompatibleGroups = new List<string> { "CelestialBodyProgram" }
            };
        }

        private static List<StrategyTagInfo> Mod()
        {
            var pilot = Level(Pilot1, "Pilot Focus I");
            pilot.IncompatibleTitles = new List<string> { "Engineer Focus", "Scientist Focus" };
            var engineer = Level(Engineer1, "Engineer Focus I");
            engineer.IncompatibleTitles = new List<string> { "Pilot Focus", "Scientist Focus" };
            return new List<StrategyTagInfo>
            {
                Level(Ice1, "Free Ice Cream I"), Level(Ice2, "Free Ice Cream II"), Level(Ice3, "Free Ice Cream III"),
                pilot, engineer, Program(Mun, "The Mun Program"), Program(Duna, "The Duna Program")
            };
        }

        private static GameAction On(double ut, string id) => new GameAction
        {
            UT = ut, Type = GameActionType.StrategyActivate, StrategyId = id, RecordingId = null
        };

        private static GameAction Off(double ut, string id) => new GameAction
        {
            UT = ut, Type = GameActionType.StrategyDeactivate, StrategyId = id, RecordingId = null
        };

        private static StrategyActivationDecision Decide(string id, string[] active, int limit, params GameAction[] rows)
        {
            return StrategyReservationPredicates.EvaluateActivation(
                CommittedFutureIndex.Build(rows, id => true, id => null, null), id, 100.0, active, limit,
                stockStrategies: Mod());
        }

        // ---- levels ----

        [Theory]
        [InlineData("FreeIceCream1", "FreeIceCream")]
        [InlineData("FreeIceCream3", "FreeIceCream")]
        [InlineData("ImpactorProbes", "ImpactorProbe")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void Family_IsTheConfigNameWithoutTheLevel(string name, string family)
        {
            Assert.Equal(family, StrategiaStrategies.FamilyOf(name));
        }

        // catches: II activated now while the timeline activates III later, two rows that switch
        // each other off at every patch.
        [Fact]
        public void AnotherLevelTheTimelineActivatesLater_Refuses()
        {
            var d = Decide(Ice2, new string[0], 5, On(200.0, Ice3), Off(300.0, Ice3));

            Assert.Equal(StrategyActivationBlockKind.ConflictsWithCommitted, d.Kind);
            Assert.Equal("Conflicts with 'Free Ice Cream III' from D200 until D300, blocked by timeline.",
                StrategyReservationPredicates.ExplainActivation(d, id => "Free Ice Cream III", Date).Body);
        }

        [Fact]
        public void ALevelTheTimelineSwitchesOffLater_IsNotReplaced()
        {
            var d = Decide(Ice2, new[] { Ice1 }, 5, Off(200.0, Ice1));

            Assert.Equal(StrategyActivationBlockKind.ReplacesCommitted, d.Kind);
            Assert.Equal("Replaces 'Free Ice Cream I', active until D200, blocked by timeline until then.",
                StrategyReservationPredicates.ExplainActivation(d, id => "Free Ice Cream I", Date).Body);
            // The level is off already, so nothing is replaced.
            Assert.False(Decide(Ice2, new string[0], 5, Off(200.0, Ice1)).Blocked);
        }

        // catches: an upgrade counted as one strategy more.
        [Fact]
        public void AnUpgrade_TakesTheSlotOfTheLevelItReplaces()
        {
            Assert.False(Decide(Ice2, new[] { Ice1 }, 2, On(200.0, Pilot1)).Blocked);
            Assert.Equal(StrategyActivationBlockKind.SlotNeeded,
                Decide(Ice2, new[] { Mun }, 2, On(200.0, Pilot1)).Kind);
            // The timeline's own later upgrade needs no slot either.
            Assert.False(Decide(Pilot1, new[] { Ice1 }, 2, On(200.0, Ice2)).Blocked);
        }

        // ---- exclusions ----

        [Theory]
        [InlineData(Engineer1, Pilot1)]
        [InlineData(Mun, Duna)]
        public void AnExclusionOfALaterActivation_Refuses(string candidate, string later)
        {
            Assert.Equal(StrategyActivationBlockKind.ConflictsWithCommitted,
                Decide(candidate, new string[0], 5, On(200.0, later)).Kind);
        }

        [Fact]
        public void Exclusion_ReadsTheModsOwnTests()
        {
            var mod = Mod();
            var pilot = mod.Find(s => s.Id == Pilot1);
            var mun = mod.Find(s => s.Id == Mun);
            Assert.True(StrategyReservationPredicates.ExclusionRefuses(mod, new[] { Engineer1 }, pilot));
            Assert.False(StrategyReservationPredicates.ExclusionRefuses(mod, new[] { Ice1, Mun }, pilot));
            // A program is not refused by itself.
            Assert.False(StrategyReservationPredicates.ExclusionRefuses(mod, new[] { Mun }, mun));
            Assert.True(StrategyReservationPredicates.ExclusionRefuses(mod, new[] { Duna }, mun));
        }

        // ---- slots ----

        [Fact]
        public void Slots_ComeFromTheGame_LessTheOneTheModKeepsFree()
        {
            Assert.Equal(new[] { 1, 3, 5 }, Limits());
            StrategySlotLimits.LiveLimitProviderForTesting = level => level + 1; // the mod's 2 / 3 / 4
            Assert.Equal(new[] { 2, 3, 4 }, Limits());
            StrategiaStrategies.LoadedForTesting = true;
            Assert.Equal(new[] { 1, 2, 3 }, Limits());
        }

        private static int[] Limits() => new[]
        {
            LedgerOrchestrator.GetStrategySlots(1), LedgerOrchestrator.GetStrategySlots(2),
            LedgerOrchestrator.GetStrategySlots(3)
        };

        [Theory]
        [InlineData(100000, 35000, 65000)]
        [InlineData(35000, 100000, 0)]
        [InlineData(35000, 0, 35000)]
        public void SetupCost_IsLessThePriceOfTheReplacedLevel(double cost, double replaced, double net)
        {
            Assert.Equal(net, StrategiaStrategies.NetCost(cost, replaced));
        }

        // ---- memory ----

        [Fact]
        public void EffectMemory_IsWrittenTheWayTheModReadsIt()
        {
            ConfigNode ticker = StrategiaStrategies.TickerNode(1234.5, 300f, 250f);
            Assert.Equal("ReputationTicker", ticker.GetValue("name"));
            Assert.Equal("1234.5", ticker.GetValue("lastCheck"));
            Assert.Equal("250", ticker.GetValue("reputationGiven"));
            Assert.Equal("40", StrategiaStrategies.TickerNode(0, 40f, 250f).GetValue("reputationGiven"));

            ConfigNode advance = StrategiaStrategies.AdvanceNode();
            Assert.Equal("AdvanceEffect", advance.GetValue("name"));
            Assert.Equal("True", advance.GetValue("isActive"));
        }

        private static Strategies.Strategy MakeLevel(string id, float lastCheck, float given)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var s = (Strategies.Strategy)FormatterServices.GetUninitializedObject(
                typeof(ReStrategia.StrategiaDoubles.UpgradeableStrategy));
            var config = (Strategies.StrategyConfig)FormatterServices.GetUninitializedObject(typeof(Strategies.StrategyConfig));
            typeof(Strategies.StrategyConfig).GetField("name", fields).SetValue(config, id);
            typeof(Strategies.Strategy).GetProperty("Config").SetValue(s, config);
            typeof(Strategies.Strategy).GetField("effects", fields).SetValue(s, new List<Strategies.StrategyEffect>
            {
                new ReStrategia.StrategiaDoubles.ReputationTicker(s)
                    { lastCheck = lastCheck, reputationGiven = given, reputationLimit = 250f }
            });
            return s;
        }

        // catches: a level the timeline switches on again that keeps the date of the last time it
        // was on, and pays every month since at once.
        [Fact]
        public void EffectMemory_StartsAtTheActivation_UnlessALevelHandsOver()
        {
            var one = MakeLevel(Ice1, 200f, 5f);
            var two = MakeLevel(Ice2, 300f, 7f);
            var all = new List<Strategies.Strategy> { one, two };

            var again = new ConfigNode("STRATEGY");
            StrategiaStrategies.AddEffectMemory(again, one, all, 2000000.0, id => false);
            ConfigNode ticker = Assert.Single(again.GetNodes("EFFECT"));
            Assert.Equal("2000000", ticker.GetValue("lastCheck"));
            Assert.Equal("0", ticker.GetValue("reputationGiven"));

            var upgrade = new ConfigNode("STRATEGY");
            StrategiaStrategies.AddEffectMemory(upgrade, two, all, 900.0, id => id == Ice1);
            ticker = Assert.Single(upgrade.GetNodes("EFFECT"));
            Assert.Equal("900", ticker.GetValue("lastCheck"));
            Assert.Equal("5", ticker.GetValue("reputationGiven"));
        }

        // catches: the patch switching off a level whose Activate() is still running, because the
        // replaced level's row was filed first; stock then registers its effects twice.
        [Fact]
        public void ThePatch_WaitsWhileStockSwitchesAStrategy()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            int outer, inner;
            Parsek.Patches.StrategyStockCallScopePatch.Prefix(out outer);
            Parsek.Patches.StrategyStockCallScopePatch.Prefix(out inner);
            Parsek.Patches.StrategyStockCallScopePatch.Postfix(inner);
            Parsek.Patches.StrategyStockCallScopePatch.Finalizer(null, inner);

            Assert.True(StrategyStockCallScope.IsOpen);
            StrategyStatePatcher.PatchStrategies(new StrategiesModule());
            Assert.Contains(lines, l => l.Contains("PatchStrategies: stock is switching a strategy"));

            // The capture postfix of the outer call recalculates with the scope closed.
            Parsek.Patches.StrategyStockCallScopePatch.Postfix(outer);
            Assert.False(StrategyStockCallScope.IsOpen);

            // Stock or a mod threw: only the finalizer ran.
            Parsek.Patches.StrategyStockCallScopePatch.Prefix(out outer);
            Parsek.Patches.StrategyStockCallScopePatch.Prefix(out inner);
            var thrown = new InvalidOperationException();
            Assert.Same(thrown, Parsek.Patches.StrategyStockCallScopePatch.Finalizer(thrown, outer));
            Assert.False(StrategyStockCallScope.IsOpen);
        }

        // catches: the scope closing after the capture postfix, whose recalculation would then
        // patch nothing.
        [Fact]
        public void TheScope_ClosesBeforeTheCapturePostfix()
        {
            var postfix = typeof(Parsek.Patches.StrategyStockCallScopePatch).GetMethod("Postfix",
                BindingFlags.Static | BindingFlags.NonPublic);
            var priority = postfix.GetCustomAttribute<HarmonyLib.HarmonyPriority>();
            Assert.Equal(HarmonyLib.Priority.First, priority.info.priority);
            Assert.Equal(2, new List<MethodBase>(Parsek.Patches.StrategyStockCallScopePatch.TargetMethods()).Count);
        }

        [Fact]
        public void HandOver_OnlyFromALevelSwitchedOffAtThatMoment()
        {
            var index = CommittedFutureIndex.Build(
                new[] { On(10.0, Ice1), Off(50.0, Ice1), On(50.0, Ice2) }, id => true, id => null, null);
            Assert.True(StrategyStatePatcher.SwitchesOffAt(index.StrategyRows(Ice1), 50.0));
            Assert.False(StrategyStatePatcher.SwitchesOffAt(index.StrategyRows(Ice1), 60.0));
            Assert.False(StrategyStatePatcher.SwitchesOffAt(index.StrategyRows(Ice2), 50.0));
            Assert.False(StrategyStatePatcher.SwitchesOffAt(null, 50.0));
        }
    }
}

namespace ReStrategia
{
    /// <summary>Stand-ins with the mod's class and field names. Nested, so a lookup of the mod's
    /// types by full name does not find them.</summary>
    internal static class StrategiaDoubles
    {
        internal class StrategiaStrategy : Strategies.Strategy { }

        internal class UpgradeableStrategy : StrategiaStrategy { }

        internal class ReputationTicker : Strategies.StrategyEffect
        {
            internal double lastCheck;
            internal float reputationGiven;
            internal float reputationLimit;

            internal ReputationTicker(Strategies.Strategy parent) : base(parent) { }
        }
    }
}
