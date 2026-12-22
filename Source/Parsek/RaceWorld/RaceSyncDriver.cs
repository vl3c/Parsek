using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Runs the exchange of one session (design 15.3). So far it says, once per session, what is
    /// there to exchange: the standings this player shared before and what they would share now. It
    /// writes nothing.
    /// </summary>
    internal sealed class RaceSyncDriver
    {
        internal const string Tag = "RaceSync";
        /// <summary>What is read from the own model, by whoever reads it.</summary>
        internal const string ExportTag = "RaceExport";

        /// <summary>File names listed in one log line.</summary>
        private const int MaxListed = 5;

        private readonly IRaceFolder folder;
        private readonly string playerId;
        private bool started;

        internal RaceSyncDriver(IRaceFolder folder, string playerId)
        {
            this.folder = folder;
            this.playerId = playerId;
        }

        /// <summary>
        /// The race host's call once the scene's load is over; a second call does nothing. Not
        /// earlier: stock loads the scenario modules in the save's own order, so while the race's
        /// loads the recordings may still be the last game's.
        /// </summary>
        internal void OnSessionStart(IPublicStateSource source, StandingLook look)
        {
            if (started)
                return;
            started = true;
            LogOwnMirror(OwnMirror.Scan(folder, playerId));
            PublicStateResult result;
            try
            {
                result = source.Snapshot();
            }
            catch (Exception ex)
            {
                // The whole model is behind this call. A fault in it costs a share, not the scene.
                ParsekLog.Error(ExportTag, "public state: failed: " + ex);
                return;
            }
            LogPublicState(result, look);
        }

        private static void LogPublicState(PublicStateResult result, StandingLook look)
        {
            PublicState state = result.Shared;
            if (state == null)
            {
                ParsekLog.Info(ExportTag, "public state: notReady reason=" + result.NotReadyReason);
                return;
            }
            ParsekLog.Info(ExportTag, string.Format(CultureInfo.InvariantCulture,
                "public state: recordings={0} trees={1} frontierUT={2:R} digest={3} heldTrees={4}",
                state.Recordings.Count, state.Trees.Count, state.FrontierUT,
                PublicStateDigest.Compute(state, look), state.NotReadyTrees.Count));
            var held = new List<string>();
            foreach (PublicTreeNotReady tree in state.NotReadyTrees)
                held.Add(tree.TreeId + ":" + tree.Reason);
            if (held.Count > 0)
                ParsekLog.Verbose(ExportTag, "public state held trees: " + Listed(held));
        }

        private static void LogOwnMirror(OwnMirrorState mirror)
        {
            if (mirror.ListReason != null)
            {
                ParsekLog.Warn(Tag, "own mirror: not read, reason=" + mirror.ListReason);
                return;
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag, string.Format(ic,
                "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}",
                mirror.Standings.Count, mirror.Latest != null ? mirror.Latest.Seq : 0,
                mirror.ChainBrokenAt == 0 ? "ok" : "broken at=" + mirror.ChainBrokenAt.ToString(ic),
                mirror.Gaps, mirror.Ignored.Count, mirror.Refused.Count));
            if (mirror.Ignored.Count > 0)
                ParsekLog.Verbose(Tag, "own mirror ignored: " + Listed(mirror.Ignored));
            if (mirror.Refused.Count > 0)
                ParsekLog.Verbose(Tag, "own mirror refused: " + Listed(mirror.Refused));
        }

        private static string Listed(List<string> names)
        {
            return string.Join(", ", names.GetRange(0, Math.Min(MaxListed, names.Count)))
                + (names.Count > MaxListed ? ", ..." : "");
        }
    }
}
