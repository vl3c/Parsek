using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The parts a mod module moves by code (<see cref="ModPoseRow"/>, todos FIRESPITTER-WINGS and
    /// STARSHIP-EXPANSION-REPLAY), over EVERY
    /// loaded part that carries one: the ghost stands where the module's own formula puts the real part.
    /// The formulas here are written out per module, not read from the table.
    /// </summary>
    public class ModPartPoseGhostTests
    {
        private const string Category = "ModPartPoses";
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <summary>One pose of one part, on one side of the ship.</summary>
        private sealed class PoseCase
        {
            internal Part Prefab;
            internal PartModule Module;
            internal ModPartModuleRow Row;
            internal int Slot;
            internal int Ordinal;
            internal bool Left;
            internal string What => string.Format(Ic, "{0} {1}{2}",
                Prefab.partInfo.name, Row.poses[Slot].targetField, Left ? " left" : "");
        }

        private static List<PoseCase> Cases()
        {
            var cases = new List<PoseCase>();
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                Part prefab = ap?.partPrefab;
                if (prefab?.Modules == null) continue;
                List<string> names = ModPartModulePoll.ModuleNames(prefab);
                for (int m = 0; m < names.Count; m++)
                {
                    if (!ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Pose, out ModPartModuleRow row)) continue;
                    for (int i = 0; i < row.poses.Length; i++)
                    {
                        // A shipyard's frames move nothing (UsiMotionGhostTests); a balloon, a lab's arm, a docking tube's head and
                        // the choices of a part's own menu and Wild Blue's joints and dishes have cells of their own (KerBalloonGhostTests,
                        // MepLabGhostTests, FlexoTubeGhostTests, FelineRoverGhostTests, WildBlueMotionGhostTests).
                        if (row.poses[i].kind == ModPoseKind.ShowFrom || row.poses[i].kind == ModPoseKind.Balloon
                            || row.poses[i].kind == ModPoseKind.ClipPair || row.poses[i].kind == ModPoseKind.LabArm
                            || row.poses[i].IsChoice || row.poses[i].kind == ModPoseKind.Shift || row.poses[i].kind == ModPoseKind.Dish
                            || row.poses[i].kind == ModPoseKind.Bubble
                            || row.poses[i].standField != null
                            || !ModPartPoses.HasPose(row.poses[i], prefab.Modules[m])) continue;
                        for (int side = 0; side < (row.poses[i].leftFlag != null ? 2 : 1); side++)
                            cases.Add(new PoseCase
                            {
                                Prefab = prefab, Module = prefab.Modules[m], Row = row, Slot = i, Left = side == 1,
                                Ordinal = ModPartPoses.FirstOrdinal(names, m) + i,
                            });
                    }
                }
            }
            if (cases.Count == 0) InGameAssert.Skip("no loaded part is moved by one of the listed modules");
            return cases;
        }

        /// <summary>The cases that stand somewhere: a recorded speed is no place.</summary>
        private static bool Stands(PoseCase c) => c.Row.poses[c.Slot].kind != ModPoseKind.ClipSpeed;

        private static Recording FixtureOf(PoseCase c, double t0)
        {
            ModPoseRow pose = c.Row.poses[c.Slot];
            return pose.leftFlag == null
                ? Fixture(c.Prefab, t0)
                : Fixture(c.Prefab, t0,
                    (c.Row.moduleName, pose.leftKnownFlag, "True"),
                    (c.Row.moduleName, pose.leftFlag, c.Left ? "True" : "False"));
        }

        private static ModPoseGhostInfo PoseOf(GhostPlaybackState state, PoseCase c)
            => state.synthesizedMotionInfos?.modPoses?.Find(p => p.ordinal == c.Ordinal);

        private static Transform Named(PoseCase c, string field)
        {
            string name = ModPartMember.ReadText(c.Module, field);
            return string.IsNullOrEmpty(name) ? null : c.Prefab.FindModelTransform(name);
        }

        /// <summary>Where the real module puts its transform for a target (Firespitter 7.17, decompiled; Ferram, from its source).</summary>
        private static (Vector3 pos, Quaternion rot) Expected(PoseCase c, float target)
        {
            switch (c.Row.moduleName + "." + c.Row.poses[c.Slot].targetField)
            {
                case "FSwing.flapTarget":
                {
                    Transform flap = Named(c, "flapName");
                    ModPartMember.TryReadVector(c.Module, "controlSurfaceAxis", out Vector3 axis);
                    return (flap.localPosition, Quaternion.Euler(
                        Named(c, "controlSurfaceName").localRotation.eulerAngles + axis * (c.Left ? -target : target)));
                }
                case "FSwing.leadingEdgeExtended":
                {
                    string half = c.Left && Named(c, "leadingEdgeBottomName") != null ? "Bottom" : "Top";
                    Transform slat = Named(c, "leadingEdge" + half + "Name");
                    Transform from = Named(c, "leadingEdge" + half + "RetractedName");
                    Transform to = Named(c, "leadingEdge" + half + "ExtendedName");
                    return (Vector3.Lerp(from.localPosition, to.localPosition, target), slat.localRotation);
                }
                case "FSairBrake.targetAngle":
                {
                    Transform brake = Named(c, "targetPartObject");
                    return (brake.localPosition, brake.localRotation * Quaternion.Euler(-target, 0f, 0f));
                }
                case "FSVTOLrotator.targetAngle":
                    return (Named(c, "targetPartObject").localPosition, Quaternion.Euler(-target, 0f, 0f));
                case "ModuleSEPControlSurface.deployAngle":
                {
                    Transform flap = Named(c, "transformName");
                    ModPartMember.TryReadRange(c.Module, "ctrlSurfaceRange", out Vector2 range);
                    return (flap.localPosition, Quaternion.AngleAxis(
                        Mathf.Clamp(target, range.x, range.y), Vector3.right) * flap.localRotation);
                }
                case "FARControllableSurface.AoAdesiredFlap":
                {
                    // Ferram Aerospace Research 0.17, DeflectionAnimation.
                    Transform surface = Named(c, "transformName");
                    ModPartMember.TryReadFloat(c.Module, "ctrlSurfFrac", out float share);
                    float angle = target * share * Mathf.Deg2Rad;
                    var normal = new Vector3(0f, Mathf.Sin(angle), Mathf.Cos(angle));
                    bool flip = Vector3.Dot(surface.right, c.Prefab.transform.right) <= 0f;
                    return (surface.localPosition, surface.localRotation * (flip
                        ? Quaternion.FromToRotation(normal, Vector3.forward) : Quaternion.FromToRotation(Vector3.forward, normal)));
                }
                case "WBIAquaticEngine.isReverseThrust":
                {
                    // Sunk Works Maritime 1.4.4, reverseThrustTransform: Rotate(0, 180, 0) in the transform's own frame.
                    Transform thrust = Named(c, "thrustVectorTransformName");
                    return (thrust.localPosition, thrust.localRotation * Quaternion.AngleAxis(180f * target, Vector3.up));
                }
                default:
                    InGameAssert.Fail(c.What + ": no formula in this test for " + c.Row.moduleName);
                    return default((Vector3, Quaternion));
            }
        }

        /// <summary>How far a transform stands from a pose: centimetres plus degrees.</summary>
        private static float Distance(Transform at, (Vector3 pos, Quaternion rot) pose)
            => (at.localPosition - pose.pos).magnitude * 100f + Quaternion.Angle(at.localRotation, pose.rot);

        /// <summary>The target that means a tower clip's end (Starship Launch Expansion 0.5, its source).</summary>
        private static float ClipEnd(PoseCase c)
            => ModPartPoses.ReadFlag(c.Module, "ConvertUnits")
                && ModPartMember.TryReadFloat(c.Module, "MaxExtension", out float end) ? end : 100f;

        /// <summary>How far the ghost stands from where the real part does. A clip: the piece that is furthest
        /// off, against the game's own animation on a copy of the model.</summary>
        private static float Off(PoseCase c, ModPoseGhostInfo p, float target)
        {
            if (p.limitClip == null) return Distance(p.transform, Expected(c, target));
            GameObject copy = UnityEngine.Object.Instantiate(c.Prefab.FindModelTransform("model").gameObject);
            try
            {
                copy.SetActive(true);
                string clip = ModPartMember.ReadText(c.Module, "AnimationName");
                foreach (Animation animation in copy.GetComponentsInChildren<Animation>(true))
                {
                    AnimationState state = animation[clip];
                    if (state == null) continue;
                    animation.Stop();
                    state.wrapMode = WrapMode.ClampForever;
                    state.enabled = true;
                    state.weight = 1f;
                    state.normalizedTime = target / ClipEnd(c);
                    animation.Sample();
                }
                var real = new Dictionary<string, Transform>();
                foreach (Transform t in copy.GetComponentsInChildren<Transform>(true)) real[t.name] = t;
                float worst = 0f;
                foreach (ModClipTransform piece in p.limitClip.transforms)
                    if (real.TryGetValue(piece.t.name, out Transform there))
                        worst = Math.Max(worst, Distance(piece.t, (there.localPosition, there.localRotation)));
                return worst;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        private static void RunAll(string what, Func<PoseCase, string> check)
        {
            var wrong = new List<string>();
            List<PoseCase> cases = Cases();
            foreach (PoseCase c in cases)
            {
                string problem = check(c);
                ParsekLog.Info("TestRunner", $"ModPartPoses {what}: {c.What} {problem ?? "ok"}");
                if (problem != null) wrong.Add(c.What + ": " + problem);
            }
            InGameAssert.IsTrue(wrong.Count == 0, string.Format(Ic, "{0}: {1} of {2} are wrong, first {3}",
                what, wrong.Count, cases.Count, wrong.Count > 0 ? wrong[0] : ""));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every member the pose rows name exists on the loaded module, so no optional half is dropped in silence")]
        public void EveryNamedMemberExists()
            => RunAll("members", c =>
            {
                ModPoseRow pose = c.Row.poses[c.Slot];
                foreach (FieldInfo f in typeof(ModPoseRow).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                {
                    if (f.FieldType != typeof(string) || !(f.GetValue(pose) is string member)) continue;
                    if (ModPartMember.Resolve(c.Module, member) == null) return f.Name + " names no member '" + member + "'";
                }
                return null;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every flap, slat, air brake, tilting engine and tower arm runs to each recorded target and back, on both sides of the ship, where the module's own formula puts it")]
        public void EveryPoseFollowsItsEvents()
            => RunAll("motion", c =>
            {
                double t0 = Planetarium.GetUniversalTime();
                if (!Stands(c)) return null;
                bool slides = c.Row.poses[c.Slot].kind == ModPoseKind.Slide;
                bool clip = c.Row.poses[c.Slot].kind == ModPoseKind.LimitClip;
                float first = slides ? 1f : 30f, second = slides ? 0f : -20f, third = slides ? 1f : 40f;
                if (clip)
                {
                    first = ClipEnd(c) * 0.4f;
                    second = ClipEnd(c) * 0.1f;
                    third = ClipEnd(c);
                }
                // A ghost's clip goes straight between ten samples a second.
                float allowed = clip ? 2f : 0.1f;
                Recording rec = FixtureOf(c, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.ModulePoseSet, first, c.Ordinal);
                AddEvent(rec, t0 + 200.0, PartEventType.ModulePoseSet, second, c.Ordinal);
                AddEvent(rec, t0 + 300.0, PartEventType.ModulePoseSet, third, c.Ordinal);
                AddEvent(rec, t0 + 400.0, PartEventType.ModulePoseSet, 0f, c.Ordinal);
                string problem = null;
                WithGhost(rec, state =>
                {
                    ModPoseGhostInfo p = PoseOf(state, c);
                    if (p?.transform == null)
                    {
                        problem = "no pose on the ghost";
                        return;
                    }
                    void At(double after, float target)
                    {
                        Play(rec, state, t0 + after);
                        float off = Off(c, p, target);
                        if (problem == null && off > allowed)
                            problem = string.Format(Ic, "off by {0:F3} at +{1:F1}s for target {2:F0}", off, after, target);
                    }
                    At(99.0, 0f);
                    Play(rec, state, t0 + 100.0);
                    Play(rec, state, t0 + 100.0 + first * 0.5 / p.unitsPerSecond);
                    if (problem == null && (Off(c, p, 0f) < 0.5f || Off(c, p, first) < 0.5f)) problem = "it does not run there, it jumps or waits";
                    At(199.0, first);
                    At(299.0, second);
                    At(399.0, third);
                    At(499.0, 0f);
                });
                return problem;
            });

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "An engine that tilts takes its thrust direction and every flame of its ghost along")]
        public void AnEngineTiltsWithItsFlames()
            => RunAll("flames", c =>
            {
                ModuleEngines engine = c.Prefab.FindModuleImplementing<ModuleEngines>();
                if (c.Row.moduleName != "FSVTOLrotator" || engine == null) return null;
                Transform thrust = c.Prefab.FindModelTransform(engine.thrustVectorTransformName);
                if (thrust == null || !thrust.IsChildOf(Named(c, "targetPartObject")))
                    return "the real part's thrust does not tilt with it";
                double t0 = Planetarium.GetUniversalTime();
                Recording rec = FixtureOf(c, t0);
                AddEvent(rec, t0 + 100.0, PartEventType.ModulePoseSet, 90f, c.Ordinal);
                string problem = null;
                int flames = 0;
                WithGhost(rec, state =>
                {
                    Transform root = state.ghost.transform;
                    var before = new Dictionary<ParticleSystem, Vector3>();
                    foreach (EngineGhostInfo info in (IEnumerable<EngineGhostInfo>)state.engineInfos?.Values ?? new EngineGhostInfo[0])
                        foreach (ParticleSystem flame in info.particleSystems)
                            if (flame != null) before[flame] = root.InverseTransformDirection(flame.transform.forward);
                    Play(rec, state, t0 + 99.0);
                    ModPoseGhostInfo p = PoseOf(state, c);
                    if (p?.transform == null)
                    {
                        problem = "no pose on the ghost";
                        return;
                    }
                    Quaternion rest = Quaternion.Inverse(root.rotation) * p.transform.rotation;
                    Play(rec, state, t0 + 100.0);
                    Play(rec, state, t0 + 150.0);
                    Quaternion turn = Quaternion.Inverse(root.rotation) * p.transform.rotation * Quaternion.Inverse(rest);
                    foreach (var flame in before)
                    {
                        flames++;
                        float off = Vector3.Angle(turn * flame.Value, root.InverseTransformDirection(flame.Key.transform.forward));
                        if (off > 1f) problem = string.Format(Ic, "'{0}' points {1:F0} deg off the tilt", flame.Key.name, off);
                    }
                });
                ParsekLog.Info("TestRunner", string.Format(Ic, "ModPartPoses flames: {0} checked={1}", c.What, flames));
                return problem;
            });
    }
}
