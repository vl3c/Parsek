using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Runs the exchange of one session (design 15.3). So far it says, once per session, what is
    /// there to exchange: the state of the own mirror. It writes nothing.
    /// </summary>
    internal sealed class RaceSyncDriver
    {
        internal const string Tag = "RaceSync";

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
        internal void OnSessionStart()
        {
            if (started)
                return;
            started = true;
            LogOwnMirror(OwnMirror.Scan(folder, playerId));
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
            LogNames("ignored", mirror.Ignored);
            LogNames("refused", mirror.Refused);
        }

        private static void LogNames(string what, List<string> names)
        {
            if (names.Count == 0)
                return;
            ParsekLog.Verbose(Tag, "own mirror " + what + ": "
                + string.Join(", ", names.GetRange(0, Math.Min(MaxListed, names.Count)))
                + (names.Count > MaxListed ? ", ..." : ""));
        }
    }
}
