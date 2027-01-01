namespace Parsek.Display
{
    // The flight-path lines of a ship the map's vessel type filter hides (GhostMapFilter).
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        internal sealed partial class Driver
        {
            // How many entries of each pending list already belong to a ship asked about.
            private int taggedLegs;
            private int taggedArcs;
            private int taggedBridges;

            private void BeginFilterTags()
            {
                taggedLegs = 0;
                taggedArcs = 0;
                taggedBridges = 0;
            }

            /// <summary>
            /// Marks every line the walk has decided since the last call as not drawn when the map
            /// filter hides the ship it was decided for. The walk runs on all the same, so who owns
            /// which line and where the ship's icon sits stay as they are; the draw pass skips the
            /// marked lines and its sweeps switch them off. Called after each pass over one ship: a
            /// line ahead belongs to the ship that will fly it, also where another recording of its
            /// chain holds it.
            /// </summary>
            private void TagFilteredLines(uint ghostPid, Recording rec)
            {
                if (pendingDraws.Count == taggedLegs && pendingForwardArcs.Count == taggedArcs
                    && pendingBridges.Count == taggedBridges)
                    return;
                bool hidden = GhostMapFilter.Hides(ghostPid, rec, GhostMapPresence.ResolveShownType(rec));
                if (rec != null)
                    GhostMapFilter.NoteLines(rec.RecordingId, ghostPid, hidden);
                if (hidden)
                {
                    for (int i = taggedLegs; i < pendingDraws.Count; i++)
                    {
                        PendingLegDraw leg = pendingDraws[i];
                        leg.filteredOut = true;
                        pendingDraws[i] = leg;
                    }
                    for (int i = taggedArcs; i < pendingForwardArcs.Count; i++)
                    {
                        PendingForwardArcDraw arc = pendingForwardArcs[i];
                        arc.filteredOut = true;
                        pendingForwardArcs[i] = arc;
                    }
                    for (int i = taggedBridges; i < pendingBridges.Count; i++)
                    {
                        PendingBridgeDraw bridge = pendingBridges[i];
                        bridge.filteredOut = true;
                        pendingBridges[i] = bridge;
                    }
                }
                taggedLegs = pendingDraws.Count;
                taggedArcs = pendingForwardArcs.Count;
                taggedBridges = pendingBridges.Count;
            }
        }
    }
}
