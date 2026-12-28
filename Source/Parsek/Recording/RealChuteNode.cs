namespace Parsek
{
    /// <summary>
    /// The names of RealChute's module node and of its canopy children, as that mod persists them,
    /// plus the one key Parsek adds. A leaf: the readers of RealChute's module and of Ferram's
    /// (<see cref="FerramChuteRead"/>, which writes this shape) all take the names from here.
    /// </summary>
    internal static class RealChuteNode
    {
        internal const string ModuleName = "RealChuteModule";
        internal const string CanopyNodeName = "PARACHUTE";
        internal const string StateName = "depState";
        internal const string DeployAltName = "deploymentAlt";
        internal const string PreDeployedDiameterName = "preDeployedDiameter";
        internal const string DeployedDiameterName = "deployedDiameter";
        internal const string DeploymentSpeedName = "deploymentSpeed";
        internal const string TimeName = "time";

        /// <summary>Written by <see cref="FerramChuteRead"/> only: the canopy's diameter, not
        /// RealChute's share, grows evenly over the opening.</summary>
        internal const string EvenDiameterGrowthKey = "evenDiameterGrowth";
    }
}
