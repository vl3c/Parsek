using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Product bugs of loops and routes that no row of the matrix shows, each under its todo id
    /// (docs/dev/todo-and-known-bugs.md): an open one is pinned as it is, a fixed one the way it is now. And the two misses
    /// that are the test's body table and the save's date, not a bug. A cell that a fix reds is turned round, not removed.
    /// </summary>
    [Collection("Sequential")]
    public class LoopDefectPinsTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public LoopDefectPinsTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            Parsek.Reaim.GroundLaunch.OffForTesting = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ FAR-WATCH-READS-ANOTHER-PLACE-IN-A-WAIT

        // The mirror of ReplayProbeTests.HeldAtTheEdge: before leaving, the clock is held a minute short of the joint, inside
        // the home planet's orbit, so the read and the draw agree.
        [Theory]
        [InlineData("duna-direct-landing-recorded")]
        [InlineData("jool-pol-recorded")]
        public void HeldBeforeLeavingHome_TheReadPlaceIsTheDrawnOne(string fixture)
        {
            Parsek.Reaim.GroundLaunch.OffForTesting = true; // a start whose launch hour cannot turn it still waits there
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            var probe = new ReplayProbe(f);
            List<AuditWait> waits = RuleAudit.Run(f, 5).Launches.SelectMany(l => l.Waits)
                .Where(x => x.Body == "Kerbin" && x.Seconds > 60.0).ToList();
            Assert.NotEmpty(waits);
            foreach (AuditWait w in waits)
            {
                double live = w.LiveUT + 0.5 * w.Seconds;
                ProbeGhost g = probe.Flight(live).First(x => !x.NextCopy && Math.Abs(x.ReplayUT - w.ReplayUT) < 1.0);
                Assert.True(g.Placed, g.Reason);
                Assert.True(probe.ReadAtJoint(g.Member, live, g.ReplayUT, out Vector3d read));
                Assert.True((read - g.Pos).magnitude < 1.0, w.Seconds + " s wait: " + (read - g.Pos).magnitude + " m");
            }
        }

        // ------------------------------------------------------------------ LOOP-MAP-MARKER-OFF-BESIDE-A-STATION

        // Beside a station that was recorded in the same flight the marker is placed from the section's body-fixed samples,
        // turned with the station: the section names it by its recording. It was 1,000 to 1,400 km from the ship.
        [Fact]
        public void BesideAStationOfTheSameFlight_TheMapMarkerStandsWithTheShip()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-direct-recorded").AsRoute();
            AuditRow undock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Undock);
            var probe = new ReplayProbe(f);
            double Off(double after, out ProbeGhost g)
            {
                double live = undock.LiveUT + after;
                g = probe.Flight(live).Single(x => x.Member == undock.Event.Member && !x.NextCopy);
                Assert.True(probe.Map(g.Member, live, out ProbeGhost m) && m.Placed, m.Reason);
                return (m.Pos - g.Pos).magnitude;
            }
            double beside = Off(20.0, out ProbeGhost near), later = Off(200.0, out ProbeGhost away);
            output.WriteLine(beside + " m beside the station, " + later + " m after");
            Assert.Equal(undock.Event.StationPid, near.Beside);
            Assert.Equal(0u, away.Beside);
            Assert.True(beside < 1000.0, beside + " m beside the station");
            Assert.True(later < 10.0, later + " m after");
        }

        // ------------------------------------------------------------------ ROUTE-RETURN-TO-START-STATION-OLD-PHASE

        // Station A is read twice: at the undock for the way out, and at the dock the way back ends at, because the undock
        // changed its orbit.
        [Fact]
        public void TheReturnToStationA_UsesThePhaseReadAtItsOwnDock()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-stay-recorded").AsRoute();
            Assert.True(f.Unit.Launches.TryGetStartStation(out uint pid, out double bias, out _));
            Assert.Equal(f.Trip().StartStationPid, pid);
            Assert.InRange(bias, -3.2, -3.0);
            Assert.True(f.Unit.Launches.TryGetStartStation(out pid, out double back, out _, f.Trip().Stops.Last().DockUT));
            Assert.Equal(f.Trip().StartStationPid, pid);
            output.WriteLine("read " + bias + " s at the undock, " + back + " s at the way back's dock");
            Assert.True(Math.Abs(back - bias) > 1.0, back + " s");
        }

        // ------------------------------------------------------------------ REAIM-LANDING-ARRIVAL-TURN

        // A re-aimed launch hands the engine its orbits and no samples, so what was flown on samples is named to it: the
        // launch side, a turned arrival (the Jool tour), and since 2026-12-24 an arrival that does not turn (Duna).
        // catches: a ship that stands still in the flight scene through each burn at the target while its map marker,
        // placed from the recording, goes on, and one placed beside the orbits before and after the burn.
        [Theory]
        [InlineData("jool-tour-recorded", 28907655.5, 28908277.4)]
        [InlineData("jool-tour-recorded", 28945545.6, 28946187.0)]
        [InlineData("duna-one-recorded", 70960611.1, 70960696.4)]
        public void ABurnAtTheTarget_IsDrawnInFlight_AsOnTheMap(string fixture, double from, double to)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            var probe = new ReplayProbe(f);
            double launch = LaunchTable.First(f.Unit, 1)[0].UT;
            Assert.True(probe.Flight(launch + 30.0).First(x => !x.NextCopy).Placed); // the climb
            double At(double recorded)
            {
                double lo = launch, hi = LaunchTable.First(f.Unit, 2)[1].UT;
                for (int i = 0; i < 80; i++)
                {
                    double mid = 0.5 * (lo + hi);
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, mid, out double head, out _));
                    if (head < recorded) lo = mid; else hi = mid;
                }
                return hi;
            }
            // Relative to the body, in the time between two looks: no step where an orbit meets the samples.
            (string Body, Vector3d Place, double Live) before = default;
            foreach (double ut in new[] { from - 1.0, from + 1.0, from + 5.0, 0.5 * (from + to), to - 5.0, to - 1.0, to + 1.0 })
            {
                double live = At(ut);
                ProbeGhost g = probe.Flight(live).First(x => !x.NextCopy && Math.Abs(x.ReplayUT - ut) < 1.0);
                bool map = probe.Map(g.Member, live, out ProbeGhost m);
                Assert.True(g.Placed, ut + ": " + g.Reason);
                Assert.True(map && m.Placed, ut + ": " + m.Reason);
                Vector3d place = g.Pos - world.BodyPos(g.Body, live);
                double step = before.Body == g.Body ? (place - before.Place).magnitude / Math.Max(0.1, live - before.Live) : 0.0;
                output.WriteLine(FormattableString.Invariant(
                    $"{ut}: {g.Body} r={place.magnitude:F0} flight to map {(m.Pos - g.Pos).magnitude:F0} m, {step:F0} m/s"));
                Assert.InRange((m.Pos - g.Pos).magnitude, 0.0, 1000.0);
                Assert.InRange(step, 0.0, 12000.0);
                before = (g.Body, place, live);
            }
        }

        // ------------------------------------------------------------------ LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP

        // The dock with a station that is in the same recording has two parents, the ship's row and the station's.
        // FindForeignDocks takes docks with one, so the loop finds the dock as the route does, by its time.
        [Fact]
        public void ADockWithAStationOfTheSameFlight_GivesTheRouteAndTheLoopTheSameApproach()
        {
            LoopFlight loop = LoopFlight.Fixture(world, "interbody-route-recorded", "02382fcd").Loop();
            BranchPoint dock = loop.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Dock);
            Assert.Equal(2, dock.ParentRecordingIds.Count);
            var windows = loop.Unit.MemberIndices.ToDictionary(i => i, i => new GhostPlaybackLogic.LoopUnit.MemberWindow(
                loop.Unit.MemberStartUT(i, loop.Committed[i].StartUT), loop.Unit.MemberEndUT(i, loop.Committed[i].EndUT)));
            Assert.Empty(StationMeetingDiagnostic.FindForeignDocks(loop.Tree, windows, loop.Committed));
            string looped = loop.Unit.StationApproach?.Describe();
            LoopFlight.ResetProduct();
            LoopFlight route = LoopFlight.Fixture(world, "interbody-route-recorded", "02382fcd").AsRoute();
            Assert.NotNull(looped);
            // The loop also hides the station's own piece after the undock; the route ends there.
            string Approach(string plan) => plan.Substring(0, plan.IndexOf(" hiddenAfterDock=", StringComparison.Ordinal));
            Assert.Equal(Approach(route.Unit.StationApproach.Describe()), Approach(looped));
        }

        // A flight that lands on a planet whose ground is not lined up: its samples go with the ground and its orbits do
        // not. catches: the ship leaving its orbit at the start of every burn and coming back at the end, 44,374 km away
        // at the capture of the third launch.
        [Theory]
        [InlineData(0.0, true)]    // the ground as recorded
        [InlineData(65517.859, true)]     // one turn of Duna later
        [InlineData(65717.859, true)]     // 1.1 degrees on
        [InlineData(66000.0, false)]
        [InlineData(32000.0, false)]
        public void SamplesOverTheGround_AreDrawnOnlyWhereTheyJoinTheOrbits(double offset, bool joins)
        {
            var landed = new LoopTurnBackBodies(new HashSet<string> { "Duna" }, null, null);
            Assert.Equal(joins, new LoopTurnBack(offset, landed).StandsWhereItWasInSpace("Duna", 65517.859, 0.0));
            // The wait the clock made is the ground's too, and a body the flight only goes round has none.
            Assert.True(new LoopTurnBack(offset, landed).StandsWhereItWasInSpace("Duna", 65517.859, offset));
            Assert.True(new LoopTurnBack(offset, landed).StandsWhereItWasInSpace("Ike", 65517.862, 0.0));
        }

        // ------------------------------------------------------------------ LOOP-MOON-TOUR-DRIFTS

        // How far a moon may stand from its recorded place at a launch: one whole radius of its sphere.
        [Theory]
        [InlineData("Mun")]
        [InlineData("Minmus")]
        [InlineData("Tylo")]
        public void TheScheduleLetsAMoonMissByItsWholeSphere(string moon)
        {
            var c = new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = moon, PeriodSeconds = world.Bodies.OrbitPeriod(moon) };
            double seconds = MissionPeriodicity.ToleranceSecondsFor(c, world.Bodies);
            Assert.Equal(1.0, seconds * world.Bodies.OrbitalVelocity(moon) / world.Bodies.SoiRadius(moon), 6);
        }

        // Duna turns once in 65517.859 s, Ike goes round in 65517.862 s. The wait at Duna counts Duna's days, so Ike is one
        // second further on at each launch: nothing in a new career (0.0007 of its sphere), 0.078 in a save 580 years old.
        [Fact]
        public void TheWaitAtDuna_CountsDunasDays_NotIkesOrbits()
        {
            using (var old = new ReplayLaneModel("duna-one-recorded"))
            {
                Assert.Equal(old.World.Bodies.RotationPeriod("Duna"), old.Unit.ArrivalAlignPeriodSeconds);
                Assert.True(old.World.Bodies.OrbitPeriod("Ike") - old.Unit.ArrivalAlignPeriodSeconds > 0.003);
                Assert.True(old.SwitchOnUT > 5.0e9);
                Assert.InRange(old.Cross(old.Edges().Single(e => e.To == "Ike"), 0).Ratio, 0.07, 0.09);
            }
            using (var young = new ReplayLaneModel("duna-one-recorded", null, 7.2e7))
                Assert.True(young.Cross(young.Edges().Single(e => e.To == "Ike"), 0).Ratio < 0.001);
        }

        // ------------------------------------------------------------------ no bug: the body table

        // The 0.026 spheres at Pol are in no loop: the recorded orbits themselves do not meet over the rounded table
        // (SplitRuleV4, eccentricity 0.171). With 0.17085 two separate recordings meet to 300 m.
        [Theory]
        [InlineData("pol-orbit-recorded")]
        [InlineData("jool-pol-recorded")]
        public void PolsRecordedEdge_MeetsWithTheUnroundedOrbitOfPol(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            double Gap()
            {
                foreach (Recording rec in f.Committed)
                    for (int k = 1; k < rec.OrbitSegments.Count; k++)
                        if (rec.OrbitSegments[k].bodyName == "Pol" && rec.OrbitSegments[k - 1].bodyName == "Jool")
                        {
                            double ut = rec.OrbitSegments[k].startUT;
                            return (world.OrbitPos(rec.OrbitSegments[k - 1], ut) + world.BodyPos("Jool", ut)
                                - world.OrbitPos(rec.OrbitSegments[k], ut) - world.BodyPos("Pol", ut)).magnitude;
                        }
                throw new InvalidOperationException("no entry into Pol");
            }
            Assert.InRange(Gap(), 27000.0, 28000.0);
            Orbit o = world["Pol"].orbitDriver.orbit;
            world["Pol"].orbitDriver.orbit = new Orbit(o.inclination, 0.17085, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                o.meanAnomalyAtEpoch, o.epoch, o.referenceBody);
            Assert.True(Gap() < 300.0, Gap() + " m");
        }

        // ------------------------------------------------------------------ OPTIMIZER-SPLIT-POINT-MIXES-TWO-BODIES

        private static TrajectoryPoint At(double ut, string body, double lat, double lon, double alt)
            => new TrajectoryPoint { ut = ut, bodyName = body, latitude = lat, longitude = lon, altitude = alt, rotation = UnityEngine.Quaternion.identity };

        private static TrackSection Part(ReferenceFrame frame, SegmentEnvironment env, double from, double to, params TrajectoryPoint[] frames)
            => new TrackSection
            {
                referenceFrame = frame, environment = env, startUT = from, endUT = to, frames = frames.ToList(),
                checkpoints = new List<OrbitSegment>(), source = TrackSectionSource.Active,
            };

        // A cut between a sample over Kerbin and one over the Mun makes no sample that belongs to neither: each half ends at
        // its own. (The blend ends in UnityEngine.Quaternion.Slerp, which no test host has, so reaching it throws here.) With
        // the sample on each body at the edge, as the recorder writes them (PhysicsSoiSectionSplitTests), nothing is blended.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACutAtTheEdge_NeverBlendsTheSamplesOfTwoBodies(bool sampledAtTheEdge)
        {
            var kerbin = new List<TrajectoryPoint> { At(100, "Kerbin", 0.0, 10.0, 11000000.0), At(140, "Kerbin", 0.0, 10.0, 11000000.0) };
            var mun = new List<TrajectoryPoint> { At(160, "Mun", 40.0, 70.0, 2200000.0), At(200, "Mun", 40.0, 70.0, 2200000.0) };
            if (sampledAtTheEdge)
            {
                kerbin.Add(At(150, "Kerbin", 0.0, 10.0, 11000000.0));
                mun.Insert(0, At(150, "Mun", 40.0, 70.0, 2200000.0));
            }
            var rec = new Recording
            {
                RecordingId = "cut-at-the-edge",
                Points = kerbin.Concat(mun).ToList(),
                TrackSections = new List<TrackSection>
                {
                    Part(ReferenceFrame.Absolute, SegmentEnvironment.ExoPropulsive, 100, 150, kerbin.ToArray()),
                    Part(ReferenceFrame.Absolute, SegmentEnvironment.ExoPropulsive, 150, 200, mun.ToArray()),
                },
            };
            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);
            Assert.Equal(sampledAtTheEdge ? 3 : 2, second.Points.Count);
            Assert.All(rec.Points, p => Assert.Equal(("Kerbin", 11000000.0), (p.bodyName, p.altitude)));
            Assert.All(second.Points, p => Assert.Equal(("Mun", 2200000.0), (p.bodyName, p.altitude)));
        }

        // Two places on one body blend, and so do two offsets from one vessel; a place and an offset, or offsets from two
        // vessels, do not.
        [Theory]
        [InlineData(null, null, true)]
        [InlineData("station", "station", true)]
        [InlineData("station", null, false)]
        [InlineData(null, "station", false)]
        [InlineData("station", "tug", false)]
        public void ACut_BlendsOnlySamplesOfOneKind(string beforeAnchor, string afterAnchor, bool blends)
        {
            TrajectoryPoint before = At(140, "Mun", 1.0, 2.0, 3.0), after = At(160, "Mun", 4.0, 5.0, 6.0);
            TrackSection Side(string anchor, double from, double to, TrajectoryPoint p)
            {
                TrackSection s = Part(anchor == null ? ReferenceFrame.Absolute : ReferenceFrame.Relative,
                    SegmentEnvironment.ExoPropulsive, from, to, p);
                s.anchorRecordingId = anchor;
                return s;
            }
            var sections = new List<TrackSection> { Side(beforeAnchor, 100, 150, before), Side(afterAnchor, 150, 200, after) };
            Assert.Equal(blends, RecordingOptimizer.CanBlendSamplesAcrossCut(sections, before, after, out string reason));
            Assert.Equal(blends, reason == null);
            after.bodyName = "Kerbin";
            Assert.False(RecordingOptimizer.CanBlendSamplesAcrossCut(sections, before, after, out reason));
            Assert.Contains("two bodies", reason);
        }
    }
}
