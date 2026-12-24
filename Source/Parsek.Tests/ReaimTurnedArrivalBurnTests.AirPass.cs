using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Display;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    // Arrivals that brake in the target's air and stay in orbit (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP).
    // No recorded flight has the shape, so the flights come from the synthetic generator, and from recorded
    // orbit arrivals whose capture burn is read as an air pass.
    public partial class ReaimTurnedArrivalBurnTests
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private MoonLaunchFixture.Chain chain;
        private RecordingTree builtTree;

        public ReaimTurnedArrivalBurnTests(ITestOutputHelper output) { this.output = output; Reset(); }

        /// <summary>The flights: a pass with its captured ellipse, three passes, a raised orbit after the
        /// pass, that orbit left again for a landing, and the first and the last of these after a capture burn
        /// and 6.5 times round on a parking orbit; and a landing straight from that orbit, at Duna and at Dres, which has no
        /// air: its capture burn is low over the ground; and that capture without the landing, a burn high up instead.</summary>
        internal enum AirFlight { OnePass, ThreePasses, RaisedPark, LandsLater, ParkThenPass, ParkThenPassLandsLater, ParkThenLands, AirlessParkThenLands, AirlessBurnOnThenLands, AirlessPark, AirlessBurnOnPark }

        private static bool Lands(AirFlight f)
            => f == AirFlight.LandsLater || f == AirFlight.ParkThenPassLandsLater || f >= AirFlight.ParkThenLands && f <= AirFlight.AirlessBurnOnThenLands;

        private void Fly(AirFlight flight, bool cut, double parkRevs = 3.3, Action<List<Recording>> mutate = null,
            double flightTimeOfHohmann = double.NaN, string to = null)
        {
            StandUpTheBodies();
            string target = to ?? (flight >= AirFlight.AirlessParkThenLands ? "Dres" : "Duna");
            var opt = new MoonLaunchFixture.Options
            {
                Moon = "Mun", Target = target, TargetGroundAtZeroDeg = GroundAtZero[target], StartFrom = MoonLaunchFixture.Start.MoonOrbit, KerbinParkRevs = 4.3,
                ArriveBy = MoonLaunchFixture.Arrival.Aerocapture,
                AirPasses = flight == AirFlight.ThreePasses ? 3 : flight >= AirFlight.ParkThenLands ? 0 : 1,
                RaisedParkRevs = flight == AirFlight.RaisedPark || Lands(flight) ? parkRevs : 0.0,
                ParkFirstRevs = flight >= AirFlight.ParkThenPass ? 6.5 : 0.0,
                LandInTheEnd = Lands(flight), FlightTimeOfHohmann = flightTimeOfHohmann, BurnsOnInOrbit = flight == AirFlight.AirlessBurnOnThenLands || flight == AirFlight.AirlessBurnOnPark,
            };
            chain = MoonLaunchFixture.BuildChain(opt);
            // Only the flight from the low Kerbin orbit on: the arrival is what is measured.
            int park = chain.Segments.FindIndex(s => s.bodyName == "Kerbin" && s.eccentricity < 0.01);
            chain.Segments.RemoveRange(0, park);
            chain.StartBody = "Kerbin";
            chain.LaunchUT = chain.Segments[0].startUT;

            Recording flown = MoonLaunchFixture.BuildRecording(chain, "aerocapture");
            var tree = new RecordingTree
            { Id = "t-air", TreeName = "Aerocapture", RootRecordingId = flown.RecordingId, ActiveRecordingId = flown.RecordingId };
            tree.AddOrReplaceRecording(flown);
            flown.TreeId = tree.Id;
            builtTree = tree;
            var trees = new List<RecordingTree> { tree };
            var committed = new List<Recording> { flown };
            if (cut)
            {
                SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
                flown.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
                Assert.True(TreeCommitService.CommitTree(tree));
                CommittedListOptimizer.RunOptimizationPass();
                trees = RecordingStore.CommittedTrees.ToList();
                committed = RecordingStore.CommittedRecordings.ToList();
            }
            mutate?.Invoke(committed);
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            logLines.Clear();
            var mission = new Mission("m-air", tree.Id, "Aerocapture")
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
            GhostPlaybackLogic.LoopUnit built;
            // On the true windows this landing's wait needs all six revolutions, so nothing is cut: on whole days
            // it has the cut parking orbit these tests are about.
            MissionLoopUnitBuilder.KeepsWholeDaysForTesting = flight == AirFlight.ParkThenLands;
            try
            {
                Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                    new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true), TransitedBodyRotationMode.Loose, false, out built));
            }
            finally
            {
                MissionLoopUnitBuilder.KeepsWholeDaysForTesting = false;
            }
            foreach (string l in logLines.Where(l => l.Contains("[Reaim]"))) output.WriteLine(l);
            foreach (Recording r in committed)
                output.WriteLine(string.Format(IC, "row {0} {1:F0}..{2:F0} segs=[{3}] sections=[{4}] end={5}", r.RecordingId,
                    r.StartUT, r.EndUT, string.Join(" ", r.OrbitSegments.Select(s => s.bodyName)),
                    string.Join(" ", r.TrackSections.Select(s => s.environment + "/" + s.referenceFrame)), r.TerminalStateValue));
            Assert.True(built.IsReaim);
            Take(new OrbitArrivalTurnFixtureTests.LoadedUnit
            {
                Plan = built.ReaimPlan.Value, Schedule = built.ReaimSchedule.Value,
                TransferMemberIndex = built.TransferMemberIndex, Committed = committed, Unit = built,
            });
        }

        public static IEnumerable<object[]> AirFlights()
        {
            foreach (AirFlight f in Enum.GetValues(typeof(AirFlight)))
                foreach (bool cut in new[] { false, true })
                    yield return new object[] { (int)f, cut };
        }

        // The ghost the flight scene draws at a recorded instant of a window: the row that covers it, as that
        // window's trajectory, stamped as the engine stamps it, read through the positioner's one read.
        private Vector3d Drawn(long window, double ut, out double live, out int index, string at)
        {
            live = LiveAt(window, ut);
            StandAt(live);
            index = unit.MemberIndices.Where(i => u.Committed[i].StartUT <= ut && ut <= u.Committed[i].EndUT)
                .OrderByDescending(i => u.Committed[i].StartUT).First();
            List<IPlaybackTrajectory> list = u.Committed.Cast<IPlaybackTrajectory>().ToList();
            list[u.TransferMemberIndex] = ReaimPlaybackResolver.Shared.ResolveForFrame(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec, u.Plan, u.Schedule, window, out long _);
            ParsekFlightPlaybackHost.SubstituteLaterPieces(unit, live, list);
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state, GhostPlaybackLogic.ResolveLoopTurnBackBodies(
                new LoopTurnBackBodiesCache(), index, all, set), live, ReaimedPieceTrajectory.TurnedConicBodiesOf(list[index]));
            state.launchCut = unit.LaunchCutForCycle(window);
            var host = StateVectorOrbitUpdateCharacterizationTests.Alive(
                (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight)));
            host.orbitCache = new Dictionary<long, Orbit>();
            typeof(ParsekFlight).GetField("orbitCacheSources", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(host, new Dictionary<long, OrbitCacheElements>());
            host.cachedLoopUnits = set;
            Assert.True(new ParsekFlightGhostPositioner(host).TryResolvePlaybackWorldPosition(
                index, list[index], state, ut, out Vector3d world), at + ": the ghost is not placed");
            return world - stock[u.Plan.TargetBody].position;
        }

        // The recorded flight at the target, turned as one piece about the pole.
        private Vector3d Flown(double ut, double live, double psi)
        {
            TrajectoryPoint p = MoonLaunchFixture.OverTheGround(chain, ut);
            return InSpace(stock[chain.Opt.Target], p.latitude, p.longitude, p.altitude, ut, live, psi);
        }

        private void AssertNothingIsCutAtTheTarget() => Assert.DoesNotContain(
            unit.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>(), c => c.EndUT > chain.ArrivalUT);

        private double FirstAirUT => chain.AirStartUTs.Count > 0 ? chain.AirStartUTs[0] : chain.EndUT;

        private IEnumerable<double> TargetInstants()
        {
            double from = chain.ArrivalUT + 2.0;
            // The burns before the first pass, stepped into, through and out of.
            foreach (MoonLaunchFixture.Arc arc in chain.TargetArcs.Skip(1).Where(a => a.FromUT < FirstAirUT))
            {
                double on = arc.FromUT - MoonLaunchFixture.BurnHalfSeconds, off = arc.FromUT + MoonLaunchFixture.BurnHalfSeconds;
                yield return on - 0.01;
                for (double ut = on + 0.01; ut < off; ut += 4.0) yield return ut;
                yield return off - 0.01;
                yield return off + 0.01;
            }
            for (int i = 0; i < chain.AirStartUTs.Count; i++)
            {
                double down = chain.AirStartUTs[i], up = chain.AirEndUTs[i];
                for (int j = 0; j <= 4; j++) yield return from + j * (down - 1.0 - from) / 4.0;
                foreach (double ut in new[] { down - 0.01, down + 0.01, up - 0.01 }) yield return ut;
                bool lands = chain.Opt.LandInTheEnd && i == chain.AirStartUTs.Count - 1;
                for (double ut = down + 4.0; ut < up - 1.0; ut += 4.0) yield return ut;
                if (lands) break;
                yield return up + 0.01;
                from = up + 1.0;
            }
            if (!chain.Opt.LandInTheEnd)
                for (int j = 0; j <= 6; j++) yield return from + j * (chain.EndUT - 1.0 - from) / 6.0;
        }

        /// <summary>
        /// Windows 0 to 5: the ship reaches the planet's edge where the aimed arc ends, and from there to the
        /// end of the recording flies the recorded path turned as one piece, over the recorded ground in the
        /// air. Without the turn it stepped about one SOI radius at the edge.
        /// </summary>
        [Theory]
        [MemberData(nameof(AirFlights))]
        public void AnAirCapture_JoinsAtTheEdge_AndFliesOverItsRecordedGround(int flight, bool cut)
        {
            Fly((AirFlight)flight, cut);
            CelestialBody target = stock[chain.Opt.Target];
            double[] edges = Enumerable.Range(0, 6).Select(k => GapAtTheEdge(k)).ToArray();
            Assert.True(edges.All(e => e < 100.0), "edge gaps, m: " + string.Join(" ", edges.Select(e => e.ToString("F0", IC))));
            Assert.True(ReaimPlaybackResolver.ShouldSolveLandingTurn(u.Plan));
            for (long k = 0; k <= 5; k++)
            {
                double psi = Decision(k).OrbitArrivalTurnDeg;
                Assert.NotEqual(0.0, psi);
                double edge = edges[k], worstAir = 0.0, worstSpace = 0.0, worstGround = 0.0;
                foreach (double ut in TargetInstants())
                {
                    string at = "w" + k + " ut=" + ut.ToString("F1", IC);
                    Vector3d drawn = Drawn(k, ut, out double live, out int _, at);
                    double off = (drawn - Flown(ut, live, psi)).magnitude;
                    bool inAir = Enumerable.Range(0, chain.AirStartUTs.Count)
                        .Any(i => ut >= chain.AirStartUTs[i] && ut <= chain.AirEndUTs[i]);
                    if (inAir)
                    {
                        TrajectoryPoint p = MoonLaunchFixture.OverTheGround(chain, ut);
                        worstAir = Math.Max(worstAir, off);
                        worstGround = Math.Max(worstGround, (drawn - (target.GetWorldSurfacePosition(
                            p.latitude, p.longitude, p.altitude) - target.position)).magnitude);
                    }
                    else
                        worstSpace = Math.Max(worstSpace, off);
                    Assert.True(off < 100.0, at + ": " + off.ToString("F0", IC) + " m off the turned path");
                }
                output.WriteLine(string.Format(IC, "w{0} psi={1:F1} edge={2:F2} m inAir={3:F2} m overGround={4:F2} m inSpace={5:F2} m",
                    k, psi, edge, worstAir, worstGround, worstSpace));
                Assert.True(worstGround < 100.0);
            }
        }

        /// <summary>The map: every air pass and every burn between two orbits of the flight lies on the same
        /// turned path, and the orbits before, between and after them are turned with it.</summary>
        [Theory]
        [MemberData(nameof(AirFlights))]
        public void TheMapsAirPass_LiesBetweenTheTurnedOrbits(int flight, bool cut)
        {
            Fly((AirFlight)flight, cut);
            TheMapsLegs_LieOnTheOrbits();
        }

        private void TheMapsLegs_LieOnTheOrbits()
        {
            CelestialBody target = stock[chain.Opt.Target];
            double worst = 0.0;
            for (long k = 0; k <= 5; k++)
            {
                double psi = Decision(k).OrbitArrivalTurnDeg;
                int asked = 0, orbits = 0;
                foreach (int index in unit.MemberIndices)
                {
                    Recording member = u.Committed[index];
                    double liveAir = LiveAt(k, Math.Min(FirstAirUT + 1.0, chain.EndUT - 1.0));
                    List<OrbitSegment> map = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                        index, member.RecordingId, member.OrbitSegments, liveAir, set, out TurnedBodies _) ?? member.OrbitSegments;
                    foreach (OrbitSegment recorded in member.OrbitSegments.Where(s => s.bodyName == target.bodyName))
                    {
                        OrbitSegment shown = map.Single(s => s.bodyName == target.bodyName && s.startUT == recorded.startUT);
                        Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(
                            shown.longitudeOfAscendingNode - recorded.longitudeOfAscendingNode - psi), 6);
                        orbits++;
                    }
                    foreach (GhostTrajectoryPolylineRenderer.LegPolyline leg
                        in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(member))
                    {
                        if (leg.bodyName != target.bodyName) continue;
                        for (int i = 0; i < leg.PointCount; i++)
                        {
                            double ut = leg.recordedUTs[i];
                            if (ut >= chain.EndUT - 0.01) continue; // the loop starts over at that instant
                            double live = LiveAt(k, ut);
                            StandAt(live);
                            double off = (HeadOn(index, member, leg, target, ut, live, out bool _, out List<OrbitSegment> _)
                                - InSpace(target, leg.lats[i], leg.lons[i], leg.alts[i], ut, live, psi)).magnitude;
                            worst = Math.Max(worst, off);
                            Assert.True(off < 20.0, "w" + k + " ut=" + ut.ToString("F1", IC) + ": " + off.ToString("F0", IC) + " m");
                            asked++;
                        }
                    }
                }
                Assert.True(asked > (chain.AirStartUTs.Count > 0 ? 20 : 10) && orbits >= 2, "legs " + asked + " orbits " + orbits);
            }
            output.WriteLine(string.Format(IC, "w0 to 5: map leg off by at most {0:F2} m", worst));
        }

        /// <summary>
        /// A parking orbit is played whole on either side of a pass: a cut there would leave the planet
        /// standing elsewhere under everything recorded over the ground on its other side, a capture burn
        /// before it and the landing after it included. Where the loop has no room in one window the cadence
        /// takes the next.
        /// </summary>
        [Theory]
        [InlineData(3, 40.3, true)]
        [InlineData(3, 40.3, false)]
        [InlineData(2, 40.3, true)]
        [InlineData(2, 40.3, false)]
        [InlineData(2, 890.3, true)]
        [InlineData(2, 890.3, false)]
        [InlineData(4, 0.0, true)]
        [InlineData(4, 0.0, false)]
        [InlineData(5, 40.3, true)]
        [InlineData(5, 40.3, false)]
        [InlineData(9, 0.0, true)]
        [InlineData(9, 0.0, false)]
        [InlineData(10, 0.0, false)]
        public void TheParkBesideAPass_IsPlayedWhole_WhereThereIsRoom(int flight, double revs, bool cut)
        {
            Fly((AirFlight)flight, cut, parkRevs: revs);
            double[] at = chain.AirStartUTs.Count > 0
                ? new[] { chain.ArrivalUT + 1.0, CaptureUT, chain.AirStartUTs[0], chain.AirEndUTs[0], chain.EndUT - 60.0 }
                : new[] { chain.ArrivalUT + 1.0, CaptureUT, chain.TargetArcs[2].FromUT, chain.EndUT - 60.0 };
            AssertNothingIsCutAtTheTarget();
            Assert.True(ReaimPlaybackResolver.ShouldSolveLandingTurn(u.Plan));
            // The planet stands under every sample at the target as it stood when it was flown, turned by
            // the window's one angle.
            for (long k = 0; k <= 5; k++)
                foreach (double ut in at)
                    Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(360.0 * ((LiveAt(k, ut) - ut) / stock[chain.Opt.Target].rotationPeriod % 1.0)
                        - Decision(k).OrbitArrivalTurnDeg), 3);
        }

        /// <summary>A heat shield dropped in the air falls over the recorded ground, and a stage left on the
        /// captured orbit turns with it: neither stops the turn.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatThePassDrops_GoesWithTheShip(bool cut)
        {
            Fly(AirFlight.OnePass, cut, mutate: committed =>
            {
                Recording ship = committed.Single(r => r.TrackSections.Any(s => s.environment == SegmentEnvironment.Atmospheric));
                TrackSection air = ship.TrackSections.First(s => s.environment == SegmentEnvironment.Atmospheric);
                Recording Dropped(string id)
                {
                    var d = new Recording { RecordingId = id, VesselName = id, TreeId = ship.TreeId, IsDebris = true };
                    Recording.ApplyParentAnchorContract(d, ship);
                    committed.Add(d);
                    RecordingStore.CommittedTrees.FirstOrDefault(t => t.Id == ship.TreeId)?.AddOrReplaceRecording(d);
                    return d;
                }
                List<TrajectoryPoint> frames = air.frames.Take(10).ToList();
                Recording shield = Dropped("shield");
                shield.Points.AddRange(frames);
                shield.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Absolute,
                    environment = SegmentEnvironment.Atmospheric, startUT = frames[0].ut, endUT = frames[9].ut, frames = frames });
                shield.TerminalStateValue = TerminalState.Destroyed;
                Recording stage = Dropped("stage");
                stage.OrbitSegments.Add(ship.OrbitSegments.Last());
                stage.TerminalStateValue = TerminalState.Orbiting;
                stage.TerminalOrbitBody = "Duna";
            });
            Assert.Contains(logLines, l => l.Contains("landing turn ELIGIBLE") && l.Contains("turnedRiders=1 [stage]")
                && l.Contains(" airPassUT="));
        }

        /// <summary>
        /// Recorded arrivals whose capture burn is read as an air pass, the ship's orbit after it added: the
        /// approach orbit and the samples join in every window that turns, over the recorded ground. Untouched,
        /// the same flights take the orbit turn as before.
        /// </summary>
        [Theory]
        [InlineData("minmus-kpark-duna-recorded")]
        [InlineData("eve-orbit-recorded")]
        [InlineData("duna-direct-recorded")]
        [InlineData("jool-orbit-recorded")]
        public void ARecordedCapture_ReadAsAnAirPass_StaysOverItsGround(string fixture)
        {
            Load(fixture);
            Assert.True(u.Plan.OrbitArrivalTurnEligible);
            double arr = u.Plan.RecordedArrivalUT;
            Load(fixture, c =>
            {
                Recording r = c[u.TransferMemberIndex];
                int first = -1;
                for (int i = 0; i < r.TrackSections.Count; i++)
                {
                    TrackSection s = r.TrackSections[i];
                    if (s.referenceFrame != ReferenceFrame.Absolute || s.startUT < arr
                        || s.environment != SegmentEnvironment.ExoPropulsive) continue;
                    s.environment = SegmentEnvironment.Atmospheric;
                    r.TrackSections[i] = s;
                    first = first < 0 ? i : first;
                }
                Assert.True(first >= 0, "no capture burn");
                if (OrbitArrivalTurn.LineEndsInOrbitAfterAirPass(r, null, u.Plan.TargetBody, arr, out _))
                    return;
                double end = r.TrackSections.Last().endUT;
                r.OrbitSegments.Add(new OrbitSegment { bodyName = u.Plan.TargetBody, startUT = end, endUT = end + 1000.0, epoch = r.TerminalOrbitEpoch,
                    inclination = r.TerminalOrbitInclination, eccentricity = r.TerminalOrbitEccentricity, semiMajorAxis = r.TerminalOrbitSemiMajorAxis,
                    longitudeOfAscendingNode = r.TerminalOrbitLAN, argumentOfPeriapsis = r.TerminalOrbitArgumentOfPeriapsis,
                    meanAnomalyAtEpoch = r.TerminalOrbitMeanAnomalyAtEpoch });
            });
            Assert.False(u.Plan.OrbitArrivalTurnEligible);
            Assert.True(ReaimPlaybackResolver.ShouldSolveLandingTurn(u.Plan));
            CelestialBody target = stock[u.Plan.TargetBody];
            List<TrajectoryPoint> air = rec.TrackSections.Where(s => s.environment == SegmentEnvironment.Atmospheric && s.startUT >= arr)
                .SelectMany(s => s.frames).ToList();
            double lastApproach = rec.OrbitSegments.Where(s => s.bodyName == target.bodyName && s.startUT < air[0].ut).Max(s => s.endUT);
            int turned = 0;
            for (long k = 0; k <= 5; k++)
            {
                double psi = Decision(k).OrbitArrivalTurnDeg;
                if (psi == 0.0) continue;
                turned++;
                double worst = 0.0;
                foreach (TrajectoryPoint p in air.Where(p => p.ut > lastApproach && p.ut < air.Last().ut))
                {
                    string at = fixture + " w" + k + " ut=" + p.ut.ToString("F1", IC);
                    Vector3d drawn = Drawn(k, p.ut, out double _, out int _, at);
                    double off = (drawn - (target.GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude) - target.position)).magnitude;
                    worst = Math.Max(worst, off);
                    Assert.True(off < 5.0, at + ": " + off.ToString("F0", IC) + " m off the ground track");
                }
                OrbitSegment approach = Window(k).OrbitSegments.Last(s => s.bodyName == target.bodyName && s.startUT < air[0].ut);
                double ut0 = air.First(p => p.ut >= lastApproach).ut, live0 = LiveAt(k, ut0);
                Vector3d ghost = Drawn(k, ut0, out live0, out int _, fixture);
                double step = (ghost - OnOrbit(target, approach, ut0)).magnitude;
                output.WriteLine(string.Format(IC, "w{0} {1} psi={2:F1} overGround={3:F2} m join={4:F0} m", k, fixture, psi, worst, step));
                Assert.True(step < 1000.0, fixture + " w" + k + ": " + step.ToString("F0", IC) + " m off the turned approach");
            }
            Assert.True(turned >= 3, fixture + " turned " + turned);
        }

        // Where the aimed Sun arc ends against where the ship stands when the clock lets it in, both seen
        // from the planet at the instant the ship reaches the edge: when the clock does, or as much later as
        // the arc is aimed to arrive.
        private double GapAtTheEdge(long window)
        {
            List<OrbitSegment> segs = Assert.IsType<ReaimedTrajectory>(ReaimPlaybackResolver.Shared.ResolveForFrame(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec, u.Plan, u.Schedule, window, out long _)).OrbitSegments;
            OrbitSegment sun = segs.Last(s => s.bodyName == "Sun"), arrival = segs.First(s => s.bodyName == chain.Opt.Target);
            double arr = u.Plan.RecordedArrivalUT, later = unit.ArrivalTurnSource?.ArrivesLaterSeconds(window) ?? 0.0;
            double live = LiveAt(window, arr - 2.0) + 2.0 - 1e-3 + later;
            CelestialBody body = stock[chain.Opt.Target], star = stock["Sun"];
            StandAt(live);
            Vector3d planet = body.orbitDriver.orbit.getPositionAtUT(live) - star.position;
            return (OnOrbit(star, sun, arr - 1e-3 + later) - planet - OnOrbit(body, arrival, arr)).magnitude;
        }
    }
}
