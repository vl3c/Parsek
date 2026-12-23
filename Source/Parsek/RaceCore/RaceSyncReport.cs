using System;

namespace Parsek
{
    /// <summary>How far a look at the rivals' folders is.</summary>
    internal enum RivalsLook
    {
        /// <summary>Every rival's newest share was looked at.</summary>
        Done,
        UnderWay,
        /// <summary>A folder could not be read. The next look tries again.</summary>
        Failed,
        /// <summary>The shared folder went away meanwhile.</summary>
        Offline,
    }

    /// <summary>Where the exchange of a save stands, for the line in Settings (design 7.2).</summary>
    internal struct RaceSyncReport
    {
        /// <summary>A reason of <see cref="RaceFreeze"/> while no race file may be written; null when it may.</summary>
        internal string Freeze;
        internal bool InFlight;
        /// <summary>When the shared folder was last asked, in UTC; null before the first time in this scene, and after a fault.</summary>
        internal DateTime? LookedAt;
        internal SyncOutcome Outcome;
        internal ShareState Share;
        /// <summary>Why this player's results do not go out; null when they do. One of <see cref="RaceSync"/>'s reasons.</summary>
        internal string WaitsFor;
        /// <summary>This player's standings that are not in the shared folder yet.</summary>
        internal int ToSend;
        /// <summary><see cref="SyncResult.ImportHold"/>.</summary>
        internal string ImportHold;
        /// <summary>Of the rivals' files.</summary>
        internal int FilesDone, FilesTotal;
        internal RivalsLook Rivals;
        /// <summary><see cref="SyncResult.IsArriving"/>.</summary>
        internal bool IsArriving;
        /// <summary><see cref="SyncResult.NeverOut"/>.</summary>
        internal int NeverOut;

        /// <param name="last">Null before the first run, and after a fault.</param>
        internal static RaceSyncReport Of(SyncResult last, bool inFlight, DateTime lookedAt, string freeze, RivalsLook rivals)
        {
            var report = new RaceSyncReport { Freeze = freeze, InFlight = inFlight };
            if (last == null)
                return report;
            report.LookedAt = lookedAt;
            report.Outcome = last.Outcome;
            report.Share = last.Share;
            report.WaitsFor = last.ShareReason ?? last.Reason;
            report.ToSend = last.ShareLeft;
            report.ImportHold = last.ImportHold;
            report.FilesDone = last.FilesDone;
            report.FilesTotal = last.FilesTotal;
            report.Rivals = rivals;
            report.IsArriving = last.IsArriving;
            report.NeverOut = last.NeverOut;
            return report;
        }
    }
}
