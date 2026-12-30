using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>The path each window of a flight between planets flies (<see cref="WindowPaths"/>, rule G7).</summary>
    [Collection("Sequential")]
    public class WindowPathsTests : IDisposable
    {
        private const double Day = 21600.0;
        private static readonly string[] Planets = { "Moho", "Eve", "Kerbin", "Duna", "Dres", "Jool", "Eeloo" };
        private readonly ITestOutputHelper output;
        private readonly StockTourBodies bodies = new StockTourBodies();

        public WindowPathsTests(ITestOutputHelper output)
        {
            this.output = output;
            WindowPaths.ResetForTesting();
        }

        public void Dispose() => WindowPaths.ResetForTesting();

        internal static double Synodic(TourBody a, TourBody b) => 1.0 / Math.Abs(1.0 / a.LapSeconds - 1.0 / b.LapSeconds);

        private WindowPathTerms Terms(string from, string to, StockTourBodies of = null)
        {
            of = of ?? bodies;
            TourBody a = of.Find(from), b = of.Find(to);
            double mu = of.Find("Sun").Mu, half = 0.5 * (a.Orbit.SemiMajorAxis + b.Orbit.SemiMajorAxis);
            double synodic = Synodic(a, b);
            return new WindowPathTerms
            {
                Launch = a, Target = b, RootMu = mu, LaunchRadius = of.RadiusOf(from), TargetRadius = of.RadiusOf(to),
                RecordedFlightSeconds = Math.PI * Math.Sqrt(half * half * half / mu),
                CadenceSeconds = synodic, SynodicSeconds = synodic, StepSeconds = Math.Min(Day, synodic / 360.0),
                MaxShiftSeconds = 0.2 * synodic, MaxLaterSeconds = double.PositiveInfinity, MayBend = true,
            };
        }

        // A flight flown on the cheapest path of its own window, some way into the game.
        private WindowPathTerms Flown(string from, string to, double timeFactor = 1.0, StockTourBodies of = null)
        {
            WindowPathTerms t = Terms(from, to, of);
            var probe = new WindowPaths(t);
            double best = double.PositiveInfinity, bestAt = 0.0, bestTime = 0.0;
            for (int i = 0; i < 240; i++)
                for (int j = 0; j < 40; j++)
                {
                    double at = t.SynodicSeconds * (1.0 + i / 240.0), time = t.RecordedFlightSeconds * (0.5 + 0.03 * j);
                    double cost = probe.Cost(at, time, false);
                    if (cost < best)
                    {
                        best = cost;
                        bestAt = at;
                        bestTime = time;
                    }
                }
            t.RecordedFlightSeconds = bestTime * timeFactor;
            t.RecordedDepartureUT = bestAt;
            if (timeFactor != 1.0)
            {
                best = double.PositiveInfinity;
                for (int i = -120; i <= 120; i++)
                {
                    double cost = probe.Cost(bestAt + i * t.SynodicSeconds / 800.0, t.RecordedFlightSeconds, false);
                    if (cost < best)
                    {
                        best = cost;
                        t.RecordedDepartureUT = bestAt + i * t.SynodicSeconds / 800.0;
                    }
                }
            }
            t.FirstDepartureUT = t.RecordedDepartureUT + t.SynodicSeconds;
            t.FirstMaxEarlierSeconds = t.MaxShiftSeconds;
            return t;
        }

        public static IEnumerable<object[]> EachPlanet() => Planets.Select(p => new object[] { p });

        [Theory]
        [MemberData(nameof(EachPlanet))]
        public void EveryPairFliesNearTheRecordedTime_ForATenthMoreThanTheCheapest(string from)
        {
            var ic = CultureInfo.InvariantCulture;
                foreach (string to in Planets)
                {
                    if (from == to)
                        continue;
                    WindowPathTerms t = Flown(from, to);
                    var paths = new WindowPaths(t);
                    double dearest = 0.0, dearestToday = 0.0, farthest = 0.0;
                    int other = 0;
                    const int windows = 12;
                    for (int k = 0; k < windows; k++)
                    {
                        WindowPath p = paths.At(k);
                        double nominal = t.FirstDepartureUT + k * t.CadenceSeconds;
                        double today = paths.Cost(nominal, t.RecordedFlightSeconds, true);
                        dearest = Math.Max(dearest, p.Cost / p.Cheapest);
                        dearestToday = Math.Max(dearestToday, today / p.Cheapest);
                        farthest = Math.Max(farthest, Math.Abs(p.FlightTimeChangeSeconds) / t.RecordedFlightSeconds);
                        other += p.Kind == WindowPathKind.NearTheRecordedTime ? 0 : 1;
                        Assert.NotEqual(WindowPathKind.AsRecorded, p.Kind);
                        Assert.True(p.Cost >= 0.995 * p.Cheapest, $"{from}->{to} {k} {paths.Describe(k)}");
                        Assert.True(p.Kind == WindowPathKind.CheapestInRoom || p.Cost <= p.Allowed, $"{from}->{to} {k} {paths.Describe(k)}");
                        if (p.Kind != WindowPathKind.CheapestInRoom)
                            Assert.Equal(p.Kind == WindowPathKind.NearTheRecordedTime,
                                Math.Abs(p.FlightTimeChangeSeconds) <= WindowPaths.NearTime * t.RecordedFlightSeconds * (1 + 1e-9));
                        Assert.Equal(p.Cost, paths.Cost(nominal + p.DepartureOffsetSeconds,
                            t.RecordedFlightSeconds + p.FlightTimeChangeSeconds, true), 3);
                    }
                    output.WriteLine($"{from}->{to}: dearest {dearest.ToString("F2", ic)} (even step {dearestToday.ToString("F2", ic)}) " +
                        $"time off {farthest.ToString("F2", ic)} not near {other}/{windows} looks a window {paths.Looks / windows}");
                }
        }

        [Theory]
        [InlineData("Kerbin", "Duna")]
        [InlineData("Kerbin", "Moho")]
        [InlineData("Kerbin", "Eeloo")]
        [InlineData("Moho", "Dres")]
        [InlineData("Eve", "Jool")]
        [InlineData("Dres", "Eeloo")]
        [InlineData("Eeloo", "Moho")]
        [InlineData("Jool", "Eve")]
        public void TheSearchFindsWhatLookingEverywhereFinds(string from, string to)
        {
            WindowPathTerms t = Flown(from, to);
            var paths = new WindowPaths(t);
            for (int k = 0; k < 6; k++)
            {
                double nominal = t.FirstDepartureUT + k * t.CadenceSeconds, least = double.PositiveInfinity;
                for (int i = -120; i <= 120; i++)
                    for (int j = -40; j <= 40; j++)
                        least = Math.Min(least, paths.Cost(nominal + i / 120.0 * t.MaxShiftSeconds,
                            t.RecordedFlightSeconds * (1.0 + j * 0.005), true));
                WindowPath p = paths.At(k);
                output.WriteLine($"{k} {paths.Describe(k)} everywhere={least.ToString("F0", CultureInfo.InvariantCulture)}");
                if (p.Kind == WindowPathKind.NearTheRecordedTime)
                    Assert.True(p.Cost <= least * 1.01, $"window {k}: {p.Cost} against {least}");
                else
                    Assert.True(least > p.Allowed * 0.99, $"window {k}: {least} was affordable, {p.Allowed}");
            }
        }

        // catches: the quick solver the search runs on (a plan is made in one frame, todo LOOPED-FLIGHTS-LONG-FRAMES)
        // choosing another path than the exact one.
        [Fact]
        public void TheQuickSolverChoosesWhatTheExactOneDoes()
        {
            var random = new Random(7);
            int asked = 0;
            foreach (string from in Planets)
                foreach (string to in Planets)
                    for (int limited = 0; from != to && limited < 2; limited++)
                    {
                        WindowPathTerms t = Terms(from, to);
                        t.RecordedFlightSeconds *= 0.6 + 0.8 * random.NextDouble();
                        t.RecordedDepartureUT = t.SynodicSeconds * 5.0 * random.NextDouble();
                        t.FirstDepartureUT = t.RecordedDepartureUT + t.SynodicSeconds;
                        t.FirstMaxEarlierSeconds = t.MaxShiftSeconds;
                        t.MayBend = limited == 0;
                        if (limited == 1)
                            t.MaxLaterSeconds = 0.05 * t.SynodicSeconds;
                        var quick = new WindowPaths(t);
                        var exact = new WindowPaths(t, UvLambertTransferSolver.Default);
                        for (int window = 0; window < 2; window++, asked++)
                        {
                            var q = quick.At(window);
                            var e = exact.At(window);
                            Assert.True(q.Kind == e.Kind && q.DepartureOffsetSeconds == e.DepartureOffsetSeconds
                                    && q.FlightTimeChangeSeconds == e.FlightTimeChangeSeconds && Math.Abs(q.Cost - e.Cost) < 0.01,
                                $"{from} to {to}, window {window}: {quick.Describe(window)} against {exact.Describe(window)}");
                        }
                    }
            Assert.Equal(168, asked);
        }

        [Fact]
        public void AFastFlightStaysFast_AsFarAsItWasFlown()
        {
            WindowPathTerms t = Flown("Kerbin", "Duna", 0.6);
            var paths = new WindowPaths(t);
            for (int k = 0; k < 8; k++)
            {
                output.WriteLine(paths.Describe(k));
                Assert.NotEqual(WindowPathKind.CheapestInRoom, paths.At(k).Kind);
                Assert.True(paths.At(k).Allowed > 1.1 * paths.At(k).Cheapest);
            }
        }

        [Fact]
        public void AWindowLeavesOnWholeDays_AndAnswersTheSameInAnyOrder()
        {
            WindowPathTerms t = Flown("Kerbin", "Eve");
            var a = new WindowPaths(t);
            var b = new WindowPaths(t);
            for (int k = 0; k < 6; k++)
                a.At(k);
            for (int k = 5; k >= 0; k--)
            {
                Assert.Equal(a.At(k).DepartureOffsetSeconds, b.At(k).DepartureOffsetSeconds);
                Assert.Equal(a.At(k).FlightTimeChangeSeconds, b.At(k).FlightTimeChangeSeconds);
                Assert.Equal(0.0, a.At(k).DepartureOffsetSeconds % t.StepSeconds, 6);
            }
            Assert.Same(WindowPaths.For(t), WindowPaths.For(t));
            t.MaxLaterSeconds = 5.0;
            Assert.NotSame(WindowPaths.For(t), WindowPaths.For(Flown("Kerbin", "Eve")));
        }

        // catches: a window priced with a bend the ship is never drawn on. A flight to a station keeps its recorded
        // way in, so it has only the flat path, and near half a lap that one crosses the poles: Dres at 43 degrees.
        [Theory]
        [InlineData("Dres", 15.0)]
        [InlineData("Eeloo", 15.0)]
        [InlineData("Jool", 8.0)]
        [InlineData("Moho", 25.0)]
        public void AFlightThatMayNotBend_IsPricedOnTheFlatPathItFlies(string to, double mostTiltDeg)
        {
            WindowPathTerms t = Flown("Kerbin", to);
            t.MayBend = false;
            var paths = new WindowPaths(t);
            double steepest = 0.0;
            for (int k = 0; k < 20; k++)
            {
                WindowPath path = paths.At(k);
                double leavesUT = t.FirstDepartureUT + k * t.CadenceSeconds + path.DepartureOffsetSeconds;
                double seconds = t.RecordedFlightSeconds + path.FlightTimeChangeSeconds;
                t.Launch.StateAt(leavesUT, out Vector3d r1, out Vector3d v);
                t.Target.StateAt(leavesUT + seconds, out Vector3d r2, out _);
                Vector3d normal = Vector3d.Cross(r1, v).normalized;
                Assert.True(UvLambertTransferSolver.Default.Solve(t.RootMu, r1, r2, seconds, true, normal, out Vector3d v1, out _));
                double tilt = Vector3d.Angle(Vector3d.Cross(r1, v1), normal);
                steepest = Math.Max(steepest, tilt);
                output.WriteLine($"{tilt.ToString("F1", CultureInfo.InvariantCulture)} deg {paths.Describe(k)}");
                Assert.True(path.Cost <= path.Allowed * 1.000001, paths.Describe(k));
            }
            Assert.InRange(steepest, 0.0, mostTiltDeg);
        }

        [Fact]
        public void AUnitWithoutRoomStaysInIt()
        {
            WindowPathTerms t = Flown("Kerbin", "Moho");
            t.MaxShiftSeconds = 5 * t.StepSeconds;
            t.MaxLaterSeconds = 0.0;
            t.FirstMaxEarlierSeconds = 0.0;
            var paths = new WindowPaths(t);
            Assert.True(paths.At(0).DepartureOffsetSeconds >= 0.0);
            for (int k = 0; k < 8; k++)
            {
                output.WriteLine(paths.Describe(k));
                Assert.InRange(paths.At(k).DepartureOffsetSeconds, -t.MaxShiftSeconds - 1e-6, t.MaxShiftSeconds + 1e-6);
                Assert.True(paths.At(k).FlightTimeChangeSeconds <= 0.0);
            }
        }

        // catches: a window with no path it can afford that flies half the recorded time to come nearer to a price
        // it does not keep to anyway. A long flight that starts again soon after it ends has days, not months, to leave in.
        [Fact]
        public void AWindowWithNoAffordablePath_KeepsNearTheRecordedTime()
        {
            int none = 0;
            foreach (string from in Planets)
                foreach (string to in Planets)
                {
                    if (from == to)
                        continue;
                    WindowPathTerms t = Flown(from, to);
                    t.MaxShiftSeconds = 3 * t.StepSeconds;
                    t.MaxLaterSeconds = 0.0;
                    var paths = new WindowPaths(t);
                    for (int k = 0; k < 8; k++)
                    {
                        WindowPath p = paths.At(k);
                        if (p.Kind != WindowPathKind.CheapestInRoom)
                            continue;
                        none++;
                        Assert.True(Math.Abs(p.FlightTimeChangeSeconds) <= WindowPaths.NearTime * t.RecordedFlightSeconds * (1 + 1e-9),
                            $"{from}->{to} {k} {paths.Describe(k)}");
                    }
                }
            output.WriteLine("no affordable path " + none);
            Assert.True(none > 20, none.ToString());
        }

        // catches: a window on the cheapest path from a side the recorded way in cannot be turned to, where a path
        // nearly as cheap comes in on one it can: the ship steps from one side of the planet to the other.
        [Fact]
        public void AWindowTakesAPathItsWayInCanBeTurnedTo_WhereOneIsNoDearerThanAllowed()
        {
            int turnedTo = 0, left = 0;
            foreach (string from in new[] { "Moho", "Eve", "Duna", "Dres", "Eeloo" })
                foreach (double up in new[] { 0.9, -0.9 })
                {
                    WindowPathTerms t = Flown(from, "Kerbin");
                    var today = new WindowPaths(t);
                    // A way in that begins high over (or under) the planet, for a ship that came down (or up) to it.
                    t.Side = ArrivalSide.Of(new Vector3d(-Math.Sqrt(1.0 - up * up), 0.0, up), new Vector3d(1.0, 0.0, -Math.Sign(up)));
                    Assert.True(t.Side.IsKnown);
                    var paths = new WindowPaths(t);
                    for (int k = 0; k < 12; k++)
                    {
                        WindowPath was = today.At(k), now = paths.At(k);
                        double nominal = t.FirstDepartureUT + k * t.CadenceSeconds;
                        bool Meets(WindowPath p) => !double.IsPositiveInfinity(paths.Cost(nominal + p.DepartureOffsetSeconds,
                            t.RecordedFlightSeconds + p.FlightTimeChangeSeconds, true, true, t.Side));
                        if (Meets(was) || !Meets(now))
                        {
                            left += Meets(now) ? 0 : 1;
                            Assert.Equal(was, now);
                            continue;
                        }
                        turnedTo++;
                        Assert.Equal(was.Kind, now.Kind);
                        Assert.True(now.Cost <= now.Allowed, from + " " + paths.Describe(k));
                    }
                }
            output.WriteLine($"other path {turnedTo}, none {left}");
            Assert.True(turnedTo > 0);
        }

        // The same answer as the turn itself gives the drawn path (OrbitArrivalTurn, its y axis is the pole).
        [Fact]
        public void TheSideOfAnArrival_IsWhatTheTurnFinds()
        {
            var random = new Random(5);
            Vector3d Any() => new Vector3d(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
            int met = 0, missed = 0;
            for (int i = 0; i < 4000; i++)
            {
                Vector3d place = Any(), speed = Any(), arrives = Any();
                ArrivalSide side = ArrivalSide.Of(place, speed);
                if (!side.IsKnown)
                    continue;
                double turn = Math.Atan2(arrives.y, arrives.x) - Math.Atan2(speed.y, speed.x);
                var turned = new Vector3d(place.x * Math.Cos(turn) - place.y * Math.Sin(turn),
                    place.x * Math.Sin(turn) + place.y * Math.Cos(turn), place.z);
                double inward = Vector3d.Dot(turned.normalized, arrives.normalized);
                double steep = Math.Asin(Math.Abs(arrives.z) / arrives.magnitude) * 180.0 / Math.PI;
                bool meets = inward < -0.15 && steep <= OrbitArrivalTurn.MaxVinfLatitudeDeg;
                Assert.Equal(meets, side.Meets(arrives));
                met += meets ? 1 : 0;
                missed += meets ? 0 : 1;
            }
            Assert.True(met > 100 && missed > 100);
            Assert.True(default(ArrivalSide).Meets(Any()));
        }

        // catches: a landing on a planet too slow to wait for, sent on a path from the side its landing place is not on. The way
        // in stands over its ground there, so the time of arrival says where it begins; a planet that turns backwards mirrors it.
        [Theory]
        [InlineData(1210000.0)]
        [InlineData(-1210000.0)]
        public void AWayInOverItsGround_BeginsWhereTheGroundHasTurnedTo(double day)
        {
            const double at = 5e6;
            var place = new Vector3d(-1.0, 0.0, 0.0);
            var inward = new Vector3d(1.0, 0.0, 0.0);
            ArrivalSide side = ArrivalSide.OverItsGround(place * 1e7, inward * 2000.0, at, day);
            Assert.True(side.IsKnown);
            Vector3d Speed(double deg) => new Vector3d(Math.Cos(deg * Math.PI / 180.0), Math.Sin(deg * Math.PI / 180.0), 0.0) * 3000.0;
            for (int part = -8; part <= 24; part++)
            {
                double arrival = at + part / 8.0 * 1210000.0, turned = part * 45.0 * Math.Sign(day);
                Assert.True(side.Meets(Speed(turned), arrival), "from outside " + part);
                Assert.True(side.Meets(Speed(turned + 80.0), arrival) && side.Meets(Speed(turned - 80.0), arrival), "within 80 " + part);
                Assert.False(side.Meets(Speed(turned + 100.0), arrival) || side.Meets(Speed(turned - 100.0), arrival), "past 100 " + part);
                Assert.False(side.Meets(Speed(turned + 180.0), arrival), "through the planet " + part);
            }
            // A quarter day on the two ways round part: only the planet's own way meets the path.
            Assert.False(side.Meets(Speed(-Math.Sign(day) * 100.0), at + 0.25 * 1210000.0));
            // Too steep to turn to, whatever the ground does, and a way in that leaves there or a planet that does not turn.
            Assert.False(side.Meets(new Vector3d(0.05, 0.0, 1.0) * 3000.0, at));
            Assert.False(ArrivalSide.OverItsGround(place, -inward, at, day).IsKnown);
            Assert.False(ArrivalSide.OverItsGround(place, inward, at, 0.0).IsKnown);
            Assert.NotEqual(side, ArrivalSide.OverItsGround(place * 1e7, inward * 2000.0, at + 3600.0, day));
            Assert.NotEqual(side.TellsApart, ArrivalSide.OverItsGround(place * 1e7, inward * 2000.0, at, 0.5 * day).TellsApart);
        }

        [Theory]
        [InlineData(1000.0, 0.0, 1100.0)]
        [InlineData(1000.0, 60.0, 1100.0)]
        [InlineData(1000.0, 400.0, 1400.0)]
        public void ThePriceLimitIsATenth_OrWhatTheRecordedFlightCostMore(double cheapest, double extra, double allowed)
            => Assert.Equal(allowed, WindowPaths.AllowedCost(cheapest, extra), 6);
    }
}
