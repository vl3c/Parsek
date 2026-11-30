using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The playback half of todo RCS-PER-NOZZLE-RECORDING: a ghost RCS module with a recorded
    /// lit-nozzle mask (<see cref="PartEventType.RCSNozzles"/>) draws only those nozzles, each at
    /// the recorded mean spread over them; without a mask, or when its FX do not map onto the
    /// recorded nozzles, it draws every nozzle at the mean as before.
    /// The module under test carries stock-ruled FX rules with no live emitter, so the decision
    /// half runs headless and its outcome is read from the FX-power line.
    /// </summary>
    [Collection("Sequential")]
    public class RcsNozzleMaskPlaybackTests : IDisposable
    {
        private const uint Pid = 4040u;
        private readonly List<string> logLines = new List<string>();

        public RcsNozzleMaskPlaybackTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static GhostEngineFxCurves StockCurves()
        {
            var node = new ConfigNode("MODEL_MULTI_PARTICLE");
            node.AddValue("emission", "0.0 0.0");
            node.AddValue("emission", "0.1 0.0");
            node.AddValue("emission", "1.0 1.0");
            node.AddValue("speed", "0.0 0.8");
            node.AddValue("speed", "1.0 1.0");
            return GhostEngineFxCurves.ForNode("MODEL_MULTI_PARTICLE", node);
        }

        /// <summary>A four-nozzle block, one stock-ruled FX instance per nozzle.</summary>
        private static RcsGhostInfo Block(bool maskUsable = true)
        {
            var info = new RcsGhostInfo
            {
                partPersistentId = Pid,
                moduleIndex = 0,
                recordedNozzles = 4,
                activeNozzles = 4,
                maskUsable = maskUsable,
                mappedNozzleMask = 0xF,
            };
            GhostEngineFxCurves curves = StockCurves();
            for (int i = 0; i < 4; i++)
            {
                info.fxRules.Add(new GhostEngineFxRule { kind = GhostEngineFxRuleKind.ModelEmitter, curves = curves });
                info.fxRuleNozzles.Add(i);
            }
            return info;
        }

        private static GhostPlaybackState StateWith(RcsGhostInfo info) => new GhostPlaybackState
        {
            rcsInfos = new Dictionary<ulong, RcsGhostInfo>
            {
                [FlightRecorder.EncodeEngineKey(info.partPersistentId, info.moduleIndex)] = info,
            },
        };

        private static PartEvent Evt(PartEventType type, float value, double ut = 50.0)
            => new PartEvent { ut = ut, eventType = type, partPersistentId = Pid, moduleIndex = 0, value = value, partName = "RCSBlock.v2" };

        private void Power(GhostPlaybackState state, PartEventType type, float value)
        {
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.SetRcsEmissionWithOutcome(state, Evt(type, value), value);
        }

        private void Mask(GhostPlaybackState state, int mask)
        {
            ParsekLog.ResetRateLimitsForTesting();
            Assert.Equal(GhostPartEventOutcome.Applied,
                GhostPlaybackLogic.ApplyRcsNozzleMaskWithOutcome(state, Evt(PartEventType.RCSNozzles, mask)));
        }

        private string LastFxPowerLine()
            => logLines.Last(l => l.Contains("[GhostVisual]") && l.Contains("RCS FX power: pid=4040"));

        private static string F3(float v) => v.ToString("F3", CultureInfo.InvariantCulture);

        // --- the pure rule -----------------------------------------------------------------

        [Theory]
        [InlineData(0.25f, 4, 4, 1, 1f)]        // one nozzle of four at full
        [InlineData(0.25f, 4, 4, 2, 0.5f)]
        [InlineData(0.128f, 9, 4, 2, 0.576f)]   // RCSBlock.v2: 2 of 9 transforms fired at 0.576
        [InlineData(0.01f, 4, 4, 4, 0.1f)]      // stock's floor
        [InlineData(0.9f, 4, 4, 1, 1f)]         // capped
        [InlineData(0.128f, 9, 4, 0, 0.288f)]   // no lit count: the active nozzles' mean
        [InlineData(0f, 4, 4, 2, 0f)]
        public void LitNozzlePower(float recorded, int nozzles, int active, int lit, float expected)
            => Assert.Equal((double)expected, GhostEngineFxPower.RcsLitNozzlePower(recorded, nozzles, active, lit), 4);

        [Theory]
        [InlineData(0, 0, 4, true)]
        [InlineData(3, 3, 4, true)]
        [InlineData(3, 3, 9, true)]    // RCSBlock.v2: 4 RCSjet puffs over 9 RCSthruster nozzles
        [InlineData(2, 3, 4, false)]   // the walk order is not stock's emitter order
        [InlineData(0, -1, 4, false)]  // a transform outside the part model: stock never lights it
        [InlineData(4, 4, 4, false)]   // more puffs than nozzles
        [InlineData(0, 0, 1, false)]   // one nozzle: no mask
        [InlineData(0, 0, 25, false)]  // past 24: no mask
        public void FxNozzleMapped(int walkIndex, int modelIndex, int recorded, bool expected)
            => Assert.Equal(expected, GhostEngineFxPower.IsRcsFxNozzleMapped(walkIndex, modelIndex, recorded));

        [Theory]
        [InlineData(-1, true, 0xF, -1)]   // unknown
        [InlineData(5, false, 0xF, -1)]   // the module cannot use a mask
        [InlineData(0x30, true, 0xF, -1)] // no lit nozzle has FX
        [InlineData(0x15, true, 0xF, 5)]
        public void DrawnMask(int mask, bool usable, int mapped, int expected)
            => Assert.Equal(expected, GhostEngineFxPower.ResolveRcsDrawnNozzleMask(mask, usable, mapped));

        [Fact]
        public void NozzleDrawn()
        {
            Assert.True(GhostEngineFxPower.IsRcsNozzleDrawn(-1, 3));
            Assert.True(GhostEngineFxPower.IsRcsNozzleDrawn(5, 2));
            Assert.False(GhostEngineFxPower.IsRcsNozzleDrawn(5, 1));
            Assert.True(GhostEngineFxPower.IsRcsNozzleDrawn(5, -1));
            Assert.False(GhostEngineFxPower.IsRcsNozzleDrawn(5, 40));
            Assert.Equal(2, GhostEngineFxPower.CountRcsNozzles(5));
            Assert.Equal(0, GhostEngineFxPower.CountRcsNozzles(-1));
        }

        // --- the module ---------------------------------------------------------------------

        [Fact]
        public void AMask_DrawsOnlyTheLitNozzles_AtTheMeanSpreadOverThem()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 5);
            Power(state, PartEventType.RCSActivated, 0.25f);

            Assert.Equal(2, GhostPlaybackLogic.ApplyRcsFxRules(info));
            Assert.Contains("nozzles=4/4 lit=2 power=0.500", LastFxPowerLine());
            Assert.Contains("models=2", LastFxPowerLine());
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]")
                && l.Contains("RCS nozzles drawn: pid=4040 midx=0 mask=0x5 drawn=0x5 lit=2/4 recorded=0.250 nozzlePower=0.500"));
        }

        [Fact]
        public void OneLitNozzle_TakesStocksCurve()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 8);
            Power(state, PartEventType.RCSActivated, 0.15f);
            float power = GhostEngineFxPower.RcsLitNozzlePower(0.15f, 4, 4, 1);
            float emission = StockCurves().emission.Value(power);
            Assert.Contains($"lit=1 power={F3(power)} emission={F3(emission)} models=1", LastFxPowerLine());
        }

        [Fact]
        public void BothSameUtOrders_EndTheSame()
        {
            RcsGhostInfo maskFirst = Block();
            GhostPlaybackState a = StateWith(maskFirst);
            Mask(a, 5);
            Assert.Contains(logLines, l => l.Contains("RCS nozzle mask: pid=4040 midx=0 mask=0x5") && l.Contains("stored (not firing)"));
            Power(a, PartEventType.RCSActivated, 0.25f);
            string afterMaskFirst = LastFxPowerLine();

            RcsGhostInfo powerFirst = Block();
            GhostPlaybackState b = StateWith(powerFirst);
            Power(b, PartEventType.RCSActivated, 0.25f);
            Assert.Contains("models=4", LastFxPowerLine());
            Mask(b, 5);
            Assert.Contains(logLines, l => l.Contains("RCS nozzle mask: pid=4040 midx=0 mask=0x5") && l.Contains("redrawn"));
            string afterPowerFirst = LastFxPowerLine();

            Assert.Equal(afterMaskFirst, afterPowerFirst);
            Assert.Equal(maskFirst.nozzleMask, powerFirst.nozzleMask);
            Assert.Equal(maskFirst.currentPower, powerFirst.currentPower);
        }

        [Fact]
        public void AMaskAtPowerZero_IsOnlyStored()
        {
            RcsGhostInfo info = Block();
            Mask(StateWith(info), 3);
            Assert.Equal(3, info.nozzleMask);
            Assert.Equal(0f, info.currentPower);
            Assert.DoesNotContain(logLines, l => l.Contains("RCS FX power: pid=4040"));
        }

        [Fact]
        public void ANewMask_MidBurn_MovesThePuffs()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 1);
            Power(state, PartEventType.RCSActivated, 0.25f);
            Assert.Contains("lit=1", LastFxPowerLine());
            Mask(state, 0xF);
            Assert.Contains("lit=4 power=0.250", LastFxPowerLine());
            Assert.Contains("models=4", LastFxPowerLine());
        }

        [Fact]
        public void TheStop_ResetsTheMask_SoTheNextSpanStartsUnknown()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 5);
            Power(state, PartEventType.RCSActivated, 0.25f);
            Power(state, PartEventType.RCSStopped, 0f);
            Assert.Equal(-1, info.nozzleMask);
            Power(state, PartEventType.RCSActivated, 0.25f);
            Assert.Contains("models=4", LastFxPowerLine());
        }

        [Fact]
        public void TheDirectPowerResets_ResetTheMask()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 5);
            Power(state, PartEventType.RCSActivated, 0.25f);
            GhostPlaybackLogic.ClearTrackedRcsPowerForPart(state, Pid);
            Assert.Equal(-1, info.nozzleMask);
            Assert.Equal(0f, info.currentPower);
        }

        [Fact]
        public void ADeadbandDip_KeepsTheMask()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 5);
            Power(state, PartEventType.RCSActivated, 0.25f);
            Power(state, PartEventType.RCSThrottle, 0.01f);
            Assert.Equal(0f, info.currentPower);
            Assert.Equal(5, info.nozzleMask);
            Power(state, PartEventType.RCSThrottle, 0.25f);
            Assert.Contains("lit=2 power=0.500", LastFxPowerLine());
        }

        [Fact]
        public void ARestoreAfterSuppression_KeepsTheMask()
        {
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            Mask(state, 5);
            Power(state, PartEventType.RCSActivated, 0.25f);
            state.rcsSuppressed = true;
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.RestoreAllRcsEmissions(state);
            Assert.Contains("lit=2 power=0.500", LastFxPowerLine());
        }

        [Fact]
        public void AModuleThatCannotUseTheMask_DrawsEveryNozzleAsBefore()
        {
            RcsGhostInfo info = Block(maskUsable: false);
            GhostPlaybackState state = StateWith(info);
            Mask(state, 5);
            Power(state, PartEventType.RCSActivated, 0.25f);
            Assert.Contains("nozzles=4/4 power=0.250", LastFxPowerLine());
            Assert.Contains("models=4", LastFxPowerLine());
            Assert.DoesNotContain(logLines, l => l.Contains("RCS nozzles drawn:"));
        }

        [Fact]
        public void AnOldRecording_WithNoMask_PlaysAsBefore()
        {
            // The pre-mask rule, written out: every active nozzle at the mean over them, the
            // block's emission the larger of stock's curve and that mean.
            RcsGhostInfo info = Block();
            GhostPlaybackState state = StateWith(info);
            foreach (float recorded in new[] { 0.25f, 0.6f, 0.08f })
            {
                Power(state, PartEventType.RCSThrottle, recorded);
                float power = GhostEngineFxPower.RcsNozzlePower(recorded, 4, 4);
                float emission = GhostEngineFxPower.RcsEmission(StockCurves().emission.Value(power), power, 4);
                Assert.EndsWith(
                    $"RCS FX power: pid=4040 midx=0 recorded={F3(recorded)} nozzles=4/4 " +
                    $"power={F3(power)} emission={F3(emission)} models=4",
                    LastFxPowerLine());
            }
            Assert.Equal(-1, info.nozzleMask);
            Assert.DoesNotContain(logLines, l => l.Contains("RCS nozzles drawn:"));
        }

        [Fact]
        public void TheMaskArm_ReportsTheModulesState()
        {
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyRcsNozzleMaskWithOutcome(new GhostPlaybackState(), Evt(PartEventType.RCSNozzles, 5f)));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyRcsNozzleMaskWithOutcome(
                    new GhostPlaybackState { rcsInfos = new Dictionary<ulong, RcsGhostInfo>() },
                    Evt(PartEventType.RCSNozzles, 5f)));
        }
    }
}
