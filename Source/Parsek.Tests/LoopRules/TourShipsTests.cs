using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>The ships and stages beside the one that flies a tour, and what the map drives its icon with.</summary>
    [Collection("Sequential")]
    public class TourShipsTests : IDisposable
    {
        private const string Moho = "kerbin-past-eve-moho", Back = "kerbin-duna-and-back";
        private readonly LoopWorld world;

        public TourShipsTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private LoopFlight Tour(string name, Action<LoopFlight> change = null, bool tour = true)
        {
            ForgedFlights.Make(world, name).PutInStore();
            LoopFlight flight = LoopFlight.FromStore(world, name);
            change?.Invoke(flight);
            flight = flight.Loop();
            Assert.Null(flight.Refusal);
            Assert.True(flight.Unit.DrawsEachLaunch == tour, tour ? "not a tour" : "a tour");
            return flight;
        }

        private static double EndOfFirst(LoopFlight flight)
        {
            double launchUT = LaunchTable.First(flight.Unit, 1)[0].UT;
            Assert.True(flight.Unit.RelaunchSchedule.TryGetLaunchTiming(0, out LaunchTimingEntry timing));
            return launchUT + timing.EffectiveSpanSeconds;
        }

        // ------------------------------------------------------------------ other ships

        // A part of the ship goes on into an orbit round the Sun by itself.
        private LoopFlight WithAPartRoundTheSun(ForgedFlight f, string from, double partsAfterSeconds, Func<Vector3d, Vector3d, double, Vector3d> leaves)
        {
            f.PutInStore();
            var bodies = (ITourBodies)world.Bodies;
            TourBody planet = bodies.Find(from), sun = bodies.Find("Sun");
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == from));
            OrbitSegment coast = ship.OrbitSegments.First(s => s.bodyName == from && s.endUT - s.startUT > 2.0 * partsAfterSeconds);
            double parts = coast.startUT + partsAfterSeconds, exit = parts;
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, planet.Mu, out TwoBodyOrbit orbit);
            orbit.GetStateAtUT(parts, out Vector3d at, out Vector3d velocity);
            Assert.True(TwoBodyOrbit.TryCreate(at, leaves(at, velocity, planet.Mu), planet.Mu, parts, out TwoBodyOrbit away));
            Vector3d p, v;
            bool wasInside = false;
            do
            {
                exit += 10.0;
                away.GetStateAtUT(exit, out p, out v);
                wasInside |= p.magnitude < 0.9 * planet.SoiRadius;
            }
            while (!wasInside || p.magnitude < planet.SoiRadius);
            planet.StateAt(exit, out Vector3d planetPos, out Vector3d planetVel);
            Assert.True(TwoBodyOrbit.TryCreate(planetPos + p, planetVel + v, sun.Mu, exit, out TwoBodyOrbit round));
            var part = new Recording
            {
                RecordingId = "part", TreeId = f.Tree.Id, VesselName = "Part", VesselPersistentId = 777u,
                RecordedVesselGuid = Guid.NewGuid().ToString("N"), ParentAnchorRecordingId = ship.RecordingId,
                StartBodyName = from, StartSituation = "Orbiting", ParentBranchPointId = "parts",
                ExplicitStartUT = parts, ExplicitEndUT = exit + 20000.0,
            };
            part.OrbitSegments.Add(BallisticExtrapolator.CreateSegmentStoredFrame(away, from, parts, exit));
            part.OrbitSegments.Add(BallisticExtrapolator.CreateSegmentStoredFrame(round, "Sun", exit, exit + 20000.0));
            var bp = new BranchPoint { Id = "parts", UT = parts, Type = BranchPointType.JointBreak };
            bp.ParentRecordingIds.Add(ship.RecordingId);
            bp.ChildRecordingIds.Add(part.RecordingId);
            f.Tree.BranchPoints.Add(bp);
            f.Tree.Recordings[part.RecordingId] = part;
            RecordingStore.AddRecordingWithTreeForTesting(part);
            LoopFlight flight = LoopFlight.FromStore(world, f.Name ?? "with a part").Loop();
            Assert.Null(flight.Refusal);
            return flight;
        }

        private static void DrawsTheShipToItsEnd(LoopFlight flight)
        {
            foreach (int i in flight.Unit.MemberIndices)
                if (flight.Committed[i].RecordingId != "part")
                    Assert.Equal(flight.Committed[i].EndUT, flight.Unit.MemberFlownEndUT(i, flight.Committed[i]), 3);
        }

        [Fact]
        public void AStageThatGoesRoundTheSun_DoesNotEndTheFlightToTheMun()
        {
            LoopFlight flight = WithAPartRoundTheSun(ForgedFlights.Make(world, "mun-long-stay-and-back"), "Kerbin", 60.0,
                (p, v, mu) => v.normalized * Math.Sqrt(2.0 * mu / p.magnitude + 900.0 * 900.0));
            Assert.False(flight.Unit.DrawsEachLaunch);
            DrawsTheShipToItsEnd(flight);
        }

        // The carrier lets its lander go inside Duna's space and flies on. Landed before the carrier is gone, the lander is a part
        // of the tour, and Duna's ground is waited for; landed after, the tour is not for this flight.
        [Theory]
        [InlineData(3, true)]
        [InlineData(100, false)]
        public void ALanderWhoseCarrierFliesOn_LandsOnItsSpot(int laps, bool tour)
        {
            LoopFlight flight = WithAPartRoundTheSun(FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.Orbit("Kerbin", 100e3, 2), Stop.Orbit("Duna", 80e3, laps), Stop.Ground("Duna")), "Duna", 60.0, (p, v, mu) => v);
            Assert.Equal(tour, flight.Unit.DrawsEachLaunch);
            DrawsTheShipToItsEnd(flight);
            AuditResult audit = RuleAudit.Run(flight, 3);
            Assert.DoesNotContain(Situations.Judge(flight, audit), b => b.Rule == LoopRule.Ground);
        }

        // ------------------------------------------------------------------ several ships to one station

        // catches: a further ship that waits for, docks with or is placed beside a real station that was moved,
        // while the recorded ship flies on as recorded.
        [Fact]
        public void EveryShipToAMovedStation_FliesToTheRecordedOne()
        {
            LoopFlight flight = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Station("D", "Jool", 20000e3)), false);
            GhostPlaybackLogic.LoopUnitSet Set() => MissionLoopUnitBuilder.Build(
                new List<Mission> { flight.Mission }, flight.Trees, flight.Committed, 30.0, world.Bodies);
            GhostPlaybackLogic.LoopUnitSet inPlace = Set();
            Assert.True(inPlace.Count > 1, "one ship: " + flight.Refusal);
            uint station = Assert.Single(world.StationPids);
            // The ship itself is drawn as recorded always, a real one of it or not.
            Assert.All(inPlace.UnitsByOwner.Values, u => Assert.Equal(new[] { ForgeWriter.ShipPid }, u.StationsAsRecorded));

            world.RemoveStation(station);
            GhostPlaybackLogic.LoopUnitSet moved = Set();
            Assert.Equal(inPlace.UnitsByOwner.Keys.OrderBy(k => k), moved.UnitsByOwner.Keys.OrderBy(k => k));
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit> unit in moved.UnitsByOwner)
            {
                Assert.Equal(inPlace.UnitsByOwner[unit.Key].PhaseAnchorUT, unit.Value.PhaseAnchorUT, 3);
                Assert.Equal(new[] { ForgeWriter.ShipPid, station }, unit.Value.StationsAsRecorded.OrderBy(p => p));
                for (LoopStationApproachPlan dock = unit.Value.StationApproach; dock != null; dock = dock.Next)
                    Assert.True(dock.AsRecorded, "owner " + unit.Key);
            }
        }

        // ------------------------------------------------------------------ a moon on the way out

        [Fact]
        public void PastTheMunAndRoundTheSun_EveryLaunchMeetsTheMun()
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Mun", 20e3), Stop.Orbit("Sun", 16e9, 0.05));
            f.PutInStore();
            LoopFlight flight = LoopFlight.FromStore(world, "past the Mun").Loop();
            Assert.True(flight.Unit.DrawsEachLaunch, flight.Refusal);
            LaunchTable.First(flight.Unit, 14);
            for (int launch = 0; launch < 14; launch++)
            {
                Assert.True(flight.Unit.RelaunchSchedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing));
                Assert.True(timing.WithinTolerance, "launch " + launch);
            }
        }

        // ------------------------------------------------------------------ paths that end on the ground

        // The stage's predicted path is the ship's own first orbit, so it stays beside the ship whatever its end.
        [Theory]
        [InlineData(Moho, TerminalState.Orbiting)]
        [InlineData(Moho, TerminalState.Destroyed)]
        [InlineData(Back, TerminalState.Destroyed)]
        public void ADroppedStage_FallsFromTheShip(string name, TerminalState ending)
        {
            LoopFlight flight = Tour(name);
            int carrier = flight.Unit.MemberIndices.OrderBy(i => flight.Committed[i].StartUT)
                .First(i => flight.Committed[i].OrbitSegments.Any(IsLongAtKerbin));
            OrbitSegment fall = flight.Committed[carrier].OrbitSegments.First(IsLongAtKerbin);
            fall.isPredicted = true;
            fall.endUT = fall.startUT + 250.0;
            var stage = new Recording
            {
                RecordingId = "stage", VesselName = "stage", IsDebris = true, LoopSyncParentIdx = carrier, TerminalStateValue = ending,
                ExplicitStartUT = fall.startUT, ExplicitEndUT = fall.endUT,
            };
            stage.OrbitSegments.Add(fall);
            var committed = new List<Recording>(flight.Committed) { stage };
            var probe = new ReplayProbe(world, flight.Units, committed);
            int seen = 0;
            foreach (var launch in LaunchTable.First(flight.Unit, 2))
                for (double live = launch.UT; live < launch.EndUT; live += 20.0)
                {
                    ProbeGhost ship = probe.Flight(live).FirstOrDefault(g => g.Member == carrier);
                    if (ship.Body == null || ship.ReplayUT < fall.startUT + 1.0)
                        continue;
                    if (ship.ReplayUT > fall.endUT - 1.0)
                        break;
                    ProbeGhost dropped = probe.Place(committed.Count - 1, live, ship.ReplayUT, ship.Cycle,
                        GhostPlaybackLogic.PrimaryCopyCycle, 0.0, flight.Unit.LaunchCutForCycle(ship.Cycle), default(StartStationPhase));
                    Assert.True(dropped.Placed, dropped.Reason);
                    Assert.InRange((dropped.Pos - ship.Pos).magnitude, 0.0, 5.0);
                    seen++;
                }
            Assert.True(seen > 10, seen + " places");
        }

        private static bool IsLongAtKerbin(OrbitSegment s) => s.bodyName == "Kerbin" && s.endUT - s.startUT > 300.0;

        // How the flight ends moves nothing on its last, predicted orbit, in flight and on the map.
        [Theory]
        [InlineData(Moho)]
        [InlineData(Back)]
        public void APredictedEnd_StaysOnItsOrbit(string name)
        {
            LoopFlight flight = Tour(name);
            int member = flight.Unit.MemberIndices.OrderByDescending(i => flight.Committed[i].EndUT)
                .First(i => flight.Committed[i].OrbitSegments.Count > 0);
            Recording ship = flight.Committed[member];
            OrbitSegment last = ship.OrbitSegments[ship.OrbitSegments.Count - 1];
            last.isPredicted = true;
            ship.OrbitSegments[ship.OrbitSegments.Count - 1] = last;
            double live = EndOfFirst(flight), ut = double.NaN;
            for (int n = 0; n < 5000 && !(ut > last.startUT + 1.0 && ut < last.endUT - 1.0); n++)
                ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(member, ship.StartUT, ship.EndUT, live -= 20.0, flight.Units, out bool _);
            ship.TerminalStateValue = TerminalState.Orbiting;
            Vector3d[] orbits = Places();
            ship.TerminalStateValue = TerminalState.Destroyed;
            Vector3d[] falls = Places();
            Assert.InRange((orbits[0] - falls[0]).magnitude, 0.0, 5.0);
            Assert.InRange((orbits[1] - falls[1]).magnitude, 0.0, 5.0);

            Vector3d[] Places()
            {
                var probe = new ReplayProbe(flight);
                Assert.True(probe.Map(member, live, out ProbeGhost map));
                return new Vector3d[] { probe.Flight(live).First(g => g.Member == member).Pos, map.Pos };
            }
        }

        // A recording that ends on the way out of its last planet goes on along its predicted orbits, out of the planet's space and
        // round the Sun. Each launch leaves the planet at another time and turned: from the edge on it flies the orbit its own way out
        // leads to, in flight and on the map.
        // catches: the ship standing still over the planet from the edge on, until the launch was over (todo LOOP-SHIP-STANDS-PAST-LAST-PLANET).
        [Theory]
        [InlineData(Moho, "Moho", false)]
        [InlineData("kerbin-past-eve-burn-moho", "Moho", false)]
        [InlineData(Moho, "Moho", true)] // the recorded one meets Jool on the way, the launches do not
        public void APredictedWayOutOfTheLastPlanet_GoesOnRoundTheSun(string name, string planetName, bool thenMeets)
            => FliesOnRoundTheSun(name, planetName, thenMeets, true);

        // The same on a flight to one planet, whose launches are aimed window by window and are no tour.
        [Theory]
        [InlineData("kerbin-duna-orbit", "Duna", false)]
        [InlineData("kerbin-eve-orbit", "Eve", false)]
        [InlineData("kerbin-eve-orbit", "Eve", true)]
        public void APredictedWayOutOfTheLastPlanet_OfADirectFlight_GoesOnRoundTheSun(string name, string planetName, bool thenMeets)
            => FliesOnRoundTheSun(name, planetName, thenMeets, false);

        private void FliesOnRoundTheSun(string name, string planetName, bool thenMeets, bool tour)
        {
            const double Goes = RetouchedFlights.GoesOnSeconds;
            var bodies = (ITourBodies)world.Bodies;
            TourBody planet = bodies.Find(planetName), sun = bodies.Find("Sun");
            double edge = double.NaN;
            string left = null;
            LoopFlight flight = Tour(name, f =>
            {
                Recording ship = RetouchedFlights.LeaveTheLastPlanet(f.Committed, bodies, planetName, out edge);
                left = ship.RecordingId;
                if (thenMeets) RetouchedFlights.MeetAnotherPlanet(ship, bodies.Find("Jool"));
            }, tour);
            int member = flight.Committed.FindIndex(r => r.RecordingId == left);
            var probe = new ReplayProbe(flight) { FollowsPredictedEndings = true };
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
            {
                Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(flight.Unit, launch.Cycle, out double recordedTo));
                double leaves = recordedTo + edge - flight.Unit.SpanEndUT;
                Vector3d Drawn(double live)
                {
                    ProbeGhost g = probe.Flight(live).Single(s => s.Member == member && s.Cycle == launch.Cycle);
                    Assert.True(g.Placed, g.Reason);
                    Assert.Equal(edge + live - leaves, g.ReplayUT, 3);
                    Assert.True(probe.Map(member, live, out ProbeGhost map));
                    Assert.True((map.Pos - g.Pos).magnitude < 5.0, FormattableString.Invariant($"map {(map.Pos - g.Pos).magnitude:F0} m off, {live - leaves:F0} s from the edge"));
                    return g.Pos;
                }
                // Where the turned way out leads: from what is drawn just inside the edge.
                const double Inside = 60.0, Step = 1.0;
                double inside = leaves - Inside;
                Vector3d before = Drawn(inside - Step), here = Drawn(inside), after = Drawn(inside + Step);
                planet.StateAt(inside - Step, out Vector3d planetBefore, out _);
                planet.StateAt(inside, out Vector3d planetHere, out _);
                planet.StateAt(inside + Step, out Vector3d planetAfter, out _);
                Assert.True(TwoBodyOrbit.TryCreate(here - planetHere, (after - planetAfter - before + planetBefore) / (2.0 * Step), planet.Mu, inside, out TwoBodyOrbit way));
                way.GetStateAtUT(leaves, out Vector3d position, out Vector3d velocity);
                planet.StateAt(leaves, out Vector3d planetAt, out Vector3d planetVelocity);
                Assert.True(TwoBodyOrbit.TryCreate(planetAt + position, planetVelocity + velocity, sun.Mu, leaves, out TwoBodyOrbit on));
                foreach (double later in new[] { 0.01, 1.0, 1000.0, 1e5, 1e6, Goes - 1.0 })
                {
                    if (leaves + later >= launch.EndUT)
                        break;
                    on.GetStateAtUT(leaves + later, out Vector3d expected, out _);
                    double off = (Drawn(leaves + later) - expected).magnitude;
                    Assert.True(off < 50.0 + 1e-3 * later, FormattableString.Invariant($"launch {launch.Cycle}: {off:F0} m off its orbit {later:F2} s past the edge"));
                }
            }
        }

        // The marker and the Space Center read the recorded path: turned with its part of the flight, not with the ground.
        [Fact]
        public void ARecordedOrbit_IsTurnedWithItsPart()
        {
            LoopFlight flight = Tour(Moho);
            int member = flight.Unit.MemberIndices.First(i => flight.Committed[i].OrbitSegments.Any(IsLongAtKerbin));
            Recording ship = flight.Committed[member];
            OrbitSegment recorded = ship.OrbitSegments.First(IsLongAtKerbin);
            double live = LaunchTable.First(flight.Unit, 1)[0].UT, ut = double.NaN;
            for (int n = 0; n < 5000 && !(ut > recorded.startUT && ut < recorded.endUT); n++)
                ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(member, ship.StartUT, ship.EndUT, live += 20.0, flight.Units, out bool _);
            LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                member, live, ut, flight.Committed, flight.Units, new LoopTurnBackBodiesCache());
            Assert.True(back.ConicsTurned);
            OrbitSegment flown = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                member, ship.RecordingId, ship.OrbitSegments, live, flight.Units).First(s => s.startUT == recorded.startUT);
            Assert.NotEqual(recorded.longitudeOfAscendingNode, flown.longitudeOfAscendingNode, 3);
            Assert.InRange((world.OrbitPos(flown, ut) - world.OrbitPos(back.InSpace(recorded), ut)).magnitude, 0.0, 1.0);
            Assert.Equal(recorded.longitudeOfAscendingNode, default(LoopTurnBack).InSpace(recorded).longitudeOfAscendingNode);
        }

        // A launch hands out orbits and no sections, which for a part off a carrier used to mean nothing was recorded there.
        [Theory]
        [InlineData("kerbin-duna-orbit")]
        [InlineData(Back)]
        public void AProbeOffACarrier_IsDrawnAllTheWay(string name)
        {
            ForgedFlights.Make(world, name).PutInStore();
            LoopFlight flight = LoopFlight.FromStore(world, name);
            ComesOffACarrier(flight);
            flight = flight.Loop();
            Assert.Null(flight.Refusal);
            Assert.Equal(name == Back, flight.Unit.DrawsEachLaunch);
            var probe = new ReplayProbe(flight);
            var launch = LaunchTable.First(flight.Unit, 1)[0];
            for (int n = 0; n < 60; n++)
                foreach (ProbeGhost g in probe.Flight(launch.UT + (launch.EndUT - launch.UT) * (n + 0.37) / 60.0))
                    Assert.True(g.Placed, g.Reason + " at " + g.ReplayUT);
        }

        private static void ComesOffACarrier(LoopFlight flight)
        {
            string first = flight.Committed.OrderBy(r => r.StartUT).First().RecordingId;
            foreach (Recording r in flight.Committed)
                if (r.OrbitSegments.Any(s => s.bodyName != "Kerbin"))
                    r.ParentAnchorRecordingId = first;
        }

        // ------------------------------------------------------------------ what the flight scene places

        private static IPlaybackTrajectory[] Slots(LoopFlight flight, List<Recording> committed)
        {
            IPlaybackTrajectory[] slots = committed.Cast<IPlaybackTrajectory>().ToArray();
            ParsekFlightPlaybackHost.SubstituteLaunchPath(flight.Unit, LaunchTable.First(flight.Unit, 1)[0].UT + 30.0, slots);
            return slots;
        }

        // The step of the engine that places a ghost, with the calls it makes.
        private static List<string> PlacedBy(IPlaybackTrajectory slot, double ut, out bool hidden)
        {
            var calls = new List<string>();
            var engine = new GhostPlaybackEngine(new UnitMemberPlaybackCharacterizationTests.InertPositioner(calls));
            var state = new GhostPlaybackState();
            engine.PositionInRangeGhost(0, slot, state, ut, true, out bool _);
            hidden = state.anchorRetiredThisFrame;
            return calls;
        }

        // A launch holds orbits and no samples: a row that has none (a climb, a landing, a stay) is drawn from its recording.
        [Theory]
        [InlineData(Moho, false)]
        [InlineData(Back, false)]
        [InlineData(Back, true)]
        [InlineData("kerbin-duna-orbit", true)]
        public void EveryRow_IsPlacedAsItsRecordingIs(string name, bool cameOffACarrier)
        {
            ForgedFlights.Make(world, name).PutInStore();
            LoopFlight flight = LoopFlight.FromStore(world, name);
            if (cameOffACarrier)
                ComesOffACarrier(flight);
            flight = flight.Loop();
            IPlaybackTrajectory[] slots = Slots(flight, flight.Committed);
            int withoutOrbits = 0, samples = 0;
            foreach (int m in flight.Unit.MemberIndices)
            {
                Recording rec = flight.Committed[m];
                Assert.True(!GhostPlaybackEngine.HasRenderableGhostData(rec) || GhostPlaybackEngine.HasRenderableGhostData(slots[m]), rec.RecordingId);
                if (slots[m] is ReaimedTrajectory && rec.OrbitSegments.Count == 0)
                    withoutOrbits++;
                foreach (double ut in rec.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.Absolute && s.frames != null)
                    .SelectMany(s => s.frames).Select(p => p.ut))
                {
                    List<string> recorded = PlacedBy(rec, ut, out bool recordedHidden), placed = PlacedBy(slots[m], ut, out bool hidden);
                    Assert.True(recordedHidden || !hidden, rec.RecordingId + " hidden at " + ut);
                    Assert.True(recorded.Count == 0 || placed.Count > 0, rec.RecordingId + " not placed at " + ut);
                    samples++;
                }
            }
            Assert.True(samples > 10, samples + " samples");
            Assert.True(name != Back || withoutOrbits > 0, "no row without orbits");
        }

        // Dropped in the climb and recorded beside the ship, then on its predicted fall, a moment later.
        [Fact]
        public void ABoosterDroppedInTheClimb_IsDrawnAsRecorded()
        {
            LoopFlight flight = Tour(Moho);
            Recording ship = flight.Committed[flight.Unit.MemberIndices.OrderBy(m => flight.Committed[m].StartUT).First()];
            double off = ship.StartUT + 80.0, last = off + 60.0;
            var beside = new List<TrajectoryPoint>();
            var onKerbin = new List<TrajectoryPoint>();
            for (double ut = off; ut <= last; ut += 1.0)
            {
                onKerbin.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", longitude = -74.0, altitude = 20000.0, rotation = UnityEngine.Quaternion.identity });
                beside.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = off - ut, rotation = UnityEngine.Quaternion.identity });
            }
            var booster = new Recording
            {
                RecordingId = "booster", VesselName = "booster", IsDebris = true, ParentAnchorRecordingId = ship.RecordingId,
                LoopSyncParentIdx = flight.Committed.IndexOf(ship), TerminalStateValue = TerminalState.Destroyed,
                ExplicitStartUT = off, ExplicitEndUT = last + 40.0,
            };
            booster.Points.AddRange(onKerbin);
            booster.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, environment = SegmentEnvironment.Atmospheric, startUT = off, endUT = last,
                anchorRecordingId = ship.RecordingId, frames = beside, bodyFixedFrames = onKerbin,
            });
            booster.OrbitSegments.Add(new OrbitSegment { bodyName = "Kerbin", startUT = last, endUT = last + 40.0,
                semiMajorAxis = 400000.0, eccentricity = 0.6, epoch = last, isPredicted = true });
            var committed = new List<Recording>(flight.Committed) { booster };
            IPlaybackTrajectory slot = Slots(flight, committed)[committed.Count - 1];
            Assert.IsType<ReaimedTrajectory>(slot);
            Assert.True(GhostPlaybackEngine.HasRenderableGhostData(slot));
            foreach (double ut in new[] { off + 30.0, last + 20.0 })
            {
                IPlaybackTrajectory drawn = ReaimedTrajectory.DrawnSourceAt(slot, ut);
                Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(booster, ut, out _));
                Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(drawn, ut, out _), "hidden at " + ut);
            }
        }

        // The recorder lost the stage some seconds before its predicted fall starts: it is drawn across, from the last sample to
        // the fall, both turned as the ship is.
        [Theory]
        [InlineData(Moho, 10.0)]
        [InlineData(Back, 60.0)]
        public void AGapBeforeAPredictedFall_IsDrawnAcross(string name, double gap)
        {
            LoopFlight flight = Tour(name);
            int carrier = flight.Unit.MemberIndices.OrderBy(i => flight.Committed[i].StartUT)
                .First(i => flight.Committed[i].OrbitSegments.Any(IsLongAtKerbin));
            OrbitSegment fall = flight.Committed[carrier].OrbitSegments.First(IsLongAtKerbin);
            double off = fall.startUT + 5.0, last = off + 20.0;
            CelestialBody kerbin = world["Kerbin"];
            var samples = new List<TrajectoryPoint>();
            for (double ut = off; ut <= last; ut += 1.0)
            {
                world.StandAt(ut, "Kerbin");
                Vector3d at = world.OrbitPos(fall, ut).xzy;
                samples.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = kerbin.GetLatitude(at), longitude = kerbin.GetLongitude(at),
                    altitude = kerbin.GetAltitude(at), rotation = UnityEngine.Quaternion.identity });
            }
            fall.isPredicted = true;
            fall.startUT = last + gap;
            fall.endUT = fall.startUT + 150.0;
            var stage = new Recording
            {
                RecordingId = "stage", VesselName = "stage", IsDebris = true, LoopSyncParentIdx = carrier,
                TerminalStateValue = TerminalState.Destroyed, ExplicitStartUT = off, ExplicitEndUT = fall.endUT,
            };
            stage.Points.AddRange(samples);
            stage.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = off, endUT = last, frames = samples });
            stage.OrbitSegments.Add(fall);
            var committed = new List<Recording>(flight.Committed) { stage };
            var probe = new ReplayProbe(world, flight.Units, committed);
            int seen = 0;
            for (double live = LaunchTable.First(flight.Unit, 1)[0].UT; seen < gap + 40.0; live += 1.0)
            {
                ProbeGhost ship = probe.Flight(live).FirstOrDefault(g => g.Member == carrier);
                if (ship.Body == null || ship.ReplayUT < off + 1.0)
                    continue;
                ProbeGhost dropped = probe.Place(committed.Count - 1, live, ship.ReplayUT, ship.Cycle,
                    GhostPlaybackLogic.PrimaryCopyCycle, 0.0, flight.Unit.LaunchCutForCycle(ship.Cycle), default(StartStationPhase));
                Assert.True(dropped.Placed, dropped.Reason);
                // catches: the calculated check asking for the stage without the turn of its launch, half a planet from the ship.
                var asked = new List<ProbeGhost>();
                probe.DroppedStage(committed.Count - 1, live, asked);
                Assert.InRange((Assert.Single(asked).Pos - dropped.Pos).magnitude, 0.0, 1.0);
                Assert.True((dropped.Pos - ship.Pos).magnitude < 50.0 + 5.0 * gap * gap,
                    (dropped.Pos - ship.Pos).magnitude + " m off, " + (ship.ReplayUT - last) + " s after the last sample");
                seen++;
            }
        }

        // ------------------------------------------------------------------ the map's icon

        // The Director drives the icon with one conic at a time: that of the launch, the half of an arc after a cut or a
        // wait too, and also for a ship that had come off a carrier.
        [Theory]
        [InlineData(Moho, false)]
        [InlineData(Moho, true)]
        [InlineData(Back, false)]
        public void TheIcon_IsWhereTheFlightSceneHasTheShip(string name, bool cameOffACarrier)
        {
            LoopFlight flight = Tour(name, f =>
            {
                if (cameOffACarrier)
                    ComesOffACarrier(f);
            });
            var probe = new ReplayProbe(flight);
            int conics = 0;
            foreach (var launch in LaunchTable.First(flight.Unit, 3))
                for (int n = 0; n < 60; n++)
                {
                    Assert.True(flight.Unit.RelaunchSchedule.TryGetLaunchTiming(launch.Cycle, out LaunchTimingEntry timing));
                    double live = launch.UT + timing.EffectiveSpanSeconds * (n + 0.37) / 60.0;
                    foreach (ProbeGhost g in probe.Flight(live))
                    {
                        Recording rec = flight.Committed[g.Member];
                        PhaseChain chain = PhaseFactory.BuildPhaseChain(rec, g.Member, 0, flight.Unit.MemberStartUT(g.Member, rec.StartUT),
                            flight.Unit.MemberEndUT(g.Member, rec.EndUT), orbitSegmentsOverride: GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                                g.Member, rec.RecordingId, rec.OrbitSegments, live, flight.Units),
                            reaimAncestorBody: flight.Unit.AimedRootBody, overrideIsLaunchPath: true);
                        GhostRenderIntent intent = GhostRenderDirector.Decide(
                            ChainSampler.Sample(chain, live, flight.Units), default(GhostRenderIntent), "x");
                        if (!intent.Visible || !intent.Payload.HasConic)
                            continue;
                        OrbitSegment conic = intent.Payload.Conic;
                        double lead = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(g.Member, live, g.ReplayUT, flight.Units, rec);
                        Vector3d icon = world.BodyPos(conic.bodyName, live) + world.OrbitPos(conic, g.ReplayUT + lead);
                        Assert.True(g.Placed, g.Reason + " at " + g.ReplayUT);
                        double off = (icon - g.Pos).magnitude;
                        // A small bend leaves two orbits that the map draws as one.
                        Assert.True(off < 5000.0, conic.bodyName + " at " + g.ReplayUT + " in launch " + g.Cycle + ": " + off + " m off");
                        conics++;
                    }
                }
            Assert.True(conics > 80, conics + " conics");
        }
    }
}
