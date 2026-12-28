using System;

namespace Parsek
{
    /// <summary>
    /// The buildings a mod adds beside the stock ones, as the ledger names them. Kerbal Konstructs
    /// gives every destructible building of its own the id of the placed object, a Guid, followed by
    /// <c>_&lt;n&gt;</c> when the object is a copy of a stock building
    /// (<c>InstanceUtil.MangleSquadStatic</c>, <c>Destructable.MakeDestructable</c>, decompiled
    /// 1.12.3.0). A stock id is a path (<c>SpaceCenter/LaunchPad/Facility/mainBuilding</c>).
    /// </summary>
    internal static class AddedBuildings
    {
        /// <summary>What the player reads when the mod cannot name the building (it was removed).</summary>
        internal const string UnknownName = "Added building";

        private const int GuidLength = 36;

        /// <summary>
        /// The mod's own name for the placed object of a building id, or null. Set by the mod's
        /// adapter (<c>KerbalKonstructsCompat</c>), so the ledger names no mod type.
        /// </summary>
        private static Func<string, string> nameLookup;

        internal static void SetNameLookup(Func<string, string> lookup)
        {
            nameLookup = lookup;
        }

        /// <summary>
        /// Pure: the placed object an added building's id belongs to
        /// (<c>&lt;guid&gt;</c> or <c>&lt;guid&gt;_3</c>), or null for any other id.
        /// </summary>
        internal static string ObjectIdOf(string buildingId)
        {
            if (buildingId == null || buildingId.Length < GuidLength
                || (buildingId.Length > GuidLength && buildingId[GuidLength] != '_'))
                return null;
            string head = buildingId.Substring(0, GuidLength);
            return Guid.TryParseExact(head, "D", out _) ? head : null;
        }

        /// <summary>The readable name of a placed object; never empty.</summary>
        internal static string DisplayName(string objectId)
        {
            Func<string, string> lookup = nameLookup;
            string name = lookup != null ? lookup(objectId) : null;
            return string.IsNullOrEmpty(name) ? UnknownName : name;
        }

        internal static void ResetForTesting()
        {
            nameLookup = null;
        }
    }
}
