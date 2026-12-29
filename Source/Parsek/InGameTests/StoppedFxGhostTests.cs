using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The flame of a replay after an ordinary stop (todo GHOST-FLAME-GONE-AT-ENGINE-STOP, lane
    /// PP-173): a real engine and a real thruster are fired beside their ghosts, the recorder's own
    /// polls write the events, and after the stop the ghost's particles must live out their time as
    /// the real part's do. Then the ghost alone: a restart in the middle of the fade burns on, and a
    /// jump of the clock clears what still hangs.
    /// </summary>
    public class StoppedFxGhostTests
    {
        private const string Category = "StoppedFx";
        private const string Tag = "StoppedFx";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One side's particles through a stop.</summary>
        private sealed class Side
        {
            public List<ParticleSystem> systems = new List<ParticleSystem>();
            public int burning, atStop = -1;
            public float stoppedAt = float.NaN, goneAt = float.NaN;

            public bool Stopped => atStop >= 0;
            public bool Gone => !float.IsNaN(goneAt);
            public float FadeSeconds => goneAt - stoppedAt;

            /// <summary>What is on the screen. Stock hides a smoke trail in vacuum and lets it live on, and
            /// Unity stands a looping system still once no camera sees it, whose particles then never go;
            /// <see cref="Detail"/> names those too.</summary>
            public int Count() => systems.Sum(ps => OnScreen(ps) ? ps.particleCount : 0);

            private static bool OnScreen(ParticleSystem ps)
            {
                if (ps == null || !ps.gameObject.activeInHierarchy || !ps.IsAlive(false)) return false;
                var r = ps.GetComponent<ParticleSystemRenderer>();
                return r.enabled && r.isVisible;
            }

            public bool Emits() => systems.Any(ps =>
            {
                if (ps == null) return false;
                KSPParticleEmitter emitter = ps.GetComponent<KSPParticleEmitter>();
                return emitter != null ? emitter.enabled && emitter.emit : ps.isEmitting && ps.emission.enabled;
            });

            /// <summary>One frame after the stop was asked for.</summary>
            public void Watch(float now)
            {
                if (Gone) return;
                if (!Stopped)
                {
                    if (Emits()) return;
                    atStop = Count();
                    stoppedAt = now;
                }
                if (Count() == 0) goneAt = now;
            }

            /// <summary>Every system that still holds particles, with what decides whether they age and show.</summary>
            public string Detail()
            {
                var buffer = new ParticleSystem.Particle[256];
                return string.Join("; ", systems.Where(ps => ps != null && ps.particleCount > 0).Select(ps =>
                {
                    int read = ps.GetParticles(buffer);
                    float left = 0f, size = 0f;
                    for (int i = 0; i < read; i++)
                    {
                        left = Mathf.Max(left, buffer[i].remainingLifetime);
                        size = Mathf.Max(size, buffer[i].GetCurrentSize(ps));
                    }
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    return string.Format(IC, "{0} count={1} read={2} left={3:F2}s size={4:F2} playing={5} paused={6} emitting={7} alive={8} drawn={9} seen={10} active={11} space={12} culling={13} speed={14:F2}",
                        ps.name, ps.particleCount, read, left, size, ps.isPlaying, ps.isPaused, ps.isEmitting, ps.IsAlive(false),
                        r.enabled, r.isVisible, ps.gameObject.activeInHierarchy, ps.main.simulationSpace, ps.main.cullingMode, ps.main.simulationSpeed);
                }).ToArray());
            }

            public override string ToString() => string.Format(IC, "burning={0} atStop={1} fade={2:F2}s", burning, atStop, FadeSeconds);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Three real engines burn beside their ghosts and are shut down: the ghost's flame dies away in the time the real one takes instead of vanishing, a restart in the middle of the fade burns on, and a jump of the clock clears what still hangs")]
        public IEnumerator AStoppedEngineFadesAsTheRealOne()
        {
            LightModGhostTests.RequireOrbit();
            // Engines whose flame Unity counts: the stock legacy flames (fx_exhaustFlame_*) draw and read
            // 0 particles (design-part-ghost-parity.md, E0 U5).
            int compared = 0;
            var problems = new List<string>();
            foreach (string name in new[] { "ionEngine", "engineLargeSkipper.v2", "liquidEngineMainsail.v2" })
            {
                IEnumerator run = StopBeside(name, () => compared++, problems);
                while (run.MoveNext()) yield return run.Current;
                // The next part takes the same place, inside the 200 m where stock unpacks a craft.
                yield return new WaitForSeconds(0.5f);
            }
            InGameAssert.AreEqual(0, problems.Count, string.Join(" | ", problems.ToArray()));
            InGameAssert.IsTrue(compared > 0, "no real engine left particles at its stop, so nothing was compared");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT, RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A real RCS block fires beside its ghost and is switched off: the ghost's puffs die away in the time the real ones take instead of vanishing, a restart in the middle of the fade puffs on, and a jump of the clock clears what still hangs")]
        public IEnumerator AStoppedThrusterFadesAsTheRealOne()
        {
            LightModGhostTests.RequireOrbit();
            int compared = 0;
            var problems = new List<string>();
            IEnumerator run = StopBeside("RCSBlock.v2", () => compared++, problems);
            while (run.MoveNext()) yield return run.Current;
            InGameAssert.AreEqual(0, problems.Count, string.Join(" | ", problems.ToArray()));
            InGameAssert.AreEqual(1, compared, "the real thruster left no particles at its stop, so nothing was compared");
        }

        /// <summary>One part burnt beside its ghost and stopped. What sets the two fades apart goes to
        /// <paramref name="problems"/>, so one part's difference does not hide the next part's.</summary>
        private static IEnumerator StopBeside(string name, Action onCompared, List<string> problems)
        {
            Part prefab = PartLoader.getPartInfoByName(name)?.partPrefab;
            InGameAssert.IsNotNull(prefab, name + " is a stock part");
            string label = "stoppedfx-" + name.Replace('.', '-').ToLowerInvariant();
            bool fuelBefore = CheatOptions.InfinitePropellant, electricBefore = CheatOptions.InfiniteElectricity;
            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            PartParityFxHold hold = null;
            FlightInputCallback push = null;
            // Unity stops a particle system no camera sees, so the camera looks at the pair all along.
            Camera.CameraCallback pose = c =>
            {
                if (FlightCamera.fetch == null || c != FlightCamera.fetch.mainCamera || real == null || ghost == null) return;
                Transform root = real.rootPart.transform;
                Vector3 focus = root.position + root.right * (LightModGhostTests.GhostSide * 0.5f) - root.up;
                FlightCamera.fetch.GetCameraTransform().SetPositionAndRotation(
                    focus - root.forward * (LightModGhostTests.GhostSide * 1.2f), Quaternion.LookRotation(root.forward, root.up));
            };
            CheatOptions.InfinitePropellant = true;
            CheatOptions.InfiniteElectricity = true;
            Camera.onPreCull += pose;
            FlightCamera.fetch.DeactivateUpdate();
            GameEvents.onHideUI.Fire();
            try
            {
                ConfigNode node = LightModGhostTests.Author(FlightGlobals.ActiveVessel, new[] { prefab }, (module, moduleName) =>
                {
                    if (!moduleName.StartsWith("ModuleEngines", StringComparison.Ordinal)) return;
                    module.SetValue("independentThrottle", "True", true);
                    module.SetValue("independentThrottlePercentage", "100", true);
                    module.SetValue("exhaustDamage", "False", true);
                });
                IEnumerator spawn = LightModGhostTests.Spawn(node, 150.0, label, v => real = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                hold = PartParityFxHold.Attach(real, FlightGlobals.ActiveVessel);

                ghost = LightModGhostTests.Build(FlightRecorder.TryBackupSnapshot(real), real, null,
                    Planetarium.GetUniversalTime(), "stoppedfx");
                ghost.State.visualFxSuppressed = false;
                ghost.State.lastInterpolatedBodyName = real.mainBody.name;
                ghost.State.lastInterpolatedAltitude = real.altitude;
                GhostPlaybackLogic.StopAllEngineFx(ghost.State);
                Action frame = Recorder(real, ghost);
                push = Fire(real);
                for (float until = Time.time + 4f; Time.time < until;) { yield return null; frame(); }

                var realSide = new Side
                {
                    systems = real.rootPart.GetComponentsInChildren<ParticleSystem>(true).Where(ps => ps.particleCount > 0).ToList(),
                };
                var ghostSide = new Side { systems = GhostSystems(ghost.State) };
                realSide.burning = realSide.Count();
                ghostSide.burning = ghostSide.Count();
                Picture(label + "-burning");
                yield return null;
                frame();
                InGameAssert.IsTrue(ghostSide.burning > 0 || realSide.burning == 0,
                    name + ": the ghost must burn before the stop, the real part has " + realSide.burning.ToString(IC) + " particles");

                Cease(real);
                bool pictured = false;
                float laterAt = float.NaN;
                for (float until = Time.time + 12f; Time.time < until && !(realSide.Gone && ghostSide.Gone && pictured && float.IsNaN(laterAt));)
                {
                    yield return null;
                    frame();
                    realSide.Watch(Time.time);
                    ghostSide.Watch(Time.time);
                    if (Time.time >= laterAt)
                    {
                        // What still hangs a second after the stop, on the screen and in the numbers.
                        laterAt = float.NaN;
                        Picture(label + "-later");
                        ParsekLog.Info(Tag, $"later part='{name}' real[{realSide.Detail()}] ghost[{ghostSide.Detail()}]");
                    }
                    if (pictured || !realSide.Stopped || !ghostSide.Stopped) continue;
                    pictured = true;
                    laterAt = Time.time + 1f;
                    Picture(label + "-stopped");
                }
                ParsekLog.Info(Tag, $"stop part='{name}' real[{realSide}] ghost[{ghostSide}] hold: {hold.Describe()}");
                if (!realSide.Gone || !ghostSide.Gone)
                {
                    ParsekLog.Info(Tag, $"never gone part='{name}' real[{realSide.Detail()}] ghost[{ghostSide.Detail()}]");
                    problems.Add(name + ": a flame never went out: real " + realSide + ", ghost " + ghostSide);
                    yield break;
                }
                if (realSide.atStop <= 0) yield break;
                onCompared();
                string problem = Difference(realSide, ghostSide);
                if (problem != null) problems.Add(name + ": " + problem + ": real " + realSide + ", ghost " + ghostSide);

                // A picture is taken at the end of its frame: the restart must not light the ghost in it.
                yield return null;
                IEnumerator alone = RestartAndJump(name, real, ghost, ghostSide);
                while (alone.MoveNext()) yield return alone.Current;
            }
            finally
            {
                Camera.onPreCull -= pose;
                GameEvents.onShowUI.Fire();
                FlightCamera.fetch.ActivateUpdate();
                CheatOptions.InfinitePropellant = fuelBefore;
                CheatOptions.InfiniteElectricity = electricBefore;
                if (push != null && real != null) real.OnPreAutopilotUpdate -= push;
                if (hold != null) UnityEngine.Object.Destroy(hold.gameObject);
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        /// <summary>What sets the ghost's fade apart from the real one, or null.</summary>
        private static string Difference(Side real, Side ghost)
        {
            if (ghost.atStop <= 0) return "the ghost's flame vanished at the stop";
            float share = (float)ghost.atStop / real.atStop;
            if (share < 0.4f || share > 2.5f) return string.Format(IC, "the ghost kept {0:P0} of the real particles", share);
            return Math.Abs(ghost.FadeSeconds - real.FadeSeconds) > 0.2f + 0.25f * real.FadeSeconds ? "another fade time" : null;
        }

        private static IEnumerator RestartAndJump(
            string name, Vessel real, GhostCoOrbitalRig.LiveGhost ghost, Side side)
        {
            double lead = 0.0;
            Action frame = () =>
            {
                LightModGhostTests.Place(ghost, real);
                Replay(ghost, Planetarium.GetUniversalTime() + lead);
            };
            Switch(ghost, on: true);
            for (float until = Time.time + 3f; Time.time < until;) { frame(); yield return null; }
            int steady = side.Count();
            Switch(ghost, on: false);
            frame();
            int fading = side.Count();
            yield return null;
            Switch(ghost, on: true);
            for (float until = Time.time + 3f; Time.time < until;) { frame(); yield return null; }
            int again = side.Count();
            Switch(ghost, on: false);
            frame();
            int beforeJump = side.Count();
            lead = 30.0;
            frame();
            int afterJump = side.Count();
            ParsekLog.Info(Tag, string.Format(IC, "ghost part='{0}' steady={1} fading={2} restarted={3} beforeJump={4} afterJump={5}",
                name, steady, fading, again, beforeJump, afterJump));
            InGameAssert.IsTrue(steady > 0 && fading > 0, name + ": the fade before the restart, " + fading.ToString(IC) + " of " + steady.ToString(IC));
            InGameAssert.IsTrue(again > steady * 0.4f, name + ": a restart in the fade must burn on, " + again.ToString(IC) + " of " + steady.ToString(IC));
            InGameAssert.IsTrue(beforeJump > 0, name + ": nothing was fading before the jump");
            InGameAssert.AreEqual(0, afterJump, name + ": a jump of the clock must clear the fade");
        }

        // =====================================================================================
        // both sides
        // =====================================================================================

        private static List<ParticleSystem> GhostSystems(GhostPlaybackState state)
        {
            var systems = new List<ParticleSystem>();
            if (state.engineInfos != null) foreach (EngineGhostInfo e in state.engineInfos.Values) systems.AddRange(e.particleSystems);
            if (state.rcsInfos != null) foreach (RcsGhostInfo r in state.rcsInfos.Values) systems.AddRange(r.particleSystems);
            return systems;
        }

        /// <summary>One frame of the recorder's own engine and thruster reads, replayed at once.</summary>
        private static Action Recorder(Vessel real, GhostCoOrbitalRig.LiveGhost ghost)
        {
            var sets = new PartTrackingSets();
            var still = new Dictionary<ulong, EngineThrottleStill>();
            var frames = new Dictionary<ulong, int>();
            var engines = FlightRecorder.CacheEngineModules(real);
            var thrusters = FlightRecorder.CacheRcsModules(real);
            List<PartEvent> events = ghost.Recording.PartEvents;
            return () =>
            {
                double ut = Planetarium.GetUniversalTime();
                foreach ((Part p, ModuleEngines e, int index) in engines)
                    FlightRecorder.CheckEngineTransition(FlightRecorder.EncodeEngineKey(p.persistentId, index),
                        p.persistentId, index, p.partInfo.name,
                        FlightRecorder.ShouldRecordEngineAsIgnited(e.EngineIgnited, e.isOperational, e.finalThrust),
                        FlightRecorder.ComputeRecordedEnginePower(e.currentThrottle, e.finalThrust, e.maxThrust),
                        sets.activeEngineKeys, sets.lastThrottle, ut, events, still);
                foreach ((Part p, ModuleRCS r, int index) in thrusters)
                    FlightRecorder.ProcessRcsDebounce(FlightRecorder.EncodeEngineKey(p.persistentId, index),
                        p.persistentId, index, p.partInfo.name, r.rcs_active && r.rcsEnabled, r.thrustForces, r.thrusterPower,
                        ut, frames, sets.activeRcsKeys, sets.lastRcsThrottle, events, sets.rcsNozzleStates);
                LightModGhostTests.Place(ghost, real);
                Replay(ghost, ut);
            };
        }

        /// <summary>One visible frame of the replay: the events, then the frame's own FX steps.</summary>
        private static void Replay(GhostCoOrbitalRig.LiveGhost ghost, double ut)
        {
            GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State);
            GhostPlaybackEngine.ApplyUnsuppressedFxRestore(ghost.State, false);
        }

        /// <summary>Fires every engine, or the thrusters in a direction they can push; the input to take off again.</summary>
        private static FlightInputCallback Fire(Vessel real)
        {
            foreach (ModuleEngines engine in real.FindPartModulesImplementing<ModuleEngines>()) engine.Activate();
            ModuleRCS rcs = real.FindPartModuleImplementing<ModuleRCS>();
            if (rcs == null) return null;
            Transform frame = real.ReferenceTransform != null ? real.ReferenceTransform : real.rootPart.transform;
            var nozzles = new List<PartParityRcsThruster>();
            foreach (Transform t in rcs.thrusterTransforms)
            {
                Vector3 axis = Quaternion.Inverse(frame.rotation) * (rcs.useZaxis ? t.forward : t.up);
                nozzles.Add(new PartParityRcsThruster
                {
                    Axis = new double[] { axis.x, axis.y, axis.z }, Active = t.gameObject.activeInHierarchy,
                });
            }
            var choice = PartParityFxRules.ChooseRcsInput(nozzles, rcs.enableX, rcs.enableY, rcs.enableZ);
            InGameAssert.IsNotNull(choice, "no direction fires " + rcs.part.partInfo.name);
            double[] ctrl = PartParityFxRules.RcsCtrlStateFor(choice.Direction);
            FlightInputCallback push = st => { st.X = (float)ctrl[0]; st.Y = (float)ctrl[1]; st.Z = (float)ctrl[2]; };
            real.OnPreAutopilotUpdate += push;
            real.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
            return push;
        }

        private static void Cease(Vessel real)
        {
            foreach (ModuleEngines engine in real.FindPartModulesImplementing<ModuleEngines>()) engine.Shutdown();
            real.ActionGroups.SetGroup(KSPActionGroup.RCS, false);
        }

        /// <summary>Writes the recorded switch of the ghost's engine or thruster at this moment.</summary>
        private static void Switch(GhostCoOrbitalRig.LiveGhost ghost, bool on)
        {
            double ut = Planetarium.GetUniversalTime();
            List<PartEvent> events = ghost.Recording.PartEvents;
            if (ghost.State.engineInfos != null)
                foreach (EngineGhostInfo e in ghost.State.engineInfos.Values)
                    events.Add(new PartEvent
                    {
                        ut = ut, partPersistentId = e.partPersistentId, moduleIndex = e.moduleIndex, value = on ? 1f : 0f,
                        eventType = on ? PartEventType.EngineIgnited : PartEventType.EngineShutdown,
                    });
            if (ghost.State.rcsInfos != null)
                foreach (RcsGhostInfo r in ghost.State.rcsInfos.Values)
                    events.Add(new PartEvent
                    {
                        ut = ut, partPersistentId = r.partPersistentId, moduleIndex = r.moduleIndex, value = on ? 1f : 0f,
                        eventType = on ? PartEventType.RCSActivated : PartEventType.RCSStopped,
                    });
        }

        /// <summary>The frame on the screen now, real on the left and ghost on the right, in Screenshots.</summary>
        private static void Picture(string label)
        {
            InGameAssert.IsTrue(TestCommandCaptureScreenshot.IsValidLabel(label), "not a picture name: " + label);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, TestCommandCaptureScreenshot.ScreenshotsDirName);
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, TestCommandCaptureScreenshot.FileNameFor(label));
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
        }
    }
}
