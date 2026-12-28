using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A flight past several planets, there and back, or out round the Sun, looped as the player does: every launch
    /// keeps the parts near the planets, and the flight scene, the map and the Tracking Station show one ship.</summary>
    [Collection("Sequential")]
    public class TourReplayTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public TourReplayTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private LoopFlight Looped(string name, Action<Mission> change = null)
        {
            ForgedFlights.Make(world, name).PutInStore();
            LoopFlight flight = LoopFlight.FromStore(world, name).Loop(change);
            Assert.Null(flight.Refusal);
            Assert.True(flight.Unit.DrawsEachLaunch, "not a tour");
            return flight;
        }

        // Both ends of every part near a planet are where the arcs meet it, the ground is under the ship, nothing is left out
        // and nothing waits but on the way round the Sun. A moon it goes to stands as recorded but for how its own orbit is
        // stretched and tilted, which no turn makes up for: Ike goes 32 km in and out within a tenth of its lap.
        [Theory]
        [InlineData("kerbin-past-eve-moho")]
        [InlineData("kerbin-past-eve-burn-moho")]
        [InlineData("kerbin-past-eve-duna-airbrake-ike")]
        [InlineData("kerbin-duna-and-back")]
        [InlineData("kerbin-sun-orbit")]
        [InlineData("kerbin-past-duna-jool")]
        [InlineData("kerbin-duna-orbit-sun-orbit")]
        [InlineData("sun-orbit-duna-orbit-jool")]
        [InlineData("sun-orbit-duna-orbit-sun-orbit")]
        [InlineData("kerbin-eve-orbit-duna-orbit-and-back")]
        [InlineData("kerbin-past-mun-duna")]
        [InlineData("kerbin-tilted-past-mun-duna")]
        public void EveryLaunch_KeepsTheRules(string name)
        {
            LoopFlight flight = Looped(name);
            AuditResult audit = RuleAudit.Run(flight, 3);
            output.WriteLine(audit.Table());
            Assert.Equal(3, audit.Launches.Count);
            List<RuleBreak> broken = Situations.Judge(flight, audit);
            Assert.DoesNotContain(broken, b => b.Rule != LoopRule.EdgeJump);
            Assert.All(audit.Of(LoopEventKind.Edge), r => Assert.InRange(r.SphereFraction, 0.0, r.Event.Body == "Ike" ? 0.03 : 1e-4));
            Assert.All(audit.Of(LoopEventKind.Edge), r => Assert.InRange(r.CornerDeg, 0.0, 10.0));
            // Laps, with a part of one, and a stay on the ground are as long as the way on needs.
            Assert.All(audit.Launches.SelectMany(l => l.Waits)
                    .Where(w => w.Where != WaitWhere.Laps && w.Where != WaitWhere.Circling && w.Where != WaitWhere.Landed),
                w => Assert.Equal("Sun", w.Body));
        }

        // An arc stretched on the way is two orbits to the census that differ in time alone: a clock jump from the first
        // half over the edge is measured like a frame before it. A frame before the bend of an arc is on another orbit, so
        // it is not measured.
        [Theory]
        [InlineData("kerbin-past-eve-moho")]
        [InlineData("kerbin-past-eve-burn-moho")]
        [InlineData("kerbin-duna-and-back")]
        public void TheCrossingCensus_ReadsAnArcFromBothItsHalves(string name)
        {
            using (var m = new ReplayLaneModel("pad-runway-pair", null, double.NaN, "forged-" + name))
            {
                double next = MissionsWindowUI.ComputeNextRelaunchUT(m.Unit, m.SwitchOnUT);
                Assert.False(double.IsNaN(MissionsWindowUI.ComputeNextRelaunchUT(m.Unit, next + 1.0)));
                foreach (ReplayLaneModel.Edge e in m.Edges().Where(x => x.From == "Sun"))
                {
                    int fromAfar = 0;
                    for (int launch = 0; launch < 2; launch++)
                        foreach (double before in new[] { 48.0, 3e5, 1.2e6 })
                        {
                            Parsek.MapRender.SeamCrossingTracker.Crossing c = m.Cross(e, launch, before);
                            string what = "launch " + launch + " Sun>" + e.To + " " + before + " " + c.Verdict + " " + c.Why + " " + c.Ratio;
                            if (before > 48.0 && c.Why == Parsek.MapRender.SeamCrossingTracker.WhyOldLeg)
                                continue;
                            Assert.True(c.Verdict == "clean" && c.Ratio < 1e-4, what);
                            fromAfar += before > 48.0 ? 1 : 0;
                        }
                    Assert.InRange(fromAfar, 1, 4);
                }
            }
        }

        // The frame of lane FFL-31 (2026-12-25_0018) in which the part of a lap flown again round Eve ends. The map
        // vessel is Placed and put on the next orbit in that one frame, so it has no clock to compare: the orbit it
        // circled on was kept and drawn on the new clock, and the icon stood 646 km ahead on its orbit.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhereThePartOfALapEnds_TheMapIconStaysInItsPlace(bool trackedClock)
        {
            const uint pid = 658077967;
            using (var m = new ReplayLaneModel("pad-runway-pair", null, double.NaN, "forged-kerbin-eve-orbit-duna-ground-and-back"))
            {
                var units = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [m.Unit.OwnerIndex] = m.Unit },
                    m.Unit.MemberIndices.ToDictionary(i => i, i => m.Unit.OwnerIndex));
                double launch = MissionsWindowUI.ComputeNextRelaunchUT(m.Unit, m.SwitchOnUT);
                double before = launch + 5153732.0, past = launch + 5153912.0; // the lane's stops on either side
                int ship = m.Unit.MemberIndices.Single(i => GhostMapPresence.TryResolveCirclingSegments(
                    i, before, units, out _, out _, out _));
                Assert.True(GhostMapPresence.TryResolveCirclingSegments(
                    ship, before, units, out List<OrbitSegment> circling, out _, out _));
                Recording rec = m.Committed[ship];
                while (past - before > 0.001)
                {
                    double middle = 0.5 * (before + past);
                    if (GhostMapPresence.TryResolveCirclingSegments(ship, middle, units, out _, out _, out _)) before = middle;
                    else past = middle;
                }
                double Head(double live) => GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    ship, rec.StartUT, rec.EndUT, live, units, out _);
                double Shift(double live) => GhostMapPresence.ResolveMapLoopEpochShift(ship, rec,
                    GhostMapPresence.TrackingStationGhostSource.Segment, live, Head(live), units);
                double oldShift = Shift(before), newShift = Shift(past);
                OrbitSegment circled = circling[circling.Count - 1];
                Assert.True(GhostMapPresence.TryResolveReaimedCoveringSegment(
                    ship, rec.RecordingId, rec.OrbitSegments, past, Head(past), units, default(OrbitSegment), out OrbitSegment next));
                CelestialBody eve = m.World["Eve"];
                Vector3d Place(OrbitSegment s, double recordedUT) => ReaimKeptFirstLegTests.At(s, eve, recordedUT);
                Vector3d right = Place(next, past - newShift);
                Assert.InRange((Place(circled, before - oldShift) - right).magnitude, 0.0, 10.0);
                Assert.InRange((Place(circled, past - newShift) - right).magnitude, 645000.0, 647000.0);

                Parsek.MapRender.ShadowRenderDriver.Reset();
                try
                {
                    Parsek.MapRender.ShadowRenderDriver.SetStockConicSeedForTesting(pid, 13551, circled, "Eve");
                    if (trackedClock)
                        GhostMapPresence.ghostOrbitEpochShift[pid] = oldShift;
                    else
                        GhostMapPresence.ghostOrbitEpochShift.Remove(pid); // as MarkGhostVesselPlaced leaves it
                    Orbit applied = ReaimKeptFirstLegTests.OrbitOf(next, eve);
                    Assert.True(GhostMapPresence.ReplaceSeedOfAnotherClock(
                        pid, 13552, applied, next, eve, GhostMapPresence.StoredEpochShift(pid), newShift, () => past));
                    Assert.False(Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(pid, 13552, out _, out _));
                    Assert.InRange((applied.getRelativePositionAtUT(past) - right).magnitude, 0.0, 1.0);
                }
                finally
                {
                    Parsek.MapRender.ShadowRenderDriver.Reset();
                    GhostMapPresence.ghostOrbitEpochShift.Remove(pid);
                }
            }
        }

        [Theory]
        [InlineData("kerbin-past-eve-moho")]
        [InlineData("kerbin-past-eve-burn-moho")]
        [InlineData("kerbin-past-eve-duna-airbrake-ike")]
        [InlineData("kerbin-duna-and-back")]
        [InlineData("kerbin-duna-orbit-and-back")]
        [InlineData("kerbin-duna-long-stay-and-back")]
        [InlineData("kerbin-vall-ground-and-back")]
        [InlineData("kerbin-eve-orbit-duna-ground-and-back")]
        [InlineData("kerbin-sun-orbit")]
        [InlineData("sun-orbit-duna-orbit-jool")]
        [InlineData("sun-orbit-duna-orbit-sun-orbit")]
        [InlineData("kerbin-past-duna-jool")]
        public void TheMap_ShowsTheShipWhereTheFlightSceneDoes(string name)
        {
            LoopFlight flight = Looped(name);
            var probe = new ReplayProbe(flight);
            var at = LaunchTable.First(flight.Unit, 2);
            int both = 0;
            double worst = 0.0;
            string where = "";
            for (int launch = 0; launch < 2; launch++)
            {
                Assert.True(flight.Unit.RelaunchSchedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing));
                for (int n = 0; n < 400; n++)
                {
                    double live = at[launch].UT + timing.EffectiveSpanSeconds * (n + 0.37) / 400.0;
                    foreach (ProbeGhost g in probe.Flight(live))
                    {
                        Assert.True(g.Placed, g.Reason + " at " + g.ReplayUT);
                        if (!probe.Map(g.Member, live, out ProbeGhost m))
                            continue;
                        Assert.True(m.Placed, "map: " + m.Reason + " at " + m.ReplayUT);
                        both++;
                        double off = (m.Pos - g.Pos).magnitude;
                        if (off > worst)
                        {
                            worst = off;
                            where = "launch " + launch + " member " + g.Member + " replay " + g.ReplayUT + " map " + m.ReplayUT + " " + g.Body + "/" + m.Body;
                        }
                    }
                }
            }
            output.WriteLine(both + " places, worst " + worst + " m " + where);
            Assert.True(both > 700, both + " places");
            Assert.True(worst < 5.0, "worst " + worst + " m " + where);
        }

        // A round orbit is left at any point of a lap: from where the first half ends the ship goes on round it to where the second
        // begins, in the flight scene and on the map.
        [Theory]
        [InlineData("kerbin-duna-orbit-and-back", 1)]
        [InlineData("kerbin-eve-orbit-duna-orbit-and-back", 2)]
        [InlineData("kerbin-eve-orbit-duna-ground-and-back", 1)]
        public void APartOfALap_JoinsTheTwoHalves(string name, int stays)
        {
            JoinsTheTwoHalves(Looped(name), stays);
        }

        private void JoinsTheTwoHalves(LoopFlight flight, int stays, bool wholeLaps = false)
        {
            var probe = new ReplayProbe(flight);
            var first = LaunchTable.First(flight.Unit, 3);
            for (int launch = 0; launch < 3; launch++)
            {
                Assert.True(flight.Unit.RelaunchSchedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing));
                var parts = timing.Inserts.Where(w => w.Circling).ToList();
                Assert.InRange(parts.Count, wholeLaps ? 0 : stays, stays);
                foreach (LoopInsert part in parts)
                {
                    double laps = part.Seconds / part.LapSeconds;
                    if (wholeLaps)
                        Assert.Equal(Math.Round(laps), laps, 9);
                    else
                        Assert.InRange(laps, 0.0, 1.0);
                    double begins = first[launch].UT + GhostPlaybackLogic.CompressSpanUT(part.AtUT, timing.Cuts) - flight.Unit.SpanStartUT
                        + timing.Inserts.Where(w => w.AtUT < part.AtUT).Sum(w => w.Seconds);
                    double speed = Math.Sqrt(flight.World.Bodies.GravParameter(part.Orbit.bodyName) / part.Orbit.semiMajorAxis);
                    // A frame before and after both ends, and on the way.
                    foreach (double at in new[] { 0.0, 0.3, 0.7, 1.0 })
                    {
                        double live = begins + at * part.Seconds;
                        ProbeGhost before = Assert.Single(probe.Flight(live - 0.5), g => g.Placed), after = Assert.Single(probe.Flight(live + 0.5), g => g.Placed);
                        double moved = (after.Pos - flight.World.BodyPos(after.Body, live + 0.5) - before.Pos + flight.World.BodyPos(before.Body, live - 0.5)).magnitude;
                        output.WriteLine("launch " + launch + " " + part.Orbit.bodyName + " " + at + " of " + part.Seconds + " s: " + moved + " m, "
                            + speed + " m/s");
                        Assert.Equal(part.Orbit.bodyName, before.Body);
                        Assert.InRange(moved, 0.95 * speed, 1.05 * speed);
                        Assert.True(probe.Map(after.Member, live + 0.5, out ProbeGhost map) && map.Placed, map.Reason);
                        Assert.InRange((map.Pos - after.Pos).magnitude, 0.0, 5.0);
                    }
                }
            }
        }

        // Past the Mun on the way to Duna: the ship leaves at every window, within half a lap of the Mun of the best time, on the day the Mun
        // stands right; it launches from its own ground and goes on round its low orbit until the Mun is met.
        // Out of a tilted orbit it goes round in whole laps, and leaves a little off the best direction.
        [Theory]
        [InlineData("kerbin-past-mun-duna", false)]
        [InlineData("kerbin-tilted-past-mun-duna", true)]
        public void PastTheMun_EveryWindowHasALaunchThatMeetsIt(string name, bool wholeLaps)
        {
            LoopFlight flight = Looped(name);
            JoinsTheTwoHalves(flight, 1, wholeLaps);
            double Lap(string body) => flight.World.Bodies.OrbitPeriod(body);
            double window = 1.0 / (1.0 / Lap("Kerbin") - 1.0 / Lap("Duna"));
            var at = LaunchTable.First(flight.Unit, 6);
            for (int launch = 1; launch < 6; launch++)
            {
                output.WriteLine(launch + " " + (at[launch].UT - at[launch - 1].UT) / 21600.0 + " days, window " + window / 21600.0);
                // Duna's orbit is stretched, so its windows come some weeks sooner or later themselves.
                Assert.InRange(at[launch].UT - at[launch - 1].UT, 0.9 * window, 1.1 * window);
            }
        }

        // To Duna and back: the time on the ground is what the way home needs, so the ship leaves at the first window after it is home.
        [Theory]
        [InlineData("kerbin-duna-and-back")]
        [InlineData("kerbin-duna-orbit-and-back")]
        public void ThereAndBack_LeavesAtTheFirstWindowAfterItIsHome(string name)
        {
            LoopFlight flight = Looped(name);
            var at = LaunchTable.First(flight.Unit, 6);
            for (int launch = 0; launch < 6; launch++)
            {
                Assert.True(flight.Unit.RelaunchSchedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing));
                output.WriteLine(launch + " " + at[launch].UT / 9201600.0 + " y, span " + timing.EffectiveSpanSeconds / 9201600.0 + " y, fits " + timing.WithinTolerance
                    + " " + timing.Path);
            }
            for (int launch = 0; launch < 6; launch++)
            {
                flight.Unit.RelaunchSchedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing);
                Assert.True(timing.WithinTolerance, "launch " + launch);
                // One run at a time, and Kerbin and Duna meet every 2.14 years.
                if (launch > 0)
                    Assert.InRange((at[launch].UT - at[launch - 1].UT) / 9201600.0, 1.9, 4.6);
            }
        }
    }
}
