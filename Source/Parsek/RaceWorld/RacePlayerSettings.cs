using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What a shared folder is to the running race.</summary>
    internal enum RaceFolderUse
    {
        /// <summary>It cannot be used; a reason says why.</summary>
        None,
        /// <summary>It holds this race.</summary>
        ThisRace,
        /// <summary>It holds this player's own folder and no race file, so it is this race's and the file is put back.</summary>
        PutBack,
        /// <summary>It holds no race and no players: the race can move there, once the player has said so.</summary>
        MoveHere,
    }

    /// <summary>
    /// What a player may change in a running race (multiplayer plan R1-18; design 7.2): where its shared
    /// folder is, his name and his look. The Settings window and the automation seam come through here,
    /// so both are refused for the same reasons.
    ///
    /// <para>All of it is this PC's <c>local.cfg</c>. The shared folder gets a file only where one is
    /// missing: this player's join record and, in a folder without one, the race file, both from the
    /// save's own copies. A name or look goes out with the player's next standing; the join record is
    /// never written again.</para>
    /// </summary>
    internal static class RacePlayerSettings
    {
        private const string Tag = "Race";

        /// <summary>The choice was accepted and <c>local.cfg</c> could not be written; followed by why.</summary>
        internal const string LocalNotWritten = "local-not-written";

        /// <summary>The save's own copy of the race or join file is gone or damaged, so it cannot be put into a folder without one.</summary>
        internal const string OwnFilesUnreadable = "own-files-unreadable";

        /// <summary>What a folder is to the race, before the player decides. Writes and removes one small test file.</summary>
        internal static RaceFolderUse CheckFolder(RaceSession session, string typed,
            Func<string, IRaceSharedFolder> open, out string reason)
        {
            RaceFolderUse use;
            reason = Inspect(session, typed, open, out _, out _, out use);
            return use;
        }

        /// <summary>Looks at the folder the race has now and leaves what it found in <see cref="RaceSession.FolderSeen"/>.</summary>
        internal static void CheckOwnFolder(RaceSession session, Func<string, IRaceSharedFolder> open)
        {
            string reason;
            RaceFolderUse use = CheckFolder(session, session.HasFolder ? session.Local.SharedFolderPath : null, open, out reason);
            session.NoteFolder(use == RaceFolderUse.ThisRace ? null : reason ?? RaceSetupReasons.FolderNoRace);
            ParsekLog.Info(Tag, "Folder checked: " + session.FolderSeen);
        }

        /// <summary>
        /// Points the race at another folder. False with a <see cref="RaceSetupReasons"/> reason,
        /// <see cref="RaceSession.ReasonOtherRace"/>, <see cref="OwnFilesUnreadable"/> or
        /// <see cref="LocalNotWritten"/>; both folders and <c>local.cfg</c> then stay as they were.
        /// </summary>
        /// <param name="moveHere">The player agreed to move the race; without it a folder with no race is refused.</param>
        internal static bool TrySetFolder(RaceSession session, string typed, bool moveHere, IRaceFolder own,
            Func<string, IRaceSharedFolder> open, out string reason)
        {
            string folder, before = session.HasFolder ? "set" : "missing", wrote = "";
            IRaceSharedFolder shared;
            RaceFolderUse use;
            reason = Inspect(session, typed, open, out folder, out shared, out use);
            bool samePath = folder != null && folder == session.Local?.SharedFolderPath;
            if (reason == null && use == RaceFolderUse.MoveHere && !moveHere)
                reason = RaceSetupReasons.FolderNoRace;
            if (reason == null)
            {
                reason = PutMissingFiles(session, use, own, shared, ref wrote)
                    ?? Store(session, own, local => local.SharedFolderPath = folder);
                if (reason != null && wrote.Length > 0 && !shared.UndoWrites())
                    reason = RaceSetupReasons.With(reason, RaceSetupReasons.LeftBehind);
            }
            if (reason != null)
            {
                ParsekLog.Info(Tag, "Folder change refused: reason=" + reason);
                return false;
            }
            session.NoteFolder(null);
            ParsekLog.Info(Tag, (samePath ? "Folder kept: same path" : "Folder changed: before=" + before) + " case="
                + (use == RaceFolderUse.ThisRace ? "same-race" : use == RaceFolderUse.PutBack ? "put-back" : "moved")
                + " wrote=" + (wrote.Length > 0 ? wrote.Substring(1) : "none"));
            return true;
        }

        private static string Inspect(RaceSession session, string typed, Func<string, IRaceSharedFolder> open,
            out string folder, out IRaceSharedFolder shared, out RaceFolderUse use)
        {
            string reason;
            folder = null;
            shared = null;
            use = RaceFolderUse.None;
            if (!RaceFreeze.WritesAllowed(out reason))
                return RaceSetupReasons.With(RaceSetupReasons.Frozen, reason);
            reason = RaceSavePlan.CheckFolderPath(typed, out folder);
            if (reason != null)
                return reason;
            shared = open(folder);
            reason = RaceFolderCheck.CheckUsable(shared, folder.Length);
            if (reason != null)
                return reason;

            string state = session.Runtime.ReadFolderState(shared);
            if (state != RaceStatus.FolderNoRacePrefix + RaceReadReasons.NotFound)
            {
                reason = ReasonOf(state);
                if (reason == null)
                    use = RaceFolderUse.ThisRace;
                return reason;
            }
            reason = RaceFolderCheck.CheckHoldsNoRace(shared);
            if (reason == null)
                use = RaceFolderUse.MoveHere;
            else if (reason == RaceSetupReasons.FolderHasPlayers)
            {
                if (shared.TryList(OwnDirectory(session), RacePlayerFolders.MaxEntries, out _, out _))
                {
                    use = RaceFolderUse.PutBack;
                    return null;
                }
                // Others of this race moved here first and its file is still on the way.
                if (RacePlayerFolders.Read(shared, session.Link.RaceId).Players.Count > 0)
                    reason = RaceSetupReasons.FolderNoRace;
            }
            return reason;
        }

        /// <summary>Null when a folder in <paramref name="state"/> (<see cref="RaceRuntime.ReadFolderState"/>) holds this race.</summary>
        private static string ReasonOf(string state)
        {
            if (state == RaceStatus.FolderOk || state == RaceSession.ReasonOtherRace)
                return state == RaceStatus.FolderOk ? null : state;
            string why = state.Substring(RaceStatus.FolderNoRacePrefix.Length);
            return why == RaceReadReasons.NotFound ? RaceSetupReasons.FolderNoRace
                : why == RaceLinkCodec.ReasonFormatNewer ? RaceSetupReasons.RaceFormatNewer
                : RaceSetupReasons.With(RaceSetupReasons.RaceUnreadable, why);
        }

        private static string OwnDirectory(RaceSession session)
        {
            return RacePlayerFolders.DirectoryName + "/" + session.Link.PlayerId;
        }

        /// <summary>
        /// This player's join record and the race file, each only where the folder has none; the race file
        /// last, as in a create, because it is what makes the folder a race.
        /// </summary>
        private static string PutMissingFiles(RaceSession session, RaceFolderUse use, IRaceFolder own,
            IRaceSharedFolder shared, ref string wrote)
        {
            string recordPath = OwnDirectory(session) + "/" + RaceManifestCodec.PlayerFileName, why;
            byte[] record = null, race = null;
            bool noRace = use != RaceFolderUse.ThisRace;
            if (noRace && (session.Manifest == null
                    || !own.TryRead(RaceManifestCodec.RaceFileName, RaceCfgText.MaxBytes, out race, out why)))
                return RaceSetupReasons.With(OwnFilesUnreadable, RaceManifestCodec.RaceFileName);
            if (!shared.TryRead(recordPath, RaceCfgText.MaxBytes, out _, out why) && why == RaceReadReasons.NotFound
                && !(RaceSession.TryReadOwnRecord(own, session.Link, out _, out why)
                    && own.TryRead(RaceSession.OwnPlayerPath, RaceCfgText.MaxBytes, out record, out why)))
            {
                record = null;
                if (noRace)
                    return RaceSetupReasons.With(OwnFilesUnreadable, RaceManifestCodec.PlayerFileName);
                ParsekLog.Info(Tag, "Folder change: no join record to put there, reason=" + why);
            }
            return Put(shared, recordPath, record, ref wrote)
                ?? Put(shared, RaceManifestCodec.RaceFileName, race, ref wrote);
        }

        private static string Put(IRaceSharedFolder shared, string path, byte[] bytes, ref string wrote)
        {
            if (bytes == null)
                return null;
            string why;
            // Noted first: a write that failed can have made a folder.
            wrote += "," + path;
            return shared.SafeWriteNew(path, bytes, out why) ? null : RaceSetupReasons.With(RaceSetupReasons.FolderNotWritten, why);
        }

        /// <summary>The players now, for the choice of a name and a look; null with a reason when nobody can tell.</summary>
        internal static RaceStatus ReadPlayers(RaceSession session, Func<string, IRaceSharedFolder> open, out string reason)
        {
            CheckOwnFolder(session, open);
            reason = session.FolderSeen == RaceStatus.FolderOk ? null : session.FolderSeen;
            if (reason != null)
                return null;
            RaceStatus status = session.Runtime.ReadStatus(open(session.Local.SharedFolderPath));
            // No players/ at all is a folder the others have not come to yet.
            if (status.PlayersReason == null || status.PlayersReason == RaceReadReasons.NotFound)
                return status;
            reason = RaceSetupReasons.With(RaceSetupReasons.FolderUnreadable, status.PlayersReason);
            session.NoteFolder(reason);
            return null;
        }

        /// <summary>
        /// Gives this player another name or look, one nobody else in the race has. The folder is read
        /// again: somebody can have joined since the player saw it. False with a reason, and nothing changed.
        /// </summary>
        internal static bool TrySetPlayer(RaceSession session, string typedName, int look, IRaceFolder own,
            Func<string, IRaceSharedFolder> open, out string reason)
        {
            string name = null, wasName = session.DisplayName;
            int wasLook = session.Look;
            if (!RaceFreeze.WritesAllowed(out reason))
                reason = RaceSetupReasons.With(RaceSetupReasons.Frozen, reason);
            else
            {
                reason = RaceNames.Check(typedName, out name);
                if (reason != null)
                    reason = RaceSetupReasons.DisplayNamePrefix + reason;
                else if (look < 0 || look >= RaceSlots.LookCount)
                    reason = RaceSetupReasons.LookInvalid;
                else if (name == wasName && look == wasLook)
                    return true;
                else
                    reason = CheckFree(session, name, look, open)
                        ?? Store(session, own, local =>
                        {
                            local.DisplayName = name;
                            local.Look = look;
                        });
            }
            if (reason != null)
                ParsekLog.Info(Tag, "Look change refused: reason=" + reason);
            else
                ParsekLog.Info(Tag, "Look changed: name=" + (name == wasName ? "same" : "changed") + " look="
                    + wasLook.ToString(CultureInfo.InvariantCulture) + " to " + look.ToString(CultureInfo.InvariantCulture));
            return reason == null;
        }

        private static string CheckFree(RaceSession session, string name, int look, Func<string, IRaceSharedFolder> open)
        {
            string reason, ownId = session.Link.PlayerId;
            RaceStatus status = ReadPlayers(session, open, out reason);
            if (reason != null)
                return reason;
            if (name != session.DisplayName && RaceSlots.WhoHasName(status.Seats, name, ownId) != null)
                return RaceSetupReasons.DisplayNameTaken;
            return look != session.Look && RaceSlots.WhoHasLook(status.Seats, look, ownId) != null
                ? RaceSetupReasons.LookTaken : null;
        }

        /// <summary>Everything else the file holds stays: only what <paramref name="change"/> sets is new.</summary>
        private static string Store(RaceSession session, IRaceFolder own, Action<RaceLocal> change)
        {
            RaceLocal local = session.Local != null ? session.Local.Copy()
                : new RaceLocal { DisplayName = session.DisplayName, Look = session.Look };
            byte[] bytes;
            string reason;
            change(local);
            if (!RaceSavePlan.TryFormatLocal(local, out bytes, out reason))
                return reason;
            if (!own.SafeWriteOver(RaceManifestCodec.LocalFileName, bytes, out reason))
                return RaceSetupReasons.With(LocalNotWritten, reason);
            session.UseLocal(local);
            return null;
        }
    }
}
