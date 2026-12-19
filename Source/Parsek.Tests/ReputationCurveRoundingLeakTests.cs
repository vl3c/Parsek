using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REP-CURVE-ROUNDING-LEAK-TOAST (owner's Steam play session of 2026-12-19, Duna 4 commit).
    /// Stock applied the flight's reputation rows through the curve at its own pool (about
    /// 209) while the walk applied them at about 216, after committed rows whose patch was
    /// deferred during the flight; the two landed 0.0346 apart. The stock pool reference kept
    /// that as an adjustment row (unchanged here) but also logged a GUARDED DRAWDOWN Warn and
    /// toasted "Kept your earned reputation". A leak within the curve's rounding bound now
    /// logs one Info line instead; a larger leak still warns and toasts.
    /// </summary>
    [Collection("Sequential")]
    public class ReputationCurveRoundingLeakTests : IDisposable
    {
        // The Duna 4 commit's patch: 16 stepped rows netting 9.01, running 216.153 vs live 209.233.
        private const double SteppedAbs = 9.01031494140625;
        private const double Running = 216.15339660644531;
        private const double Live = 209.23347473144531;
        private const double Leak = 0.0345611572265625;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> toasts = new List<string>();

        public ReputationCurveRoundingLeakTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, duration) => toasts.Add(text);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.ResetForTesting();
        }

        public void Dispose()
        {
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static StockPoolMeasurement LeakMeasurement(double leak, double steppedAbs, int steppedRows = 16)
        {
            return new StockPoolMeasurement
            {
                Pool = StockPool.Reputation,
                Live = Live,
                Expected = Live - leak,
                Leak = leak,
                LeakKept = true,
                Adjustment = leak,
                SteppedRows = steppedRows,
                SteppedTotal = steppedAbs,
                SteppedAbsTotal = steppedAbs,
            };
        }

        private void EmitReputationLeak(StockPoolMeasurement m)
        {
            KspStatePatcher.EmitStockPoolLeak("Reputation", m, Running, Running, Running + m.Leak,
                "Kept your earned reputation", "Held your reputation at the current value",
                perSubjectScienceNote: false,
                curveRoundingTolerance: KspStatePatcher.ResolveReputationCurveRoundingTolerance(
                    m.SteppedAbsTotal, Running, Live));
        }

        [Fact]
        public void Tolerance_ForTheDunaPatch_CoversItsLeak()
        {
            double tol = KspStatePatcher.ResolveReputationCurveRoundingTolerance(SteppedAbs, Running, Live);

            // 9.01 * 3.0 * 6.92 / 1000 = 0.187
            Assert.InRange(tol, 0.18, 0.19);
            Assert.True(Leak <= tol);
        }

        [Fact]
        public void Tolerance_NoSteppedRows_IsZero()
        {
            Assert.Equal(0.0, KspStatePatcher.ResolveReputationCurveRoundingTolerance(0.0, Running, Live));
        }

        [Fact]
        public void Tolerance_SamePoolLevel_IsZero()
        {
            // Applied at the same level the curve gives the same result: no rounding to excuse.
            Assert.Equal(0.0, KspStatePatcher.ResolveReputationCurveRoundingTolerance(SteppedAbs, Live, Live));
        }

        [Fact]
        public void Tolerance_IsCapped()
        {
            double tol = KspStatePatcher.ResolveReputationCurveRoundingTolerance(500.0, 600.0, 100.0);
            Assert.Equal(KspStatePatcher.ReputationCurveRoundingCap, tol);
        }

        [Fact]
        public void Tolerance_NonFiniteInputs_AreZero()
        {
            Assert.Equal(0.0, KspStatePatcher.ResolveReputationCurveRoundingTolerance(SteppedAbs, double.NaN, Live));
            Assert.Equal(0.0, KspStatePatcher.ResolveReputationCurveRoundingTolerance(SteppedAbs, Running, double.PositiveInfinity));
        }

        [Fact]
        public void MaxSlope_BoundsBothCurves()
        {
            // The constant must stay at or above the steepest slope of either curve over
            // (-1, 1), sampled the way ReputationModule evaluates them.
            double maxSlope = 0.0;
            const double h = 1e-4;
            for (double x = -0.99; x <= 0.99; x += 0.0005)
            {
                double add = Math.Abs(ReputationModule.EvaluateAdditionCurve((float)(x + h))
                    - ReputationModule.EvaluateAdditionCurve((float)(x - h))) / (2 * h);
                double sub = Math.Abs(ReputationModule.EvaluateSubtractionCurve((float)(x + h))
                    - ReputationModule.EvaluateSubtractionCurve((float)(x - h))) / (2 * h);
                maxSlope = Math.Max(maxSlope, Math.Max(add, sub));
            }
            Assert.True(maxSlope > 2.5, "sampling found the addition curve's steep key: " + maxSlope);
            Assert.True(maxSlope <= KspStatePatcher.ReputationCurveMaxSlope, "max slope " + maxSlope);
        }

        [Fact]
        public void CurveRoundingLeak_LogsInfo_NoWarnNoToast()
        {
            EmitReputationLeak(LeakMeasurement(Leak, SteppedAbs));

            Assert.Empty(toasts);
            Assert.DoesNotContain(logLines, l => l.Contains("GUARDED DRAWDOWN") || l.Contains("][WARN]"));
            Assert.Contains(logLines, l => l.Contains("[INFO][KspStatePatcher]")
                && l.Contains("PatchReputation: kept the pool change 0.0345611572265625 as curve rounding")
                && l.Contains("16 stepped row(s)"));
        }

        [Fact]
        public void LeakBeyondTheCurveBound_StillWarnsAndToasts()
        {
            EmitReputationLeak(LeakMeasurement(0.5, SteppedAbs));

            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("PatchReputation: GUARDED DRAWDOWN clamped"));
            Assert.Single(toasts);
            Assert.Equal("Kept your earned reputation", toasts[0]);
        }

        [Fact]
        public void LeakWithNoSteppedRows_StillWarns()
        {
            // Nothing stock applied since the last patch: the leak cannot be curve rounding.
            EmitReputationLeak(LeakMeasurement(Leak, 0.0, steppedRows: 0));

            Assert.Contains(logLines, l => l.Contains("GUARDED DRAWDOWN clamped"));
            Assert.Single(toasts);
        }

        [Fact]
        public void NegativeLeakWithinTheBound_IsRoundingToo()
        {
            EmitReputationLeak(LeakMeasurement(-Leak, SteppedAbs));

            Assert.Empty(toasts);
            Assert.DoesNotContain(logLines, l => l.Contains("GUARDED UPLIFT"));
        }

        [Fact]
        public void FundsLeak_HasNoCurveTolerance()
        {
            var m = LeakMeasurement(Leak, SteppedAbs);
            m.Pool = StockPool.Funds;
            KspStatePatcher.EmitStockPoolLeak("Funds", m, Running, Running, Running + Leak,
                "Kept your earned funds", "Held your funds at the current value",
                perSubjectScienceNote: false);

            Assert.Contains(logLines, l => l.Contains("PatchFunds: GUARDED DRAWDOWN clamped"));
            Assert.Single(toasts);
        }

        [Fact]
        public void Measure_SumsTheMagnitudesOfTheSteps()
        {
            var state = new StockPoolReferenceState(StockPool.Reputation)
            {
                Initialized = true,
                LastWritten = 200.0,
                LastPatchUT = 0.0
            };
            var rows = new List<StockPoolRow>
            {
                new StockPoolRow { ActionId = "gain", UT = 10.0, StockApplied = true, Effect = 5.0 },
                new StockPoolRow { ActionId = "loss", UT = 11.0, StockApplied = true, Effect = -3.0 },
                new StockPoolRow { ActionId = "future", UT = 99.0, StockApplied = true, Effect = 4.0 },
            };

            StockPoolMeasurement m = StockPoolReference.Measure(state, rows, 20.0, 202.0, 0.0, false, 0.01);

            Assert.Equal(2, m.SteppedRows);
            Assert.Equal(2.0, m.SteppedTotal, 9);
            Assert.Equal(8.0, m.SteppedAbsTotal, 9);
            Assert.False(m.LeakKept);
        }
    }
}
