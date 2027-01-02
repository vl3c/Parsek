using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using WaveCase = Parsek.TestCommands.PartParitySweepRunner.WaveCase;

namespace Parsek.TestCommands
{
    /// <summary>How the sweep presses one pose of <see cref="ModPoseRow"/> on a live part: what the
    /// recorder's table does not need to know. Member names of the mod's own module.</summary>
    internal sealed class PartParityPosePress
    {
        internal string Module;

        /// <summary>With <see cref="Module"/>, names the row's pose (<see cref="ModPoseRow.targetField"/>).</summary>
        internal string TargetField;

        /// <summary>The module's own KSPAction, what an action group key does. Null for a target the player
        /// moves with a slider: the press writes it.</summary>
        internal string Action;

        /// <summary>One press moves the target by one step: pressed until the target stands still.</summary>
        internal bool Repeat;

        /// <summary>The config field with the target the press ends at; null for a flag (1).</summary>
        internal string EndField;
        /// <summary>The word a second press of the same pose adds to the case's name; null for the first.</summary>
        internal string Word;

        /// <summary>The module's own method that works the target out, for one that does it only in its next
        /// physics tick; called after the action.</summary>
        internal string Refresh;

        /// <summary>What <see cref="EndField"/> is multiplied by, or without that field the target
        /// itself.</summary>
        internal float EndValue = 1f;

        /// <summary>The module's own clock: how far the pose is, in the target's units.</summary>
        internal string CurrentField;

        /// <summary>The module steps once a rendered frame, not once a physics tick, so its real
        /// duration follows the frame rate.</summary>
        internal bool StepsPerFrame;

        /// <summary>The module's <c>FixedUpdate</c> moves nothing unless its vessel is the active one.</summary>
        internal bool NeedsActiveVessel;
        /// <summary>It moves nothing unless its vessel can be controlled, which a lone part cannot.</summary>
        internal bool NeedsControl;

        /// <summary>Saved values the case part starts with, name then value.</summary>
        internal string[] Authored = new string[0];

        /// <summary>Another module of the part that writes this one's target, and the saved values that keep
        /// it from doing so; null for none.</summary>
        internal string Driver;
        internal string[] DriverAuthored = new string[0];

        /// <summary>The module saves a stopped clip at its target but leaves the model at the last frame drawn,
        /// up to a frame past it, until its next load. Its own <c>OnLoad</c> puts the model there.</summary>
        internal bool StandsAtTargetOnLoad;
    }

    /// <summary>The pose a <c>module-pose</c> case presses (<see cref="PartParityStateOption.Pose"/>).</summary>
    internal sealed class PartParityPoseOption
    {
        internal ModPoseRow Row;
        internal PartParityPosePress Press;

        /// <summary>The recorded event's <c>moduleIndex</c>: the pose's place among all poses of the part.</summary>
        internal int Ordinal;

        /// <summary>The case part stands on the ship's left (<see cref="ModPoseRow.leftFlag"/>).</summary>
        internal bool Left;

        /// <summary>The target the press ends at, read from the prefab.</summary>
        internal float Target;
    }

    /// <summary>One frame of a pressed pose's real transform.</summary>
    internal struct PartParityPoseSample
    {
        internal double UT;
        internal double[] Position;
        internal double[] Rotation;
    }

    /// <summary>
    /// The pure rules of the <c>module-pose</c> family (design-part-ghost-parity.md D.13): the poses
    /// the recorder keeps for a mod module that moves a transform by code. Enumerated from
    /// <see cref="ModPartModuleTable"/>, never by part name.
    /// </summary>
    internal static class PartParityPoseRules
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <summary>One entry per pose of the table; a pose without one is excluded <c>no-control</c>.
        /// The tilting engine works out its inversion on its first frame from the part's place relative
        /// to the scene origin, which a case part's slot decides, so it is authored as worked out.
        /// KerBalloons' balloon has none: this family follows one transform to an end, and the balloon moves
        /// three without one. <c>KerBalloonGhostTests</c> holds it against the real part.</summary>
        internal static readonly PartParityPosePress[] Presses =
        {
            new PartParityPosePress
            {
                Module = ModPartModuleTable.FirespitterWingModuleName, TargetField = "flapTarget",
                Action = "extendFlapAction", Repeat = true, EndField = "flapMax", CurrentField = "flapCurrent",
                StepsPerFrame = true,
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.FirespitterWingModuleName, TargetField = "leadingEdgeExtended",
                Action = "toggleLeadingEdgeAction", CurrentField = "leadingEdgeCurrent", StepsPerFrame = true,
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.FirespitterAirBrakeModuleName, TargetField = "targetAngle",
                Action = "toggleAirBrakeAction", EndField = "deployedAngle", CurrentField = "currentAngle",
                NeedsActiveVessel = true,
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.FirespitterTiltModuleName, TargetField = "targetAngle",
                Action = "toggleVTOLAction", EndField = "deployedAngle", CurrentField = "currentAngle",
                NeedsActiveVessel = true,
                Authored = new[] { "invertSet", "True", "invertRotation", "False" },
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.StarshipFlapModuleName, TargetField = "deployAngle",
                Action = "ToggleDeployAction", EndValue = 50f, CurrentField = "deflection",
                Authored = new[] { "deployAngle", "50" },
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.StarshipTowerModuleName, TargetField = "ExtensionLimit",
                EndField = "MaxExtension", EndValue = 0.5f, CurrentField = "ExtendedCurrent",
                // The tower's controllers turn their pair of arms (or pushers) to the middle on a tower that was
                // never saved, because the opening they hold reads 0. 5 is inside both controllers' range.
                Driver = "ModuleSLEController", DriverAuthored = new[] { "CurrentOpenCloseLimit", "5" },
                StandsAtTargetOnLoad = true,
            },
            // A lone part is its own reference, which Ferram reads as a flap that goes the positive way.
            new PartParityPosePress
            {
                Module = ModPartModuleTable.FerramSurfaceModuleName, TargetField = "AoAdesiredFlap",
                Action = "IncreaseDeflect", Repeat = true, EndField = "maxdeflectFlap",
                CurrentField = "AoAcurrentFlap", Refresh = "AoAOffsetFromFlapDeflection", NeedsControl = true,
                Authored = new[] { "isFlap", "True", "isSpoiler", "False", "flapDeflectionLevel", "0" },
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.FerramSurfaceModuleName, TargetField = "AoAdesiredFlap", Word = "spoiler",
                Action = "ActivateSpoiler", EndField = "maxdeflectFlap", EndValue = -1f,
                CurrentField = "AoAcurrentFlap", Refresh = "AoAOffsetFromSpoilerDeflection", NeedsControl = true,
                Authored = new[] { "isFlap", "False", "isSpoiler", "True", "flapDeflectionLevel", "0" },
            },
            new PartParityPosePress
            {
                Module = ModPartModuleTable.AquaticEngineModuleName, TargetField = "isReverseThrust",
                Action = "ToggleReverseThrustAction", CurrentField = "isReverseThrust",
            },
        };

        /// <summary>The frame rate the ghost replays a per-frame module at.</summary>
        internal const double ReplayFramesPerSecond = ModPartModuleTable.WingFramesPerSecond;

        /// <summary>The done rule: the transform left its rest and then moved less than this over
        /// <see cref="StillWindowSeconds"/> of game time.</summary>
        internal const double StillDeg = PartParityStateRules.AirbrakeStillDeg;
        internal const double StillM = 0.0001;
        internal const double StillWindowSeconds = PartParityStateRules.AirbrakeWindowSeconds;

        /// <summary>How near its target the module's own clock must read.</summary>
        internal const double ReachedTolerance = 0.01;

        /// <summary>The most presses of a <see cref="PartParityPosePress.Repeat"/> pose.</summary>
        internal const int MaxPresses = 100;

        /// <summary><c>pose-frame-rate:&lt;fps&gt;</c>, on a case whose module steps once a frame:
        /// frames per game second while it moved. Report-only.</summary>
        internal const string FlagFrameRatePrefix = "pose-frame-rate:";

        internal static PartParityPosePress FindPress(string moduleName, string targetField)
            => Array.Find(Presses, p => p.Module == moduleName && p.TargetField == targetField);

        /// <summary>
        /// The pose cases of a part: one per pose its modules have and whose transforms the model holds,
        /// and one more with the part on the ship's left where the row mirrors. What is left out goes to
        /// <paramref name="excluded"/> with its reason; a pose the config does not name is not left out,
        /// it does not exist.
        /// </summary>
        internal static List<PartParityStateOption> Enumerate(PartParityStatePart part,
            List<KeyValuePair<PartParityStateModule, string>> excluded)
        {
            var cases = new List<PartParityStateOption>();
            List<string> names = part.Modules.ConvertAll(m => m?.Name ?? string.Empty);
            for (int i = 0; i < part.Modules.Count; i++)
            {
                PartParityStateModule m = part.Modules[i];
                if (m == null || !ModPartModuleTable.TryGetRow(m.Name, ModPartStateFamily.Pose, out ModPartModuleRow row)) continue;
                int first = ModPartPoses.FirstOrdinal(names, i);
                for (int s = 0; s < row.poses.Length; s++)
                {
                    ModPoseRow pose = row.poses[s];
                    // No button moves a docking tube's head, only another port does, nor a lab's arm, only an experiment.
                    if (pose.kind == ModPoseKind.ClipPair || pose.kind == ModPoseKind.LabArm)
                    {
                        excluded.Add(new KeyValuePair<PartParityStateModule, string>(m, PartParityStateRules.ExcludeNoControl));
                        break;
                    }
                    if (pose.kind == ModPoseKind.ClipSpeed
                        || (pose.transformField != null && string.IsNullOrEmpty(m.Text(pose.transformField)))) continue;
                    // A choice made at the part's own menu has no action to press; in-game cells cover it.
                    if (pose.IsChoice)
                    {
                        excluded.Add(new KeyValuePair<PartParityStateModule, string>(m, PartParityStateRules.ExcludeNoControl));
                        continue;
                    }
                    if (pose.kind != ModPoseKind.LimitClip && !Stands(part, m, pose.transformField, pose.fromField, pose.toField))
                    {
                        excluded.Add(new KeyValuePair<PartParityStateModule, string>(m, PartParityStateRules.ExcludeNoPose));
                        continue;
                    }
                    PartParityPosePress[] presses = Array.FindAll(Presses,
                        p => p.Module == m.Name && p.TargetField == pose.targetField
                             && Math.Abs(EndTarget(p, m.Text)) >= ModPartPoses.TargetEpsilon);
                    if (presses.Length == 0)
                        excluded.Add(new KeyValuePair<PartParityStateModule, string>(m, PartParityStateRules.ExcludeNoControl));
                    foreach (PartParityPosePress press in presses)
                    {
                        float target = EndTarget(press, m.Text);
                        cases.Add(Option(m, pose, press, first + s, target, left: false));
                        if (pose.leftFlag != null && PartParityStateRules.ParseBool(m.Text(pose.leftGate), pose.leftGate == null))
                            cases.Add(Option(m, pose, press, first + s, target, left: true));
                    }
                }
            }
            return cases;
        }

        private static bool Stands(PartParityStatePart part, PartParityStateModule m, params string[] fields)
        {
            foreach (string field in fields)
                if (field != null && part.HasTransform != null && !part.HasTransform(m.Text(field))) return false;
            return true;
        }

        /// <summary>The pose's own part of the refused-press check: its live target.</summary>
        internal static string DescribeTarget(object module, PartParityPoseOption o)
            => o.Row.targetField + "=" + (ModPartMember.ReadText(module, o.Row.targetField) ?? "null") + ";";

        /// <summary>The target a press ends at; 0 when its config cannot be read.</summary>
        internal static float EndTarget(PartParityPosePress press, Func<string, string> readText)
            => press.EndField == null ? press.EndValue
                : (ModPartPoses.ParseTarget(readText(press.EndField)) ?? 0f) * press.EndValue;

        private static PartParityStateOption Option(PartParityStateModule m, ModPoseRow row, PartParityPosePress press,
            int ordinal, float target, bool left)
            => new PartParityStateOption
            {
                Family = PartParityStateRules.FamilyModulePose, Module = m.Name, ModuleIndex = m.Index,
                ModuleIndices = new List<int> { m.Index }, State = PartParityStateRules.StateDeployed,
                Action = press.Action ?? press.TargetField, ActionIsKspAction = press.Action != null,
                Pose = new PartParityPoseOption { Row = row, Press = press, Ordinal = ordinal, Left = left, Target = target },
            };

        /// <summary>The pose part of a case's tiebreak, after <c>-m&lt;module&gt;</c>: <c>p&lt;ordinal&gt;</c>,
        /// and <c>l</c> for the left one (<c>deployed-m0p1l</c>). Empty for every other case.</summary>
        internal static string TiebreakSuffix(PartParityPoseOption pose)
            => pose == null ? string.Empty : "p" + pose.Ordinal.ToString(Ic) + (pose.Left ? "l" : string.Empty) + pose.Press.Word;

        /// <summary>
        /// The saved values of the case part's module, name to value: every pose of the module at its rest,
        /// the side of the ship worked out already, and off the rule that moves a pose by the ship's speed,
        /// which would undo the press the frame after. That rule is a config field the module does not
        /// save, but stock loads any KSPField a MODULE node names (decompiled <c>BaseFieldList.Load</c>).
        /// </summary>
        internal static List<KeyValuePair<string, string>> AuthoredValues(PartParityStateOption option)
        {
            var values = new List<KeyValuePair<string, string>>();
            if (option?.Pose == null) return values;
            if (ModPartModuleTable.TryGetRow(option.Module, ModPartStateFamily.Pose, out ModPartModuleRow row))
                foreach (ModPoseRow pose in row.poses)
                {
                    if (pose.onlyWhileFlag != null) Put(values, pose.onlyWhileFlag, "False");
                    else if (pose.kind != ModPoseKind.ClipSpeed)
                        Put(values, pose.targetField, pose.kind == ModPoseKind.Slide ? "False" : "0");
                    Put(values, pose.automaticFlag, "False");
                    Put(values, pose.leftKnownFlag, "True");
                    Put(values, pose.leftFlag, option.Pose.Left ? "True" : "False");
                }
            string[] own = option.Pose.Press.Authored;
            for (int i = 0; i + 1 < own.Length; i += 2) Put(values, own[i], own[i + 1]);
            return values;
        }

        private static void Put(List<KeyValuePair<string, string>> values, string name, string value)
        {
            if (name != null && !values.Exists(v => v.Key == name)) values.Add(new KeyValuePair<string, string>(name, value));
        }

        /// <summary>Writes <see cref="PartParityPosePress.DriverAuthored"/> into every such module of the part;
        /// returns how many there are.</summary>
        internal static int HoldDriver(ConfigNode subject, PartParityPosePress press)
        {
            if (press.Driver == null) return 0;
            ConfigNode[] drivers = Array.FindAll(subject.GetNodes("MODULE"), n => n.GetValue("name") == press.Driver);
            foreach (ConfigNode driver in drivers)
                for (int i = 0; i + 1 < press.DriverAuthored.Length; i += 2)
                    driver.SetValue(press.DriverAuthored[i], press.DriverAuthored[i + 1], true);
            return drivers.Length;
        }

        /// <summary>Presses once, or, for a pose that moves by a step a press, until the target stands
        /// still; returns how often the last press still changed something.</summary>
        internal static int PressUntilStill(bool repeat, Func<float?> readTarget, Action press)
        {
            int presses = 0;
            while (presses < MaxPresses)
            {
                float? before = readTarget();
                press();
                float? after = readTarget();
                if (!before.HasValue || !after.HasValue || Math.Abs(after.Value - before.Value) < ModPartPoses.TargetEpsilon) break;
                presses++;
                if (!repeat) break;
            }
            return presses;
        }

        /// <summary>The time a pose takes to its target; NaN when either is unreadable.</summary>
        internal static double RunSeconds(double target, double unitsPerSecond)
            => unitsPerSecond > 0.0 ? Math.Abs(target) / unitsPerSecond : double.NaN;

        /// <summary>The game time the pose stopped at: the first sample of the still stretch at the end.
        /// NaN while it stands at its rest (the first sample), still moves, or the stretch is shorter than
        /// <see cref="StillWindowSeconds"/>.</summary>
        internal static double StoppedAtUT(IList<PartParityPoseSample> samples)
        {
            if (samples == null || samples.Count < 2) return double.NaN;
            PartParityPoseSample last = samples[samples.Count - 1];
            if (!Differs(samples[0], last)) return double.NaN;
            int i = samples.Count - 1;
            while (i > 0 && !Differs(samples[i - 1], last)) i--;
            return last.UT - samples[i].UT >= StillWindowSeconds ? samples[i].UT : double.NaN;
        }

        private static bool Differs(PartParityPoseSample a, PartParityPoseSample b)
        {
            double sum = 0.0;
            for (int i = 0; i < 3; i++) sum += (a.Position[i] - b.Position[i]) * (a.Position[i] - b.Position[i]);
            return Math.Sqrt(sum) > StillM || PartParityStateRules.PreciseAngleDeg(a.Rotation, b.Rotation) > StillDeg;
        }

        /// <summary>Whether a pressed pose stands at its target (the family's done signal).</summary>
        internal static bool Reached(double stoppedAtUT, double current, double target)
            => !double.IsNaN(stoppedAtUT)
               && (double.IsNaN(current) || Math.Abs(current - target) <= ReachedTolerance);

        /// <summary>Frames per game second between the first sample (the press) and
        /// <paramref name="endUT"/>, one sample a frame; NaN when there is no such stretch.</summary>
        internal static double FramesPerSecond(IList<PartParityPoseSample> samples, double endUT)
        {
            if (samples == null || samples.Count == 0 || double.IsNaN(endUT) || endUT <= samples[0].UT) return double.NaN;
            int frames = 0;
            for (int i = 1; i < samples.Count && samples[i].UT <= endUT; i++) frames++;
            return frames / (endUT - samples[0].UT);
        }

        /// <summary>The case's frame rate line: for a per-frame module also the ratio of the ghost's
        /// duration to the real one that this frame rate alone makes.</summary>
        internal static string DescribeFrameRate(PartParityPosePress press, double fps, double movedSeconds)
            => $"pose {press.Module}.{press.TargetField} moved for {F(movedSeconds)}s at {F(fps)} frames a game second, " +
               (press.StepsPerFrame
                   ? $"steps=frame replay={F(ReplayFramesPerSecond)} expectedDurationRatio={F(fps / ReplayFramesPerSecond)}"
                   : "steps=tick");

        internal static string FrameRateFlag(double fps) => FlagFrameRatePrefix + fps.ToString("0.0", Ic);

        internal static string F(double v) => double.IsNaN(v) ? "-" : v.ToString("0.###", Ic);
    }

    /// <summary>What a <c>module-pose</c> case owns beyond a state case.</summary>
    internal sealed class PartParityPoseRun
    {
        internal PartModule Module;

        /// <summary>The moved transform; null for a clip, whose place the module's own clock says.</summary>
        internal Transform Moved;
        internal string ClipClock;
        internal float PressedTarget = float.NaN;

        /// <summary>The press, then one per frame.</summary>
        internal readonly List<PartParityPoseSample> Samples = new List<PartParityPoseSample>();
        internal PartParityActiveVesselTick Tick;
    }

    /// <summary>
    /// Runs a module's own <c>FixedUpdate</c> once a physics tick with its vessel reading as the active
    /// one, or as one that can be controlled, for a module that moves nothing otherwise. Stock's <c>Vessel.isActiveVessel</c> compares
    /// <c>FlightGlobals.ActiveVessel</c>, which returns the public field <c>FlightGlobals.fetch.activeVessel</c>
    /// (decompiled), and <c>Part.isControllable</c> the vessel's private bool of that name. The field is set
    /// for the one call and put back; no vessel is switched and no event fires.
    /// </summary>
    internal sealed class PartParityActiveVesselTick : MonoBehaviour
    {
        private PartModule module;
        private Action own;
        private string caseId;
        private FieldInfo control;
        internal int Ticks { get; private set; }

        internal static PartParityActiveVesselTick Attach(PartModule module, string caseId, bool controlled)
        {
            MethodInfo method = module.GetType().GetMethod("FixedUpdate",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (method == null)
            {
                ParsekLog.Warn(PartParitySweepRunner.Tag, $"case {caseId}: {module.moduleName} has no FixedUpdate to run as the active vessel's");
                return null;
            }
            var tick = module.gameObject.AddComponent<PartParityActiveVesselTick>();
            tick.module = module;
            tick.caseId = caseId;
            if (controlled) tick.control = typeof(Vessel).GetField("isControllable", BindingFlags.Instance | BindingFlags.NonPublic);
            tick.own = (Action)Delegate.CreateDelegate(typeof(Action), module, method);
            ParsekLog.Info(PartParitySweepRunner.Tag, $"case {caseId}: {module.moduleName}.FixedUpdate runs once a physics tick " +
                (controlled ? "with the case vessel controllable" : "with the case vessel as FlightGlobals' active vessel") +
                " for that call only (it moves nothing on any other vessel)");
            tick.Run();
            return tick;
        }

        internal void Stop()
        {
            if (own == null) return;
            own = null;
            ParsekLog.Verbose(PartParitySweepRunner.Tag, $"case {caseId}: active vessel ticks stopped after {Ticks.ToString(CultureInfo.InvariantCulture)}");
        }

        private void FixedUpdate() => Run();

        private void Run()
        {
            FlightGlobals globals = FlightGlobals.fetch;
            if (own == null || module == null || module.vessel == null || globals == null) return;
            Vessel active = globals.activeVessel, vessel = module.vessel;
            object before = control?.GetValue(vessel);
            try
            {
                if (control != null) control.SetValue(vessel, true);
                else globals.activeVessel = vessel;
                own();
                Ticks++;
            }
            catch (Exception ex)
            {
                own = null;
                ParsekLog.Warn(PartParitySweepRunner.Tag, $"case {caseId}: {module.moduleName}.FixedUpdate threw " +
                    $"{ex.GetType().Name}: {ex.Message}; not run again");
            }
            finally
            {
                globals.activeVessel = active;
                control?.SetValue(vessel, before);
            }
        }
    }

    /// <summary>The live half of the <c>module-pose</c> family: the authored rest, the press and the reads
    /// the state and motion drivers ask for. Its events come from the recorder's poll in
    /// <c>PartParityStateDriver</c>, like every mod module's.</summary>
    internal static class PartParityPoseDriver
    {
        private static string Tag => PartParitySweepRunner.Tag;

        /// <summary>Writes <see cref="PartParityPoseRules.AuthoredValues"/> into the subject's MODULE node.</summary>
        internal static void AuthorRest(ConfigNode subject, Part prefab, PartParityStateOption option)
        {
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            int before = 0;
            for (int m = 0; m < option.ModuleIndex && m < names.Count; m++)
                if (names[m] == option.Module) before++;
            ConfigNode node = Array.FindAll(subject.GetNodes("MODULE"), n => n.GetValue("name") == option.Module)[before];
            var written = new List<string>();
            foreach (KeyValuePair<string, string> v in PartParityPoseRules.AuthoredValues(option))
            {
                node.SetValue(v.Key, v.Value, true);
                written.Add(v.Key + "=" + v.Value);
            }
            int drivers = PartParityPoseRules.HoldDriver(subject, option.Pose.Press);
            if (drivers > 0) written.Add(option.Pose.Press.Driver + " held=" + drivers.ToString(CultureInfo.InvariantCulture));
            ParsekLog.Verbose(Tag, $"authored pose rest {prefab.partInfo?.name} {option.Module}[{option.ModuleIndex.ToString(CultureInfo.InvariantCulture)}]: " +
                string.Join(" ", written.ToArray()));
        }

        /// <summary>With the stowed inputs, once the recorder's entries are cached: the module, its moved
        /// transform, and from here on the ticks of a module that needs the active vessel.</summary>
        internal static void Begin(WaveCase wc, Part part)
        {
            PartParityStateRun run = wc.State;
            PartParityPoseOption o = run.Option.Pose;
            var p = new PartParityPoseRun { Module = ModuleOf(part, run.Option) };
            run.Pose = p;
            if (o.Row.kind == ModPoseKind.LimitClip) p.ClipClock = o.Press.CurrentField;
            else p.Moved = MovedTransform(part, p.Module, o);
            if (p.Module != null && (o.Press.NeedsActiveVessel || o.Press.NeedsControl))
                p.Tick = PartParityActiveVesselTick.Attach(p.Module, wc.CaseId, o.Press.NeedsControl);
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: pose ordinal={o.Ordinal.ToString(CultureInfo.InvariantCulture)} " +
                $"{run.Option.Module}.{o.Row.targetField} moves '{(p.Moved != null ? p.Moved.name : "<none>")}' left={(o.Left ? "true" : "false")} " +
                $"target={PartParityPoseRules.F(o.Target)} recorderEntries=" +
                (run.ModPartModules?.FindAll(e => e.part == part && e.row.family == ModPartStateFamily.Pose).Count ?? 0)
                    .ToString(CultureInfo.InvariantCulture));
        }

        private static PartModule ModuleOf(Part part, PartParityStateOption option)
            => option.ModuleIndex >= 0 && option.ModuleIndex < part.Modules.Count ? part.Modules[option.ModuleIndex] : null;

        /// <summary>The transform the module moves on the real part: the left one when the case stands on
        /// the left and the model has it, as the module chooses.</summary>
        internal static Transform MovedTransform(Part part, PartModule module, PartParityPoseOption o)
        {
            Transform left = o.Left && o.Row.leftTransformField != null
                ? Named(part, ModPartMember.ReadText(module, o.Row.leftTransformField)) : null;
            return left != null ? left : Named(part, ModPartMember.ReadText(module, o.Row.transformField));
        }

        private static Transform Named(Part part, string name)
            => string.IsNullOrEmpty(name) ? null : part.FindModelTransform(name);

        private static float? ReadTarget(PartModule module, PartParityPoseOption o)
            => o.Row.onlyWhileFlag != null && !ModPartPoses.ReadFlag(module, o.Row.onlyWhileFlag) ? 0f
                : ModPartPoses.ReadTarget(ModPartMember.Resolve(module, o.Row.targetField), module);

        /// <summary>The module's KSPAction, or its slider's value; refused when the pose is not at its rest or did not leave it.</summary>
        internal static string Press(PartParityStateRun run, out string detail)
        {
            PartParityPoseOption o = run.Option.Pose;
            PartParityPoseRun p = run.Pose;
            BaseAction action = p?.Module != null && o.Press.Action != null ? p.Module.Actions[o.Press.Action] : null;
            BaseField slider = p?.Module != null && o.Press.Action == null ? p.Module.Fields[o.Press.TargetField] : null;
            if (action == null && slider == null)
            {
                detail = o.Press.Action != null ? "no KSPAction " + o.Press.Action : "no field " + o.Press.TargetField;
                return PartParityStateRules.ActionMissing;
            }
            float? before = ReadTarget(p.Module, o);
            if (!before.HasValue || Math.Abs(before.Value) >= ModPartPoses.TargetEpsilon)
            {
                detail = $"{o.Row.targetField}={PartParityPoseRules.F(before ?? double.NaN)} before the press, not at rest";
                return PartParityStateRules.ActionRefused;
            }
            try
            {
                Sample(p, Planetarium.GetUniversalTime());
                int presses = PartParityPoseRules.PressUntilStill(o.Press.Repeat, () => ReadTarget(p.Module, o),
                    () =>
                    {
                        if (slider != null) slider.SetValue(o.Target, p.Module);
                        else action.Invoke(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate));
                        if (o.Press.Refresh != null) ModPartMember.Call(p.Module, o.Press.Refresh);
                    });
                p.PressedTarget = ReadTarget(p.Module, o) ?? float.NaN;
                detail = $"{o.Row.targetField}={PartParityPoseRules.F(p.PressedTarget)} presses={presses.ToString(CultureInfo.InvariantCulture)}";
                if (Math.Abs(p.PressedTarget - o.Target) < ModPartPoses.TargetEpsilon) return PartParityStateRules.ActionInvoked;
                detail += " expected=" + PartParityPoseRules.F(o.Target);
                return PartParityStateRules.ActionRefused;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return PartParityStateRules.ActionThrew;
            }
        }

        /// <summary>Each frame after the press, beside the recorder's own poll: the real transform's place.</summary>
        internal static void Follow(PartParityStateRun run, double ut)
        {
            if (run.Pose != null && !run.Reached) Sample(run.Pose, ut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Sample(PartParityPoseRun p, double ut)
        {
            if (p.ClipClock != null && ModPartMember.TryReadFloat(p.Module, p.ClipClock, out float at))
                p.Samples.Add(new PartParityPoseSample
                {
                    UT = ut, Position = new double[] { at, 0.0, 0.0 }, Rotation = new double[] { 0.0, 0.0, 0.0, 1.0 },
                });
            if (p.Moved == null) return;
            Vector3 pos = p.Moved.localPosition;
            Quaternion rot = p.Moved.localRotation;
            p.Samples.Add(new PartParityPoseSample
            {
                UT = ut, Position = new double[] { pos.x, pos.y, pos.z }, Rotation = new double[] { rot.x, rot.y, rot.z, rot.w },
            });
        }

        internal static double Current(PartModule module, PartParityPoseOption o)
            => ModPartPoses.ParseTarget(ModPartMember.ReadText(module, o.Press.CurrentField)) ?? double.NaN;

        /// <summary>The family's done signal; false without a run (the read before the press).</summary>
        internal static bool AtTarget(PartParityStateRun run)
            => run?.Pose != null && PartParityPoseRules.Reached(
                PartParityPoseRules.StoppedAtUT(run.Pose.Samples), Current(run.Pose.Module, run.Option.Pose), run.Pose.PressedTarget);

        /// <summary>Once reached: logs the frame rate the real part moved at, and flags it where the
        /// module's speed follows it.</summary>
        internal static void ReportFrameRate(WaveCase wc)
        {
            PartParityStateRun run = wc.State;
            if (run.Pose == null) return;
            double stopped = PartParityPoseRules.StoppedAtUT(run.Pose.Samples);
            double fps = PartParityPoseRules.FramesPerSecond(run.Pose.Samples, stopped);
            PartParityPosePress press = run.Option.Pose.Press;
            int events = run.Sink.Events.FindAll(e => e.eventType == PartEventType.ModulePoseSet).Count;
            ParsekLog.Info(Tag, $"case {wc.CaseId}: " + PartParityPoseRules.DescribeFrameRate(press, fps, stopped - run.Pose.Samples[0].UT) +
                $" poseEvents={events.ToString(CultureInfo.InvariantCulture)}" +
                (run.Pose.Tick != null ? $" activeVesselTicks={run.Pose.Tick.Ticks.ToString(CultureInfo.InvariantCulture)}" : string.Empty));
            if (press.StepsPerFrame && !double.IsNaN(fps)) wc.Flags.Add(PartParityPoseRules.FrameRateFlag(fps));
        }

        /// <summary>Once reached, before the settle and the pictures: see
        /// <see cref="PartParityPosePress.StandsAtTargetOnLoad"/>.</summary>
        internal static void StandAtTarget(WaveCase wc)
        {
            PartParityPoseRun p = wc.State.Pose;
            if (p?.Module == null || !wc.State.Option.Pose.Press.StandsAtTargetOnLoad) return;
            p.Module.OnLoad(new ConfigNode("MODULE"));
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: {p.Module.moduleName}.OnLoad called: the model stands where the module saved it");
        }

        internal static void Release(PartParityStateRun run) => run?.Pose?.Tick?.Stop();

        // ----- the ghost -----

        internal static ModPoseGhostInfo GhostPose(GhostPlaybackState state, uint pid, PartParityPoseOption o)
            => state?.synthesizedMotionInfos?.modPoses?.Find(p => p.partPersistentId == pid && p.ordinal == o.Ordinal);

        /// <summary>The ghost's own run to the case's target; NaN when it has no such pose.</summary>
        internal static double GhostRunSeconds(GhostPlaybackState state, uint pid, PartParityPoseOption o)
        {
            ModPoseGhostInfo p = GhostPose(state, pid, o);
            return p != null ? PartParityPoseRules.RunSeconds(o.Target, p.unitsPerSecond) : double.NaN;
        }

        internal static PartParityGhostStateInput ReadGhost(GhostPlaybackState state, uint pid, PartParityPoseOption o)
        {
            ModPoseGhostInfo p = GhostPose(state, pid, o);
            var g = new PartParityGhostStateInput { HasInfo = p != null };
            if (p == null) return g;
            g.PoseSampled = p.transform != null;
            g.DeployFraction = (float)(p.writtenValue / o.Target);
            g.CurrentDeployed = Math.Abs(p.target - o.Target) < ModPartPoses.TargetEpsilon;
            g.TransitionActive = p.writtenValue != p.target;
            return g;
        }

        /// <summary>Stands the framing ghost at the target (framing only, never measured).</summary>
        internal static void PoseGhostAtTarget(GhostPlaybackState state, uint pid, PartParityPoseOption o)
        {
            ModPoseGhostInfo p = GhostPose(state, pid, o);
            if (p == null || p.transform == null) return;
            GhostPlaybackLogic.PoseModPart(p, o.Target);
            GhostPlaybackLogic.ApplyLookAtConstraints(p.lookAtConstraints);
        }
    }
}
