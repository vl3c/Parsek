using UnityEngine;

namespace Parsek
{
    // The placement half of the seam between two recordings (SeamCarry).
    internal sealed partial class ParsekFlightGhostPositioner : ISeamCarryPositioner
    {
        void ISeamCarryPositioner.CarryOn(GhostPlaybackState state, Vector3d worldOffset)
        {
            GameObject ghost = state?.ghost;
            if (ghost == null)
                return;
            ghost.transform.position += (Vector3)worldOffset;
            for (int k = host.ghostPosEntries.Count - 1; k >= 0; k--)
            {
                ParsekFlight.GhostPosEntry entry = host.ghostPosEntries[k];
                if (entry.ghost != ghost)
                    continue;
                entry.seamCarryOffset = worldOffset;
                host.ghostPosEntries[k] = entry;
                return;
            }
        }

        Vector3d ISeamCarryPositioner.MassShiftOf(GhostPlaybackState state) => PlacedMassShift(state?.ghost);
    }
}
