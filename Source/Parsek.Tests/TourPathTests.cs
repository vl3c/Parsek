using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>One launch of a tour as the flight scene draws it (<see cref="TourPath"/>): forged flights, whose true path
    /// is known at every instant, put through the product's own positioner.</summary>
    [Collection("Sequential")]
    public class TourPathTests : IDisposable
    {
        private readonly LoopWorld world = LoopWorld.Stock();
        private readonly ParsekFlightGhostPositioner positioner
            = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
        private ForgedFlight forged;
        private LoopFlight flight;
        private MissionTour tour;
        private TourLaunch launch;
        private TourPath path;
        private LoopTurnBackBodies bodies;

        public TourPathTests() { LoopFlight.ResetProduct(); }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            world.Dispose();
        }

        private void Read(string name)
        {
            forged = ForgedFlights.Make(world, name);
            forged.PutInStore();
            flight = LoopFlight.FromStore(world, name);
            MissionStructure structure = MissionStructureBuilder.Build(flight.Tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows = MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, MissionCompositionBuilder.Build(structure), flight.Committed, new HashSet<string>(), null, out _, out _, -1.0);
            tour = MissionTour.Read(view, flight.Committed, windows, (ITourBodies)world.Bodies, windows.Values.Min(w => w.StartUT),
                MissionMemberWindows.ComputeTimingSpanEndUT(windows, flight.Committed, out _), out string reason);
            Assert.Null(reason);
        }

        private double Year => world.Bodies.OrbitPeriod("Kerbin");

        private void Launch(string name)
        {
            Read(name);
            var search = new TourSearch(tour.Plan, tour.Bodies);
            TourAim aim = search.Next(tour.Plan.EndUT, search.WaitSeconds(Year));
            Assert.True(aim != null && (TourSearch.Fits(aim) || !tour.Plan.PassesOthers));
            launch = TourLaunch.Build(tour.Plan, aim, tour.Bodies);
            path = new TourPath(tour, launch);
            // As if it had landed or flown through the air everywhere, which would keep any other loop to the ground.
            bodies = new LoopTurnBackBodies(new HashSet<string>(flight.Committed.SelectMany(r => r.OrbitSegments.Select(x => x.bodyName)
                .Concat(r.Points.Select(x => x.bodyName)))), flight.Committed.Select(r => r.RecordingId).ToArray(),
                flight.Committed.Select(r => (object)r.TrackSections).ToArray()) { DrawnInSpace = true };
        }

        // The live time a recorded one is flown at; the later side of a wait.
        private double LiveAt(double ut)
        {
            double live = launch.LaunchUT + ut - tour.Plan.StartUT;
            foreach (GhostPlaybackLogic.LoopCut c in launch.Timing.Cuts)
                live -= Math.Min(Math.Max(ut - c.StartUT, 0.0), c.LengthSeconds);
            foreach (LoopInsert w in launch.Timing.Inserts ?? new List<LoopInsert>())
                live += ut > w.AtUT ? w.Seconds : 0.0;
            return live;
        }

        private bool IsCut(double ut) => launch.Timing.Cuts.Any(c => ut > c.StartUT && ut < c.EndUT);

        private Vector3d? Drawn(int member, IPlaybackTrajectory drawn, double ut)
        {
            double live = LiveAt(ut);
            string body = tour.Plan.Pieces.FirstOrDefault(p => !(ut < p.EntryUT) && !(ut > p.ExitUT))?.Planet ?? "Sun";
            world.StandAt(live, body);
            var state = new GhostPlaybackState { loopCycleIndex = 0 };
            GhostPlaybackLogic.StampLoopTurnBack(state, bodies, live, ReaimedPieceTrajectory.TurnedConicBodiesOf(drawn));
            state.launchCut = path.Clock;
            return positioner.TryResolvePlaybackWorldPosition(member, drawn, state, ut, out Vector3d at)
                ? at.xzy + world.BodyPos(body, live) : (Vector3d?)null;
        }

        [Theory]
        [InlineData("kerbin-past-eve-moho")]
        [InlineData("kerbin-past-eve-duna-airbrake-ike")]
        [InlineData("kerbin-duna-and-back")]
        [InlineData("kerbin-duna-orbit-and-back")]
        [InlineData("kerbin-eve-orbit-duna-ground-and-back")]
        [InlineData("kerbin-ike-ground-and-back")]
        [InlineData("kerbin-past-tylo-laythe")]
        [InlineData("kerbin-past-mun-duna")]
        [InlineData("kerbin-station-duna-station")]
        [InlineData("kerbin-duna-airbrake-station")]
        [InlineData("kerbin-ground-duna-station")]
        [InlineData("mun-station-duna-station")]
        [InlineData("kerbin-station-duna-direct-landing")]
        [InlineData("duna-ground-kerbin-landing")]
        [InlineData("minmus-ground-duna-orbit")]
        [InlineData("kerbin-ground-ike-station")]
        public void NearAPlanet_TheShipIsWhereItFlew_TurnedAsAWhole(string name)
        {
            Launch(name);
            int seen = 0;
            for (int i = 0; i < flight.Committed.Count; i++)
            {
                Recording rec = flight.Committed[i];
                ReaimedTrajectory drawn = path.Of(rec, tour.LineUntilUT(i));
                for (int k = 1; k < 400; k++)
                {
                    double ut = rec.StartUT + (rec.EndUT - rec.StartUT) * k / 400.0;
                    Vector3d flown = forged.TruePlace(ut, out string body);
                    if (!path.TryGetTurnAt(ut, body, out TrajectoryMath.AxisTurn turn) || IsCut(ut))
                        continue;
                    // The way to or from a moon the launch meets at its own hour is another path than the flown one.
                    if (drawn.OrbitSegments.Any(s => s.isAimedCoast && ut >= s.startUT && ut <= s.endUT))
                        continue;
                    Vector3d recorded = world.BodyPos(body, ut) + flown, seenThen = At(rec, i, ut);
                    Vector3d expected = world.BodyPos(body, LiveAt(ut)) + turn.Rotate(seenThen - world.BodyPos(body, ut));
                    Vector3d? at = Drawn(i, drawn, ut);
                    Assert.True(at.HasValue, rec.RecordingId + " has no place at " + ut);
                    Assert.True((seenThen - recorded).magnitude < 2000.0, "the recording itself is off at " + ut);
                    double off = (at.Value - expected).magnitude;
                    Assert.True(off < 1.0, rec.RecordingId + " is " + off + " m off at " + ut + " near " + body);
                    seen++;
                }
            }
            Assert.True(seen > 300, "looked at " + seen);
        }

        [Theory]
        [InlineData("kerbin-past-eve-moho")]
        [InlineData("kerbin-past-eve-duna-airbrake-ike")]
        [InlineData("kerbin-duna-and-back")]
        [InlineData("kerbin-duna-orbit-and-back")]
        [InlineData("kerbin-eve-orbit-duna-ground-and-back")]
        [InlineData("kerbin-duna-burn-round-the-sun")]
        public void FromTheFirstMomentToTheLast_TheShipIsDrawn_AndNeverJumps(string name)
        {
            Launch(name);
            var at = new List<KeyValuePair<double, Vector3d>>();
            foreach (int i in tour.Line)
            {
                ReaimedTrajectory drawn = path.Of(flight.Committed[i], tour.LineUntilUT(i));
                var times = new List<double>();
                double from = Math.Max(drawn.StartUT, tour.Plan.StartUT), until = Math.Min(drawn.EndUT, tour.Plan.EndUT);
                for (int k = 0; k <= 200; k++)
                    times.Add(from + (until - from) * k / 200.0);
                // Both sides of everything that begins or ends.
                foreach (double joint in drawn.OrbitSegments.SelectMany(x => new[] { x.startUT, x.endUT })
                    .Concat(flight.Committed[i].TrackSections.SelectMany(x => new[] { x.startUT, x.endUT })))
                    times.AddRange(new[] { joint - 0.5, joint + 0.5 }.Where(t => t > from && t < until));
                foreach (double ut in times.OrderBy(t => t).Where(t => !IsCut(t)))
                {
                    Vector3d? place = Drawn(i, drawn, ut);
                    Assert.True(place.HasValue, flight.Committed[i].RecordingId + " has no place at " + ut);
                    at.Add(new KeyValuePair<double, Vector3d>(ut, place.Value));
                }
            }
            for (int k = 1; k < at.Count; k++)
            {
                double seconds = LiveAt(at[k].Key) - LiveAt(at[k - 1].Key);
                if (seconds > 2.0)
                    continue;
                double metres = (at[k].Value - at[k - 1].Value).magnitude;
                Assert.True(metres < 60000.0 * seconds + 3000.0, metres + " m in " + seconds + " s at " + at[k].Key);
            }
        }

        [Fact]
        public void ABurnRoundTheSun_IsLeftOut_AndItsEnginesStayDark()
        {
            Launch("kerbin-duna-burn-round-the-sun");
            TourArc arc = tour.Plan.Arcs[0];
            int lit = 0;
            foreach (int i in tour.Line)
            {
                Recording rec = flight.Committed[i];
                ReaimedTrajectory drawn = path.Of(rec, double.PositiveInfinity);
                foreach (TrackSection s in rec.TrackSections.Where(x => x.startUT > arc.StartUT && x.endUT < arc.EndUT
                    && x.referenceFrame == ReferenceFrame.Absolute))
                {
                    lit++;
                    double ut = 0.5 * (s.startUT + s.endUT);
                    Assert.Same(drawn, ReaimedTrajectory.DrawnSourceAt(drawn, ut));
                    Assert.True(IsCut(ut) || drawn.OrbitSegments.Any(x => x.bodyName == "Sun" && x.startUT <= ut && x.endUT > ut));
                    Assert.False(drawn.PlacesOnSamplesOf(s));
                }
            }
            Assert.True(lit > 0, "the flight has no burn round the Sun");
        }

        // A stay cuts what was flown at a planet in two: what was lit on the way in is lit at the edge, in the second half too.
        [Fact]
        public void ABurnLitOnTheWay_IsLitAtTheEdge_AfterAStayToo()
        {
            Launch("kerbin-duna-orbit-and-back");
            Assert.NotNull(tour.Plan.Arcs[1].Stay);
            double onTheWay = tour.Plan.Arcs[0].StartUT + 100.0, after = tour.Plan.Pieces[2].ExitUT - 5000.0;
            Assert.True(after > tour.Plan.Pieces[2].FromUT);
            Assert.Equal(new[] { (tour.Plan.Pieces[1].EntryUT, 2u), (after, 5u) },
                path.EventsOf(new List<PartEvent> { E(onTheWay, PartEventType.EngineIgnited, 2), E(after, PartEventType.EngineIgnited, 5) })
                    .Select(e => (e.ut, e.partPersistentId)));
        }

        private static PartEvent E(double ut, PartEventType type, uint pid = 1, float value = 0.5f)
            => new PartEvent { ut = ut, eventType = type, partPersistentId = pid, value = value };

        [Fact]
        public void OnAnArc_NothingLights_ButWhatGoesOutOrComesOffDoes()
        {
            Launch("kerbin-past-eve-moho");
            double out1 = tour.Plan.Pieces[0].ExitUT, in2 = tour.Plan.Pieces[1].EntryUT;
            var recorded = new List<PartEvent>
            {
                E(out1 - 5, PartEventType.EngineIgnited), E(out1 + 5, PartEventType.EngineShutdown),
                E(out1 + 10, PartEventType.EngineIgnited, 2), E(out1 + 11, PartEventType.EngineThrottle, 2),
                E(out1 + 20, PartEventType.EngineShutdown, 2), E(out1 + 30, PartEventType.Decoupled, 3),
                E(out1 + 40, PartEventType.RCSActivated, 4), E(out1 + 41, PartEventType.EngineShutdown, 4),
                E(out1 + 50, PartEventType.EngineIgnited, 6), E(out1 + 51, PartEventType.EngineThrottle, 6, 0f),
                E(out1 + 52, PartEventType.RCSActivated, 7), E(out1 + 53, PartEventType.RCSThrottle, 7, 0f),
                E(in2 - 5, PartEventType.EngineIgnited, 5), E(in2 + 5, PartEventType.EngineShutdown, 5),
            };
            List<PartEvent> played = path.EventsOf(recorded);
            Assert.Equal(new[]
            {
                (out1 - 5, PartEventType.EngineIgnited, 1u), (out1 + 5, PartEventType.EngineShutdown, 1u),
                (out1 + 20, PartEventType.EngineShutdown, 2u), (out1 + 30, PartEventType.Decoupled, 3u),
                (out1 + 41, PartEventType.EngineShutdown, 4u), (out1 + 51, PartEventType.EngineThrottle, 6u),
                (out1 + 53, PartEventType.RCSThrottle, 7u), (in2, PartEventType.RCSActivated, 4u),
                (in2, PartEventType.EngineIgnited, 5u), (in2 + 5, PartEventType.EngineShutdown, 5u),
            }, played.Select(e => (e.ut, e.eventType, e.partPersistentId)));
            Assert.Empty(path.EventsOf(null));
        }

        [Fact]
        public void WhatIsNotTheShip_IsDrawnNearThePlanetItWasLeftAt_ToItsEnd_AndNotWhenItWasLeftBetweenPlanets()
        {
            Launch("kerbin-past-eve-moho");
            TourPiece eve = tour.Plan.Pieces[1];
            TourArc before = tour.Plan.Arcs[0];
            OrbitSegment atEve = tour.Plan.Recorded.First(s => s.bodyName == "Eve");
            var stage = new Recording { RecordingId = "stage", IsDebris = true };
            stage.OrbitSegments.Add(Within(atEve, eve.EntryUT + 100, eve.ExitUT));
            stage.OrbitSegments.Add(Within(tour.Plan.Recorded.First(s => s.bodyName == "Sun"), eve.ExitUT, eve.ExitUT + 1e6));
            ReaimedTrajectory drawn = path.Of(stage, double.NegativeInfinity);
            Assert.Equal(eve.EntryUT + 100, drawn.StartUT);
            Assert.Equal(eve.ExitUT + 1e6, drawn.EndUT); // where the launch has no way for it, it stays on the orbit it is on
            OrbitSegment only = Assert.Single(drawn.OrbitSegments);
            Assert.Equal("Eve", only.bodyName);
            Assert.Equal(drawn.EndUT, only.endUT);
            Assert.True(path.TryGetTurnAt(eve.EntryUT, "Eve", out TrajectoryMath.AxisTurn turn));
            double ut = eve.EntryUT + 200;
            Assert.True((world.OrbitPos(only, ut) - turn.Rotate(world.OrbitPos(atEve, ut))).magnitude < 1.0);

            var lost = new Recording { RecordingId = "lost", IsDebris = true };
            lost.OrbitSegments.Add(Within(tour.Plan.Recorded.First(s => s.bodyName == "Sun"), before.StartUT + 10, before.StartUT + 500));
            Assert.Null(path.Of(lost, double.NegativeInfinity));
        }

        [Fact]
        public void AShipThatIsLeftAtAPlanet_FliesTheArcsUntilThen_AndStaysThere()
        {
            Launch("kerbin-past-eve-moho");
            TourPiece eve = tour.Plan.Pieces[1];
            var carrier = new Recording { RecordingId = "carrier" };
            carrier.OrbitSegments.Add(tour.Plan.Recorded[0]);
            carrier.OrbitSegments.AddRange(tour.Plan.Recorded.Where(s => s.bodyName == "Eve"));
            carrier.OrbitSegments.Add(Within(tour.Plan.Recorded.Last(), tour.Plan.EndUT - 10, tour.Plan.EndUT));
            ReaimedTrajectory drawn = path.Of(carrier, eve.EntryUT + 100);
            Assert.Equal(carrier.EndUT, drawn.EndUT);
            Assert.Contains(drawn.OrbitSegments, s => s.bodyName == "Sun" && s.startUT < eve.EntryUT);
            OrbitSegment stays = Assert.Single(drawn.OrbitSegments, s => s.endUT > eve.ExitUT);
            Assert.Equal("Eve", stays.bodyName);
            Assert.Equal(drawn.EndUT, stays.endUT);
            double onTheWay = 0.5 * (tour.Plan.Arcs[0].StartUT + tour.Plan.Arcs[0].EndUT);
            OrbitSegment last = path.Of(carrier, onTheWay).OrbitSegments.Last();
            Assert.True(last.startUT < onTheWay && last.bodyName == "Sun");
            Assert.Equal(carrier.EndUT, last.endUT);
        }

        private static OrbitSegment Within(OrbitSegment s, double from, double until)
        {
            s.startUT = from;
            s.endUT = until;
            return s;
        }

        [Fact]
        public void TheOrbitTheFlightEndsIn_IsTurnedWithItsPlanet()
        {
            Launch("kerbin-past-eve-moho");
            OrbitSegment last = tour.Plan.Recorded.Last();
            Assert.Equal("Moho", last.bodyName);
            var rec = new Recording
            {
                RecordingId = "end", TerminalOrbitBody = "Moho", TerminalOrbitInclination = last.inclination,
                TerminalOrbitLAN = last.longitudeOfAscendingNode, TerminalOrbitArgumentOfPeriapsis = last.argumentOfPeriapsis,
                TerminalOrbitSemiMajorAxis = last.semiMajorAxis, TerminalOrbitEccentricity = last.eccentricity,
            };
            rec.OrbitSegments.Add(tour.Plan.Recorded[0]);
            rec.OrbitSegments.Add(last);
            ReaimedTrajectory drawn = path.Of(rec, double.PositiveInfinity);
            OrbitSegment turned = drawn.OrbitSegments.Last();
            Assert.NotEqual(last.longitudeOfAscendingNode, turned.longitudeOfAscendingNode, 3);
            Assert.Equal(turned.inclination, drawn.TerminalOrbitInclination, 9);
            Assert.Equal(turned.longitudeOfAscendingNode, drawn.TerminalOrbitLAN, 9);
            Assert.Equal(turned.argumentOfPeriapsis, drawn.TerminalOrbitArgumentOfPeriapsis, 9);
        }

        [Fact]
        public void TheLaunches_FollowEachOther_NoneBeforeTheLastRunIsOver()
        {
            Read("kerbin-past-tylo-laythe");
            var launches = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            Assert.False(launches.IsKnownAfter(tour.Plan.EndUT));
            Assert.Equal(-1, launches.IndexAt(1e12));
            double over = tour.Plan.EndUT;
            for (int n = 0; n < 4; n++)
            {
                Assert.True(launches.WorkOut(over, () => true));
                Assert.Equal(n + 1, launches.Count);
                TourLaunch next = launches[n];
                Assert.True(next.LaunchUT >= over - 1.0, "run " + n + " starts " + (over - next.LaunchUT) + " s early");
                Assert.True(launches.IsKnownAfter(over));
                Assert.False(launches.IsKnownAfter(next.LaunchUT));
                Assert.Equal(n - 1, launches.IndexAt(next.LaunchUT - 1.0));
                Assert.Equal(n, launches.IndexAt(next.LaunchUT));
                over = next.LaunchUT + next.Timing.EffectiveSpanSeconds;
            }
            Assert.False(launches.WorkOut(launches[2].LaunchUT, () => throw new InvalidOperationException("nothing is owed")));
            // Switched on just after a launch: that one is gone, though its ship has not left the first planet yet.
            var late = new TourLaunches(tour, launches[0].LaunchUT + 10.0, 0.0);
            Assert.True(late.WorkOut(launches[0].LaunchUT + 10.0, () => true));
            Assert.True(late[0].LaunchUT >= launches[0].LaunchUT + 9.0);
            Assert.Same(launches.PathOf(2), launches.PathOf(2));
            Assert.NotSame(launches.PathOf(2), launches.PathOf(1));
        }

        [Fact]
        public void HowTheWorkIsCutUp_DoesNotChangeTheLaunches()
        {
            Read("kerbin-past-tylo-laythe");
            var whole = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            var bits = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            int turns = 0;
            for (int n = 0; n < 2; n++)
            {
                double after = n == 0 ? tour.Plan.EndUT : whole[0].LaunchUT;
                whole.WorkOut(after, () => true);
                while (!bits.IsKnownAfter(after))
                {
                    int left = 3;
                    bool news = bits.WorkOut(after, () => left-- > 0);
                    Assert.Equal(news, bits.IsKnownAfter(after));
                    turns++;
                }
                Assert.Equal(whole[n].LaunchUT, bits[n].LaunchUT);
                Assert.Equal(whole[n].Aim.AnchorUT, bits[n].Aim.AnchorUT);
            }
            Assert.True(turns > 10, "only " + turns);
        }

        // Where the recording itself is drawn in its own flight.
        private Vector3d At(Recording rec, int i, double ut)
        {
            string body = ReplayProbe.BodyAt(rec, ut);
            world.StandAt(ut, body);
            Assert.True(positioner.TryResolvePlaybackWorldPosition(i, rec, new GhostPlaybackState(), ut, out Vector3d at));
            return at.xzy + world.BodyPos(body, ut);
        }
    }
}
