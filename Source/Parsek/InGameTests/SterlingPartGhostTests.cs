using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;
using static Parsek.InGameTests.PartPackGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Sterling Systems, Modular Launch Pads and ReStock's converters on ghosts (todo
    /// STERLING-AND-SMALL-PACKS): what the part ghost parity sweep does not do, on every loaded part.
    /// </summary>
    public class SterlingPartGhostTests
    {
        private const string Category = "SterlingParts";
        private const string StagedClip = "ModuleStagedAnimation";

        private static readonly string[] TwoWayModules =
        {
            GhostVisualBuilder.TwoWaySolarPanelModuleName, GhostVisualBuilder.TwoWayRadiatorModuleName,
        };

        private static bool IsSterling(Part prefab)
            => prefab.partInfo.partUrl?.StartsWith("SterlingSystems/", StringComparison.Ordinal) ?? false;

        private static string F(double value) => value.ToString("F2", CultureInfo.InvariantCulture);

        internal static List<Color> ColorsOf(ModClipGhostInfo clip)
            => clip.colors.ConvertAll(c => c.material.GetColor(c.property));

        internal static float MostChanged(List<Color> a, List<Color> b)
        {
            float most = 0f;
            for (int i = 0; i < a.Count && i < b.Count; i++)
                for (int k = 0; k < 4; k++) most = Mathf.Max(most, Mathf.Abs(a[i][k] - b[i][k]));
            return most;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every launch pad arm and hold-down that StagedAnimation moves moves on its own event")]
        public void EveryLaunchPadArmMoves() => OnEveryPart("staged clips", new[] { StagedClip }, ClipProblem, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every ReStock converter unfolds when it starts, runs, and stands as before once it has folded")]
        public void EveryReStockConverterUnfoldsRunsAndFolds()
            => OnEveryPart("ReStock converters", new[] { GhostVisualBuilder.RestockConverterModuleName }, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.ConverterActivated);
                AddEvent(rec, t0 + 300.0, PartEventType.ConverterDeactivated);
                string problem = null;
                WithGhost(rec, state =>
                {
                    List<ConverterClipGhostInfo> found = state.synthesizedMotionInfos?.converterClips;
                    if (found == null || found.Count == 0)
                    {
                        problem = "no converter clips on the ghost";
                        return;
                    }
                    ConverterClipGhostInfo c = found[0];
                    Play(rec, state, t0 + 99.0);
                    Dictionary<Transform, (Vector3 pos, Quaternion rot, Vector3 scale)> folded = Poses(state);
                    List<Color> dark = c.unfold != null ? ColorsOf(c.unfold) : new List<Color>();
                    if (c.unfold != null)
                    {
                        Play(rec, state, t0 + 101.0 + c.unfoldSeconds);
                        if (MovedSince(folded) == 0 && MostChanged(dark, ColorsOf(c.unfold)) < 0.01f)
                            problem = "it starts and nothing moves or lights up";
                    }
                    if (c.run != null)
                    {
                        double runs = t0 + 110.0 + c.unfoldSeconds;
                        Play(rec, state, runs);
                        Dictionary<Transform, (Vector3, Quaternion, Vector3)> before = Poses(state);
                        List<Color> lit = ColorsOf(c.run);
                        bool changes = false;
                        for (int i = 1; i < 8 && !changes; i++)
                        {
                            Play(rec, state, runs + c.run.seconds * i / 8.0);
                            changes = MovedSince(before) > 0 || MostChanged(lit, ColorsOf(c.run)) > 0.01f;
                        }
                        if (!changes) problem = "running, it stands still";
                    }
                    Play(rec, state, t0 + 480.0);
                    if (c.unfold == null) return;
                    foreach (ModClipTransform moved in c.unfold.transforms)
                        if (moved.t != null && folded.TryGetValue(moved.t, out var was)
                            && ((moved.t.localPosition - was.pos).magnitude > 1e-3f
                                || Quaternion.Angle(moved.t.localRotation, was.rot) > 0.5f))
                            problem = moved.t.name + " does not fold back";
                    if (MostChanged(dark, ColorsOf(c.unfold)) > 0.02f) problem = "stopped, it still glows";
                });
                return problem;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Sterling Systems fuel cell and excavator whose running clip is a glow pulses while it runs, not before")]
        public void EveryFuelCellPulses()
        {
            int pulsing = 0;
            OnEveryPart("pulses", new[] { "ModuleAnimationGroup" }, prefab =>
            {
                if (!IsSterling(prefab)) return null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended);
                AddEvent(rec, t0 + 200.0, PartEventType.ConverterActivated);
                string problem = null;
                WithGhost(rec, state =>
                {
                    ConverterLoopGhostInfo loop = state.synthesizedMotionInfos?.converterLoops?.Find(l => l.colorClip != null);
                    if (loop == null) return;
                    pulsing++;
                    float Pulse(double from)
                    {
                        Play(rec, state, from);
                        List<Color> first = ColorsOf(loop.colorClip);
                        float most = 0f;
                        for (int i = 1; i < 12; i++)
                        {
                            Play(rec, state, from + loop.clipLengthSeconds * i / 12.0);
                            most = Mathf.Max(most, MostChanged(first, ColorsOf(loop.colorClip)));
                        }
                        return most;
                    }
                    float before = Pulse(t0 + 1.0), running = Pulse(t0 + 210.0);
                    if (before > 0.01f) problem = "it pulses before it runs";
                    if (running < 0.01f) problem = "running, it does not pulse";
                });
                return problem;
            }, Category);
            ParsekLog.Info("TestRunner", $"SterlingParts pulses: {pulsing} parts pulse");
            InGameAssert.IsTrue(pulsing > 0, "no Sterling Systems part has a pulse on its ghost");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Sterling Systems antenna lights up or folds out on its event")]
        public void EveryAntennaShowsThatItIsOn()
            => OnEveryPart("antennas", new[] { "ModuleDeployableAntenna" }, prefab =>
            {
                if (!IsSterling(prefab)) return null;
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.DeployableExtended);
                string problem = null;
                WithGhost(rec, state =>
                {
                    DeployableGhostInfo info = null;
                    state.deployableInfos?.TryGetValue(PartPid, out info);
                    if (info == null)
                    {
                        problem = "no clip on the ghost";
                        return;
                    }
                    List<Color> Lamps() => (info.colors ?? new List<DeployableColorState>())
                        .ConvertAll(c => c.material.GetColor(c.property));
                    Play(rec, state, t0 + 1.0);
                    Dictionary<Transform, (Vector3, Quaternion, Vector3)> off = Poses(state);
                    List<Color> dark = Lamps();
                    Play(rec, state, t0 + 400.0);
                    if (MovedSince(off) == 0 && MostChanged(dark, Lamps()) < 0.01f) problem = "on, it looks as it did off";
                });
                return problem;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every Sterling Systems two-way panel and radiator tilts to the height its target stands at")]
        public void EveryTwoWayPanelTilts()
            => OnEveryPart("two-way panels", TwoWayModules, prefab =>
            {
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = Fixture(prefab, t0);
                AddEvent(rec, t0 + 10.0, PartEventType.DeployableExtended);
                string problem = null;
                WithGhost(rec, state =>
                {
                    SunTrackingGhostInfo tracker = state.synthesizedMotionInfos?.sunTrackers?.Find(s => s.pitch != null);
                    if (tracker == null)
                    {
                        problem = "no two-way tracker on the ghost";
                        return;
                    }
                    // The part's base points 50 degrees off the Sun, so the Sun stands 40 degrees high.
                    Transform root = state.ghost.transform;
                    Vector3 toSun = ((Vector3)(Planetarium.fetch.Sun.position - (Vector3d)root.position)).normalized;
                    Vector3 side = Vector3.Cross(toSun, Mathf.Abs(toSun.x) < 0.7f ? Vector3.right : Vector3.up).normalized;
                    root.rotation = Quaternion.AngleAxis(50f, side) * Quaternion.FromToRotation(Vector3.up, toSun);
                    for (double at = 0.0; at < 160.0; at += 0.5) Play(rec, state, t0 + at);
                    SunPitchGhostInfo p = tracker.pitch;
                    Vector3 local = tracker.pivotTransform.InverseTransformDirection(toSun);
                    float aim = GhostPlaybackLogic.SunPitchTargetDegrees(
                        p, local.y, Mathf.Sqrt(local.x * local.x + local.z * local.z));
                    float stands = Quaternion.Angle(p.deployedRotation, p.pivot.localRotation);
                    ParsekLog.Info("TestRunner", $"SterlingParts tilt: {prefab.partInfo.name} high={F(local.y)} "
                        + $"aim={F(aim)} stands={F(stands)} {GhostPlaybackLogic.DescribeSunTrackingState(state, tracker)}");
                    if (!p.tilting) problem = "it does not tilt";
                    else if (Mathf.Abs(stands - Mathf.Abs(aim)) > 1.5f) problem = $"it stands at {F(stands)} degrees, not at {F(aim)}";
                });
                return problem;
            }, Category);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every engine whose B9 choice names a flame of its own (Impulse Party's colours) burns with it on its ghost")]
        public void EveryChosenFlameIsOnTheGhost()
        {
            int choices = 0;
            OnEveryPart("chosen flames", new[] { GhostB9Subtypes.ModuleName }, prefab =>
            {
                ConfigNode config = prefab.partInfo.partConfig, effects = config.GetNode("EFFECTS");
                if (effects == null || WaterfallCompat.PartHasWaterfallModule(prefab)) return null;
                foreach (ConfigNode b9 in config.GetNodes("MODULE"))
                {
                    if (b9.GetValue("name") != GhostB9Subtypes.ModuleName) continue;
                    foreach (ConfigNode subtype in b9.GetNodes(GhostB9Subtypes.SubtypeNodeName))
                        foreach (ConfigNode rule in subtype.GetNodes("MODULE"))
                        {
                            string group = rule.GetNode("DATA")?.GetValue(GhostB9Subtypes.RunningEffectKey);
                            ConfigNode flame = group == null ? null : effects.GetNode(group);
                            if (rule.GetNode("IDENTIFIER")?.GetValue("name") != GhostB9Subtypes.EngineFxModuleName
                                || flame == null || !flame.HasNode("MODEL_MULTI_PARTICLE")) continue;
                            choices++;
                            string name = subtype.GetValue("name");
                            int rules = 0;
                            WithGhost(Fixture(prefab, Planetarium.GetUniversalTime(),
                                (GhostB9Subtypes.ModuleName, GhostB9Subtypes.ModuleIdKey, b9.GetValue(GhostB9Subtypes.ModuleIdKey)),
                                (GhostB9Subtypes.ModuleName, GhostB9Subtypes.SubtypeKey, name)), state =>
                            {
                                foreach (EngineGhostInfo info in state.engineInfos.Values)
                                    if (info.effectNames.running == group)
                                        rules += info.fxRules.FindAll(r => r.channel == GhostEngineFxPower.ResolveChannel(group,
                                            info.effectNames.power, info.effectNames.running, info.effectNames.spool)).Count;
                            });
                            ParsekLog.Info("TestRunner", $"SterlingParts flame: {prefab.partInfo.name} {name} group={group} rules={rules}");
                            if (rules == 0) return name + ": its flame '" + group + "' is not on the ghost";
                        }
                }
                return null;
            }, Category);
            if (choices == 0) InGameAssert.Skip("no loaded engine has a B9 choice with a running effect of its own");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every field and button Parsek reads from these mods' modules is on the module, so none is dropped in silence")]
        public void EveryFieldParsekReadsIsThere()
        {
            // Not asked for: pitchAngleMultiplier, pitchAngleOffset and pitchMinWhenBelowHorizon, which are in
            // the mod's source but not yet in its 0.7 release; without them the ghost tilts as 0.7 does.
            var tilt = new[]
            {
                "pitchPivotName", "pitchRotationAxis", "pitchAngleSign", "pitchMin", "pitchMax",
                "pitchTrackSpeed", "trackYawBeforePitch", "yawAlignThreshold",
            };
            var converter = new[]
            {
                "deployAnimationName", "activeAnimationName", "retractAnimationName", "waitForComplete",
                "deploySpeed", "retractSpeed",
            };
            var staged = new List<string> { StagedClip };
            var modules = new List<string>(TwoWayModules) { StagedClip, GhostVisualBuilder.RestockConverterModuleName };
            OnEveryPart("fields", modules.ToArray(), prefab =>
            {
                foreach (PartModule module in prefab.Modules)
                {
                    if (module == null || module.moduleName == StagedClip || !modules.Contains(module.moduleName)) continue;
                    string missing = MissingField(module,
                        module.moduleName == GhostVisualBuilder.RestockConverterModuleName ? converter : tilt);
                    if (missing != null) return missing;
                }
                return RowFieldProblem(prefab, staged);
            }, Category);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A mod's heat, stored charge and free intake gas are no supply cargo; fuel, ore and sea water are")]
        public void EnergiesAreNoCargo()
        {
            if (PartResourceLibrary.Instance?.GetDefinition("ThermalPower") == null)
                InGameAssert.Skip("neither Sterling Systems nor Community Resource Pack is installed");
            var energies = new List<string>();
            foreach (PartResourceDefinition definition in PartResourceLibrary.Instance.resourceDefinitions)
                if (EnergyResources.IsNeverCargo(definition.name)) energies.Add(definition.name);
            ParsekLog.Info("TestRunner", "SterlingParts energies: " + string.Join(", ", energies.ToArray()));
            foreach (string name in new[] { "ElectricCharge", "ThermalPower", "MagneticCharge" })
                InGameAssert.IsTrue(energies.Contains(name), name + " counts as cargo");
            foreach (string name in new[] { "LiquidFuel", "Oxidizer", "MonoPropellant", "XenonGas", "Ore", "SolidFuel", "Ablator", "FissileFuel" })
                InGameAssert.IsFalse(energies.Contains(name), name + " is no longer cargo");
            // Community Resource Pack with Rational Resources: every scoop holds the free gas and the priced sea water.
            if (PartResourceLibrary.Instance.GetDefinition("IntakeAtm") != null)
                InGameAssert.IsTrue(energies.Contains("IntakeAtm"), "the free gas an intake scoops counts as cargo");
            if (PartResourceLibrary.Instance.GetDefinition("IntakeLqd") != null)
                InGameAssert.IsFalse(energies.Contains("IntakeLqd"), "sea water, which has a price, is no longer cargo");
        }
    }
}
