using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The USI Exploration Pack's, Karbonite's and Kerbal Foundries' own modules on ghosts (todo
    /// USI-FOUNDRIES-PARTS), on every loaded part that carries them.
    /// </summary>
    public class UsiPartGhostTests
    {
        private const string Category = "UsiParts";

        private static readonly string[] ClipModules = { "ModuleAirbag", "FloaterModule", "LifeBoat", "USIAnimation", "ModuleAnimatedDecoupler" };

        private static readonly string[] WheelModules = { KspWheelModule.BaseModuleName };

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every USI airbag, float, life boat, landing frame and payload fairing moves its part on its own event")]
        public void EveryInflatableMovesItsPart() => OnEveryPart("usi clips", ClipModules, ClipProblem);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every KSPWheel leg and landing gear folds out on its event, over its own time, and stands")]
        public void EveryFoldingWheelFoldsOut()
            => OnEveryPart("wheel folds", new[] { KspWheelModule.DeploymentModuleName, KspWheelModule.GearModuleName }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0, (KspWheelModule.BaseModuleName, KspWheelModule.StateField, "RETRACTED"));
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended, midx: ModPartModulePoll.ModuleNames(prefab)
                    .IndexOf(KspWheelModule.BaseModuleName));
                string problem = null;
                void Wrong(string what) => problem = problem == null ? what : problem + "; " + what;
                WithDrawnGhost(rec, state =>
                {
                    KspWheelPartGhostInfo part = WheelsOf(state);
                    if (part == null)
                    {
                        Wrong("no wheel part on the ghost");
                        return;
                    }
                    void Frame(double at)
                    {
                        Play(rec, state, t0 + at);
                        GhostPlaybackLogic.UpdateKspWheels(state, t0 + at, null);
                    }
                    Frame(99.0);
                    if (part.deployed || part.deployFraction != 0f) Wrong("it does not start folded");
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                    Frame(100.1);
                    if (part.deployed || !(part.deployFraction > 0f && part.deployFraction < 1f))
                        Wrong("a tenth of a second in it is at " + part.deployFraction.ToString("F2", CultureInfo.InvariantCulture));
                    Frame(130.0);
                    if (!part.deployed) Wrong("it never stands");
                    if (MovedSince(before) == 0) Wrong("the event moves nothing");
                });
                return problem;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every KSPWheel wheel and belt runs with the ground, is pressed in on it, and stands still off it")]
        public void EveryWheelRunsWithTheGround()
            => OnEveryPart("wheels", WheelModules, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                SeedFoldedOut(rec, prefab, PartPid);
                string problem = null;
                void Wrong(string what) => problem = problem == null ? what : problem + "; " + what;
                WithDrawnGhost(rec, state =>
                {
                    KspWheelPartGhostInfo part = WheelsOf(state);
                    if (part == null)
                    {
                        Wrong("no wheel part on the ghost");
                        return;
                    }
                    KspWheelSpec spec = KspWheelSpec.Parse(prefab.partInfo.partConfig, null);
                    int belts = GhostVisualBuilder.KspWheelBeltMeshes(prefab.transform).Length > 0 ? spec.belts.Count : 0;
                    if (part.rollers.Count < spec.rollers.Count || part.belts.Count < belts
                        || part.struts.Count < spec.struts.Count || (spec.gear != null && part.gear == null))
                        Wrong($"found {part.rollers.Count} of {spec.rollers.Count} wheels, {part.belts.Count} of " +
                            $"{belts} belts, {part.struts.Count} of {spec.struts.Count} suspensions" +
                            (spec.gear != null && part.gear == null ? ", no gear" : ""));
                    Play(rec, state, t0);
                    StandOnTheGround(state, 7f);
                    Dictionary<Transform, (Vector3 pos, Quaternion rot, Vector3 scale)> before = null;
                    List<TrackSection> ground = OnTheGround(t0, t0 + 0.79);
                    for (int frame = 0; frame < 40; frame++)
                    {
                        if (frame == 37) before = Poses(state);
                        GhostPlaybackLogic.UpdateKspWheels(state, t0 + frame * 0.02, ground);
                    }
                    // A track lets some of its wheels hang over the ground, so one still wheel is one wrong.
                    foreach (KspWheelRoller roller in part.rollers)
                        if (Quaternion.Angle(before[roller.t].rot, roller.t.localRotation) < 0.5f)
                            Wrong(roller.t.name + " does not roll");
                    foreach (KspWheelBelt belt in part.belts)
                        if (belt.renderer.sharedMaterial.GetTextureOffset("_MainTex").x == 0f)
                            Wrong(belt.renderer.name + " does not run");
                    float pressed = state.synthesizedMotionInfos.kspWheels.compression;
                    if (part.springSum > 0f && !(pressed > 0f && pressed <= 1f))
                        Wrong("pressed in " + pressed.ToString("F2", CultureInfo.InvariantCulture));
                    // Past the section the ghost is in the air: nothing rolls, and the suspension hangs out again.
                    for (int frame = 40; frame < 80; frame++)
                        GhostPlaybackLogic.UpdateKspWheels(state, t0 + frame * 0.02, ground);
                    before = Poses(state);
                    for (int frame = 80; frame < 90; frame++)
                        GhostPlaybackLogic.UpdateKspWheels(state, t0 + frame * 0.02, ground);
                    if (MovedSince(before) != 0) Wrong("it still moves in the air");
                    ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                        "UsiParts wheels '{0}': rolling={1} steering={2} suspension={3} belts={4} gear={5} pressed={6:F2}",
                        prefab.partInfo.name, part.rollers.Count, part.steers.Count, part.struts.Count,
                        part.belts.Count, part.gear != null, pressed));
                });
                return problem;
            });

        private const int CostParts = 12;
        private const int CostFrames = 600;

        /// <summary>
        /// The frame time of a rover ghost with a dozen of one part, for every KSPWheel part and for every
        /// stock wheel, each through its own code. The numbers go to the log. The bound is a guard against
        /// a mistake, not a budget: one part must stay far below a tenth of a millisecond.
        /// </summary>
        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A rover ghost's KSPWheel parts cost a few microseconds a frame each, beside KSP's own wheels")]
        public void WheelsCostLittleBesideStockWheels()
        {
            var wheels = new List<(string name, double micros, int pieces)>();
            var stock = new List<(string name, double micros, int pieces)>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (ap?.partPrefab?.Modules == null || ap.partConfig == null) continue;
                bool ksp = KspWheelSpec.HasBase(ap.partConfig);
                if (!ksp && !ap.partPrefab.Modules.Contains("ModuleWheelSuspension")) continue;
                (double micros, int pieces) = MeasureRover(ap.partPrefab, ksp);
                if (pieces > 0) (ksp ? wheels : stock).Add((ap.name, micros, pieces));
            }
            if (wheels.Count == 0) InGameAssert.Skip("no loaded part carries " + KspWheelModule.BaseModuleName);
            Report("KSPWheel", wheels);
            Report("stock", stock);
            foreach (var (name, micros, _) in wheels)
                InGameAssert.IsTrue(micros < 100.0, string.Format(CultureInfo.InvariantCulture,
                    "{0} takes {1:F1} microseconds a frame", name, micros));
        }

        private static void Report(string kind, List<(string name, double micros, int pieces)> parts)
        {
            double sum = 0.0;
            parts.Sort((a, b) => b.micros.CompareTo(a.micros));
            foreach (var (name, micros, pieces) in parts)
            {
                sum += micros;
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "UsiParts wheel cost {0} '{1}': {2:F2} us per part and frame, {3} moving pieces", kind, name, micros, pieces));
            }
            ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                "UsiParts wheel cost {0}: parts={1} mean={2:F2} us most={3:F2} us", kind, parts.Count,
                parts.Count > 0 ? sum / parts.Count : 0.0, parts.Count > 0 ? parts[0].micros : 0.0));
        }

        /// <summary>Microseconds per part and frame of a dozen of the part driving a curve, and how many
        /// pieces of one part it drives.</summary>
        private static (double micros, int pieces) MeasureRover(Part prefab, bool ksp)
        {
            double t0 = Planetarium.GetUniversalTime();
            Recording rec = Fixture(prefab, t0);
            SeedFoldedOut(rec, prefab, PartPid);
            ConfigNode one = rec.GhostVisualSnapshot.GetNode("PART");
            for (uint i = 1; i < CostParts; i++)
            {
                ConfigNode copy = one.CreateCopy();
                copy.SetValue("persistentId", (PartPid + i).ToString(CultureInfo.InvariantCulture));
                copy.AddValue("position", (i * 2).ToString(CultureInfo.InvariantCulture) + ",0,0");
                rec.GhostVisualSnapshot.AddNode(copy);
                SeedFoldedOut(rec, prefab, PartPid + i);
            }
            double micros = 0.0;
            int pieces = 0;
            WithDrawnGhost(rec, state =>
            {
                Play(rec, state, t0);
                KspWheelGhostSet set = state.synthesizedMotionInfos?.kspWheels;
                if (ksp && set != null)
                    foreach (KspWheelPartGhostInfo part in set.parts)
                        pieces += part.rollers.Count + part.steers.Count + part.struts.Count + part.belts.Count
                            + (part.gear != null ? 1 : 0);
                else if (!ksp && state.roboticInfos != null)
                    pieces = state.roboticInfos.Count;
                pieces /= CostParts;
                if (pieces == 0) return;
                List<TrackSection> ground = OnTheGround(t0, t0 + 500.0);
                var watch = new Stopwatch();
                for (int frame = 0; frame < CostFrames + 50; frame++)
                {
                    StandOnTheGround(state, frame * 0.4f);
                    // The first frames compile and settle.
                    if (frame == 50) watch.Start();
                    if (ksp) GhostPlaybackLogic.UpdateKspWheels(state, t0 + frame * 0.02, ground);
                    else GhostPlaybackLogic.UpdateActiveRobotics(state, t0 + frame * 0.02, ground);
                }
                watch.Stop();
                // Wheels nobody drives cost nothing.
                InGameAssert.IsTrue(!ksp || set.compression > 0f, prefab.partInfo.name + " was measured without being driven");
                micros = watch.Elapsed.TotalMilliseconds * 1000.0 / CostFrames / CostParts;
            });
            return (micros, pieces);
        }

        /// <summary>A ghost is built switched off, and the wheels of one that is off are left alone.</summary>
        private static void WithDrawnGhost(Recording rec, Action<GhostPlaybackState> check)
            => WithGhost(rec, state =>
            {
                state.ghost.SetActive(true);
                check(state);
            });

        /// <summary>A folding wheel starts folded unless the recording's first event stands it out.</summary>
        private static void SeedFoldedOut(Recording rec, Part prefab, uint pid)
        {
            int wheel = ModPartModulePoll.ModuleNames(prefab).IndexOf(KspWheelModule.BaseModuleName);
            if (wheel < 0 || !KspWheelSpec.Parse(prefab.partInfo.partConfig, null).folds) return;
            rec.PartEvents.Add(new PartEvent
            {
                ut = rec.ExplicitStartUT, partPersistentId = pid, eventType = PartEventType.DeployableExtended,
                partName = rec.VesselName, moduleIndex = wheel,
            });
        }

        private static KspWheelPartGhostInfo WheelsOf(GhostPlaybackState state)
            => state.synthesizedMotionInfos?.kspWheels?.parts.Find(p => p.partPersistentId == PartPid);

        private static List<TrackSection> OnTheGround(double t0, double end) => new List<TrackSection>
        {
            new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile, startUT = t0 - 1.0, endUT = end,
            },
        };

        /// <summary>Upright at the scene's origin, heading as given, driving forward and a little
        /// sideways, so a wheel mounted either way round has some way to roll.</summary>
        private static void StandOnTheGround(GhostPlaybackState state, float heading)
        {
            CelestialBody body = FlightGlobals.ActiveVessel.mainBody;
            Transform ghost = state.ghost.transform;
            Vector3 up = ((Vector3)(ghost.position - body.position)).normalized;
            Vector3 forward = Vector3.Cross(up, Mathf.Abs(up.x) < 0.9f ? Vector3.right : Vector3.forward).normalized;
            ghost.rotation = Quaternion.AngleAxis(heading, up) * Quaternion.LookRotation(forward, up);
            state.lastInterpolatedBodyName = body.name;
            state.lastInterpolatedSurfaceVelocity = ghost.forward * 6f + ghost.right * 2f;
            state.lastInterpolatedSurfaceVelocitySource = GhostSurfaceVelocitySource.Positions;
        }
    }
}
