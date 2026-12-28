using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Parsek.TestCommands;
using UnityEngine;
using Burner = Parsek.InGameTests.GhostFireReachInGameTests.Burner;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Firefly's own flames on ghosts (owner ruling 2026-12-24; design-part-ghost-parity.md G.7
    /// "Firefly's flames on ghosts"), on an install that has Firefly: every cell skips without it.
    /// Category <c>FireflyGhost</c> burns a REAL ship through Firefly's own physics override beside
    /// its ghost driven to the same strength, photographs both in one frame and compares their light
    /// and their particles; <c>FireflyGhostCost</c> times the frames. Nothing here flies a reentry:
    /// that is lane PP-74, the FXC rig on the same install.
    /// </summary>
    public class FireflyGhostInGameTests
    {
        private const string Category = "FireflyGhost";
        private const string CostCategory = "FireflyGhostCost";
        private const string Tag = "FireflyGhost";
        private const string ParticlePrefix = "Parsek ghost Firefly ";
        private const string ApolloPod = "bluedog.Apollo.CrewPod";
        private const int GhostIndex = 9200;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private readonly InGameTestRunner runner;

        public FireflyGhostInGameTests(InGameTestRunner runner)
        {
            this.runner = runner;
        }

        // =====================================================================================
        // the real ship's side: Firefly's own override
        // =====================================================================================

        /// <summary>One real vessel's Firefly effect, held at a strength and direction of ours.</summary>
        private sealed class RealFire
        {
            private readonly VesselModule module;

            internal RealFire(Vessel vessel)
            {
                foreach (VesselModule m in vessel.vesselModules)
                    if (m != null && m.GetType().FullName == "Firefly.AtmoFxModule") module = m;
            }

            internal bool Found => module != null;
            internal bool Loaded => Get(module, "isLoaded") is bool b && b;

            internal void Hold(Vector3 flow, float strength, float state, float angleOfAttack)
            {
                Set("OverridePhysics", true);
                Set("OverrideEntryDirection", flow);
                Set("OverrideEffectStrength", strength);
                Set("OverrideEffectState", state);
                Set("OverrideAngleOfAttack", angleOfAttack);
            }

            internal void Start()
            {
                Set("OverrideBodyConfigName", "Kerbin");
                Hold(Vector3.up, 0f, 0f, 0f);
                if (!Loaded) module.GetType().GetMethod("CreateVesselFx", Members).Invoke(module, null);
            }

            internal void Stop()
            {
                if (module == null) return;
                module.GetType().GetMethod("ResetOverride", Members).Invoke(module, null);
                Set("OverridePhysics", false);
            }

            internal int Particles() => CountParticles(Systems());

            internal List<ParticleSystem> Systems()
            {
                var list = new List<ParticleSystem>();
                if (Get(Get(module, "fxVessel"), "allParticles") is IDictionary all)
                    foreach (object p in all.Values)
                        if (Get(p, "system") is ParticleSystem ps && ps != null) list.Add(ps);
                return list;
            }

            private void Set(string name, object value)
                => module.GetType().GetProperty(name, Members).SetValue(module, value, null);

            private static object Get(object owner, string name)
            {
                if (owner == null) return null;
                FieldInfo f = owner.GetType().GetField(name, Members);
                return f != null ? f.GetValue(owner) : owner.GetType().GetProperty(name, Members)?.GetValue(owner, null);
            }
        }

        // =====================================================================================
        // the ghost's side
        // =====================================================================================

        private static List<ParticleSystem> GhostParticles()
        {
            var list = new List<ParticleSystem>();
            foreach (ParticleSystem ps in UnityEngine.Object.FindObjectsOfType<ParticleSystem>())
                if (ps.name.StartsWith(ParticlePrefix, StringComparison.Ordinal)) list.Add(ps);
            return list;
        }

        private static int CountParticles(List<ParticleSystem> systems)
        {
            int count = 0;
            foreach (ParticleSystem ps in systems) if (ps != null) count += ps.particleCount;
            return count;
        }

        private static void ShowParticles(List<ParticleSystem> systems, bool shown)
        {
            foreach (ParticleSystem ps in systems)
                if (ps != null) ps.GetComponent<ParticleSystemRenderer>().enabled = shown;
        }

        private static Vessel RequireFireflyScene()
        {
            Vessel vessel = FlightGlobals.ActiveVessel;
            InGameAssert.IsNotNull(vessel, "Active vessel required");
            if (GhostAeroFxRenderer.FindFireflyAssembly() == null)
                InGameAssert.Skip("Firefly is not installed");
            if (!vessel.mainBody.atmosphere)
                InGameAssert.Skip("needs a body with an atmosphere, the active vessel is at " + vessel.mainBody.name);
            if (FlightCamera.fetch == null || FlightCamera.fetch.mainCamera == null)
                InGameAssert.Skip("No flight camera");
            return vessel;
        }

        private static float SpeedOfMach(CelestialBody body, float altitude, float mach)
        {
            double pressure = body.GetPressure(altitude);
            double density = body.GetDensity(pressure, body.GetTemperature(altitude));
            return (float)(body.GetSpeedOfSound(pressure, density) * mach);
        }

        // =====================================================================================
        // real beside ghost
        // =====================================================================================

        private Vector3 cameraOffset, cameraUp;
        private Transform cameraFocus;
        private Vector3 focusOffset;

        private void PoseCamera(Camera c)
        {
            if (cameraFocus == null || FlightCamera.fetch == null || c != FlightCamera.fetch.mainCamera) return;
            Vector3 focus = cameraFocus.position + focusOffset;
            FlightCamera.fetch.GetCameraTransform().SetPositionAndRotation(focus + cameraOffset,
                Quaternion.LookRotation(-cameraOffset, cameraUp));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Firefly: a real ship burning through Firefly's own override beside its ghost at the same strength, photographed in one frame (Mach effects, full entry, its flames alone, the smoke trail); their added light and their particle counts agree")]
        public IEnumerator RealShipAndGhostBurnAlike()
        {
            Vessel active = RequireFireflyScene();
            yield return BurnBeside(active, "ship");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Firefly: Bluedog's Apollo pod, which wears a flame shape of Firefly's own, burning beside its ghost; skips without Bluedog Design Bureau")]
        public IEnumerator ApolloPodAndGhostBurnAlike()
        {
            Vessel active = RequireFireflyScene();
            AvailablePart pod = PartLoader.getPartInfoByName(ApolloPod);
            if (pod == null) InGameAssert.Skip(ApolloPod + " is not installed");
            if (active.situation != Vessel.Situations.ORBITING)
                InGameAssert.Skip("the pod is spawned co-orbital, situation=" + active.situation);
            ConfigNode part = GhostCoOrbitalRig.AuthorPartNode(pod, GhostCoOrbitalRig.UniqueFlightIds(1)[0], 0,
                Vector3.zero, new Dictionary<string, int>(), null, null);
            Orbit o = active.orbit;
            ConfigNode node = ProtoVessel.CreateVesselNode("Firefly Pod", VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, new[] { part });
            uint pid = GhostCoOrbitalRig.SpawnCoOrbital(node, active, 150.0, "firefly-pod", Tag);
            Vessel real = null;
            float end = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < end)
            {
                real = FlightRecorder.FindVesselByPid(pid);
                if (real != null && real.loaded && !real.packed) break;
                yield return null;
            }
            InGameAssert.IsTrue(real != null && real.loaded && !real.packed, "the spawned pod never went live");
            try
            {
                yield return BurnBeside(real, "apollo");
            }
            finally
            {
                if (real != null) real.Die();
            }
        }

        private IEnumerator BurnBeside(Vessel real, string subject)
        {
            CelestialBody body = real.mainBody;
            float speed = GhostFireReachInGameTests.FindFullFireSpeed(body, out float altitude);
            const float machAltitude = 5000f;
            float machSpeed = SpeedOfMach(body, machAltitude, 2.2f);
            var fire = new RealFire(real);
            InGameAssert.IsTrue(fire.Found, "Firefly has no module on " + real.vesselName);
            string built = GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(real, "parsektest-firefly-" + subject,
                "ParsekTestGhost_Firefly_" + subject, out GhostCoOrbitalRig.LiveGhost ghost, out string why)
                ? null : why;
            InGameAssert.IsTrue(built == null, "no ghost of " + real.vesselName + ": " + built);
            GameObject root = ghost.Build.root;
            runner.TrackForCleanup(root);
            Camera.CameraCallback pose = PoseCamera;
            Camera.onPreCull += pose;
            FlightCamera.fetch.DeactivateUpdate();
            GameEvents.onHideUI.Fire();
            try
            {
                GhostCoOrbitalRig.NeutralisePhysics(root, out _, out _);
                root.SetActive(true);
                // A recording without engine events replays as a burning booster; the real ship's
                // engine is off.
                GhostPlaybackLogic.StopAllEngineFx(ghost.State);
                ReentryFxInfo info = GhostVisualBuilder.TryBuildReentryFx(root,
                    ghost.State.heatInfos ?? new Dictionary<uint, HeatGhostInfo>(), GhostIndex, subject);
                InGameAssert.IsNotNull(info, "TryBuildReentryFx should return the ghost's fire");
                ghost.State.reentryFxInfo = info;
                ghost.State.lastInterpolatedBodyName = body.name;
                ghost.State.lastInterpolatedSurfaceVelocitySource = GhostSurfaceVelocitySource.Positions;

                float radius = RadiusOf(real);
                // Heat shield first, seen from the side: the trails run up the screen, the real
                // ship on the left and its ghost on the right.
                Vector3 Flow() => -real.transform.up;
                // Seen away from the planet: it moves behind the two between the dark picture and the lit
                // one, and that change would count as the light of the one in front of it.
                Vector3 view = real.transform.InverseTransformDirection(FireflyGhostCompare.ViewAwayFrom(
                    real.transform.up, real.transform.forward,
                    (Vector3)(body.position - (Vector3d)real.transform.position)));
                Vector3 Toward() => real.transform.TransformDirection(view);
                Vector3 Side() => Vector3.Cross(real.transform.up, Toward());
                void Frame(float separation, float distance, float lift)
                {
                    cameraFocus = real.transform;
                    focusOffset = Side() * (separation * 0.5f) - Flow() * lift;
                    // LookRotation puts +right on the screen's right for this up and view.
                    cameraOffset = Toward() * -distance;
                    cameraUp = -Flow();
                    root.transform.SetPositionAndRotation(real.transform.position + Side() * separation,
                        real.transform.rotation);
                }
                var engine = new GhostPlaybackEngine(positioner: null);
                void Burn(float atAltitude, float atSpeed)
                {
                    ghost.State.lastInterpolatedAltitude = atAltitude;
                    ghost.State.lastInterpolatedVelocity = Flow() * atSpeed;
                    ghost.State.lastInterpolatedSurfaceVelocity = Flow() * atSpeed;
                    engine.UpdateReentryFx(GhostIndex, ghost.State, subject, 1f);
                    fire.Hold(Flow(), info.fireflyStrength, info.aeroState,
                        Vector3.Angle(real.transform.forward, Flow()) * Mathf.Deg2Rad);
                }

                float near = radius * 2f + 4f, nearDistance = near * 1.7f;
                fire.Start();
                for (int f = 0; f < 5; f++) { Frame(near, nearDistance, 0f); yield return null; }
                InGameAssert.IsTrue(fire.Loaded, "Firefly did not load the real vessel's effect");
                Color32[] dark = null, lit = null;
                int w = 0, h = 0;
                yield return Grab((px, ww, hh) => { dark = px; w = ww; h = hh; });
                InGameAssert.IsTrue(GhostAeroFxRenderer.FireflyUsableForTesting || info.fireflyStrength <= 0f,
                    "Firefly is installed but ghosts cannot use it, see the [ReentryFx] warning");

                float until = Time.realtimeSinceStartup + 4f;
                while (Time.realtimeSinceStartup < until)
                {
                    Frame(near, nearDistance, 0f);
                    Burn(machAltitude, machSpeed);
                    yield return null;
                }
                InGameAssert.IsTrue(GhostAeroFxRenderer.FireflyUsableForTesting,
                    "Firefly is installed but ghosts cannot use it, see the [ReentryFx] warning");
                // A ghost is drawn only in a frame that drives it, so the photographed one does.
                Frame(near, nearDistance, 0f);
                Burn(machAltitude, machSpeed);
                yield return Grab((px, ww, hh) => lit = px);
                Report(subject, "mach", info, fire, dark, lit, w, h, out _, out _);

                until = Time.realtimeSinceStartup + 6f;
                while (Time.realtimeSinceStartup < until)
                {
                    Frame(near, nearDistance, 0f);
                    Burn(altitude, speed);
                    yield return null;
                }
                InGameAssert.IsTrue(info.lastSheathDecision == GhostAeroSheathDecision.Draw,
                    "the ghost should draw its Firefly flames, got " + info.lastSheathDecision);
                Frame(near, nearDistance, 0f);
                Burn(altitude, speed);
                yield return Grab((px, ww, hh) => lit = px);
                Report(subject, "entry", info, fire, dark, lit, w, h, out double lightRatio, out _);

                // Each one's smoke reaches over both halves of the picture, so a ghost with no
                // flames would still look bright: once more without sparks and smoke.
                List<ParticleSystem> all = fire.Systems();
                all.AddRange(GhostParticles());
                ShowParticles(all, false);
                Frame(near, nearDistance, 0f);
                Burn(altitude, speed);
                yield return null;
                Frame(near, nearDistance, 0f);
                Burn(altitude, speed);
                yield return Grab((px, ww, hh) => lit = px);
                ShowParticles(all, true);
                Report(subject, "flame", info, fire, dark, lit, w, h, out double flameRatio, out _);

                // The trail: the two moved apart, since each smoke column is 60 m wide.
                const float far = 300f;
                until = Time.realtimeSinceStartup + 12f;
                while (Time.realtimeSinceStartup < until)
                {
                    Frame(far, 1100f, 520f);
                    Burn(altitude, speed);
                    yield return null;
                }
                Frame(far, 1100f, 520f);
                Burn(altitude, speed);
                yield return Grab((px, ww, hh) => lit = px);
                Report(subject, "trail", info, fire, null, lit, w, h, out _, out double particleRatio);
                InGameAssert.IsTrue(lightRatio > 0.5 && lightRatio < 2.0, string.Format(IC,
                    "the ghost's fire adds {0:F2} times the light of the real ship's", lightRatio));
                InGameAssert.IsTrue(flameRatio > 0.5 && flameRatio < 2.0, string.Format(IC,
                    "the ghost's flames alone add {0:F2} times the light of the real ship's", flameRatio));
                InGameAssert.IsTrue(particleRatio > 0.7 && particleRatio < 1.4, string.Format(IC,
                    "the ghost carries {0:F2} times the real ship's sparks and smoke", particleRatio));
            }
            finally
            {
                Camera.onPreCull -= pose;
                cameraFocus = null;
                FlightCamera.fetch.ActivateUpdate();
                GameEvents.onShowUI.Fire();
                fire.Stop();
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
            }
        }

        private static float RadiusOf(Vessel v)
        {
            bool any = false;
            Bounds all = default;
            foreach (Part p in v.parts)
                foreach (MeshRenderer r in p.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled) continue;
                    if (any) all.Encapsulate(r.bounds);
                    else { all = r.bounds; any = true; }
                }
            return any ? all.extents.magnitude : 2f;
        }

        private static IEnumerator Grab(Action<Color32[], int, int> got)
        {
            yield return new WaitForEndOfFrame();
            Texture2D t = ScreenCapture.CaptureScreenshotAsTexture();
            Color32[] px = t.GetPixels32();
            int w = t.width, h = t.height;
            UnityEngine.Object.Destroy(t);
            got(px, w, h);
        }

        private static void Report(string subject, string shot, ReentryFxInfo info, RealFire fire,
            Color32[] dark, Color32[] lit, int w, int h, out double lightRatio, out double particleRatio)
        {
            FireflyGhostCompare.AddedLight(dark, lit, w, h, out double left, out double right);
            int real = fire.Particles(), mine = CountParticles(GhostParticles());
            lightRatio = left > 0.0 ? right / left : double.NaN;
            particleRatio = real > 0 ? (double)mine / real : double.NaN;
            ParsekLog.Info(Tag, FireflyGhostCompare.Format(subject, shot, info.fireflyStrength, info.aeroState,
                left, right, real, mine));
            var bytes = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color32 c = lit[(h - 1 - y) * w + x];
                    int o = (y * w + x) * 4;
                    bytes[o] = c.r; bytes[o + 1] = c.g; bytes[o + 2] = c.b; bytes[o + 3] = 255;
                }
            string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(w, h, bytes),
                Path.Combine(dir, "firefly-" + subject + "-" + shot + ".png"), Tag);
        }

        // =====================================================================================
        // the smoke's life, and Firefly's own shapes
        // =====================================================================================

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Firefly smoke on a ghost travels with it through a jump of the frame, is dropped when the ghost starts over, dies out after the fire even out of sight and leaves nothing behind")]
        public IEnumerator SmokeFollowsTheGhostAndEnds()
        {
            Vessel vessel = RequireFireflyScene();
            float speed = GhostFireReachInGameTests.FindFullFireSpeed(vessel.mainBody, out float altitude);
            var burners = new List<Burner> { GhostFireReachInGameTests.BuildBurner(runner, vessel, 50, altitude) };
            Burner b = burners[0];
            var engine = new GhostPlaybackEngine(positioner: null);
            IEnumerator For(float seconds, float distance, float atSpeed)
            {
                float until = Time.realtimeSinceStartup + seconds;
                while (Time.realtimeSinceStartup < until)
                {
                    GhostFireReachInGameTests.Pose(burners, 1, distance, atSpeed);
                    GhostFireReachInGameTests.Burn(engine, burners, 1);
                    yield return null;
                }
            }

            yield return For(6f, 200f, speed);
            InGameAssert.IsTrue(GhostAeroFxRenderer.FireflyUsableForTesting,
                "Firefly is installed but ghosts cannot use it, see the [ReentryFx] warning");
            List<ParticleSystem> systems = GhostParticles();
            int burning = CountParticles(systems);
            InGameAssert.IsGreaterThan(burning, 100, "sparks and smoke should pour from a ghost at full strength");

            // 1.8 km in one frame, what a warp step or an origin shift does to a ghost.
            yield return For(0.2f, 2000f, speed);
            int moved = CountParticles(systems);
            InGameAssert.IsGreaterThan(moved, burning / 2, "a jump of the ghost must not lose its smoke");
            foreach (ParticleSystem ps in systems)
                InGameAssert.IsTrue((ps.transform.position - b.Root.transform.position).magnitude < 200f,
                    ps.name + " stayed behind when its ghost moved");

            b.Info.fireRestarts++;
            yield return null;
            yield return null;
            int restarted = CountParticles(systems);
            InGameAssert.IsTrue(restarted < burning / 4, string.Format(IC,
                "a ghost that starts over drops the last run's smoke, {0} of {1} left", restarted, burning));

            yield return For(3f, 200f, speed);
            int again = CountParticles(systems);
            // Behind the camera: smoke out of sight has to die out as well.
            yield return For(14f, -200f, 0f);
            int left = GhostParticles().Count;
            ParsekLog.Info(Tag, string.Format(IC,
                "Firefly smoke life: burning={0} afterMove={1} afterRestart={2} again={3} systemsAfterFire={4}",
                burning, moved, restarted, again, left));
            InGameAssert.AreEqual(0, left, "no particle system should outlive the last puff");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Firefly's flame shapes on parts (the shuttles, Bluedog's Apollo) are never drawn as hull on a ghost, and the ghost's flames use them; skips when no loaded part has one")]
        public void FlameShapesAreNotHull()
        {
            RequireFireflyScene();
            int parts = 0;
            var wrong = new List<string>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.partInfo?.partConfig == null || CountShapes(prefab.gameObject, false) == 0) continue;
                parts++;
                Recording rec = ModPartModuleGhostTests.Fixture(prefab, Planetarium.GetUniversalTime());
                ModPartModuleGhostTests.WithGhost(rec, state =>
                {
                    int shapes = CountShapes(state.ghost, false), drawn = CountShapes(state.ghost, true);
                    ParsekLog.Info(Tag, string.Format(IC, "Firefly flame shapes: part={0} onGhost={1} drawnAsHull={2}",
                        ap.name, shapes, drawn));
                    if (shapes == 0) wrong.Add(ap.name + " lost its flame shape");
                    if (drawn > 0) wrong.Add(ap.name + " shows its flame shape");
                });
            }
            if (parts == 0) InGameAssert.Skip("no loaded part has a Firefly flame shape");
            InGameAssert.IsTrue(wrong.Count == 0, string.Join("; ", wrong.ToArray()));
        }

        private static int CountShapes(GameObject root, bool drawnOnly)
        {
            int count = 0;
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (GhostFireflyFx.IsEnvelopeName(r.name) && (!drawnOnly || r.enabled)) count++;
            return count;
        }

        // =====================================================================================
        // cost
        // =====================================================================================

        [InGameTest(Category = CostCategory, Scene = GameScenes.FLIGHT,
            Description = "Frame time of Firefly's flames, sparks and smoke on 1 and 4 ghosts at 60, 500 and 2000 m against the same ghosts with no fire, uncapped (lane PP-76)")]
        public IEnumerator FlameAndSmokeFrameTime()
        {
            Vessel vessel = RequireFireflyScene();
            const int most = 4, timed = 240, repeats = 2;
            // Smoke lives up to 10 s, so a full trail takes that long to stand.
            const float fillSeconds = 11f;
            float speed = GhostFireReachInGameTests.FindFullFireSpeed(vessel.mainBody, out float altitude);
            int vSyncBefore = QualitySettings.vSyncCount, capBefore = Application.targetFrameRate;
            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                var engine = new GhostPlaybackEngine(positioner: null);
                var burners = new List<Burner>();
                for (int g = 0; g < most; g++)
                    burners.Add(GhostFireReachInGameTests.BuildBurner(runner, vessel, 60 + g, altitude));
                foreach (int count in new[] { 1, most })
                    foreach (float distance in new[] { 60f, 500f, 2000f })
                    {
                        for (int g = 0; g < most; g++) burners[g].Root.SetActive(g < count);
                        var off = new List<double>();
                        var on = new List<double>();
                        var cpu = new List<double>();
                        int particles = 0, drawn = 0;
                        for (int repeat = 0; repeat < repeats; repeat++)
                        {
                            // A hidden ghost drops its trail at once, so the dark frames are dark.
                            for (int g = 0; g < count; g++) burners[g].Root.SetActive(false);
                            yield return null;
                            for (int g = 0; g < count; g++) burners[g].Root.SetActive(true);
                            for (int f = -12; f < timed; f++)
                            {
                                GhostFireReachInGameTests.Pose(burners, count, distance, speed);
                                yield return null;
                                if (f >= 0) off.Add(Time.unscaledDeltaTime * 1000.0);
                            }
                            float until = Time.realtimeSinceStartup + fillSeconds;
                            for (int f = 0; f < timed;)
                            {
                                GhostFireReachInGameTests.Pose(burners, count, distance, speed);
                                GhostFireReachInGameTests.Burn(engine, burners, count);
                                yield return null;
                                if (Time.realtimeSinceStartup < until) continue;
                                f++;
                                on.Add(Time.unscaledDeltaTime * 1000.0);
                                GhostAeroFxFrameCost cost = GhostAeroFxRenderer.LastFrameCostForTesting;
                                cpu.Add(cost.CpuMs);
                                particles = Math.Max(particles, cost.Particles);
                                drawn = cost.Drawn;
                            }
                        }
                        InGameAssert.IsTrue(GhostAeroFxRenderer.FireflyUsableForTesting,
                            "Firefly is installed but ghosts cannot use it, see the [ReentryFx] warning");
                        ParsekLog.Info(Tag, FireflyGhostCompare.FormatCost(count, distance,
                            GhostFireReachTiming.Quantile(off, 0.5), GhostFireReachTiming.Quantile(on, 0.5),
                            GhostFireReachTiming.Quantile(off, 0.95), GhostFireReachTiming.Quantile(on, 0.95),
                            GhostFireReachTiming.Mean(cpu), drawn, particles));
                        InGameAssert.AreEqual(count, drawn, "every ghost in reach should draw its flames");
                        InGameAssert.IsGreaterThan(particles, 0, "the ghosts should smoke");
                    }
            }
            finally
            {
                QualitySettings.vSyncCount = vSyncBefore;
                Application.targetFrameRate = capBefore;
            }
        }
    }

    /// <summary>The pure half of <see cref="FireflyGhostInGameTests"/>.</summary>
    internal static class FireflyGhostCompare
    {
        /// <summary>
        /// The way to look at a ship from the side with the planet as far behind the camera as it goes.
        /// <paramref name="fallback"/> (at right angles to <paramref name="up"/>) where the ship points straight
        /// at or away from it, since every side view is the same then.
        /// </summary>
        internal static Vector3 ViewAwayFrom(Vector3 up, Vector3 fallback, Vector3 toPlanet)
        {
            Vector3 across = toPlanet.normalized;
            across -= up * Vector3.Dot(across, up);
            return across.magnitude < 0.05f ? fallback : -across.normalized;
        }

        /// <summary>
        /// The light the fire added to the left half (the real ship) and the right half (its
        /// ghost) of the frame: the mean rise of each pixel's brightest channel over the dark
        /// frame, darker pixels counting as none. NaN without a dark frame of the same size.
        /// </summary>
        internal static void AddedLight(Color32[] dark, Color32[] lit, int w, int h, out double left, out double right)
        {
            left = right = double.NaN;
            if (dark == null || lit == null || w < 2 || h < 1 || dark.Length != w * h || lit.Length != w * h) return;
            double l = 0.0, r = 0.0;
            int half = w / 2;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < half; x++)
                {
                    l += Rise(dark[y * w + x], lit[y * w + x]);
                    int mirrored = y * w + (w - 1 - x);
                    r += Rise(dark[mirrored], lit[mirrored]);
                }
            left = l / (half * h);
            right = r / (half * h);
        }

        private static int Rise(Color32 a, Color32 b)
            => Math.Max(0, Math.Max(b.r, Math.Max(b.g, b.b)) - Math.Max(a.r, Math.Max(a.g, a.b)));

        internal static string Format(string subject, string shot, float strength, float state,
            double realLight, double ghostLight, int realParticles, int ghostParticles)
            => string.Format(CultureInfo.InvariantCulture,
                "Firefly real beside ghost: subject={0} shot={1} strength={2:F0} state={3:F2} realLight={4:F2} " +
                "ghostLight={5:F2} realParticles={6} ghostParticles={7}",
                subject, shot, strength, state, realLight, ghostLight, realParticles, ghostParticles);

        internal static string FormatCost(int burning, float distance, double offMs, double onMs, double offP95,
            double onP95, double cpuMs, int drawn, int particles)
            => string.Format(CultureInfo.InvariantCulture,
                "Firefly ghost cost: burning={0} dist={1:F0}m offMs={2:F3} onMs={3:F3} fireMs={4:F3} p95=({5:F3},{6:F3}) " +
                "cpuMs={7:F3} drawn={8} particles={9}",
                burning, distance, offMs, onMs, onMs - offMs, offP95, onP95, cpuMs, drawn, particles);
    }
}
