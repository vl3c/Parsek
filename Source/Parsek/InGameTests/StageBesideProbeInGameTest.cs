using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todos PROBE-JUMPS-300M-FROM-ITS-STAGE and STAGE-COASTS-ON-ITS-ORBIT-FROM-BEFORE-THE-PROBE-LEFT:
    /// a made-up stage lets a probe go and its recording ends seconds later, so its ghost goes over from recorded points
    /// to the orbit it ends on while the probe's goes on in points. The stage's stored orbit lies about 300 m aside of its
    /// points, as in the mission that showed it. Two stages: one whose stored orbit still is the one it flies, and one the
    /// probe pushed 0.12 m/s faster after that orbit was stored. Both must stay where they were flown, right after the end
    /// and where the next recording finds them.
    /// </summary>
    public class StageBesideProbeInGameTest
    {
        private const double AsideMeters = 300.0, PushMetersPerSecond = 0.12, ProbeMetersPerSecond = 1.0;
        private const double SplitBeforeEnd = 10.0, StoredBeforeEnd = 40.0, SampleStep = 0.2, CoastSeconds = 6.0;
        private const double GhostLimitMeters = 2.0, RootLimitMeters = 1.0;
        private const float BuildSeconds = 8f;
        private static readonly double[] Pushes = { 0.0, PushMetersPerSecond };

        // One made-up flight: what is really flown before and after the split, and the orbit stored before it.
        private struct Flight
        {
            internal CelestialBody Body;
            internal BodyRotation Rotation;
            internal TwoBodyOrbit Before, After, ProbeOrbit;
            internal OrbitSegment Stored;
            internal double SplitUT, EndUT;
            internal Recording Stage, Probe;

            internal TwoBodyOrbit StageAt(double ut) => ut < SplitUT ? Before : After;
            internal TwoBodyOrbit ProbeAt(double ut) => ut < SplitUT ? Before : ProbeOrbit;
        }

        [InGameTest(Category = "StageBesideProbe", Scene = GameScenes.FLIGHT,
            Description = "A stage's ghost stays beside the probe it let go when its recording ends and its orbit takes over")]
        public IEnumerator StageGhost_StaysBesideItsProbe_WhenItsRecordingEnds()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            string part = PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;
            // The clock runs: a recorded place turns with the body and an orbit does not, so both are read now.
            double endUT = Planetarium.GetUniversalTime() + BuildSeconds + 4.0;
            var flights = new Flight[Pushes.Length];
            for (int i = 0; i < flights.Length; i++)
                flights[i] = Overhead(active, endUT, Pushes[i], part, i);
            var stages = new IPlaybackTrajectory[] { flights[0].Stage, flights[1].Stage };
            var probes = new IPlaybackTrajectory[] { flights[0].Probe, flights[1].Probe };
            var stageEngine = new GhostPlaybackEngine(flight.Positioner);
            var probeEngine = new GhostPlaybackEngine(flight.Positioner);
            var ghosts = new HashSet<GameObject>();
            try
            {
                float started = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - started < BuildSeconds
                    && !(IsShown(stageEngine, 0) && IsShown(stageEngine, 1) && IsShown(probeEngine, 0) && IsShown(probeEngine, 1)))
                {
                    Frame(stageEngine, stages, Planetarium.GetUniversalTime());
                    Frame(probeEngine, probes, Planetarium.GetUniversalTime());
                    yield return null;
                }
                for (int i = 0; i < flights.Length; i++)
                    InGameAssert.IsTrue(IsShown(stageEngine, i) && IsShown(probeEngine, i), "ghosts of case " + i + " were never drawn");
                var stageStates = new GhostPlaybackState[flights.Length];
                for (int i = 0; i < flights.Length; i++)
                {
                    stageStates[i] = stageEngine.ghostStates[i];
                    ghosts.Add(stageStates[i].ghost);
                    ghosts.Add(probeEngine.ghostStates[i].ghost);
                }

                var segments = new OrbitSegment[flights.Length];
                var encode = new bool[flights.Length];
                var sources = new string[flights.Length];
                var points = new int[flights.Length];
                var coasting = new int[flights.Length];
                var worstPoints = new double[flights.Length];
                var worstCoast = new double[flights.Length];
                var worstApart = new double[flights.Length];
                var stored = new double[flights.Length];
                double ut = Planetarium.GetUniversalTime();
                InGameAssert.IsTrue(ut < endUT - 1.0, "building the ghosts took too long");
                while (ut < endUT + CoastSeconds)
                {
                    if (ut <= endUT)
                        Frame(stageEngine, stages, ut);
                    Frame(probeEngine, probes, ut);
                    for (int i = 0; i < flights.Length && ut > endUT; i++)
                    {
                        if (sources[i] == null)
                            InGameAssert.IsTrue(ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(flights[i].Stage, ut,
                                out segments[i], out encode[i], out sources[i]), "no end orbit: " + sources[i]);
                        InGameAssert.IsTrue(flight.Positioner.TryPositionContinuationCoast(stageStates[i].ghost, ref segments[i],
                            encode[i], ut, CoastKey(i), flights[i].Stage.RecordingId, stageStates[i], flights[i].Stage),
                            "the coasting ghost could not be placed");
                        encode[i] = false;
                    }
                    // What the frame shows: the late update places every ghost once more.
                    yield return new WaitForEndOfFrame();
                    for (int i = 0; i < flights.Length; i++)
                    {
                        Flight f = flights[i];
                        Vector3d stageAt = World(f, f.StageAt(ut), ut), probeAt = World(f, f.ProbeAt(ut), ut);
                        Vector3d stageGhost = stageStates[i].ghost.transform.position;
                        Vector3d probeGhost = probeEngine.ghostStates[i].ghost.transform.position;
                        double off = (stageGhost - stageAt).magnitude;
                        worstApart[i] = Math.Max(worstApart[i], ((stageGhost - probeGhost) - (stageAt - probeAt)).magnitude);
                        if (ut <= endUT)
                        {
                            points[i]++;
                            worstPoints[i] = Math.Max(worstPoints[i], off);
                            continue;
                        }
                        coasting[i]++;
                        worstCoast[i] = Math.Max(worstCoast[i], off);
                        if (flight.Positioner.TryResolveOrbitPlace(f.Stored, CoastKey(10 + i), ut, out Vector3d asStored, null))
                            stored[i] = Math.Max(stored[i], (asStored - stageAt).magnitude);
                    }
                    yield return null;
                    ut = Planetarium.GetUniversalTime();
                }
                for (int i = 0; i < flights.Length; i++)
                    ParsekLog.Info("TestRunner", string.Format(ic,
                        "StageBesideProbe: body={0} push={1:F2} orbit={2} pointFrames={3} coastFrames={4} worstInPointsM={5:F2} worstCoastM={6:F2} worstApartErrorM={7:F2} storedOrbitOffM={8:F0}",
                        flights[i].Body.bodyName, Pushes[i], sources[i], points[i], coasting[i], worstPoints[i], worstCoast[i],
                        worstApart[i], stored[i]));
                for (int i = 0; i < flights.Length; i++)
                {
                    InGameAssert.IsTrue(points[i] >= 10 && coasting[i] >= 30, "too few frames: " + points[i] + " and " + coasting[i]);
                    InGameAssert.IsTrue(stored[i] > AsideMeters / 2.0, "the stored orbit is not aside: " + stored[i].ToString("F1", ic));
                    InGameAssert.IsLessThan(worstPoints[i], GhostLimitMeters, "the stage left its recorded points, case " + i);
                    InGameAssert.IsLessThan(worstCoast[i], GhostLimitMeters, "the stage jumped where its recording ends, case " + i);
                    InGameAssert.IsLessThan(worstApart[i], GhostLimitMeters, "the stage and its probe are not as far apart as flown, case " + i);
                }
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => ghosts.Contains(e.ghost));
                stageEngine.DestroyAllGhosts();
                stageEngine.Dispose();
                probeEngine.DestroyAllGhosts();
                probeEngine.Dispose();
            }
        }

        [InGameTest(Category = "StageBesideProbe", Scene = GameScenes.FLIGHT,
            Description = "A stage left on its orbit for days is where its next recording finds it, round the Sun and round a moon")]
        public IEnumerator StageAfterAPause_IsWhereItsNextRecordingBegins()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null || Planetarium.fetch == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            double endUT = Planetarium.GetUniversalTime();
            int key = 20;
            foreach (bool sun in new[] { true, false })
                foreach (double push in Pushes)
                {
                    Flight f = sun ? RoundTheSun(Planetarium.fetch.Sun, endUT, push) : Overhead(active, endUT, push, active.rootPart.partInfo.name, 0);
                    double pause = sun ? 286875.0 : 21600.0;
                    double nextUT = endUT + pause;
                    Recording next = Recorded("ingame-stage-next", f, nextUT, nextUT + 2.0, f.StageAt, null);
                    InGameAssert.IsTrue(ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(f.Stage, endUT + 0.1,
                        out OrbitSegment segment, out _, out string source), "no end orbit: " + source);
                    OrbitSegment flown = BallisticExtrapolator.CreateSegmentStoredFrame(f.After, f.Body.bodyName, endUT, nextUT);
                    double Off(OrbitSegment orbit, double ut, bool joined, int k)
                    {
                        bool placed = flight.Positioner.TryResolveOrbitPlace(orbit, CoastKey(k), ut, out Vector3d at,
                            joined ? f.Stage : null, joined ? next : null);
                        bool known = flight.Positioner.TryResolveOrbitPlace(flown, CoastKey(k + 1), ut, out Vector3d should, null);
                        InGameAssert.IsTrue(placed && known, "an orbit could not be placed round " + f.Body.bodyName);
                        return (at - should).magnitude;
                    }
                    double atEnd = Off(segment, endUT, true, key), atNext = Off(segment, nextUT, true, key);
                    double storedAtEnd = Off(f.Stored, endUT, false, key + 2), storedAtNext = Off(f.Stored, nextUT, false, key + 2);
                    key += 4;
                    ParsekLog.Info("TestRunner", string.Format(ic,
                        "StageAfterPause: body={0} push={1:F2} orbit={2} pauseS={3:F0} offAtEndM={4:F2} offAtNextM={5:F2} storedOffAtEndM={6:F0} storedOffAtNextM={7:F0}",
                        f.Body.bodyName, push, source, pause, atEnd, atNext, storedAtEnd, storedAtNext));
                    InGameAssert.IsTrue(storedAtEnd > AsideMeters / 2.0, "the stored orbit is not aside");
                    if (push > 0.0)
                        InGameAssert.IsTrue(storedAtNext > 2000.0, "the push did not move the stage: " + storedAtNext.ToString("F0", ic));
                    InGameAssert.IsLessThan(atEnd, GhostLimitMeters, "the stage jumps where its recording ends");
                    // Near a moon nothing is joined to the next recording: what is left is the rounding of the last frames.
                    InGameAssert.IsLessThan(atNext, sun ? GhostLimitMeters : 100.0, "the stage is not where its next recording begins");
                    yield return null;
                }
        }

        /// <summary>
        /// Todo REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT: a ship 11 m long below its root part flies in recorded points, on
        /// a recorded orbit near the body and in points again. The points are its root part's places and the orbit is its
        /// centre of mass's, as KSP hands them out. The ghost must be at the root part in the points before the coast, and
        /// its centre of mass where the ship's was all the way, however the ghost is turned (todo HULL-ASIDE-IN-MID-COAST).
        /// </summary>
        [InGameTest(Category = "StageBesideProbe", Scene = GameScenes.FLIGHT,
            Description = "A ghost turns about its ship's centre of mass, which does not leave the path where recorded points and a recorded orbit meet")]
        public IEnumerator ShipOnACoastNearABody_TurnsAboutItsCentreOfMass()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            string part = PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;
            double coastUT = Planetarium.GetUniversalTime() + BuildSeconds + 4.0, backUT = coastUT + 4.0, endUT = backUT + 4.0;
            Flight f = Overhead(active, coastUT, 0.0, part, 0);
            OrbitSegment orbit = BallisticExtrapolator.CreateSegmentStoredFrame(f.Before, f.Body.bodyName, coastUT, backUT);
            var root = new Vector3d(0.4, 11.2, 0.1);
            Recording ship = Recorded("ingame-coasting-ship", f, coastUT - StoredBeforeEnd, coastUT, ut => f.Before, part, root);
            ship.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic,
                source = TrackSectionSource.Checkpoint, startUT = coastUT, endUT = backUT,
                checkpoints = new List<OrbitSegment> { orbit }, frames = new List<TrajectoryPoint>(),
            });
            ship.OrbitSegments.Add(orbit);
            Recording after = Recorded("ingame-coasting-ship", f, backUT, endUT, ut => f.Before, null, root);
            ship.TrackSections.AddRange(after.TrackSections);
            ship.Points.AddRange(after.Points);
            ship.ExplicitEndUT = endUT;
            var rows = new IPlaybackTrajectory[] { ship };
            var engine = new GhostPlaybackEngine(flight.Positioner);
            GameObject ghost = null;
            try
            {
                double worstRoot = 0.0, worstPoints = 0.0, worstCoast = 0.0, stored = 0.0;
                float turned = 0f;
                int points = 0, coasting = 0;
                for (double ut = Planetarium.GetUniversalTime(); ut < endUT - 0.2; ut = Planetarium.GetUniversalTime())
                {
                    Frame(engine, rows, ut);
                    yield return new WaitForEndOfFrame();
                    if (IsShown(engine, 0))
                    {
                        ghost = engine.ghostStates[0].ghost;
                        // The samples are turned as the ground is, so this is the way from the root part in its own axes.
                        Quaternion ground = f.Body.bodyTransform.rotation;
                        Vector3 centre = Quaternion.Inverse(ground)
                            * (Vector3)(World(f, f.Before, coastUT) - World(f, f.Before, coastUT, root));
                        double off = ((Vector3d)ghost.transform.TransformPoint(centre) - World(f, f.Before, ut)).magnitude;
                        bool coast = ut > coastUT && ut < backUT;
                        if (ut < coastUT)
                            worstRoot = Math.Max(worstRoot, ((Vector3d)ghost.transform.position - World(f, f.Before, ut, root)).magnitude);
                        if (coast)
                            turned = Math.Max(turned, Quaternion.Angle(ground, ghost.transform.rotation));
                        points += coast ? 0 : 1;
                        coasting += coast ? 1 : 0;
                        worstPoints = Math.Max(worstPoints, coast ? 0.0 : off);
                        worstCoast = Math.Max(worstCoast, coast ? off : 0.0);
                        stored = Math.Max(stored, (World(f, f.Before, ut) - World(f, f.Before, ut, root)).magnitude);
                    }
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "CoastAboutItsCentre: body={0} pointFrames={1} coastFrames={2} rootInPointsM={3:F2} centreInPointsM={4:F2} centreInCoastM={5:F2} turnedDeg={6:F0} centreOfMassOffM={7:F1}",
                    f.Body.bodyName, points, coasting, worstRoot, worstPoints, worstCoast, turned, stored));
                InGameAssert.IsTrue(points >= 20 && coasting >= 20, "too few frames: " + points + " and " + coasting);
                InGameAssert.IsLessThan(worstRoot, RootLimitMeters, "the ghost left its recorded points");
                InGameAssert.IsLessThan(worstPoints, RootLimitMeters, "the ghost turned back beside its path after the coast");
                InGameAssert.IsLessThan(worstCoast, RootLimitMeters, "the ghost's centre of mass left the recorded orbit");
                InGameAssert.IsTrue(turned > 10f, "the ghost was never turned, so the cell proves nothing: " + turned.ToString("F1", ic));
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        private static long CoastKey(int k) => -(1L << 40) - k;

        private static bool IsShown(GhostPlaybackEngine engine, int i)
            => engine.ghostStates.TryGetValue(i, out GhostPlaybackState s) && s?.ghost != null && s.ghost.activeInHierarchy;

        private static void Frame(GhostPlaybackEngine engine, IPlaybackTrajectory[] rows, double ut)
        {
            var flags = new TrajectoryPlaybackFlags[rows.Length];
            for (int i = 0; i < rows.Length; i++)
                flags[i] = new TrajectoryPlaybackFlags
                {
                    recordingId = rows[i].RecordingId, chainEndUT = rows[i].EndUT, vesselPersistentId = 999011 + (uint)i,
                };
            engine.UpdatePlayback(rows, flags, new FrameContext
            {
                currentUT = ut, warpRate = 1f, warpRateIndex = 0,
                activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 120.0,
            });
        }

        // A low round orbit that passes 15 km over the active vessel at the split.
        private static Flight Overhead(Vessel active, double endUT, double push, string part, int index)
        {
            CelestialBody body = active.mainBody;
            BodyRotation rotation = OrbitSeedResolver.ReadBodyRotationCore(body);
            double splitUT = endUT - SplitBeforeEnd;
            Vector3d at;
            InGameAssert.IsTrue(UnrecordedCoastBridge.TryLiftPosition(
                new TrajectoryPoint
                {
                    ut = splitUT, bodyName = body.bodyName, latitude = active.latitude, longitude = active.longitude,
                    altitude = active.altitude + 15000.0,
                },
                rotation, (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, body.Radius), out at), "no place overhead");
            Vector3d east = Vector3d.Cross(new Vector3d(0.0, 0.0, 1.0), at).normalized;
            return Make(body, rotation, at, east * Math.Sqrt(body.gravParameter / at.magnitude), splitUT, endUT, push, part, index);
        }

        // Out past Dres on the way to Jool, as fast as the ship of the report.
        private static Flight RoundTheSun(CelestialBody sun, double endUT, double push)
            => Make(sun, OrbitSeedResolver.ReadBodyRotationCore(sun), new Vector3d(1.2e10, 6.6e9, 2.0e7),
                new Vector3d(-5200.0, 10700.0, 80.0), endUT - SplitBeforeEnd, endUT, push, "mk1pod.v2", 0);

        private static Flight Make(CelestialBody body, BodyRotation rotation, Vector3d at, Vector3d velocity,
            double splitUT, double endUT, double push, string part, int index)
        {
            var f = new Flight { Body = body, Rotation = rotation, SplitUT = splitUT, EndUT = endUT };
            Vector3d forward = velocity.normalized;
            Vector3d aside = Vector3d.Cross(at, velocity).normalized;
            InGameAssert.IsTrue(TwoBodyOrbit.TryCreate(at, velocity, body.gravParameter, splitUT, out f.Before)
                && TwoBodyOrbit.TryCreate(at, velocity + forward * push, body.gravParameter, splitUT, out f.After)
                && TwoBodyOrbit.TryCreate(at, velocity - aside * ProbeMetersPerSecond, body.gravParameter, splitUT, out f.ProbeOrbit),
                "a made-up orbit could not be built round " + body.bodyName);
            // The same orbit, its frame turned about the body's pole by the angle that is 300 m here.
            f.Stored = BallisticExtrapolator.CreateSegmentStoredFrame(f.Before, body.bodyName, endUT - 2000.0, endUT - StoredBeforeEnd);
            f.Stored.longitudeOfAscendingNode += AsideMeters / at.magnitude * (180.0 / Math.PI);
            f.Stage = Recorded("ingame-stage-" + index, f, endUT - StoredBeforeEnd, endUT, f.StageAt, part);
            OrbitSegment o = f.Stored;
            f.Stage.OrbitSegments.Add(o);
            f.Stage.TrackSections.Insert(0, new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic,
                startUT = o.startUT, endUT = o.endUT, checkpoints = new List<OrbitSegment> { o }, frames = new List<TrajectoryPoint>(),
            });
            f.Stage.ExplicitStartUT = o.startUT;
            f.Stage.TerminalStateValue = TerminalState.Orbiting;
            f.Stage.TerminalOrbitBody = o.bodyName;
            f.Stage.TerminalOrbitInclination = o.inclination;
            f.Stage.TerminalOrbitEccentricity = o.eccentricity;
            f.Stage.TerminalOrbitSemiMajorAxis = o.semiMajorAxis;
            f.Stage.TerminalOrbitLAN = o.longitudeOfAscendingNode;
            f.Stage.TerminalOrbitArgumentOfPeriapsis = o.argumentOfPeriapsis;
            f.Stage.TerminalOrbitMeanAnomalyAtEpoch = o.meanAnomalyAtEpoch;
            f.Stage.TerminalOrbitEpoch = o.epoch;
            f.Probe = Recorded("ingame-probe-" + index, f, endUT - StoredBeforeEnd, endUT + CoastSeconds + 5.0, f.ProbeAt, part);
            return f;
        }

        // A recording in space of a ship that flies these orbits, five samples a second. Its root part lies
        // rootOffset (radial, forward, normal) from the centre of mass that flies them.
        private static Recording Recorded(string id, Flight f, double startUT, double endUT, Func<double, TwoBodyOrbit> orbitAt, string part,
            Vector3d rootOffset = default(Vector3d))
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = 999011, PlaybackEnabled = true,
                ExplicitStartUT = startUT, ExplicitEndUT = endUT,
            };
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = startUT, endUT = endUT, frames = new List<TrajectoryPoint>(),
            };
            int count = (int)Math.Round((endUT - startUT) / SampleStep);
            for (int i = 0; i <= count; i++)
            {
                double ut = i == count ? endUT : startUT + i * SampleStep;
                orbitAt(ut).GetStateAtUT(ut, out Vector3d at, out Vector3d velocity);
                at += OrbitPointJoin.ToFrame(rootOffset, at, velocity);
                InGameAssert.IsTrue(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(at, f.Rotation, ut,
                    out double lat, out double lon, out double alt), "a sample could not be written");
                section.frames.Add(new TrajectoryPoint
                {
                    ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = f.Body.bodyName,
                    rotation = Quaternion.identity, velocity = (Vector3)velocity.xzy, recordedGroundClearance = double.NaN,
                });
            }
            rec.TrackSections.Add(section);
            rec.Points.AddRange(section.frames);
            if (part == null)
                return rec;
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("name", id);
            vessel.AddValue("persistentId", "999011");
            vessel.AddValue("root", "0");
            ConfigNode node = vessel.AddNode("PART");
            node.AddValue("name", part);
            node.AddValue("persistentId", "100000");
            node.AddValue("parent", "0");
            node.AddValue("position", "0,0,0");
            node.AddValue("rotation", "0,0,0,1");
            rec.GhostVisualSnapshot = vessel;
            return rec;
        }

        private static Vector3d World(Flight f, TwoBodyOrbit orbit, double ut, Vector3d rootOffset = default(Vector3d))
        {
            orbit.GetStateAtUT(ut, out Vector3d at, out Vector3d velocity);
            at += OrbitPointJoin.ToFrame(rootOffset, at, velocity);
            InGameAssert.IsTrue(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(at, f.Rotation, ut,
                out double lat, out double lon, out double alt), "a place could not be read");
            return f.Body.GetWorldSurfacePosition(lat, lon, alt);
        }
    }
}
