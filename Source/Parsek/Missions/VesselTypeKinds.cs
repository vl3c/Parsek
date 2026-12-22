namespace Parsek
{
    /// <summary>
    /// The vessel kinds a chosen ship type never lands on and never comes from
    /// (design-vessel-and-mission-names.md ruling 11). A leaf with no Parsek dependency, so the
    /// stock writer and the name store can both ask it without a cycle between them.
    /// </summary>
    internal static class VesselTypeKinds
    {
        /// <summary>
        /// Debris, a space object, unknown, an EVA kerbal, a flag, deployed science and dropped /
        /// deployed ground parts. Stock refuses renaming EVA kerbals and flags; a ship is never
        /// retyped into, or out of, one of these by a Parsek write. Pure.
        /// </summary>
        internal static bool IsRefused(VesselType t)
        {
            switch (t)
            {
                case VesselType.Debris:
                case VesselType.SpaceObject:
                case VesselType.Unknown:
                case VesselType.EVA:
                case VesselType.Flag:
                case VesselType.DeployedScienceController:
                case VesselType.DeployedSciencePart:
                case VesselType.DroppedPart:
                case VesselType.DeployedGroundPart:
                    return true;
                default:
                    return false;
            }
        }
    }
}
