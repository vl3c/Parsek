using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// What Parsek's own step costs for each ghost as their number grows (todo MP-GHOST-STEP-GROWS, lane
    /// PP-174). Copies of the flown ship stand in a grid around it. The same 64 ghosts are stepped by one
    /// engine and by eight engines of 8: work that loops over an engine's ghosts for each ghost shows as a
    /// difference between the two (the scene's list of placed ghosts is shared, so a search of that one does
    /// not). Stepping 8 of them while the others stand beside shows what a scene with
    /// many ghosts costs a ghost by itself (colder memory, longer frames).
    /// </summary>
    public sealed class GhostStepCostInGameTests
    {
        private const string Tag = "GhostStepCost";
        private const string Category = "GhostStepCost";
        private const double GridMeters = 80.0;
        private const int GridSide = 9;
        private const int MaxBuildFrames = 9000;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Parsek's step per ghost with 8, 16, 32 and 64 copies of the flown ship beside it, in one engine and in eight, uncapped (lane PP-174)")]
        public IEnumerator StepPerGhostFrom8To64()
        {
            Rig rig = Rig.Require();
            int vSync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Ghost step rig: ship={0} parts={1} grid={2:F0}m screen={3}x{4} quality={5} timedFrames={6}",
                    rig.Ship.vesselName, rig.Ship.parts.Count, GridMeters, Screen.width, Screen.height,
                    QualitySettings.GetQualityLevel(), GhostStepCost.TimedFrames));
                foreach (int count in GhostStepCost.Counts)
                {
                    yield return rig.Build(engines: 1, each: count);
                    yield return rig.Time("one-engine", stepped: 1);
                }
                rig.Clear();
                yield return null;
                yield return rig.Build(engines: 8, each: 8);
                yield return rig.Time("eight-engines", stepped: 8);
                yield return rig.Time("eight-of-64", stepped: 1);
                rig.Keep(1);
                yield return null;
                yield return rig.Time("eight-again", stepped: 1);
            }
            finally
            {
                rig.Clear();
                QualitySettings.vSyncCount = vSync;
                Application.targetFrameRate = cap;
            }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A drawn ghost counts as shown once: also when the renderer that proved it goes off, and again only after all of it was gone; a ghost placed twice in a frame keeps one entry (lane PP-174)")]
        public IEnumerator ShownGhostIsCountedOnce()
        {
            Rig rig = Rig.Require();
            try
            {
                yield return rig.Build(engines: 1, each: 2);
                GhostPlaybackState state = rig.FirstState;
                Renderer proof = state.shownRenderer;
                InGameAssert.AreEqual(1, state.appearanceCount, "a ghost built and drawn has appeared once");
                InGameAssert.IsTrue(proof != null, "the ghost keeps the renderer that proved it is drawn");

                proof.enabled = false;
                rig.Step(1, out _, out _);
                yield return null;
                InGameAssert.IsTrue(state.hadVisibleRenderersLastFrame, "the rest of the ghost is still drawn");
                InGameAssert.IsTrue(state.shownRenderer != null && state.shownRenderer != proof,
                    "another renderer took over as the proof");
                InGameAssert.AreEqual(1, state.appearanceCount, "a part that goes dark is no new appearance");
                proof.enabled = true;

                GameObject parts = GhostVisualBuilder.GetGhostPartContainer(state.ghost.transform).gameObject;
                parts.SetActive(false);
                rig.Step(1, out _, out _);
                yield return null;
                InGameAssert.IsFalse(state.hadVisibleRenderersLastFrame, "nothing of the ghost is drawn");
                parts.SetActive(true);
                rig.Step(1, out _, out _);
                yield return null;
                InGameAssert.AreEqual(2, state.appearanceCount, "a ghost that comes back has appeared again");
                rig.PlaceTwice();
            }
            finally
            {
                rig.Clear();
            }
        }

        // Pushed one way, then harder the other way (each axis with both signs), then stopped and left to drift.
        private const float DustTurnSeconds = 4f, DustStopSeconds = 10f, DustEndSeconds = 12f;
        private const float DustTolerance = 0.1f;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Launch dust and spray pushed by Unity's own particle force move as stock's loop over every particle moves them, against copies that nothing pushes (lane PP-174)")]
        public IEnumerator DustPushedByUnityMovesAsByStocksLoop()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            if (ship == null || !ship.LandedOrSplashed) InGameAssert.Skip("needs a landed active vessel");
            var root = new GameObject("ParsekDustPushTest");
            try
            {
                Vector3 up = ship.upAxis;
                Vector3 at = ship.transform.position + up * 60f;
                // North is Unity's Y, east lies in X and Z: the push goes along all three.
                Vector3 north = Vector3.ProjectOnPlane(ship.mainBody.bodyTransform.up, up).normalized;
                Vector3 push = (Vector3.Cross(up, north) - north).normalized * 0.05f;
                root.transform.position = at;
                // Per surface: pushed by the force, by the loop, by nothing. The same random seed, so particle for particle.
                LaunchDustEmitter[][] sets = { new LaunchDustEmitter[3], new LaunchDustEmitter[3] };
                var ms = new double[2, 3];
                for (int w = 0; w < 2; w++)
                    for (int k = 0; k < 3; k++)
                    {
                        LaunchDustEmitter e = GhostVisualBuilder.TryBuildLaunchDust(root, "dust push test", w == 1);
                        InGameAssert.IsTrue(e != null && e.stockPrefab && e.cloud != null, "stock's surface effect was copied");
                        ParticleSystem.MainModule dust = e.dust.main, cloud = e.cloud.main;
                        if (k == 0)
                            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                                "Dust prefab: {0} dust=({1} life={2:F2}..{3:F2} max={4} space={5} limit={6} rate={7:F1} factor={8:F3}) cloud=({9} life={10:F2}..{11:F2} max={12} space={13} limit={14} rate={15:F1} factor={16:F3})",
                                e.source, dust.startLifetime.mode, dust.startLifetime.constantMin, dust.startLifetime.constantMax,
                                dust.maxParticles, dust.simulationSpace, e.dust.limitVelocityOverLifetime.enabled,
                                e.dust.emission.rateOverTime.constantMax, e.dustForceFactor,
                                cloud.startLifetime.mode, cloud.startLifetime.constantMin, cloud.startLifetime.constantMax,
                                cloud.maxParticles, cloud.simulationSpace, e.cloud.limitVelocityOverLifetime.enabled,
                                e.cloud.emission.rateOverTime.constantMax, e.cloudForceFactor));
                        InGameAssert.IsTrue(e.dustForceFactor > 0f && e.cloudForceFactor > 0f && e.buffer == null,
                            "Unity's force pushes stock's " + e.source);
                        foreach (ParticleSystem ps in new[] { e.dust, e.cloud })
                        {
                            ps.useAutoRandomSeed = false;
                            ps.randomSeed = 4711u;
                            ParticleSystem.MainModule main = ps.main;
                            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                            if (k == 0) continue;
                            ParticleSystem.ForceOverLifetimeModule force = ps.forceOverLifetime;
                            force.enabled = false;
                        }
                        if (k > 0)
                        {
                            e.dustForceFactor = e.cloudForceFactor = 0f;
                            if (k == 1) e.buffer = new ParticleSystem.Particle[Math.Max(dust.maxParticles, cloud.maxParticles) * 2];
                        }
                        sets[w][k] = e;
                    }

                float from = UnityEngine.Time.time;
                int frames = 0;
                while (UnityEngine.Time.time < from + DustEndSeconds)
                {
                    frames++;
                    float age = UnityEngine.Time.time - from;
                    Vector3 now = age < DustTurnSeconds ? push : push * -2f;
                    for (int w = 0; w < 2; w++)
                        for (int k = 0; k < 3; k++)
                        {
                            if (age >= DustStopSeconds)
                            {
                                GhostPlaybackEngine.StopLaunchDustEmitter(sets[w][k]);
                                continue;
                            }
                            long start = Stopwatch.GetTimestamp();
                            GhostPlaybackEngine.DriveLaunchDustEmitter(sets[w][k], 1f, at, up, now, true);
                            ms[w, k] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                        }
                    yield return null;
                }

                for (int w = 0; w < 2; w++)
                    for (int c = 0; c < 2; c++)
                    {
                        ParticleSystem Of(int k) => c == 0 ? sets[w][k].dust : sets[w][k].cloud;
                        int n = MeanMotion(Of(0), out Vector3 speed, out Vector3 place);
                        int nLoop = MeanMotion(Of(1), out Vector3 loopSpeed, out Vector3 loopPlace);
                        MeanMotion(Of(2), out Vector3 freeSpeed, out Vector3 freePlace);
                        float speedOff = (speed - loopSpeed).magnitude / Mathf.Max(1e-4f, (loopSpeed - freeSpeed).magnitude);
                        float placeOff = (place - loopPlace).magnitude / Mathf.Max(1e-4f, (loopPlace - freePlace).magnitude);
                        string what = sets[w][0].source + (c == 0 ? " dust" : " cloud");
                        ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                            "Dust push: {0} push={11:F3},{12:F3},{13:F3} frames={1} particles={2}/{3} pushedSpeed={4:F2} pushedMeters={5:F2} speedOff={6:F3} placeOff={7:F3} forceMs={8:F4} loopMs={9:F4} noneMs={10:F4}",
                            what, frames, n, nLoop, (loopSpeed - freeSpeed).magnitude, (loopPlace - freePlace).magnitude,
                            speedOff, placeOff, ms[w, 0], ms[w, 1], ms[w, 2], push.x, push.y, push.z));
                        InGameAssert.IsTrue(n > 0 && n == nLoop, what + ": both hold the same number of particles");
                        InGameAssert.IsTrue((loopPlace - freePlace).magnitude > 0.5f, what + ": the push moves the particles at all");
                        InGameAssert.IsTrue(speedOff < DustTolerance && placeOff < DustTolerance,
                            what + ": the force moves the particles as the loop does");
                    }
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
            }
        }

        private static int MeanMotion(ParticleSystem ps, out Vector3 speed, out Vector3 place)
        {
            var particles = new ParticleSystem.Particle[ps.main.maxParticles];
            int n = ps.GetParticles(particles);
            speed = place = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                speed += particles[i].velocity / n;
                place += particles[i].position / n;
            }
            return n;
        }

        /// <summary>Copies of the flown ship on engines of their own, placed by the scene's real positioner.</summary>
        private sealed class Rig
        {
            internal Vessel Ship;
            private ParsekFlight flight;
            private ConfigNode snapshot;
            private double startUT;
            private readonly List<GhostPlaybackEngine> engines = new List<GhostPlaybackEngine>();
            private readonly List<List<Recording>> flights = new List<List<Recording>>();
            private readonly List<Renderer> scan = new List<Renderer>();

            internal GhostPlaybackState FirstState => engines[0].ghostStates[0];

            /// <summary>Two passes over the ghosts in one frame leave one place entry for each.</summary>
            internal void PlaceTwice()
            {
                for (int round = 0; round < 2; round++)
                {
                    flight.ghostPosEntries.Clear();
                    for (int pass = 0; pass < 2; pass++)
                        foreach (GhostPlaybackState state in engines[0].ghostStates.Values)
                            flight.AddOrReplaceGhostPosEntry(new ParsekFlight.GhostPosEntry
                                { ghost = state.ghost, pointUT = pass });
                    InGameAssert.AreEqual(flights[0].Count, flight.ghostPosEntries.Count, "one entry for each ghost");
                    foreach (ParsekFlight.GhostPosEntry entry in flight.ghostPosEntries)
                        InGameAssert.AreEqual(1.0, entry.pointUT, "the later place wins");
                }
                flight.ghostPosEntries.Clear();
            }

            internal static Rig Require()
            {
                var rig = new Rig { flight = ParsekFlight.Instance, Ship = FlightGlobals.ActiveVessel };
                if (rig.flight == null || rig.Ship == null || !rig.Ship.LandedOrSplashed)
                    InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and a landed active vessel");
                rig.snapshot = FlightRecorder.TryBackupSnapshot(rig.Ship);
                if (rig.snapshot == null)
                    InGameAssert.Skip("the active vessel gave no snapshot");
                rig.startUT = Planetarium.GetUniversalTime() - 5.0;
                return rig;
            }

            /// <summary>Grows the rig to <paramref name="engines"/> engines of <paramref name="each"/> built ghosts.</summary>
            internal IEnumerator Build(int engines, int each)
            {
                while (this.engines.Count < engines)
                {
                    this.engines.Add(new GhostPlaybackEngine(flight.Positioner)
                    {
                        ResolvePlaybackDistanceOverride = flight.Positioner.ResolvePlaybackDistanceForEngine,
                        ResolvePlaybackActiveVesselDistanceOverride =
                            flight.Positioner.ResolvePlaybackActiveVesselDistanceForEngine,
                    });
                    flights.Add(new List<Recording>());
                }
                for (int e = 0; e < engines; e++)
                    while (flights[e].Count < each)
                        flights[e].Add(Copy(e * each + flights[e].Count));
                int frames = 0;
                while (Drawn(engines) < engines * each && frames++ < MaxBuildFrames)
                {
                    Step(engines, out _, out _);
                    yield return null;
                }
                InGameAssert.AreEqual(engines * each, Drawn(engines), "every ghost must be built and drawn");
            }

            /// <summary>Times the first <paramref name="stepped"/> engines; the ghosts of the others stand still.</summary>
            internal IEnumerator Time(string arm, int stepped)
            {
                var r = new GhostStepCost.Arm { Name = arm };
                for (int e = 0; e < engines.Count; e++)
                {
                    r.Standing += flights[e].Count;
                    if (e < stepped) r.Stepped += flights[e].Count;
                }
                int collections = 0;
                for (int f = -GhostStepCost.SettleFrames; f < GhostStepCost.TimedFrames; f++)
                {
                    if (f == 0) collections = GC.CollectionCount(0);
                    Step(stepped, out double update, out double late);
                    yield return null;
                    if (f < 0) continue;
                    r.Update.Add(update);
                    r.Late.Add(late);
                    r.Frame.Add(UnityEngine.Time.unscaledDeltaTime * 1000.0);
                }
                r.Collections = GC.CollectionCount(0) - collections;
                // Probes on frames of their own: the walk over every renderer of a ghost, and one move of its root.
                for (int f = 0; f < GhostStepCost.ProbeFrames; f++)
                {
                    r.Scan.Add(ScanRenderers(stepped, out r.Renderers));
                    yield return null;
                    r.Move.Add(MoveRoots(stepped, f % 2 == 0 ? 0.01f : -0.01f));
                    yield return null;
                }
                r.Drawn = Drawn(engines.Count);
                ParsekLog.Info(Tag, GhostStepCost.Format(r));
                InGameAssert.AreEqual(r.Standing, r.Drawn, "every ghost must still be drawn after arm " + arm);
            }

            internal void Step(int stepped, out double updateMs, out double lateMs)
            {
                var context = new FrameContext
                {
                    currentUT = Planetarium.GetUniversalTime(), warpRate = 1f, warpRateIndex = 0,
                    activeVesselPos = Ship.transform.position,
                    protectedIndex = -1, protectedLoopCycleIndex = -1,
                    autoLoopIntervalSeconds = LoopTiming.DefaultLoopIntervalSeconds,
                };
                updateMs = 0.0;
                for (int e = 0; e < stepped; e++)
                {
                    var flags = new TrajectoryPlaybackFlags[flights[e].Count];
                    for (int i = 0; i < flags.Length; i++)
                        flags[i] = new TrajectoryPlaybackFlags
                            { recordingId = flights[e][i].RecordingId, chainEndUT = flights[e][i].EndUT };
                    long start = Stopwatch.GetTimestamp();
                    engines[e].UpdatePlayback(flights[e], flags, context);
                    updateMs += Milliseconds(start);
                }
                // The scene's own LateUpdate runs these two passes; done here so they can be timed, and
                // taken off its list so the frame does not pay for them twice.
                long lateStart = Stopwatch.GetTimestamp();
                flight.PlaybackHost.ApplyGhostPosEntries(ParsekFlight.GhostPositionReapplyPhase.LateUpdate);
                flight.PlaybackHost.ClampGhostsToTerrain(ParsekFlight.GhostPositionReapplyPhase.LateUpdate);
                lateMs = Milliseconds(lateStart);
                flight.ghostPosEntries.Clear();
            }

            private double ScanRenderers(int stepped, out int renderers)
            {
                renderers = 0;
                var bounds = new Bounds();
                long start = Stopwatch.GetTimestamp();
                for (int e = 0; e < stepped; e++)
                    foreach (GhostPlaybackState state in engines[e].ghostStates.Values)
                    {
                        state.ghost.GetComponentsInChildren(true, scan);
                        for (int i = 0; i < scan.Count; i++)
                        {
                            Renderer renderer = scan[i];
                            if (renderer is ParticleSystemRenderer || !renderer.enabled
                                || !renderer.gameObject.activeInHierarchy) continue;
                            bounds.Encapsulate(renderer.bounds);
                            renderers++;
                        }
                    }
                return Milliseconds(start);
            }

            private double MoveRoots(int stepped, float meters)
            {
                long start = Stopwatch.GetTimestamp();
                for (int e = 0; e < stepped; e++)
                    foreach (GhostPlaybackState state in engines[e].ghostStates.Values)
                        state.ghost.transform.position += Vector3.up * meters;
                return Milliseconds(start);
            }

            private static double Milliseconds(long start) =>
                (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

            private int Drawn(int count)
            {
                int drawn = 0;
                for (int e = 0; e < count; e++)
                    foreach (GhostPlaybackState state in engines[e].ghostStates.Values)
                        if (state.ghost != null && state.pendingVisualBuild == null && state.ghost.activeInHierarchy)
                            drawn++;
                return drawn;
            }

            internal void Keep(int count)
            {
                for (int e = engines.Count - 1; e >= count; e--)
                {
                    engines[e].DestroyAllGhosts();
                    engines[e].Dispose();
                    engines.RemoveAt(e);
                    flights.RemoveAt(e);
                }
            }

            internal void Clear()
            {
                Keep(0);
                flight.ghostPosEntries.Clear();
            }

            // A grid around the flown ship, whose own cell stays free.
            private Recording Copy(int i)
            {
                int cell = i < GridSide * GridSide / 2 ? i : i + 1;
                double metersPerDegree = Ship.mainBody.Radius * Math.PI / 180.0;
                var first = new TrajectoryPoint
                {
                    ut = startUT,
                    latitude = Ship.latitude + (cell / GridSide - GridSide / 2) * GridMeters / metersPerDegree,
                    longitude = Ship.longitude + (cell % GridSide - GridSide / 2) * GridMeters / metersPerDegree,
                    altitude = Ship.altitude, rotation = Ship.srfRelRotation, bodyName = Ship.mainBody.bodyName,
                    recordedGroundClearance = double.NaN,
                };
                TrajectoryPoint last = first;
                last.ut = startUT + 100000.0;
                var rec = new Recording
                {
                    RecordingId = "ingame-step-cost-" + i.ToString(CultureInfo.InvariantCulture),
                    VesselName = Ship.vesselName, VesselPersistentId = 999100u + (uint)i, TreeId = "ingame-step-cost",
                    PlaybackEnabled = true, GhostVisualSnapshot = snapshot,
                    ExplicitStartUT = first.ut, ExplicitEndUT = last.ut,
                };
                rec.Points.Add(first);
                rec.Points.Add(last);
                return rec;
            }
        }
    }

    /// <summary>The pure half of <see cref="GhostStepCostInGameTests"/>.</summary>
    internal static class GhostStepCost
    {
        internal const int SettleFrames = 60;
        internal const int TimedFrames = 240;
        internal const int ProbeFrames = 30;
        internal static readonly int[] Counts = { 8, 16, 32, 64 };

        internal sealed class Arm
        {
            internal string Name;
            internal int Stepped, Standing, Drawn, Renderers, Collections;
            internal readonly List<double> Update = new List<double>(), Late = new List<double>(),
                Frame = new List<double>(), Scan = new List<double>(), Move = new List<double>();
        }

        /// <summary>
        /// One arm as one log line. The step is given for each stepped ghost: the median, the 10th percentile
        /// (which other programs on the PC touch least) and the mean, for the update and the late pass apart.
        /// </summary>
        internal static string Format(Arm r)
        {
            double each = Math.Max(1, r.Stepped);
            double Of(List<double> samples, double q) => GhostFireReachTiming.Quantile(samples, q) / each;
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost step cost: arm={0} stepped={1} standing={2} drawn={3} perGhostUpdateMs=(p50={4:F4} p10={5:F4} mean={6:F4}) "
                + "perGhostLateMs=(p50={7:F4} p10={8:F4} mean={9:F4}) perGhostScanMs={10:F4} perGhostMoveMs={11:F4} "
                + "renderersPerGhost={12:F0} stepMs={13:F2} frameMs=(p50={14:F2} p95={15:F2}) collections={16}",
                r.Name, r.Stepped, r.Standing, r.Drawn,
                Of(r.Update, 0.5), Of(r.Update, 0.1), GhostFireReachTiming.Mean(r.Update) / each,
                Of(r.Late, 0.5), Of(r.Late, 0.1), GhostFireReachTiming.Mean(r.Late) / each,
                Of(r.Scan, 0.5), Of(r.Move, 0.5), r.Renderers / each,
                GhostFireReachTiming.Quantile(r.Update, 0.5) + GhostFireReachTiming.Quantile(r.Late, 0.5),
                GhostFireReachTiming.Quantile(r.Frame, 0.5), GhostFireReachTiming.Quantile(r.Frame, 0.95), r.Collections);
        }
    }
}
