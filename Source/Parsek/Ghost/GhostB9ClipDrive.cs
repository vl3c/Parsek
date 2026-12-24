using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What the target of a B9 Aerospace clip is read from.</summary>
    internal enum GhostB9ClipKind
    {
        /// <summary>ModuleB9AnimateThrottle: one engine's throttle.</summary>
        Throttle,
        /// <summary>ModuleB9AnimateEngineMultiMode: a curve of the throttle plus one of the mach
        /// number, one pair for each mode of the engine.</summary>
        EngineMultiMode,
        /// <summary>ModuleB9AnimateIntake: a curve of the mach number, or a fixed end while closed.</summary>
        Intake,
    }

    /// <summary>
    /// The target of a B9 Aerospace clip (B9AnimationModules.dll, decompiled: every frame the clip's
    /// time is <c>Lerp(time, target, responseSpeed * 25 * fixedDeltaTime)</c>, which is stock's
    /// FXModuleAnimateThrottle approach, so a <see cref="NozzleGlowInfo"/> carries the clip and this
    /// gives its target).
    /// </summary>
    internal sealed class GhostB9ClipDrive
    {
        internal const string ThrottleModuleName = "ModuleB9AnimateThrottle";
        internal const string EngineMultiModeModuleName = "ModuleB9AnimateEngineMultiMode";
        internal const string IntakeModuleName = "ModuleB9AnimateIntake";
        /// <summary>The saved clip time of all three.</summary>
        internal const string StateField = "animationState";

        internal GhostB9ClipKind kind;
        // Curves of the prefab's own module; null reads as 0, as an empty FloatCurve does.
        internal Func<float, float> throttlePrimary;
        internal Func<float, float> throttleSecondary;
        internal Func<float, float> machPrimary;
        internal Func<float, float> machSecondary;
        internal float shutdownState;
        internal float idleState;
        internal float idleThreshold;
        // Parallel to the glow's modulePowers: whether that engine is the second mode's.
        internal bool[] secondMode;
        internal float closedState;
        /// <summary>The intake's saved <c>intakeEnabled</c>. A change of it in flight is not recorded.</summary>
        internal bool open = true;
        /// <summary>An engine of the part was switched on in the snapshot (a trusted one).</summary>
        internal bool litAtStart;
        /// <summary>An engine ran in the rows between that snapshot and the recording's start.</summary>
        internal bool litBefore;

        // Playback. lit: an engine has run, so a recorded power of 0 is a closed throttle.
        internal bool lit;
        internal float mach;
        // Whether mach has been read since the last restart.
        internal bool machRead;

        internal bool ReadsMach => kind != GhostB9ClipKind.Throttle;

        internal static bool IsModule(string moduleName) => TryKindOf(moduleName, out _);

        internal static bool TryKindOf(string moduleName, out GhostB9ClipKind kind)
        {
            kind = GhostB9ClipKind.Throttle;
            if (string.Equals(moduleName, ThrottleModuleName, StringComparison.Ordinal)) return true;
            kind = GhostB9ClipKind.EngineMultiMode;
            if (string.Equals(moduleName, EngineMultiModeModuleName, StringComparison.Ordinal)) return true;
            kind = GhostB9ClipKind.Intake;
            return string.Equals(moduleName, IntakeModuleName, StringComparison.Ordinal);
        }

        /// <summary>Pure: where the modules send the clip (decompiled GetTargetAnimationState).
        /// A recorded power of 0 is a closed throttle or a switched-off engine: once the engine has
        /// run it counts as the closed throttle.</summary>
        internal float Target(float[] powers)
        {
            float power = 0f;
            bool second = false;
            for (int i = 0; powers != null && i < powers.Length; i++)
            {
                if (!(powers[i] > power)) continue;
                power = powers[i];
                second = secondMode != null && i < secondMode.Length && secondMode[i];
            }
            if (power > 0f) lit = true;
            switch (kind)
            {
                case GhostB9ClipKind.Intake:
                    return open ? Clamp01(Read(machPrimary, mach)) : closedState;
                case GhostB9ClipKind.EngineMultiMode:
                    if (!lit) return Clamp01(shutdownState);
                    if (power <= idleThreshold) return Clamp01(idleState);
                    return Clamp01(second
                        ? Read(throttleSecondary, power) + Read(machSecondary, mach)
                        : Read(throttlePrimary, power) + Read(machPrimary, mach));
                default:
                    return Clamp01(power);
            }
        }

        private static float Read(Func<float, float> curve, float at) => curve != null ? curve(at) : 0f;

        private static float Clamp01(float value) => value > 0f ? (value < 1f ? value : 1f) : 0f;
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>Adds the part's B9 Aerospace clips to its nozzle glow plans.</summary>
        private static List<NozzleGlowPlan> AddB9ClipPlans(
            Part prefab, ConfigNode partNode, List<NozzleGlowPlan> plans)
        {
            PartEngineList engines = null;
            var ordinals = new Dictionary<string, int>();
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || !GhostB9ClipDrive.TryKindOf(module.moduleName, out GhostB9ClipKind kind)) continue;
                ordinals.TryGetValue(module.moduleName, out int ordinal);
                ordinals[module.moduleName] = ordinal + 1;
                if (engines == null) engines = CollectPartEngines(prefab, partNode);

                var drive = new GhostB9ClipDrive { kind = kind };
                var plan = new NozzleGlowPlan
                {
                    moduleName = module.moduleName,
                    animationName = ModPartMember.ReadText(module, "animationName")?.Trim(),
                    responseSpeed = ReadB9Float(module, "responseSpeed", 1f),
                    layer = (int)ReadB9Float(module, "layer", 1f),
                    powerScale = 1f,
                    moduleIndices = new int[0],
                    drive = drive,
                };
                if (string.IsNullOrEmpty(plan.animationName)) continue;
                switch (kind)
                {
                    case GhostB9ClipKind.Throttle:
                        plan.moduleIndices = ResolveB9ThrottleEngines(
                            ModPartMember.ReadText(module, "engineID"), engines.engineIds);
                        break;
                    case GhostB9ClipKind.EngineMultiMode:
                        MultiModeEngine modes = prefab.FindModuleImplementing<MultiModeEngine>();
                        plan.moduleIndices = ResolveB9ModeEngines(engines.engineIds,
                            modes != null ? modes.primaryEngineID : null,
                            modes != null ? modes.secondaryEngineID : null, out drive.secondMode);
                        drive.throttlePrimary = ReadB9Curve(module, "throttleCurvePrimary");
                        drive.throttleSecondary = ReadB9Curve(module, "throttleCurveSecondary");
                        drive.machPrimary = ReadB9Curve(module, "machCurvePrimary");
                        drive.machSecondary = ReadB9Curve(module, "machCurveSecondary");
                        drive.shutdownState = ReadB9Float(module, "shutdownState", 0f);
                        drive.idleState = ReadB9Float(module, "idleState", 1f);
                        drive.idleThreshold = ReadB9Float(module, "idleThreshold", 0.01f);
                        break;
                    case GhostB9ClipKind.Intake:
                        drive.machPrimary = ReadB9Curve(module, "machCurve");
                        drive.closedState = ReadB9Float(module, "intakeClosedState", 0f);
                        drive.open = ParseBoolOr(
                            FindModuleNode(partNode, nameof(ModuleResourceIntake), 0)?.GetValue("intakeEnabled"), true);
                        break;
                }
                if (plan.moduleIndices.Length == 0 && kind != GhostB9ClipKind.Intake)
                {
                    LogModPartMiss(prefab.name, 0u, module.moduleName, "no engine for clip '" + plan.animationName + "'");
                    continue;
                }
                drive.litAtStart = AnyEngineIgnited(partNode);
                plan.initialLevel = ReadPersistedGlowLevel(
                    partNode, plan.moduleName, ordinal, GhostB9ClipDrive.StateField, false);
                if (plans == null) plans = new List<NozzleGlowPlan>();
                plans.Add(plan);
            }
            return plans;
        }

        /// <summary>Pure: the engine a ModuleB9AnimateThrottle follows: the one of its
        /// <c>engineID</c>, or with none the part's first; empty when that names nothing.</summary>
        internal static int[] ResolveB9ThrottleEngines(string engineId, IList<string> engineIds)
        {
            int at = string.IsNullOrEmpty(engineId)
                ? (engineIds.Count > 0 ? 0 : -1)
                : engineIds.IndexOf(engineId);
            return at >= 0 ? new[] { at } : new int[0];
        }

        /// <summary>Pure: the two engines a MultiModeEngine switches between, and which is the
        /// second mode's; empty when either name is missing.</summary>
        internal static int[] ResolveB9ModeEngines(
            IList<string> engineIds, string primaryId, string secondaryId, out bool[] secondMode)
        {
            int primary = string.IsNullOrEmpty(primaryId) ? -1 : engineIds.IndexOf(primaryId);
            int secondary = string.IsNullOrEmpty(secondaryId) ? -1 : engineIds.IndexOf(secondaryId);
            secondMode = new[] { false, true };
            return primary >= 0 && secondary >= 0 ? new[] { primary, secondary } : new int[0];
        }

        /// <summary>Pure: whether a saved engine module of the part is switched on.</summary>
        internal static bool AnyEngineIgnited(ConfigNode partNode)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            for (int i = 0; modules != null && i < modules.Length; i++)
                if (modules[i]?.GetValue("name")?.StartsWith("ModuleEngines", StringComparison.Ordinal) == true
                    && ParseBoolOr(modules[i].GetValue("EngineIgnited"), false))
                    return true;
            return false;
        }

        private static float ReadB9Float(PartModule module, string field, float missing)
            => ModPartMember.TryReadFloat(module, field, out float value) ? value : missing;

        private static Func<float, float> ReadB9Curve(PartModule module, string field)
        {
            var curve = module.GetType().GetField(field)?.GetValue(module) as FloatCurve;
            return curve != null ? curve.Evaluate : (Func<float, float>)null;
        }
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// Puts a B9 clip's target at the ghost's present mach. The first reading after a restart
        /// keeps the running approach, whose start is the recording's; a later one starts a new
        /// approach at the frame it was read in.
        /// </summary>
        internal static void RetargetB9Clip(GhostPlaybackState state, NozzleGlowInfo glow, float mach, double currentUT)
        {
            GhostB9ClipDrive drive = glow.drive;
            bool first = !drive.machRead;
            if (!first && mach == drive.mach) return;
            drive.machRead = true;
            drive.mach = mach;
            float target = NozzleGlowTarget(glow);
            if (Math.Abs(target - glow.targetLevel) < NozzleGlowSettledEpsilon) return;
            if (!first)
            {
                glow.startLevel = NozzleGlowScalarAt(glow, currentUT);
                glow.startUT = currentUT;
            }
            glow.targetLevel = target;
            for (int p = 0; state.nozzlePoses != null && p < state.nozzlePoses.Count; p++)
                if (state.nozzlePoses[p].partPersistentId == glow.partPersistentId)
                    state.nozzlePoses[p].settled = false;
            ParsekLog.VerboseRateLimited("GhostFx",
                "b9-clip-" + glow.partPersistentId.ToString(CultureInfo.InvariantCulture) + "-" + glow.animationName,
                $"B9 clip pid={glow.partPersistentId} {glow.moduleName} '{glow.animationName}': " +
                $"level={glow.startLevel.ToString("0.000", CultureInfo.InvariantCulture)} -> " +
                $"target={target.ToString("0.000", CultureInfo.InvariantCulture)} " +
                $"mach={mach.ToString("0.00", CultureInfo.InvariantCulture)} " +
                $"ut={currentUT.ToString("0.00", CultureInfo.InvariantCulture)}", 5.0);
        }
    }
}
