using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The arrival hold on the heliocentric PARKING path (todo REAIM-PARKING-PATH-ARRIVAL-HOLD): a
    /// looped mission that waits in a solar orbit, then transfers and lands. Its descent trigger
    /// times the landing whenever the flight was slower than the geometric transfer estimate, and
    /// needs no hold for it. Two shapes were wrong. A flight as fast as the estimate engages no
    /// trigger, and with a parking orbit followed by a lower one it had no hold either, so the
    /// descent started off its recorded planet phase in every window. And a flight a little slower
    /// than the estimate carried both, and the trigger started the descent while the hold still
    /// kept the ship at the SOI edge.
    ///
    /// <para>Built on the committed <c>duna-park-recorded</c> through the real builder. Its own
    /// flight is 2,860,033 s slower than the estimate, so the other speeds come from stretching
    /// Duna's solar period (<see cref="ArrivalHoldEveryLandingTests.StretchedDunaBodies"/>).</para>
    /// </summary>
    [Collection("Sequential")]
    public class ParkingPathLandingHoldTests : IDisposable
    {
        private const string Fixture = "duna-park-recorded";
        private const int LastCycle = 20;
        private const double StockDunaOrbitPeriodSeconds = 17315400.0;
        private const double SiteAlignRotationDeg = 16.813;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public ParkingPathLandingHoldTests()
        {
            Quiet();
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            ResetResolver();
        }

        public void Dispose()
        {
            RenderCompositionRecorder.ForceEnabledForTesting = false;
            DescentRenderTrace.ResetForTesting();
            ResetResolver();
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetResolver()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.RestitchRotationOverrideForTesting = null;
        }

        private static void Quiet()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        private void CaptureLog()
        {
            logLines.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private sealed class Landing
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit U;
            internal GhostPlaybackLogic.LoopUnit Unit => U.Unit;
            internal double GeometricShift, SeamUT, DunaDay;
        }

        /// <summary>duna-park-recorded with Duna on the given solar period, optionally with its
        /// 12-revolution capture orbit replaced by a 3-revolution one and a 1-revolution lower
        /// orbit. The builder's lines are left in <see cref="logLines"/>.</summary>
        private Landing Build(double dunaOrbitPeriod, bool lowerOrbit)
        {
            var bodies = new ArrivalHoldEveryLandingTests.StretchedDunaBodies(dunaOrbitPeriod);
            Quiet();
            int tm = OrbitArrivalTurnFixtureTests.BuildUnit(Fixture, null, bodies).TransferMemberIndex;
            CaptureLog();
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(Fixture,
                lowerOrbit
                    ? committed => ArrivalHoldEveryLandingTests.ReshapeDunaParkArrival(committed, tm, bodies)
                    : (Action<List<Recording>>)null,
                bodies);
            Quiet();
            Assert.True(u.Plan.DepartedFromHeliocentricPark, "the parking path");
            return new Landing
            {
                U = u,
                GeometricShift = DescentTriggerDirectPathHazardTests.GeometricShift(u.Plan, bodies),
                DunaDay = bodies.RotationPeriod("Duna"),
                SeamUT = u.Committed[tm].OrbitSegments
                    .Where(s => !s.isPredicted && s.bodyName == "Duna").Max(s => s.endUT),
            };
        }

        /// <summary>Every window answers with one capture shift (0 = a faithful window) and one
        /// S4 rotation.</summary>
        private static void SetWindowAnswer(double shift, double restitchRotationDeg = 0.0)
        {
            ResetResolver();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                 ReaimWindowPlanner.ReaimWindowSchedule sc, long w, out double captureShiftSeconds) =>
                {
                    captureShiftSeconds = shift;
                    return new List<OrbitSegment>(segs ?? new List<OrbitSegment>());
                };
            ReaimPlaybackResolver.Shared.RestitchRotationOverrideForTesting = (id, w) => restitchRotationDeg;
        }

        private static double Residual(Landing l, double descentStartUT, double siteAlignOffset = 0.0)
            => DescentTriggerDirectPathHazardTests.WrapHalf(
                descentStartUT - l.SeamUT - siteAlignOffset, l.DunaDay);

        private static void Timing(Landing l, long cycle, double siteAlignOffset,
            out double conicEnd, out double trigger)
            => DescentTrigger.ComputeDescentTiming(
                cycle, l.Unit.PhaseAnchorUT, l.Unit.CadenceSeconds, l.Unit.SpanStartUT, l.Unit.RecordedDeorbitUT,
                l.Unit.DestinationBodyRotationPeriodSeconds,
                GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(l.Unit, cycle), l.Unit.LoiterCuts,
                out conicEnd, out _, out trigger, siteAlignOffset);

        // ------------------------------------------------------------------ no trigger, no hold

        /// <summary>
        /// Red before the fix: a flight as fast as the geometric estimate engages no trigger, and
        /// the re-timer declines the short lower orbit, so the unit carried no hold and the descent
        /// started at whatever phase of Duna's day the window brought (at 30,500,000 s: 66 degrees
        /// off in window 0, 133 in window 5). It now takes the rotation hold with the capture orbit
        /// kept whole. Windows 0 to 20 start the descent a whole number of Duna days from the
        /// recorded one, and the drawn piece and the route clock read the same loop UT.
        /// </summary>
        [Theory]
        [InlineData(30500000.0)]
        [InlineData(34000000.0)]
        public void FastFlight_NoTrigger_TakesTheRotationHold_AndLandsOnTheSpotInEveryWindow(double dunaOrbitPeriod)
        {
            Landing l = Build(dunaOrbitPeriod, lowerOrbit: true);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            Assert.True(l.GeometricShift > 0.0);
            Assert.False(unit.HasDescentTrigger);
            Assert.True(unit.ArrivalHoldSeconds > 0.0, "the rotation hold applies");
            Assert.Equal(l.DunaDay, unit.ArrivalAlignPeriodSeconds);
            Assert.True(unit.LoiterCuts == null || unit.LoiterCuts.All(c => c.EndUT <= l.U.Plan.RecordedArrivalUT),
                "no cut after the SOI entry");
            Assert.Contains(logLines, x => x.Contains("[Reaim]")
                && x.Contains("whole-loiter hold keeps the destination loiter whole") && x.Contains("shape=landing"));

            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(unit);
            int piece = FirstPieceAfterSeam(l);
            Recording rec = l.U.Committed[piece];
            for (long n = 0; n <= LastCycle; n++)
            {
                string at = "w" + n.ToString(IC);
                double start = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, n, l.SeamUT, at);
                double off = Residual(l, start);
                Assert.True(Math.Abs(off) < 1e-3, at + ": descent " + off.ToString("R", IC) + " s off its Duna phase");

                double probe = start + 60.0;
                double drawn = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    piece, rec.StartUT, rec.EndUT, probe, set, out bool hidden);
                Assert.False(hidden, at + ": the descent piece is drawn");
                Assert.True(Math.Abs(drawn - (l.SeamUT + 60.0)) < 1e-3, at + ": drawn " + drawn.ToString("R", IC));
                Assert.True(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(
                    unit, probe, out double routeLoopUT, out long routeCycle, out _), at + ": route clock");
                Assert.Equal(n, routeCycle);
                Assert.True(Math.Abs(routeLoopUT - drawn) < 1e-6, at + ": route " + routeLoopUT.ToString("R", IC));
            }
        }

        private static int FirstPieceAfterSeam(Landing l)
            => l.Unit.MemberIndices
                .Where(m => m != l.U.TransferMemberIndex
                    && Math.Abs(l.U.Committed[m].StartUT - l.SeamUT) < 1.0
                    && l.U.Committed[m].EndUT > l.SeamUT + 60.0)
                .First();

        // ------------------------------------------------------------------ trigger and hold together

        /// <summary>
        /// Red before the fix: with the build shift between 0 and the arrival-to-deorbit time
        /// (87,445 s) the unit carried the re-timer's hold AND the trigger, and the trigger, which
        /// does not count the hold, started the descent up to 53,984 s before the held ship had
        /// finished its parking orbit. The hold is given up with one line; the trigger alone lands
        /// on the recorded spot in windows 0 to 20, never before the clock reaches the conic end,
        /// whether the window applied its shift or fell back faithful.
        /// </summary>
        [Theory]
        [InlineData(30000000.0, false)]
        [InlineData(30270000.0, false)]
        [InlineData(30310000.0, false)]
        [InlineData(30270000.0, true)]
        public void SmallShift_GivesUpTheHold_AndTheDescentWaitsForTheShip(double dunaOrbitPeriod, bool faithful)
        {
            Landing l = Build(dunaOrbitPeriod, lowerOrbit: false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            Assert.True(l.GeometricShift < 0.0 && l.GeometricShift > l.U.Plan.RecordedArrivalUT - l.SeamUT);
            Assert.True(unit.HasDescentTrigger);
            Assert.Equal(0.0, unit.ArrivalHoldSeconds);
            Assert.True(double.IsNaN(unit.ArrivalAlignPeriodSeconds));
            Assert.Single(unit.LoiterCuts);
            Assert.Single(logLines, x => x.Contains("[ReaimDescent]")
                && x.Contains("arrival hold given up path=parking reason=trigger-times-landing dest=Duna"));

            SetWindowAnswer(faithful ? 0.0 : l.GeometricShift);
            for (long n = 0; n <= LastCycle; n++)
            {
                string at = "w" + n.ToString(IC);
                Timing(l, n, 0.0, out double conicEnd, out double trigger);
                Assert.True(Math.Abs(Residual(l, trigger)) < 1e-3, at + ": on the spot");
                double shipAtConicEnd = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, n, conicEnd, at);
                Assert.True(trigger - shipAtConicEnd > -1e-3,
                    at + ": descent " + (trigger - shipAtConicEnd).ToString("R", IC) + " s after the ship's conic end");
            }
        }

        /// <summary>The recorded shape keeps its unit: the shift moves the conic end past the SOI
        /// entry, where the hold and the trigger agree in every window, shifted or faithful.</summary>
        [Fact]
        public void RecordedShape_KeepsItsHoldAndItsTrigger()
        {
            Landing l = Build(StockDunaOrbitPeriodSeconds, lowerOrbit: false);
            Assert.True(l.Unit.HasDescentTrigger);
            Assert.Equal(27310.0, l.Unit.ArrivalHoldSeconds, 0);
            Assert.Equal(l.DunaDay, l.Unit.ArrivalAlignPeriodSeconds);
            Assert.Single(l.Unit.LoiterCuts);
            Assert.DoesNotContain(logLines, x => x.Contains("arrival hold given up"));
            foreach (double shift in new[] { l.GeometricShift, 0.0 })
            {
                SetWindowAnswer(shift);
                for (long n = 0; n <= LastCycle; n++)
                {
                    string at = "shift " + shift.ToString("F0", IC) + " w" + n.ToString(IC);
                    Timing(l, n, 0.0, out double conicEnd, out double trigger);
                    Assert.True(Math.Abs(Residual(l, trigger)) < 1e-3, at);
                    Assert.True(trigger - DescentTriggerDirectPathHazardTests.ClockLiveAt(l.Unit, n, conicEnd, at)
                        > -1e-3, at);
                }
            }
        }

        [Fact]
        public void TriggerDisplacesTheHold_OnlyForARotationHoldAndAShiftShortOfTheEntry()
        {
            var hold = ArrivalHoldPlanner.ArrivalHoldResult.None;
            hold.Applied = true;
            hold.HoldAtUT = 1000.0;
            hold.HoldSeconds = 50.0;
            const double seam = 1400.0;
            Assert.True(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(hold, -1.0, seam));
            Assert.True(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(hold, -399.0, seam));
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(hold, -400.0, seam));
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(hold, 0.0, seam));
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(hold, double.NaN, seam));
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(hold, -1.0, double.NaN));
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(
                ArrivalHoldPlanner.ArrivalHoldResult.None, -1.0, seam));
            var station = hold; station.IsStationHold = true;
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(station, -1.0, seam));
            var joint = hold; joint.IsJointHold = true;
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(joint, -1.0, seam));
            var stationOnly = station; stationOnly.IsStationOnlyFallback = true;
            Assert.True(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(stationOnly, 0.0, seam));
            var config = hold; config.IsConfigHold = true;
            Assert.False(MissionLoopUnitBuilder.ParkingTriggerDisplacesArrivalHold(config, -1.0, seam));
        }

        // ------------------------------------------------------------------ the RC-DESCENT reading

        [Fact]
        public void SiteRotationResidual_CountsTheSiteAlignOffset()
        {
            Assert.Equal(0.0, DescentTrigger.SiteRotationResidualDeg(400.0, 100.0, 100.0, 0.0), 9);
            Assert.Equal(0.0, DescentTrigger.SiteRotationResidualDeg(425.0, 100.0, 100.0, 25.0), 9);
            Assert.Equal(90.0, DescentTrigger.SiteRotationResidualDeg(425.0, 100.0, 100.0, 0.0), 9);
            Assert.Equal(90.0, Math.Abs(DescentTrigger.SiteRotationResidualDeg(400.0, 100.0, 100.0, 25.0)), 9);
        }

        /// <summary>
        /// Red before the fix: a window whose arrival chain S4 turned by 16.813 degrees (duna-park's
        /// measured window 0) fires its trigger that much of a Duna day later and lands on the
        /// recorded site, but the trace read the turn itself as a landing error, so RC-DESCENT would
        /// have failed a correct landing. The residual is now 0 and the event carries the offset.
        /// </summary>
        [Fact]
        public void TurnedWindow_ReadsNoLandingError_AndCarriesItsOffset()
        {
            Landing l = Build(StockDunaOrbitPeriodSeconds, lowerOrbit: false);
            SetWindowAnswer(l.GeometricShift, SiteAlignRotationDeg);
            double offset = SiteAlignRotationDeg / 360.0 * l.DunaDay;
            Assert.Equal(offset, GhostPlaybackLogic.ResolveDescentSiteAlignOffsetSeconds(l.Unit, 0), 6);
            Timing(l, 0, offset, out _, out double trigger);
            Assert.True(Math.Abs(Residual(l, trigger, offset)) < 1e-3);

            int member = FirstPieceAfterSeam(l);
            Assert.Contains(member, l.Unit.DescentMemberIndices);
            Recording rec = l.U.Committed[member];
            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(l.Unit);
            RenderCompositionRecorder.ForceEnabledForTesting = true;
            CaptureLog();
            DescentRenderTrace.ResetForTesting();
            GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                member, rec.StartUT, rec.EndUT, trigger - 5.0, set, out _);
            GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                member, rec.StartUT, rec.EndUT, trigger + 5.0, set, out bool hidden);
            Assert.False(hidden, "the descent plays at its trigger");

            List<ConfigNode> events = RenderCompositionRecorder.ManifestForTesting
                .BuildFileNode(new RenderCompositionManifest.ManifestHeader(
                    1000.0, "verb", "FLIGHT", "test-save", true, false, true))
                .GetNode(RenderCompositionManifest.RootNodeName).GetNode("OBSERVED")
                .GetNodes("CLOCK_EVENT")
                .Where(e => e.GetValue("kind") == RenderCompositionManifest.ClockDescentPhase).ToList();
            Assert.Equal(2, events.Count);
            foreach (ConfigNode e in events)
            {
                Assert.True(double.Parse(e.GetValue("detailC"), IC) < 1e-3, "residual " + e.GetValue("detailC"));
                Assert.Equal(offset, double.Parse(e.GetValue("detailF"), IC), 6);
            }
            Assert.Contains(logLines, x => x.Contains("DESCENT WINDOW cycle=0")
                && x.Contains("siteAlignOffset=" + offset.ToString("F1", IC) + "s")
                && x.Contains("siteRotResidual=0.0000deg"));
        }
    }
}
