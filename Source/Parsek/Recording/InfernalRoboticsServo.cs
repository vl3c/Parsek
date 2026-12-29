using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>The saved fields of one Infernal Robotics servo that say how its joint stands.</summary>
    internal struct InfernalRoboticsServoState
    {
        /// <summary>The servo hangs on its parent by the half that normally moves.</summary>
        public bool swap;
        /// <summary>Degrees when true, metres when false.</summary>
        public bool isRotational;
        public float commandedPosition;
        public float correction0;
        public float correction1;

        // The mod's joint is always built straight, so each time it is built (load, docking) it moves
        // commandedPosition into one of the two corrections (Initialize1: correction_0 when swapped,
        // else correction_1). These sums are what does not change when it does.

        /// <summary>How far the moving-mesh half ("Joint") is drawn back from the part along the axis.</summary>
        internal float MovingMeshCorrection => correction0 + (swap ? commandedPosition : 0f);

        /// <summary>How far the fixed-mesh half ("Base") is drawn back from the part along the axis.</summary>
        internal float FixedMeshCorrection => correction1 + (swap ? 0f : commandedPosition);

        /// <summary>The joint's extension or angle, the same number before and after a rebuild.</summary>
        internal float JointValue => FixedMeshCorrection - MovingMeshCorrection;

        /// <summary>+1 when a growing <see cref="JointValue"/> moves the part along the axis, -1 when swapped.</summary>
        internal float PartDirection => swap ? -1f : 1f;

        /// <summary>
        /// The correction of the half that stays with the parent part, with the joint at
        /// <paramref name="jointValue"/>. The other half never leaves this servo's own part.
        /// </summary>
        internal float ParentHalfCorrection(float jointValue)
            => swap ? FixedMeshCorrection - jointValue : MovingMeshCorrection + jointValue;

        internal float OwnHalfCorrection => swap ? FixedMeshCorrection : MovingMeshCorrection;
    }

    // ==========================================================================================
    // THE ONE PLACE that knows Infernal Robotics' (InfernalRobotics Next, 3.1.22) module names and
    // saved fields, read from its source (docs/dev/mod-compatibility-notes.md, "Infernal Robotics").
    //
    // A Breaking Ground servo turns a transform INSIDE its part and the parts on that side ride it.
    // An Infernal Robotics servo moves the servo PART, with everything attached below it, against
    // its parent (UpdatePosition writes part.orgPos / orgRot of the part and of all its children),
    // and draws one half of its mesh back so that it stays with the parent. The old
    // InfernalRobotics (MuMechToggle) is another module and is not read.
    // ==========================================================================================
    internal static class InfernalRoboticsServo
    {
        internal const string ServoModuleName = "ModuleIRServo_v3";

        /// <summary>The part size choice; its saved factor resizes the model as TweakScale's does.</summary>
        internal const string SizeModuleName = "ModuleIRVariant";
        internal const string SizeFactorKey = "currentFactor";

        internal const string SwapKey = "swap";
        internal const string CommandedPositionKey = "commandedPosition";
        internal const string Correction0Key = "correction_0";
        internal const string Correction1Key = "correction_1";

        // Part config only, never in a save.
        internal const string IsRotationalField = "isRotational";
        internal const string AxisField = "axis";
        internal const string FixedMeshField = "fixedMesh";
        internal const string MovingMeshField = "movingMesh";

        /// <summary>The recorder's source label for a value put together from the fields above.</summary>
        internal const string JointValueSource = "irJointValue";

        internal static bool IsServoModuleName(string moduleName)
            => string.Equals(moduleName, ServoModuleName, StringComparison.Ordinal);

        internal const string ModeField = "mode";
        internal const string RotorModeName = "rotor";

        /// <summary>
        /// A servo set to turn without end (the part menu's Mode, "Rotor"): its angle is a speed's
        /// running sum and is recorded as that speed (<see cref="RoboticSpin"/>).
        /// </summary>
        internal static bool IsRotor<TFields>(TFields fields, string moduleName)
            where TFields : IModuleFieldValues
        {
            return IsServoModuleName(moduleName)
                && fields.TryGetString(ModeField, out string mode)
                && string.Equals(mode, RotorModeName, StringComparison.OrdinalIgnoreCase)
                && fields.TryGetBool(IsRotationalField, out bool isRotational) && isRotational;
        }

        /// <summary>
        /// The live module. False when any field is missing or not finite. A locked, stalled or free
        /// joint needs nothing of its own: commandedPosition is what the mod itself places parts by.
        /// </summary>
        internal static bool TryReadLive<TFields>(TFields fields, out InfernalRoboticsServoState state)
            where TFields : IModuleFieldValues
        {
            state = default(InfernalRoboticsServoState);
            return fields.TryGetBool(SwapKey, out state.swap)
                && fields.TryGetBool(IsRotationalField, out state.isRotational)
                && fields.TryGetFloat(CommandedPositionKey, out state.commandedPosition)
                && fields.TryGetFloat(Correction0Key, out state.correction0)
                && fields.TryGetFloat(Correction1Key, out state.correction1)
                && IsFinite(state.JointValue);
        }

        /// <summary>
        /// The saved MODULE node of a snapshot part. <c>isRotational</c> is not in it: it is left
        /// false for the caller to fill from the part prefab (the joint value does not depend on it).
        /// </summary>
        internal static bool TryReadSaved(ConfigNode module, out InfernalRoboticsServoState state)
        {
            state = default(InfernalRoboticsServoState);
            return module != null
                && bool.TryParse(module.GetValue(SwapKey), out state.swap)
                && TryParse(module.GetValue(CommandedPositionKey), out state.commandedPosition)
                && TryParse(module.GetValue(Correction0Key), out state.correction0)
                && TryParse(module.GetValue(Correction1Key), out state.correction1);
        }

        private static bool TryParse(string text, out float value)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsFinite(value);

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
