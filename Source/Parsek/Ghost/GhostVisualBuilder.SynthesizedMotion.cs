using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Parsek
{
    // Synthesized part motion: aero and control surfaces, robot arm scanners, gimbals, sun tracking, robotics and wheels, plus the module field readers they use.
    internal static partial class GhostVisualBuilder
    {
        /// <summary>What the ghost needs to pose a stock control surface, read from its module config.</summary>
        internal struct SurfaceDeployConfig
        {
            public string transformName;
            /// <summary>The deploy angle the surface moves to (degrees, as configured; its sign is stock's).</summary>
            public float deployAngleDeg;
            /// <summary>A displaceVelocity blade, whose deploy lands in one physics frame.</summary>
            public bool displaceVelocity;
            /// <summary>An airbrake, whose angle stock signs from its config alone and poses as
            /// <see cref="SurfaceDeflectionComposition.Fixed"/>.</summary>
            public bool airbrake;
        }

        /// <summary>Stock ModuleControlSurface field defaults (decompiled KSP 1.12.5).</summary>
        internal const string StockCtrlSurfaceTransformName = "obj_ctrlSrf";
        internal const float StockCtrlSurfaceRangeDeg = 15f;

        /// <summary>
        /// Pure: the surface config from a ModuleControlSurface / ModuleAeroSurface node's raw
        /// values, with stock's defaults where a key is absent: <c>transformName</c>
        /// "obj_ctrlSrf" (the R8 winglet and the delta deluxe winglet name none),
        /// <c>ctrlSurfaceRange</c> 15, and the deploy angle (<c>deployAngle</c>, an airbrake's
        /// <c>aeroDeployAngle</c>) defaulting to the range as stock's OnStart does.
        /// </summary>
        internal static SurfaceDeployConfig ResolveSurfaceDeployConfig(
            string transformNameRaw, string rangeRaw, string deployAngleRaw, string displaceVelocityRaw)
        {
            var c = new SurfaceDeployConfig
            {
                transformName = string.IsNullOrEmpty(transformNameRaw) ? StockCtrlSurfaceTransformName : transformNameRaw.Trim(),
            };
            float range;
            if (!TryParseFiniteFloat(rangeRaw, out range))
                range = StockCtrlSurfaceRangeDeg;
            float angle;
            if (!TryParseFiniteFloat(deployAngleRaw, out angle))
                angle = range;
            c.deployAngleDeg = angle;
            bool displace;
            c.displaceVelocity = !string.IsNullOrEmpty(displaceVelocityRaw)
                && bool.TryParse(displaceVelocityRaw.Trim(), out displace) && displace;
            return c;
        }

        private static bool TryParseFiniteFloat(string raw, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(raw)) return false;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>
        /// Pure: the surface config of a part config's MODULE node. An airbrake's angle takes
        /// stock's sign here: ModuleAeroSurface copies <c>brakeDeployInvert</c> over
        /// <c>deployInvert</c> (decompiled OnAwake and OnStart), so no saved value changes it.
        /// </summary>
        internal static SurfaceDeployConfig ReadSurfaceDeployConfig(ConfigNode module)
        {
            bool airbrake = module.GetValue("name") == "ModuleAeroSurface";
            SurfaceDeployConfig config = ResolveSurfaceDeployConfig(
                module.GetValue("transformName"), module.GetValue("ctrlSurfaceRange"),
                module.GetValue(airbrake ? "aeroDeployAngle" : "deployAngle"), module.GetValue("displaceVelocity"));
            if (!airbrake) return config;
            if (!TryParseFiniteFloat(module.GetValue("ctrlSurfaceRange"), out float range)) range = StockCtrlSurfaceRangeDeg;
            bool invert = bool.TryParse(module.GetValue("brakeDeployInvert")?.Trim(), out bool raw) && raw;
            config.deployAngleDeg = SurfaceDeployDeflection.AirbrakeDeflection(config.deployAngleDeg, range, invert);
            config.airbrake = true;
            return config;
        }

        private static bool TryGetSurfaceDeployConfig(Part prefab, string moduleName, out SurfaceDeployConfig config)
        {
            config = default(SurfaceDeployConfig);
            ConfigNode module = FindModuleNode(prefab?.partInfo?.partConfig, moduleName);
            if (module == null) return false;
            config = ReadSurfaceDeployConfig(module);
            return true;
        }

        private static bool TryGetAeroSurfaceDeployInfo(Part prefab, out SurfaceDeployConfig config)
            => TryGetSurfaceDeployConfig(prefab, "ModuleAeroSurface", out config);

        private static bool TryGetControlSurfaceDeployInfo(Part prefab, out SurfaceDeployConfig config)
            => TryGetSurfaceDeployConfig(prefab, "ModuleControlSurface", out config);

        private static bool TryGetRobotArmScannerDeployAnimations(
            Part prefab, out List<string> animationNames)
        {
            animationNames = null;
            if (prefab == null) return false;

            ConfigNode partConfig = prefab.partInfo?.partConfig;
            if (partConfig == null) return false;

            ConfigNode scannerModule = FindModuleNode(partConfig, "ModuleRobotArmScanner");
            if (scannerModule == null) return false;

            var candidates = new List<string>(3);

            // Priority:
            // 1) editorReachAnimationName often contains the full visible arm articulation preview
            // 2) unpackAnimationName provides a clear stowed/deployed pair
            // 3) animationName is the scan loop (fallback if others are unavailable)
            string[] keys = { "editorReachAnimationName", "unpackAnimationName", "animationName" };
            for (int i = 0; i < keys.Length; i++)
            {
                string name = scannerModule.GetValue(keys[i]);
                if (string.IsNullOrEmpty(name)) continue;

                bool exists = false;
                for (int c = 0; c < candidates.Count; c++)
                {
                    if (string.Equals(candidates[c], name, System.StringComparison.Ordinal))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                    candidates.Add(name);
            }

            if (candidates.Count == 0)
                return false;

            animationNames = candidates;
            return true;
        }

        private static bool HasRoboticModules(Part prefab)
        {
            if (prefab == null || prefab.Modules == null)
                return false;

            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                if (module == null)
                    continue;

                if (FlightRecorder.IsRoboticModuleName(module.moduleName))
                    return true;
            }

            return false;
        }

        private static object TryGetModuleFieldValue(PartModule module, string fieldName)
        {
            if (module == null || module.Fields == null || string.IsNullOrEmpty(fieldName))
                return null;

            try
            {
                BaseField field = module.Fields[fieldName];
                return field != null ? field.GetValue(module) : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool TryGetModuleStringField(
            PartModule module, string fieldName, out string value)
        {
            value = null;
            object raw = TryGetModuleFieldValue(module, fieldName);
            if (raw == null)
                return false;

            value = raw.ToString();
            if (string.IsNullOrEmpty(value))
                return false;

            value = value.Trim();
            return value.Length > 0;
        }

        private static bool TryGetModuleFloatField(
            PartModule module, string fieldName, out float value)
        {
            value = 0f;
            object raw = TryGetModuleFieldValue(module, fieldName);
            if (raw == null)
                return false;

            if (raw is float f)
            {
                value = f;
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }

            if (raw is double d)
            {
                value = (float)d;
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }

            if (raw is int i)
            {
                value = i;
                return true;
            }

            string text = raw.ToString();
            if (string.IsNullOrEmpty(text))
                return false;
            text = text.Trim();

            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return !float.IsNaN(value) && !float.IsInfinity(value);

            string[] split = text.Split(',');
            if (split.Length > 0 &&
                float.TryParse(split[0], NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }

            return false;
        }

        private static bool TryGetModuleIntField(
            PartModule module, string fieldName, out int value)
        {
            value = 0;
            object raw = TryGetModuleFieldValue(module, fieldName);
            if (raw == null)
                return false;

            if (raw is int i)
            {
                value = i;
                return true;
            }

            if (raw is uint ui)
            {
                value = (int)ui;
                return true;
            }

            if (raw is float f && !float.IsNaN(f) && !float.IsInfinity(f))
            {
                value = (int)f;
                return true;
            }

            if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                value = (int)d;
                return true;
            }

            string text = raw.ToString();
            if (string.IsNullOrEmpty(text))
                return false;

            text = text.Trim();
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseRoboticAxis(string axisName, out Vector3 axisLocal)
        {
            axisLocal = Vector3.up;
            if (string.IsNullOrEmpty(axisName))
                return false;

            string normalized = axisName.Trim().ToUpperInvariant();
            if (normalized.Length == 0)
                return false;

            bool negative = normalized.StartsWith("-");
            if (negative)
                normalized = normalized.Substring(1);

            switch (normalized)
            {
                case "X":
                    axisLocal = negative ? -Vector3.right : Vector3.right;
                    return true;
                case "Y":
                    axisLocal = negative ? -Vector3.up : Vector3.up;
                    return true;
                case "Z":
                    axisLocal = negative ? -Vector3.forward : Vector3.forward;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Pure: the local position a Linear servo's recorded value is measured from. Stock puts a
        /// piston's moving half at <c>axis * extension</c> from its parent's zero and drops whatever
        /// position the model was exported at (<c>ModuleRoboticServoPiston.OnVisualizeServo</c> calls
        /// <c>CalcTargetPosition(Vector3.zero, extension, relative: false)</c>, decompiled KSP
        /// 1.12.5). The stock pistons are exported at zero; a mod's may not be.
        /// </summary>
        internal static Vector3 ServoZeroPosition(string moduleName, Vector3 prefabLocalPosition)
        {
            return string.Equals(moduleName, "ModuleRoboticServoPiston", System.StringComparison.Ordinal)
                ? Vector3.zero
                : prefabLocalPosition;
        }

        private static RoboticVisualMode GetRoboticVisualMode(string moduleName)
        {
            if (string.Equals(moduleName, "ModuleRoboticServoPiston", System.StringComparison.Ordinal))
                return RoboticVisualMode.Linear;

            if (string.Equals(moduleName, "ModuleWheelSuspension", System.StringComparison.Ordinal))
                return RoboticVisualMode.Linear;

            if (string.Equals(moduleName, "ModuleRoboticServoRotor", System.StringComparison.Ordinal))
                return RoboticVisualMode.RotorRpm;

            // Wheel motors no longer replay a recorded scalar (which was an unsigned
            // percent-of-max-torque masquerading as RPM). Their spin is derived from the ghost's
            // ground speed each frame — see FlightRecorder.IsWheelMotorSpinModuleName.
            if (FlightRecorder.IsWheelMotorSpinModuleName(moduleName))
                return RoboticVisualMode.WheelGroundSpeed;

            // S3: steering calipers are derived from the ghost's own ground-track heading rate for
            // the same reason wheel spin is — the recorded scalar was a steering INPUT, not an
            // angle. ModuleWheelMotorSteering is already claimed above by the motor test; its
            // caliper is not separately driven (one transform, one visual).
            if (string.Equals(moduleName, "ModuleWheelSteering", System.StringComparison.Ordinal))
                return RoboticVisualMode.WheelSteeringHeading;

            return RoboticVisualMode.Rotational;
        }

        /// <summary>
        /// Reads the wheel's rolling radius for the ghost, from <c>ModuleWheelBase.radius</c> (a
        /// <c>[KSPField]</c>, so it is reachable through <c>module.Fields</c>) scaled by the part's
        /// <c>rescaleFactor</c> — the same product stock uses when it sizes the wheel collider
        /// (<c>wheel.wheelCollider.radius = radius * part.rescaleFactor</c>).
        ///
        /// A wheel motor submodule does not carry the radius itself; it hangs off
        /// <c>ModuleWheelBase</c> on the same part, which is what
        /// <see cref="TryGetWheelBaseModule"/> resolves. Returns
        /// <see cref="GhostPlaybackLogic.DefaultWheelRadiusMeters"/> when the base module or the
        /// field cannot be reached, or when the value is not a usable positive radius.
        /// </summary>
        private static float ResolveWheelRadius(Part prefab, PartModule module, string partName)
        {
            float radius = 0f;
            bool resolved =
                (TryGetWheelBaseModule(prefab, module, out PartModule wheelBase) &&
                 TryGetModuleFloatField(wheelBase, "radius", out radius))
                || TryGetModuleFloatField(module, "radius", out radius);

            float rescale = prefab != null && prefab.rescaleFactor > 0f ? prefab.rescaleFactor : 1f;
            float scaled = radius * rescale;

            if (!resolved || scaled <= GhostPlaybackLogic.MinWheelRadiusMeters ||
                float.IsNaN(scaled) || float.IsInfinity(scaled))
            {
                ParsekLog.Verbose("Ghost",
                    $"Wheel radius unresolved for '{partName}' module={module?.moduleName}; " +
                    $"raw={radius.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"rescale={rescale.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}; " +
                    $"using default {GhostPlaybackLogic.DefaultWheelRadiusMeters.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}m");
                return GhostPlaybackLogic.DefaultWheelRadiusMeters;
            }

            return scaled;
        }

        private static bool TryGetWheelBaseModule(
            Part prefab, PartModule module, out PartModule baseModule)
        {
            baseModule = null;
            if (prefab == null || module == null || prefab.Modules == null)
                return false;

            if (TryGetModuleIntField(module, "baseModuleIndex", out int baseModuleIndex) &&
                baseModuleIndex >= 0 &&
                baseModuleIndex < prefab.Modules.Count)
            {
                baseModule = prefab.Modules[baseModuleIndex];
                if (baseModule != null)
                    return true;
            }

            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule candidate = prefab.Modules[i];
                if (candidate == null)
                    continue;
                if (string.Equals(candidate.moduleName, "ModuleWheelBase", System.StringComparison.Ordinal))
                {
                    baseModule = candidate;
                    return true;
                }
            }

            return false;
        }

        private static bool TryResolveRoboticTransform(
            Part prefab,
            PartModule module,
            string moduleName,
            out string transformName,
            out Vector3 axis,
            out string transformSource)
        {
            transformName = null;
            axis = Vector3.up;
            transformSource = null;

            if (string.Equals(moduleName, "ModuleWheelSuspension", System.StringComparison.Ordinal))
            {
                if (TryGetModuleStringField(module, "suspensionTransformName", out transformName))
                {
                    axis = Vector3.up;
                    transformSource = "suspensionTransformName";
                    return true;
                }
                return false;
            }

            if (string.Equals(moduleName, "ModuleWheelSteering", System.StringComparison.Ordinal))
            {
                if (TryGetModuleStringField(module, "caliperTransformName", out transformName))
                {
                    axis = Vector3.up;
                    transformSource = "caliperTransformName";
                    return true;
                }
                return false;
            }

            if (string.Equals(moduleName, "ModuleWheelMotor", System.StringComparison.Ordinal) ||
                string.Equals(moduleName, "ModuleWheelMotorSteering", System.StringComparison.Ordinal))
            {
                if (TryGetModuleStringField(module, "wheelTransformName", out transformName))
                {
                    axis = Vector3.right;
                    transformSource = "wheelTransformName";
                    return true;
                }

                if (TryGetWheelBaseModule(prefab, module, out PartModule wheelBase) &&
                    TryGetModuleStringField(wheelBase, "wheelTransformName", out transformName))
                {
                    axis = Vector3.right;
                    transformSource = "ModuleWheelBase.wheelTransformName";
                    return true;
                }

                return false;
            }

            if (!TryGetModuleStringField(module, "servoTransformName", out transformName))
                return false;

            transformSource = "servoTransformName";
            if (TryGetModuleStringField(module, "mainAxis", out string axisName))
                TryParseRoboticAxis(axisName, out axis);
            return true;
        }

        private static bool TryGetRoboticCurrentValue(
            PartModule module, string moduleName, out float value)
        {
            value = 0f;

            string[] fieldNames;
            if (string.Equals(moduleName, "ModuleRoboticServoPiston", System.StringComparison.Ordinal))
            {
                fieldNames = new[] { "currentPosition", "position", "targetPosition" };
            }
            else if (string.Equals(moduleName, "ModuleWheelSuspension", System.StringComparison.Ordinal))
            {
                fieldNames = new[]
                {
                    "currentSuspensionOffset",
                    "suspensionOffset",
                    "compression",
                    "suspensionCompression",
                    "suspensionTravel"
                };
            }
            else if (string.Equals(moduleName, "ModuleWheelSteering", System.StringComparison.Ordinal))
            {
                fieldNames = new[] { "steeringAngle", "currentSteering", "steerAngle", "steeringInput" };
            }
            else if (string.Equals(moduleName, "ModuleRoboticServoRotor", System.StringComparison.Ordinal))
            {
                fieldNames = new[] { "currentRPM", "rpm", "targetRPM", "rpmLimit" };
            }
            else if (string.Equals(moduleName, "ModuleWheelMotor", System.StringComparison.Ordinal) ||
                string.Equals(moduleName, "ModuleWheelMotorSteering", System.StringComparison.Ordinal))
            {
                fieldNames = new[]
                {
                    "currentRPM",
                    "rpm",
                    "wheelRPM",
                    "motorRPM",
                    "targetRPM",
                    "driveOutput",
                    "motorOutput",
                    "wheelSpeed"
                };
            }
            else
            {
                fieldNames = new[] { "currentAngle", "angle", "targetAngle" };
            }

            for (int i = 0; i < fieldNames.Length; i++)
            {
                if (TryGetModuleFloatField(module, fieldNames[i], out value))
                {
                    return true;
                }
            }

            if (string.Equals(moduleName, "ModuleWheelMotorSteering", System.StringComparison.Ordinal) &&
                TryGetModuleFloatField(module, "steeringAngle", out value))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Resolves one prefab model transform onto the ghost, through the clone map first and the
        /// mirrored chain as a fallback — the same two-step every other family uses. Returns null
        /// when the source transform lives outside the model subtree (nothing to mirror against).
        /// </summary>
        private static Transform ResolveGhostTransformForPrefabTransform(
            Transform sourceTransform, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            if (sourceTransform == null) return null;
            if (cloneMap != null && cloneMap.TryGetValue(sourceTransform, out Transform ghostT) && ghostT != null)
                return ghostT;
            if (IsDescendantOf(sourceTransform, modelRoot))
                return MirrorTransformChain(sourceTransform, modelRoot, modelNode, cloneMap);
            return null;
        }

        /// <summary>
        /// S3 discovery: the gimbal rings, control surfaces and sun-tracking pivots one part
        /// contributes. All three are read from prefab PartModules exactly as the robotic family is
        /// — named transform field, resolve on the ghost, capture the NEUTRAL localRotation — and
        /// all three are inert (never added) when their transform or authority cannot be read, so a
        /// craft made entirely of unreadable parts costs one empty container.
        ///
        /// Returned as one container rather than three out-parameters because
        /// <c>AddPartVisuals</c> already carries fourteen.
        /// </summary>
        private static SynthesizedMotionGhostInfos TryBuildSynthesizedMotionInfos(
            Part prefab,
            uint persistentId,
            string partName,
            Transform modelRoot,
            Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            if (prefab?.Modules == null || modelRoot == null || modelNode == null)
                return null;

            var result = new SynthesizedMotionGhostInfos();
            int animationGroups = 0;

            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                if (module == null) continue;
                string moduleName = module.moduleName;

                if (string.Equals(moduleName, "ModuleGimbal", System.StringComparison.Ordinal))
                {
                    GimbalGhostInfo gimbal = TryBuildGimbalInfo(
                        prefab, module, persistentId, modelRoot, modelNode, cloneMap);
                    if (gimbal != null)
                    {
                        if (result.gimbals == null) result.gimbals = new List<GimbalGhostInfo>();
                        result.gimbals.Add(gimbal);
                    }
                    continue;
                }

                if (module is ModuleControlSurface)
                {
                    ControlSurfaceGhostInfo surface = TryBuildControlSurfaceInfo(
                        prefab, module, persistentId, modelRoot, modelNode, cloneMap);
                    if (surface != null)
                    {
                        surface.moduleIndex = i;
                        if (result.controlSurfaces == null)
                            result.controlSurfaces = new List<ControlSurfaceGhostInfo>();
                        result.controlSurfaces.Add(surface);
                    }
                    continue;
                }

                if (module is ModuleDeployablePart)
                {
                    SunTrackingGhostInfo tracker = TryBuildSunTrackingInfo(
                        prefab, module, persistentId, modelRoot, modelNode, cloneMap);
                    if (tracker != null)
                    {
                        tracker.moduleIndex = TrackerDeployIndex(prefab, i);
                        if (result.sunTrackers == null)
                            result.sunTrackers = new List<SunTrackingGhostInfo>();
                        result.sunTrackers.Add(tracker);
                    }
                    continue;
                }

                if (string.Equals(moduleName, "ModuleAnimationGroup", System.StringComparison.Ordinal))
                {
                    int ordinal = animationGroups++;
                    ConverterLoopGhostInfo loop = TryBuildConverterLoopInfo(
                        prefab, module, persistentId, partName, modelNode);
                    if (loop != null)
                    {
                        loop.groupOrdinal = ordinal;
                        loop.followsDeploy = AnimationGroupLoopFollowsDeploy(
                            TryGetModuleBoolFieldOrDefault(module, "alwaysActive"),
                            HasEnableDrivenAnimatedModule(prefab));
                        ParsekLog.VerboseRateLimited("GhostVisual", $"converter-loop-driver-{partName}",
                            $"    ConverterLoop '{partName}' pid={persistentId}: driver=" +
                            (loop.followsDeploy ? "deploy" : "converter"), 60.0);
                        if (result.converterLoops == null)
                            result.converterLoops = new List<ConverterLoopGhostInfo>();
                        result.converterLoops.Add(loop);
                    }
                }
            }

            if (result.IsEmpty)
                return null;

            ParsekLog.VerboseRateLimited("GhostVisual", $"synth-motion-{partName}",
                $"Synthesized motion for '{partName}' pid={persistentId}: " +
                $"gimbals={(result.gimbals != null ? result.gimbals.Count : 0)} " +
                $"surfaces={(result.controlSurfaces != null ? result.controlSurfaces.Count : 0)} " +
                $"sunTrackers={(result.sunTrackers != null ? result.sunTrackers.Count : 0)} " +
                $"converterLoops={(result.converterLoops != null ? result.converterLoops.Count : 0)}", 30.0);
            return result;
        }

        /// <summary>
        /// Pure: whether a ModuleAnimationGroup's active loop follows the group's deploy state
        /// rather than a converter. Stock <c>CheckForActivity</c> (KSP 1.12.5, decompiled) plays
        /// the active clip while the group is deployed and ANY <c>IAnimatedModule</c> on the part
        /// reports active (or <c>alwaysActive</c> is set). ModuleResourceScanner, ModuleGPS and
        /// ModuleOrbitalSurveyor report plain <c>isEnabled</c>, which the group's deploy sets, so
        /// a part with one spins whenever deployed. A <c>BaseConverter</c> (drills, ISRUs) reports
        /// <c>IsActivated</c> and stays on the recorded converter edges; ModuleGroundPart reports
        /// <c>isEnabled</c> AND its experiment's <c>Enabled</c>, ModuleOrbitalScanner the overlay
        /// state, neither of which is recorded, so those keep the loop stopped as before.
        /// </summary>
        internal static bool AnimationGroupLoopFollowsDeploy(bool alwaysActive, bool hasEnableDrivenAnimatedModule)
            => alwaysActive || hasEnableDrivenAnimatedModule;

        /// <summary>Pure: the stock IAnimatedModule types whose ModuleIsActive is plain isEnabled.</summary>
        internal static bool IsEnableDrivenAnimatedModuleName(string moduleName)
            => moduleName == "ModuleResourceScanner"
               || moduleName == "ModuleGPS"
               || moduleName == "ModuleOrbitalSurveyor";

        private static bool HasEnableDrivenAnimatedModule(Part prefab)
        {
            if (prefab?.Modules == null) return false;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule m = prefab.Modules[i];
                if (m != null && IsEnableDrivenAnimatedModuleName(m.GetType().Name))
                    return true;
            }
            return false;
        }

        private static GimbalGhostInfo TryBuildGimbalInfo(
            Part prefab, PartModule module, uint persistentId,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            if (!TryGetModuleStringField(module, "gimbalTransformName", out string transformName))
                return null;

            var info = new GimbalGhostInfo { partPersistentId = persistentId };
            info.gimbalRangeDegrees =
                TryGetModuleFloatField(module, "gimbalRange", out float range) && range > 0f
                    ? range
                    : GhostPlaybackLogic.DefaultGimbalRangeDegrees;

            // FindTransformsRecursive, not FindModelTransform: a multi-nozzle engine (Vector,
            // Mammoth) carries several transforms with the same name and all of them gimbal.
            List<Transform> sources = FindTransformsRecursive(prefab.transform, transformName);
            for (int i = 0; i < sources.Count; i++)
            {
                Transform ghostT = ResolveGhostTransformForPrefabTransform(
                    sources[i], modelRoot, modelNode, cloneMap);
                if (ghostT == null) continue;
                info.gimbalTransforms.Add(ghostT);
                // NEUTRAL is the ghost transform's own build pose, not identity: a prefab that
                // ships a pre-canted bell must deflect around ITS pose or the engine snaps
                // straight on the first synthesis frame.
                info.neutralRotations.Add(ghostT.localRotation);
            }

            return info.gimbalTransforms.Count > 0 ? info : null;
        }

        private static ControlSurfaceGhostInfo TryBuildControlSurfaceInfo(
            Part prefab, PartModule module, uint persistentId,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            if (!TryGetModuleStringField(module, "transformName", out string transformName))
                return null;

            var info = new ControlSurfaceGhostInfo { partPersistentId = persistentId };
            info.rangeDegrees =
                TryGetModuleFloatField(module, "ctrlSurfaceRange", out float range) && range > 0f
                    ? range
                    : GhostPlaybackLogic.DefaultControlSurfaceRangeDegrees;
            info.ignorePitch = TryGetModuleBoolFieldOrDefault(module, "ignorePitch");
            info.ignoreYaw = TryGetModuleBoolFieldOrDefault(module, "ignoreYaw");
            info.ignoreRoll = TryGetModuleBoolFieldOrDefault(module, "ignoreRoll");

            List<Transform> sources = FindTransformsRecursive(prefab.transform, transformName);
            for (int i = 0; i < sources.Count; i++)
            {
                Transform ghostT = ResolveGhostTransformForPrefabTransform(
                    sources[i], modelRoot, modelNode, cloneMap);
                if (ghostT == null) continue;
                info.surfaceTransforms.Add(ghostT);
                info.neutralRotations.Add(ghostT.localRotation);
            }

            return info.surfaceTransforms.Count > 0 ? info : null;
        }

        /// <summary>The <see cref="SunTrackingGhostInfo.moduleIndex"/> of the deployable at
        /// <paramref name="index"/>: its own clip's when it is a further one, else the first's.</summary>
        private static int TrackerDeployIndex(Part prefab, int index)
        {
            if (PartStateSeeder.IsFurtherDeployable(prefab.Modules, index)) return index;
            return PartStateSeeder.DeployableHasNoPoseAnimation(((ModuleDeployablePart)prefab.Modules[index]).animationName)
                ? SunTrackingGhostInfo.NoClip : 0;
        }

        private static SunTrackingGhostInfo TryBuildSunTrackingInfo(
            Part prefab, PartModule module, uint persistentId,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            // Only TRACKING deployables get a pivot driver. A fixed panel carries a pivotName field
            // too (stock defaults it to "suntransform"), and slewing that would rotate geometry
            // which never moves in game.
            if (!TryGetModuleBoolField(module, "isTracking", out bool isTracking) || !isTracking)
                return null;
            // Stock turns the pivot by Lerp(rotation, target, deltaTime * trackingSpeed) (decompiled
            // ModuleDeployablePart), so a tracker whose config sets the speed to 0 stands still.
            if (TryGetModuleFloatField(module, "trackingSpeed", out float trackingSpeed) && trackingSpeed == 0f)
                return null;
            // Stock tracks nothing with mode NONE; a vessel is named by its live id, which a replay
            // cannot follow. Either stands still.
            var deployable = (ModuleDeployablePart)module;
            if (deployable.trackingMode == ModuleDeployablePart.TrackingMode.NONE
                || deployable.trackingMode == ModuleDeployablePart.TrackingMode.VESSEL)
                return null;
            if (!TryGetModuleStringField(module, "pivotName", out string pivotName))
                return null;

            Transform sourcePivot = prefab.FindModelTransform(pivotName);
            Transform ghostPivot = ResolveGhostTransformForPrefabTransform(
                sourcePivot, modelRoot, modelNode, cloneMap);
            if (ghostPivot == null)
                return null;

            // Kopernicus drives the panel instead: the module only keeps the deploy state.
            if (TryGetModuleBoolFieldOrDefault(module, "externalControl"))
                return null;

            return new SunTrackingGhostInfo
            {
                partPersistentId = persistentId,
                pitch = TryBuildSunPitch(prefab, module, modelRoot, modelNode, cloneMap),
                pivotTransform = ghostPivot,
                neutralRotation = ghostPivot.localRotation,
                target = deployable.trackingMode,
                alignmentOffsetDegrees = deployable.TrackingAlignmentOffset,
                mirrored = ghostPivot.InverseTransformVector(ghostPivot.rotation * Vector3.right).x < 0f,
                parentSigns = ScaleSigns(ghostPivot.parent),
                // Stock ModuleDeployableSolarPanel rotates its pivot about the pivot's local up.
                axisLocal = Vector3.up
            };
        }

        /// <summary>The axes the scales of a transform and all above it turn around, 1 or -1 each.</summary>
        private static Vector3 ScaleSigns(Transform t)
        {
            if (t == null) return Vector3.one;
            Quaternion rotation = t.rotation;
            return new Vector3(
                t.InverseTransformVector(rotation * Vector3.right).x < 0f ? -1f : 1f,
                t.InverseTransformVector(rotation * Vector3.up).y < 0f ? -1f : 1f,
                t.InverseTransformVector(rotation * Vector3.forward).z < 0f ? -1f : 1f);
        }

        private static bool TryGetModuleBoolField(PartModule module, string fieldName, out bool value)
        {
            value = false;
            object raw = TryGetModuleFieldValue(module, fieldName);
            if (raw == null) return false;
            if (raw is bool b) { value = b; return true; }
            return bool.TryParse(raw.ToString(), out value);
        }

        private static bool TryGetModuleBoolFieldOrDefault(PartModule module, string fieldName)
            => TryGetModuleBoolField(module, fieldName, out bool value) && value;

        /// <summary>
        /// Pure: the displayed angle at a Rotational servo's prefab rest, which the ghost takes
        /// off every recorded angle (<see cref="GhostPlaybackLogic.ComputeRoboticPoseAngleDegrees"/>).
        /// It is the hinge's <c>modelInitialAngle</c> (90 on hinge_03 / hinge_03_s / hinge_04, 0 or
        /// absent elsewhere): only <c>ModuleRoboticServoHinge.UpdatePAWUI</c> adds it to the
        /// displayed angle. Every other servo, and an unreadable or non-finite field, is 0.
        /// </summary>
        internal static float ResolveRoboticPoseAngleOffsetDegrees(
            string moduleName, bool hasModelInitialAngle, float modelInitialAngle)
        {
            if (!string.Equals(moduleName, "ModuleRoboticServoHinge", System.StringComparison.Ordinal))
                return 0f;
            if (!hasModelInitialAngle || float.IsNaN(modelInitialAngle) || float.IsInfinity(modelInitialAngle))
                return 0f;
            return modelInitialAngle;
        }

        /// <summary>
        /// Pure: the value a servo spawns at with no snapshot baseline, chosen so it poses the
        /// prefab rest: the rest's displayed angle for a Rotational servo, 0 otherwise.
        /// </summary>
        internal static float ResolveRoboticDefaultSpawnValue(
            RoboticVisualMode visualMode, float poseAngleOffsetDegrees)
        {
            return visualMode == RoboticVisualMode.Rotational ? poseAngleOffsetDegrees : 0f;
        }

        /// <summary>
        /// Pure: the sleeve names of a <c>ModuleRoboticServoPiston.slaveTransformNames</c> value
        /// ("Sleave0, Sleave1" on the telescoping pistons), split on commas and trimmed, empty
        /// entries dropped. Empty for a single-stage piston.
        /// </summary>
        internal static List<string> ParsePistonSlaveNames(string raw)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(raw)) return names;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim();
                if (name.Length > 0) names.Add(name);
            }
            return names;
        }

        /// <summary>
        /// Binds a telescoping piston's sleeves to its ghost info the way stock's
        /// <c>ModuleRoboticServoPiston.OnStart</c> finds them: each a direct child of the moving
        /// transform's parent, all or none (stock drops every sleeve when one is missing). The
        /// base transform's local position, the far end of the spread, is read from the prefab.
        /// </summary>
        private static void TryBindPistonSlaves(
            Part prefab, PartModule module, string partName, uint persistentId,
            Transform sourceServo, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, RoboticGhostInfo info)
        {
            if (!TryGetModuleStringField(module, "slaveTransformNames", out string rawSlaves))
                return;
            List<string> names = ParsePistonSlaveNames(rawSlaves);
            if (names.Count == 0)
                return;

            string reason = null;
            Transform sourceParent = sourceServo != null ? sourceServo.parent : null;
            Transform sourceBase = null;
            if (sourceParent == null)
                reason = "servo transform has no parent";
            else if (!TryGetModuleStringField(module, "baseTransformName", out string baseName)
                || (sourceBase = prefab.FindModelTransform(baseName)) == null)
                reason = "base transform unresolved";

            Transform[] slaves = null;
            if (reason == null)
            {
                slaves = new Transform[names.Count];
                for (int i = 0; i < names.Count && reason == null; i++)
                {
                    Transform sourceSlave = sourceParent.Find(names[i]);
                    if (sourceSlave == null)
                    {
                        reason = "no sleeve named '" + names[i] + "'";
                        break;
                    }
                    if (!cloneMap.TryGetValue(sourceSlave, out Transform ghostSlave) || ghostSlave == null)
                    {
                        ghostSlave = IsDescendantOf(sourceSlave, modelRoot)
                            ? MirrorTransformChain(sourceSlave, modelRoot, modelNode, cloneMap)
                            : null;
                    }
                    if (ghostSlave == null)
                        reason = "sleeve '" + names[i] + "' not on the ghost";
                    slaves[i] = ghostSlave;
                }
            }

            if (reason != null)
            {
                ParsekLog.Verbose("GhostVisual",
                    $"Piston sleeves not bound for '{partName}' pid={persistentId}: {reason}; " +
                    "the sleeves keep their prefab pose");
                return;
            }

            info.pistonSlaves = slaves;
            info.pistonBaseLocalPos = sourceBase.localPosition;
            ParsekLog.Verbose("GhostVisual",
                $"Piston sleeves bound for '{partName}' pid={persistentId}: count={slaves.Length} " +
                $"names={string.Join(",", names.ToArray())}");
        }

        private static List<RoboticGhostInfo> TryBuildRoboticInfos(
            Part prefab,
            ConfigNode partNode,
            uint persistentId,
            string partName,
            Transform modelRoot,
            Transform modelNode,
            Dictionary<Transform, Transform> cloneMap,
            float partScale)
        {
            if (prefab == null || prefab.Modules == null)
                return null;

            var infos = new List<RoboticGhostInfo>();
            Dictionary<Transform, KonstructionServoTransform> konstructionTransforms = null;
            int roboticModuleIndex = 0;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                if (module == null)
                    continue;

                string moduleName = module.moduleName;
                if (!FlightRecorder.IsRoboticModuleName(moduleName))
                    continue;

                int moduleIndex = roboticModuleIndex;
                roboticModuleIndex++;

                if (InfernalRoboticsServo.IsServoModuleName(moduleName))
                {
                    RoboticGhostInfo joint = TryBuildInfernalJointInfo(prefab, partNode, module, moduleIndex,
                        persistentId, partName, modelRoot, modelNode, cloneMap);
                    if (joint != null) infos.Add(joint);
                    continue;
                }

                if (KonstructionServo.IsServoModuleName(moduleName))
                {
                    if (konstructionTransforms == null)
                        konstructionTransforms = new Dictionary<Transform, KonstructionServoTransform>();
                    RoboticGhostInfo arm = TryBuildKonstructionServoInfo(prefab, module, moduleIndex,
                        persistentId, partName, modelRoot, modelNode, cloneMap, konstructionTransforms);
                    if (arm != null) infos.Add(arm);
                    continue;
                }

                if (!TryResolveRoboticTransform(
                    prefab, module, moduleName, out string servoTransformName, out Vector3 axis, out string transformSource))
                {
                    continue;
                }

                Transform sourceServo = prefab.FindModelTransform(servoTransformName);
                if (sourceServo == null)
                {
                    continue;
                }

                if (!cloneMap.TryGetValue(sourceServo, out Transform ghostServo) || ghostServo == null)
                {
                    if (IsDescendantOf(sourceServo, modelRoot))
                    {
                        ghostServo = MirrorTransformChain(
                            sourceServo, modelRoot, modelNode, cloneMap);
                    }
                    else
                    {
                        continue;
                    }
                }

                float currentValue = 0f;
                TryGetRoboticCurrentValue(module, moduleName, out currentValue);

                RoboticVisualMode visualMode = GetRoboticVisualMode(moduleName);

                bool hasModelInitialAngle =
                    TryGetModuleFloatField(module, "modelInitialAngle", out float modelInitialAngle);
                float poseAngleOffset = visualMode == RoboticVisualMode.Rotational
                    ? ResolveRoboticPoseAngleOffsetDegrees(moduleName, hasModelInitialAngle, modelInitialAngle)
                    : 0f;
                if (poseAngleOffset != 0f)
                    ParsekLog.VerboseRateLimited("GhostVisual", $"servo-pose-offset-{partName}",
                        $"Servo pose offset for '{partName}' pid={persistentId} midx={moduleIndex} " +
                        $"module={moduleName}: modelInitialAngle=" +
                        poseAngleOffset.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                        " taken off every recorded angle", 30.0);

                var info = new RoboticGhostInfo
                {
                    partPersistentId = persistentId,
                    moduleIndex = moduleIndex,
                    moduleName = moduleName,
                    servoTransform = ghostServo,
                    axisLocal = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.up,
                    stowedPos = ServoZeroPosition(moduleName, ghostServo.localPosition),
                    stowedRot = ghostServo.localRotation,
                    visualMode = visualMode,
                    currentValue = currentValue,
                    builtValue = currentValue,
                    poseAngleOffsetDegrees = poseAngleOffset,
                    spawnValue = ResolveRoboticDefaultSpawnValue(visualMode, poseAngleOffset),
                    active = false,
                    wheelRadius = visualMode == RoboticVisualMode.WheelGroundSpeed
                        ? ResolveWheelRadius(prefab, module, partName) * partScale
                        : 0f
                };

                if (visualMode == RoboticVisualMode.Linear
                    && string.Equals(moduleName, "ModuleRoboticServoPiston", System.StringComparison.Ordinal))
                    TryBindPistonSlaves(prefab, module, partName, persistentId, sourceServo, modelRoot,
                        modelNode, cloneMap, info);

                if (ServoFollowerPlanner.IsBreakingGroundServoModuleName(moduleName))
                {
                    TryGetModuleStringField(module, "servoAttachNodes", out string attachNodes);
                    TryGetModuleStringField(module, "servoSrfMeshNames", out string srfMeshNames);
                    ServoAttachConfig config = ServoAttachConfig.FromFieldStrings(attachNodes, srfMeshNames);
                    if (!config.IsEmpty)
                        info.servoAttachConfig = config;
                }

                infos.Add(info);
            }

            return infos.Count > 0 ? infos : null;
        }
    }
}
