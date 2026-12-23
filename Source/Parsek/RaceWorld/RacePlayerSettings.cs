using System;

namespace Parsek
{
    /// <summary>
    /// What a player may change in a running race: today where its shared folder is (multiplayer T-12;
    /// the name and look, and moving the race to an empty folder, come with R1-18). It writes this PC's
    /// <c>local.cfg</c> only.
    /// </summary>
    internal static class RacePlayerSettings
    {
        private const string Tag = "Race";

        /// <summary>The choice was accepted and <c>local.cfg</c> could not be written; followed by why.</summary>
        internal const string LocalNotWritten = "local-not-written";

        /// <summary>
        /// Points the session at the same race in another folder. False with a
        /// <see cref="RaceSetupReasons"/> reason, <see cref="RaceSession.ReasonOtherRace"/> or
        /// <see cref="LocalNotWritten"/>; the folder and the file then stay as they were.
        /// </summary>
        internal static bool TrySetFolder(RaceSession session, string typed, IRaceFolder own,
            Func<string, IRaceSharedFolder> open, out string reason)
        {
            string frozen, folder = null;
            if (!RaceFreeze.WritesAllowed(out frozen))
                reason = RaceSetupReasons.With(RaceSetupReasons.Frozen, frozen);
            else
                reason = RaceSavePlan.CheckFolderPath(typed, out folder);
            if (reason == null)
            {
                IRaceSharedFolder shared = open(folder);
                reason = RaceFolderCheck.CheckUsable(shared, folder.Length)
                    ?? CheckHoldsThisRace(session.Runtime.ReadFolderState(shared));
            }
            string before = session.HasFolder ? "set" : "missing";
            bool samePath = folder != null && folder == session.Local?.SharedFolderPath;
            if (reason == null)
                reason = Store(session, folder, own);
            if (reason == null)
                ParsekLog.Info(Tag, samePath ? "Folder kept: same path case=same-race"
                    : "Folder changed: before=" + before + " case=same-race");
            else
                ParsekLog.Info(Tag, "Folder change refused: reason=" + reason);
            return reason == null;
        }

        private static string CheckHoldsThisRace(string state)
        {
            if (state == RaceStatus.FolderOk || state == RaceSession.ReasonOtherRace)
                return state == RaceStatus.FolderOk ? null : state;
            string why = state.Substring(RaceStatus.FolderNoRacePrefix.Length);
            return why == RaceReadReasons.NotFound ? RaceSetupReasons.FolderNoRace
                : why == RaceLinkCodec.ReasonFormatNewer ? RaceSetupReasons.RaceFormatNewer
                : RaceSetupReasons.With(RaceSetupReasons.RaceUnreadable, why);
        }

        private static string Store(RaceSession session, string folder, IRaceFolder own)
        {
            // Everything else the file holds stays: only the folder is this change's.
            RaceLocal local = session.Local ?? new RaceLocal { DisplayName = session.DisplayName, Look = session.Look };
            string before = local.SharedFolderPath, reason;
            byte[] bytes;
            local.SharedFolderPath = folder;
            if (RaceSavePlan.TryFormatLocal(local, out bytes, out reason))
            {
                if (own.SafeWriteOver(RaceManifestCodec.LocalFileName, bytes, out reason))
                {
                    session.UseLocal(local);
                    return null;
                }
                reason = RaceSetupReasons.With(LocalNotWritten, reason);
            }
            local.SharedFolderPath = before;
            return reason;
        }
    }
}
