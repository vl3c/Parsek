using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Display;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The burns of a re-aimed window that turned its orbits (todo REAIM-MAP-LEG-TURN-LEFTOVERS), over the
    /// recorded flights through the real unit builder, window resolver, positioner read and map leg code:
    /// the ghost of an arrival that stays in orbit flies its capture burn on the turned orbit instead of
    /// standing still, the map draws that burn and the marker at the same place, and a burn line between
    /// two turned orbits lies on its own path all along, not only at its ends. Every measure is against
    /// the window's own orbits or the recorded path turned as one piece, never against the code's own turn.
    /// </summary>
    [Collection("Sequential")]
    public partial class ReaimTurnedArrivalBurnTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const long LastWindow = 4;
        private readonly Planetarium priorPlanetarium = Planetarium.fetch;
        private StockReaimBodies stock;
        private double zup;
        private OrbitArrivalTurnFixtureTests.LoadedUnit u;
        private GhostPlaybackLogic.LoopUnit unit;
        private GhostPlaybackLogic.LoopUnitSet set;
        private List<IPlaybackTrajectory> all;
        private Recording rec;
        private Planetarium clock;

        public void Dispose()
        {
            stock?.Dispose();
            Planetarium.fetch = priorPlanetarium;
            ParsekFlight.PlaybackBodiesForTesting = null;
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        // Stock's rotation angle at UT 0, so a recorded ground-fixed sample stands where the recorded orbit
        // was (TheRecordedSamples_StandOnTheRecordedOrbits).
        private static readonly Dictionary<string, double> GroundAtZero = new Dictionary<string, double>
        {
            { "Kerbin", 90.0 }, { "Moho", 190.0 }, { "Eve", 0.0 }, { "Duna", 90.0 }, { "Dres", 25.0 },
            { "Jool", 0.0 }, { "Eeloo", 25.0 }, { "Mun", 230.0 }, { "Minmus", 230.0 },
        };

        private void Load(string fixture, Action<List<Recording>> mutate = null)
        {
            StandUpTheBodies();
            Take(OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                c => { CommittedListOptimizer.PopulateLoopSyncParentIndices(c); mutate?.Invoke(c); },
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true)));
        }

        private void StandUpTheBodies()
        {
            zup = 40.0;
            stock?.Dispose(); // a second set-up would save this one's turned frame as the frame to put back
            stock = new StockReaimBodies(zup);
            foreach (KeyValuePair<string, double> body in GroundAtZero)
                stock[body.Key].initialRotation = body.Value;
            clock = StateVectorOrbitUpdateCharacterizationTests.Alive(
                (Planetarium)FormatterServices.GetUninitializedObject(typeof(Planetarium)));
            Planetarium.fetch = clock;
            ParsekFlight.PlaybackBodiesForTesting = GroundAtZero.Keys.Select(n => stock[n]).ToList();
        }

        private void Take(OrbitArrivalTurnFixtureTests.LoadedUnit loaded)
        {
            u = loaded;
            unit = u.Unit;
            set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
            rec = u.Committed[u.TransferMemberIndex];
        }

        private static double GroundAngle(CelestialBody b, double ut)
            => b.initialRotation + 360.0 * (ut / b.rotationPeriod % 1.0);

        private void StandAt(double liveUT)
        {
            clock.time = liveUT;
            foreach (string name in GroundAtZero.Keys)
            {
                CelestialBody b = stock[name];
                Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, GroundAngle(b, liveUT) - zup, ref b.BodyFrame);
            }
        }

        private double LiveAt(long window, double recordedUT)
        {
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(
                unit, unit.LaunchUTForCycle(window) + 1.0, recordedUT, out double live));
            return live;
        }

        // Where a recorded ground-fixed sample was in space, turned about its body's pole by turnDeg.
        private static Vector3d InSpace(
            CelestialBody b, double lat, double lon, double alt, double ut, double live, double turnDeg)
            => b.GetWorldSurfacePosition(lat, lon + GroundAngle(b, ut) - GroundAngle(b, live) + turnDeg, alt)
                - b.position;

        private static Vector3d OnOrbit(CelestialBody b, OrbitSegment s, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, b).getPositionAtUT(ut) - b.position;

        private ReaimPlaybackResolver.WindowDecision Decision(long window)
        {
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments),
                rec.OrbitSegments, u.Plan, u.Schedule, window, out ReaimPlaybackResolver.WindowDecision d));
            return d;
        }

        private ReaimedTrajectory Window(long window)
            => Assert.IsType<ReaimedTrajectory>(ReaimPlaybackResolver.Shared.ResolveForFrame(
                unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments), rec, u.Plan, u.Schedule,
                window, out long _));

        // The state the flight engine stamps for the primary copy of a window.
        private GhostPlaybackState Stamped(long window, double liveUT)
        {
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state, GhostPlaybackLogic.ResolveLoopTurnBackBodies(
                new LoopTurnBackBodiesCache(), u.TransferMemberIndex, all, set), liveUT);
            state.launchCut = unit.LaunchCutForCycle(window);
            return state;
        }

        public static IEnumerable<object[]> OrbitArrivals() => new[]
        {
            new object[] { "moho-orbit-recorded" }, new object[] { "dres-orbit-recorded" },
            new object[] { "duna-direct-recorded" }, new object[] { "eeloo-orbit-recorded" },
            new object[] { "eve-orbit-recorded" }, new object[] { "jool-orbit-recorded" },
            new object[] { "minmus-duna-recorded" }, new object[] { "minmus-kpark-duna-recorded" },
            new object[] { "mun-duna-recorded" }, new object[] { "minmus-ground-duna-recorded" },
        };

        /// <summary>The premise of every distance below: recorded samples and recorded orbits are the same
        /// flight on these bodies.</summary>
        [Theory]
        [MemberData(nameof(OrbitArrivals))]
        public void TheRecordedSamples_StandOnTheRecordedOrbits(string fixture)
        {
            Load(fixture);
            CelestialBody target = stock[u.Plan.TargetBody];
            StandAt(1000.0);
            OrbitSegment last = rec.OrbitSegments.Last(s => s.bodyName == target.bodyName);
            TrajectoryPoint first = rec.TrackSections.First(s => s.referenceFrame == ReferenceFrame.Absolute
                && s.startUT >= last.endUT - 1.0 && s.frames != null && s.frames.Count > 0).frames[0];
            double off = (InSpace(target, first.latitude, first.longitude, first.altitude, first.ut, 1000.0, 0.0)
                - OnOrbit(target, last, first.ut)).magnitude;
            Assert.True(off < 1000.0, fixture + ": " + off.ToString("F0", IC) + " m");
        }

        /// <summary>
        /// Between the orbits at the target the flight ghost is placed for every instant of the recording,
        /// where the turned path goes: it leaves the turned approach orbit without a step. It stood still
        /// for the whole capture burn (96 s to 817 s of these flights).
        /// </summary>
        [Theory]
        [MemberData(nameof(OrbitArrivals))]
        public void TheGhost_FliesTheCaptureBurnOnTheTurnedPath(string fixture)
        {
            Load(fixture);
            Assert.True(u.Plan.OrbitArrivalTurnEligible);
            CelestialBody target = stock[u.Plan.TargetBody];
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            double lastSampleUT = rec.TrackSections.Last(s => s.frames != null && s.frames.Count > 0).frames.Last().ut;
            int asked = 0;
            for (long k = 0; k <= LastWindow; k++)
            {
                double psi = Decision(k).OrbitArrivalTurnDeg;
                Assert.NotEqual(0.0, psi);
                ReaimedTrajectory window = Window(k);
                OrbitSegment approach = window.OrbitSegments.Last();
                Assert.Equal(target.bodyName, approach.bodyName);
                foreach (TrackSection section in rec.TrackSections.Where(s =>
                    s.referenceFrame == ReferenceFrame.Absolute && s.startUT >= approach.endUT - 1.0))
                    for (int f = 0; f < section.frames.Count; f++)
                    {
                        TrajectoryPoint p = section.frames[f];
                        if (p.ut < approach.endUT || p.ut >= lastSampleUT)
                            continue;
                        string at = fixture + " w" + k + " ut=" + p.ut.ToString("F1", IC);
                        double live = LiveAt(k, p.ut);
                        StandAt(live);
                        GhostPlaybackState state = Stamped(k, live);
                        Assert.True(positioner.TryResolveLandingTurnSectionWorldPosition(
                            window, p.ut, state, out Vector3d world), at + ": the ghost is not placed");
                        double off = (world - target.position
                            - InSpace(target, p.latitude, p.longitude, p.altitude, p.ut, live, psi)).magnitude;
                        Assert.True(off < 5.0, at + ": " + off.ToString("F0", IC) + " m off the turned path");
                        // The draw takes the turn-back the read takes.
                        Assert.Equal(ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, p.ut)
                            .BodyFixedShiftFor(target.bodyName).Seconds,
                            GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, p.ut)
                                .BodyFixedShiftFor(target.bodyName).Seconds);
                        if (asked++ == 0 || f == 0 && p.ut < approach.endUT + 1.0)
                        {
                            double step = (world - target.position - OnOrbit(target, approach, p.ut)).magnitude;
                            Assert.True(step < 1000.0, at + ": " + step.ToString("F0", IC) + " m off the turned orbit");
                        }
                    }
            }
            Assert.True(asked > 50, fixture + ": only " + asked);
        }

        /// <summary>
        /// The map's burn line at the target is asked of the window's turned orbits and its head is where the
        /// flight ghost is, for every sample. It was drawn where the recorded path went, hundreds of km to a
        /// million km away.
        /// </summary>
        [Theory]
        [MemberData(nameof(OrbitArrivals))]
        public void TheMapsBurnAtTheTarget_LiesOnTheTurnedPath(string fixture)
        {
            Load(fixture);
            CelestialBody target = stock[u.Plan.TargetBody];
            int index = u.TransferMemberIndex, asked = 0;
            for (long k = 0; k <= LastWindow; k++)
            {
                double psi = Decision(k).OrbitArrivalTurnDeg;
                foreach (GhostTrajectoryPolylineRenderer.LegPolyline leg
                    in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec))
                {
                    if (leg.bodyName != target.bodyName || leg.startUT < u.Plan.RecordedArrivalUT - 1.0)
                        continue;
                    for (int i = 0; i < leg.PointCount; i++)
                    {
                        double ut = leg.recordedUTs[i], live = LiveAt(k, ut);
                        StandAt(live);
                        double off = (HeadOn(index, rec, leg, target, ut, live, out bool _, out List<OrbitSegment> segs)
                            - InSpace(target, leg.lats[i], leg.lons[i], leg.alts[i], ut, live, psi)).magnitude;
                        string at = fixture + " w" + k + " ut=" + ut.ToString("F1", IC);
                        Assert.Same(Window(k).OrbitSegments, segs);
                        Assert.True(off < 20.0, at + ": " + off.ToString("F0", IC) + " m");
                        asked++;
                    }
                }
            }
            Assert.True(asked > 10, fixture + ": only " + asked);
        }

        /// <summary>
        /// A burn between two orbits a window turned lies on its own turned path from end to
        /// end. Fitted between the two alone, its middle slid off by up to 16 km, on a flat launch orbit.
        /// </summary>
        [Theory]
        [InlineData("moho-orbit-recorded")]
        [InlineData("duna-direct-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        [InlineData("jool-orbit-recorded")]
        [InlineData("duna-direct-landing-recorded")]
        [InlineData("mun-duna-recorded")]
        [InlineData("minmus-ground-duna-recorded")]
        public void ABurnBetweenTwoTurnedOrbits_DoesNotSlideOffItsPath(string fixture)
        {
            Load(fixture);
            LaunchTurnAxis axis = u.Plan.MoonTurnAxis;
            int anchoredLegs = 0;
            for (long k = 0; k <= LastWindow; k++)
            {
                double psiD = Decision(k).DepartureTurnDeg;
                foreach (int index in unit.MemberIndices)
                    foreach (GhostTrajectoryPolylineRenderer.LegPolyline leg
                        in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(u.Committed[index]))
                    {
                        if (leg.bodyName == "Sun" || !stock.Has(leg.bodyName)
                            || leg.startUT > u.Plan.RecordedSoiExitUT)
                            continue;
                        CelestialBody body = stock[leg.bodyName];
                        for (int i = 0; i < leg.PointCount; i++)
                        {
                            double ut = leg.recordedUTs[i], live = LiveAt(k, ut);
                            StandAt(live);
                            Vector3d head = HeadOn(index, u.Committed[index], leg, body, ut, live,
                                out bool anchored, out List<OrbitSegment> segs);
                            if (!anchored)
                                break;
                            anchoredLegs += i == 0 ? 1 : 0;
                            Assert.True(psiD == 0.0 || segs != null); // else the recorded orbits hold it
                            Vector3d onItsPath = InSpace(body, leg.lats[i], leg.lons[i], leg.alts[i], ut, live, axis == null ? psiD : 0.0);
                            if (axis != null) // from Minmus's ground: about its pole there, with Minmus round Kerbin
                                onItsPath = axis.Turn(psiD, leg.bodyName).InFrameAt(zup).Rotate(onItsPath.xzy).xzy;
                            double off = (head - onItsPath).magnitude;
                            Assert.True(off < 20.0, fixture + " w" + k + " " + leg.bodyName + " ut="
                                + ut.ToString("F1", IC) + ": " + off.ToString("F0", IC) + " m");
                        }
                    }
            }
            Assert.True(anchoredLegs >= 5, fixture + ": only " + anchoredLegs);
        }

        // The leg's head as the map publishes it, body-relative, from the inputs its walk collects.
        private Vector3d HeadOn(int index, Recording member, GhostTrajectoryPolylineRenderer.LegPolyline leg,
            CelestialBody body, double ut, double live, out bool anchored, out List<OrbitSegment> anchorSegments)
        {
            List<OrbitSegment> arrival = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                index, member.RecordingId, member.OrbitSegments, live, set, out TurnedBodies arrivalBody);
            List<OrbitSegment> launch = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                index, member.RecordingId, member.OrbitSegments, live, set,
                out TurnedBodies launchBodies);
            anchorSegments = GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(
                arrival, arrivalBody, launch, launchBodies, leg.bodyName);
            LoopTurnBack turnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                index, live, ut, all, set, new LoopTurnBackBodiesCache());
            Orbit before = null, after = null;
            var head = GhostTrajectoryPolylineRenderer.ComputeLegHead(member, leg, 0, body, ut,
                double.NaN, double.NaN, 1, ref before, ref after,
                GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, leg.bodyName), turnBack, anchorSegments);
            anchored = head.Anchored;
            return head.BodyRelative;
        }

        /// <summary>
        /// Lane V49M's stop before the burn at Kerbin (todo MAP-BRIDGE-OVER-A-LONG-COAST): on both launches
        /// the burn's line is drawn ahead there, it begins kilometres past the coast of two days it ends, and
        /// the bridge between them needs samples closer than the coast's own. The line the game then writes is
        /// the one the lane asks for.
        /// </summary>
        [Fact]
        public void V49MsStopBeforeTheKerbinBurn_BridgesACoastOfDays()
        {
            Load("minmus-duna-recorded");
            CelestialBody kerbin = stock["Kerbin"];
            int index = u.TransferMemberIndex, n = GhostTrajectoryPolylineRenderer.BridgeMergeSampleCount;
            const double burnUT = MoonLaunchLaneSpecTests.V49MKerbinBurnUT;
            GhostTrajectoryPolylineRenderer.LegPolyline leg = GhostTrajectoryPolylineRenderer
                .BuildLegsForRecording(rec).Single(l => l.bodyName == "Kerbin" && Math.Abs(l.startUT - burnUT) < 10.0);
            string spec = MoonLaunchLaneSpecTests.Spec(MoonLaunchLaneSpecTests.V49M);
            string wanted = MoonLaunchLaneSpecTests.Patterns(spec, "required").Single(p => p.Contains("Seam bridge drawn"));
            for (long k = 0; k <= 1; k++)
            {
                double live = LiveAt(k, burnUT - 300.0);
                StandAt(live);
                // The line ahead of the ship reaches past the burn, and no aimed orbit stands for it.
                List<OrbitSegment> drawn = TrajectoryMath.CoalesceSameOrbitFragments(
                    GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                        index, rec.RecordingId, rec.OrbitSegments, live, set, out long window));
                Assert.Equal(k, window);
                ForwardRenderWindow.ForwardWindow ahead = ForwardRenderWindow.ComputeForwardWindow(
                    drawn, burnUT - 300.0, b => stock[b].gravParameter, rec.EndUT, rec.StartUT);
                Assert.True(ahead.StopUT >= leg.endUT, "the line stops at " + ahead.StopUT.ToString("R", IC));
                GhostTrajectoryPolylineRenderer.TryResolveReaimedLegFilter(index, rec, live, set, out ReaimedLegFilter filter);
                Assert.False(filter.Supersedes(rec.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT));

                OrbitSegment coast = drawn.Single(s => s.bodyName == "Kerbin" && Math.Abs(s.endUT - burnUT) < 0.01);
                double span = GhostTrajectoryPolylineRenderer.ComputeBridgeSampleSpanSeconds(coast.startUT, coast.endUT,
                    ForwardRenderWindow.ComputePeriod(coast.semiMajorAxis, kerbin.gravParameter));
                Vector3d[] Slice(double seconds) => Enumerable.Range(0, n + 1).Select(i => OnOrbit(kerbin, coast,
                    GhostTrajectoryPolylineRenderer.BridgeSampleUT(coast.startUT, coast.endUT, seconds, true, n - i))).ToArray();
                Vector3d[] far = Slice(span);
                double legUT = leg.recordedUTs[0], seamDt = legUT - coast.endUT;
                Vector3d legStart = HeadOn(index, rec, leg, kerbin, legUT, LiveAt(k, legUT), out bool anchored, out _);
                var seam = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(legStart, far[0],
                    GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(far, n, 0));
                Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve, seam.Kind);
                double gap = (far[0] - legStart).magnitude, speed = GhostTrajectoryPolylineRenderer.ConicSpeedAtRadius(
                    kerbin.gravParameter, coast.semiMajorAxis, far[0].magnitude);
                double length = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(gap, far[0].magnitude, seamDt, speed);
                Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeJoinWithinLength((far[1] - far[0]).magnitude, length));
                int halvings = GhostTrajectoryPolylineRenderer.ResolveBridgeSpanHalvings(span, length, speed);
                Vector3d[] near = Slice(GhostTrajectoryPolylineRenderer.HalvedBridgeSpanSeconds(span, halvings));
                int join = GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(near, n, length);
                double joinAt = GhostTrajectoryPolylineRenderer.BridgeLengthToIndex(near, join);
                Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeJoinWithinLength(joinAt, length));
                Assert.True(GhostTrajectoryPolylineRenderer.IsSeamGapAhead(legStart, near[0],
                    GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(near, n, 0)));
                string line = GhostTrajectoryPolylineRenderer.FormatSeamBridgeDrawn(rec.RecordingId, 0, "start",
                    "sampled-conic", seam.AngleRad * 180.0 / Math.PI, coast.bodyName, join, gap / 1000.0, length / 1000.0,
                    seamDt, gap / 1000.0, 0.0, anchored, 0.0, joinAt / 1000.0, halvings);
                output.WriteLine("w" + k + " coast=" + (coast.endUT - coast.startUT).ToString("F0", IC) + "s far="
                    + ((far[1] - far[0]).magnitude / 1000.0).ToString("F0", IC) + "km stop=" + ahead.StopUT.ToString("F1", IC)
                    + " leg=" + leg.startUT.ToString("F1", IC) + ".." + leg.endUT.ToString("F1", IC) + " " + line);
                Assert.Matches(wanted, "[Parsek][VERBOSE][GhostMap] " + line);
            }
        }

        /// <summary>A landing waits its turn out on the clock, so its unit has no turn to hand its samples;
        /// a window that did not turn keeps the launch side's own clock object.</summary>
        [Fact]
        public void OnlyATurnedOrbitArrival_CarriesAnArrivalTurn()
        {
            Load("duna-direct-landing-recorded");
            Assert.True(ReaimPlaybackResolver.ShouldSolveLandingTurn(u.Plan));
            Assert.NotEqual(0.0, Decision(0).OrbitArrivalTurnDeg);
            Assert.NotNull(unit.MoonLaunch.Ground); // the clock that varies is the launch side's
            Assert.Null(unit.LaunchCutForCycle(0)?.TurnAt(u.Plan.RecordedArrivalUT + 1.0));

            var launchSide = new LaunchCutClock(new[] { 10.0 }, new[] { 5.0 }, 100.0) { InertialConicBody = "Mun" };
            int asked = 0;
            LaunchSideTurn answer = null;
            var clocks = new GhostPlaybackLogic.ArrivalTurnClocks(c => { asked++; return answer; });
            Assert.Same(launchSide, clocks.ForCycle(3, launchSide));
            Assert.Null(clocks.ForCycle(3, null));
            Assert.Null(clocks.ForCycle(-1, null));
            Assert.Equal(2, asked);

            answer = LaunchSideTurn.AtArrival(90.0, 200.0, "Duna", _ => 400.0);
            LaunchCutClock turned = clocks.ForCycle(3, launchSide);
            Assert.Same(turned, clocks.ForCycle(3, launchSide));
            Assert.Equal(3, asked);
            Assert.Equal("Mun", turned.InertialConicBody);
            foreach (double ut in new[] { 5.0, 10.0, 99.0, 100.0, 300.0 })
                Assert.Equal(launchSide.ShiftAt(ut), turned.ShiftAt(ut));
            Assert.Null(turned.TurnAt(199.0));
            Assert.Equal(-100.0, turned.TurnAt(200.0).ShiftSecondsFor("Duna"));
            Assert.Equal(0.0, turned.TurnAt(200.0).ShiftSecondsFor("Kerbin"));
        }

        /// <summary>A recorded orbit piece at the target, drawn as a checkpoint, turns with the window; a
        /// later piece hands out its orbits turned already and its samples as recorded, so each turns once.</summary>
        [Fact]
        public void TheArrivalTurn_IsTakenOnce()
        {
            var bodies = new LoopTurnBackBodies(new HashSet<string>(), new[] { "r" }, new object[] { null });
            LaunchCutClock clock = LaunchCutClock.WithArrivalTurn(null,
                LaunchSideTurn.AtArrival(90.0, 200.0, "Duna", _ => 400.0));
            LoopTurnBack raw = new LoopTurnBack(1000.0, bodies).WithLaunchTurn(clock, 250.0);
            Assert.Equal(900.0, raw.BodyFixedShiftFor("Duna").Seconds);
            Assert.Equal(1000.0, raw.BodyFixedShiftFor("Ike").Seconds);
            Assert.Equal(-100.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(raw, "Duna").Seconds);
            LoopTurnBack piece = new LoopTurnBack(1000.0, bodies) { TurnedConicBodies = "Duna" }.WithLaunchTurn(clock, 250.0);
            Assert.Equal(900.0, piece.BodyFixedShiftFor("Duna").Seconds);
            Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(piece, "Duna").Seconds);
            // A wait round a launch moon names that moon, not the target: the arrival still turns.
            LoopTurnBack waited = new LoopTurnBack(1000.0, bodies) { TurnedConicBodies = "Mun" }.WithLaunchTurn(clock, 250.0);
            Assert.Equal(-100.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(waited, "Duna").Seconds);
            Assert.Equal(1000.0, new LoopTurnBack(1000.0, bodies).WithLaunchTurn(clock, 199.0).BodyFixedShiftFor("Duna").Seconds);
        }

        // Past a turned arrival the later pieces read a relative stretch over the ground
        // (OrbitArrivalTurn.ReadRelativeOverTheGround), so the marker, which reads the committed section, turns
        // its shadow with the ship's own path even beside a station the loop knows nothing of.
        // catches: the marker on the recorded ground track beside a station at Bop (71 km off) and Ike.
        [Fact]
        public void PastATurnedArrival_ARelativeStretchTurnsWithTheShipsOwnPath()
        {
            var bodies = new LoopTurnBackBodies(new HashSet<string>(), new[] { "r" }, new object[] { null });
            LaunchCutClock moon = LaunchCutClock.WithArrivalTurn(null,
                LaunchSideTurn.AtArrival(90.0, 200.0, new TurnedBodies("Jool", "Bop"), b => b == "Bop" ? 800.0 : 400.0));
            LoopTurnBack at = new LoopTurnBack(1000.0, bodies).WithLaunchTurn(moon, 250.0);
            Assert.True(at.ShadowSections);
            Assert.NotEqual(0.0, at.ShiftFor("Bop", 0.0).Seconds);
            Assert.Equal(at.ShiftFor("Bop", 0.0).Seconds, at.AnchoredShiftFor("pid:7", "Bop", 0.0).Seconds);
            // Before the arrival nothing changes.
            Assert.False(new LoopTurnBack(1000.0, bodies).WithLaunchTurn(moon, 199.0).ShadowSections);
            LaunchCutClock planet = LaunchCutClock.WithArrivalTurn(null, LaunchSideTurn.AtArrival(90.0, 200.0, "Duna", _ => 400.0));
            Assert.True(new LoopTurnBack(1000.0, bodies).WithLaunchTurn(planet, 250.0).ShadowSections);
            Assert.False(new LoopTurnBack(1000.0, bodies).WithLaunchTurn(planet, 199.0).ShadowSections);
        }
    }
}
