using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What MKS colonies and WOLF pay counts once, however often the player goes back to before it
    /// (todo USI-KONSTRUCTION-AND-MKS), and what a ship earns after a saved flight is new.
    /// </summary>
    [Collection("Sequential")]
    public class UsiColonyTests : IDisposable
    {
        private const uint BaseA = 7100u, BaseB = 7200u;
        private readonly string guidA = Guid.NewGuid().ToString(), guidB = Guid.NewGuid().ToString();
        private readonly List<string> logLines = new List<string>();

        public UsiColonyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            Clear();
        }

        public void Dispose()
        {
            Clear();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Clear()
        {
            SpawnIdentityMap.Clear();
            ModMoneyScope.ResetForTesting();
            UsiColonies.ResetForTesting();
        }

        // The mod's KolonizationEntry, as far as Parsek reads it.
        private class Entry
        {
            public string VesselId { get; set; }
            public double LastUpdate { get; set; }
            public double Science { get; set; }
            public double Rep { get; set; }
            public double Funds { get; set; }
        }

#pragma warning disable IDE0051, IDE0060
        private class Depot { protected void EstablishDepot(bool isSurvey) { } }
        private class Converter { protected virtual void ConnectToDepot() { } }
        private class Transporter : Converter { protected override void ConnectToDepot() { } }
        private class CrewTransporter : Transporter { protected override void ConnectToDepot() { } }
        private static class Rewards
        {
            public static void AddTransportFunds(int payload) { }
            public static void AddDepotFunds(bool home) { }
            public static void AddReputation(int points, bool home) { }
            public static void AddScience(bool home) { }
        }
#pragma warning restore IDE0051, IDE0060

        // ---------------- what a colony is known by ----------------

        [Fact]
        public void EachColony_IsOwedItsOwnAmounts_AndSmallOnesArePaidLater()
        {
            List<ModMoneyScope.Payer> owed = UsiColonies.ColoniesOwed(new object[]
            {
                new Entry { VesselId = guidA, LastUpdate = 90, Science = 50, Rep = 0.5, Funds = 200 },
                new Entry { VesselId = guidB, LastUpdate = 95, Science = 1 },
                new Entry { VesselId = "gone", LastUpdate = 80, Rep = 4 },
            }, id => id == guidA ? BaseA : 0u);

            Assert.Equal(new[] { "colony 7100", "colony gone" }, owed.Select(o => o.Subject));
            Assert.Equal((50.0, 0.0, 200.0, 90.0), (owed[0].Science, owed[0].Reputation, owed[0].Funds, owed[0].EarnedUT));
            Assert.Equal((BaseA, 0u), (owed[0].PartId, owed[1].PartId));
        }

        private static ConfigNode Ship(params uint[] parts)
        {
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("root", "0");
            foreach (uint part in parts) ship.AddNode("PART").AddValue("uid", part.ToString());
            return ship;
        }

        // Parsek puts a ship back under a new vessel id and new part ids; what the mod owes the old id
        // belongs to the same colony.
        [Fact]
        public void AColonyParsekPutBack_IsTheSameColony_UnderBothItsIds()
        {
            SpawnIdentityMap.Add(guidB, guidA, 1u, new Dictionary<uint, uint> { { BaseA, 9900u } }, null);
            var flights = new[]
            {
                new Recording { RecordingId = "other", RecordedVesselGuid = Guid.NewGuid().ToString("N"), VesselSnapshot = Ship(5u) },
                new Recording { RecordingId = "visit", RecordedVesselGuid = Guid.Parse(guidA).ToString("N"), VesselSnapshot = Ship(BaseA, 6u) },
            };
            Func<string, uint> inWorld = guid => guid == Guid.Parse(guidB).ToString("N") ? 9900u : 0u;

            Assert.Equal(BaseA, UsiColonies.ShipPart(guidB, inWorld, () => throw new InvalidOperationException("not asked")));
            Assert.Equal(BaseA, UsiColonies.ShipPart(guidA, inWorld, () => flights));
            Assert.Equal(0u, UsiColonies.ShipPart(Guid.NewGuid().ToString(), inWorld, () => flights));
            Assert.Equal(0u, UsiColonies.ShipPart(null, inWorld, () => flights));
        }

        // ---------------- the rows ----------------

        [Fact]
        public void OnePaymentForThePlanet_IsARowForEachColony_AndTheRowsAddUp()
        {
            var owed = new List<ModMoneyScope.Payer>
            {
                new ModMoneyScope.Payer { Subject = "colony 1", PartId = 1u, EarnedUT = 90, Science = 30, Funds = 100 },
                new ModMoneyScope.Payer { Subject = "colony 2", PartId = 2u, EarnedUT = 95, Science = 10, Reputation = 8 },
            };
            int scope = UsiColonies.OpenFor("MKS: Duna colony", owed);
            // A strategy took a quarter of the science, and stock's curve half of the reputation.
            Assert.Equal(2, LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery { InputScience = 30f }, 100, "MKS: Duna colony"));
            Assert.Equal(1, LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery { InputFunds = 100f }, 100, "MKS: Duna colony"));
            Assert.True(LiveOnlyIncome.CaptureModReputation(4.0, 100, "MKS: Duna colony"));
            PayingMods.Close(scope);

            List<GameAction> science = Ledger.Actions.Where(a => a.Type == GameActionType.ScienceLabEarning).ToList();
            Assert.Equal(new[] { 22.5f, 7.5f }, science.Select(a => a.ScienceAwarded));
            Assert.Equal(new[] { "MKS: Duna colony [colony 1]", "MKS: Duna colony [colony 2]" }, science.Select(a => a.IncomeReason));
            Assert.Equal(new[] { (1u, 90.0), (2u, 95.0) }, science.Select(a => (a.PayerPartId, a.EarnedUT)));
            Assert.Equal((100f, 1u), Ledger.Actions.Where(a => a.Type == GameActionType.FundsEarning).Select(a => (a.FundsAwarded, a.PayerPartId)).Single());
            Assert.Equal((4f, 2u), Ledger.Actions.Where(a => a.Type == GameActionType.ReputationEarning).Select(a => (a.NominalRep, a.PayerPartId)).Single());
            Assert.Null(ModMoneyScope.CurrentPayers);
            Assert.Equal("MKS: Duna colony", ModMoneyScope.DisplayReason(science[0].IncomeReason));
        }

        [Fact]
        public void APlanetThatOwesNothing_OpensNoScope()
        {
            Assert.Equal(0, UsiColonies.OpenFor("MKS: Duna colony", new List<ModMoneyScope.Payer>()));
            Assert.Null(ModMoneyScope.CurrentReason);
        }

        // ---------------- counted once ----------------

        private static GameAction Paid(double ut, long captured, double science, double earnedBy, uint part = BaseA)
        {
            var rows = new List<GameAction>();
            LiveOnlyIncome.AddChangeRows(rows, StockPool.Science, science, ut, "MKS: Duna colony",
                new[] { new ModMoneyScope.Payer { Subject = "colony " + part, PartId = part, EarnedUT = earnedBy, Science = science } });
            rows[0].CaptureSequence = captured;
            return rows[0];
        }

        // What the career holds at the end. A flight named "visit" that ended with base A at
        // visitEnds, when that is a time.
        private static double Held(double visitEnds, (long hw, double ut)[] rewinds, params GameAction[] rows)
            => HeldAfter(double.IsNaN(visitEnds) ? new (long, double)[0] : new[] { (6L, visitEnds) }, rewinds, rows);

        // The same after any saved flights of base A: when each was filed and when it ended.
        private static double HeldAfter((long filed, double end)[] visits, (long hw, double ut)[] rewinds, params GameAction[] rows)
            => HeldAfter(visits, rewinds.Select(b =>
                new TimelineBreak { CaptureHighWater = b.hw, UT = b.ut, Kind = "PlainRewind" }).ToList(), rows);

        private static double HeldAfter((long filed, double end)[] visits, List<TimelineBreak> breaks, GameAction[] rows)
        {
            var all = rows.ToList();
            foreach ((long filed, double end) in visits)
                all.Add(new GameAction { UT = end, CaptureSequence = filed, Type = GameActionType.KerbalAssignment, RecordingId = "visit" + filed });
            List<GameAction> sorted = RecalculationEngine.SortActions(all);
            double absorbed = LiveOnlyIncome.DecideAbsorb(sorted, breaks, 1,
                part => part != BaseA ? null : visits.Select(v =>
                    new LiveOnlyIncome.SavedLabFlight { RecordingId = "visit" + v.filed, EndUT = v.end }).ToList()).Sum(d => d.Absorbed);
            return rows.Sum(r => (double)r.ScienceAwarded) - absorbed;
        }

        private const double NoFlight = double.NaN;
        private static readonly (long, double)[] RewoundTo100 = { (10L, 100.0) };

        // MUTATION NOTE: with no scope the payments were nameless adjustments and both counted (130).
        [Fact]
        public void AColonyPaidAgainAfterARewind_CountsOnce()
            => Assert.Equal(70.0, Held(NoFlight, RewoundTo100, Paid(180, 5, 60, 179), Paid(220, 11, 70, 219)), 4);

        // catches: one running total for the planet, which takes the second colony's money away.
        [Fact]
        public void AnotherColonyOfThePlanet_IsAnotherPayment()
            => Assert.Equal(85.0, Held(NoFlight, RewoundTo100, Paid(180, 5, 60, 179), Paid(220, 11, 25, 219, BaseB)), 4);

        // The base comes back as the saved flight left it, with nothing owed: 20 more is new.
        [Fact]
        public void WhatAColonyEarnsAfterASavedFlight_IsNew()
            => Assert.Equal(80.0, Held(200, RewoundTo100, Paid(180, 5, 60, 179), Paid(300, 11, 20, 299)), 4);

        // The mod keeps what it owed the base at the rewind under the base's old id, 50 of the 60 the
        // saved flight was paid. It pays them beside the new earnings, or before the flight's date.
        // MUTATION NOTE: without EarnedUT these hold 130, 110 and 130.
        [Theory]
        [InlineData(300, 20, 80)]
        [InlineData(300, 0, 60)]
        [InlineData(120, 20, 80)]
        public void WhatTheModStillOwesTheOldShip_IsPartOfTheSavedPayment(double paidAt, double newScience, double held)
        {
            var rows = new List<GameAction> { Paid(180, 5, 60, 179), Paid(paidAt, 11, 50, 95) };
            if (newScience > 0) rows.Add(Paid(300, 12, newScience, 299));

            Assert.Equal(held, Held(200, RewoundTo100, rows.ToArray()), 4);
        }

        // Rewound twice to the same save: the old debt is there again each time.
        [Fact]
        public void ASecondRewind_CountsTheOldDebtOnceToo()
            => Assert.Equal(90.0, Held(200, new[] { (10L, 100.0), (20L, 100.0) },
                Paid(180, 5, 60, 179), Paid(300, 11, 50, 95), Paid(300, 12, 20, 299),
                Paid(320, 21, 50, 95), Paid(320, 22, 30, 319)), 4);

        // Paid twice before the rewind, once on each side of its date: two payments, both kept.
        // MUTATION NOTE: matched with each other they took the 20 of new money away.
        [Fact]
        public void APaymentFromBeforeTheRewindDate_IsNotTakenForPartOfALaterOne()
            => Assert.Equal(110.0, Held(200, RewoundTo100, Paid(50, 3, 30, 49), Paid(180, 5, 60, 179), Paid(300, 11, 20, 299)), 4);

        // The visit that was paid the old debt was saved too, so both payments are held from then on.
        [Theory]
        [InlineData(300, 0, 80)]
        [InlineData(120, 0, 80)]
        [InlineData(300, 25, 105)] // and the third timeline is paid the debt and 25 of its own
        [InlineData(120, 25, 105)]
        public void AnOldDebtPaidInASavedFlight_CountsOnceOnTheNextTimelineToo(double paidAt, double third, double held)
        {
            var rows = new List<GameAction> { Paid(180, 5, 60, 179), Paid(paidAt, 11, 50, 95), Paid(300, 12, 20, 299) };
            if (third > 0) rows.AddRange(new[] { Paid(400, 21, 50, 95), Paid(400, 22, third, 399) });

            Assert.Equal(held, HeldAfter(new[] { (6L, 200.0), (15L, 350.0) }, new[] { (10L, 100.0), (20L, 100.0) }, rows.ToArray()), 4);
        }

        // Found by random histories (ColonyPaymentHistoryTests): rewinds to saves of older timelines. Each row is UT, earned by,
        // amount, capture number; each break capture number, UT and the timeline the save was made on.
        public static IEnumerable<object[]> OlderSaves()
        {
            // The flight saved in between had the base from before the first payment: its 70 holds the 60.
            yield return new object[] { 70.0, new[] { 15, 350 }, new[] { 10, 100, 0, 20, 190, 0 },
                new double[] { 180, 179, 60, 5, 220, 219, 70, 11 } };
            // The debt grew on the first timeline past the UT of the payment the second one holds.
            yield return new object[] { 190.0, new[] { 15, 250 }, new[] { 10, 100, 0, 20, 190, 0 },
                new double[] { 150, 150, 150, 11, 260, 190, 190, 21 } };
            // The flight that holds the first payment was flown on the third timeline only.
            yield return new object[] { 170.0, new[] { 25, 250 }, new[] { 10, 100, 0, 20, 190, 0 },
                new double[] { 150, 150, 150, 5, 170, 170, 170, 11 } };
            // The second rewind goes further back, and another base collects the old debt first.
            yield return new object[] { 240.0, new[] { 15, 200 }, new[] { 10, 120, 0, 20, 80, 0 },
                new double[] { 100, 100, 100, 5, 140, 140, 40, 11, 90, 80, 80, 21, 300, 300, 100, 22 } };
            // The flight was over before the date of the older save, so that save's base never left.
            yield return new object[] { 60.0, new[] { 15, 30 }, new[] { 10, 5, 0, 20, 40, 0 },
                new double[] { 10, 10, 10, 11, 60, 60, 60, 21 } };
        }

        [Theory]
        [MemberData(nameof(OlderSaves))]
        public void ASecondRewindToAnOlderSave_CountsEachEarningOnce(double held, int[] visit, int[] rewinds, double[] paid)
        {
            var rows = new List<GameAction>();
            for (int i = 0; i < paid.Length; i += 4) rows.Add(Paid(paid[i], (long)paid[i + 3], paid[i + 2], paid[i + 1]));
            var breaks = new List<TimelineBreak>();
            for (int i = 0; i < rewinds.Length; i += 3)
                breaks.Add(new TimelineBreak { CaptureHighWater = rewinds[i], UT = rewinds[i + 1], Kind = "PlainRewind", SavedOnPlusOne = rewinds[i + 2] + 1 });

            Assert.Equal(held, HeldAfter(new[] { ((long)visit[0], (double)visit[1]) }, breaks, rows.ToArray()), 4);
        }

        // The rewind went to after the payment: nothing is owed twice, all of it is new.
        [Fact]
        public void APaymentBeforeTheRewindDate_IsHistoryForBoth()
            => Assert.Equal(110.0, Held(200, new[] { (10L, 190.0) }, Paid(180, 5, 60, 179), Paid(300, 11, 50, 299)), 4);

        [Fact]
        public void WithoutARewind_EveryPaymentCounts()
            => Assert.Equal(110.0, Held(200, new (long, double)[0], Paid(180, 5, 60, 179), Paid(300, 11, 50, 95)), 4);

        [Fact]
        public void TheShipAndTheDate_AreSavedWithTheRow_AndAbsentFromEveryOther()
        {
            var node = new ConfigNode("ROOT");
            Paid(180, 5, 60, 179.5).SerializeInto(node);
            LiveOnlyIncome.BuildChangeRow(StockPool.Science, 5, 180, "x").SerializeInto(node);
            ConfigNode[] rows = node.GetNodes("GAME_ACTION");
            GameAction read = GameAction.DeserializeFrom(rows[0]);

            Assert.Equal((BaseA, 179.5), (read.PayerPartId, read.EarnedUT));
            Assert.False(rows[1].HasValue(GameAction.PayerPartIdKey) || rows[1].HasValue(GameAction.EarnedUTKey));
            Assert.True(double.IsNaN(GameAction.DeserializeFrom(rows[1]).EarnedUT));
        }

        // A Wild Blue laboratory follows the same rule.
        [Fact]
        public void AWildBlueLaboratory_PutBackByASavedFlight_EarnsNewScience()
        {
            SpawnIdentityMap.Add(guidB, guidA, 1u, new Dictionary<uint, uint> { { BaseA, 9900u } }, null);
            GameAction Transmitted(uint part, double ut, long captured, float science)
            {
                int scope = WildBlueCompat.OpenScope(WildBlueCompat.LaboratoryReason(part), part);
                LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery { InputScience = science }, ut, ModMoneyScope.CurrentReason);
                WildBlueCompat.Close(scope);
                GameAction row = Ledger.Actions.Last(a => a.IsLiveOnlyIncome);
                row.CaptureSequence = captured;
                return row;
            }
            GameAction kept = Transmitted(BaseA, 180, 5, 10f), after = Transmitted(9900u, 300, 11, 12f);

            Assert.Equal((BaseA, BaseA), (kept.PayerPartId, after.PayerPartId));
            Assert.Equal(22.0, Held(200, RewoundTo100, kept, after), 4);
            Assert.Equal(12.0, Held(NoFlight, RewoundTo100, kept, after), 4);
        }

        // ---------------- WOLF ----------------

        [Fact]
        public void WolfsPayments_AreNamedByTheBiomeOrTheShip()
        {
            Assert.Equal("WOLF: biome survey [Duna Midlands]", UsiColonies.BiomePayment(true, "Duna", "Midlands").Reason);
            Assert.Equal("WOLF: new depot [Duna Midlands]", UsiColonies.BiomePayment(false, "Duna", "Midlands").Reason);
            Assert.Null(UsiColonies.BiomePayment(true, "Duna", ""));
            Assert.Null(UsiColonies.ShipPayment(true, 0u));
            SpawnIdentityMap.Add(guidB, guidA, 1u, new Dictionary<uint, uint> { { BaseA, 9900u } }, null);
            Assert.Equal(BaseA, UsiColonies.ShipPayment(true, 9900u).For.Single().PartId);
        }

        [Fact]
        public void ARunsPayment_IsFiledUnderItsShip_AndOnlyThePaymentIs()
        {
            UsiColonies.End(UsiColonies.ShipPayment(true, BaseA));
            Assert.Null(ModMoneyScope.CurrentReason); // stock's reputation loss for the ship that vanishes stays stock's
            int scope = UsiColonies.OpenRunning("AddTransportFunds");
            LiveOnlyIncome.CaptureModQuery(new StrategyConversionQuery { InputFunds = 500f }, 100, ModMoneyScope.CurrentReason);
            PayingMods.Close(scope);
            UsiColonies.End(null);

            GameAction row = Ledger.Actions.Single(a => a.IsLiveOnlyIncome);
            Assert.Equal(("WOLF: transport [ship 7100]", BaseA), (row.IncomeReason, row.PayerPartId));
            Assert.Equal(0, UsiColonies.OpenRunning("AddTransportFunds"));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("outside the methods Parsek knows"));
        }

        [Fact]
        public void EveryPayingMethod_IsFound_AndARenamedOneIsReported()
        {
            Func<string, Type> types = name => name == UsiColonies.DepotType ? typeof(Depot)
                : name == UsiColonies.ConverterType ? typeof(Converter)
                : name == UsiColonies.TransporterType ? typeof(Transporter)
                : name == UsiColonies.CrewTransporterType ? typeof(CrewTransporter)
                : name == UsiColonies.PayingType ? typeof(Rewards) : null;

            Assert.Equal(new[] { typeof(Depot), typeof(Converter), typeof(Transporter), typeof(CrewTransporter) },
                UsiColonies.WolfMethods(types).Select(m => m.DeclaringType));
            Assert.Equal(4, UsiColonies.WolfPayMethods(types).Count);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
            Assert.Empty(UsiColonies.MksMethods(types));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("CheckRewards was not found"));
        }
    }
}
