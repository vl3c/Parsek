using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The sum of the catch-up hop (docs/dev/plans/plan-route-catch-up-hop.md step C1): the table of
    /// its section 3, both ways round, the exact meeting, each refusal, the choice of the burn point
    /// and the conic there. Expected numbers come from the plan or from a separate two-body
    /// script, and the bent orbit is checked against TwoBodyOrbit, which shares no line with it.
    /// </summary>
    [Collection("Sequential")]
    public class CatchUpHopTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12, JoolMu = 2.82528e14, LaytheMu = 1.962e12;

        public CatchUpHopTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static double Lap(double sma, double mu) => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / mu);

        private static BodyOrbitLimits Kerbin() => StationLadderDirectCoastTests.Kerbin();

        private static BodyOrbitLimits Jool() => new BodyOrbitLimits
        {
            BodyName = "Jool", Radius = 6e6, GravParameter = JoolMu, HasAtmosphere = true,
            AtmosphereDepth = 200000.0, SoiRadius = 2.4559852e9,
            Moons = new[] { new MoonBand { Name = "Laythe", PeriapsisRadius = 27184000.0, ApoapsisRadius = 27184000.0, SoiRadius = 3723645.8 } },
        };

        private static BodyOrbitLimits Laythe() => new BodyOrbitLimits
        {
            BodyName = "Laythe", Radius = 500000.0, GravParameter = LaytheMu, HasAtmosphere = true,
            AtmosphereDepth = 50000.0, SoiRadius = 3723645.8,
        };

        private static CatchUpConic Conic(double mu, double r, double sma, double ecc)
        {
            Assert.True(CatchUpConic.At(mu, r, sma, ecc, out CatchUpConic c));
            return c;
        }

        // Ship and B on one circular orbit, B `aheadDeg` ahead (the ship is late by that share of a lap).
        private static CatchUpHopQuery SharedOrbit(BodyOrbitLimits body, double altitude, double aheadDeg, int maxLaps)
        {
            double r = body.Radius + altitude, lap = Lap(r, body.GravParameter);
            return new CatchUpHopQuery
            {
                Flown = Conic(body.GravParameter, r, r, 0.0), TargetLapSeconds = lap,
                LateSeconds = lap * aheadDeg / 360.0, Limits = body,
                FuelShareOfSpeed = CatchUpHop.DefaultFuelShareOfSpeed, MaxLaps = maxLaps,
            };
        }

        private static void AssertMeets(CatchUpHopQuery q, CatchUpHopResult r)
        {
            Assert.True(Math.Abs(r.Laps * r.LapSeconds + q.LateSeconds - r.TargetLaps * q.TargetLapSeconds) < 1e-6);
            Assert.True(Math.Abs(r.Laps * Lap(r.SemiMajorAxis, q.Flown.GravParameter) - r.AddedSeconds) < 1e-6);
        }

        // ---- The table of the plan ----------------------------------------------------------

        [Theory]
        [InlineData(1, 1, 4.171, 697406)]
        [InlineData(1, 2, 2.083, 698703)]
        [InlineData(1, 5, 0.832, 699481)]
        [InlineData(10, 1, 42.786, 673953)]
        [InlineData(10, 2, 21.091, 687007)]
        [InlineData(10, 5, 8.366, 694810)]
        [InlineData(10, 15, 2.778, 698271)]
        [InlineData(10, 22, 1.893, 698821)]
        [InlineData(10, 30, 1.388, 699136)]
        [InlineData(50, 1, 241.970, 567168)]
        [InlineData(50, 2, 111.794, 634411)]
        [InlineData(50, 5, 42.786, 673953)]
        [InlineData(50, 15, 13.995, 691345)]
        [InlineData(50, 22, 9.514, 694102)]
        [InlineData(50, 30, 6.965, 695676)]
        public void Kerbin100Km_BAhead_LowerOrbit_CostAndLowPoint(int aheadDeg, int laps, double cost, double low)
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, aheadDeg, 30);
            CatchUpHopResult r = CatchUpHop.Bend(q, laps, laps);
            Assert.Equal(cost, r.TotalDeltaV, 3);
            Assert.InRange(r.PeriapsisRadius, low - 1.0, low + 1.0);
            Assert.InRange(r.ApoapsisRadius, 700000.0 - 0.1, 700000.0 + 0.1);
            Assert.True(r.BurnDeltaV < 0.0);
            AssertMeets(q, r);
        }

        [Theory]
        [InlineData(1, 503.768, 1134519)]
        [InlineData(2, 300.429, 924556)]
        [InlineData(5, 136.215, 791843)]
        [InlineData(15, 48.308, 730941)]
        [InlineData(22, 33.277, 721133)]
        [InlineData(30, 24.548, 715513)]
        public void Kerbin100Km_BOpposite_HigherOrbit_CostAndHighPoint(int laps, double cost, double high)
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 180.0, 30);
            CatchUpHopResult r = CatchUpHop.Bend(q, laps, laps + 1);
            Assert.Equal(cost, r.TotalDeltaV, 3);
            Assert.InRange(r.ApoapsisRadius, high - 1.0, high + 1.0);
            Assert.InRange(r.PeriapsisRadius, 700000.0 - 0.1, 700000.0 + 0.1);
            Assert.True(r.BurnDeltaV > 0.0);
            AssertMeets(q, r);
        }

        [Fact]
        public void Kerbin100Km_FiveMetersPerSecond_LapsOfThePlan()
        {
            foreach ((double ahead, int laps) in new[] { (1.0, 1), (10.0, 9), (50.0, 42) })
            {
                CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, ahead, 100);
                q.FuelShareOfSpeed = 5.0 / q.Flown.SpeedAtP;
                Assert.Equal(laps, CatchUpHop.Solve(q).Laps);
            }
        }

        // ---- The choice ---------------------------------------------------------------------

        [Theory]
        [InlineData(10, 1, 1, -1)]  // one lap, 74 km low
        [InlineData(50, 5, 5, -1)]  // two laps would dip to 34 km, four cost too much
        [InlineData(-10, 1, 1, 1)]  // B behind: one lap higher, over the same two instants
        [InlineData(200, 15, 16, 1)] // B 160 behind the other way round, over 14 laps' fuel
        public void Kerbin100Km_TwoPercent_EarliestDocking(int aheadDeg, int laps, int targetLaps, int way)
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, aheadDeg, 30);
            CatchUpHopResult r = CatchUpHop.Solve(q);
            Assert.Equal(CatchUpHopRefusal.None, r.Refusal);
            Assert.Equal(laps, r.Laps);
            Assert.Equal(targetLaps, r.TargetLaps);
            Assert.Equal(way, Math.Sign(r.BurnDeltaV));
            Assert.True(r.TotalDeltaV <= 0.02 * q.Flown.SpeedAtP);
            AssertMeets(q, r);
        }

        [Fact]
        public void Solve_IsTheBestOfEveryCandidate()
        {
            foreach (BodyOrbitLimits body in new[] { Kerbin(), Jool(), Laythe() })
                for (int ahead = -350; ahead <= 350; ahead += 7)
                {
                    CatchUpHopQuery q = SharedOrbit(body, body.AtmosphereDepth + 30000.0, ahead, 30);
                    q.TargetLapSeconds *= 1.004;
                    CatchUpHopResult got = CatchUpHop.Solve(q);
                    List<CatchUpHopResult> all = Enumerable.Range(1, 30)
                        .SelectMany(n => Enumerable.Range(-2, 36).Select(m => CatchUpHop.Bend(q, n, m)))
                        .Where(c => c.Found).OrderBy(c => c.TargetLaps).ThenBy(c => c.TotalDeltaV).ToList();
                    Assert.Equal(all.Count > 0, got.Found);
                    if (!got.Found)
                        continue;
                    Assert.Equal(all[0].TargetLaps, got.TargetLaps);
                    Assert.Equal(all[0].Laps, got.Laps);
                    AssertMeets(q, got);
                }
        }

        [Fact]
        public void LowJool250Km_TheAirRefusesTheShortWay_TheLongWayRoundIsTaken()
        {
            // B 100 degrees ahead: down needs 47 laps to stay over 200 km, up fits 134 m/s at 24.
            CatchUpHopQuery q = SharedOrbit(Jool(), 250000.0, 100.0, 60);
            CatchUpHopResult r = CatchUpHop.Solve(q);
            Assert.Equal(24, r.Laps);
            Assert.Equal(25, r.TargetLaps);
            Assert.Equal(130.952, r.TotalDeltaV, 3);
            Assert.InRange(r.ApoapsisRadius, 6499529.0, 6499531.0);
            AssertMeets(q, r);
            CatchUpHopResult down = CatchUpHop.Bend(q, 24, 24);
            Assert.Equal(CatchUpHopRefusal.PeriapsisTooLow, down.Refusal);
            Assert.Equal(52.486, down.TotalDeltaV, 3); // fuel alone would have allowed it
        }

        [Fact]
        public void LowJool250Km_TenDegreesAhead_FiveLapsDown()
        {
            CatchUpHopResult r = CatchUpHop.Solve(SharedOrbit(Jool(), 250000.0, 10.0, 30));
            Assert.Equal(5, r.Laps);
            Assert.Equal(25.041, r.TotalDeltaV, 3);
            Assert.InRange(r.PeriapsisRadius, 6203660.0, 6203662.0);
        }

        [Theory]
        [InlineData(10, 1, 35.035, 558418, 580000)]
        [InlineData(-10, 1, 33.141, 580000, 601383)]
        public void Laythe80Km_BothWays(int aheadDeg, int laps, double cost, double low, double high)
        {
            CatchUpHopQuery q = SharedOrbit(Laythe(), 80000.0, aheadDeg, 30);
            CatchUpHopResult r = CatchUpHop.Solve(q);
            Assert.Equal(laps, r.Laps);
            Assert.Equal(cost, r.TotalDeltaV, 3);
            Assert.InRange(r.PeriapsisRadius, low - 1.0, low + 1.0);
            Assert.InRange(r.ApoapsisRadius, high - 1.0, high + 1.0);
            AssertMeets(q, r);
        }

        [Fact]
        public void ZeroDrift_CostsNothing()
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 0.0, 30);
            q.FuelShareOfSpeed = 1e-12;
            CatchUpHopResult r = CatchUpHop.Solve(q);
            Assert.True(r.Found);
            Assert.Equal(1, r.Laps);
            Assert.True(r.TotalDeltaV < 1e-9);
            AssertMeets(q, r);
        }

        // An eccentric flown orbit with the burn away from its low point, against TwoBodyOrbit.
        [Fact]
        public void EccentricOrbit_BentOrbitIsTheOneTheBurnGives()
        {
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(700000.0, 0.0, 0.0), new Vector3d(120.0, 2250.0, 90.0),
                KerbinMu, 1000.0, out TwoBodyOrbit flown));
            flown.GetStateAtUT(1400.0, out Vector3d p, out Vector3d v);
            var q = new CatchUpHopQuery
            {
                Flown = Conic(KerbinMu, p.magnitude, flown.SemiMajorAxis, flown.Eccentricity),
                TargetLapSeconds = 1960.0, LateSeconds = 40.0, Limits = Kerbin(), FuelShareOfSpeed = 0.02, MaxLaps = 30,
            };
            Assert.True(Math.Abs(q.Flown.SpeedAtP - v.magnitude) < 1e-6);
            CatchUpHopResult r = CatchUpHop.Bend(q, 3, 3);
            Assert.True(TwoBodyOrbit.TryCreate(p, v * ((v.magnitude + r.BurnDeltaV) / v.magnitude), KerbinMu, 1400.0,
                out TwoBodyOrbit bent));
            Assert.True(Math.Abs(bent.Period - r.LapSeconds) < 1e-6);
            Assert.True(Math.Abs(bent.PeriapsisRadius - r.PeriapsisRadius) < 0.01);
            Assert.True(Math.Abs(bent.ApoapsisRadius - r.ApoapsisRadius) < 0.01);
            Assert.True((bent.GetPositionAtUT(1400.0 + r.AddedSeconds) - p).magnitude < 0.05);
        }

        // ---- Refusals -----------------------------------------------------------------------

        [Fact]
        public void Refusal_PeriapsisTooLow()
        {
            // The flown orbit itself dips to 60 km: no bend from its high point upward clears the air.
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 10.0, 30);
            q.Flown = Conic(KerbinMu, 660000.0, 680000.0, 20000.0 / 680000.0);
            Assert.Equal(CatchUpHopRefusal.PeriapsisTooLow, CatchUpHop.Solve(q).Refusal);
        }

        [Fact]
        public void Refusal_PeriapsisTooLow_LapTooShortToReachP()
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 300.0, 1);
            Assert.Equal(CatchUpHopRefusal.PeriapsisTooLow, CatchUpHop.Bend(q, 1, 1).Refusal);
        }

        [Fact]
        public void Refusal_ApoapsisLeavesSphere()
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, -10.0, 30);
            q.Limits.SoiRadius = 700000.0;
            q.Limits.AtmosphereDepth = 99999.999;
            Assert.Equal(CatchUpHopRefusal.ApoapsisLeavesSphere, CatchUpHop.Solve(q).Refusal);
        }

        [Fact]
        public void Refusal_CrossesMoon()
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 10.0, 30);
            q.Limits.Moons = new[] { new MoonBand { Name = "Low", PeriapsisRadius = 7.1e5, ApoapsisRadius = 7.1e5, SoiRadius = 2e4 } };
            Assert.Equal(CatchUpHopRefusal.CrossesMoon, CatchUpHop.Solve(q).Refusal);
        }

        [Fact]
        public void Refusal_TooManyLaps_NamesTheLapsNeeded()
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 180.0, 16);
            CatchUpHopResult r = CatchUpHop.Solve(q);
            Assert.Equal(CatchUpHopRefusal.TooManyLaps, r.Refusal);
            Assert.Equal(17, r.LapsNeeded);
        }

        [Fact]
        public void Refusal_TooMuchFuel()
        {
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 180.0, 30);
            q.FuelShareOfSpeed = 1e-5; // 0.02 m/s: no lap count gets there
            Assert.Equal(CatchUpHopRefusal.TooMuchFuel, CatchUpHop.Solve(q).Refusal);
        }

        [Fact]
        public void Refusal_Degenerate()
        {
            Assert.Equal(CatchUpHopRefusal.Degenerate, CatchUpHop.Solve(default(CatchUpHopQuery)).Refusal);
            CatchUpHopQuery q = SharedOrbit(Kerbin(), 100000.0, 10.0, 30);
            q.LateSeconds = double.NaN;
            Assert.Equal(CatchUpHopRefusal.Degenerate, CatchUpHop.Solve(q).Refusal);
            Assert.False(CatchUpConic.At(KerbinMu, 700000.0, 700000.0, 1.0, out _));   // open
            Assert.False(CatchUpConic.At(KerbinMu, 800000.0, 700000.0, 0.01, out _));  // never there
        }

        // ---- Where P is ---------------------------------------------------------------------

        private static CatchUpBurnPointQuery Leg(double from, double to, double[] docks, params (double, double)[] firings)
            => new CatchUpBurnPointQuery
            {
                UndockUT = from, ApproachStartUT = to, DockEventUTs = docks,
                Firings = firings.Select(f => new MeasuredOrbit.FiringSpan(f.Item1, f.Item2)).ToList(),
            };

        [Fact]
        public void BurnPoint_MiddleOfTheLongestQuietStretch()
        {
            // Unsorted and overlapping: 130..150 lies inside 120..200, so 200..290 is the longest.
            Assert.True(CatchUpHop.TryChooseBurnPoint(
                Leg(100, 340, null, (290, 300), (120, 200), (130, 150), (90, 101)), out CatchUpBurnPoint p));
            Assert.Equal(200.0, p.StretchStartUT);
            Assert.Equal(290.0, p.StretchEndUT);
            Assert.Equal(245.0, p.AtUT);
        }

        [Fact]
        public void BurnPoint_ADockCutsAStretch_AndTheEarliestOfEqualOnesWins()
        {
            Assert.True(CatchUpHop.TryChooseBurnPoint(Leg(0, 100, new[] { 0.0, 50.0 }), out CatchUpBurnPoint p));
            Assert.Equal(25.0, p.AtUT);
        }

        [Fact]
        public void BurnPoint_StaysBeforeTheApproach()
        {
            Assert.True(CatchUpHop.TryChooseBurnPoint(Leg(0, 60, null, (30, 31), (500, 510)), out CatchUpBurnPoint p));
            Assert.Equal(0.0, p.StretchStartUT);
            Assert.Equal(30.0, p.StretchEndUT);
        }

        [Fact]
        public void BurnPoint_NoneUnderTwentySeconds_NorOnAnUnknownFiring()
        {
            Assert.False(CatchUpHop.TryChooseBurnPoint(Leg(0, 40, null, (19.5, 21)), out _));
            Assert.True(CatchUpHop.TryChooseBurnPoint(Leg(0, 40, null, (20, 21)), out _));
            Assert.False(CatchUpHop.TryChooseBurnPoint(Leg(0, 400, null, (20, double.NaN)), out _));
            Assert.False(CatchUpHop.TryChooseBurnPoint(Leg(40, 40, null), out _));
        }

        // ---- The conic at P -----------------------------------------------------------------

        private static List<MeasuredOrbit.Sample> Positions(TwoBodyOrbit orbit, BodyRotation body, double from, double to, double step)
        {
            var list = new List<MeasuredOrbit.Sample>();
            for (double ut = from; ut <= to; ut += step)
            {
                Vector3d p = orbit.GetPositionAtUT(ut);
                double r = p.magnitude;
                list.Add(new MeasuredOrbit.Sample(ut, Math.Asin(p.z / r) * 180.0 / Math.PI,
                    Math.Atan2(p.y, p.x) * 180.0 / Math.PI - TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut),
                    r - body.Radius));
            }
            return list;
        }

        private static readonly CatchUpBurnPoint Stretch = new CatchUpBurnPoint { StretchStartUT = 1000, StretchEndUT = 1100 };

        [Theory]
        [InlineData(2250.0, 90.0)]
        [InlineData(-2250.0, 90.0)] // retrograde
        public void ConicFit_FindsTheOrbitOfBodyFixedPositions(double vy, double vz)
        {
            BodyRotation body = StationMeetingPointTests.Kerbin;
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(700000.0, 0.0, 0.0), new Vector3d(20.0, vy, vz),
                body.GravParameter, 1000.0, out TwoBodyOrbit orbit));
            Assert.True(CatchUpHop.TryFitConic(Positions(orbit, body, 900, 1200, 5), body, Stretch, out CatchUpConicFit fit));
            Assert.True(fit.MisfitMeters < 0.01, "misfit " + fit.MisfitMeters);
            Assert.Equal(19, fit.CheckedPoints);
            orbit.GetStateAtUT(1050.0, out Vector3d p, out Vector3d v);
            Assert.True(Math.Abs(fit.Conic.RadiusAtP - p.magnitude) < 0.01);
            Assert.True(Math.Abs(fit.Conic.SpeedAtP - v.magnitude) < 1e-3);
            Assert.True(Math.Abs(Lap(fit.Conic.SemiMajorAxis, body.GravParameter) - orbit.Period) < 0.01);
        }

        [Fact]
        public void ConicFit_RefusesAPointOverFiveMetersOff_AndTooFewPoints()
        {
            BodyRotation body = StationMeetingPointTests.Kerbin;
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(700000.0, 0.0, 0.0), new Vector3d(20.0, 2250.0, 90.0),
                body.GravParameter, 1000.0, out TwoBodyOrbit orbit));
            List<MeasuredOrbit.Sample> points = Positions(orbit, body, 1000, 1100, 10);
            points[4] = new MeasuredOrbit.Sample(points[4].UT, points[4].LatDeg, points[4].LonDeg, points[4].AltM + 4.9);
            Assert.True(CatchUpHop.TryFitConic(points, body, Stretch, out _));
            points[4] = new MeasuredOrbit.Sample(points[4].UT, points[4].LatDeg, points[4].LonDeg, points[4].AltM + 0.2);
            Assert.False(CatchUpHop.TryFitConic(points, body, Stretch, out CatchUpConicFit fit));
            Assert.InRange(fit.MisfitMeters, 5.0, 5.2);
            Assert.False(CatchUpHop.TryFitConic(new[] { points[0], points[10] }, body, Stretch, out _));
            Assert.False(CatchUpHop.TryFitConic(null, body, Stretch, out _));
        }

        /// <summary>The plan's section 4.1 on the committed flight: the tug's hop from Station A to B,
        /// flown at 1x with no on-rails coast.</summary>
        [Fact]
        public void CommittedShortHop_BurnPoint_Conic_AndLapsAtFiveMetersPerSecond()
        {
            RouteDestinationLockTests.Loaded f = RouteDestinationLockTests.Load();
            Recording leg = f.Committed[RouteDestinationLockTests.IndexOf(f, RouteDestinationLockTests.TugToB)];
            Assert.True(CatchUpHop.TryChooseBurnPoint(new CatchUpBurnPointQuery
            {
                UndockUT = leg.StartUT, ApproachStartUT = RouteDestinationLockTests.FirstBDockUT,
                Firings = MeasuredOrbit.BuildFiringSpans(leg.PartEvents),
            }, out CatchUpBurnPoint p));
            Assert.Equal(502.03, p.StretchStartUT, 2);
            Assert.Equal(564.83, p.StretchEndUT, 2);

            var samples = leg.TrackSections
                .SelectMany(s => (s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames : s.frames)
                    ?? new List<TrajectoryPoint>())
                .OrderBy(t => t.ut)
                .Select(t => new MeasuredOrbit.Sample(t.ut, t.latitude, t.longitude, t.altitude)).ToList();
            Assert.True(CatchUpHop.TryFitConic(samples, StationMeetingPointTests.Kerbin, p, out CatchUpConicFit fit));
            Assert.True(fit.MisfitMeters < 1.0, "misfit " + fit.MisfitMeters);
            Assert.InRange(Lap(fit.Conic.SemiMajorAxis, KerbinMu), 1955.8, 1956.8);

            // B 10 degrees ahead at 5 m/s. The ship's own lap is 0.84 s under B's, which helps it
            // catch up: eight laps, not the nine a ship on B's own lap needs; and its orbit is not
            // round, so the low side is 90 km up.
            var q = new CatchUpHopQuery
            {
                Flown = fit.Conic, TargetLapSeconds = 1957.13, LateSeconds = 54.4, Limits = Kerbin(),
                FuelShareOfSpeed = 5.0 / fit.Conic.SpeedAtP, MaxLaps = 30,
            };
            CatchUpHopResult r = CatchUpHop.Solve(q);
            Assert.Equal(8, r.Laps);
            Assert.Equal(1950.33, r.LapSeconds, 2);
            Assert.InRange(r.TotalDeltaV, 4.55, 4.67);
            Assert.InRange(r.PeriapsisRadius, 689500.0, 689700.0);
            AssertMeets(q, r);
            CatchUpHopResult nine = CatchUpHop.Bend(q, 9, 9);
            Assert.Equal(1951.09, nine.LapSeconds, 2);
            Assert.InRange(nine.TotalDeltaV, 3.95, 4.07);
        }
    }
}
