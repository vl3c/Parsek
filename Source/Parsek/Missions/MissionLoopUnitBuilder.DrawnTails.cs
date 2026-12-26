using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A looped or route ship is drawn all through its flight (owner ruling 2026-12-26): where nobody recorded it, and
    // after its last recording, its ghost goes on past the recording's end (LoopTails).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Shorter than one drawn frame: the next recording takes over in time.</summary>
        internal const double MinDrawnTailSeconds = 0.02;

        /// <summary>
        /// <paramref name="windows"/> with the time each ship is drawn past the end of a recording: up to the start of its
        /// next one, and after its last one to <paramref name="spanEndUT"/> when it flew on. Called after every launch is
        /// timed, because a tail is drawn and never timed. No tail for a recording the mission's selection cuts short, before
        /// one it leaves out, for a dropped stage, and for a ship that was destroyed, recovered, docked or boarded. The given
        /// windows themselves when there is none. Pure.
        /// </summary>
        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> WithDrawnTails(
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, MissionStructure structure,
            IReadOnlyList<Recording> committed, Dictionary<string, int> indexById, double spanEndUT)
        {
            if (windows == null || structure == null || committed == null || indexById == null)
                return windows;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> drawn = null;
            foreach (MissionThroughLine line in MissionThroughLineBuilder.Build(structure).ByHeadId.Values)
            {
                List<int> pieces = PiecesInOrder(line, committed, indexById);
                for (int p = 0; p < pieces.Count; p++)
                {
                    Recording rec = committed[pieces[p]];
                    if (rec.IsDebris || !windows.TryGetValue(pieces[p], out GhostPlaybackLogic.LoopUnit.MemberWindow window)
                        || window.EndUT < rec.EndUT - LoopTiming.BoundaryEpsilon)
                        continue;
                    Recording next = p + 1 < pieces.Count ? committed[pieces[p + 1]] : null;
                    double untilUT = next == null ? (FliesOn(rec) ? spanEndUT : double.NaN)
                        : windows.TryGetValue(pieces[p + 1], out GhostPlaybackLogic.LoopUnit.MemberWindow after)
                            && after.EndUT > window.EndUT ? after.StartUT : double.NaN;
                    if (!(untilUT - window.EndUT > MinDrawnTailSeconds))
                        continue;
                    drawn = drawn ?? new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>(windows);
                    drawn[pieces[p]] = new GhostPlaybackLogic.LoopUnit.MemberWindow(
                        window.StartUT, untilUT, window.EndUT, next?.RecordingId);
                }
            }
            return drawn ?? windows;
        }

        private static List<int> PiecesInOrder(
            MissionThroughLine line, IReadOnlyList<Recording> committed, Dictionary<string, int> indexById)
        {
            var pieces = new List<int>();
            foreach (string id in line.MemberLegIds)
                if (id != null && indexById.TryGetValue(id, out int at) && committed[at] != null)
                    pieces.Add(at);
            pieces.Sort((a, b) =>
            {
                int byStart = committed[a].StartUT.CompareTo(committed[b].StartUT);
                return byStart != 0 ? byStart : a.CompareTo(b);
            });
            return pieces;
        }

        private static bool FliesOn(Recording rec)
            => rec.TerminalStateValue == TerminalState.Orbiting || rec.TerminalStateValue == TerminalState.SubOrbital
                || rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed;
    }
}
