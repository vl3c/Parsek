using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What every surface reads while the ship of a later arrival flies on and the loop clock stands: one
    /// lead for the ship, none for what it left behind, one map offset and one line over the whole leg. The
    /// flight itself is held by <see cref="ArrivalHoldSeamTests"/> and <see cref="ReaimResolverStockOrbitTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class AimedArrivalClockTests : IDisposable
    {
        private readonly StockReaimBodies stock;
        private readonly GhostPlaybackLogic.LoopUnit unit;
        private readonly Recording ship;
        private readonly GhostPlaybackLogic.LoopUnitSet units;
        private readonly double entry, later;

        public AimedArrivalClockTests()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            stock = new StockReaimBodies();
            unit = DepartureTurnLaneSyncTests.Unit("duna-direct-landing-recorded", 0.0, out ship, trueWindows: true);
            units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            later = unit.ArrivalTurnSource.ArrivesLaterSeconds(0);
            entry = unit.PhaseAnchorUT + GhostPlaybackLogic.CompressSpanUT(unit.ArrivalHoldAtUT, unit.LoiterCuts) - unit.SpanStartUT;
            Assert.InRange(later, 12000.0, 12500.0);
        }

        public void Dispose()
        {
            stock.Dispose();
            Reset();
        }

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private double LoopUT(double live)
        {
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out long window));
            Assert.Equal(0, window);
            return loopUT;
        }

        private OrbitSegment SunLeg(double loopUT)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                unit.ResolveReaimMemberKey(ship.RecordingId, ship.OrbitSegments), ship.OrbitSegments,
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, 0, out List<OrbitSegment> legs, out _));
            return legs[TrajectoryMath.FindOrbitSegmentIndex(legs, loopUT)];
        }

        // catches: an icon that runs off its line or a line that stops short of the planet while the ship flies
        // the last hours of its trip, and an offset that is stored anew each frame.
        [Fact]
        public void TheMap_HasOneOffsetAndOneLine_OverTheWholeLeg()
        {
            double Shift(double live) => GhostMapPresence.ResolveMapLoopEpochShift(unit.TransferMemberIndex, ship,
                GhostMapPresence.TrackingStationGhostSource.Segment, live, LoopUT(live), units);
            double before = Shift(entry - 5000.0);
            foreach (double at in new[] { -5000.0, -2.0, -0.5, 0.0, 1.0, later / 2.0, later - 1e-3 })
            {
                double live = entry + at, loopUT = LoopUT(live), shift = Shift(live);
                OrbitSegment leg = SunLeg(loopUT);
                Assert.Equal("Sun", leg.bodyName);
                Assert.InRange(shift - before, -1e-5, 1e-5);
                double start = leg.startUT + shift, end = leg.endUT + shift;
                Assert.True(GhostPlaybackLogic.TryWidenCoastHoldBounds(
                    unit.TransferMemberIndex, leg, live, loopUT, units, ref start, ref end));
                Assert.InRange(end - (entry + later), -1e-3, 1e-3);
                Assert.InRange(live, start, end);
            }
            // Past the edge the offset has the whole wait in it and nothing is widened.
            double past = entry + later + 10.0, a = 0.0, b = 1.0;
            Assert.InRange(Shift(past) - before - later, -1e-3, 1e-3);
            OrbitSegment target = SunLeg(LoopUT(past));
            Assert.Equal(unit.ReaimPlan.Value.TargetBody, target.bodyName);
            Assert.False(GhostPlaybackLogic.TryWidenCoastHoldBounds(
                unit.TransferMemberIndex, target, past, LoopUT(past), units, ref a, ref b));
        }

        // catches: a stage left on an orbit of its own round the Sun drawn hours ahead, and a lead read for an
        // instant the clock does not show.
        [Fact]
        public void OnlyTheShipThatArrives_FliesOn()
        {
            double live = entry + later / 2.0, loopUT = LoopUT(live);
            Assert.Equal(unit.ArrivalHoldAtUT - GhostPlaybackLogic.AimedArrivalStandSeconds, loopUT);
            Assert.InRange(GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT, ship) - later / 2.0, 0.99, 1.01);
            var stage = new Recording { RecordingId = "stage", OrbitSegments = ship.OrbitSegments.ToList() };
            Assert.True(GhostPlaybackLogic.MemberFliesOrbitAt(stage, loopUT));
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT, stage));
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT - 5.0, ship));
            foreach (double at in new[] { -2.0, later + 1e-3 })
                Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, entry + at, LoopUT(entry + at)));
        }

        // catches: the arrival probe reading the drawn leg where it was recorded to end, hours before the planet.
        [Fact]
        public void TheArrival_IsReadWhereTheLegEnds()
        {
            foreach (double at in new[] { -1e6, -10.0, later / 2.0 })
                Assert.Equal(later, GhostPlaybackLogic.ArrivesLaterSecondsAt(unit, entry + at, unit.ArrivalHoldAtUT));
            Assert.Equal(0.0, GhostPlaybackLogic.ArrivesLaterSecondsAt(unit, entry, unit.ReaimPlan.Value.RecordedDepartureUT));
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, entry - 1e5, unit.ArrivalHoldAtUT, out double live));
            Assert.InRange(live - (entry + later), -0.01, 0.01);
        }
    }
}
