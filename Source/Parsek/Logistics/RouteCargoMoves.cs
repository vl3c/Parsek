using System;

namespace Parsek.Logistics
{
    /// <summary>
    /// What a supply route really moved into or out of a vessel, told at the write by the three
    /// writers (<see cref="LiveDeliveryWriters"/>, <see cref="LiveOriginDebitWriters"/>,
    /// <see cref="LiveInventoryPickupWriter"/>). A listener that compares a vessel with an
    /// earlier picture of it uses this to keep Parsek's own transfer apart from what the player
    /// did (<see cref="ParsekFlightPostSwitchAutoRecord"/>). Main thread only.
    /// </summary>
    internal static class RouteCargoMoves
    {
        /// <summary>Vessel persistentId, resource name, amount (positive in, negative out).</summary>
        internal static event Action<uint, string, double> ResourceMoved;

        /// <summary>Vessel persistentId, stored part name, units and inventory slots (both
        /// positive in, negative out; slots 0 when a stack only grew or shrank).</summary>
        internal static event Action<uint, string, int, int> StoredPartsMoved;

        internal static void NoteResource(Vessel vessel, string resourceName, double amount)
        {
            if (ReferenceEquals(vessel, null) || string.IsNullOrEmpty(resourceName) || amount == 0.0) return;
            ResourceMoved?.Invoke(vessel.persistentId, resourceName, amount);
        }

        internal static void NoteStoredParts(Vessel vessel, string partName, int units, int slots)
        {
            if (ReferenceEquals(vessel, null) || string.IsNullOrEmpty(partName) || (units == 0 && slots == 0)) return;
            StoredPartsMoved?.Invoke(vessel.persistentId, partName, units, slots);
        }
    }
}
