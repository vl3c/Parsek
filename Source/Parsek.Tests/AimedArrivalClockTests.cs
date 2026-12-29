using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.MapRender;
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
            unit = DepartureTurnLaneSyncTests.Unit("duna-direct-landing-recorded", 0.0, out ship);
            units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            later = unit.ArrivalTurnSource.ArrivesLaterSeconds(0);
            entry = unit.PhaseAnchorUT + GhostPlaybackLogic.CompressSpanUT(unit.ArrivalHoldAtUT, unit.LoiterCuts) - unit.SpanStartUT;
            Assert.InRange(later, 28800.0, 29000.0);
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
                    unit.TransferMemberIndex, leg, live, loopUT, units, ref start, ref end, ship.RecordingId));
                Assert.InRange(end - (entry + later), -1e-3, 1e-3);
                Assert.InRange(live, start, end);
            }
            // Past the edge the offset has the whole wait in it and nothing is widened.
            double past = entry + later + 10.0, a = 0.0, b = 1.0;
            Assert.InRange(Shift(past) - before - later, -1e-3, 1e-3);
            OrbitSegment target = SunLeg(LoopUT(past));
            Assert.Equal(unit.ReaimPlan.Value.TargetBody, target.bodyName);
            Assert.False(GhostPlaybackLogic.TryWidenCoastHoldBounds(
                unit.TransferMemberIndex, target, past, LoopUT(past), units, ref a, ref b, ship.RecordingId));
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

        // The stage of the Duna flight that parks round the Sun, left on its orbit round Kerbin, 50 s before the
        // ship reaches Duna's edge. It stands with the clock, as one does that burns or meets something later (this one goes
        // on by itself, GhostPlaybackLogic.LeftAtHome.cs).
        private static OrbitSegment StageStandingInTheWait(out Recording stage, out int left,
            out GhostPlaybackLogic.LoopUnitSet all, out double live, out double shift)
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.LoopUnit parked = DepartureTurnLaneSyncTests.Unit("duna-park-recorded", 0.0, out _);
            all = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { parked.OwnerIndex, parked } },
                parked.MemberIndices.ToDictionary(i => i, i => parked.OwnerIndex));
            left = RecordingStore.CommittedRecordings.ToList().FindIndex(r => r.RecordingId.StartsWith("ed76396d", StringComparison.Ordinal));
            stage = RecordingStore.CommittedRecordings[left];
            Assert.True(all.TryGetUnitForMember(left, out _));
            Assert.True(parked.ReaimPlan.Value.GoOnAtHome.Ids.Remove(stage.RecordingId));
            double stand = parked.ArrivalHoldAtUT - GhostPlaybackLogic.AimedArrivalStandSeconds;
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(parked, parked.PhaseAnchorUT + 1.0, stand, out live));
            live += parked.ArrivalTurnSource.ArrivesLaterSeconds(0) - 50.0;
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(parked, live, out double loopUT, out _));
            Assert.Equal(stand, loopUT, 3);
            shift = GhostMapPresence.ResolveMapLoopEpochShift(
                left, stage, GhostMapPresence.TrackingStationGhostSource.Segment, live, loopUT, all);
            Assert.Equal(live - loopUT, shift, 6);
            return TrajectoryMath.FindOrbitSegment(stage.OrbitSegments, loopUT).Value;
        }

        // catches: the map's offset of a stage that goes on by itself growing through the wait, which stops its icon.
        [Fact]
        public void AStageThatGoesOnByItself_HasOneOffsetOverTheWait()
        {
            StageStandingInTheWait(out Recording stage, out int left, out GhostPlaybackLogic.LoopUnitSet all, out double live, out _);
            GhostPlaybackLogic.LoopUnit parked = all.UnitsByOwner.Values.Single();
            parked.ReaimPlan.Value.GoOnAtHome.Ids.Add(stage.RecordingId);
            double Shift(double at)
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(parked, at, out double loopUT, out _));
                return GhostMapPresence.ResolveMapLoopEpochShift(
                    left, stage, GhostMapPresence.TrackingStationGhostSource.Segment, at, loopUT, all);
            }
            double during = Shift(live), waited = parked.ArrivalTurnSource.ArrivesLaterSeconds(0);
            Assert.True(waited > 100.0);
            foreach (double at in new[] { live - 40.0, live + 20.0, live + 60.0, live - waited })
                Assert.InRange(Shift(at) - during, -1e-3, 1e-3);
        }

        // catches: the map bounds of a stage left behind widened by the wait only the ship flies through: a wait
        // shorter than the stage's lap ends the arc beside its icon.
        [Fact]
        public void AStageLeftBehind_KeepsItsOwnBounds()
        {
            OrbitSegment stay = StageStandingInTheWait(out Recording stage, out int left,
                out GhostPlaybackLogic.LoopUnitSet all, out double live, out double shift);
            double start = stay.startUT + shift, end = stay.endUT + shift;
            Assert.False(GhostPlaybackLogic.TryWidenCoastHoldBounds(
                left, stay, live, live - shift, all, ref start, ref end, stage.RecordingId));
            Assert.Equal(stay.startUT + shift, start);
            Assert.Equal(stay.endUT + shift, end);
        }

        // catches: the seed of a stage that stands on its orbit dropped at every refresh of a wait, because the
        // map asks with one recorded piece of the orbit and the seed holds them joined: its icon ran at live time
        // for a frame each half second (LH-3 2026-12-24_0442, 3,215 km to the other side of its orbit and back).
        // Its pieces carry one epoch there; a coast flown under warp carries one per piece.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStageLeftBehind_KeepsItsSeedThroughTheWait(bool ownEpochs)
        {
            const uint pid = 4243;
            OrbitSegment stay = StageStandingInTheWait(out Recording stage, out int left,
                out GhostPlaybackLogic.LoopUnitSet all, out double live, out double shift);
            GhostPlaybackLogic.LoopUnit parked = all.UnitsByOwner.Values.Single();
            for (int i = 0; ownEpochs && i < stage.OrbitSegments.Count; i++)
            {
                OrbitSegment s = stage.OrbitSegments[i];
                double turns = Math.Sqrt(3.5316e12 / Math.Pow(s.semiMajorAxis, 3)) * (s.startUT - s.epoch);
                s.meanAnomalyAtEpoch = (s.meanAnomalyAtEpoch + turns) % (2.0 * Math.PI);
                s.epoch = s.startUT;
                stage.OrbitSegments[i] = s;
            }
            stay = TrajectoryMath.FindOrbitSegment(stage.OrbitSegments, live - shift).Value;
            GhostRenderIntent drawn = ShadowRenderDriver.DecideForGhost(
                stage, left, parked.SpanStartUT, parked.SpanEndUT, live, all, null, default(GhostRenderIntent));
            Assert.True(drawn.Payload.HasConic);
            Assert.True(drawn.Payload.Conic.endUT - drawn.Payload.Conic.startUT > 100.0 * (stay.endUT - stay.startUT));
            ShadowRenderDriver.Reset();
            try
            {
                ShadowRenderDriver.SetStockConicSeedForTesting(pid, 10, drawn.Payload.Conic, drawn.FrameBodyName);
                Assert.False(ShadowRenderDriver.DropStockConicSeedOfAnotherClock(pid, 11, stay, shift, shift + 0.5, () => live));
                Assert.True(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 11, out _, out _));
            }
            finally { ShadowRenderDriver.Reset(); }
        }

        // catches: a trip recorded on a path that leaves the Sun, whose map icon (it asks with the recording) stood
        // still while the ghost (it asks with the window's own closed path) flew on.
        [Fact]
        public void AShipRecordedOnAnOpenPath_FliesOnOnTheMapToo()
        {
            double live = entry + later / 2.0, loopUT = LoopUT(live);
            var open = new Recording { RecordingId = ship.RecordingId, OrbitSegments = ship.OrbitSegments.ToList() };
            int at = TrajectoryMath.FindOrbitSegmentIndex(open.OrbitSegments, loopUT);
            OrbitSegment leg = open.OrbitSegments[at];
            leg.eccentricity = 1.001;
            leg.semiMajorAxis = -1.36e13;
            open.OrbitSegments[at] = leg;
            Assert.False(GhostPlaybackLogic.MemberFliesOrbitAt(open, loopUT));
            Assert.Equal(GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT, ship),
                GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT, open));
        }

        // catches: the icon placed for one frame on the orbit round the Sun by the clock of the target's leg, a
        // whole wait of the ship's way off (V3L2 2026-12-24_0300, 88,000 km).
        [Fact]
        public void AtTheEdge_LastFramesOrbitIsNotDrawnOnTheNewClock()
        {
            const uint pid = 4242;
            double before = entry + later - 5.0, past = entry + later + 5.0;
            OrbitSegment sun = SunLeg(LoopUT(before)), target = SunLeg(LoopUT(past));
            double Shift(double live) => GhostMapPresence.ResolveMapLoopEpochShift(unit.TransferMemberIndex, ship,
                GhostMapPresence.TrackingStationGhostSource.Segment, live, LoopUT(live), units);
            bool Seeded(int frame) => ShadowRenderDriver.TryGetFreshStockConicSeed(pid, frame, out _, out _);
            void Seed() => ShadowRenderDriver.SetStockConicSeedForTesting(pid, 10, sun, sun.bodyName);
            ShadowRenderDriver.Reset();
            try
            {
                Seed();
                Assert.True(ShadowRenderDriver.DropStockConicSeedOfAnotherClock(pid, 11, target, Shift(before), Shift(past), () => past));
                Assert.False(Seeded(11));
                // A clock that moves on one leg: the seed stays.
                Seed();
                Assert.False(ShadowRenderDriver.DropStockConicSeedOfAnotherClock(pid, 11, sun, Shift(before), Shift(past), () => past));
                // This frame's own seed is never dropped.
                Assert.False(ShadowRenderDriver.DropStockConicSeedOfAnotherClock(pid, 10, target, Shift(before), Shift(past), () => past));
                Assert.True(Seeded(11));
            }
            finally { ShadowRenderDriver.Reset(); }
        }

        // catches: the icon on the orbit the ship has just left for one frame, where two orbits share one clock (V3M
        // 2026-12-26_0819: the first frame of the transfer after extra laps, 4,357 km at 100000x).
        [Fact]
        public void PastAJoinOnOneClock_LastFramesOrbitIsNotDrawn()
        {
            const uint pid = 4245;
            const double shift = 11725306.7, join = 2653438.5, live = 14380674.5;
            OrbitSegment laps = SunLeg(LoopUT(entry - 5.0));
            laps.startUT = 434377.5;
            laps.endUT = join;
            OrbitSegment transfer = laps;
            transfer.startUT = join;
            transfer.endUT = join + 340000.0;
            transfer.inclination += 7.0;
            bool Dropped(int frame, OrbitSegment applied, double at)
                => ShadowRenderDriver.DropStockConicSeedOfAnotherClock(pid, frame, applied, shift, shift, () => at);
            ShadowRenderDriver.Reset();
            try
            {
                ShadowRenderDriver.SetStockConicSeedForTesting(pid, 10, laps, laps.bodyName);
                Assert.False(Dropped(11, transfer, join + shift - 1.0));            // still on the laps
                Assert.False(Dropped(11, transfer, transfer.endUT + shift + 1.0));  // on neither: the seed is as good
                OrbitSegment longer = laps;
                longer.endUT = transfer.endUT;
                Assert.False(Dropped(11, longer, live));                            // the same orbit, recorded in pieces
                Assert.False(Dropped(10, transfer, live));                          // this frame's own seed
                Assert.True(Dropped(11, transfer, live));
                Assert.False(ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 11, out _, out _));
            }
            finally { ShadowRenderDriver.Reset(); }
        }

        // catches: the icon off its orbit until the next half-second map pass where the second half of a longer coast
        // begins (FFL-68 2026-12-25_1336, 2,259 km), and a clock moved twice, or for another orbit, or for another ship.
        [Fact]
        public void WhereAnAimedCoastChangesItsClock_TheIconsClockGoesWithTheOrbit()
        {
            const uint pid = 4244;
            const double shift = 1038039.6, longer = 8223.9;
            OrbitSegment first = SunLeg(LoopUT(entry - 5000.0)), second = first, other = first;
            second.aimedClockSeconds = other.aimedClockSeconds = longer;
            other.semiMajorAxis *= 1.01;
            void Stamp(int frame, OrbitSegment s) => ShadowRenderDriver.StampIntent(pid, frame,
                new GhostRenderIntent(true, Treatment.StockConic, 0.0, s.bodyName, SegmentPayload.ForConic(s), null), false, default(GhostPlaybackLogic.LoopUnit));
            void Applied(double at, double clock)
            {
                GhostMapPresence.ghostOrbitEpochShift[pid] = at;
                GhostMapPresence.ghostOrbitAimedClock[pid] = clock;
            }
            double Now() => GhostMapPresence.GetGhostOrbitEpochShift(pid);
            ShadowRenderDriver.Reset();
            try
            {
                Applied(shift, 0.0);
                Stamp(10, first);
                Assert.Equal(shift, Now());
                Stamp(11, second);
                Assert.Equal(shift + longer, Now(), 6);
                Stamp(12, second);
                Assert.Equal(shift + longer, Now(), 6);
                // A map pass was there first.
                Stamp(13, first);
                Applied(shift + longer, longer);
                Stamp(14, second);
                Assert.Equal(shift + longer, Now(), 6);
                // The next orbit waits for the pass that applies it.
                Applied(shift, 0.0);
                Stamp(15, first);
                Stamp(16, other);
                Assert.Equal(shift, Now());
                // A vessel without a clock gets none.
                Stamp(17, first);
                GhostMapPresence.ghostOrbitEpochShift.Remove(pid);
                Stamp(18, second);
                Assert.False(GhostMapPresence.ghostOrbitEpochShift.ContainsKey(pid));
            }
            finally
            {
                ShadowRenderDriver.Reset();
                GhostMapPresence.ghostOrbitEpochShift.Remove(pid);
                GhostMapPresence.ghostOrbitAimedClock.Remove(pid);
            }
        }

        // catches: the drop, and the orbit put on the live clock in the seed's place, moved behind the drive call.
        [Fact]
        public void TheMapOrbit_DropsTheSeedBeforeItIsDriven()
        {
            string body = SourceScanText.ReadCode(System.IO.Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", "GhostMapPresence.ProtoVesselLifecycle.cs"));
            body = body.Substring(body.IndexOf("private static void ApplyOrbitToVessel(", StringComparison.Ordinal));
            int drop = body.IndexOf("ReplaceSeedOfAnotherClock(", StringComparison.Ordinal);
            int before = body.IndexOf("double shiftBefore = StoredEpochShift(vessel.persistentId);", StringComparison.Ordinal);
            int store = body.IndexOf("ghostOrbitEpochShift[vessel.persistentId] = ", StringComparison.Ordinal);
            int drive = body.IndexOf("vessel.orbitDriver.updateFromParameters();", StringComparison.Ordinal);
            Assert.True(0 < before && before < drop && drop < store && store < drive);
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
