using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one up-front wait search (docs/dev/plans/plan-one-wait-schedule.md): the traced cases of
    /// section 9 with their numbers, the tie-breaks of section 4, the try budget and what section 7
    /// says a plan that cannot be used does. Pure; nothing in the product builds a plan yet.
    /// </summary>
    [Collection("Sequential")]
    public class WaitPlanSolverTests : IDisposable
    {
        private const double NaN = double.NaN;
        private const double KerbinDay = 21600.0;
        private readonly List<string> logLines = new List<string>();

        public WaitPlanSolverTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionPeriodicity.SuppressLogging = false;
        }

        // Places stand 10 s apart in recorded order at 100, 110, ...; a meeting is at the middle of
        // the gap after the place it follows.
        private static WaitPlace Grid(double step, double bias = 0.0) => new WaitPlace { Kind = WaitKind.StartGrid, StepSeconds = step, BiasSeconds = bias };

        private static WaitPlace Laps(WaitKind kind, double step, long recorded, long min, long max) => new WaitPlace
        {
            Kind = kind, StepSeconds = step, RecordedSteps = recorded, MinSteps = min, MaxSteps = max, EndUT = NaN,
        };

        private static WaitPlace AnyLength(WaitKind kind, double min, double max) => new WaitPlace { Kind = kind, MinSeconds = min, MaxSeconds = max, EndUT = NaN };

        private static WaitMeeting Meet(int after, double period, double tolerance, double bias = 0.0, WaitRole role = WaitRole.Next,
            WaitObject kind = WaitObject.Station) => new WaitMeeting
        {
            Kind = kind, Role = role, PeriodSeconds = period, BiasSeconds = bias, ToleranceSeconds = tolerance, Strict = true, AfterPlace = after,
        };

        private static WaitPlanInput Plan(double ut0, WaitPlace[] places, WaitMeeting[] meetings, double cap = 43200.0, bool fallback = false)
        {
            for (int i = 1; i < places.Length; i++)
                places[i].AtUT = 100.0 + 10.0 * i;
            for (int j = 0; j < meetings.Length; j++)
                meetings[j].UT = 105.0 + 10.0 * meetings[j].AfterPlace;
            return new WaitPlanInput { UT0 = ut0, Places = places, Meetings = meetings, CapSeconds = cap, FallsBackToDestinationGrid = fallback, Tag = "m-wait" };
        }

        private static WaitChoice Solve(WaitPlanInput input, double due, out double launchUT, double notBefore = NaN, double after = NaN)
        {
            Assert.True(WaitPlanSolver.TrySolve(input, due, notBefore, after, out WaitChoice c, out launchUT), "a launch is found: " + c.Why);
            Assert.InRange(c.Tries, 0, 50000);
            return c;
        }

        private static WaitChoice Refused(WaitPlanInput input, string why, double due = 0.0)
        {
            Assert.False(WaitPlanSolver.TrySolve(input, due, NaN, NaN, out WaitChoice c, out double ut));
            Assert.Equal(why, c.Why);
            Assert.True(double.IsNaN(ut));
            Assert.Null(c.Steps);
            Assert.False(c.Within);
            return c;
        }

        // ---------------- section 9, the traced cases ----------------

        // Case 1: two stations on one orbit, docked for 6.5 s: nothing but the launch to choose. B
        // drifts out of its tolerance at the seventeenth lap.
        [Fact]
        public void Case1_SameOrbit_TheLaunchGridAlone_UntilTheDestinationDriftsOut()
        {
            const double tA = 1956.824, tB = tA + 0.30, u0 = 471.57, tol = 5.0;
            WaitPlanInput input = Plan(u0, new[] { Grid(tA) },
                new[] { Meet(0, tB, tol, role: WaitRole.Destination), Meet(0, tA, tA / 120.0, role: WaitRole.Return) }, fallback: true);
            double due = 4000.0;
            foreach (double expected in new[] { 4385.22, 6342.04, 8298.87 })
            {
                WaitChoice c = Solve(input, due, out double ut);
                Assert.Equal(expected, ut, 2);
                Assert.False(c.OnDestinationGrid);
                Assert.Equal(0.0, c.Errors[1], 6);
                due = ut + 1.0;
            }
            Assert.False(Solve(input, 31000.0, out _).OnDestinationGrid);
            WaitChoice late = Solve(input, 32000.0, out double lateUT);
            Assert.True(late.OnDestinationGrid);
            Assert.Equal(0.0, late.Errors[0]);
            Assert.Equal(u0 + 17 * tB, lateUT, 6);
        }

        // Case 1 step 3: docked for days on the same two orbits, the most laps left out that still
        // meet A, and with the way back's own laps every one of them.
        [Fact]
        public void Case1_DockedForDays_TheReturnLimitsTheLapsLeftOut()
        {
            const double tA = 1956.824, tB = tA + 0.30;
            WaitPlanInput Docked(long recorded) => Plan(471.57, new[] { Grid(tA), Laps(WaitKind.DockedLaps, tB, recorded, -recorded, 1024) },
                new[] { Meet(0, tB, 5.0), Meet(1, tA, tA / 120.0, role: WaitRole.Return) });
            WaitChoice two = Solve(Docked(22), 4000.0, out _);
            Assert.Equal(-22, two.Steps[1]);
            Assert.Equal(-6.6, two.Errors[1], 3);
            Assert.Equal(-54, Solve(Docked(110), 4000.0, out _).Steps[1]);
        }

        private const double PhasingA = 1957.1271, PhasingB = 1894.1222, PhasingCoast = 1925.4325;
        private const double PhasingUT0 = 2952.55, DockB = 8394.93, WayBack = 5442.38;
        // Station B's live bias as the ladder reads it on that fixture.
        private const double PhasingBiasB = -0.18;

        // Case 2: A-B-A on different orbits, five laps docked at B. The chain of twelve runs, with the
        // way back's laps as a place and without.
        [Fact]
        public void Case2_DifferentOrbits_TheWayBackTakesTheOddLap_AndEveryRunFits()
        {
            WaitPlanInput With(bool returnCoast)
            {
                var places = new List<WaitPlace>
                {
                    Grid(PhasingA), Laps(WaitKind.CoastLaps, PhasingCoast, 2, -1, 30), Laps(WaitKind.DockedLaps, PhasingB, 5, -5, 22),
                };
                if (returnCoast)
                    places.Add(Laps(WaitKind.CoastLaps, PhasingCoast, 2, -1, 30));
                return Plan(PhasingUT0, places.ToArray(), new[]
                {
                    Meet(1, PhasingB, PhasingB / 120.0, PhasingBiasB, WaitRole.Destination),
                    Meet(places.Count - 1, PhasingA, PhasingA / 120.0, role: WaitRole.Return),
                }, fallback: true);
            }

            double span = DockB - PhasingUT0 + 5 * PhasingB + 700.0 + WayBack;
            double due = 13100.0;
            var expected = new[]
            {
                (61666.36, 0L, 0L, -4.16), (120380.18, 0L, 0L, -8.13), (179093.99, 0L, 0L, -12.11), (237807.80, 1L, -1L, 15.23),
                (296521.61, 1L, -1L, 11.25), (355235.43, 1L, -1L, 7.28), (413949.24, 1L, -1L, 3.30), (472663.05, 1L, -1L, -0.67),
                (531376.87, 1L, -1L, -4.65), (590090.68, 1L, -1L, -8.62), (648804.49, 1L, -1L, -12.60), (709475.43, 0L, 0L, 15.12),
            };
            for (int run = 0; run < expected.Length; run++)
            {
                WaitChoice c = Solve(With(true), due, out double ut);
                Assert.InRange(ut - expected[run].Item1, -0.01, 0.01);
                Assert.Equal(new[] { expected[run].Item2, 0L, expected[run].Item3 }, c.Steps.Skip(1));
                Assert.Equal(expected[run].Item4, c.Errors[0], 2);
                Assert.Equal(0.0, c.Errors[1], 2);
                Assert.False(c.OnDestinationGrid);
                Assert.True(c.Within);
                Assert.Equal(0.0, c.AddedSeconds, 6);
                due = ut + span + c.AddedSeconds;
            }

            due = 13100.0;
            int rung4 = 0;
            for (int run = 0; run < 12; run++)
            {
                WaitChoice c = Solve(With(false), due, out double ut);
                rung4 += c.OnDestinationGrid ? 1 : 0;
                due = ut + span + c.AddedSeconds;
            }
            Assert.Equal(9, rung4);
        }

        private const double DepotC = 2435.48, SecondCoast = 2159.0;

        private static WaitPlanInput ToC(double tC, double coast, long mostDocked, long mostCoast) => Plan(PhasingUT0, new[]
        {
            Grid(PhasingA), Laps(WaitKind.CoastLaps, PhasingCoast, 2, -1, 30), Laps(WaitKind.DockedLaps, PhasingB, 0, 0, mostDocked),
            Laps(WaitKind.CoastLaps, coast, 0, 0, mostCoast),
        }, new[] { Meet(1, PhasingB, PhasingB / 120.0, PhasingBiasB, WaitRole.Destination), Meet(3, tC, tC / 120.0) });

        // Case 3: A to B to C, one leg after the other. The model of the plan leaves B's bias out of
        // the first run's sum at C, so C's bias here is none.
        [Fact]
        public void Case3_ToC_DockedLapsAlone_OrWithTheCoastsLaps()
        {
            WaitChoice docked = Solve(ToC(DepotC, SecondCoast, 1024, 0), 13100.0, out double ut);
            Assert.Equal(61666.36, ut, 2);
            Assert.Equal(new[] { 0L, 5L, 0L }, docked.Steps.Skip(1));
            Assert.Equal(9470.6, docked.AddedSeconds, 1);
            Assert.Equal(-9.0, docked.Errors[1], 1);

            WaitChoice both = Solve(ToC(DepotC, SecondCoast, 1024, 30), 13100.0, out ut);
            Assert.Equal(61666.36, ut, 2);
            Assert.Equal(new[] { 0L, 0L, 1L }, both.Steps.Skip(1));
            Assert.Equal(SecondCoast, both.AddedSeconds, 6);
            Assert.Equal(-14.2, both.Errors[1], 1);
        }

        // Sixty runs in a row with no cap on the wait at B: every one flies, a near-resonant pair (9
        // laps of B are 7 of C less 1.3 s) included, and the other pair waits under two days.
        [Theory]
        [InlineData(DepotC, SecondCoast, 40.0)]
        [InlineData(2349.0, 2115.6, 2.0)]
        public void Case3_SixtyRunsInARow_AllReachC(double tC, double coast, double mostDays)
        {
            double due = 13100.0, longest = 0.0;
            for (int run = 0; run < 60; run++)
            {
                WaitPlanInput input = ToC(tC, coast, 1024, 30);
                input.FallsBackToDestinationGrid = true;
                WaitChoice c = Solve(input, due, out double ut);
                Assert.True(c.Within);
                longest = Math.Max(longest, c.Steps[2] * PhasingB + c.Steps[3] * coast);
                due = ut + (DockB - PhasingUT0) + 0.5 * PhasingB + 4000.0 + c.AddedSeconds;
            }
            Assert.InRange(longest, 0.0, mostDays * KerbinDay);
        }

        // Case 4: a pad's days, not a station's laps: the first day that fits, then the fewest laps.
        [Fact]
        public void Case4_PadToAStation_TheFirstDayThatFits()
        {
            const double day = 21549.425183, tC = 2435.4787, coast = 2790.9429, dock = 17478.2486, u0 = 1420.2467;
            WaitPlanInput input = Plan(u0, new[] { Grid(day), Laps(WaitKind.CoastLaps, coast, 3, -2, 10) },
                new[] { Meet(1, tC, tC / 120.0, role: WaitRole.Destination) }, cap: 400 * day);
            input.Order = WaitOrder.FirstLaunchFewestLaps;
            WaitChoice c = Solve(input, 20000.0, out double ut);
            Assert.Equal(22969.67, ut, 2);
            Assert.Equal(1, c.Steps[1]);
            Assert.Equal(-14.42, c.Errors[0], 2);
            Assert.Equal(41818.6, dock + (ut - u0) + c.AddedSeconds, 1);
            c = Solve(input, 41818.6, out ut);
            Assert.Equal(new[] { 3L, 10L }, c.Steps);
            Assert.Equal(9.5, c.Errors[0], 1);
            Assert.Equal(110036.0, dock + (ut - u0) + c.AddedSeconds, 0);

            WaitPlanInput noCoast = Plan(u0, new[] { Grid(day) }, new[] { Meet(0, tC, tC / 120.0) }, cap: 400 * day);
            Assert.Equal(79, Solve(noCoast, 20000.0, out _).Steps[0]);
        }

        private const double DunaTurn = 65517.859, Window = 912 * 21549.425183;

        // Case 5: the hold at the edge of Duna's space brings the landing spot round, one window at a
        // time; the numbers are the arrival hold's of today.
        [Fact]
        public void Case5_ADunaLanding_IsHeldAtTheEdge()
        {
            const double u0 = 4653504.304, down = 9169647.49;
            WaitPlanInput input = Plan(u0, new[] { Grid(Window), AnyLength(WaitKind.SoiHold, 0.0, DunaTurn) },
                new[] { Meet(1, DunaTurn, 0.0, role: WaitRole.Landing, kind: WaitObject.BodyRotation) });
            var holds = new[] { 2281.9, 4563.9, 6845.8, 9127.7, 11409.7 };
            for (int n = 1; n <= holds.Length; n++)
            {
                WaitChoice c = Solve(input, u0 + n * Window - 1.0, out double ut);
                Assert.Equal(u0 + n * Window, ut, 6);
                Assert.Equal(holds[n - 1], c.Seconds[1], 1);
                Assert.Equal(0.0, c.Errors[0], 5);
                if (n == 1)
                {
                    Assert.Equal(24306580.1, ut, 1);
                    Assert.Equal(28825005.0, down + (ut - u0) + c.AddedSeconds, 0);
                }
            }
        }

        // Case 5 step 4: the hold meets a depot in Duna orbit, whole laps docked there the ground.
        [Fact]
        public void Case5_ADunaDepotThenTheLanding_WaitsDockedForTheGround()
        {
            double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(559641.3, 3) / 3.0136321e11);
            WaitPlanInput input = Plan(0.0,
                new[] { Grid(Window), AnyLength(WaitKind.SoiHold, 0.0, lap), Laps(WaitKind.DockedLaps, lap, 0, 0, 1024) },
                new[]
                {
                    Meet(1, lap, lap / 120.0, role: WaitRole.Destination),
                    Meet(2, DunaTurn, DunaTurn * 5.0 / 360.0, role: WaitRole.Landing, kind: WaitObject.BodyRotation),
                });
            var holds = new[] { 2919.7, 1047.6, 3967.2, 2095.1, 223.0 };
            var laps = new[] { 0L, 28L, 28L, 15L, 16L };
            for (int n = 1; n <= holds.Length; n++)
            {
                WaitChoice c = Solve(input, n * Window - 1.0, out _);
                Assert.Equal(holds[n - 1], c.Seconds[1], 1);
                Assert.Equal(laps[n - 1], c.Steps[2]);
                Assert.True(c.AddedSeconds < 6.4 * KerbinDay);
            }
        }

        // Case 6: a ground start, a ground stop recorded for 56.72 s and held to 10 s, then case 4's
        // flight: the run starts later, it does not wait docked.
        [Fact]
        public void Case6_AGroundStopBeforeAFlight_LeavesLate_AndStopsForTenSeconds()
        {
            const double day = 21549.425183, tC = 2435.4787, coast = 2790.9429, flightLeaves = 1420.2467;
            const double u0 = flightLeaves - 56.72 - 44.38;
            WaitPlanInput input = Plan(u0, new[]
            {
                new WaitPlace { Kind = WaitKind.FreeStart }, AnyLength(WaitKind.GroundPause, 10.0 - 56.72, 10.0 * day),
                Laps(WaitKind.CoastLaps, coast, 3, -2, 10),
            }, new[]
            {
                Meet(1, day, 0.0, role: WaitRole.LaunchDay, kind: WaitObject.BodyRotation), Meet(2, tC, tC / 120.0),
            });
            WaitChoice c = Solve(input, 20000.0, out double ut);
            Assert.Equal(22915.3, ut, 1);
            Assert.Equal(10.0 - 56.72, c.Seconds[1], 6);
            Assert.Equal(1, c.Steps[2]);
            double dockC = 17478.2486 + (ut - u0) + c.AddedSeconds;
            Assert.Equal(41818.6, dockC, 1);
            c = Solve(input, dockC, out ut);
            Assert.Equal(66068.5, ut + 44.38 + 10.0, 1); // the third day
            Assert.Equal(10, c.Steps[2]);
        }

        // ---------------- today's docked wait ----------------

        // The table of StationLadderStayTests: the same laps left out as the core on this branch.
        [Theory]
        [InlineData(1957.1, 1894.8, 1)]
        [InlineData(1957.1, 1894.8, 2)]
        [InlineData(1957.1, 1894.8, 10)]
        [InlineData(1958.0, 2349.0, 1)]
        [InlineData(1958.0, 2349.0, 2)]
        [InlineData(1958.0, 2349.0, 10)]
        [InlineData(1958.0, 1957.5, 1)]
        [InlineData(1958.0, 1957.5, 2)]
        [InlineData(1958.0, 1957.5, 10)]
        public void ALoneDockedWait_LeavesOutWhatTheStayCoreDoes(double tA, double tB, int days)
        {
            double docked = days * KerbinDay, tol = MissionPeriodicity.ComputeStationToleranceSeconds(tA, NaN);
            var ladder = new StationLadderInput
            {
                OriginPeriodSeconds = tA, OriginBiasSeconds = 40.0, Strict = new[]
                {
                    new StationLadderStrict { Role = StationRole.Destination, StationPid = 200u, PeriodSeconds = tB, ToleranceSeconds = tB, DockUT = 3000.0 },
                    new StationLadderStrict { Role = StationRole.Return, StationPid = 100u, PeriodSeconds = tA, BiasSeconds = 40.0, ToleranceSeconds = tol, DockUT = docked + 7000.0 },
                },
            };
            var stay = new StationLadderStay { StationPid = 200u, StartUT = 3000.0, EndUT = 3000.0 + docked, LapSeconds = tB, SpanSeconds = docked + 8000.0 };
            long left = StationLadder.SolveStayLaps(ladder, stay, out _);
            WaitPlanInput input = Plan(0.0, new[] { Grid(tA, 40.0), Laps(WaitKind.DockedLaps, tB, stay.RecordedLaps, -stay.RecordedLaps, 1024) },
                new[] { Meet(0, tB, tB, role: WaitRole.Destination), Meet(1, tA, tol, 40.0, WaitRole.Return) });
            for (int k = 0; k < 5; k++)
                Assert.Equal(-left, Solve(input, k * 100000.0, out _).Steps[1]);
        }

        // ---------------- ties (section 4 step 5) ----------------

        // One pass of the station reached three ways, 1 s apart: the fewest changed coast laps wins
        // over fewer seconds, then the fewest parking laps, then docked laps. catches: a sort by
        // seconds inside a pass, or the kinds in another order.
        [Fact]
        public void WithinOnePass_TheFewestChangedCoastLapsWin_ThenParking_ThenDocked()
        {
            WaitChoice Of(WaitPlace[] places, double bias) => Solve(Plan(0.0, places,
                new[] { Meet(0, 1000.0, 1.0), Meet(places.Length - 1, 5000.0, 10.0, bias) }), 0.0, out _);

            // 1000 more seconds are wanted: one coast lap (999), two docked laps (1002).
            WaitChoice c = Of(new[] { Grid(1000.0), Laps(WaitKind.DockedLaps, 501.0, 0, 0, 4), Laps(WaitKind.CoastLaps, 999.0, 0, 0, 4) }, -1000.0);
            Assert.Equal(new[] { 2L, 0L }, c.Steps.Skip(1));
            c = Of(new[] { Grid(1000.0), Laps(WaitKind.DockedLaps, 501.0, 0, 0, 4), Laps(WaitKind.ParkingLaps, 999.0, 0, 0, 4) }, -1000.0);
            Assert.Equal(new[] { 2L, 0L }, c.Steps.Skip(1));
            c = Of(new[] { Grid(1000.0), Laps(WaitKind.ParkingLaps, 501.0, 0, 0, 4), Laps(WaitKind.CoastLaps, 999.0, 0, 0, 4) }, -1000.0);
            Assert.Equal(new[] { 2L, 0L }, c.Steps.Skip(1));
        }

        // The soonest pass comes before fewer changes, and a wait at the edge gives way last.
        [Fact]
        public void TheSoonestPassComesFirst_AndTheEdgeHoldGivesWayLast()
        {
            // 300 s are wanted at the edge, or a parking lap and 100 s: the same pass, so no lap.
            WaitPlace[] places = { Grid(1000.0), Laps(WaitKind.ParkingLaps, 200.0, 0, 0, 3), AnyLength(WaitKind.SoiHold, 0.0, 5000.0) };
            WaitChoice c = Solve(Plan(0.0, places, new[] { Meet(0, 1000.0, 1.0), Meet(2, 5000.0, 0.0, -300.0) }), 0.0, out _);
            Assert.Equal(0, c.Steps[1]);
            Assert.Equal(300.0, c.Seconds[2], 6);
            // An edge held for at most 150 s needs a lap.
            places = new[] { Grid(1000.0), Laps(WaitKind.ParkingLaps, 200.0, 0, 0, 3), AnyLength(WaitKind.SoiHold, 0.0, 150.0) };
            c = Solve(Plan(0.0, places, new[] { Meet(0, 1000.0, 1.0), Meet(2, 5000.0, 0.0, -300.0) }), 0.0, out _);
            Assert.Equal(1, c.Steps[1]);
            Assert.Equal(100.0, c.Seconds[2], 6);
            // Three laps meet it at 900 s, no change only a pass later: soonest wins.
            places = new[] { Grid(1000.0), Laps(WaitKind.DockedLaps, 300.0, 3, -3, 3) };
            c = Solve(Plan(0.0, places, new[] { Meet(0, 1000.0, 1.0), Meet(1, 900.0, 1.0) }), 0.0, out _);
            Assert.Equal(-3, c.Steps[1]);
        }

        // A stop that can be cut to 40 s less makes a later launch dock sooner than an earlier one:
        // the lap left out of the launch at 0 counts 60 s (docks "at" 32), the one at 36 docks at 2.
        // catches: a later launch ruled out by its own instant, without what its stop can give back.
        [Fact]
        public void ALaterLaunch_IsJudgedByTheShortestStopItCanMake()
        {
            WaitChoice c = Solve(Plan(0.0, new[] { Grid(36.0), Laps(WaitKind.ParkingLaps, 60.0, 1, -1, 0), AnyLength(WaitKind.GroundPause, -40.0, 0.0) },
                new[] { Meet(2, 45.0, 0.0, -2.0) }), 0.0, out double ut);
            Assert.Equal(36.0, ut);
            Assert.Equal(0, c.Steps[1]);
            Assert.Equal(-34.0, c.Seconds[2], 6);
        }

        // Nothing is left out or added where no strict meeting comes after it, but a ground stop is
        // held to its least.
        [Fact]
        public void APlaceNothingComesAfter_KeepsItsRecordedLaps_AndAStopItsLeast()
        {
            WaitMeeting loose = Meet(2, 700.0, 1.0);
            loose.Strict = false;
            WaitChoice c = Solve(Plan(0.0, new[] { Grid(1000.0), Laps(WaitKind.DockedLaps, 300.0, 3, -3, 3), AnyLength(WaitKind.GroundPause, -40.0, 500.0) },
                new[] { Meet(0, 1000.0, 1.0), loose }), 500.0, out double ut);
            Assert.Equal(1000.0, ut);
            Assert.Equal(0, c.Steps[1]);
            Assert.Equal(-40.0, c.Seconds[2]);
            Assert.Equal(260.0, c.Errors[1], 6); // reported, 1000 - 40 = 260 past a pass
            Assert.True(c.Within);

            WaitPlanInput free = Plan(50.0, new[] { new WaitPlace { Kind = WaitKind.FreeStart } }, new WaitMeeting[0]);
            Solve(free, 777.5, out ut);
            Assert.Equal(777.5, ut);
            Solve(free, 777.5, out ut, notBefore: 900.0);
            Assert.Equal(900.0, ut);
        }

        // ---------------- the budget ----------------

        // Four docks after the launch, the last leg with 1027 x 11 choices: solved well inside the
        // budget, and, with a last station nothing reaches, ended by it with one line.
        [Fact]
        public void FourDocks_AreFoundInTheBudget_AndAChainThatNeverFitsEndsAtIt()
        {
            WaitPlanInput Chain(double lastTolerance, double lastBias) => Plan(0.0, new[]
            {
                Grid(1957.13), Laps(WaitKind.CoastLaps, 1925.43, 2, -1, 30),
                Laps(WaitKind.DockedLaps, 1894.12, 2, -2, 30), Laps(WaitKind.CoastLaps, 2159.0, 0, 0, 10),
                Laps(WaitKind.DockedLaps, 2435.48, 2, -2, 30), Laps(WaitKind.CoastLaps, 2301.7, 0, 0, 10),
                Laps(WaitKind.DockedLaps, 2110.33, 2, -2, 1024), Laps(WaitKind.CoastLaps, 2003.9, 0, 0, 10),
            }, new[]
            {
                Meet(1, 1894.12, 15.8, 30.0, WaitRole.Destination), Meet(3, 2435.48, 20.3, 400.0),
                Meet(5, 2110.33, 17.6, -350.0), Meet(7, 1999.9, lastTolerance, lastBias),
            });
            WaitChoice c = Solve(Chain(16.7, 77.7), 10000.0, out _);
            Assert.True(c.Within);
            Assert.DoesNotContain(logLines, l => l.Contains("wait plan:"));

            // Every other number is a whole number of hundredths, so no sum closes a half one.
            WaitChoice none = Refused(Chain(1e-3, 77.705), WaitPlanSolver.BudgetSpent, 10000.0);
            Assert.Equal(WaitPlanSolver.MaxTries, none.Tries);
            Assert.Contains("[MissionPeriodicity] wait plan: mission=m-wait due=10000.00 no launch: 200000 tries spent",
                Assert.Single(logLines, l => l.Contains("wait plan:")));
        }

        // ---------------- what cannot be used (section 7) ----------------

        [Fact]
        public void APlaceThatDoesNotRead_KeepsItsRecordedWait_WithItsReason()
        {
            void Dropped(string why, Action<WaitPlace[]> spoil)
            {
                WaitPlanInput input = Plan(0.0, new[] { Grid(1000.0), Laps(WaitKind.DockedLaps, 300.0, 3, -3, 3), AnyLength(WaitKind.SoiHold, 0.0, 900.0) },
                    new[] { Meet(0, 1000.0, 1.0), Meet(2, 900.0, 0.0) });
                Assert.Equal(-1, Solve(input, 1000.0, out _).Steps[1]); // read, it leaves out a lap
                spoil((WaitPlace[])input.Places);
                WaitChoice c = Solve(input, 1000.0, out _);
                Assert.Equal(new[] { null, why, null }, c.Dropped);
                Assert.Equal(0, c.Steps[1]);
                Assert.Equal(800.0, c.Seconds[2], 6);
            }

            Dropped(WaitPlanSolver.PlaceNotRead, p => p[1].StepSeconds = NaN);
            Dropped(WaitPlanSolver.PlaceNotRead, p => p[1].StepSeconds = 0.0);
            Dropped(WaitPlanSolver.PlaceNotRead, p => p[1].MinSteps = -4); // more than was recorded
            Dropped(WaitPlanSolver.PlaceNotRead, p => p[1].AtUT = NaN);
            Dropped(WaitPlanSolver.PlaceNotRead, p => p[1].EndUT = p[1].AtUT - 1.0);
            Dropped(WaitPlanSolver.PlaceHoldsMeeting, p => p[1].EndUT = p[2].AtUT + 6.0);
            Dropped(WaitPlanSolver.PlaceNotRead, p => p[1] = new WaitPlace // cuts more than the stop took
            { Kind = WaitKind.GroundPause, AtUT = p[1].AtUT, EndUT = p[1].AtUT + 0.5, MinSeconds = -500.0, MaxSeconds = 0.0 });
            Dropped(WaitPlanSolver.PlaceHoldsMeeting, p => p[1].AtUT = 104.0); // the meeting at 105 is before the place
        }

        [Fact]
        public void OfTwoPlacesThatOverlap_TheLaterOneIsDropped()
        {
            WaitPlanInput input = Plan(0.0, new[] { Grid(1000.0), Laps(WaitKind.CoastLaps, 100.0, 3, -2, 3), Laps(WaitKind.DockedLaps, 300.0, 3, -3, 3) },
                new[] { Meet(2, 1000.0, 1.0, 100.0) });
            ((WaitPlace[])input.Places)[1].EndUT = 121.0;
            WaitChoice c = Solve(input, 1000.0, out _);
            Assert.Equal(new[] { null, null, WaitPlanSolver.PlaceOverlaps }, c.Dropped);
            Assert.Equal(new[] { 1L, -1L, 0L }, c.Steps);
        }

        [Fact]
        public void APlanThatCannotBeSolved_IsRefused_WithItsReason()
        {
            WaitPlanInput Of(WaitPlace start, params WaitMeeting[] meetings) => Plan(0.0, new[] { start, AnyLength(WaitKind.SoiHold, 0.0, 900.0) }, meetings);
            WaitMeeting landing = Meet(1, 700.0, 5.0, kind: WaitObject.BodyRotation), station = Meet(1, 900.0, 5.0);

            Refused(Of(Grid(NaN), station), WaitPlanSolver.StartNotRead);
            Refused(Of(Grid(1000.0, NaN), station), WaitPlanSolver.StartNotRead);
            Refused(Of(AnyLength(WaitKind.SoiHold, 0.0, 1.0), station), WaitPlanSolver.StartNotRead);
            Refused(Of(Grid(1000.0), station), WaitPlanSolver.StartNotRead, NaN);
            Refused(new WaitPlanInput(), WaitPlanSolver.StartNotRead);
            Refused(Of(Grid(1000.0), Meet(1, NaN, 5.0)), WaitPlanSolver.MeetingNotRead);
            Refused(Of(Grid(1000.0), Meet(1, 900.0, 5.0, NaN)), WaitPlanSolver.MeetingNotRead);
            Refused(Of(Grid(1000.0), Meet(1, 900.0, NaN)), WaitPlanSolver.MeetingNotRead);
            Refused(Of(Grid(1000.0), Meet(2, 900.0, 5.0)), WaitPlanSolver.MeetingNotRead);
            Refused(Of(Grid(1000.0), station, landing), WaitPlanSolver.TwoMeetingsOneWait);
            Refused(Of(Grid(1000.0), station, Meet(1, 5000.0, 5.0, kind: WaitObject.MoonConfiguration)), WaitPlanSolver.MoonAndStation);
            // No place moves it: 400 s off on every lap.
            Refused(Plan(0.0, new[] { Grid(1000.0) }, new[] { Meet(0, 1000.0, 5.0, 400.0) }), WaitPlanSolver.NoFit);
            Refused(Of(Laps(WaitKind.CoastLaps, 1000.0, 0, 0, 5), station), WaitPlanSolver.StartNotRead);
        }

        // Rung 4 with a third station: the destination's grid from the due time on, the first window
        // that still reaches C; and none of it when C is out of reach.
        [Fact]
        public void OnTheDestinationsGrid_TheNextStationStillCounts_AndTheReturnDoesNot()
        {
            WaitPlanInput With(double toleranceC, WaitRole role) => Plan(0.0, new[] { Grid(1000.0), Laps(WaitKind.DockedLaps, 1000.0, 0, 0, 2) },
                new[] { Meet(0, 1000.0, 5.0, 400.0, WaitRole.Destination), Meet(1, 7000.0, toleranceC, 400.0, role) }, cap: 5000.0, fallback: true);
            WaitChoice c = Solve(With(1.0, WaitRole.Next), 1000.0, out double ut);
            Assert.True(c.OnDestinationGrid && c.Within);
            Assert.Equal(4600.0, ut); // 5000 less the bias, two laps short of C
            Assert.Equal(new[] { 5L, 2L }, c.Steps);

            WaitPlanInput never = With(1.0, WaitRole.Next);
            ((WaitMeeting[])never.Meetings)[1].BiasSeconds = 900.0;
            Refused(never, WaitPlanSolver.NoFit, 1000.0);
            ((WaitMeeting[])never.Meetings)[1].Role = WaitRole.Return;
            c = Solve(never, 1000.0, out ut);
            Assert.Equal(1600.0, ut);
            Assert.Equal(0, c.Steps[1]);
            Assert.True(c.OnDestinationGrid);
            Assert.False(c.Within);
        }

        // The landing waits at the edge for whatever the launch leaves, so launches 14695 and 16652
        // reach the same turn of the planet: the earlier goes, with no parking lap added.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LaunchesThatWaitForOnePass_TheEarlierGoes_WithNoLapAdded(bool parking)
        {
            WaitPlace hold = AnyLength(WaitKind.SoiHold, 0.0, 4791.8);
            WaitPlace[] places = parking ? new[] { Grid(PhasingA), Laps(WaitKind.ParkingLaps, 600.7, 0, 0, 10), hold } : new[] { Grid(PhasingA), hold };
            int last = places.Length - 1;
            WaitChoice c = Solve(Plan(PhasingUT0, places, new[] { Meet(last, 4791.8, 39.9, -0.18, kind: WaitObject.BodyRotation) }), 13100.0, out double ut);
            Assert.Equal(6, c.Steps[0]);
            Assert.Equal(PhasingUT0 + 6 * PhasingA, ut, 6);
            Assert.Equal(2632.82, c.Seconds[last], 2);
            Assert.All(c.Steps.Skip(1), n => Assert.Equal(0, n));
        }

        // Every launch would wait 500 s of at most 100: no fit, however far a launch is looked for.
        [Theory]
        [InlineData(1000.0, double.PositiveInfinity)]
        [InlineData(1e-6, 1e6)]
        public void AWaitThatNeverFits_EndsAtTheTryBudget(double step, double cap)
        {
            WaitPlanInput input = Plan(0.0, new[] { Grid(step), AnyLength(WaitKind.SoiHold, 0.0, 100.0) },
                new[] { Meet(1, step == 1000.0 ? 1000.0 : 1e9, 0.0, 500.0) }, cap: cap, fallback: true);
            Assert.True(Refused(input, WaitPlanSolver.BudgetSpent).Tries <= WaitPlanSolver.MaxTries);
        }

        // Both stations are met in the first leg and the way back is listed first: rung 4 is still
        // the destination's grid. A landing has no such grid.
        [Fact]
        public void TheDestinationsGrid_IsNeverTheWayBacks_NorALandings()
        {
            WaitPlanInput Of(WaitMeeting a, WaitMeeting b) => Plan(0.0, new[] { Grid(1000.0) }, new[] { a, b }, cap: 3000.0, fallback: true);
            WaitChoice c = Solve(Of(Meet(0, 1000.0, 5.0, role: WaitRole.Return), Meet(0, 1000.0, 5.0, 400.0, WaitRole.Destination)), 1000.0, out double ut);
            Assert.True(c.OnDestinationGrid);
            Assert.Equal(1600.0, ut);
            Assert.Equal(0.0, c.Errors[1]);
            Refused(Plan(0.0, new[] { Grid(1000.0) }, new[] { Meet(0, 1000.0, 5.0, 400.0, kind: WaitObject.BodyRotation) }, cap: 3000.0, fallback: true),
                WaitPlanSolver.NoFit);
        }

        [Fact]
        public void TheSameInputs_GiveTheSameBits()
        {
            WaitChoice a = Solve(ToC(DepotC, SecondCoast, 1024, 30), 249000.0, out double utA);
            WaitChoice b = Solve(ToC(DepotC, SecondCoast, 1024, 30), 249000.0, out double utB);
            Assert.Equal(utA, utB);
            Assert.Equal(a.Steps, b.Steps);
            Assert.Equal(a.Errors, b.Errors);
            Assert.Equal(a.Tries, b.Tries);
        }
    }
}
