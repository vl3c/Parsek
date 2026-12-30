using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using MR = Parsek.MapRender;
using D = Parsek.Tests.StationLadderDirectCoastTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Where a route ship is drawn while it circles between the two parts of its departure burn
    /// (docs/dev/plans/plan-route-catch-up-hop.md section 4). The loop clock stands at 1607, in the
    /// middle of a recorded burn on physics points, from live 9435.5 for two laps, and the ship flies
    /// <see cref="LoopInsert.Orbit"/>. A schedule never sets the wait yet, so it is put in by hand.
    /// </summary>
    [Collection("Sequential")]
    public class CirclingOrbitDrawingTests : IDisposable
    {
        private const double P = 1607.0, Lap = 0.5 * 1925.67, Wait = 2.0 * Lap;
        private const double Mu = StationMeetingPointTests.KerbinMu, Radius = 600000.0, Day = 21549.425;
        private const double Mm = 1e-3, Instant = 1e-7;

        private readonly List<string> logLines = new List<string>();
        private readonly MissionRelaunchSchedule schedule;
        private readonly double begin, end;
        private readonly CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", Radius, Mu);

        private static readonly BodyRotation Spin = new BodyRotation
        {
            BodyName = "Kerbin", Radius = Radius, GravParameter = Mu, RotationPeriod = Day,
            InitialRotationDeg = 33.0, Rotates = true,
        };

        private static readonly OrbitSegment Circle = new OrbitSegment
        {
            startUT = P, endUT = P + Wait, bodyName = "Kerbin", eccentricity = 0.05, inclination = 4.0,
            semiMajorAxis = Math.Pow(Mu * Math.Pow(Lap / (2.0 * Math.PI), 2.0), 1.0 / 3.0),
            longitudeOfAscendingNode = 12.0, argumentOfPeriapsis = 40.0, meanAnomalyAtEpoch = 2.9, epoch = P,
        };

        private static readonly LoopInsert Insert = new LoopInsert
        {
            AtUT = P, Seconds = Wait, LapSeconds = Lap, Holds = true, Circling = true, Orbit = Circle,
        };

        public CirclingOrbitDrawingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            HomeWorld.HomeBodyNameOverrideForTesting = "Kerbin";
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => Day;
            GhostPlaybackLogic.CirclingBodyForTesting = name => name == "Kerbin"
                ? new UnrecordedCoastBridge.BridgeBody { Rotation = Spin } : (UnrecordedCoastBridge.BridgeBody?)null;
            GhostMapPresence.FindBodyByNameForTesting = name => name == "Kerbin" ? kerbin : null;

            schedule = Schedule(Insert);
            begin = D.Get(schedule, 0).LaunchUT + P - D.UndockUT;
            end = begin + Wait;
        }

        public void Dispose()
        {
            GhostMapPresence.FindBodyByNameForTesting = null;
            HomeWorld.HomeBodyNameOverrideForTesting = null;
            TrajectoryMath.FrameTransform.ResetForTesting();
            RecordingStore.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- rigs ----------------

        // A direct hop's launch with one extra lap of twice the circling period, so its clock waits as
        // long; only what the ship does meanwhile is put in.
        private static MissionRelaunchSchedule Schedule(LoopInsert insert)
        {
            MissionRelaunchSchedule s = D.Build(D.Pair(-53.0 / 360.0 * D.TB), D.Direct());
            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry timing));
            var inserts = (IList<LoopInsert>)timing.Inserts;
            Assert.Equal(insert.AtUT, Assert.Single(inserts).AtUT);
            Assert.Equal(insert.Seconds, inserts[0].Seconds, 6);
            inserts[0] = insert;
            return s;
        }

        private GhostPlaybackLogic.LoopUnit Unit(MissionRelaunchSchedule s = null, LoopStationApproachPlan plan = null)
            => new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1, 2 }, D.UndockUT, D.DockUT, D.SpanS, (s ?? schedule).FirstLaunchUT, D.SpanS,
                null, s ?? schedule, null, null, stationApproach: plan);

        private static GhostPlaybackLogic.LoopUnitSet Set(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 } });

        private double LoopUT(double liveUT) => GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
            liveUT, Unit().PhaseAnchorUT, D.UndockUT, D.SpanS, schedule, null, 0.0).LoopUT;

        // The planet as KSP has it at a live time: at the origin, turned about +y.
        private void SetLive(double liveUT)
        {
            double angle = TrajectoryMath.BoundaryFrame.RotationAngleDegAt(Spin, liveUT);
            double rad = angle * Math.PI / 180.0;
            kerbin.BodyFrame = new Planetarium.CelestialFrame
            {
                X = new Vector3d(Math.Cos(rad), Math.Sin(rad), 0.0),
                Y = new Vector3d(-Math.Sin(rad), Math.Cos(rad), 0.0),
                Z = new Vector3d(0.0, 0.0, 1.0),
            };
            groundTurn = TrajectoryMath.PureAngleAxis((float)-angle, Vector3.up);
        }

        private Quaternion groundTurn;

        private static Vector3d OrbitAt(double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                Circle, Mu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        // The burn: through the circling orbit's start along its velocity, 20 m/s2 on top of gravity.
        private static Vector3d Burn(double ut, Vector3d beside)
        {
            Vector3d r = OrbitAt(P), v = (OrbitAt(P + 0.01) - OrbitAt(P - 0.01)) / 0.02;
            double s = ut - P;
            Vector3d a = v.normalized * 20.0 - r * (Mu / (r.sqrMagnitude * r.magnitude));
            return r + beside + v * s + a * (0.5 * s * s);
        }

        private static TrajectoryPoint Point(double ut, Vector3d place)
        {
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                place, Spin, ut, out double lat, out double lon, out double alt));
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Kerbin",
                rotation = Quaternion.identity,
            };
        }

        /// <summary>A vessel on physics points through the burn, no sample at the held instant itself.</summary>
        private static Recording Flying(string id, Vector3d beside = default(Vector3d), bool relative = false, uint pid = 7u)
        {
            var rec = new Recording { RecordingId = id, VesselName = "V-" + id, VesselPersistentId = pid };
            for (double ut = P - 60.4; ut < P + 60.0; ut += 1.0)
                rec.Points.Add(Point(ut, Burn(ut, beside)));
            double from = rec.Points[0].ut, to = rec.Points[rec.Points.Count - 1].ut;
            rec.TrackSections.Add(new TrackSection
            {
                startUT = from, endUT = to, environment = SegmentEnvironment.ExoPropulsive,
                referenceFrame = relative ? ReferenceFrame.Relative : ReferenceFrame.Absolute,
                anchorRecordingId = relative ? "station-a" : null,
                bodyFixedFrames = relative ? new List<TrajectoryPoint>(rec.Points) : null,
                // Metres beside the anchor in a Relative section, never a place on the body.
                frames = relative
                    ? rec.Points.Select(p => new TrajectoryPoint
                        { ut = p.ut, latitude = 3.0, longitude = -8.0, altitude = 5.0, bodyName = "Kerbin", rotation = Quaternion.identity }).ToList()
                    : new List<TrajectoryPoint>(rec.Points),
            });
            return rec;
        }

        private static Recording OnOrbit(string id, OrbitSegment segment, uint pid)
        {
            var rec = new Recording { RecordingId = id, VesselName = "V-" + id, VesselPersistentId = pid };
            segment.startUT = P - 400.0;
            segment.endUT = P + 400.0;
            rec.OrbitSegments.Add(segment);
            rec.TrackSections.Add(new TrackSection
            {
                startUT = segment.startUT, endUT = segment.endUT, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                environment = SegmentEnvironment.ExoBallistic, checkpoints = new List<OrbitSegment> { segment },
            });
            return rec;
        }

        /// <summary>A member that starts on the pad, so the whole flight's samples turn with the ground
        /// by the seconds the launch added, not back to their place in space.</summary>
        private static Recording FromThePad(string id)
        {
            var rec = new Recording { RecordingId = id, VesselName = id, VesselPersistentId = 55u };
            var points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = D.UndockUT, bodyName = "Kerbin", rotation = Quaternion.identity },
                new TrajectoryPoint { ut = D.DockUT, bodyName = "Kerbin", rotation = Quaternion.identity },
            };
            rec.Points.AddRange(points);
            rec.TrackSections.Add(new TrackSection
            {
                startUT = D.UndockUT, endUT = D.DockUT, referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.Atmospheric, frames = points,
            });
            return rec;
        }

        private bool Circles(IPlaybackTrajectory traj, double liveUT, out LoopCircling circling, int index = 1,
            GhostPlaybackLogic.LoopUnitSet units = null)
            => GhostPlaybackLogic.TryGetCirclingOrbit(
                index, traj, liveUT, LoopUT(liveUT), units ?? Set(Unit()), out circling);

        // ---------------- who circles, and when ----------------

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheShipOnItsBurn_Circles_WhileTheClockStands(bool relative)
        {
            Recording ship = Flying("ship", relative: relative);
            foreach (double before in new[] { begin - 100.0, begin - 0.01, end + 0.01, end + 100.0 })
                Assert.False(Circles(ship, before, out _), "circles at " + before);
            Assert.True(Circles(ship, begin + 1.0, out LoopCircling first));
            Assert.Equal(1.0, first.LeadSeconds, 6);
            Assert.Equal(P, first.HoldUT);
            Assert.Equal(P + 1.0, first.OrbitUT, 6);
            Assert.True(Circles(ship, begin + 1.7 * Lap, out LoopCircling later));
            Assert.Equal(1.7 * Lap, later.LeadSeconds, 6);
            // Not at another recorded instant, not in another unit, not without a unit set.
            Assert.False(GhostPlaybackLogic.TryGetCirclingOrbit(1, ship, begin + 1.0, P + 5.0, Set(Unit()), out _));
            Assert.False(Circles(ship, begin + 1.0, out _, index: 9));
            Assert.False(GhostPlaybackLogic.TryGetCirclingOrbit(1, ship, begin + 1.0, P, null, out _));
        }

        [Fact]
        public void OnlyTheShipAndItsDebris_Circle()
        {
            double held = begin + 300.0;
            Assert.False(Circles(Flying("station-b", new Vector3d(0.0, 90000.0, 0.0)), held, out _));
            // A station member on its own recorded orbit goes on along it, as in every other wait.
            OrbitSegment other = D.Seg(0.0, 1.0, sma: 720000.0);
            Recording stationB = OnOrbit("station-b", other, 200u);
            Assert.False(Circles(stationB, held, out _));
            Assert.Equal(300.0, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(1, held, P, Set(Unit()), stationB), 5);
            // A ship recorded on rails at the held instant leaves that orbit for the circling one.
            Recording railed = OnOrbit("railed", Circle, 7u);
            Assert.True(Circles(railed, held, out _));
            Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(1, held, P, Set(Unit()), railed));

            // Recorded nowhere at the held instant, or on another body.
            Assert.False(Circles(new Recording { RecordingId = "empty" }, held, out _));
            Recording mun = Flying("mun");
            TrackSection section = mun.TrackSections[0];
            section.frames = section.frames.Select(p => { p.bodyName = "Mun"; return p; }).ToList();
            mun.TrackSections[0] = section;
            Assert.False(Circles(mun, held, out _));

            // Debris on the ship's clock rides wherever it is.
            Recording debris = Flying("debris", new Vector3d(500.0, 0.0, 0.0));
            debris.LoopSyncParentIdx = 1;
            Assert.True(Circles(debris, held, out _, index: 40));
        }

        // catches: a ship still beside the real station it left when it begins to circle, that steps 1.7 km over to its own orbit.
        [Fact]
        public void AShipThatBeginsBesideItsStation_MovesOverToItsOrbitDuringTheWait()
        {
            var aside = new Vector3d(300.0, -1600.0, 40.0);
            LoopInsert wait = Insert;
            Vector3d Carried(double lead, Vector3d starts, bool inSpace = false)
            {
                var turn = default(GhostPlaybackLogic.TailPlanetTurn);
                Assert.True(GhostPlaybackLogic.TryCreateCirclingCarry(new LoopCircling(wait, lead, startsAside: starts), Mu, turn, out LoopCirclingCarry carry, drawsTheRecording: inSpace));
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(wait.Orbit, Mu, wait.AtUT, out Vector3d held, out _));
                return carry.Place(Vector3d.zero, held);
            }
            double Off(double lead) => (Carried(lead, aside) - Carried(lead, Vector3d.zero)).magnitude;
            Assert.Equal(aside.magnitude, Off(0.0), 3);
            Assert.Equal(0.5 * aside.magnitude, Off(0.5 * wait.Seconds), 3);
            Assert.Equal(0.0, Off(wait.Seconds), 3);
            Assert.Equal(0.0, (Carried(0.0, aside, true) - Carried(0.0, Vector3d.zero, true)).magnitude, 3);
            for (double lead = 0.0; lead < wait.Seconds; lead += 1.0)
                Assert.InRange(Math.Abs(Off(lead + 1.0) - Off(lead)), 0.0, 2.0);
        }

        [Fact]
        public void AWaitThatDoesNotCircle_IsUntouched()
        {
            LoopInsert plain = Insert;
            plain.Circling = false;
            plain.Orbit = default(OrbitSegment);
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit(Schedule(plain)));
            Recording ship = Flying("ship");
            RecordingStore.AddCommittedInternal(FromThePad("a"));
            RecordingStore.AddCommittedInternal(ship);
            for (double t = begin - 50.0; t < end + 50.0; t += 97.0)
            {
                Assert.False(GhostPlaybackLogic.MayCircleNow(1, t, units));
                Assert.False(Circles(ship, t, out _, units: units));
                Assert.False(GhostPlaybackLogic.DrawsFromOwnSamples(1, ship, t, LoopUT(t), units));
                Assert.False(GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(Unit(Schedule(plain)), 0, t, LoopUT(t)));
                Assert.Same(ship.OrbitSegments, GhostMapPresence.ResolveEffectiveMapOrbitSegments(1, ship, t, units));
            }
            Assert.DoesNotContain(logLines, l => l.Contains("circling"));
        }

        // ---------------- no jump: every pure reader ----------------

        private List<IPlaybackTrajectory> Members(Recording ship, bool fromThePad)
            => new List<IPlaybackTrajectory>
            {
                fromThePad ? FromThePad("station-a") : OnOrbit("station-a", D.Seg(0.0, 1.0), 100u), ship,
            };

        private LoopTurnBack TurnBack(double liveUT, List<IPlaybackTrajectory> members, int index = 1,
            CoastLeadClock clock = CoastLeadClock.Map)
            => GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                index, liveUT, LoopUT(liveUT), members, Set(Unit()), new LoopTurnBackBodiesCache(), clock);

        private bool Turn(BodyFixedTurn shift, out GhostPlaybackLogic.TailPlanetTurn turn)
        {
            double lon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, shift.Seconds, kerbin);
            Vector3d Equator(double deg) => new Vector3d(
                Math.Cos(deg * Math.PI / 180.0), 0.0, Math.Sin(deg * Math.PI / 180.0)) * Radius;
            return GhostPlaybackLogic.TryBuildTailPlanetTurn(
                new Vector3d(0.0, Radius, 0.0), Equator(0.0), Equator(lon), out turn);
        }

        private ParsekKSC.KscPoseResolution KscPose(double liveUT, List<IPlaybackTrajectory> members, int index = 1)
        {
            SetLive(liveUT);
            int cached = 0, key = 0;
            Assert.True(ParsekKSC.TryInterpolateKscPlaybackPose(
                (Recording)members[index], ref cached, ref key, LoopUT(liveUT),
                (string body, double lat, double lon, double alt, out Vector3d pos, out Quaternion rot) =>
                {
                    pos = kerbin.GetWorldSurfacePosition(lat, lon, alt);
                    rot = groundTurn;
                    return true;
                },
                (Recording r, TrackSection s, int i, double ut, out ParsekKSC.KscAnchorFrame a) =>
                {
                    a = default(ParsekKSC.KscAnchorFrame);
                    return false;
                },
                out ParsekKSC.KscPoseResolution pose,
                (string name, out Vector3d pos, out double mu) =>
                {
                    pos = Vector3d.zero;
                    mu = Mu;
                    return true;
                },
                (string name, BodyFixedTurn shift, out GhostPlaybackLogic.TailPlanetTurn turn) => Turn(shift, out turn),
                loopTurnBack: TurnBack(liveUT, members, index, CoastLeadClock.Plain)),
                "no Space Center pose at " + liveUT);
            return pose;
        }

        private Vector3d MarkerPose(double liveUT, List<IPlaybackTrajectory> members, int index = 1)
        {
            SetLive(liveUT);
            var resolver = new GhostMapPlacementResolver("GhostMap", "Marker", "test-marker-", null, _ => kerbin,
                (CelestialBody b, double seconds, out GhostPlaybackLogic.TailPlanetTurn turn) => Turn(seconds, out turn));
            int cached = -1;
            LoopTurnBack turnBack = TurnBack(liveUT, members, index);
            Assert.True(resolver.TryResolve((Recording)members[index], index, LoopUT(liveUT),
                turnBack.KnobShiftSeconds, ref cached, out GhostMapPlacementResolver.GhostMapPlacement placement, turnBack),
                "no marker at " + liveUT + ": " + placement.Refusal);
            return placement.WorldPos;
        }

        // The orbit the map vessel runs on, at the time its icon reads it.
        private Vector3d MapOrbitPose(double liveUT, List<IPlaybackTrajectory> members)
        {
            Assert.True(GhostMapPresence.TryResolveCirclingSegments(
                1, liveUT, Set(Unit()), out List<OrbitSegment> segments, out _, out double sampleUT));
            OrbitSegment segment = segments[segments.Count - 1];
            double shift = GhostMapPresence.ResolveMapLoopEpochShift(
                1, members[1], GhostMapPresence.TrackingStationGhostSource.Segment, liveUT, sampleUT, Set(Unit()));
            Assert.InRange(liveUT - shift, segment.startUT, segment.endUT);
            Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(segment, Mu, liveUT - shift, out Vector3d pos, out _));
            return pos;
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void NoSceneJumps_AtEitherBurn(bool relative, bool fromThePad)
        {
            Recording ship = Flying("ship", relative: relative);
            List<IPlaybackTrajectory> members = Members(ship, fromThePad);
            foreach (IPlaybackTrajectory m in members)
                RecordingStore.AddCommittedInternal((Recording)m);
            var scenes = new Dictionary<string, Func<double, Vector3d>>
            {
                { "ksc", t => KscPose(t, members).WorldPos }, { "marker", t => MarkerPose(t, members) },
            };
            foreach (KeyValuePair<string, Func<double, Vector3d>> scene in scenes)
            {
                // Before the hold a Relative section is drawn beside its anchor, which this rig has none
                // of in the Space Center: there the walk starts with the clock's stop.
                double first = relative ? begin + Instant : begin - Instant;
                Vector3d stop = scene.Value(first), started = scene.Value(begin + 2.0 * Instant);
                Vector3d last = scene.Value(end - Instant), after = scene.Value(end + Instant);
                Assert.True((started - stop).magnitude < Mm, scene.Key + " jumps at the first burn: " + (started - stop).magnitude);
                Assert.True((after - last).magnitude < Mm, scene.Key + " jumps at the second burn: " + (after - last).magnitude);
                Assert.True((last - started).magnitude < Mm, scene.Key + " is not back after whole laps");

                // On the way round it is on the orbit, the recorded chord's own error apart.
                foreach (double lead in new[] { 60.0, 0.5 * Lap, 1.25 * Lap })
                {
                    Vector3d place = scene.Value(begin + lead);
                    Assert.InRange((place - MapOrbitPose(begin + lead, members)).magnitude, 0.0, 10.0);
                    Assert.True((place - started).magnitude > 50000.0, scene.Key + " does not move");
                }
                // It moves as fast as it flies, in space, whatever the ground does under it.
                Assert.InRange((scene.Value(begin + 101.0) - scene.Value(begin + 100.0)).magnitude, 1500.0, 3500.0);
            }
        }

        private static double Angle(Quaternion a, Quaternion b)
        {
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            return 2.0 * Math.Acos(Math.Min(1.0, dot)) * 180.0 / Math.PI;
        }

        [Fact]
        public void TheAttitude_IsHeldAgainstTheOrbit_AndIsTheRecordedOneAfterWholeLaps()
        {
            List<IPlaybackTrajectory> members = Members(Flying("ship"), false);
            Quaternion At(double t) => KscPose(t, members).WorldRot;
            Assert.True(Angle(At(begin - Instant), At(begin + Instant)) < 0.1);
            Assert.True(Angle(At(begin - Instant), At(end - Instant)) < 0.1);
            Assert.True(Angle(At(begin - Instant), At(end + Instant)) < 0.1);

            // The angle from the nose to the velocity stays the one of the burn.
            double Off(double t)
            {
                Vector3d v = KscPose(t + 0.01, members).WorldPos - KscPose(t - 0.01, members).WorldPos;
                Vector3 nose = TrajectoryMath.PureRotateVector(At(t), Vector3.up);
                Vector3 side = TrajectoryMath.PureRotateVector(At(t), Vector3.right);
                return Math.Round(Vector3d.Dot((Vector3d)nose, v.normalized), 3) * 10.0
                    + Math.Round(Vector3d.Dot((Vector3d)side, v.normalized), 3);
            }
            double atStart = Off(begin + 0.02);
            foreach (double lead in new[] { 200.0, 0.4 * Lap, 1.6 * Lap })
                Assert.Equal(atStart, Off(begin + lead), 1);
        }

        [Fact]
        public void Debris_KeepsItsPlaceBesideTheShip()
        {
            Recording debris = Flying("debris", new Vector3d(400.0, 300.0, 0.0));
            debris.LoopSyncParentIdx = 1;
            List<IPlaybackTrajectory> members = Members(Flying("ship"), false);
            members.Add(null);
            members.Add(debris);
            double Gap(double t) => (KscPose(t, members, 3).WorldPos - KscPose(t, members).WorldPos).magnitude;
            foreach (double lead in new[] { Instant, 100.0, 0.5 * Lap, 1.3 * Lap, Wait - Instant })
                Assert.Equal(500.0, Gap(begin + lead), 1);
        }

        // ---------------- the flight engine ----------------

        private sealed class InertPositioner : IGhostPositioner
        {
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = bracketAfterUT = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                worldPosition = default(Vector3);
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }

        private static GhostPlaybackState EngineStamp(
            GhostPlaybackEngine engine, GhostPlaybackLogic.LoopUnitSet units, IPlaybackTrajectory traj, double liveUT, int index = 1)
        {
            engine.SetLoopUnits(units);
            engine.DestroyGhostResourcesOverrideForTesting = s => { };
            while (engine.FrameSpawnCountForTesting < GhostPlayback.MaxSpawnsPerFrame)
                engine.IncrementFrameSpawnCountForTesting();
            var state = new GhostPlaybackState();
            engine.ghostStates[index] = state;
            GhostPlaybackState slot = state;
            bool active = false;
            try
            {
                engine.UpdateUnitMemberPlaybackForTesting(
                    index, traj, new TrajectoryPlaybackFlags { recordingId = traj.RecordingId, chainEndUT = traj.EndUT },
                    new FrameContext { currentUT = liveUT, warpRate = 1f, protectedIndex = -1, protectedLoopCycleIndex = -1 },
                    new List<IPlaybackTrajectory> { traj, traj, traj }, false, true, true,
                    ref slot, ref active);
            }
            catch (Exception ex) when (ex is MissingMethodException || ex is System.Security.SecurityException || ex is MethodAccessException)
            {
            }
            return state;
        }

        [UnityEntryFact]
        public void TheEngine_StampsTheShip_AndLogsBothBurnsOnce()
        {
            var engine = new GhostPlaybackEngine(new InertPositioner());
            Recording ship = Flying("ship");
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            Assert.Null(EngineStamp(engine, units, ship, begin - 20.0).circling);
            foreach (double lead in new[] { 50.0, 400.0, Lap + 80.0 })
            {
                GhostPlaybackState held = EngineStamp(engine, units, ship, begin + lead);
                Assert.Equal(lead, held.circling.LeadSeconds, 5);
                Assert.True(held.shadowSections);
                Assert.Equal(0.0, held.coastLeadSeconds);
            }
            GhostPlaybackState after = EngineStamp(engine, units, ship, end + 20.0);
            Assert.Null(after.circling);
            Assert.True(after.shadowSections);
            Assert.Single(logLines, l => l.Contains("circling starts: scene=flight rec=ship holdUT=1607.00"));
            Assert.Single(logLines, l => l.Contains("circling ends: scene=flight rec=ship"));
            Assert.Null(EngineStamp(engine, units, Flying("station-b", new Vector3d(0.0, 90000.0, 0.0)), begin + 50.0).circling);
        }

        [Fact]
        public void APlacement_CarriesTheStamp_AndANewStampDropsIt()
        {
            var state = new GhostPlaybackState { circling = new LoopCircling(Insert, 30.0), shadowSections = true };
            Assert.Same(state.circling, GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, P).Circling);
            LoopTurnBack read = GhostPlaybackLogic.StateLoopTurnBack(state);
            Assert.Same(state.circling, read.Circling);
            Assert.True(read.ShadowSections);
            GhostPlaybackLogic.StampLoopTurnBack(state, null, begin);
            Assert.Null(state.circling);
            Assert.False(state.shadowSections);
        }

        // ---------------- engines ----------------

        [Fact]
        public void TheEngines_AreOffWhileTheShipCircles_AndComeBackOnce()
        {
            var state = new GhostPlaybackState();
            ParsekKSC.ApplyKscFrameFx(state, false);
            Assert.False(state.visualFxSuppressed);
            state.circling = new LoopCircling(Insert, 30.0);
            ParsekKSC.ApplyKscFrameFx(state, false);
            Assert.True(state.visualFxSuppressed);
            state.circling = null;
            ParsekKSC.ApplyKscFrameFx(state, false);
            Assert.False(state.visualFxSuppressed);
            ParsekKSC.ApplyKscFrameFx(null, false);

            // The flight ghost takes the reduced tier's path: off while it circles, and that path's own
            // restore on the first frame after it.
            string body = SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", "GhostPlaybackEngine.InRangeRender.cs"));
            int suppress = body.IndexOf("suppressVisualFx |= state.circling != null;", StringComparison.Ordinal);
            Assert.InRange(suppress, 0, body.IndexOf("state.visualFxSuppressed = suppressVisualFx;", StringComparison.Ordinal));
        }

        [Fact]
        public void AHotNozzle_CoolsWhileTheShipCircles_AndIsHotAgainAfterIt()
        {
            var glow = new NozzleGlowInfo
            {
                approachRate = 0.01f, startUT = P - 100.0, startLevel = 1f, targetLevel = 1f, writtenLevel = float.NaN,
            };
            var state = new GhostPlaybackState { nozzleGlows = new List<NozzleGlowInfo> { glow } };
            float Level(LoopCircling circling)
            {
                state.circling = circling;
                GhostPlaybackLogic.UpdateNozzleGlows(state, P);
                return glow.writtenLevel;
            }
            Assert.InRange(Level(null), 0.99f, 1f);
            float early = Level(new LoopCircling(Insert, 5.0)), late = Level(new LoopCircling(Insert, 600.0));
            Assert.InRange(early, 0.01f, 0.999f);
            Assert.InRange(late, 0f, early);
            Assert.InRange(Level(null), 0.99f, 1f);
        }

        // ---------------- the start station ----------------

        [Fact]
        public void TheStartStationsPiece_IsHiddenFromTheFirstBurnOn()
        {
            Assert.True(schedule.TryGetLadderStartStation(out uint pid, out _, out _));
            Assert.Equal(100u, pid);
            GhostPlaybackLogic.CirclingMemberPidForTesting = i => i == 0 ? 100u : i == 2 ? 200u : 7u;
            GhostPlaybackLogic.LoopUnit unit = Unit();
            GhostPlaybackLogic.LoopUnitSet units = Set(unit);
            bool Hidden(int member, double t)
            {
                bool byRule = GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, member, t, LoopUT(t));
                GhostPlaybackLogic.ResolveTrackingStationSampleUT(member, D.UndockUT, D.DockUT, t, units, out bool hidden);
                Assert.Equal(byRule, hidden);
                Assert.Equal(byRule, GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    unit, member, t, LoopUT(t), null, out _));
                return byRule;
            }
            Assert.False(Hidden(0, begin - 1.0));
            foreach (double t in new[] { begin + 1.0, begin + Lap, end + 1.0, end + 400.0 })
            {
                Assert.True(Hidden(0, t), "drawn at " + t);
                Assert.False(Hidden(1, t));
                Assert.False(Hidden(2, t));
            }
            Assert.Contains(logLines, l => l.Contains("circling: member=#0 is start station pid=100"));
        }

        [Fact]
        public void SectionsBesideTheStartStation_AreTurnedLikeTheFlight_UntilTheApproach()
        {
            Recording ship = Flying("ship", relative: true);
            List<IPlaybackTrajectory> members = Members(ship, false);
            foreach (double t in new[] { begin + 5.0, end + 30.0 })
            {
                LoopTurnBack turnBack = TurnBack(t, members);
                Assert.True(turnBack.ShadowSections);
                Assert.Equal(turnBack.BodyFixedShiftFor("Kerbin").Seconds,
                    turnBack.AnchoredBodyFixedShiftFor("a-station-outside-the-loop", "Kerbin").Seconds);
            }
            Assert.False(TurnBack(begin - 5.0, members).ShadowSections);

            var plan = new LoopStationApproachPlan
            {
                Mode = StationApproachMode.TimingOnly, StationPid = 200u, CarrierIndex = 1,
                RampStartUT = 2100.0, MeetingUT = D.MeetingUT, DockUT = D.DockUT, SectionStartUT = 2300.0,
            };
            GhostPlaybackLogic.LoopUnit unit = Unit(plan: plan);
            Assert.True(GhostPlaybackLogic.HasCircledAwayFromStation(unit, end + 600.0, 2299.0));
            Assert.False(GhostPlaybackLogic.HasCircledAwayFromStation(unit, end + 600.0, 2300.0));
        }

        // Each leg answers for itself: the way there says nothing about sections beside Station B after
        // the dock, until the ship circles on its way on.
        [Fact]
        public void EachLeg_AsksItsOwnCircling()
        {
            LoopStationApproachPlan Plan(double sectionUT, double dockUT, LoopStationApproachPlan next = null) => new LoopStationApproachPlan
            {
                Mode = StationApproachMode.TimingOnly, StationPid = 200u, CarrierIndex = 1,
                RampStartUT = sectionUT - 100.0, MeetingUT = sectionUT, DockUT = dockUT, SectionStartUT = sectionUT, Next = next,
            };
            double dockB = P - 200.0;
            // The wait at P lies after the first dock: only the way on circles.
            GhostPlaybackLogic.LoopUnit unit = Unit(plan: Plan(dockB - 50.0, dockB, Plan(P + 800.0, P + 900.0)));
            Assert.False(GhostPlaybackLogic.HasCircledAwayFromStation(unit, begin - 10.0, P - 10.0));
            Assert.True(GhostPlaybackLogic.HasCircledAwayFromStation(unit, begin + 10.0, P));
            Assert.True(GhostPlaybackLogic.HasCircledAwayFromStation(unit, end + 700.0, P + 700.0));
            Assert.False(GhostPlaybackLogic.HasCircledAwayFromStation(unit, end + 850.0, P + 850.0));
            // The wait at P lies before the first dock: nothing of it on the way on.
            unit = Unit(plan: Plan(P + 50.0, P + 100.0, Plan(P + 800.0, P + 900.0)));
            Assert.True(GhostPlaybackLogic.HasCircledAwayFromStation(unit, end + 20.0, P + 20.0));
            Assert.False(GhostPlaybackLogic.HasCircledAwayFromStation(unit, end + 300.0, P + 300.0));
        }

        // ---------------- the map ----------------

        [Fact]
        public void TheMapsSegments_AreOneOtherList_FromTheFirstBurnToTheSecond()
        {
            Recording ship = Flying("ship");
            ship.OrbitSegments.Add(D.Seg(P - 500.0, P - 80.0));
            ship.OrbitSegments.Add(D.Seg(P + 80.0, P + 900.0, sma: 760000.0));
            RecordingStore.AddCommittedInternal(FromThePad("a"));
            RecordingStore.AddCommittedInternal(ship);
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            List<OrbitSegment> At(double t)
            {
                List<OrbitSegment> list = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    1, "ship", ship.OrbitSegments, t, units, out long window);
                Assert.Equal(-1L, window);
                return list;
            }
            Assert.Same(ship.OrbitSegments, At(begin - 1.0));
            List<OrbitSegment> held = At(begin + 1.0);
            Assert.NotSame(ship.OrbitSegments, held);
            foreach (double lead in new[] { 2.0, 0.5 * Lap, Wait - 0.01 })
                Assert.Same(held, At(begin + lead));
            Assert.Same(ship.OrbitSegments, At(end + 1.0));

            Assert.Equal(2, held.Count);
            Assert.Equal(ship.OrbitSegments[0].endUT, held[0].endUT);
            OrbitSegment circle = held[1];
            Assert.Equal(Circle.semiMajorAxis, circle.semiMajorAxis);
            Assert.InRange(P, circle.startUT, circle.endUT);
            Assert.True(circle.startUT < P);
            Assert.Equal(P + Wait, circle.endUT);
            Assert.True(circle.endUT - circle.startUT >= Lap, "a window of a lap or more draws the whole orbit");
            // The reader of a covering segment gets it for a recording that has none there.
            Assert.True(GhostMapPresence.TryResolveReaimedCoveringSegment(
                1, "ship", ship.OrbitSegments, begin + 5.0, P, units, default(OrbitSegment), out OrbitSegment covering));
            Assert.Equal(Circle.semiMajorAxis, covering.semiMajorAxis);

            // Another copy of the loop never gets it.
            Assert.Same(ship.OrbitSegments, GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                1, "ship", ship.OrbitSegments, begin + 5.0, units, out _, copyCycle: 3L));

            // The Director's chain key: nothing recorded changed, the digest does.
            ulong digest = GhostMapPresence.CirclingDigest(held);
            Assert.NotEqual(0UL, digest);
            Assert.NotEqual(digest, GhostMapPresence.CirclingDigest(new List<OrbitSegment> { D.Seg(0.0, 10.0) }));
            Assert.False(MR.ShadowRenderDriver.ChainSignatureKey.Of(ship, 0.0, 1.0, -1L, 0, digest)
                .Matches(MR.ShadowRenderDriver.ChainSignatureKey.Of(ship, 0.0, 1.0, -1L, 0)));
        }

        [Fact]
        public void TheDirectorsChain_IsAConicAtTheHeldInstant()
        {
            Recording ship = Flying("ship");
            RecordingStore.AddCommittedInternal(FromThePad("a"));
            RecordingStore.AddCommittedInternal(ship);
            List<OrbitSegment> held = GhostMapPresence.ResolveEffectiveMapOrbitSegments(1, ship, begin + 9.0, Set(Unit()));
            MR.RenderSegment AtHead(IReadOnlyList<OrbitSegment> segments)
            {
                MR.GhostRenderChain chain = MR.ChainAssembler.Build(
                    ship, 1, 0, ship.StartUT, ship.EndUT, false, null, segments);
                return chain.Segments.First(s => P >= s.StartUT && P <= s.EndUT);
            }
            Assert.Equal(MR.Treatment.TracedPath, AtHead(null).Treatment);
            Assert.Equal(MR.Treatment.StockConic, AtHead(held).Treatment);
        }

        [Fact]
        public void TheMapsShiftAndBounds_StandForTheWholeWait()
        {
            Recording ship = Flying("ship");
            RecordingStore.AddCommittedInternal(FromThePad("a"));
            RecordingStore.AddCommittedInternal(ship);
            GhostPlaybackLogic.LoopUnitSet units = Set(Unit());
            foreach (double lead in new[] { 1.0, 0.5 * Lap, 1.9 * Lap })
            {
                double t = begin + lead;
                double Shift(GhostMapPresence.TrackingStationGhostSource source)
                    => GhostMapPresence.ResolveMapLoopEpochShift(1, ship, source, t, LoopUT(t), units);
                double shift = Shift(GhostMapPresence.TrackingStationGhostSource.Segment);
                Assert.Equal(begin - P, shift, 5);
                Assert.Equal(t - P, Shift(GhostMapPresence.TrackingStationGhostSource.Placed), 5);
                OrbitSegment circle = GhostMapPresence.ResolveEffectiveMapOrbitSegments(1, ship, t, units).Last();
                double from = circle.startUT + shift, to = circle.endUT + shift;
                Assert.False(GhostPlaybackLogic.TryWidenCoastHoldBounds(1, circle, t, LoopUT(t), units, ref from, ref to, null));
                Assert.InRange(from, begin - 0.02, begin);
                Assert.Equal(end, to, 4);
            }
            // A station member's own coast over the held instant is still widened.
            OrbitSegment other = D.Seg(P - 100.0, P + 100.0);
            double a = other.startUT, b = other.endUT;
            Assert.True(GhostPlaybackLogic.TryWidenCoastHoldBounds(2, other, begin + 9.0, P, units, ref a, ref b, null));
            Assert.Equal(other.endUT + Wait, b, 6);
        }

        [Fact]
        public void ThePolylineDrawsNoLeg_UnderACirclingShip()
        {
            string body = SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs"));
            Assert.Contains("for (int li = 0; li < set.legs.Length && !circles; li++)", body);
        }

        // ---------------- the log ----------------

        [Fact]
        public void TheLines_AreInvariant_AndTheStartIsLoggedOnce()
        {
            System.Globalization.CultureInfo prev = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                var circling = new LoopCircling(Insert, Lap * 1.5);
                Assert.Equal("circling: scene=map rec=ship holdUT=1607.00 leadS=1444.25 lap=1.500 radius=700012",
                    LoopCircling.FormatDrawn("map", "ship", circling, 700012.3));
                var log = new LoopCirclingLog("map");
                log.Note("ship", null);
                for (int i = 0; i < 3; i++)
                    log.Note("ship", circling);
                log.Note("other", null);
                log.Note("ship", null);
                log.Note("ship", null);
                Assert.Equal(new[]
                {
                    "circling starts: scene=map rec=ship holdUT=1607.00 lap=962.84s for 1925.67s",
                    "circling ends: scene=map rec=ship",
                }, logLines.Where(l => l.Contains("circling ")).Select(l => l.Substring(l.IndexOf("circling", StringComparison.Ordinal))));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prev;
            }
        }
    }
}
