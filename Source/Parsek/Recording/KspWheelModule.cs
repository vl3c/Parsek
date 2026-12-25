using System;

namespace Parsek
{
    /// <summary>
    /// The names KSPWheel (the wheel library of Kerbal Foundries and other packs) saves a part's state
    /// under, which the recorder and the part size readers ask for. What the modules move is <c>KspWheelSpec</c>.
    /// </summary>
    internal static class KspWheelModule
    {
        internal const string BaseModuleName = "KSPWheelBase";
        internal const string DeploymentModuleName = "KSPWheelDeployment";
        internal const string GearModuleName = "KSPWheelAdjustableGear";
        internal const string SidedModelModuleName = "KSPWheelSidedModel";
        internal const string ScaleField = "scale";
        internal const string StateField = "persistentState";
        private const string BrokenState = "BROKEN";

        internal static bool IsFoldedState(string state)
            => state != null && state.Trim().StartsWith("RETRACT", StringComparison.OrdinalIgnoreCase);

        internal static bool IsBrokenState(string state)
            => string.Equals(state?.Trim(), BrokenState, StringComparison.OrdinalIgnoreCase);
    }
}
