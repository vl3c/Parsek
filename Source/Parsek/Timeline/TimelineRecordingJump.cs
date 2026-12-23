using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which Timeline row a click on a recorded flight elsewhere (the Kerbals window) scrolls to.
    /// A flight has one start row, on its first recording; the clicked recording is usually the
    /// flight's last piece, which has none. References no Timeline type, so it stays outside
    /// the dependency knot; <c>TimelineBuilder</c> reads the row rules here.
    /// </summary>
    internal static class TimelineRecordingJump
    {
        /// <summary>How the row was found, for the log. Lower is closer to the clicked recording.</summary>
        internal enum Match
        {
            None,
            SameRecording,
            SameChain,
            SameLaunch,
            SameTree
        }

        /// <summary>
        /// The recording whose start row stands for <paramref name="recordingId"/>: itself when it
        /// has one, else the first piece of its chain, else the start of the same launch in its
        /// tree, else the nearest earlier launch of the tree (a kerbal who came over from another
        /// craft of the mission). Null when the recording is not listed, or nothing in its flight
        /// has a row (an archived flight).
        /// </summary>
        internal static Recording Resolve(string recordingId, IReadOnlyList<Recording> recordings,
            out Match match)
        {
            match = Match.None;
            if (string.IsNullOrEmpty(recordingId) || recordings == null) return null;

            Recording clicked = null;
            for (int i = 0; i < recordings.Count && clicked == null; i++)
            {
                if (recordings[i] != null && recordings[i].RecordingId == recordingId)
                    clicked = recordings[i];
            }
            if (clicked == null) return null;

            Recording best = null;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording candidate = recordings[i];
                if (candidate == null || !HasStartRow(candidate)) continue;
                Match how = Classify(clicked, candidate);
                if (how == Match.None) continue;
                if (best != null
                    && (how > match || (how == match && !IsNearerStart(candidate, best, clicked))))
                    continue;
                best = candidate;
                match = how;
            }
            return best;
        }

        /// <summary>A kerbal's own recording: tagged as an EVA, or named after its only crew.</summary>
        internal static bool IsEvaRecording(Recording rec)
        {
            if (rec == null) return false;
            return !string.IsNullOrEmpty(rec.EvaCrewName) ||
                (rec.CrewEndStates != null && rec.CrewEndStates.Count == 1 &&
                 rec.VesselName != null && rec.CrewEndStates.ContainsKey(rec.VesselName));
        }

        internal static bool IsTreeChildRecording(Recording rec)
            => !string.IsNullOrEmpty(rec.ParentBranchPointId) && !IsEvaRecording(rec);

        /// <summary>
        /// True when the recording gets a start row (Launch or EVA): the first piece of a flight,
        /// not archived and not debris. The Timeline's collector and the jump
        /// into it read the same rule.
        /// </summary>
        internal static bool HasStartRow(Recording rec)
            => rec != null && !rec.Hidden && !rec.IsDebris
                && rec.ChainIndex <= 0 && !IsTreeChildRecording(rec);

        private static Match Classify(Recording clicked, Recording candidate)
        {
            if (ReferenceEquals(clicked, candidate)) return Match.SameRecording;
            if (!string.IsNullOrEmpty(clicked.ChainId)
                && string.Equals(clicked.ChainId, candidate.ChainId, StringComparison.Ordinal))
                return Match.SameChain;
            if (string.IsNullOrEmpty(clicked.TreeId)
                || !string.Equals(clicked.TreeId, candidate.TreeId, StringComparison.Ordinal)
                || IsEvaRecording(candidate))
                return Match.None;
            return VesselLaunchIdentity.RecordingsShareLaunch(clicked, candidate)
                ? Match.SameLaunch
                : Match.SameTree;
        }

        // The latest start at or before the clicked recording's; with none, the earliest start.
        private static bool IsNearerStart(Recording candidate, Recording best, Recording clicked)
        {
            bool candidateBefore = candidate.StartUT <= clicked.StartUT;
            bool bestBefore = best.StartUT <= clicked.StartUT;
            if (candidateBefore != bestBefore) return candidateBefore;
            return candidateBefore
                ? candidate.StartUT > best.StartUT
                : candidate.StartUT < best.StartUT;
        }
    }
}
