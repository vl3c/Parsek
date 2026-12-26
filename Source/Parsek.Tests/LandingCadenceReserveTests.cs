using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR M (owner ruling 2026-12-19): a looped re-aimed landing whose arrival hold
    /// at the target's SOI edge (up to one target day, plus the launch-day term) does not fit its
    /// cadence flies every k-th window, k the smallest multiple of the synodic period that fits,
    /// so every flown window lands on its recorded spot. Before the fix the Moho synthetic
    /// landing (the headless measurement on claude/w1-landing-proof-1797700997) flew every window
    /// and clamped the hold on 14 of windows 1..20, landing off its spot there.
    ///
    /// <para>The synthetic landing is the measurement's: the committed direct orbit-arrival
    /// fixture with a body-fixed descent and a Landed ending appended to its transfer member, so
    /// the real builder puts the rotation hold on it. Every other unit (orbit arrivals, landings
    /// with room, the moon-pass landing, the parking-path landing) keeps today's cadence.</para>
    /// </summary>
    [Collection("Sequential")]
    public class LandingCadenceReserveTests : IDisposable
    {
        private const double DescentSeconds = 1200.0;
        private const double DescentStepSeconds = 10.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public LandingCadenceReserveTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the synthetic landing

        private static bool HasAtmosphere(string body)
            => body == "Eve" || body == "Duna" || body == "Kerbin" || body == "Laythe" || body == "Jool";

        // The measurement's landing tail: a body-fixed descent from the transfer member's last
        // sample to the ground, then a stationary surface section, ending Landed.
        private static double AppendLandingTail(Recording tm, string target)
        {
            TrajectoryPoint last = tm.Points[tm.Points.Count - 1];
            Assert.Equal(target, last.bodyName);
            double t0 = last.ut;
            var descent = new TrackSection
            {
                environment = HasAtmosphere(target) ? SegmentEnvironment.Atmospheric : SegmentEnvironment.Approach,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = t0,
                endUT = t0 + DescentSeconds,
                frames = new List<TrajectoryPoint>(),
                sampleRateHz = (float)(1.0 / DescentStepSeconds),
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };
            int n = (int)(DescentSeconds / DescentStepSeconds);
            for (int i = 1; i <= n; i++)
            {
                double f = (double)i / n;
                TrajectoryPoint p = last;
                p.ut = t0 + i * DescentStepSeconds;
                p.latitude = last.latitude + 1.5 * f;
                p.longitude = last.longitude + 4.0 * f;
                p.altitude = last.altitude * (1.0 - f) * (1.0 - f);
                descent.frames.Add(p);
            }
            TrajectoryPoint ground = descent.frames[descent.frames.Count - 1];
            var surface = new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = ground.ut,
                endUT = ground.ut + 10.0,
                frames = new List<TrajectoryPoint>(),
                sampleRateHz = 0.1f,
                minAltitude = 0f,
                maxAltitude = 0f,
            };
            TrajectoryPoint rest = ground;
            surface.frames.Add(ground);
            rest.ut = ground.ut + 10.0;
            surface.frames.Add(rest);
            tm.TrackSections.Add(descent);
            tm.TrackSections.Add(surface);
            tm.Points.AddRange(descent.frames);
            tm.Points.Add(rest);
            tm.TerminalStateValue = TerminalState.Landed;
            tm.TerminalOrbitBody = null;
            return rest.ut;
        }

        private sealed class Landing
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit Loaded;
            internal double TouchdownUT;
            internal GhostPlaybackLogic.LoopUnit Unit => Loaded.Unit;
        }

        // turns: false gives the ship a loop anchor, which refuses the landing turn, so the unit waits at
        // the target's edge as any landing the turn cannot carry does.
        private static Landing BuildLanding(string fixture, bool turns = true)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit baseline = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            int tmIndex = baseline.TransferMemberIndex;
            string target = baseline.Plan.TargetBody;
            double td = double.NaN;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                committed =>
                {
                    td = AppendLandingTail(committed[tmIndex], target);
                    if (!turns)
                        committed[tmIndex].LoopAnchorVesselId = 1u;
                });
            return new Landing { Loaded = u, TouchdownUT = td };
        }

        private static double Mod(double x, double m)
        {
            double r = x % m;
            return r < 0.0 ? r + m : r;
        }

        private static double WrapHalf(double x, double m)
        {
            double r = Mod(x, m);
            return r > m / 2.0 ? r - m : r;
        }

        private struct CycleRead
        {
            internal long Cycle;
            internal double W, WClock, Residual, Room;
        }

        // The measurement's clock read for one flown cycle: the hold the per-loop formula asks
        // for (W), the hold the clock applied (WClock: the shift at the touchdown minus the shift
        // at the SOI edge) and the touchdown's planet-turn residual off whole target days.
        private static CycleRead ReadCycle(Landing l, long cycle)
        {
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            double recArr = l.Loaded.Plan.RecordedArrivalUT;
            double T = unit.ArrivalAlignPeriodSeconds;
            double dep = l.Loaded.Schedule.DepartureUTForWindow(cycle);
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, dep, recArr, out double entryLive));
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, dep, l.TouchdownUT - 1.0, out double tdLive));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, tdLive, out double tdLoop, out long cyc));
            double shift = tdLive - tdLoop;
            double compressed = GhostPlaybackLogic.CompressSpanUT(unit.SpanEndUT, unit.LoiterCuts)
                - GhostPlaybackLogic.CompressSpanUT(unit.SpanStartUT, unit.LoiterCuts);
            return new CycleRead
            {
                Cycle = cyc,
                W = GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(
                    unit.ArrivalHoldSeconds, cyc, unit.CadenceSeconds, T),
                WClock = shift - (entryLive - recArr),
                Residual = WrapHalf(shift, T),
                Room = unit.CadenceSeconds - compressed,
            };
        }

        // ------------------------------------------------------------------ the Moho landing

        // catches: the Moho landing flying every window with its hold clamped by the cadence
        // (today: 14 of windows 1..20 off the recorded spot). After the fix the cadence is two
        // synodic periods, every flown cycle (windows 0, 2, .., 20 of the old clock: 11 cycles,
        // 10 of them in windows 1..20) has room for its whole hold and touches down on the spot.
        [Fact]
        public void Moho_WaitingAtTheEdge_FliesEverySecondWindow_EveryFlownWindowOnTheSpot()
        {
            Landing l = BuildLanding("moho-orbit-recorded", turns: false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            double synodic = l.Loaded.Schedule.SynodicPeriodSeconds;
            output.WriteLine("moho cadence=" + unit.CadenceSeconds.ToString("R", IC)
                + " synodic=" + synodic.ToString("R", IC)
                + " unreserved=" + unit.UnreservedCadenceSeconds.ToString("R", IC)
                + " Trot=" + unit.ArrivalAlignPeriodSeconds.ToString("R", IC));

            Assert.True(unit.ArrivalHoldSeconds > 0.0, "the rotation hold is on the landing");
            Assert.Equal(2.0 * synodic, unit.CadenceSeconds, 6);
            Assert.Equal(unit.CadenceSeconds, l.Loaded.Schedule.CadenceSeconds);

            int flownInOneToTwenty = 0;
            for (long cycle = 0; cycle <= 10; cycle++)
            {
                CycleRead r = ReadCycle(l, cycle);
                string at = "cycle " + cycle + " (old window " + (2 * cycle) + ")";
                output.WriteLine(at + " W=" + r.W.ToString("F1", IC) + " Wclock=" + r.WClock.ToString("F1", IC)
                    + " room=" + r.Room.ToString("F0", IC) + " residual=" + r.Residual.ToString("G3", IC));
                Assert.Equal(cycle, r.Cycle);
                Assert.True(r.W <= r.Room, at + ": the hold fits the cadence");
                Assert.True(Math.Abs(r.WClock - r.W) < 0.01, at + ": the clock applies the whole hold, " + r.WClock);
                Assert.True(Math.Abs(r.Residual) < 1e-3, at + ": touchdown off the spot by " + r.Residual + " s");
                if (2 * cycle >= 1 && 2 * cycle <= 20)
                    flownInOneToTwenty++;
            }
            Assert.Equal(10, flownInOneToTwenty);
        }

        // catches: the reserved unit staying pad-aligned (PadAlignLaunch needs cadence == synodic,
        // so a doubled cadence quantized to a day would drift off the window lattice) or not
        // launching through the launch hold the launch-day term pays for.
        [Fact]
        public void Moho_ReservedUnit_DeclinesPadAlign_EngagesTheLaunchHold()
        {
            Landing l = BuildLanding("moho-orbit-recorded", turns: false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            double synodic = l.Loaded.Schedule.SynodicPeriodSeconds;
            Assert.True(unit.LaunchHoldEngaged, "the launch hold engages once pad alignment declines");
            // Unquantized: the window lattice is the synodic period itself, k = 2.
            Assert.Equal(2.0 * synodic, unit.CadenceSeconds);
            Assert.Equal(unit.CadenceSeconds, l.Loaded.Schedule.DepartureUTForWindow(1)
                - l.Loaded.Schedule.DepartureUTForWindow(0), 3);
        }

        // catches: the unit not carrying today's clock, which a supply route saved before the
        // reserve counts its cursors on (RouteOrchestrator.ReconcileCursorClock reads it).
        [Fact]
        public void Moho_ReservedUnit_CarriesTodaysUnreservedClock()
        {
            Landing l = BuildLanding("moho-orbit-recorded", turns: false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            double synodic = l.Loaded.Schedule.SynodicPeriodSeconds;
            const double kerbinDay = 21549.425183;
            Assert.True(unit.IsCadenceReserved);
            // Today's cadence: the synodic period quantized to whole Kerbin days by pad alignment.
            Assert.True(Math.Abs(unit.UnreservedCadenceSeconds - synodic) <= kerbinDay / 2.0 + 1e-6,
                "unreserved cadence " + unit.UnreservedCadenceSeconds);
            double dayResidue = Mod(unit.UnreservedCadenceSeconds, kerbinDay);
            Assert.True(dayResidue < 1e-3 || kerbinDay - dayResidue < 1e-3,
                "unreserved cadence not whole Kerbin days: residue " + dayResidue);
            // Today's anchor sits within a day and a half of the reserved one (the pad nudge).
            Assert.True(Math.Abs(unit.UnreservedPhaseAnchorUT - unit.PhaseAnchorUT) <= 1.5 * kerbinDay,
                "anchor nudge " + (unit.UnreservedPhaseAnchorUT - unit.PhaseAnchorUT));
        }

        // catches: the reserve raising the cadence without a line naming it.
        [Fact]
        public void Moho_ReserveLogsOneLine()
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            BuildLanding("moho-orbit-recorded", turns: false);
            Assert.Contains(logLines, x => x.Contains("[Reaim]")
                && x.Contains("landing cadence RESERVED") && x.Contains("every 2 windows (was 1)")
                && x.Contains("padAlign=declined"));
        }

        // catches: a landing whose every launch turns its way in (LandingAim) still flying every second
        // window for a wait it never takes, or losing the turn of its launch side with the reserve.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Moho_TurningItsWayIn_FliesEveryWindow(bool ellipseFirst)
        {
            Landing l = ellipseFirst ? BuildLandingAfterEllipseThenLowOrbit("moho-orbit-recorded")
                : BuildLanding("moho-orbit-recorded");
            Landing waits = BuildLanding("moho-orbit-recorded", turns: false);
            ReaimMissionPlan plan = l.Loaded.Plan;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.True(plan.LandingHold.EveryWindowTurns, plan.LandingTurnDecline + " hold=" + l.Unit.ArrivalHoldSeconds + " res=" + l.Unit.IsCadenceReserved + " T=" + plan.LandingHold.TargetDaySeconds + " cad=" + plan.LandingHold.CadenceSeconds);
            Assert.False(l.Unit.IsCadenceReserved);
            Assert.Equal(waits.Unit.UnreservedCadenceSeconds, l.Unit.CadenceSeconds);
            Assert.Equal(waits.Unit.UnreservedPhaseAnchorUT, l.Unit.PhaseAnchorUT);
            Assert.Equal(waits.Loaded.Plan.DepartureTurnEligible, plan.DepartureTurnEligible);
        }

        // ------------------------------------------------------------------ a landing with no hold

        // A loiter on the target as an on-rails orbit segment with its checkpoint section.
        private static double AppendTargetLoiter(
            Recording tm, string target, double startUT, double sma, double ecc, double revs)
        {
            double period = 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / new OrbitArrivalTurnFixtureTests.RotatingStockBodies().GravParameter(target));
            var seg = new OrbitSegment
            {
                startUT = startUT,
                endUT = startUT + revs * period,
                semiMajorAxis = sma,
                eccentricity = ecc,
                inclination = 5.0,
                longitudeOfAscendingNode = 40.0,
                argumentOfPeriapsis = 30.0,
                meanAnomalyAtEpoch = 0.0,
                epoch = startUT,
                bodyName = target,
                isPredicted = false,
            };
            tm.OrbitSegments.Add(seg);
            tm.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = seg.startUT,
                endUT = seg.endUT,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { seg },
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            });
            return seg.endUT;
        }

        // The review shape: capture into an ellipse, wait over two revolutions, lower the orbit
        // for one revolution, deorbit. The capture ellipse gets a keepRevs=1 cut that ends after
        // the arrival, and the destination trim picks the last (one-revolution) run and declines,
        // so the shipped arrival hold refuses the landing: it takes no hold at all.
        private static Landing BuildLandingAfterEllipseThenLowOrbit(string fixture, bool turns = true)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit baseline = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            int tmIndex = baseline.TransferMemberIndex;
            string target = baseline.Plan.TargetBody;
            double td = double.NaN;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                committed =>
                {
                    Recording tm = committed[tmIndex];
                    TrajectoryPoint last = tm.Points[tm.Points.Count - 1];
                    double t = Math.Max(last.ut, tm.TrackSections[tm.TrackSections.Count - 1].endUT) + 1.0;
                    t = AppendTargetLoiter(tm, target, t, 400000.0, 0.3, 3.2);
                    t = AppendTargetLoiter(tm, target, t + 1.0, 290000.0, 0.001, 1.3);
                    TrajectoryPoint low = last;
                    low.ut = t;
                    low.altitude = 50000.0;
                    tm.Points.Add(low);
                    td = AppendLandingTail(tm, target);
                    if (!turns)
                        tm.LoopAnchorVesselId = 1u;
                });
            return new Landing { Loaded = u, TouchdownUT = td };
        }

        // catches: the capture ellipse then a one-revolution lower orbit losing its every-second-
        // window reserve. The plain hold refuses its destination cut; the whole-loiter retry
        // (REAIM-LANDING-HOLD-EVERY-LANDING) then holds it with the destination loiter kept whole,
        // so the hold applies, the reserve stays (the room rule counts the loiter whole too) and
        // the undo does not fire. The undo itself is pinned by UndoReserve_RestoresTodaysUnit.
        [Fact]
        public void Moho_EllipseThenLowOrbit_TakesWholeLoiterHold_AndKeepsTheReserve()
        {
            Landing plain = BuildLanding("moho-orbit-recorded", turns: false);
            double baseCadence = plain.Unit.UnreservedCadenceSeconds;

            MissionLoopUnitBuilder.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            Landing l = BuildLandingAfterEllipseThenLowOrbit("moho-orbit-recorded", turns: false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            output.WriteLine("whole-loiter cadence=" + unit.CadenceSeconds.ToString("R", IC)
                + " base=" + baseCadence.ToString("R", IC)
                + " hold=" + unit.ArrivalHoldSeconds.ToString("R", IC)
                + " cuts=" + (unit.LoiterCuts?.Count ?? 0).ToString(IC));

            Assert.True(unit.ArrivalHoldSeconds > 0.0, "the whole-loiter retry holds this landing");
            Assert.False(unit.LoiterCuts != null
                && unit.LoiterCuts.Any(c => c.EndUT > l.Loaded.Plan.RecordedArrivalUT),
                "the destination loiter is kept whole");
            Assert.True(unit.IsCadenceReserved, "the reserve stays: the hold applies");
            Assert.Equal(baseCadence, unit.UnreservedCadenceSeconds);
            Assert.True(unit.CadenceSeconds > baseCadence * 1.5, "flies every k-th window, k >= 2");
            Assert.DoesNotContain(logLines, x => x.Contains("landing cadence reserve UNDONE"));
        }

        // catches: the undo leaving any reserved value behind: the reserved cadence or anchor, the
        // launch hold the declined pad alignment engaged, or the unreserved clock a route reads.
        // Both of today's shapes: pad-aligned (no launch hold) and pad declined (launch hold on).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UndoReserve_RestoresTodaysUnit(bool padApplied)
        {
            var preSched = new ReaimWindowPlanner.ReaimWindowSchedule
            {
                Valid = true, FirstDepartureUT = 5000.0, SynodicPeriodSeconds = Syn,
                PhaseAnchorUT = 100.0, CadenceSeconds = Syn,
            };
            var prePad = new ReaimWindowPlanner.PadAlignResult
            {
                Applied = padApplied, PhaseAnchorUT = 110.0, CadenceSeconds = 990.0,
                FirstDepartureUT = 5010.0, SynodicPeriodSeconds = 990.0,
            };
            ReaimWindowPlanner.ReaimWindowSchedule sched = preSched;
            sched.CadenceSeconds = 2.0 * Syn;
            double anchor = 100.0, cadence = 2.0 * Syn, overlap = 2.0 * Syn;
            bool launchHold = true;
            double launchPeriod = 30.0, soiExit = 400.0;
            double unreservedCadence = padApplied ? 990.0 : Syn;
            double unreservedAnchor = padApplied ? 110.0 : 100.0;

            MissionLoopUnitBuilder.UndoLandingCadenceReserve(
                "m", "Moho", preSched, prePad, 100.0, Syn, true, 30.0, 400.0,
                ref sched, ref anchor, ref cadence, ref overlap,
                ref launchHold, ref launchPeriod, ref soiExit,
                ref unreservedCadence, ref unreservedAnchor);

            double expectCadence = padApplied ? 990.0 : Syn;
            Assert.Equal(expectCadence, cadence);
            Assert.Equal(expectCadence, overlap);
            Assert.Equal(expectCadence, sched.CadenceSeconds);
            Assert.Equal(padApplied ? 110.0 : 100.0, anchor);
            Assert.Equal(padApplied ? 5010.0 : 5000.0, sched.FirstDepartureUT);
            Assert.Equal(padApplied ? 990.0 : Syn, sched.SynodicPeriodSeconds);
            Assert.Equal(!padApplied, launchHold);
            Assert.Equal(padApplied ? double.NaN : 30.0, launchPeriod);
            Assert.Equal(padApplied ? double.NaN : 400.0, soiExit);
            Assert.True(double.IsNaN(unreservedCadence));
            Assert.True(double.IsNaN(unreservedAnchor));
        }

        // ------------------------------------------------------------------ unchanged units

        // catches: the reserve touching a unit that already has room (the four other direct
        // landings) or a unit that is not a rotation-held landing (every committed orbit arrival
        // as recorded, the moon-pass landing duna-one, the parking-path landing duna-park).
        [Theory]
        [InlineData("duna-direct-recorded", true)]
        [InlineData("eve-orbit-recorded", true)]
        [InlineData("dres-orbit-recorded", true)]
        [InlineData("eeloo-orbit-recorded", true)]
        [InlineData("moho-orbit-recorded", false)]
        [InlineData("duna-direct-recorded", false)]
        [InlineData("eve-orbit-recorded", false)]
        [InlineData("duna-one-recorded", false)]
        [InlineData("duna-park-recorded", false)]
        public void UnitsThatNeedNoReserve_KeepTodaysCadence(string fixture, bool withLanding)
        {
            GhostPlaybackLogic.LoopUnit unit = withLanding
                ? BuildLanding(fixture).Unit
                : OrbitArrivalTurnFixtureTests.BuildUnit(fixture).Unit;
            Assert.False(unit.IsCadenceReserved, fixture + ": reserved");
            Assert.True(double.IsNaN(unit.UnreservedCadenceSeconds));
            Assert.True(double.IsNaN(unit.UnreservedPhaseAnchorUT));
            ReaimWindowPlanner.ReaimWindowSchedule sched = unit.ReaimSchedule.Value;
            int k = (int)Math.Round(unit.CadenceSeconds / sched.SynodicPeriodSeconds);
            Assert.True(Math.Abs(unit.CadenceSeconds - k * sched.SynodicPeriodSeconds) < 1.0,
                fixture + ": cadence a whole synodic multiple");
        }

        // ------------------------------------------------------------------ the pure rule

        private const double Syn = 1000.0;

        // catches: a unit with room being raised (byte-identical today for every such unit).
        [Fact]
        public void Reserve_Fits_NotNeeded()
        {
            ReaimWindowPlanner.CadenceReserve r = ReaimWindowPlanner.ReserveLandingHoldRoom(
                Syn, Syn, false, 600.0, 400.0, 50.0, true);
            Assert.False(r.Needed);
            Assert.False(r.Applied);
            Assert.Equal(Syn, r.CadenceSeconds);
            Assert.Equal(1, r.Multiple);
        }

        // catches: the room check leaving out the hold's full day (600 + 401 > 1000 needs k = 2).
        [Fact]
        public void Reserve_NoRoom_TakesTheSmallestMultiple()
        {
            ReaimWindowPlanner.CadenceReserve r = ReaimWindowPlanner.ReserveLandingHoldRoom(
                Syn, Syn, false, 600.0, 401.0, 50.0, true);
            Assert.True(r.Needed);
            Assert.True(r.Applied);
            Assert.Equal(2, r.Multiple);
            Assert.Equal(2.0 * Syn, r.CadenceSeconds);
            Assert.Equal(1051.0, r.RequiredSeconds);
        }

        // catches: the launch-day term left out once a multiple declines pad alignment
        // (1500 + 400 + 200 > 2000 needs k = 3).
        [Fact]
        public void Reserve_LaunchDayTerm_CountsForTheRaisedCadence()
        {
            ReaimWindowPlanner.CadenceReserve r = ReaimWindowPlanner.ReserveLandingHoldRoom(
                Syn, Syn, false, 1500.0 - Syn, 400.0, 200.0, true);
            Assert.False(r.Needed); // 500 + 400 fits one window when pad-aligned (no launch hold)
            r = ReaimWindowPlanner.ReserveLandingHoldRoom(Syn, Syn, false, 1500.0, 400.0, 200.0, true);
            Assert.Equal(3, r.Multiple);
            r = ReaimWindowPlanner.ReserveLandingHoldRoom(Syn, Syn, false, 1500.0, 400.0, 200.0, false);
            Assert.Equal(2, r.Multiple); // no launch hold to engage: no launch-day term
        }

        // catches: a base cadence already above one window (span > synodic) restarting at 2
        // instead of the next multiple, and the base launch hold left out of the base check.
        [Fact]
        public void Reserve_BaseMultipleTwo_StartsAtThree()
        {
            ReaimWindowPlanner.CadenceReserve r = ReaimWindowPlanner.ReserveLandingHoldRoom(
                2.0 * Syn, Syn, true, 1500.0, 400.0, 150.0, true);
            Assert.True(r.Applied);
            Assert.Equal(2, r.BaseMultiple);
            Assert.Equal(3, r.Multiple);
            r = ReaimWindowPlanner.ReserveLandingHoldRoom(2.0 * Syn, Syn, false, 1500.0, 400.0, 150.0, true);
            Assert.False(r.Needed); // base without a launch hold: 1900 fits 2000
        }

        // catches: a flight that takes seven windows by itself (Eeloo to Eve) left without room for its wait because
        // seven is past the bound, or one that needs more than one window more taking it.
        [Fact]
        public void Reserve_FlightLongerThanTheBound_TakesOneWindowMore()
        {
            ReaimWindowPlanner.CadenceReserve r = ReaimWindowPlanner.ReserveLandingHoldRoom(
                7.0 * Syn, Syn, false, 6800.0, 400.0, 0.0, false);
            Assert.True(r.Applied);
            Assert.Equal(7, r.BaseMultiple);
            Assert.Equal(8, r.Multiple);
            Assert.Equal(8.0 * Syn, r.CadenceSeconds);

            r = ReaimWindowPlanner.ReserveLandingHoldRoom(7.0 * Syn, Syn, false, 6800.0, 1400.0, 0.0, false);
            Assert.False(r.Applied);
            Assert.Equal("beyond-bound", r.Reason);
            Assert.Equal(7.0 * Syn, r.CadenceSeconds);
        }

        // catches: a hold that fits no sane multiple raising the cadence anyway, or the rule
        // failing open on a degenerate input.
        [Fact]
        public void Reserve_BeyondBound_OrDegenerate_KeepsToday()
        {
            ReaimWindowPlanner.CadenceReserve r = ReaimWindowPlanner.ReserveLandingHoldRoom(
                Syn, Syn, false, 600.0, 3600.0, 0.0, false);
            Assert.True(r.Needed);
            Assert.False(r.Applied);
            Assert.Equal("beyond-bound", r.Reason);
            Assert.Equal(Syn, r.CadenceSeconds);

            foreach (double bad in new[] { double.NaN, 0.0, -5.0, double.PositiveInfinity })
            {
                r = ReaimWindowPlanner.ReserveLandingHoldRoom(Syn, Syn, false, 600.0, bad, 0.0, false);
                Assert.False(r.Applied);
                Assert.Equal(Syn, r.CadenceSeconds);
            }
        }
    }
}
