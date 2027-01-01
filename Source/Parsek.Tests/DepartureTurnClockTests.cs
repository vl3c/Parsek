using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step P3 of the departure turn (docs/dev/plans/plan-reaim-departure-restitch.md section 3, todo
    /// REAIM-SOI-EDGE-DEPARTURE-JUMP): the clock. A window whose launch side turns by psiD launches
    /// up to a day early, when the launch planet stands psiD further round, and waits its advance out at
    /// the recorded SOI exit, so everything after the exit keeps its instants. Most cells
    /// inject a turn; the committed units also run on the turns the resolver solves.
    ///
    /// <para>The oracle is <see cref="Oracle"/>: the copies a live instant shows, worked out from the
    /// unit's numbers and the injected turns alone. Every clock reader must agree with it, across windows 0
    /// to 20, with turned and untouched windows side by side, on units with room for the early launch and
    /// on units without (where the early copy is a second ghost).</para>
    /// </summary>
    [Collection("Sequential")]
    public class DepartureTurnClockTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const double Day = 21549.425183;
        private const double Tol = 1e-3;
        private const long Windows = 20;

        public DepartureTurnClockTests() => Reset();

        public void Dispose()
        {
            Reset();
            GroundLaunch.OffForTesting = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            GroundLaunch.OffForTesting = true; // the wait before the edge, which a start whose hour cannot turn it keeps
            OrbitDepartureTurn.SwitchOffForTesting = false;
            MissionLoopUnitBuilder.KeepsWholeDaysForTesting = KeptFirstLeg.OffForTesting = false;
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            r.ResetForTesting();
            r.BuilderOverrideForTesting = null;
            r.ArrivalTurnOverrideForTesting = null;
            r.DepartureTurnOverrideForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        // ------------------------------------------------------------------ the turns

        private static readonly Dictionary<string, Func<long, double>> Turns = new Dictionary<string, Func<long, double>>
        {
            ["every-window"] = n => 23.0 + 47.0 * n % 330.0,
            // 0 next to a turn on both sides: declined-then-turned (0 to 1) and turned-then-declined (1 to 2).
            ["odd-turned"] = n => n % 2 == 1 ? 200.0 + n : 0.0,
            ["even-turned"] = n => n % 2 == 0 ? 90.0 - 11.0 * n : 0.0,
            ["runs-of-three"] = n => n / 3 % 2 == 1 ? -75.0 : 0.0,
            ["negative"] = n => -160.0 + 5.0 * n,
        };

        // ------------------------------------------------------------------ the synthetic units

        // Span [1000, 1000 + 40 days], SOI exit 6 days in. Snapped: anchor and cadence are whole days past
        // the span start, as PadAlignLaunch leaves them, so an unturned advance is 0. Held: neither is.
        // Roomy: over a day of idle tail, so an early launch takes over the one output. Tight: 0.1 day, so
        // nearly every early launch is a second ghost beside the copy still under way. Short: the exit comes
        // so soon after the launch that the early copy flies through its own wait before the nominal start,
        // while the clock still counts the copy before it; the wait stands well short of the exit, so one
        // read for the wrong copy shows.
        private const double SpanStart = 1000.0, SpanSeconds = 40.0 * Day;
        private const double LongExit = 6.0 * Day, ShortExit = 0.2 * Day, ShortLead = 0.05 * Day;

        private static readonly Lazy<OrbitArrivalTurnFixtureTests.LoadedUnit> Eeloo =
            new Lazy<OrbitArrivalTurnFixtureTests.LoadedUnit>(
                () => OrbitArrivalTurnFixtureTests.BuildUnit("eeloo-orbit-recorded"));

        private static GhostPlaybackLogic.LoopUnit Synthetic(string shape, Func<long, double> psi)
        {
            bool snapped = shape.StartsWith("snapped", StringComparison.Ordinal);
            bool tight = shape.Contains("tight"), brief = shape.EndsWith("short", StringComparison.Ordinal);
            double exit = SpanStart + (brief ? ShortExit : LongExit);
            double cadence = SpanSeconds + (tight ? 0.1 : 5.0) * Day;
            double anchor = SpanStart + 100.0 * Day;
            if (snapped)
                cadence = tight ? 41.0 * Day : 45.0 * Day;
            else
                anchor += 0.37 * Day;
            double spanEnd = SpanStart + (snapped && tight ? 40.9 * Day : SpanSeconds);
            var source = psi == null ? null : new GhostPlaybackLogic.ArrivalTurnSource(
                "xfer", null, new ReaimMemberKey("xfer", true, 1UL), null,
                launchTurnDegreesForWindow: psi, unturnedLaunchIsAligned: snapped);
            OrbitArrivalTurnFixtureTests.LoadedUnit eeloo = Eeloo.Value; // only its plan, so the unit reads as re-aimed
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, SpanStart, spanEnd, cadence, anchor, cadence, null, null, eeloo.Plan, eeloo.Schedule,
                launchBodyRotationPeriodSeconds: Day, launchHoldEngaged: true,
                recordedSoiExitUT: exit - (brief ? ShortLead : OrbitDepartureTurn.LaunchHoldLeadSeconds),
                arrivalTurnSource: source);
        }

        public static IEnumerable<object[]> Shapes()
        {
            foreach (string shape in new[] { "held-roomy", "held-tight", "snapped-roomy", "snapped-tight",
                "held-roomy-short", "held-tight-short", "snapped-roomy-short", "snapped-tight-short" })
                foreach (string turns in Turns.Keys)
                    yield return new object[] { shape, turns };
        }

        // ------------------------------------------------------------------ the oracle

        private static double Mod(double v, double m) => (v % m + m) % m;

        private struct Copy
        {
            internal long Cycle;
            internal double LoopUT;
            internal bool Parked; // past the recorded end, waiting for the next launch
            public override string ToString()
                => Cycle.ToString(IC) + "@" + LoopUT.ToString("R", IC) + (Parked ? " parked" : "");
        }

        private sealed class Oracle
        {
            private readonly GhostPlaybackLogic.LoopUnit u;
            private readonly Func<long, double> psi;
            private readonly bool snapped;
            private readonly double day;

            internal Oracle(GhostPlaybackLogic.LoopUnit unit, Func<long, double> turns, bool snapped)
            {
                u = unit;
                psi = turns;
                this.snapped = snapped;
                day = unit.LaunchBodyRotationPeriodSeconds;
            }

            internal double Span => u.SpanEndUT - u.SpanStartUT;
            internal double Nominal(long n) => u.PhaseAnchorUT + n * u.CadenceSeconds;

            internal double Advance(long n)
            {
                double raw = snapped ? 0.0 : Mod(Nominal(n) - u.SpanStartUT, day);
                double turn = psi(n);
                return turn == 0.0 ? raw : Mod(raw - turn / 360.0 * day, day);
            }

            internal double Launch(long n) => Nominal(n) - Advance(n);

            internal Copy At(long n, double ut)
            {
                double t = ut - Launch(n), wait = Advance(n);
                // Every copy, turned or not, waits on the planet's side of the edge, so it crosses when the
                // wait is over.
                double stand = u.RecordedSoiExitUT - u.SpanStartUT;
                double phase = t <= stand ? t : t <= stand + wait ? stand : t - wait;
                return new Copy
                {
                    Cycle = n,
                    LoopUT = u.SpanStartUT + Math.Min(phase, Span),
                    Parked = phase >= Span,
                };
            }

            // The newest copy that has launched, and the one before it while that one is still under way.
            internal List<Copy> Copies(double ut)
            {
                long n = -1;
                while (Launch(n + 1) <= ut)
                    n++;
                var list = new List<Copy>();
                if (n < 0)
                    return list;
                bool secondGhost = n > 0 && ut < Nominal(n) && Advance(n) > u.CadenceSeconds - Span;
                if (secondGhost)
                    list.Add(At(n - 1, ut)); // the primary stays on the flight under way until the nominal start
                list.Add(At(n, ut));
                return list;
            }
        }

        // ------------------------------------------------------------------ the readers

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        // What a reader says it shows: cycle -1 when the reader does not name it.
        private delegate List<Copy> Reader(GhostPlaybackLogic.LoopUnit u, double ut);

        private static List<Copy> List(params Copy?[] copies) => copies.Where(c => c.HasValue).Select(c => c.Value).ToList();

        private static Copy C(long cycle, double loopUT, bool parked = false)
            => new Copy { Cycle = cycle, LoopUT = loopUT, Parked = parked };

        // Readers that see both copies of a borrow window.
        private static readonly Dictionary<string, Reader> SceneReaders = new Dictionary<string, Reader>
        {
            ["render manifest"] = (u, ut) =>
            {
                var f = Parsek.MapRender.RenderCompositionRecorder.ComputeUnitClockFrame(in u, ut);
                return List(
                    f.Resolved ? C(f.CycleIndex, f.LoopUT, f.IsInInterCycleTail) : (Copy?)null,
                    f.HasSecondary ? C(f.SecondaryCycleIndex, f.SecondaryLoopUT) : (Copy?)null);
            },
            // The primary decision the flight engine and the Space Center both draw from, and the flight
            // engine's own second ghost.
            ["flight and Space Center ghosts"] = (u, ut) =>
            {
                var d = GhostPlaybackLogic.DecideUnitMemberRender(
                    ut, u.PhaseAnchorUT, u.SpanStartUT, u.SpanEndUT, u.CadenceSeconds, u.SpanStartUT, u.SpanEndUT,
                    out double loopUT, out long cycle, out bool tail, u.RelaunchSchedule, u.LoiterCuts,
                    u.ArrivalHoldSeconds, u.ArrivalHoldAtUT, u.ArrivalAlignPeriodSeconds,
                    u.LaunchBodyRotationPeriodSeconds, u.LaunchHoldEngaged, u.RecordedSoiExitUT,
                    u.ArrivalJointSecondaryPeriodSeconds, u.ArrivalJointSecondaryToleranceSeconds,
                    u.ArrivalJointMaxWholeHoldPeriods, u.ArrivalTurnSource);
                var s = GhostPlaybackEngine.DecideUnitMemberBoundarySecondary(
                    u, ut, u.SpanStartUT, u.SpanEndUT, false,
                    out double secondUT, out long secondCycle);
                return List(
                    d != GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved ? C(cycle, loopUT, tail) : (Copy?)null,
                    s == GhostPlaybackLogic.BoundaryOverlapSecondaryDecision.Render ? C(secondCycle, secondUT) : (Copy?)null);
            },
            ["map and Tracking Station"] = (u, ut) =>
            {
                double sample = GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                    0, u.SpanStartUT, u.SpanEndUT, ut, SetOf(u), out bool hidden,
                    out bool second, out double secondUT, out long secondCycle);
                return List(hidden ? (Copy?)null : C(-1, sample), second ? C(secondCycle, secondUT) : (Copy?)null);
            },
        };

        // Readers of the primary copy only.
        private static readonly Dictionary<string, Reader> PrimaryReaders = new Dictionary<string, Reader>
        {
            ["span clock"] = (u, ut) =>
                List(GhostPlaybackLogic.TryComputeUnitLoopUT(u, ut, out double l, out long c) ? C(c, l) : (Copy?)null),
            ["flight watch"] = (u, ut) =>
            {
                var engine = new GhostPlaybackEngine(positioner: null);
                engine.SetLoopUnits(SetOf(u));
                return List(engine.TryResolveUnitMemberPlaybackUT(0, ut, u.SpanStartUT, u.SpanEndUT, out double l, out bool b)
                    ? C(-1, l, b) : (Copy?)null);
            },
            ["route clock"] = (u, ut) =>
                List(RouteLoopClock.TryGetRouteLoopState(u, ut, out double l, out long c, out bool tail) ? C(c, l, tail) : (Copy?)null),
        };

        private static void AssertSame(string tag, IList<Copy> expected, IList<Copy> actual, bool parkedIsHidden)
        {
            if (parkedIsHidden && expected.Count > 0 && expected[0].Parked)
                expected = expected.Skip(1).ToList();
            string text = tag + "\n expected " + string.Join(" | ", expected) + "\n actual   " + string.Join(" | ", actual);
            Assert.True(expected.Count == actual.Count, text);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(actual[i].Cycle == -1 || actual[i].Cycle == expected[i].Cycle, text);
                Assert.True(Math.Abs(actual[i].LoopUT - expected[i].LoopUT) < Tol, text);
            }
        }

        // Instants round each copy: just before and after its launch, through the climb, either side of the
        // nominal start, of the wait before the SOI exit and of the recorded end.
        private static IEnumerable<double> Instants(Oracle o, GhostPlaybackLogic.LoopUnit u, long n)
        {
            double launch = o.Launch(n), nominal = o.Nominal(n), wait = o.Advance(n);
            double stand = launch + u.RecordedSoiExitUT - u.SpanStartUT;
            foreach (double d in new[] { -5.0, -0.5, 0.5, 5.0, 600.0, 0.5 * wait, wait - 1.0, wait + 1.0 })
                yield return launch + d;
            foreach (double d in new[] { -1.0, 0.5, 0.5 * wait, wait - 0.5, wait + 1.0, wait + 50000.0 })
                yield return stand + d;
            yield return nominal + o.Span - 1.0;
            yield return nominal + o.Span + 1.0;
        }

        // Every launch-instant reader against the oracle, for windows 0 to 20.
        private static int CheckEveryReader(string tag, GhostPlaybackLogic.LoopUnit unit, Oracle o)
        {
            int second = 0;
            for (long n = 0; n <= Windows; n++)
            {
                foreach (double ut in Instants(o, unit, n))
                {
                    if (Math.Abs(ut - o.Nominal(n)) < 0.1)
                        continue; // the clock's one-frame wrap rule at an unturned start, pinned elsewhere
                    string at = tag + " window " + n.ToString(IC) + " ut=launch" + (ut - o.Launch(n)).ToString("+0.###;-0.###", IC);
                    List<Copy> copies = o.Copies(ut);
                    if (copies.Count > 1)
                        second++;
                    foreach (var r in SceneReaders)
                        AssertSame(at + ": " + r.Key, copies, r.Value(unit, ut), r.Key.StartsWith("map", StringComparison.Ordinal));
                    foreach (var r in PrimaryReaders)
                        AssertSame(at + ": " + r.Key, copies.Take(1).ToList(), r.Value(unit, ut), false);

                    // The window a reader draws the copies from.
                    Assert.True(GhostPlaybackLogic.ResolveReaimWindow(unit, ut) == (copies.Count > 0 ? copies[0].Cycle : -1), at);
                    // The Missions countdown names the next launch the ghost makes.
                    long next = 0;
                    while (o.Launch(next) < ut)
                        next++;
                    double named = MissionsWindowUI.ComputeNextRelaunchUT(unit, ut);
                    Assert.True(Math.Abs(named - o.Launch(next)) < Tol,
                        at + ": Missions countdown names " + named.ToString("R", IC) + ", the ghost launches at " + o.Launch(next).ToString("R", IC));
                }
                // The end of the recorded flight does not move with the turn.
                Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, n, out double end));
                Assert.Equal(o.Nominal(n) + o.Span, end, 3);
            }
            Assert.Equal(o.Launch(0), GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit), 3);
            Assert.Equal(o.Launch(0) + 1.0 > unit.PhaseAnchorUT, GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit) > unit.PhaseAnchorUT - 1.0);
            return second;
        }

        // catches: a reader left on another launch instant (traps 2 and 5: an untouched window next to a
        // turned one, whose early launch the clock used to skip while the countdown named it).
        [Theory]
        [MemberData(nameof(Shapes))]
        public void EveryReader_GivesTheSameLaunch_Windows0To20(string shape, string turns)
        {
            GhostPlaybackLogic.LoopUnit unit = Synthetic(shape, Turns[turns]);
            var o = new Oracle(unit, Turns[turns], shape.StartsWith("snapped", StringComparison.Ordinal));
            int second = CheckEveryReader(shape + " " + turns, unit, o);
            if (shape.Contains("tight"))
                Assert.True(second > 0, "no second ghost: the tight unit proves nothing about the early copy");
            else
                Assert.Equal(0, second);
        }

        // catches: the oracle passing a clock that ignores the launch turn.
        [Fact]
        public void TheOracle_RedsAClockWithoutTheTurn()
        {
            GhostPlaybackLogic.LoopUnit plain = Synthetic("held-roomy", null);
            var o = new Oracle(plain, Turns["every-window"], false);
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => CheckEveryReader("plain", plain, o));
        }

        // catches: a launch turn leaking into the arrival hold (an orbit arrival waits for no turn) or an
        // arrival turn into the launch.
        [Fact]
        public void TheTwoAnswers_AreIndependent()
        {
            var key = new ReaimMemberKey("xfer", true, 1UL);
            var launchOnly = new GhostPlaybackLogic.ArrivalTurnSource("xfer", null, key, null,
                launchTurnDegreesForWindow: n => 90.0);
            var arrivalOnly = new GhostPlaybackLogic.ArrivalTurnSource("xfer", null, key, n => 90.0);
            Assert.Equal(0.0, launchOnly.TurnDegrees(3));
            Assert.Equal(90.0, launchOnly.LaunchTurnDegrees(3));
            Assert.Equal(123.25, GhostPlaybackLogic.ApplyArrivalTurnToHold(123.25, launchOnly, 3, 700.0));
            Assert.Equal(0.0, arrivalOnly.LaunchTurnDegrees(3));
            double plain = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(777.5, 3.25, 5, 123456.75, Day);
            Assert.Equal(plain, GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(777.5, 3.25, 5, 123456.75, Day, arrivalOnly));
            Assert.NotEqual(plain, GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(777.5, 3.25, 5, 123456.75, Day, launchOnly));
            foreach (var none in new Func<long, double>[]
                { null, n => 0.0, n => double.NaN, n => double.PositiveInfinity, n => throw new InvalidOperationException() })
            {
                var s = new GhostPlaybackLogic.ArrivalTurnSource("xfer", null, key, null, launchTurnDegreesForWindow: none);
                Assert.Equal(plain, GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(777.5, 3.25, 5, 123456.75, Day, s));
            }
            Assert.Equal(0.0, launchOnly.LaunchTurnDegrees(-1));
        }

        // catches: a route that delivers at another instant, stalls or delivers a run twice because its ship
        // now leaves earlier inside the same cadence.
        [Theory]
        [MemberData(nameof(Shapes))]
        public void ARoutesDeliveries_KeepTheirInstantsAndCursors(string shape, string turns)
        {
            GhostPlaybackLogic.LoopUnit turned = Synthetic(shape, Turns[turns]);
            double dock = turned.RecordedSoiExitUT + 20.0 * Day;
            double Instant(long n) => turned.PhaseAnchorUT + n * turned.CadenceSeconds + dock - SpanStart;
            long cursor = -1;
            var fired = new List<long>();
            for (double ut = turned.PhaseAnchorUT - 2.0 * Day; ut < Instant(Windows) + 10.0; ut += 0.31 * Day)
            {
                if (!RouteLoopClock.TryGetRouteLoopState(turned, ut, out double loopUT, out long cycle, out _))
                    continue;
                if (!RouteLoopClock.IsDockCrossing(turned, loopUT, cycle, dock, cursor, out long docked))
                    continue;
                Assert.True(ut >= Instant(docked) - Tol && ut < Instant(docked) + 0.31 * Day,
                    "run " + docked.ToString(IC) + " fired at " + ut.ToString("R", IC));
                fired.Add(docked);
                cursor = docked;
            }
            Assert.Equal(Enumerable.Range(0, (int)Windows).Select(i => (long)i), fired.Take((int)Windows));
            for (long n = 0; n <= Windows; n++)
            {
                Assert.True(RouteLoopClock.TryGetDockInstant(turned, dock, n, Instant(n) - Day, Instant(n) + Day,
                    out double at, out _, out _));
                Assert.InRange(at, Instant(n) - 2.0 * Tol, Instant(n) + 2.0 * Tol);
                Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(turned, Instant(n) - 500.0, dock, n - 1, out double seconds));
                Assert.InRange(seconds, 500.0 - 2.0 * Tol, 500.0 + 2.0 * Tol);
            }
        }

        // ------------------------------------------------------------------ the first copy (trap 4)

        // catches: a full turn under an early launch the first real flight's end cut short.
        [Fact]
        public void TheFirstCopy_KeepsTodaysDeparture_WithUnderADayBeforeIt()
        {
            Assert.True(OrbitDepartureTurn.FirstCopyHasRoom(1000.0 + Day, 1000.0, Day));
            Assert.True(OrbitDepartureTurn.FirstCopyHasRoom(1000.0 + Day, 1000.0, -Day)); // a retrograde planet
            Assert.False(OrbitDepartureTurn.FirstCopyHasRoom(999.0 + Day, 1000.0, Day));
            Assert.False(OrbitDepartureTurn.FirstCopyHasRoom(500.0, 1000.0, Day));
            Assert.False(OrbitDepartureTurn.FirstCopyHasRoom(double.NaN, 1000.0, Day));

            var plan = new ReaimMissionPlan { DepartureTurnEligible = true };
            Assert.Null(OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, 0));
            plan.DepartureTurnNoRoomBeforeFirst = true;
            Assert.Equal(OrbitDepartureTurn.ReasonNoRoomBeforeFirst, OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, 0));
            Assert.Null(OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, 1));
            plan.DepartureTurnEligible = false;
            plan.DepartureTurnDecline = "launch-moon";
            Assert.Equal("launch-moon", OrbitDepartureTurn.DeclineWindowBeforeSolve(plan, 1));

            var sched = new ReaimWindowPlanner.ReaimWindowSchedule { Valid = true };
            var room = new ReaimMissionPlan { DepartureTurnEligible = true };
            ulong with = ReaimWindowDigest.Compute(null, room, sched);
            room.DepartureTurnNoRoomBeforeFirst = true;
            Assert.NotEqual(with, ReaimWindowDigest.Compute(null, room, sched));

            // Unshortened: with a day of room the first copy's advance is the turned one, whole.
            foreach (string turns in Turns.Keys)
            {
                GhostPlaybackLogic.LoopUnit unit = Synthetic("snapped-roomy", Turns[turns]);
                double room0 = unit.PhaseAnchorUT - unit.SpanEndUT;
                Assert.True(room0 >= Day);
            }
        }

        // The Space Center's early copy (ParsekKSC.UpdateEarlyLaunchCopyKsc decides with these two): up from the
        // next launch's lift-off to the cycle boundary, from the pad on, one cycle throughout, then handed to
        // the ordinary slot at the same recorded instant. A row that starts later joins at its own start, a
        // unit with room between copies never needs one, and a ghost of another cycle makes way.
        [Theory]
        [InlineData("held-tight", 0.0)]
        [InlineData("snapped-tight", 0.0)]
        [InlineData("held-tight", 160.0)]
        public void TheSpaceCentersEarlyCopy_IsUpFromLiftOffToTheHandOver(string shape, double rowStartsAfter)
        {
            GhostPlaybackLogic.LoopUnit unit = Synthetic(shape, Turns["every-window"]);
            double rowStart = unit.SpanStartUT + rowStartsAfter, rowEnd = unit.SpanEndUT;
            var rec = new Recording { RecordingId = "row", VesselName = "Row" };
            rec.Points.Add(new TrajectoryPoint { ut = rowStart, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = rowEnd, bodyName = "Kerbin" });
            bool Up(in GhostPlaybackLogic.LoopUnit u, double ut, out double loopUT, out long cycle)
                => ParsekKSC.TryGetEarlyLaunchCopyClock(0, rec, ut, u, rowStart, rowEnd, out loopUT, out cycle);
            int copies = 0;
            for (long w = 1; w < Windows; w++)
            {
                double boundary = unit.PhaseAnchorUT + w * unit.CadenceSeconds;
                double advance = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(unit.PhaseAnchorUT, unit.SpanStartUT, w,
                    unit.CadenceSeconds, unit.LaunchBodyRotationPeriodSeconds, unit.ArrivalTurnSource);
                double launch = boundary - advance, first = launch + rowStartsAfter;
                double handOver = boundary, previousEnds = boundary - unit.CadenceSeconds + (unit.SpanEndUT - unit.SpanStartUT);
                if (previousEnds - first < 100.0)
                    continue;
                copies++;
                Assert.False(Up(unit, first - 1.0, out _, out _));
                for (int k = 0; k <= 20; k++)
                {
                    double at = first + 0.5 + (handOver - first - 1.0) * k / 20.0;
                    Assert.True(Up(unit, at, out double loopUT, out long cycle), "w" + w + " not up " + (at - launch) + " s after lift-off");
                    Assert.Equal(w, cycle);
                    Assert.Equal(unit.SpanStartUT + (at - launch), loopUT, 3);
                }
                Assert.False(Up(unit, handOver + 0.5, out _, out _));
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, handOver + 0.5, out double ordinary, out long ordinaryCycle));
                Assert.Equal(w, ordinaryCycle);
                Assert.Equal(unit.SpanStartUT + (handOver + 0.5 - launch), ordinary, 3);
            }
            Assert.True(copies > 5, "copies " + copies);

            GhostPlaybackLogic.LoopUnit roomy = Synthetic("snapped-roomy", Turns["every-window"]);
            for (double at = roomy.PhaseAnchorUT; at < roomy.PhaseAnchorUT + 3.0 * roomy.CadenceSeconds; at += 0.05 * Day)
                Assert.False(Up(roomy, at, out _, out _));

            var copy = new GhostPlaybackState { isBoundaryOverlapSecondary = true, loopCycleIndex = 1 };
            Assert.True(ParsekKSC.IsEarlyLaunchCopyOf(copy, 1));
            Assert.False(ParsekKSC.IsEarlyLaunchCopyOf(copy, 2));
            copy.isBoundaryOverlapSecondary = false;
            Assert.False(ParsekKSC.IsEarlyLaunchCopyOf(copy, 1));
            Assert.False(ParsekKSC.IsEarlyLaunchCopyOf(null, 1));
        }

        // Trap 3, why OrbitDepartureTurn declines a fall past the span: switching the hold on ends a unit's
        // uniform cycles, and with them the separate falling copy each launch leaves.
        [Fact]
        public void TheHold_EndsTheSeparateFallingCopies_SoAFallPastTheSpanDeclines()
        {
            GhostPlaybackLogic.LoopUnit u = Synthetic("snapped-roomy", null);
            double fallEnd = u.SpanEndUT + 100.0;
            GhostPlaybackLogic.LoopUnit WithHold(bool hold) => new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, u.SpanStartUT, u.SpanEndUT, u.CadenceSeconds, u.PhaseAnchorUT,
                u.CadenceSeconds, null, null, u.ReaimPlan, u.ReaimSchedule,
                launchBodyRotationPeriodSeconds: Day, launchHoldEngaged: hold, recordedSoiExitUT: u.RecordedSoiExitUT,
                renderSpanEndUT: fallEnd);
            Assert.True(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(WithHold(false), fallEnd));
            Assert.False(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(WithHold(true), fallEnd));
        }

        // ------------------------------------------------------------------ the committed units

        private sealed class Built
        {
            internal string Name;
            internal GhostPlaybackLogic.LoopUnit Unit;
            internal List<Recording> Committed;
        }

        // Every loop unit the committed fixtures build, or only the re-aimed ones; the dropped stages
        // linked as the game's optimizer pass links them.
        // Without `prepare` the units keep whole-day windows, as one with no room for the true ones does, and
        // no kept first leg, which only a unit that turns has: what a turn costs such a clock is measured
        // against the same unit with the turns off.
        private static IEnumerable<Built> CommittedUnits(string fixture, bool reaimedOnly, Action<List<Recording>> mutate = null,
            Action<Mission, RecordingTree> prepare = null, bool earlier = false)
        {
            MissionLoopUnitBuilder.KeepsWholeDaysForTesting = KeptFirstLeg.OffForTesting = prepare == null;
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            mutate?.Invoke(committed);
            foreach (RecordingTree tree in trees)
            {
                var mission = new Mission("m-" + tree.Id, tree.Id, fixture)
                { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
                prepare?.Invoke(mission, tree);
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
                GhostPlaybackLogic.LoopUnit unit;
                if (!(earlier
                        ? MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                            mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)
                        : MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                            mission, trees, committed, 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit)))
                    continue;
                if (unit.IsReaim || !reaimedOnly)
                    yield return new Built { Name = fixture + " " + tree.Id.Substring(0, 8), Unit = unit, Committed = committed };
            }
        }

        private static void FakeWindows(Func<long, double> departureTurn)
        {
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            r.ResetForTesting();
            r.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan plan,
                    ReaimWindowPlanner.ReaimWindowSchedule schedule, long window, out double shift) =>
                {
                    shift = 0.0;
                    return new List<OrbitSegment> { new OrbitSegment { bodyName = "Sun" } };
                };
            r.ArrivalTurnOverrideForTesting = (id, w) => 31.0 * (w + 1);
            r.DepartureTurnOverrideForTesting = (id, w) => departureTurn(w);
        }

        // Every clock reading of a unit round window k, as bits.
        private static IEnumerable<double> Readings(Built b)
        {
            GhostPlaybackLogic.LoopUnit u = b.Unit;
            GhostPlaybackLogic.LoopUnitSet set = SetOf(u);
            yield return GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(u);
            for (long k = -1; k <= Windows; k++)
            {
                GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(u, Math.Max(0, k), out double end);
                yield return end;
                IEnumerable<double> instants = new[] { 0.0, 0.13, 0.37, 0.61, 0.89, 0.99, 0.9999 }
                    .Select(frac => u.PhaseAnchorUT + (k + frac) * Math.Max(1.0, u.CadenceSeconds));
                // Round the departure, where a unit that launches early waits.
                if (u.IsReaim)
                    instants = instants.Concat(new[] { -9000.0, -150.0, -61.0, -30.0, -0.5, 0.5, 90.0 }.Select(d => u.PhaseAnchorUT
                        + k * u.CadenceSeconds + GhostPlaybackLogic.CompressSpanUT(u.ReaimPlan.Value.RecordedSoiExitUT, u.LoiterCuts) - u.SpanStartUT + d));
                foreach (double ut in instants)
                {
                    foreach (Reader r in new[]
                    {
                        SceneReaders["render manifest"], PrimaryReaders["span clock"], PrimaryReaders["route clock"],
                    })
                    {
                        List<Copy> copies = r(u, ut);
                        yield return copies.Count;
                        foreach (Copy c in copies)
                        {
                            yield return c.Cycle;
                            yield return c.LoopUT;
                            yield return c.Parked ? 1.0 : 0.0;
                        }
                    }
                    yield return MissionsWindowUI.ComputeNextRelaunchUT(u, ut);
                    yield return u.IsReaim ? GhostPlaybackLogic.ResolveReaimWindow(u, ut) : -1;
                    foreach (int i in u.MemberIndices)
                    {
                        if (i < 0 || i >= b.Committed.Count)
                            continue;
                        yield return GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                            i, b.Committed[i].StartUT, b.Committed[i].EndUT, ut, set, out bool hidden,
                            out bool second, out double secondUT, out long secondCycle);
                        yield return hidden ? 1.0 : 0.0;
                        yield return second ? secondUT : 0.0;
                        yield return second ? secondCycle : 0.0;
                    }
                }
            }
        }

        // Readings of a unit with the switch off and on: bit for bit the same, but for a unit that waits short of
        // the exit, whose copies stand up to that lead earlier in the recording while they wait and in the last
        // minute before the exit. Returns how many moved.
        private static int AssertSameButTheWait(Built off, double[] was, Built on)
        {
            double[] now = Readings(on).ToArray();
            Assert.True(was.Length == now.Length, on.Name + ": another number of copies");
            double wait = on.Unit.RecordedSoiExitUT, lead = off.Unit.LaunchHoldEngaged ? off.Unit.RecordedSoiExitUT - wait : 0.0;
            int moved = 0;
            for (int i = 0; i < was.Length; i++)
            {
                if (was[i].Equals(now[i]))
                    continue;
                moved++;
                Assert.True(now[i] >= wait - Tol && was[i] <= wait + lead + Tol && was[i] > now[i] && was[i] - now[i] <= lead + Tol,
                    on.Name + ": a clock reading moved from " + was[i].ToString("R", IC) + " to " + now[i].ToString("R", IC));
            }
            return moved;
        }

        /// <summary>
        /// Trap 2 over the committed saves. With the switch on and no window turned, every clock reading of
        /// every looped unit is bit for bit the one with the switch off, though the pad-snapped units now carry
        /// the launch hold; a unit that launched early already differs only while it waits. Nothing else of a
        /// unit moves, so no hold-room check read that hold (each unit's cadence, anchor, cuts and arrival hold
        /// are the same bits). With the switch off, no unit has either.
        /// </summary>
        [Fact]
        public void SwitchedOnWithNoTurn_EveryCommittedUnit_IsBitIdentical_ButWhereItWaits()
        {
            int units = 0, snapped = 0, held = 0, uniform = 0;
            var unturned = new List<string>();
            var inPlace = new List<string>();
            double worstRemainder = 0.0;
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                FakeWindows(w => 0.0);
                OrbitDepartureTurn.SwitchOffForTesting = true;
                List<Built> off = CommittedUnits(fx, false).ToList();
                List<double[]> offReadings = off.Select(b => Readings(b).ToArray()).ToList();
                foreach (Built b in off)
                    Assert.True(b.Unit.ArrivalTurnSource == null
                        || ReaimPlaybackResolver.ShouldSolveLandingTurn(b.Unit.ReaimPlan.Value), b.Name);
                OrbitDepartureTurn.SwitchOffForTesting = false;
                List<Built> on = CommittedUnits(fx, false).ToList();
                Assert.Equal(off.Count, on.Count);
                for (int i = 0; i < off.Count; i++)
                {
                    GhostPlaybackLogic.LoopUnit a = off[i].Unit, c = on[i].Unit;
                    units++;
                    int moved = AssertSameButTheWait(off[i], offReadings[i], on[i]);
                    if (a.LaunchHoldEngaged)
                        Assert.True(moved > 0, on[i].Name + ": waits where it did");
                    else
                        Assert.Equal(0, moved);
                    Assert.Equal(new[] { a.CadenceSeconds, a.PhaseAnchorUT, a.SpanStartUT, a.SpanEndUT, a.ArrivalHoldSeconds, a.ArrivalHoldAtUT, a.ArrivalAlignPeriodSeconds },
                        new[] { c.CadenceSeconds, c.PhaseAnchorUT, c.SpanStartUT, c.SpanEndUT, c.ArrivalHoldSeconds, c.ArrivalHoldAtUT, c.ArrivalAlignPeriodSeconds });
                    Assert.Equal(a.HasDescentTrigger, c.HasDescentTrigger);
                    bool eligible = c.IsReaim && c.ReaimPlan.Value.DepartureTurnEligible;
                    if (!eligible)
                    {
                        Assert.Equal(a.LaunchHoldEngaged, c.LaunchHoldEngaged);
                        if (c.LaunchHoldEngaged)
                        {
                            Assert.Equal(c.ReaimPlan.Value.RecordedSoiExitUT - OrbitDepartureTurn.LaunchHoldLeadSeconds, c.RecordedSoiExitUT);
                            unturned.Add(on[i].Name.Split(' ')[0]);
                        }
                        continue;
                    }
                    if (c.ReaimPlan.Value.DepartureTurnInPlace)
                    {
                        // It starts in orbit: its parking orbit turns where it stands, no launch moves, nothing waits.
                        Assert.False(a.LaunchHoldEngaged || c.LaunchHoldEngaged, on[i].Name);
                        inPlace.Add(on[i].Name.Split(' ')[0]);
                        continue;
                    }
                    Assert.True(c.LaunchHoldEngaged && c.ArrivalTurnSource != null, on[i].Name);
                    Assert.Equal(!a.LaunchHoldEngaged, c.ArrivalTurnSource.UnturnedLaunchIsAligned);
                    Assert.Equal(c.ReaimPlan.Value.DepartureTurnHoldUT, c.RecordedSoiExitUT);
                    if (a.LaunchHoldEngaged)
                    {
                        held++;
                        continue;
                    }
                    snapped++;
                    if (GhostPlaybackLogic.UnitHasUniformCycles(a))
                        uniform++;
                    // Trap 3: no unit that takes the hold draws a separate copy of a fall per launch today.
                    foreach (int m in c.MemberIndices)
                        Assert.False(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(
                            a, a.MemberEndUT(m, off[i].Committed[m].EndUT)), on[i].Name);
                    for (long n = 0; n <= Windows; n++)
                    {
                        Assert.Equal(0.0, GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(
                            c.PhaseAnchorUT, c.SpanStartUT, n, c.CadenceSeconds, c.LaunchBodyRotationPeriodSeconds, c.ArrivalTurnSource));
                        // What the formula says without the snapped rule: a whole number of days, read off
                        // either side of the day's end.
                        double formula = GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(
                            c.PhaseAnchorUT, c.SpanStartUT, n, c.CadenceSeconds, c.LaunchBodyRotationPeriodSeconds);
                        Assert.True(Math.Min(formula, Day - formula) < 0.01, on[i].Name + " is not pad-snapped: " + formula.ToString("R", IC));
                        worstRemainder = Math.Max(worstRemainder, formula);
                    }
                }
            }
            // The count moves with the committed fixture saves; the property above holds for each.
            // 137 since the three flights that start at a moon (minmus-duna, minmus-kpark-duna, mun-duna), a
            // unit each, none of which may turn: the pad-snapped and the held units are as they were.
            // 138 since career-earned-ksc-jeb-home (one pad flight).
            // 139 since minmus-ground-duna-recorded (a launch from a moon, which does not turn either).
            // 140 since the derived fixture depot-route-ground-stop-derived (its two trees, a unit each, neither may turn).
            // 144 since the four recorded station round trips (origin re-dock, station-flown re-dock, stay, trio), a unit each.
            // 147 since duna-aerocapture-recorded and duna-long-park-landing-recorded (both pad-snapped, both turn).
            // 151 since duna-two-stations-recorded (pad-snapped, turns) and minmus-dock-ship-recorded (a moon of its own planet: neither).
            // 152 since minmus-first-station (that Minmus flight with a station beside the ship).
            // 153 since duna-station-ike-recorded (pad-snapped, turns).
            // 155 since minmus-station-recorded (that flight with its dock) and miner-launch-recorded (a drive): neither.
            // 156 since duna-station-landing-recorded (pad-snapped, turns).
            // 157 since ike-first-station (the flight to Ike with a station beside the ship).
            // 158 since sun-orbit-dres-recorded (it starts round the Sun: no planet to leave, so neither).
            // 159 since duna-slow-trip-recorded (it starts in orbit and is not aimed: neither).
            // 160 since ike-station-recorded (pad-snapped, turns).
            // 161 since jool-fast-trip-recorded (it starts in orbit and turns where it stands: neither).
            // 164 since rover-relay-c-parts-only (three drives and hops at home: neither).
            // 165 since rover-two-flights-unmarked (a rover that stands at home: neither).
            // 167 since dkn-dock-rewound (two ships that start in orbit: neither).
            // 168 since put-back-pod-career (the Kerbal X splashdown flight at home: neither).
            // 171 since depot-route-two-missions (depot-route-recorded with its flight cut in two: neither).
            // 172 since miner-launch-lost-record (the drive of miner-launch-recorded again: neither).
            Assert.Equal("172 units, 19 pad-snapped (uniform 2), 10 held",
                string.Format(IC, "{0} units, {1} pad-snapped (uniform {3}), {2} held", units, snapped, held, uniform));
            Assert.Equal(InPlaceFixture, string.Join(", ", inPlace));
            // The units that launch early and may not turn: DepartureHoldSeamTests flies each.
            Assert.Equal("duna-park-recorded, eve-gilly-recorded, eve-orbit-recorded", string.Join(", ", unturned));
            Assert.True(worstRemainder > Day - 0.01, "no unit reads as nearly a whole day; the rule is untested");
        }

        /// <summary>
        /// The committed units through the resolver's own window answer: with fake turns, and with the turns
        /// the resolver solves on the stock planets ("solved"), each reader launches each window where the
        /// oracle says, the timeline from the SOI exit on is today's, and a unit that may not turn never asks.
        /// </summary>
        [Theory]
        [InlineData("solved")]
        [InlineData("odd-turned")]
        [InlineData("every-window")]
        public void WithTurns_EveryCommittedReaimUnit_LaunchesEarlier_AndArrivesAsToday(string turns)
        {
            bool solved = turns == "solved";
            using (solved ? new StockReaimBodies() : null)
                CheckCommittedUnits(solved ? null : Turns[turns]);
        }

        // The one committed flight that starts in orbit round the planet it leaves and is aimed.
        private const string InPlaceFixture = "jool-fast-trip-recorded";

        private static readonly string[] MoonFixtures =
            { "mun-duna-recorded", "minmus-duna-recorded", "minmus-kpark-duna-recorded", "minmus-ground-duna-recorded" };

        // turns null: the windows are the resolver's own, solved.
        private static void CheckCommittedUnits(Func<long, double> turns)
        {
            var rows = new List<string>();
            int asked = 0, turned = 0, moonTurned = 0;
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                if (turns != null)
                    FakeWindows(turns);
                OrbitDepartureTurn.SwitchOffForTesting = true;
                List<Built> off = CommittedUnits(fx, true).ToList();
                if (turns == null)
                    ReaimPlaybackResolver.Shared.ResetForTesting();
                OrbitDepartureTurn.SwitchOffForTesting = false;
                List<Built> on = CommittedUnits(fx, true).ToList();
                for (int i = 0; i < on.Count; i++)
                {
                    GhostPlaybackLogic.LoopUnit u = on[i].Unit, today = off[i].Unit;
                    if (u.ReaimPlan.Value.MoonTurnEligible)
                    {
                        // Its launch time is its turn (ReaimMoonTurnTests).
                        Assert.Contains(MoonFixtures, m => on[i].Name.StartsWith(m + " ", StringComparison.Ordinal));
                        Assert.False(u.ReaimPlan.Value.DepartureTurnEligible);
                        moonTurned++;
                        continue;
                    }
                    if (!u.ReaimPlan.Value.DepartureTurnEligible || u.ReaimPlan.Value.DepartureTurnInPlace)
                    {
                        AssertSameButTheWait(off[i], Readings(off[i]).ToArray(), on[i]);
                        continue;
                    }
                    Assert.False(u.ReaimPlan.Value.DepartureTurnNoRoomBeforeFirst);
                    Func<long, double> psi = turns ?? SolvedTurns(on[i]);
                    for (long n = 0; turns == null && n <= Windows; n++, asked++)
                        if (psi(n) != 0.0)
                            turned++;
                    var o = new Oracle(u, psi, u.ArrivalTurnSource.UnturnedLaunchIsAligned);
                    int compared = 0;
                    double worst = 0.0, stand = GhostPlaybackLogic.CompressSpanUT(u.RecordedSoiExitUT, u.LoiterCuts),
                        exit = GhostPlaybackLogic.CompressSpanUT(u.ReaimPlan.Value.RecordedSoiExitUT, u.LoiterCuts);
                    for (long n = 0; n <= Windows; n++)
                    {
                        string at = on[i].Name + " window " + n.ToString(IC);
                        double launch = o.Launch(n);
                        if (n > 0 || o.Advance(n) > 0.0)
                            Assert.False(Shows(u, launch - 1.0, n), at + " flies before its launch");
                        foreach (double t in new[] { 1.0, 0.5 * Math.Max(4.0, o.Advance(n)) })
                        {
                            Copy c = Shown(u, launch + t, n, at);
                            // Measured with the skipped parking revolutions taken out, as the clock runs.
                            Assert.True(Math.Abs(GhostPlaybackLogic.CompressSpanUT(c.LoopUT, u.LoiterCuts)
                                - Math.Min(stand, u.SpanStartUT + t)) < 0.01,
                                at + " t=" + t.ToString("R", IC) + " " + c);
                        }
                        Assert.Equal(launch, MissionsWindowUI.ComputeNextRelaunchUT(u, launch - 100.0), 2);
                        // From the exit (with the longest wait behind it) to the end: today's instants.
                        double past = o.Nominal(n) + exit - u.SpanStartUT;
                        double last = o.Nominal(n + 1) - o.Advance(n + 1);
                        for (int f = 0; f <= 40; f++)
                        {
                            double ut = past + 1.0 + (last - past - 2.0) * f / 40.0;
                            // Today's own next early launch may already be up; compare the same copy.
                            if (!Shows(today, ut, n))
                                continue;
                            double d = Math.Abs(Shown(u, ut, n, at).LoopUT - Shown(today, ut, n, at).LoopUT);
                            worst = Math.Max(worst, d);
                            compared++;
                        }
                    }
                    Assert.True(compared > 38 * Windows, on[i].Name + ": only " + compared.ToString(IC) + " instants compared");
                    Assert.True(worst < Tol, on[i].Name + ": past the SOI exit the clock moved " + worst.ToString("R", IC) + " s");
                    rows.Add(on[i].Name);
                }
            }
            Assert.Equal(29, rows.Count);
            Assert.Equal(turns == null ? MoonFixtures.Length : 0, moonTurned); // it needs the stock moons to turn
            if (turns == null)
            {
                Assert.Equal(29 * ((int)Windows + 1), asked);
                Assert.Equal(asked, turned); // with one arc Dres window 18 declines; its fold turns it
            }
        }

        // The turns the resolver answers for the unit's transfer member, solved once per window.
        private static Func<long, double> SolvedTurns(Built b)
        {
            GhostPlaybackLogic.LoopUnit u = b.Unit;
            Recording t = b.Committed[u.TransferMemberIndex];
            ReaimMemberKey key = u.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
            var known = new Dictionary<long, double>();
            return w =>
            {
                if (!known.TryGetValue(w, out double psi))
                {
                    Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(key, t.OrbitSegments,
                        u.ReaimPlan.Value, u.ReaimSchedule.Value, w, out ReaimPlaybackResolver.WindowDecision d), b.Name);
                    known[w] = psi = d.DepartureTurnDeg;
                }
                return psi;
            };
        }

        private static bool Shows(GhostPlaybackLogic.LoopUnit u, double ut, long cycle)
            => SceneReaders["render manifest"](u, ut).Any(c => c.Cycle == cycle);

        private static Copy Shown(GhostPlaybackLogic.LoopUnit u, double ut, long cycle, string at)
        {
            foreach (Copy c in SceneReaders["render manifest"](u, ut))
                if (c.Cycle == cycle)
                    return c;
            throw new Xunit.Sdk.XunitException(at + ": copy not shown at " + ut.ToString("R", IC));
        }

        // The committed Moho flight has the least room of the units that turn; its last orbit runs on here until
        // the first window left would lift the copy off a few hours after the flight ends.
        // catches: a first copy cut short by the end of the first flight, or left unturned for want of room.
        [Fact]
        public void TheBuilder_StartsAtTheNextWindow_WhenTheFirstCopyHasNoRoom()
        {
            FakeWindows(w => 90.0);
            GhostPlaybackLogic.LoopUnit before = CommittedUnits("moho-orbit-recorded", true, null, AsNew).Single().Unit;
            double room = before.PhaseAnchorUT - before.SpanEndUT;
            Assert.InRange(room, 434000.0, 435000.0);
            GhostPlaybackLogic.LoopUnit after = CommittedUnits("moho-orbit-recorded", true, recs =>
            {
                Recording last = recs.OrderBy(x => x.EndUT).Last();
                double end = last.EndUT + room - 10000.0;
                OrbitSegment seg = last.OrbitSegments[last.OrbitSegments.Count - 1];
                seg.endUT = end;
                last.OrbitSegments[last.OrbitSegments.Count - 1] = seg;
                last.ExplicitEndUT = end;
            }, AsNew).Single().Unit;
            double synodic = before.ReaimSchedule.Value.SynodicPeriodSeconds;
            Assert.InRange(after.PhaseAnchorUT - before.PhaseAnchorUT, synodic - Day, synodic + Day);
            Assert.True(GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(after) > after.SpanEndUT + Day);
            foreach (GhostPlaybackLogic.LoopUnit u in new[] { before, after })
            {
                Assert.True(u.ReaimPlan.Value.DepartureTurnEligible);
                Assert.False(u.ReaimPlan.Value.DepartureTurnNoRoomBeforeFirst);
            }
        }

        // catches: the window 0 decline not reaching the clock (it is taken where the window is built, so the
        // drawing and the clock read one answer).
        [Fact]
        public void NoRoomBeforeTheFirstCopy_TheResolverRefusesWindowZeroOnly()
        {
            FakeWindows(w => 90.0);
            var plan = Eeloo.Value.Plan;
            plan.DepartureTurnEligible = true;
            plan.DepartureTurnNoRoomBeforeFirst = true;
            var key = new ReaimMemberKey("xfer", true, 7UL);
            double Turn(long w)
            {
                Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                    key, null, plan, Eeloo.Value.Schedule, w, out ReaimPlaybackResolver.WindowDecision d));
                return d.DepartureTurnDeg;
            }
            Assert.Equal(0.0, Turn(0));
            Assert.Equal(90.0, Turn(1));
            ReaimPlaybackResolver.Shared.ResetForTesting();
            plan.DepartureTurnNoRoomBeforeFirst = false;
            Assert.Equal(90.0, Turn(0));
        }

        // Loops on the true transfer windows (todo REAIM-PAD-ALIGNED-WINDOWS-DRIFT). As a player switches one on.
        private static void AsNew(Mission m, RecordingTree tree) => m.LoopTrueWindowsFromUT = m.LoopAnchorUT = 1.0;

        /// <summary>
        /// Every committed unit whose windows were whole days, switched on anew, with the turns the resolver
        /// solves: window 0 leaves when it does today (to 2 ms), window k exactly k synodic periods after it,
        /// from the pad, under a day early, with the ship beside the planet through the wait. The older loop
        /// leaves k rounding errors further off. No other unit has a clock reading move.
        /// </summary>
        [Fact]
        public void ALoopSwitchedOnAnew_LeavesAtTheTrueWindows_AndNoOtherLoopMoves()
        {
            const long last = 100;
            var rows = new List<string>();
            var aimed = new List<string>();
            int others = 0, inPlace = 0;
            using (new StockReaimBodies())
                foreach (string fx in FixtureCorpus.FixturesWithTrees())
                {
                    List<Built> old = CommittedUnits(fx, false).ToList(), now = CommittedUnits(fx, false, null, AsNew).ToList();
                    Assert.Equal(old.Count, now.Count);
                    for (int i = 0; i < old.Count; i++)
                    {
                        GhostPlaybackLogic.LoopUnit a = old[i].Unit, u = now[i].Unit;
                        if (a.ArrivalTurnSource == null || !a.ArrivalTurnSource.UnturnedLaunchIsAligned)
                        {
                            others++;
                            // Aimed from its burn round the Sun, for a new loop only (ReaimKeptFirstLegTests has its clock).
                            if (u.ReaimPlan?.KeptLeg != null)
                            {
                                aimed.Add(now[i].Name);
                                continue;
                            }
                            // It starts in orbit, so a new loop has no pad to wait for: it leaves at the window itself,
                            // less than a day from the older loop's whole days.
                            if (u.IsReaim && u.ReaimPlan.Value.DepartureTurnInPlace)
                            {
                                Assert.StartsWith(InPlaceFixture + " ", now[i].Name);
                                Assert.InRange(Math.Abs(u.PhaseAnchorUT - a.PhaseAnchorUT), 1.0, Day);
                                inPlace++;
                                continue;
                            }
                            Assert.True(Readings(old[i]).SequenceEqual(Readings(now[i])), now[i].Name);
                            Assert.Equal(a.ReaimSchedule?.SynodicPeriodSeconds, u.ReaimSchedule?.SynodicPeriodSeconds);
                            continue;
                        }
                        ReaimWindowPlanner.ReaimWindowSchedule s = u.ReaimSchedule.Value, was = a.ReaimSchedule.Value;
                        IBodyInfo bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
                        double synodic = TransferWindowMath.SynodicPeriodSeconds(
                            bodies.OrbitPeriod(u.ReaimPlan.Value.LaunchBody), bodies.OrbitPeriod(u.ReaimPlan.Value.TargetBody));
                        Assert.Equal(synodic, u.CadenceSeconds, 6);
                        Assert.Equal(synodic, s.SynodicPeriodSeconds, 6);
                        Assert.Equal(u.CadenceSeconds, u.OverlapCadenceSeconds);
                        Assert.False(u.ArrivalTurnSource.UnturnedLaunchIsAligned);
                        Assert.Equal(a.RecordedSoiExitUT, u.RecordedSoiExitUT);
                        Assert.InRange(s.FirstDepartureUT - was.FirstDepartureUT, 0.0005, 0.0015);
                        Func<long, double> psi = SolvedTurns(now[i]), psiOld = SolvedTurns(old[i]);
                        var o = new Oracle(u, psi, false);
                        double exit = GhostPlaybackLogic.CompressSpanUT(u.ReaimPlan.Value.RecordedSoiExitUT, u.LoiterCuts) - u.SpanStartUT,
                            stand = GhostPlaybackLogic.CompressSpanUT(u.RecordedSoiExitUT, u.LoiterCuts), longest = 0.0;
                        Assert.InRange(o.Launch(0) - new Oracle(a, psiOld, true).Launch(0), -0.002, 0.002);
                        for (long n = 0; n <= Windows; n++)
                        {
                            string at = now[i].Name + " window " + n.ToString(IC);
                            double launch = o.Launch(n), leaves = o.Nominal(n) + exit;
                            Assert.True(Math.Abs(s.DepartureUTForWindow(n) - leaves) < 0.05, at + " leaves " + (leaves - s.DepartureUTForWindow(n)).ToString("R", IC));
                            Assert.Equal(launch, MissionsWindowUI.ComputeNextRelaunchUT(u, launch - 100.0), 2);
                            // The pad has turned to where it was at the recorded launch, and by the window's own turn past it.
                            double pad = Mod(launch - u.SpanStartUT - psi(n) / 360.0 * Day, Day);
                            Assert.True(Math.Min(pad, Day - pad) < 0.01, at + " pad off " + pad.ToString("R", IC));
                            longest = Math.Max(longest, o.Advance(n));
                            Assert.Equal(u.SpanStartUT + 1.0, Shown(u, launch + 1.0, n, at).LoopUT, 2);
                            Assert.Equal(stand, GhostPlaybackLogic.CompressSpanUT(Shown(u, leaves - 61.0 - 0.5 * o.Advance(n), n, at).LoopUT, u.LoiterCuts), 2);
                            Assert.Equal(u.ReaimPlan.Value.RecordedSoiExitUT + 1.0, Shown(u, leaves + 1.0, n, at).LoopUT, 1);
                        }
                        Assert.InRange(longest, 1.0, Day);
                        double driftOld = was.DepartureUTForWindow(last) - was.FirstDepartureUT - last * synodic,
                            driftNew = s.DepartureUTForWindow(last) - s.FirstDepartureUT - last * synodic;
                        Assert.InRange(driftNew, -0.01, 0.01);
                        rows.Add(string.Format(IC, "{0} {1:F1}", now[i].Name, driftOld / synodic * 360.0));
                    }
                }
            Assert.True(others > 100, "others " + others);
            Assert.Equal(1, inPlace);
            Assert.Equal(new[] { "duna-park-recorded ced78481", "duna-slow-trip-recorded bdb939d1", "duna3-landing-stock 3b58b100", "kerbin-return-recorded 6c0002fe", "moho2-landing-stock c173a690" }, aimed);
            // Degrees off the true window at the hundredth, as an older loop still flies.
            Assert.Equal(new[]
            {
                "duna-aerocapture-recorded 70723b19 13.5", "duna-depot-undocked 3daf0cff 13.5",
                "duna-direct-landing-recorded d7c1c298 13.5", "duna-direct-recorded ccb5e4af 13.5", "duna-ike-recorded ccb5e4af 13.5",
                "duna-ike-recorded-career ccb5e4af 13.5", "duna-ike-recorded-replay-scope ccb5e4af 13.5", "duna-long-park-landing-recorded 5d738093 13.5",
                "duna-one-recorded 1ccdb192 13.5", "duna-second-station 3daf0cff 13.5", "duna-station-ike-recorded 3daf0cff 13.5",
                "duna-station-landing-recorded 3daf0cff 13.5", "duna-two-stations-recorded 3daf0cff 13.5",
                "eve3-landing-stock 2361705a 23.7", "ike-first-station 3daf0cff 13.5", "ike-station-recorded 3daf0cff 13.5",
                "interbody-route-recorded 54c5efe5 13.5", "interbody-route-recorded 3daf0cff 13.5",
                "moho-orbit-recorded da917056 -113.2",
            }, rows);
        }

        // catches: a reader of the new clock left behind (the oracle's own launch, turned and unturned windows).
        // An unturned window 0 launches at its start: exactly on a whole day rounding could read a day early.
        [Fact]
        public void TheTrueWindowClock_NeverReadsItsFirstLaunchADayEarly()
        {
            foreach (string fx in OrbitDepartureTurnEligibilityTests.EligibleFixtures())
            {
                FakeWindows(w => 0.0);
                foreach (Built b in CommittedUnits(fx, true, null, AsNew))
                    Assert.True(b.Unit.PhaseAnchorUT - GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(b.Unit) < Day - 1.0
                        && (b.Unit.ReaimPlan.Value.KeptLeg != null // launches on the exact best day: the early launch lines the pad up
                            || !b.Unit.LaunchHoldEngaged // it starts in orbit: nothing waits, so nothing leaves early
                            || b.Unit.CadenceSeconds != b.Unit.ReaimSchedule.Value.SynodicPeriodSeconds
                            || GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(b.Unit.PhaseAnchorUT, b.Unit.SpanStartUT, 0,
                                b.Unit.CadenceSeconds, Day, b.Unit.ArrivalTurnSource) < 0.002), b.Name);
            }
        }

        // The one line, and the units that keep whole days, clock and all.
        [Theory]
        [InlineData("new", "flies the TRUE WINDOWS: every ")]
        [InlineData("fall", "keeps whole-day windows reason=fall-past-span: they drift ")]
        [InlineData("tight", "keeps whole-day windows reason=no-room: they drift ")]
        [InlineData("tight for the wait at Duna", "landing cadence RESERVED dest=Duna every 2 windows ")] // which has no drift
        [InlineData("turn off", "keeps whole-day windows reason=departure-turn-off: they drift ")]
        public void TheBuilder_SaysWhichWindowsALoopFlies(string how, string says)
        {
            OrbitDepartureTurn.SwitchOffForTesting = how == "turn off";
            bool landing = how == "tight for the wait at Duna";
            string flight = landing ? "duna-direct-landing-recorded" : DunaDirect;
            GhostPlaybackLogic.LoopUnit plain = CommittedUnits(flight, true).Single().Unit;
            double free = plain.ReaimSchedule.Value.SynodicPeriodSeconds - (plain.SpanEndUT - plain.SpanStartUT)
                + (plain.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>()).Where(c => c.EndUT < plain.ReaimPlan.Value.RecordedSoiExitUT).Sum(c => c.LengthSeconds);
            void Mutate(List<Recording> recs)
            {
                Recording last = recs.OrderBy(x => x.EndUT).Last();
                if (landing) // it stands on the ground longer: a launch day and a half left, less than one day at Duna
                {
                    last.ExplicitEndUT = last.EndUT + free - 1.5 * Day;
                    return;
                }
                OrbitSegment seg = last.OrbitSegments[last.OrbitSegments.Count - 1];
                if (how == "fall")
                {
                    seg.startUT = seg.endUT;
                    seg.isPredicted = true;
                    seg.endUT += 5000.0;
                    last.OrbitSegments.Add(seg);
                }
                if (how == "tight") // half a launch day left in the window: the loop itself still fits
                {
                    seg.endUT += free - 0.5 * Day;
                    last.OrbitSegments[last.OrbitSegments.Count - 1] = seg;
                    last.ExplicitEndUT = seg.endUT;
                }
            }
            FakeWindows(w => 90.0);
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;
            GhostPlaybackLogic.LoopUnit unit = CommittedUnits(flight, true, Mutate, AsNew).Single().Unit;
            MissionLoopUnitBuilder.SuppressLogging = true;
            string line = Assert.Single(lines, l => l.Contains(" windows") || l.Contains("TRUE WINDOWS"));
            Assert.Contains("[INFO][Reaim]", line);
            Assert.True(line.Contains(landing ? says : "Kerbin->Duna " + says), line + " free=" + free.ToString("R", IC) + " cuts="
                + string.Join(",", (plain.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>()).Select(c => c.LengthSeconds.ToString("R", IC))));
            GhostPlaybackLogic.LoopUnit old = CommittedUnits(flight, true, Mutate).Single().Unit;
            Assert.Equal(how != "new", unit.CadenceSeconds == old.CadenceSeconds && unit.LaunchHoldEngaged == old.LaunchHoldEngaged);
            if (how != "new")
                Assert.Equal(old.PhaseAnchorUT, unit.PhaseAnchorUT);
        }

        // Where a unit that launches early and may not turn waits, and the line that says it. The committed Eve
        // flight goes by the Mun; what is added plays on a stage that is not the transfer member.
        // catches: a wait on the planet's leg over data the planet still carries (the wait would tear it from
        // its ground), a wait given up for data that plays long after the departure, and a silent one.
        [Theory]
        [InlineData(double.NaN, double.NaN, 60.0)]
        [InlineData(-3000.0, -20.0, 19.0)]
        [InlineData(-3000.0, -1.5, 0.0)]
        [InlineData(-3000.0, 5000.0, 60.0)] // still going at the exit: its end is off the orbit wherever the wait is
        [InlineData(-20.0, 5000.0, 19.0)] // and it starts on the orbit
        [InlineData(90000.0, 95000.0, 60.0)] // back at Kerbin later in the mission
        public void AUnitThatMayNotTurn_WaitsShortOfTheExit_AfterThePlanetsLastData(double from, double to, double lead)
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            FakeWindows(w => 0.0);
            double exit = CommittedUnits("eve-orbit-recorded", true).Single().Unit.ReaimPlan.Value.RecordedSoiExitUT;
            int transfer = CommittedUnits("eve-orbit-recorded", true).Single().Unit.TransferMemberIndex;
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;
            string named = null;
            Built b = CommittedUnits("eve-orbit-recorded", true, recs =>
            {
                if (double.IsNaN(from))
                    return;
                Recording r = recs.Where((x, i) => i != transfer).OrderBy(x => Math.Abs(x.EndUT - exit)).First();
                named = r.RecordingId;
                r.TrackSections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, startUT = exit + from, endUT = exit + to,
                    frames = new List<TrajectoryPoint>
                    {
                        new TrajectoryPoint { ut = exit + from, bodyName = "Kerbin" }, new TrajectoryPoint { ut = exit + to, bodyName = "Kerbin" },
                    },
                });
            }).Single();
            MissionLoopUnitBuilder.SuppressLogging = true;
            Assert.True(b.Unit.LaunchHoldEngaged);
            Assert.False(b.Unit.ReaimPlan.Value.DepartureTurnEligible);
            Assert.Equal(exit - lead, b.Unit.RecordedSoiExitUT, 6);
            Assert.EndsWith("(Kerbin->Eve): today's departure look" + (lead > 0.0
                    ? ", waits " + lead.ToString("F1", IC) + "s before the exit"
                    : ", waits on the exit reason=no-coast-before-exit at=" + named),
                Assert.Single(lines, l => l.Contains(" departure turn ")));
        }

        // ------------------------------------------------------------------ what the builder hands the unit decision

        private const string DunaDirect = "duna-direct-recorded";

        // The committed Kerbin to Duna flight, pad-snapped with uniform cycles, built with the switch on;
        // the one departure turn line of the build comes back with it.
        private static GhostPlaybackLogic.LoopUnit BuildDunaDirect(out string line,
            Action<List<Recording>> mutate = null, Action<Mission, RecordingTree> prepare = null)
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            FakeWindows(w => 90.0);
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            MissionLoopUnitBuilder.SuppressLogging = false;
            GhostPlaybackLogic.LoopUnit unit = CommittedUnits(DunaDirect, true, mutate, prepare).Single().Unit;
            MissionLoopUnitBuilder.SuppressLogging = true;
            line = lines.Single(l => l.Contains(" departure turn "));
            return unit;
        }

        private static void AssertKeepsTodaysDeparture(GhostPlaybackLogic.LoopUnit unit, string line, string reason, string at)
        {
            Assert.Equal(reason, unit.ReaimPlan.Value.DepartureTurnDecline);
            Assert.False(unit.ReaimPlan.Value.DepartureTurnEligible);
            Assert.False(unit.LaunchHoldEngaged, "a declined pad-snapped unit took the launch hold");
            Assert.Contains("not eligible reason=" + reason + at + " (Kerbin->Duna)", line);
        }

        // Trap 3 on the builder. catches: the fall not handed to the decision (FallsPastSpan false, or the
        // dropped stages not read), which switches the hold on and drops the separate falling copies.
        [Theory]
        [InlineData("ship")]
        [InlineData("stage")]
        public void TheBuilder_AFallPastTheSpan_KeepsTheHoldOff_AndAFallingCopyPerLaunch(string falling)
        {
            const double Fall = 5000.0;
            GhostPlaybackLogic.LoopUnit plain = BuildDunaDirect(out string line);
            Assert.Contains("departure turn ELIGIBLE (Kerbin->Duna)", line);
            Assert.True(plain.LaunchHoldEngaged && plain.ArrivalTurnSource.UnturnedLaunchIsAligned);

            int stage = -1;
            Recording fallen = null;
            GhostPlaybackLogic.LoopUnit unit = BuildDunaDirect(out line, recs =>
            {
                Recording ship = recs.Single(r => !r.IsDebris);
                double end = ship.EndUT;
                fallen = ship;
                if (falling == "stage")
                {
                    fallen = new Recording
                    {
                        RecordingId = "duna-stage", TreeId = ship.TreeId, IsDebris = true,
                        LoopSyncParentIdx = recs.IndexOf(ship),
                    };
                    OrbitSegment coast = ship.OrbitSegments[ship.OrbitSegments.Count - 1];
                    coast.startUT = end - 100.0;
                    coast.endUT = end;
                    fallen.OrbitSegments.Add(coast);
                    stage = recs.Count;
                    recs.Add(fallen);
                }
                OrbitSegment tail = fallen.OrbitSegments[fallen.OrbitSegments.Count - 1];
                Assert.Equal("Duna", tail.bodyName);
                tail.startUT = end;
                tail.endUT = end + Fall;
                tail.isPredicted = true;
                fallen.OrbitSegments.Add(tail);
                fallen.ExplicitEndUT = end + Fall;
                fallen.TerminalStateValue = TerminalState.Destroyed;
            });
            Assert.Equal(plain.SpanEndUT, unit.SpanEndUT);
            AssertKeepsTodaysDeparture(unit, line, OrbitDepartureTurn.ReasonFallPastSpan, "");
            Assert.Null(unit.ArrivalTurnSource);
            // One falling copy per launch, as today: the ship through its own drawn window, the stage
            // because its unit's cycles stay uniform.
            Assert.True(GhostPlaybackLogic.UnitHasUniformCycles(unit));
            if (falling == "ship")
                Assert.True(GhostPlaybackLogic.MemberFallUsesOverlapSchedule(
                    unit, unit.MemberEndUT(unit.MemberIndices[0], fallen.EndUT)));
            else
            {
                Assert.DoesNotContain(stage, unit.MemberIndices);
                Assert.True(GhostPlaybackLogic.DebrisHasLoopFall(unit, fallen));
            }
        }

        // catches: HasLaunchStation not read from the mission's trip (a supply route that starts docked at a station).
        [Fact]
        public void TheBuilder_ARouteStartingAtAStation_DeclinesLaunchStation()
        {
            GhostPlaybackLogic.LoopUnit unit = BuildDunaDirect(out string line, prepare: (mission, tree) =>
            {
                mission.Id += StationLoopCancel.RouteBackingIdSuffix;
                mission.KnownTrip = MissionTripTestSupport.Trip(77u, 4653600.0);
                MissionTripTestSupport.MakeUnreadable(tree);
            });
            AssertKeepsTodaysDeparture(unit, line, OrbitDepartureTurn.ReasonLaunchStation, "");
        }

        // catches: the tree's branch points not handed over (a dock in Kerbin orbit).
        [Fact]
        public void TheBuilder_ADockAtTheLaunchPlanet_DeclinesLaunchStation()
        {
            string ship = null;
            double dockUT = double.NaN;
            GhostPlaybackLogic.LoopUnit unit = BuildDunaDirect(out string line,
                recs =>
                {
                    Recording r = recs.Single(x => !x.IsDebris);
                    OrbitSegment park = r.OrbitSegments.First(s => s.bodyName == "Kerbin");
                    ship = r.RecordingId;
                    dockUT = 0.5 * (park.startUT + park.endUT);
                },
                (mission, tree) => tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "dock", Type = BranchPointType.Dock, UT = dockUT, ParentRecordingIds = new List<string> { ship },
                }));
            AssertKeepsTodaysDeparture(unit, line, OrbitDepartureTurn.ReasonLaunchStation, " at=Dock@dock");
        }

        // catches: the plan's own launch body (the transfer row's, Kerbin) handed over as the mission's. The
        // recorded pass data declines a moon start too, so the line's detail tells the two rows apart.
        [Fact]
        public void TheBuilder_AMissionStartingAtAMoon_DeclinesByItsStartBody()
        {
            GhostPlaybackLogic.LoopUnit unit = BuildDunaDirect(out string line, recs =>
            {
                Recording ship = recs.Single(r => !r.IsDebris);
                TrackSection first = ship.TrackSections[0];
                for (int i = 0; i < first.frames.Count; i++)
                {
                    TrajectoryPoint p = first.frames[i];
                    p.bodyName = "Mun";
                    first.frames[i] = p;
                }
            });
            Assert.Equal("Kerbin", unit.ReaimPlan.Value.LaunchBody);
            AssertKeepsTodaysDeparture(unit, line, OrbitDepartureTurn.ReasonLaunchMoon, " at=start=Mun");
        }
    }
}
