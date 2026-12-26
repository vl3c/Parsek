using System;

namespace Parsek
{
    /// <summary>
    /// Which Destroyed endings the replay ends without an explosion. Pure over the trajectory, so
    /// the ghost playback and the rewatch's line end read one answer.
    /// </summary>
    internal static class RemovedPieceEnding
    {
        /// <summary>A Destroyed ending that is quiet
        /// (<see cref="IPlaybackTrajectory.QuietDestroyedEnd"/>): a recording answers with its own
        /// mark, or with <see cref="IsRemovedSeparatorEnd"/> when it was made before the recorder
        /// told a removal from an explosion.</summary>
        internal static bool IsQuietDestroyedEnd(IPlaybackTrajectory traj)
        {
            return traj != null
                && traj.TerminalStateValue == TerminalState.Destroyed
                && traj.QuietDestroyedEnd;
        }

        /// <summary>
        /// Pure: a lone stack separator that ends Destroyed about a second after it came off and
        /// lost no part first: KerbalFX BlastFX takes it out of the game then (0.90 and 0.92 s in
        /// the owner's Duna flight of 2026-12-26). Recordings made before the recorder told such
        /// a removal from an explosion carry nothing else to know it by.
        /// </summary>
        internal static bool IsRemovedSeparatorEnd(IPlaybackTrajectory traj)
        {
            if (traj == null || !traj.IsDebris || traj.TerminalStateValue != TerminalState.Destroyed)
                return false;
            double seconds = traj.EndUT - traj.StartUT;
            if (!(seconds >= RemovedSeparatorMinSeconds && seconds <= RemovedSeparatorMaxSeconds))
                return false;
            if (traj.PartEvents != null)
                for (int i = 0; i < traj.PartEvents.Count; i++)
                    if (traj.PartEvents[i].eventType == PartEventType.Destroyed)
                        return false;
            ConfigNode[] parts = (traj.GhostVisualSnapshot ?? traj.VesselSnapshot)?.GetNodes("PART");
            return parts != null && parts.Length == 1 && IsStackSeparatorPartName(parts[0].GetValue("name"));
        }

        internal const double RemovedSeparatorMinSeconds = 0.5;
        internal const double RemovedSeparatorMaxSeconds = 1.5;

        // The part names BlastFX's own ring list matches: stock's and Making History's
        // Separator_N, the older stackSeparator family, and ReStock+'s restock-separator-N.
        internal static bool IsStackSeparatorPartName(string partName)
        {
            return !string.IsNullOrEmpty(partName)
                && (partName.StartsWith("Separator", StringComparison.Ordinal)
                    || partName.StartsWith("stackSeparator", StringComparison.Ordinal)
                    || partName.StartsWith("restock-separator", StringComparison.Ordinal));
        }
    }
}
