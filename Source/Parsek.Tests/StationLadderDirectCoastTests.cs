using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The direct hop of the station ladder's rung 2 (docs/dev/plans/plan-route-destination-lock.md
    /// step 5): extra whole laps of a transfer whose recorded coast is under one lap, flown while
    /// the recorded clock waits at one instant inside the coast. The finder with each refusal, the
    /// lap choice, the clock with its coast lead, and the worked flight of the plan (Station A
    /// 1957.13 s, transfer 1925.67 s, Station B 1894.8 s). Pure, no fixture.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderDirectCoastTests : IDisposable
    {
        private const double Mu = StationMeetingPointTests.KerbinMu;
        private const double KerbinR = 600000.0;
        internal const double UndockUT = 1056.6, MeetingUT = 2214.0, DockUT = 2693.0, SpanS = DockUT - UndockUT;
        internal const double TA = 1957.13, TB = 1894.8, TolB = TB * 3.0 / 360.0;
        internal const double TransferSma = 692245.83, TransferEcc = 0.018;
        private readonly List<string> logLines = new List<string>();

        public StationLadderDirectCoastTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        internal static double LapOf(double sma) => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / Mu);

        internal static OrbitSegment Seg(double start, double end, double sma = TransferSma, double ecc = TransferEcc,
            string body = "Kerbin", bool predicted = false)
        {
            return new OrbitSegment
            {
                startUT = start, endUT = end, bodyName = body, semiMajorAxis = sma, eccentricity = ecc,
                inclination = 0.2, longitudeOfAscendingNode = 12.0, argumentOfPeriapsis = 40.0,
                meanAnomalyAtEpoch = 2.9, epoch = 1171.0, isPredicted = predicted,
            };
        }

        internal static BodyOrbitLimits Kerbin()
        {
            return new BodyOrbitLimits
            {
                BodyName = "Kerbin", Radius = KerbinR, GravParameter = Mu,
                HasAtmosphere = true, AtmosphereDepth = 70000.0, SoiRadius = 84159286.0,
                Moons = new[]
                {
                    new MoonBand { Name = "Mun", PeriapsisRadius = 12e6, ApoapsisRadius = 12e6, SoiRadius = 2429559.0 },
                    new MoonBand { Name = "Minmus", PeriapsisRadius = 47e6, ApoapsisRadius = 47e6, SoiRadius = 2247428.0 },
                },
            };
        }

        private static DirectCoastQuery Query(params OrbitSegment[] segments)
        {
            return new DirectCoastQuery
            {
                Segments = segments, UndockUT = UndockUT, MeetingUT = MeetingUT,
                DockEventUTs = new[] { UndockUT, DockUT }, StationBody = "Kerbin", Limits = Kerbin(),
                OriginPeriodSeconds = TA, OriginToleranceSeconds = TA * 3.0 / 360.0,
                DestinationPeriodSeconds = TB, DestinationToleranceSeconds = TolB, SpanSeconds = SpanS,
            };
        }

        private static StationLadderCoast Find(DirectCoastQuery q) => Find(q, out _);

        private static StationLadderCoast Find(DirectCoastQuery q, out DirectCoastRefusal refusal)
            => StationLadderCoast.FromDirect(q, out refusal, out _);

        private static DirectCoastRefusal Refused(DirectCoastQuery q)
        {
            Assert.Null(StationLadderCoast.FromDirect(q, out DirectCoastRefusal refusal, out string detail));
            if (refusal != DirectCoastRefusal.NoRailsCoast && refusal != DirectCoastRefusal.UnusableInput)
                Assert.Contains(refusal.ToString(), detail);
            return refusal;
        }

        private static PhaseConstraint Station(StationRole role, double period, double bias, double tolerance, uint pid)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = MeetingUT - UndockUT, AnchorVesselPid = pid,
                StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance,
                Role = role,
            };
        }

        internal static List<PhaseConstraint> Pair(double biasD, double tolD = TolB)
        {
            return new List<PhaseConstraint>
            {
                Station(StationRole.Destination, TB, biasD, tolD, 200u),
                Station(StationRole.Origin, TA, 0.0, TA * 3.0 / 360.0, 100u),
            };
        }

        internal static StationLadderCoast Direct(double lap = 1925.67) => new StationLadderCoast
        {
            StartUT = 1171.0, EndUT = 2043.0, PeriodSeconds = lap, RecordedLaps = 0, SpanSeconds = SpanS, HoldUT = 1607.0,
        };

        internal static MissionRelaunchSchedule Build(
            List<PhaseConstraint> constraints, StationLadderCoast coast, double floor = 7360.0,
            StationLadderBase ladderBase = default, IReadOnlyList<StationCommittedLaunch> committed = null)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, UndockUT, floor, null, out MissionRelaunchSchedule s,
                SpanS, committedLaunches: committed, ladderBase: ladderBase, ladderTag: "m-direct",
                ladderCoast: coast));
            Assert.True(s.IsStationLadder);
            return s;
        }

        // A run already under way with 29 extra laps (a base keeps the laps it was saved with): no
        // orbit pair here gives a new launch more than two.
        private static MissionRelaunchSchedule LongRun()
            => Build(Pair(0.0), Direct(), ladderBase: new StationLadderBase
            {
                Set = true, Cycle = 0, LaunchUT = UndockUT + 16 * TA, Rung = 2, Laps = 29,
            });

        internal static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        // ---------------- the finder ----------------

        [Fact]
        public void TheCoastBetweenTheBurns_IsFound_AndHeldInItsMiddle()
        {
            StationLadderCoast c = Find(Query(Seg(1171.0, 2043.0)), out DirectCoastRefusal refusal);
            Assert.Equal(DirectCoastRefusal.None, refusal);
            Assert.Equal(1171.0, c.StartUT);
            Assert.Equal(2043.0, c.EndUT);
            Assert.Equal(1607.0, c.HoldUT);
            Assert.True(c.HoldsClock);
            Assert.Equal(0, c.RecordedLaps);
            Assert.Equal(0, c.MinExtraLaps);
            Assert.Equal(30, c.MaxExtraLaps);
            Assert.Equal(SpanS, c.SpanSeconds);
            Assert.InRange(c.PeriodSeconds, 1925.4, 1925.8);
            Assert.EndsWith("recorded=0 extra=0..30 hold=1607.00", c.ToString());
        }

        [Fact]
        public void NoRailsCoast_IsRefused()
        {
            Assert.Equal(DirectCoastRefusal.NoRailsCoast, Refused(Query()));
            var none = Query();
            none.Segments = null;
            Assert.Equal(DirectCoastRefusal.NoRailsCoast, Refused(none));
            Assert.Equal(DirectCoastRefusal.NoRailsCoast, Refused(Query(Seg(1171.0, 2043.0, predicted: true))));
            // On rails only docked at the start station, or after the meeting.
            Assert.Equal(DirectCoastRefusal.NoRailsCoast, Refused(Query(Seg(300.0, 1000.0), Seg(2300.0, 2600.0))));
        }

        [Fact]
        public void UnusableInput_IsRefused()
        {
            DirectCoastQuery q = Query(Seg(1171.0, 2043.0));
            q.UndockUT = double.NaN;
            Assert.Equal(DirectCoastRefusal.UnusableInput, Refused(q));
            q = Query(Seg(1171.0, 2043.0));
            q.Limits = null;
            Assert.Equal(DirectCoastRefusal.UnusableInput, Refused(q));
            q = Query(Seg(1171.0, 2043.0));
            q.DestinationPeriodSeconds = 0.0;
            Assert.Equal(DirectCoastRefusal.UnusableInput, Refused(q));
            q = Query(Seg(1171.0, 2043.0));
            q.MeetingUT = UndockUT;
            Assert.Equal(DirectCoastRefusal.UnusableInput, Refused(q));
        }

        [Theory]
        [InlineData(TransferSma, TransferEcc, "None")]
        [InlineData(-900000.0, 1.8, "OpenOrbit")]
        [InlineData(TransferSma, 1.0, "OpenOrbit")]
        [InlineData(double.NaN, 0.0, "OpenOrbit")]
        [InlineData(692000.0, 0.0325, "PeriapsisTooLow")]  // 69.5 km
        [InlineData(692000.0, 0.0315, "None")]             // 70.2 km
        [InlineData(692000.0, 0.2, "PeriapsisTooLow")]     // underground
        [InlineData(5000000.0, 0.9, "PeriapsisTooLow")]
        [InlineData(5000000.0, 0.8, "None")]               // 9.0 Mm, under the Mun's reach
        [InlineData(5500000.0, 0.8, "CrossesMoon")]        // 9.9 Mm
        [InlineData(20000000.0, 0.0, "None")]              // between the moons
        [InlineData(45000000.0, 0.0, "CrossesMoon")]
        [InlineData(84159286.0, 0.0, "ApoapsisLeavesSphere")]
        [InlineData(60000000.0, 0.5, "ApoapsisLeavesSphere")]
        public void TheWholeOrbitMustBeFlyable(double sma, double ecc, string expected)
        {
            Assert.Equal(expected, StationLadderCoast.JudgeWholeOrbit(Kerbin(), sma, ecc).ToString());
        }

        [Fact]
        public void TheWholeOrbit_AirlessBodyAndUnknownFacts()
        {
            var mun = new BodyOrbitLimits { BodyName = "Mun", Radius = 200000.0, GravParameter = 6.5138398e10, SoiRadius = 2429559.0 };
            Assert.Equal(DirectCoastRefusal.None, StationLadderCoast.JudgeWholeOrbit(mun, 210000.0, 0.01));
            Assert.Equal(DirectCoastRefusal.PeriapsisTooLow, StationLadderCoast.JudgeWholeOrbit(mun, 210000.0, 0.06));
            BodyOrbitLimits k = Kerbin();
            k.SoiRadius = double.PositiveInfinity; // the root body
            k.Moons = null;
            Assert.Equal(DirectCoastRefusal.None, StationLadderCoast.JudgeWholeOrbit(k, 45000000.0, 0.0));
            k.SoiRadius = double.NaN;
            Assert.Equal(DirectCoastRefusal.ApoapsisLeavesSphere, StationLadderCoast.JudgeWholeOrbit(k, TransferSma, 0.0));
            k = Kerbin();
            k.AtmosphereDepth = double.NaN;
            Assert.Equal(DirectCoastRefusal.PeriapsisTooLow, StationLadderCoast.JudgeWholeOrbit(k, TransferSma, 0.0));
            k = Kerbin();
            k.Moons[0].SoiRadius = double.NaN;
            Assert.Equal(DirectCoastRefusal.CrossesMoon, StationLadderCoast.JudgeWholeOrbit(k, TransferSma, 0.0));
        }

        // The finder asks the whole-orbit question, not only the flown arc.
        [Fact]
        public void ACoastWhoseOrbitCannotBeFlownWhole_IsRefused()
        {
            Assert.Equal(DirectCoastRefusal.OpenOrbit, Refused(Query(Seg(1171.0, 2043.0, -900000.0, 1.8))));
            Assert.Equal(DirectCoastRefusal.PeriapsisTooLow, Refused(Query(Seg(1171.0, 2043.0, 692000.0, 0.05))));
            Assert.Equal(DirectCoastRefusal.CrossesMoon, Refused(Query(Seg(1171.0, 2043.0, 5500000.0, 0.8))));
            Assert.Equal(DirectCoastRefusal.ApoapsisLeavesSphere, Refused(Query(Seg(1171.0, 2043.0, 60000000.0, 0.5))));
        }

        [Fact]
        public void ACoastRoundAnotherBody_IsRefused()
        {
            Assert.Equal(DirectCoastRefusal.OtherBody, Refused(Query(Seg(1171.0, 2043.0, body: "Mun"))));
            DirectCoastQuery q = Query(Seg(1171.0, 2043.0));
            q.StationBody = null; // the two stations do not share a body, so no limits were read
            q.Limits = null;
            Assert.Null(Find(q, out DirectCoastRefusal refusal));
            Assert.Equal(DirectCoastRefusal.OtherBody, refusal);
        }

        [Fact]
        public void ACoastWhoseLapsDoNotMoveTheArrival_IsRefused()
        {
            // 30 laps of this step are 15 s against the 15.79 s tolerance, then 16.5 s.
            double SmaOf(double lap) => Math.Pow(Mu * lap * lap / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);
            Assert.Equal(DirectCoastRefusal.LapsDoNotHelp, Refused(Query(Seg(1171.0, 2043.0, SmaOf(TB + 0.50)))));
            Assert.NotNull(Find(Query(Seg(1171.0, 2043.0, SmaOf(TB + 0.55)))));
            Assert.NotNull(Find(Query(Seg(1171.0, 2043.0, SmaOf(TB - 0.55)))));
            Assert.True(StationLadder.LapsMoveTheArrival(100.5, 100.0, 15.0));
            Assert.False(StationLadder.LapsMoveTheArrival(100.4, 100.0, 15.0));
            Assert.False(StationLadder.LapsMoveTheArrival(200.0, 100.0, 15.0));
            Assert.False(StationLadder.LapsMoveTheArrival(100.5, double.NaN, 15.0));
        }

        [Fact]
        public void ACoastOutsideTheHop_IsRefused()
        {
            Assert.Equal(DirectCoastRefusal.StartsBeforeUndock, Refused(Query(Seg(1000.0, 2043.0))));
            Assert.NotNull(Find(Query(Seg(UndockUT, 2043.0))));
            Assert.Equal(DirectCoastRefusal.EndsAfterMeeting, Refused(Query(Seg(1171.0, 2300.0))));
            Assert.NotNull(Find(Query(Seg(1171.0, MeetingUT))));
            DirectCoastQuery q = Query(Seg(1171.0, 2043.0));
            q.DockEventUTs = new[] { UndockUT, 1500.0, DockUT };
            Assert.Equal(DirectCoastRefusal.DockInside, Refused(q));
            q.DockEventUTs = new[] { UndockUT, 1171.0, 2043.0 }; // at its ends
            Assert.NotNull(Find(q));
            q.DockEventUTs = null;
            Assert.NotNull(Find(q));
        }

        [Fact]
        public void AWholeRecordedLap_IsNotADirectCoast()
        {
            DirectCoastQuery q = Query(Seg(1171.0, 1171.0 + LapOf(TransferSma)));
            q.MeetingUT = 9000.0;
            q.DockEventUTs = null;
            Assert.Equal(DirectCoastRefusal.WholeLapRecorded, Refused(q));
            q = Query(Seg(1171.0, 1171.0 + LapOf(TransferSma) - 1.0));
            q.MeetingUT = 9000.0;
            q.DockEventUTs = null;
            Assert.NotNull(Find(q));
        }

        [Fact]
        public void PiecesOfOneOrbit_AreOneCoast_HeldInsideAPiece()
        {
            StationLadderCoast c = Find(Query(Seg(1171.0, 1500.0), Seg(1500.0, 1580.0), Seg(1590.0, 2043.0)));
            Assert.Equal(1171.0, c.StartUT);
            Assert.Equal(2043.0, c.EndUT);
            Assert.Equal(1607.0, c.HoldUT);
            // The middle falls in the gap: the middle of the longest piece, on that piece's lap.
            c = Find(Query(Seg(1171.0, 1550.0), Seg(1650.0, 2043.0, TransferSma * 1.0005)));
            Assert.Equal(0.5 * (1650.0 + 2043.0), c.HoldUT);
            Assert.Equal(LapOf(TransferSma * 1.0005), c.PeriodSeconds, 6);
            // Two laps' worth of two orbits a little apart are two coasts, and so are the pieces
            // on either side of a dock.
            c = Find(Query(Seg(1171.0, 1500.0), Seg(1500.0, 2043.0, TransferSma * 1.002)));
            Assert.Equal(1500.0, c.StartUT);
            DirectCoastQuery q = Query(Seg(1171.0, 1500.0), Seg(1600.0, 2043.0));
            q.DockEventUTs = new[] { UndockUT, 1550.0, DockUT };
            Assert.Equal(1600.0, Find(q).StartUT);
            // The docked stretch before the undock is not part of the coast after it.
            Assert.Equal(1060.0, Find(Query(Seg(300.0, 1050.0), Seg(1060.0, 2043.0))).StartUT);
        }

        [Fact]
        public void TheLatestUsefulCoastIsTaken_ATransferBeforeTheStartStationsOwnOrbit()
        {
            const double smaA = 699745.83, smaB = 684745.83;
            // On A's orbit, the transfer, beside B.
            StationLadderCoast c = Find(Query(Seg(1060.0, 1140.0, smaA, 0.01), Seg(1171.0, 2043.0), Seg(2130.0, 2200.0, smaB, 0.01)));
            Assert.Equal(1171.0, c.StartUT);
            // Two transfers: the later one.
            c = Find(Query(Seg(1171.0, 1500.0), Seg(1560.0, 2043.0, 690000.0)));
            Assert.Equal(1560.0, c.StartUT);
            // Waiting on A's own orbit after the transfer still loses to it; alone it is taken.
            c = Find(Query(Seg(1171.0, 1500.0), Seg(1560.0, 2043.0, smaA, 0.01)));
            Assert.Equal(1171.0, c.StartUT);
            Assert.Equal(1060.0, Find(Query(Seg(1060.0, 1140.0, smaA, 0.01))).StartUT);
            // Every rejected coast is named; the reason is the latest one's.
            Assert.Null(StationLadderCoast.FromDirect(
                Query(Seg(1171.0, 1500.0, 692000.0, 0.05), Seg(2130.0, 2200.0, TransferSma, 1.0)),
                out DirectCoastRefusal refusal, out string detail));
            Assert.Equal(DirectCoastRefusal.OpenOrbit, refusal);
            Assert.Equal("1171.00..1500.00 PeriapsisTooLow, 2130.00..2200.00 OpenOrbit", detail);
        }

        // ---------------- the launch ----------------

        // The plan's flight, Station B as saved and put 53 degrees back; without laps both fly at
        // once, timed to B alone.
        [Theory]
        [InlineData(0.0, 59770.50, 1, 6.0, 63332.57, 8635.80, 10272.2)]
        [InlineData(53.0, 8885.12, 1, 1.2, 12447.19, 8914.76, 10551.2)]
        public void WorkedFlight(double degreesBack, double launch, long laps, double error, double dock,
            double rung4Launch, double rung4Dock)
        {
            double bias = -degreesBack / 360.0 * TB;
            var s = Build(Pair(bias), Direct());
            LadderLaunch l = Get(s, 0);
            Assert.Equal(2, l.Rung);
            Assert.Equal(StationLadderGrid.Origin, l.Grid);
            Assert.Equal(laps, l.Laps);
            Assert.Equal(launch, l.LaunchUT, 2);
            Assert.Equal(error, l.DestinationErrorSeconds, 1);
            Assert.Equal(laps * 1925.67, s.LadderExtraSeconds(0), 6);
            Assert.Equal(dock, l.LaunchUT + SpanS + s.LadderEventShiftSeconds(l, DockUT), 1);
            // The next run comes due when this longer one has ended.
            Assert.Equal(l.LaunchUT + SpanS + laps * 1925.67, Get(s, 1).DueUT, 6);

            LadderLaunch r4 = Get(Build(Pair(bias), null), 0);
            Assert.Equal(4, r4.Rung);
            Assert.Equal(rung4Launch, r4.LaunchUT, 2);
            Assert.Equal(rung4Dock, r4.LaunchUT + SpanS, 1);
        }

        [Fact]
        public void NoLapIsEverTakenAway()
        {
            // One lap fewer would meet B at the first launch; the coast has none to give.
            double bias = -(4 * TA - 1925.67) % TB;
            LadderLaunch l = Get(Build(Pair(bias, tolD: 1.0), Direct()), 0);
            Assert.True(l.Laps >= 0, "laps " + l.Laps);
            var whole = Direct();
            whole.RecordedLaps = 2;
            Assert.Equal(-1, Get(Build(Pair(bias, tolD: 1.0), whole), 0).Laps);
        }

        [Fact]
        public void TheReturnDock_IsStrictWithExtraLapsToo()
        {
            // The one extra lap puts the return 1925.67 s later, so Station A must stand there.
            double bias = -53.0 / 360.0 * TB;
            double Moved(long n) => MissionPeriodicity.SignedPhaseWrap(n * 1925.67, TA);
            var met = Pair(bias);
            met.Add(Station(StationRole.Return, TA, bias: -Moved(1), tolerance: 5.0, pid: 100u));
            Assert.Equal(1, Get(Build(met, Direct()), 0).Laps);
            var missed = Pair(bias);
            missed.Add(Station(StationRole.Return, TA, bias: 0.0, tolerance: 5.0, pid: 100u));
            Assert.NotEqual(8885.12, Get(Build(missed, Direct()), 0).LaunchUT, 1);
        }

        // ---------------- the rule ----------------

        [Fact]
        public void ThePreference_IsOneComparison()
        {
            LadderCandidate C(double ut, long laps, double lap = 100.0)
                => new LadderCandidate { LaunchUT = ut, Laps = laps, ExtraSeconds = laps * lap };
            const LadderLaunchRule launch = LadderLaunchRule.EarliestLaunch, soonest = LadderLaunchRule.DocksSoonest;
            Assert.Equal(soonest, StationLadder.LaunchRule);
            Assert.True(StationLadder.IsPreferred(launch, C(10, 9), C(20, 0)));
            Assert.False(StationLadder.IsPreferred(soonest, C(10, 9), C(20, 0)));
            Assert.True(StationLadder.IsPreferred(soonest, C(20, 0), C(10, 9)));
            Assert.True(StationLadder.IsPreferred(launch, C(10, 0), C(10, -1)));
            // A lap left out counts like a lap added, though that run docks a lap sooner.
            Assert.True(StationLadder.IsPreferred(soonest, C(10, 0), C(10, -1)));
            Assert.True(StationLadder.IsPreferred(soonest, C(20, 0), C(10, -1)));
            Assert.True(StationLadder.IsPreferred(soonest, C(10, -1), C(10, 1)));
            Assert.True(StationLadder.IsPreferred(launch, C(10, -1), C(10, 1)));
            Assert.True(StationLadder.IsPreferred(launch, C(10, 1), C(10, -2)));
            Assert.True(StationLadder.IsPreferred(soonest, C(10, 1, 10.0), C(20, 0)));         // both at 20: launch
            foreach (LadderLaunchRule rule in new[] { launch, soonest })
                Assert.False(StationLadder.IsPreferred(rule, C(10, 1), C(10, 1)));
        }

        // Both rules against an exhaustive search: the cap must hold a good launch, the best one may
        // stand after it, and the scan's early stop must not cost it.
        [Theory]
        [InlineData(0, 0.0)]
        [InlineData(1, 0.0)]
        [InlineData(0, -700.0)]
        [InlineData(1, -700.0)]
        [InlineData(1, 431.0)]
        [InlineData(1, 1200.0)]
        public void TheScan_TakesTheRulesBest(int ruleValue, double bias)
        {
            var rule = (LadderLaunchRule)ruleValue;
            foreach (long recorded in new long[] { 0, 3 })
            {
                StationLadderCoast coast = Direct();
                coast.RecordedLaps = recorded;
                Assert.True(StationLadder.TryBuildInput(Pair(bias), UndockUT, "m", out StationLadderInput input, coast));
                Assert.Equal(StationLadder.LaunchRule, input.Rule);
                input.Rule = rule;
                LadderLaunch got = Get(new MissionRelaunchSchedule(input, 7360.0, SpanS, default, null), 0);

                LadderCandidate? best = null;
                bool goodInCap = false;
                for (long k = 4; UndockUT + k * TA <= 7360.0 + 43200.0 + 30 * 1925.67; k++)
                    for (long n = recorded > 0 ? 1 - recorded : 0; n <= 30; n++)
                    {
                        double e = (k * TA + n * 1925.67 + bias) % TB;
                        if (e < 0) e += TB;
                        var c = new LadderCandidate { LaunchUT = UndockUT + k * TA, Laps = n, ExtraSeconds = n * 1925.67 };
                        if (Math.Min(e, TB - e) > TolB)
                            continue;
                        goodInCap |= c.LaunchUT <= 7360.0 + 43200.0;
                        if (!best.HasValue || StationLadder.IsPreferred(rule, c, best.Value))
                            best = c;
                    }
                Assert.True(goodInCap);
                Assert.Equal(best.Value.Laps == 0 ? 1 : 2, got.Rung);
                Assert.Equal(best.Value.LaunchUT, got.LaunchUT, 6);
                Assert.Equal(best.Value.Laps, got.Laps);
            }
        }

        // ---------------- the clock ----------------

        private static GhostPlaybackLogic.SpanLoopFrame Frame(MissionRelaunchSchedule s, double ut)
            => GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(ut, s.FirstLaunchUT, UndockUT, SpanS, s, null, 0.0);

        [Fact]
        public void TheTimingEntry_CarriesTheHeldInstant()
        {
            var s = LongRun();
            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry t));
            Assert.Equal(1607.0, t.Inserts[0].AtUT);
            Assert.True(t.Inserts[0].Holds);
            Assert.Equal(1925.67, t.Inserts[0].LapSeconds);
            Assert.Equal(29 * 1925.67, GhostPlaybackLogic.TotalInsertLength(t.Inserts), 6);
            Assert.Equal(29, t.KeptRevs);
            Assert.Null(t.Cuts);
            Assert.Equal(SpanS + 29 * 1925.67, t.EffectiveSpanSeconds, 6);
            Assert.True(t.WithinTolerance);
        }

        // Lane LSD-12's numbers: launch 8885.12, held 9435 to 11361, and at UT 10400 965 s round.
        [Fact]
        public void TheClock_WaitsInTheCoast_AndTheLeadCountsTheLap()
        {
            var s = Build(Pair(-53.0 / 360.0 * TB), Direct());
            double launch = Get(s, 0).LaunchUT, ext = 1925.67;
            double holdStart = launch + (1607.0 - UndockUT), holdEnd = holdStart + ext;
            Assert.Equal(9435.5, holdStart, 1);
            Assert.Equal(11361.2, holdEnd, 1);
            Assert.Equal(964.5, Frame(s, 10400.0).CoastLeadSeconds, 1);
            Assert.Equal(1607.0, Frame(s, 10400.0).LoopUT, 9);

            GhostPlaybackLogic.SpanLoopFrame before = Frame(s, holdStart - 100.0);
            Assert.Equal(1507.0, before.LoopUT, 6);
            Assert.Equal(0.0, before.CoastLeadSeconds);
            GhostPlaybackLogic.SpanLoopFrame after = Frame(s, holdEnd + 100.0);
            Assert.Equal(1707.0, after.LoopUT, 6);
            Assert.Equal(0.0, after.CoastLeadSeconds);
            Assert.InRange(Frame(s, holdEnd - 1e-3).CoastLeadSeconds, ext - 2e-3, ext);

            // The held instant is not the tail, and the tail is the span end itself.
            Assert.False(Frame(s, 10400.0).IsInInterCycleTail);
            double end = launch + SpanS + ext;
            Assert.Equal(DockUT - 1.0, Frame(s, end - 1.0).LoopUT, 6);
            Assert.True(Frame(s, end + 1e-3).IsInInterCycleTail);
            Assert.Equal(UndockUT + SpanS, Frame(s, end + 1e-3).LoopUT); // exactly
            Assert.Equal(0.0, Frame(s, end + 1e-3).CoastLeadSeconds);
        }

        [Theory]
        [InlineData(29L)]
        [InlineData(1L)]
        public void TheClock_NeverRunsBack_AndLoopTimePlusLeadCoversEveryLaunchSecond(long laps)
        {
            var s = laps == 29 ? LongRun() : Build(Pair(-278.96), Direct());
            LadderLaunch l = Get(s, 0);
            Assert.Equal(laps, l.Laps);
            double ext = s.LadderExtraSeconds(0), last = double.MinValue;
            for (double phase = 0.0; phase < SpanS + ext + 50.0; phase += 0.37)
            {
                GhostPlaybackLogic.SpanLoopFrame f = Frame(s, l.LaunchUT + phase);
                Assert.True(f.LoopUT >= last, $"the clock ran back at phase {phase}");
                Assert.InRange(f.CoastLeadSeconds, 0.0, ext + 1e-6);
                last = f.LoopUT;
                if (f.IsInInterCycleTail)
                    continue;
                double flown = f.LoopUT + f.CoastLeadSeconds - UndockUT;
                Assert.Equal(phase, f.LoopUT > 1607.0 ? flown + ext : flown, 6);
            }
        }

        // The ship is where it would be had it flown on: the same place at the hold's start, at
        // each lap and when the recording runs on. A drawing without the lead, or step 4's repeat
        // of a recorded lap, is far off.
        [Fact]
        public void ThePlaceOnTheOrbit_IsContinuousWithTheLeadOnly()
        {
            OrbitSegment seg = Seg(1171.0, 2043.0);
            StationLadderCoast coast = Find(Query(seg));
            var s = Build(Pair(-278.96), coast);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(1, l.Laps);
            double ext = coast.PeriodSeconds;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, Mu, out var orbit));
            Vector3d Drawn(double phase, double leadScale)
            {
                GhostPlaybackLogic.SpanLoopFrame f = Frame(s, l.LaunchUT + phase);
                return orbit.GetPositionAtUT(f.LoopUT + leadScale * f.CoastLeadSeconds);
            }
            double hold = coast.HoldUT - UndockUT;
            foreach (double phase in new[] { hold - 200.0, hold, hold + 1e-6, hold + 0.3 * ext, hold + ext - 1e-6,
                hold + ext, hold + ext + 1e-6, hold + ext + 300.0 })
                Assert.True((Drawn(phase, 1.0) - orbit.GetPositionAtUT(UndockUT + phase)).magnitude < 1.0, "phase " + phase);
            double half = hold + 0.5 * ext;
            Assert.True((Drawn(half, 0.0) - orbit.GetPositionAtUT(UndockUT + half)).magnitude > 1000000.0);
            // Step 4's wrap from the coast's end less one lap lies before the undock.
            Assert.True(coast.EndUT - ext < UndockUT);
        }

        [Fact]
        public void AnEventMovesOnlyAfterTheHeldInstant()
        {
            var s = LongRun();
            double Shift(double ut) { Assert.True(s.TryGetLaunchEventShiftSeconds(0, ut, out double v)); return v; }
            Assert.Equal(0.0, Shift(1171.0));
            Assert.Equal(0.0, Shift(1606.0));
            Assert.Equal(29 * 1925.67, Shift(1608.0), 6); // before the coast's end already
            Assert.Equal(29 * 1925.67, Shift(DockUT), 6);
        }

        [Fact]
        public void TheApproachTimeline_RunsThroughTheHold()
        {
            var s = Build(Pair(-278.96), Direct());
            double launch = Get(s, 0).LaunchUT;
            GhostPlaybackLogic.LoopApproachTimeline At(double ut, double loopUT, double lead)
                => GhostPlaybackLogic.ResolveLaunchApproachTimeline(
                    new ListedLaunches(s, UndockUT, DockUT), ut, UndockUT, DockUT, loopUT, lead);
            GhostPlaybackLogic.SpanLoopFrame f = Frame(s, 10400.0);
            GhostPlaybackLogic.LoopApproachTimeline t = At(10400.0, f.LoopUT, f.CoastLeadSeconds);
            Assert.True(t.Active);
            Assert.True(t.HoldsBetween(double.NegativeInfinity, double.PositiveInfinity));
            foreach (double ut in new[] { UndockUT, 1500.0, 1606.9, 1607.1, 2043.0, MeetingUT, DockUT })
            {
                Assert.Equal(ut < 1607.0 ? ut : ut + 1925.67, t.ToTimelineUT(ut), 6);
                Assert.Equal(ut, t.ToRecordedUT(t.ToTimelineUT(ut)), 6);
                Assert.Equal(0.0, t.CoastLeadAt(t.ToTimelineUT(ut)));
            }
            Assert.Equal(1607.0, t.ToRecordedUT(1607.0 + 700.0), 6);
            Assert.Equal(700.0, t.CoastLeadAt(1607.0 + 700.0), 6);
            // Another instant of the same hold has the same loop time: only the lead tells.
            Assert.False(At(10400.0, f.LoopUT, 0.0).Active);
            Assert.False(At(10400.0, f.LoopUT, f.CoastLeadSeconds + 1.0).Active);
        }

        // What the map needs: live time less the drawn orbit instant is one number for the whole
        // hold and after it, so an icon gliding at that shift does not jump.
        [Fact]
        public void LiveTimeLessTheDrawnInstant_IsConstantFromLaunchThroughTheHold_AndAgainAfterIt()
        {
            var s = Build(Pair(-278.96), Direct());
            double Shift(double ut) { var f = Frame(s, ut); return ut - (f.LoopUT + f.CoastLeadSeconds); }
            Assert.Equal(Shift(9000.0), Shift(9500.0), 6);
            Assert.Equal(Shift(9500.0), Shift(11300.0), 6);
            Assert.Equal(Shift(11300.0) + 1925.67, Shift(11400.0), 6);
        }

        // ---------------- rebuilds ----------------

        [Fact]
        public void AnAnnouncedRun_IsReleasedWhenTheCoastsLapChanged()
        {
            double bias = -270.0; // one extra lap on both of the first two runs
            var a = Build(Pair(bias), Direct());
            LadderLaunch first = Get(a, 0), second = Get(a, 1);
            Assert.NotEqual(0, second.Laps);
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = first.LaunchUT, Rung = first.Rung, Laps = first.Laps };
            Assert.Equal(LadderLaunchSource.Commitment,
                Get(Build(Pair(bias), Direct(), ladderBase: b, committed: a.ResolvedStationLaunches), 1).Source);
            var trimmed = Build(Pair(bias, tolD: 200.0), Direct(lap: 1925.70), ladderBase: b, committed: a.ResolvedStationLaunches);
            Assert.Equal(LadderLaunchSource.Scan, Get(trimmed, 1).Source);
            Assert.Contains(logLines, x => x.Contains("commitment released")
                && x.Contains("announced on a coast lap of 1925.67s, now 1925.70s"));
            // A pin from the save does not know its lap and is judged by the stations alone.
            List<StationCommittedLaunch> saved = a.ResolvedStationLaunches.ToList();
            StationCommittedLaunch p = saved[1];
            p.CoastLapSeconds = 0.0;
            saved[1] = p;
            Assert.Equal(LadderLaunchSource.Commitment,
                Get(Build(Pair(bias), Direct(), ladderBase: b, committed: saved), 1).Source);
        }
    }
}
