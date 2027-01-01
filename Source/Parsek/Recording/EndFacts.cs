using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a recording says about its own end beyond the ending itself: the biome it ended in
    /// (Timeline, Missions and Recordings texts) and the resources, stored parts and crew aboard
    /// (the Status hover's used / carried clause). A stop that captures the vessel writes them
    /// (<c>SnapshotVessel</c>, <c>BuildCaptureRecording</c>); a scene exit, a
    /// commit and a save of a flight cut short take no such capture, so they read the same facts
    /// here from the ending they stamped and the end snapshot they took
    /// (todo END-FACTS-NOT-SAVED). The caller brings what needs the running game: the biome at a
    /// place and the crew traits of a snapshot.
    /// </summary>
    internal static class EndFacts
    {
        private const string Tag = "EndFacts";

        /// <summary>
        /// The end snapshot each of <paramref name="recordings"/> holds before the finalization, so
        /// <see cref="TakeForFinalizedTree"/> can tell a snapshot taken at the end from an older
        /// one, whose amounts are not those of the end.
        /// </summary>
        internal static Dictionary<Recording, ConfigNode> SnapshotsBeforeFinalize(IEnumerable<Recording> recordings)
        {
            var before = new Dictionary<Recording, ConfigNode>();
            if (recordings == null)
                return before;
            foreach (Recording rec in recordings)
                if (rec != null)
                    before[rec] = rec.VesselSnapshot;
            return before;
        }

        /// <summary>
        /// Gives every one of a finalized tree's <paramref name="recordings"/> that has an ending
        /// its end facts. Runs once all endings are final (the scene-leave verdict on a chuted craft
        /// included). A committed recording keeps what it has, unless it is the one being flown.
        /// </summary>
        internal static void TakeForFinalizedTree(
            IEnumerable<Recording> recordings,
            string activeRecordingId,
            string treeName,
            Dictionary<Recording, ConfigNode> snapshotsBefore,
            Func<string, bool> isCommitted,
            Func<string, double, double, string> resolveBiome,
            Func<ConfigNode, Dictionary<string, int>> crewOf)
        {
            if (recordings == null)
                return;
            int biomes = 0, amounts = 0, committed = 0;
            foreach (Recording rec in recordings)
            {
                if (rec == null || !rec.TerminalStateValue.HasValue)
                    continue;
                if (!string.Equals(rec.RecordingId, activeRecordingId, StringComparison.Ordinal)
                    && isCommitted != null && isCommitted(rec.RecordingId))
                {
                    committed++;
                    continue;
                }
                if (TakeBiome(rec, resolveBiome))
                    biomes++;
                ConfigNode before = null;
                snapshotsBefore?.TryGetValue(rec, out before);
                if (!ReferenceEquals(before, rec.VesselSnapshot) && TakeAmounts(rec, crewOf))
                    amounts++;
            }
            ParsekLog.Info(Tag,
                $"End facts taken: tree='{treeName}' " +
                $"biomes={biomes} amounts={amounts} committedKept={committed}");
        }

        /// <summary>
        /// The biome of a recording that ended on the ground or in the water, at its
        /// <see cref="Recording.TerminalPosition"/>: body-fixed, unlike a flat point of a Relative
        /// section. Every other ending names a body, not a place on it. False when nothing was
        /// resolved (the recording keeps what it has).
        /// </summary>
        internal static bool TakeBiome(
            Recording rec, Func<string, double, double, string> resolveBiome)
        {
            if (rec == null || !rec.TerminalPosition.HasValue
                || (rec.TerminalStateValue != TerminalState.Landed
                    && rec.TerminalStateValue != TerminalState.Splashed))
                return false;
            SurfacePosition at = rec.TerminalPosition.Value;
            string biome = resolveBiome(at.body, at.latitude, at.longitude);
            if (string.IsNullOrEmpty(biome))
                return false;
            rec.EndBiome = biome;
            rec.MarkFilesDirty();
            ParsekLog.Verbose(Tag,
                $"End biome: rec={rec.RecordingId} '{rec.VesselName}' terminal={rec.TerminalStateValue} " +
                $"biome='{biome}' body={at.body}");
            return true;
        }

        /// <summary>
        /// The resources, stored parts and crew of <paramref name="rec"/>'s end snapshot. The
        /// caller vouches that the snapshot was taken at the end. Not for a destroyed ship (what
        /// was lost with it is not what the flight used) nor for debris, which has no such line.
        /// </summary>
        internal static bool TakeAmounts(
            Recording rec, Func<ConfigNode, Dictionary<string, int>> crewOf)
        {
            if (rec?.VesselSnapshot == null || rec.IsDebris
                || !rec.TerminalStateValue.HasValue
                || rec.TerminalStateValue == TerminalState.Destroyed)
                return false;
            string taken = rec.TakeEndAmounts(rec.VesselSnapshot, crewOf);
            rec.MarkFilesDirty();
            ParsekLog.Info(Tag,
                $"End amounts from the end snapshot: rec={rec.RecordingId} '{rec.VesselName}' " +
                $"terminal={rec.TerminalStateValue} {taken}");
            return true;
        }

        /// <summary>
        /// The recording whose start amounts stand for <paramref name="rec"/>: itself, or, for a
        /// piece the optimizer cut from a flight (the last piece holds the end amounts, the first
        /// the start), the piece that flight started with. The walk back stops at a piece with end
        /// amounts of its own, which is an earlier flight of the chain. Null: no start is known.
        /// </summary>
        internal static Recording StartOf(Recording rec, Func<Recording, Recording> predecessorOf)
        {
            if (rec == null || rec.HasStartAmounts)
                return rec;
            if (!rec.HasEndAmounts || string.IsNullOrEmpty(rec.ChainId))
                return null;
            Recording piece = predecessorOf(rec);
            while (piece != null && !piece.HasEndAmounts && piece.ChainIndex < rec.ChainIndex)
            {
                if (piece.HasStartAmounts)
                    return piece;
                rec = piece;
                piece = predecessorOf(rec);
            }
            return null;
        }
    }
}
