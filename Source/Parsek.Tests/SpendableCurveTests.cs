using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Timeline's Funds / Science columns: the ledger's spendable-at-UT curve
    /// (<see cref="SpendableCurve"/>) and the engine wiring that installs it after every walk.
    /// </summary>
    [Collection("Sequential")]
    public class SpendableCurveTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SpendableCurveTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static SpendableCurve.DeltaRow D(double ut, double delta)
            => new SpendableCurve.DeltaRow { UT = ut, Delta = delta };

        private static SpendableCurve.BalancePoint B(double ut, double balance)
            => new SpendableCurve.BalancePoint { UT = ut, Balance = balance };

        // catches: a future spend not held back before it happens (the column would show the
        // whole balance and a rewind to that row would leave less than it said).
        [Fact]
        public void FullWalk_HoldsBackLaterSpending_AndNeverDropsDownTheList()
        {
            // Seed 10000 at 0; +5000 at 100; -12000 at 200; +3000 at 300.
            var deltas = new[] { D(100, 5000), D(200, -12000), D(300, 3000) };
            var walk = new[] { B(0, 10000), B(100, 15000), B(200, 3000), B(300, 6000) };
            SpendableCurve curve = SpendableCurve.Build(deltas, walk, double.PositiveInfinity, 6000);

            Assert.Equal(3000.0, curve.SpendableAt(50), 6);   // 10000 less the 7000 the 200 spend dips below it
            Assert.Equal(3000.0, curve.SpendableAt(100), 6);  // 15000 less the 12000 spend
            Assert.Equal(3000.0, curve.SpendableAt(200), 6);  // the spend itself does not lower it
            Assert.Equal(6000.0, curve.SpendableAt(300), 6);
            Assert.Equal(6000.0, curve.SpendableAt(1e9), 6);
        }

        // catches: the column at the clock disagreeing with the stock widget's available,
        // which the projection computes from the cutoff balance plus later deltas.
        [Fact]
        public void AtTheCutoff_EqualsTheProjection_AndAfterItMovesByTheCountedDeltas()
        {
            var deltas = new[] { D(100, 5000), D(200, -12000), D(300, 3000) };
            // The walk stopped at 150; its balance there is 15000 (a forgiven clamp could make it
            // differ from the seed plus deltas; the curve must use the walk's own number).
            var walk = new[] { B(0, 10000), B(100, 15000) };
            SpendableCurve curve = SpendableCurve.Build(deltas, walk, 150, 15000);

            // Projection at 150: min(15000, 3000, 6000) = 3000.
            Assert.Equal(3000.0, curve.SpendableAt(150), 6);
            Assert.Equal(3000.0, curve.SpendableAt(250), 6);
            Assert.Equal(6000.0, curve.SpendableAt(350), 6);
        }

        // catches: rows at the same UT reading different numbers (the value is after every
        // row at that UT), and a debt shown as a negative number.
        [Fact]
        public void SameUtRows_ReadAfterAllOfThem_AndAnOverdrawIsZero()
        {
            var deltas = new[] { D(100, 4000), D(100, -9000) };
            var walk = new[] { B(0, 2000), B(100, 6000), B(100, -3000) };
            SpendableCurve curve = SpendableCurve.Build(deltas, walk, double.PositiveInfinity, -3000);

            Assert.Equal(0.0, curve.SpendableAt(50), 6);
            Assert.Equal(0.0, curve.SpendableAt(100), 6);
        }

        // catches: a UT before the first walk point reading 0 instead of the seed, or the
        // first row's own earning counted before it happens; and a NaN input breaking the
        // lookups.
        [Fact]
        public void BeforeTheFirstPoint_KeepsTheSeedButNotTheFirstRow_AndBadInputsAreDropped()
        {
            var deltas = new[] { D(double.NaN, 5), D(100, double.PositiveInfinity), D(100, -1000) };
            var walk = new[] { B(0, 5000), B(100, 4000) };
            SpendableCurve curve = SpendableCurve.Build(deltas, walk, double.PositiveInfinity, 4000);

            Assert.Equal(1, curve.DeltaRowCount);
            Assert.Equal(4000.0, curve.SpendableAt(-10), 6);

            // No seed: the first walk point is an earning; before it nothing is spendable.
            var earnFirst = SpendableCurve.Build(new[] { D(100, 10) }, new[] { B(100, 10) },
                double.PositiveInfinity, 10);
            Assert.Equal(0.0, earnFirst.SpendableAt(50), 6);
            Assert.Equal(10.0, earnFirst.SpendableAt(100), 6);
            Assert.True(double.IsNaN(curve.SpendableAt(double.NaN)));
            Assert.Equal(0.0, SpendableCurve.Build(null, null, double.NaN, double.NaN).SpendableAt(5), 6);
        }

        [Fact]
        public void LastIndexAtOrBefore_FindsTheLastMatch()
        {
            double[] uts = { 1, 2, 2, 5 };
            Assert.Equal(-1, SpendableCurve.LastIndexAtOrBefore(uts, 0.5));
            Assert.Equal(2, SpendableCurve.LastIndexAtOrBefore(uts, 2));
            Assert.Equal(2, SpendableCurve.LastIndexAtOrBefore(uts, 4.9));
            Assert.Equal(3, SpendableCurve.LastIndexAtOrBefore(uts, 9));
            Assert.Equal(-1, SpendableCurve.LastIndexAtOrBefore(new double[0], 9));
        }

        // catches: the engine not installing a curve, or installing one whose value at the
        // clock differs from the funds module's own available (the stock widget's number).
        [Fact]
        public void Recalculate_InstallsACurveThatAgreesWithAvailableFundsAtTheCutoff()
        {
            var funds = new FundsModule();
            var modules = new RecalculationModuleSet();
            modules.Register(funds, RecalculationModuleSet.ModuleTier.SecondTier);
            var actions = new List<GameAction>
            {
                new GameAction { ActionId = "seed", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f },
                new GameAction { ActionId = "earn", UT = 100, Type = GameActionType.FundsEarning,
                    FundsAwarded = 5000f, FundsSource = FundsEarningSource.Other },
                new GameAction { ActionId = "spend", UT = 200, Type = GameActionType.FundsSpending,
                    FundsSpent = 12000f, FundsSpendingSource = FundsSpendingSource.VesselBuild },
                new GameAction { ActionId = "earn2", UT = 300, Type = GameActionType.FundsEarning,
                    FundsAwarded = 3000f, FundsSource = FundsEarningSource.Other },
            };

            RecalculationEngine.Recalculate(modules, actions, utCutoff: 150);

            SpendableCurve curve = funds.SpendableCurve;
            Assert.NotNull(curve);
            Assert.Equal(funds.GetAvailableFunds(), curve.SpendableAt(150), 3);
            Assert.Equal(3000.0, curve.SpendableAt(150), 3);
            Assert.Equal(3000.0, curve.SpendableAt(50), 3);
            Assert.Equal(6000.0, curve.SpendableAt(400), 3);
            Assert.Contains(logLines, l => l.Contains("[RecalcEngine]")
                && l.Contains("Spendable curve for FundsModule") && l.Contains("cutoff=150"));

            // A full walk installs a fresh curve over the same rows.
            RecalculationEngine.Recalculate(modules, actions);
            Assert.NotSame(curve, funds.SpendableCurve);
            Assert.Equal(3000.0, funds.SpendableCurve.SpendableAt(250), 3);
            Assert.Equal(6000.0, funds.SpendableCurve.SpendableAt(300), 3);
        }

        // catches: the science column reading the wrong pool or no curve at all.
        [Fact]
        public void Recalculate_InstallsAScienceCurve()
        {
            var science = new ScienceModule();
            var modules = new RecalculationModuleSet();
            modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            var actions = new List<GameAction>
            {
                new GameAction { ActionId = "sci", UT = 100, Type = GameActionType.ScienceEarning,
                    SubjectId = "crewReport@KerbinSrfLandedLaunchPad", ScienceAwarded = 10f, SubjectMaxValue = 100f },
                new GameAction { ActionId = "tech", UT = 200, Type = GameActionType.ScienceSpending,
                    NodeId = "basicRocketry", Cost = 5f },
            };

            RecalculationEngine.Recalculate(modules, actions, utCutoff: 150);

            SpendableCurve curve = science.SpendableCurve;
            Assert.NotNull(curve);
            Assert.Equal(science.GetAvailableScience(), curve.SpendableAt(150), 3);
            Assert.Equal(0.0, curve.SpendableAt(50), 3);
        }
    }
}
