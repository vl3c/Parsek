using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using N = Parsek.Tests.StationLadderNextStationTests;

namespace Parsek.Tests
{
    /// <summary>When two stations line up again, in closed form, against stepping lap by lap.</summary>
    public class StationLineUpTests
    {
        private static double Error(long k, double lap, double period, double offset)
            => PhaseGrid.SignedWrap(k * lap + offset, period);

        [Fact]
        public void TheFirstStep_IsTheOneSteppingFinds()
        {
            var random = new Random(20261224);
            int found = 0, late = 0;
            for (int i = 0; i < 4000; i++)
            {
                double period = 1800.0 + 3000.0 * random.NextDouble();
                // Every kind of pair: shorter, longer, almost equal, almost a whole multiple.
                double lap = i % 4 == 0 ? period * (1.0 + 2e-3 * (random.NextDouble() - 0.5))
                    : i % 4 == 1 ? period * (1 + random.Next(4)) / (1 + random.Next(4)) + random.NextDouble() - 0.5
                    : 200.0 + 9000.0 * random.NextDouble();
                double offset = (random.NextDouble() - 0.5) * 1e6, tolerance = 0.5 + 20.0 * random.NextDouble();
                long from = random.Next(-2000, 200000);
                long k = StationLineUp.FirstStep(from, lap, period, offset, tolerance);
                long want = from;
                while (want < from + 20000 && !(Math.Abs(Error(want, lap, period, offset)) <= tolerance - 1e-6))
                    want++;
                if (want == from + 20000)
                {
                    Assert.True(k == StationLineUp.Never || k >= want, "case " + i + ": " + k + " before " + want);
                    continue;
                }
                found++;
                late += want > from + 100 ? 1 : 0;
                // On the tolerance's very edge the two sums may differ in the last digit.
                Assert.True(k == want || Math.Abs(Math.Abs(Error(Math.Min(k, want), lap, period, offset)) - tolerance + 1e-6) < 1e-6,
                    "case " + i + ": " + k + " for " + want);
                Assert.InRange(Math.Abs(Error(k, lap, period, offset)), 0.0, tolerance);
            }
            Assert.True(found > 3000 && late > 100, found + " " + late);
        }

        // catches: a longest wait shorter than one that happens (the loop would stand still past the
        // limit) or far longer (a loop that lines up in time would be refused).
        [Fact]
        public void TheLongestWait_IsNeverExceeded_AndIsMetClosely()
        {
            var random = new Random(7);
            for (int i = 0; i < 60; i++)
            {
                double period = 1800.0 + 2000.0 * random.NextDouble(), lap = 1800.0 + 2000.0 * random.NextDouble();
                double tolerance = period / 120.0;
                double longest = StationLineUp.LongestWaitSeconds(lap, period, tolerance);
                Assert.True(longest < 1e9);
                double seen = 0.0;
                long k = 0;
                for (int n = 0; n < 4000; n++)
                {
                    long next = StationLineUp.FirstStep(k, lap, period, 0.0, tolerance);
                    seen = Math.Max(seen, (next - k + 1) * lap);
                    k = next + 1;
                }
                Assert.InRange(seen, 0.4 * longest, longest + 1e-3);
            }
        }

        [Fact]
        public void StationsThatNeverLineUp_AreSaidToNever()
        {
            // The same lap, half a lap apart; and three laps of one in two of the other.
            Assert.Equal(StationLineUp.Never, StationLineUp.FirstStep(0, 2000.0, 2000.0, 900.0, 5.0));
            Assert.Equal(StationLineUp.Never, StationLineUp.FirstStep(5, 2000.0, 3000.0, 400.0, 5.0));
            Assert.Equal(5L, StationLineUp.FirstStep(5, 2000.0, 2000.0, 4.0, 5.0));
            Assert.True(double.IsPositiveInfinity(StationLineUp.LongestWaitSeconds(2000.0, 3000.0, 5.0)));
            // Also with the same lap, or two laps in one: lined up now is not lined up again.
            Assert.True(double.IsPositiveInfinity(StationLineUp.LongestWaitSeconds(2000.0, 2000.0, 5.0)));
            Assert.True(double.IsPositiveInfinity(StationLineUp.LongestWaitSeconds(4000.0, 2000.0, 5.0)));
            Assert.Equal(StationLineUp.Never, StationLineUp.FirstStep(0, double.NaN, 2000.0, 0.0, 5.0));
            Assert.Equal(StationLineUp.Never, StationLineUp.FirstStep(0, 2000.0, 2000.0, 0.0, 0.0));
        }

        [Fact]
        public void TheClosestStep_IsTheOneSteppingFinds()
        {
            var random = new Random(1224);
            int late = 0;
            for (int i = 0; i < 2000; i++)
            {
                double period = 1800.0 + 3000.0 * random.NextDouble();
                // Mostly the pairs that hardly ever line up: close to a simple ratio of two laps.
                double lap = i % 4 == 0 ? 200.0 + 9000.0 * random.NextDouble()
                    : period * (1 + random.Next(7)) / (1 + random.Next(7)) + 0.02 * (random.NextDouble() - 0.5);
                double offset = (random.NextDouble() - 0.5) * 1e6;
                long from = random.Next(0, 200000), to = from + random.Next(0, 10000);
                long want = from;
                for (long s = from + 1; s <= to; s++)
                    if (Math.Abs(Error(s, lap, period, offset)) < Math.Abs(Error(want, lap, period, offset)))
                        want = s;
                late += want > from + 100 ? 1 : 0;
                long k = StationLineUp.ClosestStep(from, to, lap, period, offset);
                Assert.InRange(k, from, to);
                Assert.InRange(Math.Abs(Error(k, lap, period, offset)) - Math.Abs(Error(want, lap, period, offset)), 0.0, 1e-3);
            }
            Assert.True(late > 500, late.ToString());
        }

        // Two laps in three of the other: three places, over and over, so the earliest of the best ones.
        [Fact]
        public void OfEquallyCloseSteps_TheEarliestIsTaken()
        {
            Assert.Equal(7L, StationLineUp.ClosestStep(7, 100000, 2000.0, 2000.0, 700.0));
            Assert.Equal(2L, StationLineUp.ClosestStep(0, 100000, 2000.0, 3000.0, -900.0));
            Assert.Equal(5L, StationLineUp.ClosestStep(3, 100000, 2000.0, 3000.0, -900.0));
            Assert.Equal(StationLineUp.Never, StationLineUp.ClosestStep(5, 4, 2000.0, 3000.0, 0.0));
            Assert.Equal(StationLineUp.Never, StationLineUp.ClosestStep(0, 4, double.NaN, 3000.0, 0.0));
        }

        // catches: a search that never ends. Laps this near an exact ratio round, and a step found inside a
        // smaller error can have a larger one.
        [Theory]
        [InlineData(1757960, 2117266, 512.18713799353191, 1946.3111243428509, 1302.1076580037209)]
        [InlineData(1219, 28965, 6632.5934423285507, 3979.5560654579631, 208.542399805042)]
        public void LapsNearAnExactRatio_StillGiveAnAnswer(long from, long to, double lap, double period, double offset)
        {
            Task<long> search = Task.Run(() => StationLineUp.ClosestStep(from, to, lap, period, offset));
            Assert.True(search.Wait(20000), "it never ends");
            long k = search.Result;
            Assert.InRange(k, from, to);
            Assert.InRange(Math.Abs(Error(k, lap, period, offset)), 0.0, Math.Abs(Error(from, lap, period, offset)));
        }
    }

    /// <summary>
    /// A looped mission's launches on the station ladder (docs/dev/route-and-loop-rules.md, loops):
    /// the ship leaves the real start station, waits docked in whole laps until the stations line up
    /// as flown, never circles, and its chain follows from the loop's anchor alone. Checked on the
    /// stations of the recorded fixtures by propagating their orbits, not by the schedule's own sums.
    /// </summary>
    [Collection("Sequential")]
    public partial class StationLoopChainTests : IDisposable
    {
        private const uint PairA = 1u, PairB = 2u, PairC = 3u;
        private readonly List<string> logLines = new List<string>();

        public StationLoopChainTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionPeriodicity.SuppressLogging = false;
            VesselNameStore.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
        }

        /// <summary>One recorded flight between stations, and where they stand now.</summary>
        internal sealed class Flight
        {
            public string Name;
            public double BiasB, BiasC;
            public double UndockA, DockB, DockC = double.NaN, End, Floor;
            public OrbitSegment A, B, C;
            public StationLadderStay Stay;
            public StationLadderCoast OnToC;
            public StationRole LastRole = StationRole.Next;
            // The ship's undock from B, for the flights that change that stay (NaN: none does).
            public double UndockB = double.NaN;
            public const double Longest = StationLadder.LoopLongestWaitSeconds;

            public double Span => End - UndockA;
            public double ToleranceC => MissionPeriodicity.ComputeStationToleranceSeconds(Lap(C), double.NaN);

            private static double Lap(OrbitSegment o) => 2.0 * Math.PI
                * Math.Sqrt(Math.Pow(o.semiMajorAxis, 3) / StationMeetingPointTests.KerbinMu);

            private PhaseConstraint Station(StationRole role, OrbitSegment o, double at, uint pid, double bias = 0.0) => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = Lap(o), PhaseOffsetSeconds = at - UndockA,
                AnchorVesselPid = pid, StationLocked = true, LivePhaseBiasSeconds = bias, Role = role,
                StationToleranceSeconds = MissionPeriodicity.ComputeStationToleranceSeconds(Lap(o), double.NaN),
            };

            public List<PhaseConstraint> Constraints()
            {
                var c = new List<PhaseConstraint>
                {
                    Station(StationRole.Destination, B, DockB, PairB, BiasB), Station(StationRole.Origin, A, UndockA, PairA),
                };
                if (!double.IsNaN(DockC))
                    c.Add(Station(LastRole, C, DockC, LastRole == StationRole.Return ? PairA : PairC, BiasC));
                return c;
            }

            public MissionRelaunchSchedule Build(
                double spacing = 0.0, IReadOnlyList<StationCommittedLaunch> pins = null, double now = double.NaN)
            {
                MissionRelaunchSchedule s = StationLadder.TryBuildLoopSchedule(Constraints(), UndockA, Floor,
                    Math.Max(spacing, Span), "loop", out string reason, Stay, OnToC, pins, now,
                    undocks: double.IsNaN(UndockB) ? null : new[] { StationUndock.Of(DockB, UndockB, Span, null) });
                Assert.True(s != null, Name + ": " + reason);
                return s;
            }
        }

        private static Vector3d At(OrbitSegment o, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                o, StationMeetingPointTests.KerbinMu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        // Lane LSD-6's leg: Station A 471.57 to Station B 633.95, on almost the same orbit.
        private static Flight Pair()
        {
            F.Loaded f = F.Load();
            return new Flight
            {
                Name = "bdock-redock-transfer-recorded", UndockA = 471.57, DockB = F.FirstBDockUT, End = 633.95, Floor = 4201.57,
                A = f.Source.Live[F.StationAPid].Elements, B = f.Source.Live[F.StationBPid].Elements,
            };
        }

        // Lane LSD-18's flight: A 471.6, B 646.25 for two whole laps on rails, C 8806.99.
        private static Flight Trio(bool goesOn, bool withCoast = true)
        {
            ConfigNode tree = Assert.Single(FixtureCorpus.ScenarioNode(System.IO.Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), RouteThreeStationStayLaneTests.Fixture)).GetNodes("RECORDING_TREE"));
            F.Loaded f = F.Load(RouteThreeStationStayLaneTests.Fixture, tree.GetValue("id"));
            List<BranchPoint> docks = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock).OrderBy(b => b.UT).ToList();
            double undockA = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock).Min(b => b.UT);
            var flight = new Flight
            {
                Name = goesOn ? "station-trio-recorded" : "station-trio-recorded, A to B",
                UndockA = undockA, DockB = docks[1].UT, End = docks[1].UT, Floor = 16870.0,
                A = f.Source.Live[2710512000u].Elements, B = f.Source.Live[2710513000u].Elements,
            };
            if (!goesOn)
                return flight;
            flight.C = f.Source.Live[2710514000u].Elements;
            flight.DockC = flight.End = docks[2].UT;
            // The wait at B and the coast to C as the route of lane LSD-18 reads them.
            flight.Stay = new StationLadderStay
            {
                StationPid = PairB, StartUT = 653.43, EndUT = 6523.49, LapSeconds = 1957.35, SpanSeconds = flight.Span,
            };
            if (withCoast)
                flight.OnToC = new StationLadderCoast
                {
                    StartUT = 6614.63, EndUT = 8552.49, PeriodSeconds = 1959.87, HoldUT = 7583.56, SpanSeconds = flight.Span,
                };
            return flight;
        }

        // The plan's made-up stations (150 km and lower), on round orbits; or tilted and stretched.
        private static Flight MadeUp(bool tilted, bool back)
        {
            OrbitSegment Orbit(double lap, double phase, double inclination, double e) => new OrbitSegment
            {
                bodyName = "Kerbin", eccentricity = tilted ? e : 0.0, inclination = tilted ? inclination : 0.0,
                longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 25.0, meanAnomalyAtEpoch = phase, epoch = 100.0,
                semiMajorAxis = Math.Pow(StationMeetingPointTests.KerbinMu * Math.Pow(lap / (2.0 * Math.PI), 2), 1.0 / 3.0),
            };
            var flight = new Flight
            {
                Name = (tilted ? "tilted and stretched" : "round") + (back ? ", there and back" : ""),
                UndockA = N.UT0, DockB = N.DockB, End = back ? N.DockC : N.DockB, Floor = 20000.0,
                A = Orbit(N.TA, 0.3, 175.0, 0.05), B = Orbit(N.TB, 1.1, 35.0, 0.02),
            };
            if (back)
            {
                flight.C = flight.A;
                flight.DockC = N.DockC;
                flight.LastRole = StationRole.Return;
                flight.Stay = new StationLadderStay
                {
                    StationPid = PairB, StartUT = N.StayStart, EndUT = N.StayEnd, LapSeconds = N.TB, SpanSeconds = N.Span, HoldUT = 8870.0,
                };
            }
            return flight;
        }

        private static Flight Of(string name)
        {
            switch (name)
            {
                case "pair": return Pair();
                case "trio-ab": return Trio(false);
                case "trio": return Trio(true);
                case "round": return MadeUp(false, false);
                case "tilted": return MadeUp(true, false);
                default: return MadeUp(false, true);
            }
        }

        private static List<LadderLaunch> Launches(MissionRelaunchSchedule s, int count)
        {
            var all = new List<LadderLaunch>();
            double ut = double.NegativeInfinity;
            // The first closest launch may be 20 years off: it then has a later era's number.
            Assert.True(s.TryGetLadderLaunch(0, out LadderLaunch l) || s.TryGetLadderLaunchAfter(0.0, out l));
            for (; all.Count < count; ut = l.LaunchUT)
            {
                if (all.Count > 0)
                    Assert.True(s.TryGetLadderLaunchAfter(ut, out l), "no launch after " + ut);
                all.Add(l);
            }
            return all;
        }

        private static void Same(in LadderLaunch a, in LadderLaunch b)
        {
            Assert.Equal(a.Cycle, b.Cycle);
            Assert.Equal(a.LaunchUT, b.LaunchUT);
            Assert.True(StationLadder.SameWaits(a.Later, b.Later));
        }

        // The rule itself, over 300 launches: A left exactly as recorded, B and the station after it
        // met within what the approach closes, no run over another, none before the first play ended.
        [Theory]
        [InlineData("pair")]
        [InlineData("trio-ab")]
        [InlineData("trio")]
        [InlineData("round")]
        [InlineData("tilted")]
        [InlineData("back")]
        public void EveryLaunch_LeavesTheRealStart_AndMeetsEveryStation(string name)
        {
            Flight f = Of(name);
            MissionRelaunchSchedule s = f.Build();
            List<LadderLaunch> all = Launches(s, 300);
            int met = 0;
            double worstA = 0.0, worstB = 0.0, worstC = 0.0, longest = 0.0, previousEnd = f.Floor;
            foreach (LadderLaunch l in all)
            {
                Assert.Equal((byte)1, l.Rung);
                Assert.Equal(0L, l.Laps);
                Assert.Null(l.Circling);
                Assert.True(l.LaunchUT >= previousEnd - 1e-3, name + " " + l.Cycle + " starts over the run before it");
                longest = Math.Max(longest, l.LaunchUT - previousEnd);
                double shift = l.LaunchUT - f.UndockA, extra = s.LadderExtraSeconds(l.Cycle);
                previousEnd = l.LaunchUT + f.Span + extra;
                worstA = Math.Max(worstA, (At(f.A, l.LaunchUT) - At(f.A, f.UndockA)).magnitude);
                worstB = Math.Max(worstB, (At(f.B, f.DockB + shift) - At(f.B, f.DockB)).magnitude);
                if (double.IsNaN(f.DockC))
                    continue;
                double errorC = f.LastRole == StationRole.Return ? l.ReturnErrorSeconds : l.NextErrorSeconds;
                if (Math.Abs(errorC) > f.ToleranceC)
                    continue;
                met++;
                worstC = Math.Max(worstC, (At(f.C, f.DockC + shift + extra) - At(f.C, f.DockC)).magnitude);
            }
            // Three stations on almost one orbit (T 1956.7, 1957.1, 1957.2 s) line up for a while only.
            if (!double.IsNaN(f.DockC))
                Assert.True(name == "trio" ? met >= 7 : met == 300, name + " meets " + met);
            Assert.InRange(worstA, 0.0, 1.0);
            // Three degrees of the orbit, a stretched one's fastest part included.
            Assert.InRange(worstB, 0.0, 3.0 * Math.PI / 180.0 * f.B.semiMajorAxis * 1.1);
            Assert.InRange(worstC, 0.0, 3.0 * Math.PI / 180.0 * Math.Max(1.0, f.C.semiMajorAxis) * 1.1);
            Assert.InRange(longest, 0.0, Flight.Longest);
        }

        // The first launches wanted of these flights as loops: every lap of A while the pair lines up,
        // each run over before the next. C then lines up too, with the wait at B as recorded.
        [Theory]
        [InlineData("pair", 4385.22, 6342.04, 8298.86)]
        [InlineData("trio-ab", 18082.20, 20038.94, 21995.67)]
        [InlineData("trio", 18082.20, 27865.88, 37649.55)]
        public void TheFirstLaunches_OfTheRecordedFlights(string name, double first, double second, double third)
        {
            List<LadderLaunch> all = Launches(Of(name).Build(), 3);
            Assert.Equal(new[] { first, second, third }, all.Select(l => Math.Round(l.LaunchUT, 2)));
        }

        private static Mission PadLoop(F.Loaded f) => new Mission("m", f.Tree.Id, "Kerbal X #2")
        {
            LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 10.0, LoopAnchorUT = 36141.11,
        };

        private static GhostPlaybackLogic.LoopUnit UnitOf(F.Loaded f, Mission mission) => Assert.Single(MissionLoopUnitBuilder.Build(
            new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);

        private static F.Loaded PadFlight() => F.Load("depot-route-recorded", "c9ef80ee91b34de2b3717a4fb8bd1226");

        // The loop of lane LSD-13, from the pad to its Depot: it leaves on the first pass after its
        // anchor and then on every one its run has time for, flown as recorded.
        [Fact]
        public void ALoopFromThePad_LeavesOnEveryPassItHasTimeFor()
        {
            F.Loaded f = PadFlight();
            GhostPlaybackLogic.LoopUnit unit = UnitOf(f, PadLoop(f));
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.NotNull(s.PathTurn);
            double at = 0.0;
            for (int i = 0; i < 200; i++)
            {
                at = s.NextLaunchAfter(at);
                Assert.InRange(at - (37087.64 + i * 16461.884), -1.0, 1.0);
                Assert.True(s.TryResolveActiveLaunch(at + 1.0, out _, out long cycle));
                Assert.Equal(0.0, s.LadderExtraSeconds(cycle));
            }
        }

        // A run that has left is kept as it left when the station's next reading would not have launched
        // it, and nothing is kept for a loop trimmed to another start: that is another flight.
        [Fact]
        public void ARunFromThePad_StaysOnItsLaunch_UnlessTheLoopStartsElsewhere()
        {
            F.Loaded f = PadFlight();
            Mission mission = PadLoop(f);
            double[] Read(double now, double phaseShift)
            {
                F.Loaded g = PadFlight();
                foreach (uint pid in g.Source.Live.Keys.ToList())
                {
                    StationLiveOrbit o = g.Source.Live[pid];
                    o.ReadUT = now;
                    o.Elements.meanAnomalyAtEpoch += phaseShift;
                    g.Source.Live[pid] = o;
                }
                LaunchTimings t = UnitOf(g, mission).Launches;
                t.TryGetActive(now, out long n);
                return new[] { t.LaunchUT(n), t.NextLaunchUT(now) };
            }
            double[] first = Read(38000.0, 0.0), moved = Read(39000.0, 0.2);
            Assert.InRange(first[0], 37086.0, 37089.0);
            Assert.Equal(first[0], moved[0]);
            Assert.NotInRange(moved[1] - first[1], -1.0, 1.0);

            StationLaunchCommitment.Publish("m", 100.0, new List<StationCommittedLaunch>(), 1420.25);
            Assert.NotNull(StationLaunchCommitment.For("m", 100.0, 1420.25));
            Assert.Null(StationLaunchCommitment.For("m", 100.0, 1500.0));
            Assert.Null(StationLaunchCommitment.For("m", 100.0));
        }

        // catches: a chain that depends on when it was built or on what it was asked before: a save
        // and load, a scene change, days of warp, a rewind. Every build says what the first one says.
        [Theory]
        [InlineData("pair")]
        [InlineData("trio-ab")]
        [InlineData("trio")]
        [InlineData("round")]
        [InlineData("back")]
        public void ARebuildAtAnyTime_GivesTheSameLaunches(string name)
        {
            Flight f = Of(name);
            MissionRelaunchSchedule played = f.Build();
            List<LadderLaunch> all = Launches(played, 250);
            var random = new Random(3);
            for (int i = 0; i < 40; i++)
            {
                int n = random.Next(1, all.Count - 1);
                double ut = all[n].LaunchUT + random.NextDouble() * (all[n + 1].LaunchUT - all[n].LaunchUT) * 0.999;
                // One built then and asked for then; and the one played, taken forward and back.
                foreach (MissionRelaunchSchedule s in new[] { f.Build(), played })
                {
                    Assert.True(s.TryGetLadderLaunchAtOrBefore(ut, out LadderLaunch now));
                    Same(all[n], now);
                    Assert.True(s.TryResolveActiveLaunch(ut, out double launchUT, out long cycle));
                    Assert.Equal(all[n].LaunchUT, launchUT);
                    Assert.Equal(all[n].Cycle, cycle);
                    Assert.Equal(all[n + 1].LaunchUT, s.NextLaunchAfter(ut));
                    Assert.True(s.TryGetLadderLaunch(all[n].Cycle, out LadderLaunch byCycle));
                    Same(all[n], byCycle);
                    Assert.Equal(all[0].LaunchUT, s.FirstLaunchUT);
                }
            }
            Assert.False(played.TryResolveActiveLaunch(all[0].LaunchUT - 1.0, out _, out _));
            Assert.Equal(all[0].LaunchUT, played.NextLaunchAfter(0.0));
            Assert.True(played.TryGetLadderLaunchAfter(0.0, out LadderLaunch first));
            Same(all[0], first);
        }

        // catches: a loop that stops for good after 65536 launches, a rebuild that costs more with every
        // year played, and an era end that lets one run start over another or repeats a cycle number.
        [Theory]
        [InlineData("round")]
        [InlineData("trio-ab")]
        [InlineData("trio")]
        public void AfterFiveHundredYears_TheChainIsTheSame_AndStillCheap(string name)
        {
            Flight f = Of(name);
            double year = BallisticExtrapolator.KerbinCalendarSecondsPerYear;
            MissionRelaunchSchedule played = f.Build();
            double era = played.LoopEraSeconds;
            // Played through six eras without a break.
            Assert.True(played.TryGetLadderLaunch(0, out LadderLaunch l));
            var all = new List<LadderLaunch> { l };
            while (l.LaunchUT < f.Floor + 6.0 * era)
            {
                LadderLaunch before = l;
                Assert.True(played.TryGetLadderLaunchAfter(l.LaunchUT, out l));
                Assert.True(l.Cycle > before.Cycle);
                Assert.True(l.LaunchUT >= before.LaunchUT + f.Span + played.LadderExtraSeconds(before.Cycle) - 1e-3);
                all.Add(l);
            }
            Assert.Contains(all, x => x.Cycle >= 5 * MissionRelaunchSchedule.LoopEraCycles);
            for (int i = 0; i < all.Count - 1; i += 1 + all.Count / 60)
            {
                MissionRelaunchSchedule later = f.Build();
                Assert.True(later.TryGetLadderLaunchAtOrBefore(all[i + 1].LaunchUT - 1.0, out LadderLaunch now));
                Same(all[i], now);
                Assert.Equal(all[i + 1].LaunchUT, later.NextLaunchAfter(all[i].LaunchUT));
            }

            MissionRelaunchSchedule old = f.Build();
            Assert.True(old.TryResolveActiveLaunch(500.0 * year, out double launchUT, out _));
            Assert.InRange(500.0 * year - launchUT, 0.0, 4.0 * era);
            Assert.InRange(old.LadderResolvedCount, 1, 3 * 4096);
            // And back at the start, by a rewind.
            Assert.True(old.TryGetLadderLaunchAtOrBefore(all[1].LaunchUT - 1.0, out LadderLaunch rewound));
            Same(all[0], rewound);
        }

        // The player's interval: a longer one is kept between two launches, never cut to a lap.
        [Fact]
        public void ALongerInterval_IsKept()
        {
            Flight f = Of("round");
            List<LadderLaunch> all = Launches(f.Build(spacing: 90000.0), 50);
            for (int i = 1; i < all.Count; i++)
                Assert.True(all[i].LaunchUT - all[i - 1].LaunchUT >= 90000.0 - 1e-3);
        }

        // Stations on almost one orbit: they line up again after `years`, or never (0). `off` is how far
        // B is from its place at the recorded flight, in laps.
        private static Flight Rare(double years, double off)
        {
            Flight f = Of("round");
            double lap = N.TA;
            f.B.semiMajorAxis = f.A.semiMajorAxis
                * (years > 0.0 ? 1.0 + 2.0 / 3.0 * lap / (years * BallisticExtrapolator.KerbinCalendarSecondsPerYear) : 1.0);
            f.BiasB = off * lap;
            return f;
        }

        // Owner ruling 2026-12-24 11:15: A exactly in place, and of the launches of the 20 years from when
        // the ship may leave the first that lines up, else the closest one. Against stepping lap by lap.
        [Theory]
        [InlineData(0.0, 0.3)]
        [InlineData(20.4, 0.0)]
        [InlineData(20.4, 0.5)]
        [InlineData(23.0, 0.7)]
        [InlineData(60.0, 0.1)]
        [InlineData(60.0, -0.4)]
        [InlineData(500.0, 0.3)]
        [InlineData(500.0, -0.3)]
        public void StationsThatHardlyEverLineUp_LeaveOnTheClosestLaunchOf20Years(double years, double off)
        {
            Flight f = Rare(years, off);
            MissionRelaunchSchedule s = f.Build();
            Assert.Contains(logLines, x => x.Contains(" (takes the closest launch) "));
            List<PhaseConstraint> c = f.Constraints();
            double lap = c[1].PeriodSeconds, period = c[0].PeriodSeconds, tolerance = c[0].StationToleranceSeconds;
            Assert.True(!(StationLineUp.LongestWaitSeconds(lap, period, tolerance) <= Flight.Longest));
            double Error(long k) => Math.Abs(PhaseGrid.SignedWrap(k * lap + f.BiasB, period));
            Assert.True(s.TryGetLadderLaunchAfter(0.0, out LadderLaunch l));
            double end = f.Floor + 150.0 * BallisticExtrapolator.KerbinCalendarSecondsPerYear, previousEnd = f.Floor;
            for (int n = 0; l.LaunchUT < end; n++)
            {
                Assert.InRange(l.LaunchUT - previousEnd, -1e-3, Flight.Longest + lap);
                long k = (long)Math.Round((l.LaunchUT - f.UndockA) / lap);
                Assert.InRange(l.LaunchUT - f.UndockA - k * lap, -1e-3, 1e-3);
                if (n % 997 == 0 || l.LaunchUT - previousEnd > 10.0 * lap)
                {
                    long from = (long)Math.Ceiling((l.DueUT - f.UndockA) / lap - 1e-9), last = from + (long)(Flight.Longest / lap);
                    double least = double.PositiveInfinity;
                    long first = -1;
                    for (long i = from; i <= last && first < 0; i++)
                    {
                        least = Math.Min(least, Error(i));
                        first = Error(i) <= tolerance ? i : -1;
                    }
                    if (first >= 0)
                        Assert.InRange(k, first, first + 1); // on the tolerance's edge
                    else
                        Assert.InRange(Error(k), least, least + 1e-3);
                }
                previousEnd = l.LaunchUT + f.Span;
                Assert.True(s.TryGetLadderLaunchAfter(l.LaunchUT, out l));
            }
        }

        // The same launches in every build, whenever it is asked first, and for little: a fresh build is
        // asked where the ship is now after up to 300 years.
        [Theory]
        [InlineData(0.0, 0.3, 5, 20)]
        [InlineData(0.0, 0.3, 6, 20)]
        [InlineData(0.0, 0.3, 7, 20)]
        [InlineData(20.4, 0.5, 5, 60)]
        [InlineData(23.0, 0.7, 5, 60)]
        [InlineData(60.0, -0.4, 5, 60)]
        [InlineData(500.0, -0.3, 5, 60)]
        public void TheClosestLaunches_AreTheSameInEveryBuild_AndCheap(double years, double off, int seed, int asked)
        {
            Flight f = Rare(years, off);
            double year = BallisticExtrapolator.KerbinCalendarSecondsPerYear;
            MissionRelaunchSchedule played = f.Build();
            var all = new List<LadderLaunch>();
            for (double ut = 0.0; ut < f.Floor + 300.0 * year; ut = all[all.Count - 1].LaunchUT)
            {
                Assert.True(played.TryGetLadderLaunchAfter(ut, out LadderLaunch l));
                Assert.True(all.Count == 0 || l.Cycle > all[all.Count - 1].Cycle);
                all.Add(l);
            }
            var random = new Random(seed);
            int most = 0;
            for (int i = 0; i < asked; i++)
            {
                // Every other one in a year picked at random, else a launch: the long gaps too.
                double at = f.Floor + 300.0 * year * random.NextDouble();
                int n = i % 2 == 0 ? random.Next(0, all.Count - 1) : Math.Max(0, all.FindLastIndex(x => x.LaunchUT <= at));
                double ut = Math.Max(all[n].LaunchUT, i % 2 == 0 ? 0.0 : Math.Min(at, all[n + 1].LaunchUT - 1.0));
                MissionRelaunchSchedule fresh = f.Build();
                Assert.True(fresh.TryGetLadderLaunchAtOrBefore(ut, out LadderLaunch now));
                Same(all[n], now);
                Assert.Equal(all[n + 1].LaunchUT, fresh.NextLaunchAfter(ut));
                most = Math.Max(most, fresh.LadderResolvedCount);
                fresh = f.Build();
                Assert.True(fresh.TryGetLadderLaunch(all[n].Cycle, out LadderLaunch byCycle));
                Same(all[n], byCycle);
            }
            Assert.InRange(most, 1, 5 * 4096);
        }

        // catches: a launch announced years ahead that moves when the stations' reading moves by a hair.
        [Fact]
        public void AnAnnouncedClosestLaunch_StaysWhenTheReadingMovesAHair()
        {
            Flight f = Rare(60.0, -0.4);
            MissionRelaunchSchedule s = f.Build();
            List<LadderLaunch> all = Launches(s, 3);
            Assert.InRange(all[1].LaunchUT - all[0].LaunchUT, 0.5 * Flight.Longest, Flight.Longest + N.Span);
            double now = all[0].LaunchUT + 1e6;
            f.BiasB += 0.01;
            f.B.semiMajorAxis += 1e-3;
            MissionRelaunchSchedule again = f.Build(pins: s.ResolvedStationLaunches.Take(2).ToList(), now: now);
            Assert.True(again.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch running));
            Assert.Equal(all[0].LaunchUT, running.LaunchUT);
            Assert.Equal(all[1].LaunchUT, again.NextLaunchAfter(now));
        }

        // catches: the ship in the air gone, or back on another launch, when a station it is about to reach is
        // read again: the first launch of a chain is found years later, in an era of its own.
        [Theory]
        [InlineData(60.0, 0.3, 0.01)]
        [InlineData(60.0, 0.3, -0.5)]
        [InlineData(23.0, -0.4, 0.01)]
        [InlineData(120.0, 0.1, 0.01)]
        [InlineData(500.0, 0.03, 0.01)]
        [InlineData(500.0, 0.03, -0.5)]
        public void TheFirstClosestLaunch_StaysWhileItsShipFlies(double years, double off, double moved)
        {
            Flight f = Rare(years, off);
            MissionRelaunchSchedule s = f.Build();
            List<LadderLaunch> all = Launches(s, 3);
            double now = all[0].LaunchUT + 100.0;
            f.BiasB += moved;
            MissionRelaunchSchedule again = f.Build(pins: s.ResolvedStationLaunches.ToList(), now: now);
            Assert.True(again.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch running));
            Assert.Equal(all[0].LaunchUT, running.LaunchUT);
            Assert.Equal(all[0].Cycle, running.Cycle);
        }

        // catches: the ship in the air gone at an era's end, where the new reading makes the next era start afresh.
        [Theory]
        [InlineData(500.0, -0.40000137030147082, 65309.0, 40.0)]
        [InlineData(500.0, -0.3, 65309.0, 60.0)]
        public void AClosestLaunchInTheAir_StaysThroughAnErasEnd(double years, double off, double spacing, double untilYears)
        {
            Flight f = Rare(years, off);
            double year = BallisticExtrapolator.KerbinCalendarSecondsPerYear;
            MissionRelaunchSchedule s = f.Build(spacing);
            var all = new List<LadderLaunch>();
            for (double ut = f.Floor + (untilYears - 1.0) * year; ut < f.Floor + (untilYears + 1.0) * year; ut = all[all.Count - 1].LaunchUT)
            {
                Assert.True(s.TryGetLadderLaunchAfter(ut, out LadderLaunch l));
                all.Add(l);
            }
            f.BiasB += 0.01;
            foreach (LadderLaunch l in all)
            {
                double now = l.LaunchUT + 0.5 * f.Span;
                MissionRelaunchSchedule again = f.Build(spacing, pins: s.ResolvedStationLaunches.ToList(), now: now);
                Assert.True(again.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch running));
                Assert.Equal(l.LaunchUT, running.LaunchUT);
            }
        }

        // catches: an ordinary loop with years between two flights, made to wait longer by what only the
        // closest launches need.
        [Theory]
        [InlineData(15.0, 9.2e6)]
        [InlineData(3.0, 3.0e6)]
        public void AnOrdinaryLoop_KeepsItsErasHoweverFarApartItsFlights(double years, double spacing)
        {
            Flight f = Rare(years, -5.0 / 12.0);
            MissionRelaunchSchedule s = f.Build(spacing);
            Assert.DoesNotContain(logLines, x => x.Contains(" (takes the closest launch) "));
            double year = BallisticExtrapolator.KerbinCalendarSecondsPerYear, from = f.Floor;
            for (int n = 0; n < 12; n++, from += 1.0)
            {
                Assert.True(s.TryGetLadderLaunchAfter(from, out LadderLaunch l));
                Assert.InRange(l.LaunchUT - from, 0.0, (years + 0.5) * year + spacing);
                from = l.LaunchUT;
            }
        }

        // catches: twenty years counted twice. With days between two flights an era was longer than the
        // search, and a launch past its end was looked for again from there.
        [Theory]
        [InlineData(23.0, 0.7, 65309.0)]
        [InlineData(60.0, 0.1, 65309.0)]
        [InlineData(60.0, -0.4, 130617.0)]
        [InlineData(500.0, 0.3, 400000.0)]
        public void WithDaysBetweenTwoFlights_NoWaitIsLongerThan20Years(double years, double off, double spacing)
        {
            Flight f = Rare(years, off);
            MissionRelaunchSchedule s = f.Build(spacing);
            double from = f.Floor, end = f.Floor + 200.0 * BallisticExtrapolator.KerbinCalendarSecondsPerYear;
            for (double ut = 0.0; from < end; ut = from)
            {
                Assert.True(s.TryGetLadderLaunchAfter(ut, out LadderLaunch l));
                Assert.InRange(l.LaunchUT - from, -1e-3, Flight.Longest + spacing + N.TA);
                from = l.LaunchUT;
            }
        }

        // The ship waits docked at B for C also where A and B are never in place together.
        [Fact]
        public void WhereAAndBNeverLineUp_TheWaitAtBStillBringsC()
        {
            Flight f = MadeUp(false, true);
            f.LastRole = StationRole.Next;
            f.B.semiMajorAxis = f.A.semiMajorAxis;
            f.BiasB = 0.2 * N.TA;
            f.C.semiMajorAxis *= 1.02;
            List<LadderLaunch> all = Launches(f.Build(), 60);
            Assert.All(all, l => Assert.InRange(Math.Abs(l.NextErrorSeconds), 0.0, f.ToleranceC));
            Assert.Contains(all, l => l.Later != null);
        }

        // catches: the third station deciding whether the loop leaves at all. With C never in place the
        // ship still leaves A when B lines up, and flies on to C as recorded.
        [Fact]
        public void AThirdStationThatNeverLinesUp_IsFlownOnToAsRecorded()
        {
            // C on the docked pair's own lap, a quarter of it away from where it was: no wait at B moves it.
            Flight f = Trio(true, withCoast: false);
            f.Stay.LapSeconds = 2.0 * Math.PI * Math.Sqrt(Math.Pow(f.A.semiMajorAxis, 3) / StationMeetingPointTests.KerbinMu);
            f.C = f.A;
            f.BiasC = 0.25 * f.Stay.LapSeconds;
            MissionRelaunchSchedule s = f.Build();
            Assert.All(Launches(s, 40), l => Assert.Null(l.Later));
            Assert.Contains(logLines, x => x.Contains("flies on to station 3 as recorded: no wait it has lines it up"));
        }

        // catches: a station whose reading moves by a hair pulling the run under way off its launch,
        // or the announced one onto another lap.
        [Fact]
        public void AReadingThatMovesAHair_KeepsTheRunUnderWay_AndTheAnnouncedLaunch()
        {
            Flight f = Of("round");
            MissionRelaunchSchedule s = f.Build();
            List<LadderLaunch> all = Launches(s, 30);
            double now = all[20].LaunchUT + 100.0;
            var pins = s.ResolvedStationLaunches.Take(25).ToList();
            Flight moved = Of("round");
            moved.B.semiMajorAxis += 0.5;
            MissionRelaunchSchedule again = moved.Build(pins: pins, now: now);
            Assert.True(again.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch running));
            Assert.Equal(all[20].LaunchUT, running.LaunchUT);
            Assert.Equal(LadderLaunchSource.Commitment, running.Source);
            Assert.Equal(all[21].LaunchUT, again.NextLaunchAfter(now));
        }
    }
}
