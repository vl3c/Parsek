using System;
using System.Collections.Generic;

namespace Parsek.Display
{
    // The flight-path lines of a ship the map's vessel type filter hides (GhostMapFilter).
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        /// <summary>
        /// PURE: which member of a run to ask the map filter about, for the line ahead that
        /// <paramref name="driverPid"/>'s recording decided; -1 = that recording itself. A chain
        /// decides its line once, from the first member the walk reaches, and in a replay that is
        /// not looped that is a piece flown already or not yet: it has no map vessel, and can have
        /// another type. The ship is the member holding the head.
        /// </summary>
        internal static int FindRunMemberForFilter(
            List<(int index, Recording rec)> members, double headUT, uint driverPid,
            Func<int, Recording, bool> isShown = null)
            => driverPid != 0u ? -1 : FindRunMemberHoldingHead(members, headUT, isShown);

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
            /// marked lines and its sweeps switch them off. Called after each pass over one ship.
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

            /// <summary><see cref="TagFilteredLines"/> for the line ahead, decided once for a whole
            /// run: the ship is the run's member at the head (<see cref="FindRunMemberForFilter"/>).</summary>
            private void TagFilteredRunLines(uint ghostPid, Recording rec, double headUT)
            {
                int member = FindRunMemberForFilter(chainRunMemberScratch, headUT, ghostPid, isMapLineShown);
                if (member < 0)
                {
                    TagFilteredLines(ghostPid, rec);
                    return;
                }
                var held = chainRunMemberScratch[member];
                TagFilteredLines(GhostMapPresence.GetGhostVesselPidForRecording(held.index), held.rec);
            }
        }
    }
}
