using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.Display;
using Parsek.Reaim;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Every place that reads a looped flight from Minmus where it was recorded over the ground
    /// (plan-reaim-moon-launch.md step 7, owner rulings 2026-12-22): Minmus's orbit is tilted, so its windows
    /// turn about that orbit's normal, which no longitude shift can say. Each reader is held to the recorded
    /// place turned in space by this file's own sums, on real burns round Minmus and Kerbin.
    /// </summary>
    [Collection("Sequential")]
    public class MoonLaunchTiltReadTests : IDisposable
    {
        private const string Straight = "minmus-duna-recorded", Parked = "minmus-kpark-duna-recorded",
            Ground = MoonGroundLoopFixtureTests.Fixture;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private StockReaimBodies stock;
        private double zup;
        private OrbitArrivalTurnFixtureTests.LoadedUnit u;
        private GhostPlaybackLogic.LoopUnit unit;
        private GhostPlaybackLogic.LoopUnitSet set;
        private List<IPlaybackTrajectory> all;

        public MoonLaunchTiltReadTests(ITestOutputHelper output) { this.output = output; Reset(); }

        public void Dispose()
        {
            stock?.Dispose();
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

        private void Load(string fixture, double zupAngleDeg)
        {
            zup = zupAngleDeg;
            stock = new StockReaimBodies(zupAngleDeg);
            ParsekFlight.PlaybackBodiesForTesting = new List<CelestialBody> { stock["Kerbin"], stock["Minmus"] };
            u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c),
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true));
            unit = u.Unit;
            Assert.NotNull(unit.ReaimPlan.Value.MoonTurnAxis);
            set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
        }

        // ------------------------------------------------------------------ this file's own sums

        private const double Deg = Math.PI / 180.0;

        private static Vector3d About(Vector3d axis, double degrees, Vector3d v)
        {
            double c = Math.Cos(degrees * Deg), s = Math.Sin(degrees * Deg);
            return v * c + Vector3d.Cross(axis, v) * s + axis * (Vector3d.Dot(axis, v) * (1.0 - c));
        }

        private static readonly Vector3d Pole = new Vector3d(0, 0, 1);

        private double GroundAngle(CelestialBody b, double ut) => b.initialRotation + 360.0 * (ut / b.rotationPeriod % 1.0);

        // Stock's own body frame as it stands at a live time (CelestialBody.CBUpdate).
        private void StandAt(double liveUT)
        {
            foreach (string name in new[] { "Kerbin", "Minmus" })
            {
                CelestialBody b = stock[name];
                Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, GroundAngle(b, liveUT) - zup, ref b.BodyFrame);
            }
        }

        // A recorded place as it stood in space at recordedUT, turned with the moon and seen in the world.
        private Vector3d Turned(CelestialBody b, double lat, double lon, double alt, double recordedUT, double turnDeg)
        {
            double c = Math.Cos(lat * Deg);
            Vector3d inSpace = About(Pole, GroundAngle(b, recordedUT) - zup,
                new Vector3d(c * Math.Cos(lon * Deg), c * Math.Sin(lon * Deg), Math.Sin(lat * Deg)));
            return InSpaceTurn(b, turnDeg, inSpace).xzy * (b.Radius + alt);
        }

        // From the ground, what was flown round Minmus turns about its pole, as that ground does; what was
        // flown round Kerbin turns with Minmus and then swings onto the point the ship leaves Minmus at.
        private Vector3d InSpaceTurn(CelestialBody b, double turnDeg, Vector3d v)
        {
            if (unit.MoonLaunch.Pad == null)
                return About(MoonOrbitNormal(), turnDeg, v);
            if (b.bodyName == "Minmus")
                return About(Pole, turnDeg, v);
            double exitUT = unit.MoonLaunch.Pad.MoonExitUT;
            OrbitSegment after = u.Committed.SelectMany(r => r.OrbitSegments)
                .First(s => s.bodyName == "Kerbin" && Math.Abs(s.startUT - exitUT) < 60.0);
            Vector3d ship = new Orbit(after.inclination, after.eccentricity, after.semiMajorAxis, after.longitudeOfAscendingNode,
                    after.argumentOfPeriapsis, after.meanAnomalyAtEpoch, after.epoch, b).getRelativePositionAtUT(exitUT),
                moon = stock["Minmus"].orbit.getRelativePositionAtUT(exitUT);
            Vector3d withMoon = About(MoonOrbitNormal(), turnDeg, ship),
                leaves = About(MoonOrbitNormal(), turnDeg, moon) + About(Pole, turnDeg, ship - moon);
            Vector3d side = Vector3d.Cross(withMoon, leaves);
            double swing = Math.Atan2(side.magnitude, Vector3d.Dot(withMoon, leaves)) / Deg;
            return About(side.normalized, swing, About(MoonOrbitNormal(), turnDeg, v));
        }

        // From where Minmus goes, not from its elements.
        private Vector3d MoonOrbitNormal()
        {
            Orbit o = stock["Minmus"].orbit;
            return Vector3d.Cross(o.getRelativePositionAtUT(0.0), o.getRelativePositionAtUT(o.period / 4.0)).normalized;
        }

        private double Live(long k, double ut) => unit.LaunchUTForCycle(k)
            + GhostPlaybackLogic.CompressSpanUT(ut, unit.LoiterCuts) - unit.SpanStartUT;

        private bool Cut(double ut) => GhostPlaybackLogic.CompressSpanUT(ut + 0.01, unit.LoiterCuts)
            - GhostPlaybackLogic.CompressSpanUT(ut, unit.LoiterCuts) < 0.005;

        // The samples the ghost is drawn from before the ship leaves Kerbin, by recording and section.
        private IEnumerable<(int index, TrackSection section, int i)> Burns()
        {
            double exitUT = u.Plan.RecordedSoiExitUT;
            foreach (int m in unit.MemberIndices)
                foreach (TrackSection s in u.Committed[m].TrackSections.Where(
                    s => s.referenceFrame == ReferenceFrame.Absolute && s.frames != null))
                    for (int i = 1; i < s.frames.Count - 1; i++)
                        if (s.frames[i].ut < exitUT && !Cut(s.frames[i].ut) && s.frames[i + 1].ut > s.frames[i].ut)
                            yield return (m, s, i);
        }

        private GhostPlaybackState StateFor(int index, long k, double live, double ut)
        {
            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLoopTurnBack(state,
                GhostPlaybackLogic.ResolveLoopTurnBackBodies(new LoopTurnBackBodiesCache(), index, all, set), live);
            state.launchCut = unit.LaunchCutForCycle(k);
            state.bodyFixedShiftSeconds = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(index, live, ut, set);
            return state;
        }

        private static bool Lookup(StockReaimBodies stock, string name, BodyFixedTurn shift, out GhostPlaybackLogic.TailPlanetTurn turn)
            => GhostPlaybackLogic.TryResolveTailPlanetTurn(stock[name], shift, out turn);

        // ------------------------------------------------------------------ the readers

        // catches: any one scene that draws or reads a burn beside the ghost the others show, and a turn
        // made about the planet's pole or in the wrong order with the ground's own.
        [Theory]
        [InlineData(Straight, 0.0)]
        [InlineData(Straight, 137.0)]
        [InlineData(Parked, 0.0)]
        [InlineData(Parked, 137.0)]
        [InlineData(Ground, 0.0)]
        [InlineData(Ground, 137.0)]
        public void EveryReader_PutsABurnWhereTheTurnedFlightPassed(string fixture, double zupAngleDeg)
        {
            Load(fixture, zupAngleDeg);
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            var resolver = new GhostMapPlacementResolver("GhostMap", "Map marker", "moon-tilt-test-", null, n => stock[n]);
            var worst = new Dictionary<string, double>();
            double leastUntilted = double.MaxValue;
            var seen = new Dictionary<string, int> { ["Kerbin"] = 0, ["Minmus"] = 0 };
            for (long k = 0; k <= 4; k++)
            {
                double theta = unit.MoonLaunch.WindowAt(k).TurnDegrees;
                Assert.NotEqual(0.0, theta);
                foreach (var g in Burns().GroupBy(b => (b.index, b.section.startUT)))
                    foreach ((int index, TrackSection section, int i) in g.Where((_, n) => n % 5 == 0))
                    {
                        TrajectoryPoint p = section.frames[i];
                        Recording rec = u.Committed[index];
                        CelestialBody body = stock[p.bodyName];
                        double live = Live(k, p.ut);
                        StandAt(live);
                        Vector3d want = Turned(body, p.latitude, p.longitude, p.altitude, p.ut, theta);
                        void Near(string reader, Vector3d at)
                        {
                            double off = (at - want).magnitude;
                            string key = reader + " " + p.bodyName;
                            worst[key] = Math.Max(worst.TryGetValue(key, out double w) ? w : 0.0, off);
                            Assert.True(off < 1.0, key + " off by " + off.ToString("R", IC) + " m at "
                                + p.ut.ToString("R", IC) + " window " + k.ToString(IC));
                        }
                        seen[p.bodyName]++;
                        GhostPlaybackState state = StateFor(index, k, live, p.ut);

                        // Flight: the pair between two samples (Update, then LateUpdate), a lone sample.
                        LoopTurnBack draw = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, p.ut);
                        BodyFixedTurn turn = draw.BodyFixedShiftFor(p.bodyName);
                        // Over ground that has turned as far as the ship, a sample needs no turn at all.
                        bool overItsGround = fixture == Ground && p.bodyName == "Minmus";
                        Assert.True(turn.Tilts != overItsGround, "tilt on " + p.bodyName + ": " + turn.Tilts);
                        ParsekFlightPlaybackLane.GhostPosEntry entry = ParsekFlightGhostPositioner.BuildPointPairEntry(
                            body, p, p.altitude, turn, body, section.frames[i + 1], section.frames[i + 1].altitude, turn, 0f,
                            out Vector3d first, out Vector3d second);
                        Near("flight pair", first);
                        Near("flight pair, late", ParsekFlightGhostPositioner.ResolvePointPairPosition(entry));
                        entry.t = 1f;
                        Assert.InRange((ParsekFlightGhostPositioner.ResolvePointPairPosition(entry) - second).magnitude, 0.0, 0.01);
                        Near("flight point", turn.WorldPosition(body, p.latitude, p.longitude, p.altitude));

                        // From Minmus's ground the climb is over the ground it was flown over, by the clock alone.
                        if (overItsGround)
                            Near("recorded place over the ground", body.GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude));

                        // The zone distance and the far watch.
                        Assert.True(positioner.TryResolvePlaybackWorldPosition(index, rec, state, p.ut, out Vector3d read), "no position read");
                        Near("position read", read);

                        // The Space Center, which draws Kerbin's ghosts only.
                        int cachedIndex = 0, cachedKey = ParsekKSC.KscFlatPointFrameSourceKey;
                        LoopTurnBack sample = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            index, live, p.ut, all, set, new LoopTurnBackBodiesCache());
                        Assert.Equal(p.bodyName == "Kerbin", ParsekKSC.TryInterpolateKscPlaybackPose(rec, ref cachedIndex, ref cachedKey, p.ut,
                            (string n, double lat, double lon, double alt, out Vector3d at, out Quaternion rot) =>
                            {
                                rot = Quaternion.identity;
                                at = stock[n].GetWorldSurfacePosition(lat, lon, alt);
                                return true;
                            },
                            (Recording r, TrackSection s, int si, double ut, out ParsekKSC.KscAnchorFrame a) =>
                            {
                                a = default(ParsekKSC.KscAnchorFrame);
                                return false;
                            },
                            out ParsekKSC.KscPoseResolution pose,
                            (string n, out Vector3d at, out double mu) =>
                            {
                                at = stock[n].position;
                                mu = stock[n].gravParameter;
                                return true;
                            },
                            (string n, BodyFixedTurn s, out GhostPlaybackLogic.TailPlanetTurn t) => Lookup(stock, n, s, out t),
                            replayOffsetSeconds: live - p.ut, loopTurnBack: sample));
                        if (p.bodyName == "Kerbin")
                            Near("Space Center", pose.WorldPos);

                        // The map and Tracking Station marker.
                        int markerIndex = -1;
                        Assert.True(ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(resolver, u.Committed, index, p.ut,
                            live, set, new LoopTurnBackBodiesCache(), ref markerIndex, out GhostMapPlacementResolver.GhostMapPlacement placement, GhostPlaybackLogic.PrimaryCopyCycle),
                            "refused: " + placement.Refusal);
                        // A coast of seconds between two orbits is drawn on the aimed orbit, which its own samples
                        // miss by a metre or two; every other place is the sample's.
                        if (placement.Source == GhostMapPlacementResolver.PlacementSource.AimedOrbit)
                            Assert.InRange((placement.WorldPos - want).magnitude, 0.0, 5.0);
                        else
                            Near("map marker", placement.WorldPos);

                        // A pose built from recorded samples (a station or ship another one is drawn beside).
                        object[] args =
                        {
                            draw, new AnchorPose(Vector3d.zero, Quaternion.identity, 0, rec.RecordingId, rec.RecordingId, p.bodyName),
                            rec.RecordingId, body.GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude), Quaternion.identity,
                        };
                        AccessTools.Method(typeof(ParsekFlightGhostPositioner), "TurnRecordedAnchorPoseBack").Invoke(positioner, args);
                        Near("anchor pose", (Vector3d)args[3]);

                        // Where the recorded place itself is now: what a reader that took no tilt would show.
                        BodyFixedTurn seconds = turn.Seconds;
                        if (!overItsGround)
                            leastUntilted = Math.Min(leastUntilted,
                                (seconds.WorldPosition(body, p.latitude, p.longitude, p.altitude) - want).magnitude);
                    }
            }
            foreach (string key in worst.Keys.OrderBy(x => x, StringComparer.Ordinal))
                output.WriteLine(fixture + " " + key + ": " + worst[key].ToString("F4", IC) + " m");
            Assert.True(leastUntilted > 1000.0, leastUntilted.ToString("R", IC)); // or the turn is no question here
            Assert.True(seen["Minmus"] > 10 && seen["Kerbin"] > 10, seen["Minmus"] + " " + seen["Kerbin"]);
        }

        // The recorded ship points along the turned path: the attitude turns by the same rotation.
        // catches: a ship that flies its turned burn with its nose where it was recorded.
        [Theory]
        [InlineData(0.0)]
        [InlineData(137.0)]
        public void TheShipsAttitude_TurnsWithThePath(double zupAngleDeg)
        {
            Load(Parked, zupAngleDeg);
            int read = 0;
            foreach ((int index, TrackSection section, int i) in Burns().Where((_, n) => n % 9 == 0))
            {
                TrajectoryPoint p = section.frames[i];
                CelestialBody body = stock[p.bodyName];
                double live = Live(2, p.ut), theta = unit.MoonLaunch.WindowAt(2).TurnDegrees;
                BodyFixedTurn turn = GhostPlaybackLogic.BeginLoopTurnBackPlacement(StateFor(index, 2, live, p.ut), p.ut)
                    .BodyFixedShiftFor(p.bodyName);
                Quaternion recorded = TrajectoryMath.SanitizeQuaternion(p.rotation), drawn = turn.TurnAttitude(recorded, body);
                foreach (Vector3 axis in new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) })
                {
                    // Body-local (north on y) to space (pole on z), as the ground stands at each time.
                    Vector3d InSpace(Quaternion q, double ut)
                        => About(Pole, GroundAngle(body, ut) - zup, ((Vector3d)TrajectoryMath.PureRotateVector(q, axis)).xzy);
                    Vector3d want = About(MoonOrbitNormal(), theta, InSpace(recorded, p.ut));
                    Assert.InRange((InSpace(drawn, live) - want).magnitude, 0.0, 1e-4);
                }
                read++;
            }
            Assert.True(read > 10, read.ToString(IC));
        }

        // The map line of a burn: drawn whole with the ground as it is under the head, or, in space, each
        // sample at its own time, and fitted to the turned orbits from turned places.
        // catches: a line that runs beside its marker, and an anchored line bent back to the recorded one.
        [Theory]
        [InlineData(Straight, 0.0)]
        [InlineData(Parked, 137.0)]
        [InlineData(Ground, 137.0)]
        public void TheMapLineOfABurn_LiesUnderItsMarker(string fixture, double zupAngleDeg)
        {
            Load(fixture, zupAngleDeg);
            int read = 0;
            foreach (int index in unit.MemberIndices)
            {
                Recording rec = u.Committed[index];
                foreach (GhostTrajectoryPolylineRenderer.LegPolyline leg in GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec)
                    .Where(l => (l.bodyName == "Minmus" || l.bodyName == "Kerbin") && l.endUT < u.Plan.RecordedSoiExitUT
                        && l.recordedUTs != null && !Cut(l.startUT)))
                {
                    CelestialBody body = stock[leg.bodyName];
                    double headUT = leg.recordedUTs[leg.PointCount / 2], live = Live(1, headUT);
                    double theta = unit.MoonLaunch.WindowAt(1).TurnDegrees;
                    StandAt(live);
                    LoopTurnBack turnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                        index, live, headUT, all, set, new LoopTurnBackBodiesCache());
                    BodyFixedTurn turn = GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, leg.bodyName);
                    Assert.Equal(fixture != Ground || leg.bodyName != "Minmus", turn.Tilts);
                    // Round Minmus from its ground the turned orbits differ by a turn about the pole.
                    double poleTurn = 0.0;
                    if (!turn.Tilts)
                    {
                        OrbitSegment? before = rec.OrbitSegments.Where(s => s.bodyName == "Minmus" && s.endUT <= leg.startUT + 1.0)
                            .OrderByDescending(s => s.endUT).Cast<OrbitSegment?>().FirstOrDefault();
                        poleTurn = before == null ? theta : GhostTrajectoryPolylineRenderer.AnchorPoleTurnDegrees(rec,
                            ReaimSegmentAssembler.TurnLaunchConic(before.Value, theta, unit.ReaimPlan.Value.MoonTurnAxis));
                        Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(poleTurn - theta), 6);
                    }
                    for (int i = 0; i < leg.PointCount; i++)
                    {
                        double ownUT = leg.recordedUTs[i];
                        Vector3d onTheGround = Turned(body, leg.lats[i], leg.lons[i], leg.alts[i], headUT, theta);
                        Vector3d inSpace = Turned(body, leg.lats[i], leg.lons[i], leg.alts[i], ownUT, theta);
                        Assert.InRange((GhostTrajectoryPolylineRenderer.LegDrawPosition(leg, i, turn, turnBack, 0.0, body)
                            - onTheGround).magnitude, 0.0, 1.0);
                        Assert.InRange((GhostTrajectoryPolylineRenderer.LegDrawPosition(leg, i, turn, turnBack, ownUT - headUT, body)
                            - inSpace).magnitude, 0.0, 1.0);
                        GhostTrajectoryPolylineRenderer.LegAnchorPlace(leg, i, ownUT, turnBack, poleTurn, out double lat, out double lon);
                        Vector3d anchor = body.GetWorldSurfacePosition(lat, lon + GroundAngle(body, ownUT) - GroundAngle(body, live), leg.alts[i]);
                        Assert.InRange((anchor - inSpace).magnitude, 0.0, 1.0);
                        read++;
                    }
                }
            }
            Assert.True(read > 10, read.ToString(IC));
        }

        // An orbit stored inside a section and drawn as recorded takes the same turn, whatever time it is
        // drawn at; one the window already handed out turned takes none.
        // catches: a coast between two burns left on its recorded plane, or turned twice.
        [Theory]
        [InlineData("Minmus", 0.0)]
        [InlineData("Kerbin", 137.0)]
        public void AStoredOrbit_TakesTheTurnOnce(string bodyName, double zupAngleDeg)
        {
            Load(Straight, zupAngleDeg);
            Recording rec = u.Committed[u.TransferMemberIndex];
            CelestialBody body = stock[bodyName];
            OrbitSegment seg = rec.OrbitSegments.First(s => s.bodyName == bodyName && s.startUT < u.Plan.RecordedSoiExitUT);
            double ut = seg.endUT - 1.0, live = Live(3, ut), theta = unit.MoonLaunch.WindowAt(3).TurnDegrees;
            StandAt(live);
            LoopTurnBack turnBack = GhostPlaybackLogic.BeginLoopTurnBackPlacement(StateFor(u.TransferMemberIndex, 3, live, ut), ut);
            Vector3d Of(OrbitSegment s) => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut).xzy;
            Assert.True(GhostPlaybackLogic.TryResolveTailPlanetTurn(body,
                ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, bodyName), out GhostPlaybackLogic.TailPlanetTurn turn));
            Vector3d want = Of(ReaimSegmentAssembler.TurnLaunchConic(seg, theta, unit.ReaimPlan.Value.MoonTurnAxis));
            Assert.InRange((want - About(MoonOrbitNormal(), theta, Of(seg).xzy).xzy).magnitude, 0.0, 0.1);
            Assert.InRange((turn.Apply(body.position, Of(seg)) - want).magnitude, 0.0, 0.1);
            turnBack.TurnedConicBodies = bodyName;
            Assert.True(ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, bodyName).IsNone);
        }

        // A coasting pair is drawn on an arc that reads the body's own spin about its pole: the tilt moves
        // the arc whole. catches: an arc bent by a spin it does not have, metres off in LateUpdate only.
        [Fact]
        public void ACoastArc_TurnsWhole()
        {
            Load(Straight, 0.0);
            (int index, TrackSection section, int i) = Burns().First();
            TrajectoryPoint p = section.frames[i], q = section.frames[i + 1];
            CelestialBody body = stock[p.bodyName];
            double live = Live(1, p.ut);
            StandAt(live);
            BodyFixedTurn turn = GhostPlaybackLogic.BeginLoopTurnBackPlacement(StateFor(index, 1, live, p.ut), p.ut)
                .BodyFixedShiftFor(p.bodyName);
            ParsekFlightPlaybackLane.GhostPosEntry Pair(BodyFixedTurn by)
            {
                ParsekFlightPlaybackLane.GhostPosEntry e = ParsekFlightGhostPositioner.BuildPointPairEntry(
                    body, p, p.altitude, by, body, q, q.altitude, by, 0.5f, out _, out _);
                e.coastArc = true;
                return e;
            }
            Vector3d plain = ParsekFlightGhostPositioner.ResolvePointPairPosition(Pair(default(BodyFixedTurn)));
            Assert.True(GhostPlaybackLogic.TryResolveTailPlanetTurn(body, turn, out GhostPlaybackLogic.TailPlanetTurn whole));
            Assert.InRange((ParsekFlightGhostPositioner.ResolvePointPairPosition(Pair(turn))
                - whole.Apply(body.position, plain)).magnitude, 0.0, 1e-3);
        }

        // catches: a new reader that shifts a longitude by itself and drops the tilt.
        [Fact]
        public void OnlyTheTurnItself_ShiftsALongitude()
        {
            string[] own = { "TrajectoryMath.FrameTransform.cs", "BodyFixedTurn.cs", "GhostPlaybackLogic.TailPosition.cs", "GhostPlaybackLogic.MapTailTurn.cs" };
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            foreach (string file in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories)
                .Where(f => !f.Contains("InGameTests") && !f.Contains(System.IO.Path.DirectorySeparatorChar + "obj" + System.IO.Path.DirectorySeparatorChar)
                    && !own.Contains(System.IO.Path.GetFileName(f))))
            {
                string code = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(file));
                Assert.False(code.Contains("ShiftLongitudeDegrees(") || code.Contains("ShiftSurfaceRelativeRotation("), file);
            }
        }
    }
}
