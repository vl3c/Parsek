using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight round the Sun that circles round its target before it flies on to a moon there
    /// (<see cref="OrbitWaitArrivalAim"/>): it comes in as its path leads it, and goes on round that orbit until the
    /// moon is in reach.
    /// </summary>
    [Collection("Sequential")]
    public class OrbitWaitArrivalTests : IDisposable
    {
        private const int Launches = 12;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public OrbitWaitArrivalTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private LoopFlight Played(params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "waits in orbit";
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // Jool and Eve are reached on tilted orbits, so the ship first burns into the plane of the equator.
        private LoopFlight ByWayOfALevelOrbit(string planet, double height, string moon, bool lands)
            => Played(planet == "Duna" ? new[] { Pad, Stop.Orbit(planet, height, 3), There(moon, lands) }
                : new[] { Pad, Stop.Orbit(planet, height), Stop.Orbit(planet, height, 3, 0.0), There(moon, lands) });

        private static Stop There(string moon, bool lands) => lands ? Stop.Ground(moon) : Stop.Orbit(moon, 50e3, 2);

        private static OrbitWaitArrivalAim AimOf(LoopFlight l) => l.Unit.ReaimPlan.Value.MoonAim as OrbitWaitArrivalAim;

        [Theory]
        [InlineData("Duna", 80e3, "Ike", false)]
        [InlineData("Duna", 80e3, "Ike", true)]
        [InlineData("Eve", 150e3, "Gilly", false)]
        [InlineData("Jool", 1000e3, "Laythe", false)]
        [InlineData("Jool", 1000e3, "Tylo", true)]
        [InlineData("Jool", 1000e3, "Bop", false)]
        [InlineData("Jool", 1000e3, "Pol", true)]
        [InlineData("Duna", 1000e3, "Ike", false)]
        public void TheShipWaitsForTheMoonInThatOrbit_AndNowhereElse(string planet, double height, string moon, bool lands)
        {
            LoopFlight l = ByWayOfALevelOrbit(planet, height, moon, lands);
            Assert.NotNull(AimOf(l));
            Assert.True(l.Unit.ReaimPlan.Value.LandingHold.WaitsInOrbit);
            AuditResult audit = RuleAudit.Run(l, Launches);
            output.WriteLine(audit.Table());
            foreach (AuditWait w in audit.Launches.SelectMany(a => a.Waits))
                output.WriteLine(FormattableString.Invariant($"launch {w.Launch} {w.Where} {w.Seconds:F0}s at {w.ReplayUT:F0} {w.Body}"));
            Assert.Equal(Launches, audit.Launches.Count());
            Assert.All(audit.Launches, a =>
            {
                Assert.DoesNotContain(a.Waits, w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 1.0);
                Assert.InRange(a.Waits.Where(w => Math.Abs(w.ReplayUT - AimOf(l).LeaveUT) < 5.0).Sum(w => w.Seconds),
                    0.0, world.Bodies.OrbitPeriod(moon));
            });
            Assert.All(audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && (r.Event.Body == planet || r.Event.Body == moon)),
                r => Assert.True(r.SphereFraction < 0.001, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m"));
            if (lands)
                Assert.InRange(audit.Worst(LoopEventKind.Landing), 0.0, 1.0);
        }

        // catches: a ship that stands still while the clock does, or jumps as it starts or ends its wait. Every second
        // of the wait is flown at the speed of the orbit and at its height.
        [Fact]
        public void TheShipGoesOnRound_WhileTheClockWaits()
        {
            LoopFlight l = ByWayOfALevelOrbit("Duna", 80e3, "Ike", false);
            AuditResult audit = RuleAudit.Run(l, 4);
            var probe = new ReplayProbe(l);
            double radius = world["Duna"].Radius + 80e3, speed = Math.Sqrt(world["Duna"].gravParameter / radius);
            int waits = 0;
            foreach (AuditWait w in audit.Launches.SelectMany(a => a.Waits).Where(w => Math.Abs(w.ReplayUT - AimOf(l).LeaveUT) < 5.0))
            {
                waits++;
                Vector3d? before = null;
                const double Step = 7.0;
                for (double live = w.LiveUT - 40.0; live < w.LiveUT + w.Seconds + 10.0; live += Step)
                {
                    ProbeGhost g = probe.Flight(live).Single();
                    Assert.True(g.Placed, g.Reason);
                    Assert.Equal("Duna", g.Body);
                    Vector3d place = g.Pos - world.BodyPos("Duna", live);
                    Assert.InRange(place.magnitude, 0.999 * radius, 1.001 * radius);
                    if (before.HasValue)
                        Assert.InRange((place - before.Value).magnitude, 0.99 * speed * Step, 1.01 * speed * Step);
                    before = place;
                    Assert.True(probe.Map(g.Member, live, out ProbeGhost onMap), "no place on the map");
                    Assert.InRange((onMap.Pos - g.Pos).magnitude, 0.0, 100.0);
                }
            }
            Assert.True(waits >= 3, waits + " waits");
        }

        // catches: a launch on a path of its own (rule G7), at the planet earlier or later than recorded, whose wait in
        // the orbit is flown on the way there: the clock stands at two instants.
        [Fact]
        public void ALaunchThatIsEarlyOrLateAtThePlanet_StillWaitsInTheOrbit()
        {
            LoopFlight l = ByWayOfALevelOrbit("Duna", 80e3, "Ike", false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            double leaveUT = AimOf(l).LeaveUT, arrivalUT = unit.ReaimPlan.Value.RecordedArrivalUT;
            Assert.Equal(leaveUT, unit.OrbitWaitUT);
            int both = 0;
            for (long k = 0; k < 6; k++)
            {
                double atPlanet = unit.PathClock.ArrivesLaterSeconds(k), wait = unit.PathClock.OrbitWaitSeconds(k);
                output.WriteLine(FormattableString.Invariant($"launch {k}: {atPlanet:F0} s later at Duna, {wait:F0} s in the orbit"));
                both += Math.Abs(atPlanet) > 60.0 && wait > 60.0 ? 1 : 0;
                Assert.Equal(atPlanet, unit.PathClock.AtTargetLaterSeconds(k, leaveUT - 10.0), 6);
                Assert.Equal(atPlanet + wait, unit.PathClock.AtTargetLaterSeconds(k, leaveUT + 10.0), 6);
                double middle = unit.PathClock.EndUT(k) - (unit.SpanEndUT - leaveUT) - 0.5 * wait;
                if (!(wait > 60.0))
                    continue;
                GhostPlaybackLogic.SpanLoopFrame frame = GhostPlaybackLogic.ComputeUnitLoopFrame(unit, middle);
                Assert.Equal(leaveUT - GhostPlaybackLogic.AimedArrivalStandSeconds, frame.LoopUT, 6);
                Assert.InRange(frame.CoastLeadSeconds, 0.5 * wait - 2.0, 0.5 * wait + 2.0);
                Assert.Equal(AimOf(l).ShipRecordingId, unit.ShipThatFliesOnAt(frame.LoopUT));
                Assert.Equal(wait, GhostPlaybackLogic.ArrivesLaterSecondsAt(unit, middle, leaveUT), 6);
                Assert.Equal(atPlanet, GhostPlaybackLogic.ArrivesLaterSecondsAt(unit, middle, arrivalUT), 6);
            }
            Assert.True(both >= 2, both + " launches with both");
        }

        // Only a round, level orbit may be left anywhere.
        [Fact]
        public void FromATiltedOrbit_TheShipArrivesLaterInstead()
        {
            LoopFlight l = Played(Pad, Stop.Orbit("Jool", 1000e3, 3), Stop.Orbit("Tylo", 50e3, 2));
            Assert.Null(AimOf(l));
            Assert.Equal("Tylo", l.Unit.ReaimPlan.Value.ArrivalMoon);
            Assert.Contains(log, s => s.Contains("no wait for Tylo in an orbit round Jool: "));
        }

        // catches: a high orbit from which some launches come by the way to the moon less than once in its lap, and
        // jump inside the planet's space when their wait ends.
        [Theory]
        [InlineData("Duna", 1800e3, "Ike")]
        [InlineData("Jool", 16000e3, "Laythe")]
        public void FromAnOrbitAsSlowAsTheMoon_TheShipDoesNotWaitThere(string planet, double height, string moon)
        {
            LoopFlight l = ByWayOfALevelOrbit(planet, height, moon, false);
            Assert.Null(AimOf(l));
            Assert.Contains(log, s => s.Contains("no wait for " + moon + " in an orbit round " + planet + ": the ship goes round too slowly"));
        }

        [Fact]
        public void WithoutAnOrbitOnTheWay_NothingChanges()
            => Assert.Null(AimOf(Played(Pad, Stop.Orbit("Ike", 50e3, 2))));

        // catches: a run launched by 1.0.5 whose wait moves from the planet's edge into the orbit halfway.
        [Fact]
        public void ARunLaunchedByAnEarlierVersion_KeepsItsClock()
        {
            LoopFlight l = ByWayOfALevelOrbit("Duna", 80e3, "Ike", false);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
            Assert.False(earlier.ReaimPlan?.MoonAim is OrbitWaitArrivalAim);
            Assert.NotEqual(l.Unit.ArrivalHoldAtUT, earlier.ArrivalHoldAtUT);
        }
    }
}
